using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using k8s;
using k8s.Models;

namespace KubeNavigator.Models;

public interface IKubernetesResourceRepository
{
    ResourceType ResourceType { get; }

    IReadOnlyCollection<T> GetItems<T>()
        where T : IKubernetesObject<V1ObjectMeta>;

    void AddSubscriber(IKubernetesResourceEventSubscriber subscriber);

    IReadOnlyCollection<T> Subscribe<T>(IKubernetesResourceEventSubscriber subscriber)
        where T : IKubernetesObject<V1ObjectMeta>;

    void RemoveSubscriber(IKubernetesResourceEventSubscriber subscriber);

    void Remove(string name, string? @namespace);

    Task StartAsync(CancellationToken cancellationToken = default);

    // Ends the repository's watch for this connection session.
    void Stop();
}
