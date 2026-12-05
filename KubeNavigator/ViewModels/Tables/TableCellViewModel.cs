using CommunityToolkit.Mvvm.ComponentModel;

namespace KubeNavigator.ViewModels.Tables;

public sealed partial class TableCellViewModel : ObservableObject
{
    [ObservableProperty]
    public partial object? Value { get; set; }
}
