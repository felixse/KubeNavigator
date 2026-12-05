using System.ComponentModel;
using KubeNavigator.Converters;
using KubeNavigator.ViewModels;
using KubeNavigator.Views.Controls;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Tabular;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace KubeNavigator.Views;

public sealed partial class ItemListView : UserControl
{
    public ListViewModel? ViewModel { get; set; }

    private double _headerWidth;
    private ListViewModel? _selectionSource;

    public ItemListView()
    {
        this.InitializeComponent();
    }

    private void ItemsTableView_Loaded(object sender, RoutedEventArgs args)
    {
        ItemsTableView_Unloaded(sender, args);
        _selectionSource = ViewModel;
        if (_selectionSource is not null)
        {
            _selectionSource.PropertyChanged += OnViewModelPropertyChanged;
            TableColumns.SelectItem(ItemsTableView, _selectionSource.SelectedItem);
        }
    }

    private void ItemsTableView_Unloaded(object sender, RoutedEventArgs args)
    {
        if (_selectionSource is not null)
        {
            _selectionSource.PropertyChanged -= OnViewModelPropertyChanged;
            _selectionSource = null;
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(ListViewModel.SelectedItem))
        {
            TableColumns.SelectItem(ItemsTableView, ViewModel?.SelectedItem);
        }
    }

    private void ItemsTableView_SelectionChanged(TableView sender, SelectionChangedEventArgs args)
    {
        if (sender.IsLoaded && ViewModel is not null)
        {
            ViewModel.SelectedItem = sender.SelectedItem as ISelectable;
        }
    }

    private void HeaderContent_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        _headerWidth = e.NewSize.Width;
        ApplyWidthToAllContainers();
    }

    private void ItemsTableView_ContextRequested(UIElement sender, ContextRequestedEventArgs args)
    {
        var element = args.OriginalSource as DependencyObject;
        while (element is not null && element != ItemsTableView)
        {
            if (element is FrameworkElement { DataContext: ISelectable item } target)
            {
                var converter = (ListItemToMenuConverter)Application.Current.Resources["ListItemToMenuConverter"];
                var flyout = (MenuFlyout)converter.Convert(item, typeof(MenuFlyout), null!, null!);
                if (args.TryGetPosition(target, out var position))
                {
                    flyout.ShowAt(target, new FlyoutShowOptions { Position = position });
                }
                else
                {
                    flyout.ShowAt(target);
                }
                args.Handled = true;
                return;
            }
            element = VisualTreeHelper.GetParent(element);
        }
    }

    private void ItemsListView_ContainerContentChanging(
        ListViewBase sender,
        ContainerContentChangingEventArgs args)
    {
        if (_headerWidth > 0)
        {
            args.ItemContainer.Width = _headerWidth;
        }
    }

    private void ApplyWidthToAllContainers()
    {
        if (_headerWidth <= 0 || ItemsListView.Items is null)
        {
            return;
        }

        for (var i = 0; i < ItemsListView.Items.Count; i++)
        {
            if (ItemsListView.ContainerFromIndex(i) is ListViewItem container)
            {
                container.Width = _headerWidth;
            }
        }
    }
}
