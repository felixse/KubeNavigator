using System;
using System.Text.Json;
using System.Text.Json.Serialization;
using k8s.Models;

namespace KubeNavigator.Services;

internal sealed class ResourceQuantityJsonConverter : JsonConverter<ResourceQuantity>
{
    public override ResourceQuantity Read(
        ref Utf8JsonReader reader,
        Type typeToConvert,
        JsonSerializerOptions options
    )
    {
        if (reader.TokenType != JsonTokenType.String)
        {
            throw new JsonException(
                $"Expected a string for Kubernetes ResourceQuantity, got {reader.TokenType}."
            );
        }

        return new ResourceQuantity(reader.GetString() ?? string.Empty);
    }

    public override void Write(
        Utf8JsonWriter writer,
        ResourceQuantity value,
        JsonSerializerOptions options
    ) => writer.WriteStringValue(value.ToString());
}
