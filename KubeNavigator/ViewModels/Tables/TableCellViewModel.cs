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

    public IEnumerable? Items
    {
        get
        {
            if (Value is null || Value is string)
            {
                return null;
            }

            if (Value is IEnumerable enumerable && Value is not string)
            {
                var collection = new ObservableCollection<object>();
                foreach (var item in enumerable)
                {
                    collection.Add(item!);
                }
                return collection;
            }

            return null;
        }
    }
}
