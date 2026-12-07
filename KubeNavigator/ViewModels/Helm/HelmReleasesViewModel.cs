using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.WinUI;
using KubeNavigator.ViewModels.Filters;
using KubeNavigator.ViewModels.Resources;

namespace KubeNavigator.ViewModels.Helm;

public partial class HelmReleasesViewModel : ListViewModel
{
    public override IReadOnlyList<Tables.TableColumnViewModel> TableColumns => ReleaseColumns;

    private readonly ClusterViewModel _cluster;
    private PropertyChangedCollectionSubscription<HelmReleaseViewModel>? _selectionSubscription;
    private int _activationVersion;

    private static readonly Tables.TableColumnViewModel[] ReleaseColumns =
    [
        new("Name", item => ((HelmReleaseViewModel)item).Name),
        new("Namespace", item => ((HelmReleaseViewModel)item).Namespace),
        new("Chart", item => ((HelmReleaseViewModel)item).Chart),
        new("Revision", item => ((HelmReleaseViewModel)item).HelmRelease.Version),
        new("Version", item => ((HelmReleaseViewModel)item).Version),
        new("App Version", item => ((HelmReleaseViewModel)item).AppVersion),
        new("Status", item => ((HelmReleaseViewModel)item).Status, ResourceColumnType.Status),
        new("Updated", item => ((HelmReleaseViewModel)item).Updated, ResourceColumnType.Age),
    ];

    public HelmReleasesViewModel(WorkspaceViewModel workspace, ClusterViewModel cluster)
        : base(
            workspace,
            title: "Releases",
            isNamespaceScoped: true,
            cluster.NamespaceFilters,
            additionalFilters: []
        )
    {
        _cluster = cluster;
    }

    public async Task ActivateAsync()
    {
        var version = ++_activationVersion;
        await Workspace.Window.App.DispatcherQueue.EnqueueAsync(() =>
        {
            if (version != _activationVersion)
            {
                return;
            }
            _selectionSubscription?.Dispose();
            Items = Workspace.HelmReleasesViews;
            if (Items is null)
            {
                return;
            }
            Items.Filter = x =>
            {
                var resource = (HelmReleaseViewModel)x;
                //if (resource.DeletionPending)
                //{
                //    return false;
                //}

                if (
                    Workspace.SelectedNamespaceFilter is NamespaceFilter filter
                    && resource.Namespace != filter.Name
                )
                {
                    return false;
                }

                return string.IsNullOrEmpty(SearchText)
                    || resource.Name.Contains(SearchText, StringComparison.OrdinalIgnoreCase);
            };

            _selectionSubscription = new PropertyChangedCollectionSubscription<HelmReleaseViewModel>(
                _cluster.HelmReleases, ResourceViewModel_PropertyChanged
            );
        });
    }

    private void ResourceViewModel_PropertyChanged(
        object? sender,
        System.ComponentModel.PropertyChangedEventArgs e
    )
    {
        if (e.PropertyName == nameof(KubernetesResourceViewModel.IsSelected))
        {
            DeleteSelectedItemsCommand.NotifyCanExecuteChanged();
            if (!_selectingAll)
            {
                OnPropertyChanged(nameof(IsAllSelected));
            }
        }
    }

    protected override async Task DeleteItemsAsync(IReadOnlyCollection<ISelectable> items)
    {
        await Workspace.Cluster.DeleteHelmReleasesAsync(
            [.. items.Cast<HelmReleaseViewModel>()]
        );
    }

    public override Task OnNavigatedTo() => ActivateAsync();

    public override Task OnNavigatedFrom()
    {
        ++_activationVersion;
        _selectionSubscription?.Dispose();
        _selectionSubscription = null;
        Items = null;
        return Task.CompletedTask;
    }
}
