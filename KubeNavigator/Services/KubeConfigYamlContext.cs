using System;
using System.Collections.Generic;
using System.Linq;
using k8s.KubeConfigModels;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.TypeInspectors;

namespace KubeNavigator.Services;

/// <summary>
/// AOT/trim-safe replacement for KubernetesClient's internal kubeconfig YAML parsing
/// (<c>k8s.KubernetesYaml</c>), which relies on YamlDotNet's reflection-based builders
/// and is not Native AOT compatible. This context statically registers the known
/// kubeconfig object graph so YamlDotNet's source generator can emit reflection-free
/// (de)serialization code for it.
/// </summary>
[YamlStaticContext]
[YamlSerializable(typeof(K8SConfiguration))]
[YamlSerializable(typeof(Context))]
[YamlSerializable(typeof(ContextDetails))]
[YamlSerializable(typeof(Cluster))]
[YamlSerializable(typeof(ClusterEndpoint))]
[YamlSerializable(typeof(User))]
[YamlSerializable(typeof(UserCredentials))]
[YamlSerializable(typeof(AuthProvider))]
[YamlSerializable(typeof(ExternalExecution))]
// NamedExtension (kubeconfig "extensions" fields) is intentionally NOT registered:
// its "Extension" member is typed `dynamic`, which YamlDotNet's static source
// generator cannot emit code for (CS1962). The static generator also cannot create
// K8SConfiguration.Preferences (IDictionary<string, object>). Both are hidden by
// IgnoredPropertiesTypeInspector so those keys are skipped instead of throwing.
public sealed partial class KubeConfigYamlContext : StaticContext { }

/// <summary>
/// Parses kubeconfig YAML into <see cref="K8SConfiguration"/> without the reflection
/// that <c>k8s.KubernetesYaml</c> uses internally, so loading/connecting to a cluster
/// works under Native AOT.
/// </summary>
internal static class KubeConfigYaml
{
    public static IDeserializer Deserializer { get; } = new StaticDeserializerBuilder(
        new KubeConfigYamlContext()
    )
        .WithTypeInspector(inner => new IgnoredPropertiesTypeInspector(inner))
        .IgnoreUnmatchedProperties()
        .Build();

    public static K8SConfiguration Deserialize(string yaml) =>
        Deserializer.Deserialize<K8SConfiguration>(yaml);

    private sealed class IgnoredPropertiesTypeInspector(ITypeInspector inner)
        : TypeInspectorSkeleton
    {
        private static readonly HashSet<string> IgnoredNames = ["preferences", "extensions"];

        public override IEnumerable<IPropertyDescriptor> GetProperties(
            Type type,
            object? container
        ) =>
            inner
                .GetProperties(type, container)
                .Where(p => !IgnoredNames.Contains(p.Name));

        public override string GetEnumName(Type enumType, string name) =>
            inner.GetEnumName(enumType, name);

        public override string GetEnumValue(object enumValue) => inner.GetEnumValue(enumValue);

        public override bool HasParseMethod(Type type) => inner.HasParseMethod(type);

        public override object? Parse(string value, Type type) => inner.Parse(value, type);
    }
}
