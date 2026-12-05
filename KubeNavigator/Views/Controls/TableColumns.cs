using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using KubeNavigator.ViewModels.Resources;
using KubeNavigator.ViewModels.Tables;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Tabular;

namespace KubeNavigator.Views.Controls;

public sealed partial class TableColumns : DependencyObject
{
    public static readonly DependencyProperty SourceProperty = DependencyProperty.RegisterAttached(
        "Source",
        typeof(IReadOnlyList<TableColumnViewModel>),
        typeof(TableColumns),
        new PropertyMetadata(null, OnSourceChanged)
    );

    public static readonly DependencyProperty ItemsSourceProperty =
        DependencyProperty.RegisterAttached(
            "ItemsSource",
            typeof(IEnumerable),
            typeof(TableColumns),
            new PropertyMetadata(null, OnItemsSourceChanged)
        );

    public static IEnumerable? GetItemsSource(DependencyObject target) =>
        (IEnumerable?)target.GetValue(ItemsSourceProperty);

    public static void SetItemsSource(DependencyObject target, IEnumerable? value) =>
        target.SetValue(ItemsSourceProperty, value);

    private static void OnItemsSourceChanged(
        DependencyObject target,
        DependencyPropertyChangedEventArgs args
    )
    {
        var table = (TableView)target;
        if (args.NewValue is null)
        {
            table.ItemsSource = null;
        }
        else
        {
            var source = TableViewSource.From(args.NewValue);
            source.IsLiveShaping = true;
            table.ItemsSource = source;
        }
    }

    public static IReadOnlyList<TableColumnViewModel>? GetSource(DependencyObject target) =>
        (IReadOnlyList<TableColumnViewModel>?)target.GetValue(SourceProperty);

    public static void SetSource(
        DependencyObject target,
        IReadOnlyList<TableColumnViewModel>? value
    ) => target.SetValue(SourceProperty, value);

    public static void SelectItem(TableView table, object? item)
    {
        if (ReferenceEquals(table.SelectedItem, item))
        {
            return;
        }
        if (item is null)
        {
            table.DeselectAll();
            return;
        }
        var source = GetItemsSource(table);
        if (source is null)
        {
            return;
        }

        // Live shaping keeps this order aligned with TableView's displayed indices.
        var items = source.Cast<object>();
        var sortedColumn = table.Columns.FirstOrDefault(column =>
            column.SortDirection != SortDirection.None
        );
        if (sortedColumn?.CustomSortComparer is { } comparer)
        {
            var sortComparer = Comparer<object>.Create(comparer.Compare);
            items =
                sortedColumn.SortDirection == SortDirection.Ascending
                    ? items.OrderBy(value => value, sortComparer)
                    : items.OrderByDescending(value => value, sortComparer);
        }
        var index = 0;
        foreach (var candidate in items)
        {
            if (ReferenceEquals(candidate, item))
            {
                table.Select(index);
                return;
            }
            index++;
        }
        table.DeselectAll();
    }

    private static void OnSourceChanged(
        DependencyObject target,
        DependencyPropertyChangedEventArgs args
    )
    {
        var table = (TableView)target;
        for (var i = table.Columns.Count - 1; i >= 0; i--)
        {
            if (table.Columns[i] is BoundColumn)
            {
                table.Columns.RemoveAt(i);
            }
        }

        foreach (var definition in GetSource(table) ?? [])
        {
            table.Columns.Add(new BoundColumn(definition));
        }
    }

    private sealed partial class BoundColumn : TableViewColumn
    {
        private readonly TableColumnViewModel _definition;
        private readonly DataTemplate _template;

        public BoundColumn(TableColumnViewModel definition)
        {
            _definition = definition;
            Header = definition.Header;
            HeaderTemplate = (DataTemplate)
                Application.Current.Resources["ResourceTableColumnHeaderTemplate"];
            Width = GridLength.Auto;
            MinWidth = 80;
            IsReadOnly = true;
            CanResize = true;
            CanSort =
                definition.ColumnType
                    is not ResourceColumnType.ContainerStatuses
                        and not ResourceColumnType.Conditions;
            CustomSortComparer = new ColumnComparer(definition);
            _template = (DataTemplate)
                Application.Current.Resources[$"Table{definition.ColumnType}CellTemplate"];
        }

        protected override FrameworkElement GenerateElementCore(object dataItem) =>
            new CellPresenter(_definition, _template) { DataContext = dataItem };
    }

    private sealed partial class ColumnComparer(TableColumnViewModel definition)
        : ITableViewSortComparer
    {
        public int Compare(object left, object right)
        {
            var leftValue = definition.ValueAccessor(left);
            var rightValue = definition.ValueAccessor(right);
            if (ReferenceEquals(leftValue, rightValue))
            {
                return 0;
            }
            if (leftValue is null)
            {
                return -1;
            }
            if (rightValue is null)
            {
                return 1;
            }
            if (
                leftValue is IComparable comparable
                && leftValue.GetType() == rightValue.GetType()
                && leftValue is not string
            )
            {
                return comparable.CompareTo(rightValue);
            }
            return StringComparer.CurrentCultureIgnoreCase.Compare(
                leftValue.ToString(),
                rightValue.ToString()
            );
        }
    }

    private sealed partial class CellPresenter : ContentControl
    {
        private readonly TableColumnViewModel _definition;
        private readonly TableCellViewModel _cell = new();
        private INotifyPropertyChanged? _source;

        public CellPresenter(TableColumnViewModel definition, DataTemplate template)
        {
            _definition = definition;
            Content = _cell;
            ContentTemplate = template;
            HorizontalContentAlignment = HorizontalAlignment.Stretch;
            VerticalContentAlignment = VerticalAlignment.Center;
            DataContextChanged += (_, _) => Rebind();
            Loaded += (_, _) => Rebind();
            Unloaded += (_, _) => Detach();
        }

        private void Rebind()
        {
            Detach();
            Refresh();
            if (IsLoaded && DataContext is INotifyPropertyChanged source)
            {
                _source = source;
                source.PropertyChanged += OnItemChanged;
            }
        }

        private void Detach()
        {
            if (_source is not null)
            {
                _source.PropertyChanged -= OnItemChanged;
                _source = null;
            }
        }

        private void OnItemChanged(object? sender, PropertyChangedEventArgs args)
        {
            if (args.PropertyName != nameof(ViewModels.ISelectable.IsSelected))
            {
                Refresh();
            }
        }

        private void Refresh() =>
            _cell.Value = DataContext is null ? null : _definition.ValueAccessor(DataContext);
    }
}
