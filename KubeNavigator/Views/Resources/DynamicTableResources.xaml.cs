using k8s.Models;
using KubeNavigator.Views.Controls;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace KubeNavigator.Views.Resources;

partial class DynamicTableResources : ResourceDictionary
{
    public DynamicTableResources()
    {
        this.InitializeComponent();
    }

    private void OnContainerStatusElementPrepared(ItemsRepeater sender, ItemsRepeaterElementPreparedEventArgs args)
    {
        // Item preparation avoids binding to the outer cell's inherited data context.
        var view = (ContainerStatusView)args.Element;
        view.Status = (V1ContainerStatus)sender.ItemsSourceView.GetAt(args.Index);
    }

    private void OnContainerStatusElementClearing(ItemsRepeater sender, ItemsRepeaterElementClearingEventArgs args)
    {
        ((ContainerStatusView)args.Element).Status = null;
    }

    private void OnConditionStatusElementPrepared(ItemsRepeater sender, ItemsRepeaterElementPreparedEventArgs args)
    {
        var view = (StatusTextBlock)args.Element;
        view.Status = sender.ItemsSourceView.GetAt(args.Index)?.ToString();
    }

    private void OnConditionStatusElementClearing(ItemsRepeater sender, ItemsRepeaterElementClearingEventArgs args)
    {
        ((StatusTextBlock)args.Element).Status = null;
    }
}
