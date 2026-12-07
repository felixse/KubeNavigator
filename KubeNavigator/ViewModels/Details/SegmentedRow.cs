using System;
using System.Collections.Generic;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;

namespace KubeNavigator.ViewModels.Details;

public class SegmentedRowItem(string label, Func<List<IDetailsRow>> createRows)
{
    private readonly Lazy<List<IDetailsRow>> _rows = new(createRows);

    public string Label { get; } = label;

    public List<IDetailsRow> Rows => _rows.Value;
}

public partial class SegmentedRow : ObservableObject, IDetailsRow
{
    public required Dictionary<string, Func<List<IDetailsRow>>> Segments
    {
        get;
        set
        {
            field = value;
            Items = [.. value.Select(kvp => new SegmentedRowItem(kvp.Key, kvp.Value))];
            SelectedItem = Items.FirstOrDefault();
        }
    }

    public List<SegmentedRowItem> Items { get; private set; } = [];

    [ObservableProperty]
    public partial SegmentedRowItem? SelectedItem { get; set; }
}
