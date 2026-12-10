using System;
using System.Collections;
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;

namespace KubeNavigator.ViewModels.Tables;

public sealed partial class TableCellViewModel : ObservableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Text))]
    [NotifyPropertyChangedFor(nameof(Timestamp))]
    [NotifyPropertyChangedFor(nameof(Status))]
    [NotifyPropertyChangedFor(nameof(Items))]
    public partial object? Value { get; set; }

    public string? Text => Value?.ToString();

    public DateTime? Timestamp => Value as DateTime?;

    public string? Status => Value as string;

    private ObservableCollection<object>? _items;
    private bool _itemsInitialized;

    partial void OnValueChanged(object? value)
    {
        _items = null;
        _itemsInitialized = false;
    }

    public IEnumerable? Items
    {
        get
        {
            if (!_itemsInitialized)
            {
                if (Value is IEnumerable enumerable && Value is not string)
                {
                    _items = [];
                    foreach (var item in enumerable)
                    {
                        _items.Add(item!);
                    }
                }
                _itemsInitialized = true;
            }

            return _items;
        }
    }
}
