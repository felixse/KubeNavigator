using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.WinUI;
using CommunityToolkit.WinUI.Collections;
using KubeNavigator.Models;
using KubeNavigator.ViewModels.Filters;
using KubeNavigator.ViewModels.Resources;

namespace KubeNavigator.ViewModels;

public partial class KubernetesResourceTypeListViewModel : ListViewModel
{
    public ClusterViewModel Cluster { get; }

    public ResourceType ResourceType { get; }

    public ImmutableArray<ResourceColumn> Columns { get; }

    public override IReadOnlyList<Tables.TableColumnViewModel> TableColumns { get; }

    private PropertyChangedCollectionSubscription<KubernetesResourceViewModel>? _selectionSubscription;
    private int _activationVersion;

    public KubernetesResourceTypeListViewModel(
        WorkspaceViewModel workspace,
        ClusterViewModel cluster,
        ResourceType resourceType,
        ImmutableArray<ResourceColumn>? columns = null
    )
        : base(
            workspace,
            title: resourceType.PluralDisplayName,
            isNamespaceScoped: resourceType.IsNamespaceScoped,
            namespaceFilters: cluster.NamespaceFilters,
            additionalFilters: cluster.AdditionalFilters.GetValueOrDefault(resourceType, [])
        )
    {
        Cluster = cluster;
        ResourceType = resourceType;
        Columns = columns ?? KubernetesResourceViewModel.GetDefaultColumns();
        TableColumns = Columns.Select(column => new Tables.TableColumnViewModel(
            column.Header,
            item => column.ValueAccessor((KubernetesResourceViewModel)item),
            column.ColumnType
        )).ToArray();
    }

    public async Task<bool> ActivateAsync()
    {
        var version = ++_activationVersion;
        var loaded = false;
        await Workspace.Window.App.DispatcherQueue.EnqueueAsync(async () =>
        {
            if (version != _activationVersion)
            {
                return;
            }
            DetachFromCollection();

            bool filter(object x)
            {
                foreach (var toggleFilter in AdditionalFilters.Where(f => f.IsChecked))
                {
                    if (!toggleFilter.Expression.Invoke(x))
                    {
                        return false;
                    }
                }

                var resource = (KubernetesResourceViewModel)x;
                if (
                    ResourceType.IsNamespaceScoped
                    && Workspace.SelectedNamespaceFilter is NamespaceFilter filter
                    && resource.Namespace != filter.Name
                )
                {
                    return false;
                }

                return string.IsNullOrEmpty(SearchText)
                    || resource.Name.Contains(SearchText, StringComparison.OrdinalIgnoreCase);
            }

            try
            {
                var collection = await Cluster.GetResourcesAsync(ResourceType);
                if (version != _activationVersion)
                {
                    return;
                }
                Items = new AdvancedCollectionView(collection) { Filter = filter };
                _selectionSubscription = new PropertyChangedCollectionSubscription<KubernetesResourceViewModel>(
                    collection, ResourceViewModel_PropertyChanged
                );
            }
            catch (Exception ex)
            {
                if (version != _activationVersion)
                {
                    return;
                }
                Items = new AdvancedCollectionView(
                    new ObservableCollection<KubernetesResourceViewModel>()
                );
                Workspace.Window.ShowMessage(
                    "Unable to load resources",
                    $"Failed to load {ResourceType.PluralDisplayName}: {ex.Message}",
                    NotificationSeverity.Error
                );
                return;
            }

            loaded = true;
        });
        return loaded;
    }

    public override async Task OnNavigatedTo()
    {
        if (await ActivateAsync())
        {
            await Cluster.WatchResource(ResourceType);
        }
    }

    public override Task OnNavigatedFrom()
    {
        ++_activationVersion;
        DetachFromCollection();
        return Task.CompletedTask;
    }

    private void DetachFromCollection()
    {
        _selectionSubscription?.Dispose();
        _selectionSubscription = null;
        Items = null;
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

    public override void AddNewItem()
    {
        string? targetNamespace = null;

        if (
            ResourceType.IsNamespaceScoped
            && Workspace.SelectedNamespaceFilter is NamespaceFilter nsFilter
        )
        {
            targetNamespace = nsFilter.Name;
        }

        Workspace.OpenShelfItem(
            new Shelf.CreateKubernetesResourceViewModel(Cluster, ResourceType, targetNamespace)
        );
    }

    protected override async Task DeleteItemsAsync(IReadOnlyCollection<ISelectable> items)
    {
        await Cluster.DeleteResourcesAsync(
            ResourceType,
            [.. items.Cast<KubernetesResourceViewModel>()]
        );
    }
}
