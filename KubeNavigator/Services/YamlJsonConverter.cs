using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;
using YamlDotNet.RepresentationModel;

namespace KubeNavigator.Services;

internal static class YamlJsonConverter
{
    private const string StringTag = "tag:yaml.org,2002:str";
    private const string NullTag = "tag:yaml.org,2002:null";
    private const string BooleanTag = "tag:yaml.org,2002:bool";
    private const string IntegerTag = "tag:yaml.org,2002:int";
    private const string FloatTag = "tag:yaml.org,2002:float";

    public static string YamlToJson(string yaml)
    {
        using var reader = new StringReader(yaml);
        var stream = new YamlStream();
        stream.Load(reader);

        if (stream.Documents.Count == 0)
        {
            return "null";
        }

        return ToJsonNode(stream.Documents[0].RootNode)?.ToJsonString() ?? "null";
    }

    // Splits a multi-document YAML stream (documents separated by "---") into a JSON
    // string per document. Used for Helm manifests, which concatenate the rendered
    // YAML for every resource into a single string.
    public static IReadOnlyList<string> YamlToJsonDocuments(string yaml)
    {
        using var reader = new StringReader(yaml);
        var stream = new YamlStream();
        stream.Load(reader);

        var results = new List<string>(stream.Documents.Count);
        foreach (var document in stream.Documents)
        {
            results.Add(ToJsonNode(document.RootNode)?.ToJsonString() ?? "null");
        }
        return results;
    }

    public static string JsonToYaml(string json)
    {
        using var document = JsonDocument.Parse(json);
        var stream = new YamlStream(new YamlDocument(ToYamlNode(document.RootElement)));

        using var writer = new StringWriter(CultureInfo.InvariantCulture);
        stream.Save(writer, assignAnchors: false);
        return RemoveDocumentEndMarker(writer.ToString());
    }

    private static JsonNode? ToJsonNode(YamlNode node) =>
        node switch
        {
            YamlMappingNode mapping => ToJsonObject(mapping),
            YamlSequenceNode sequence => ToJsonArray(sequence),
            YamlScalarNode scalar => ToJsonScalar(scalar),
            _ => throw new FormatException($"Unsupported YAML node type: {node.GetType().Name}"),
        };

    private static JsonObject ToJsonObject(YamlMappingNode mapping)
    {
        var result = new JsonObject();
        foreach (var entry in mapping.Children)
        {
            if (entry.Key is not YamlScalarNode key || key.Value is null)
            {
                throw new FormatException("YAML mapping keys must be scalar values.");
            }

            result[key.Value] = ToJsonNode(entry.Value);
        }
        return result;
    }

    private static JsonArray ToJsonArray(YamlSequenceNode sequence)
    {
        var result = new JsonArray();
        foreach (var child in sequence.Children)
        {
            result.Add(ToJsonNode(child));
        }
        return result;
    }

    private static JsonNode? ToJsonScalar(YamlScalarNode scalar)
    {
        var value = scalar.Value;
        var tag = scalar.Tag.IsGlobal ? scalar.Tag.Value : null;

        if (tag == StringTag || scalar.Style is ScalarStyle.SingleQuoted or ScalarStyle.DoubleQuoted or ScalarStyle.Literal or ScalarStyle.Folded)
        {
            return JsonValue.Create(value ?? string.Empty);
        }

        if (tag == NullTag || value is null || value is "~" || value.Equals("null", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        if (tag == BooleanTag || bool.TryParse(value, out _))
        {
            if (!bool.TryParse(value, out var boolean))
            {
                throw new FormatException($"Invalid YAML boolean value '{value}'.");
            }
            return JsonValue.Create(boolean);
        }

        if (tag == IntegerTag || long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out _))
        {
            if (!long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var integer))
            {
                throw new FormatException($"Invalid YAML integer value '{value}'.");
            }
            return JsonValue.Create(integer);
        }

        if (tag == FloatTag || decimal.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out _))
        {
            if (!decimal.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
            {
                throw new FormatException($"Invalid YAML number value '{value}'.");
            }
            return JsonValue.Create(number);
        }

        return JsonValue.Create(value);
    }

    private static YamlNode ToYamlNode(JsonElement element) =>
        element.ValueKind switch
        {
            JsonValueKind.Object => ToYamlMapping(element),
            JsonValueKind.Array => ToYamlSequence(element),
            JsonValueKind.String => CreateStringScalar(element.GetString() ?? string.Empty),
            JsonValueKind.Number => new YamlScalarNode(element.GetRawText())
            {
                Style = ScalarStyle.Plain,
            },
            JsonValueKind.True => new YamlScalarNode("true") { Style = ScalarStyle.Plain },
            JsonValueKind.False => new YamlScalarNode("false") { Style = ScalarStyle.Plain },
            JsonValueKind.Null => new YamlScalarNode("null") { Style = ScalarStyle.Plain },
            _ => throw new FormatException($"Unsupported JSON value type: {element.ValueKind}"),
        };

    private static YamlMappingNode ToYamlMapping(JsonElement element)
    {
        var mapping = new YamlMappingNode { Style = MappingStyle.Block };
        foreach (var property in element.EnumerateObject())
        {
            mapping.Add(CreateStringScalar(property.Name, isKey: true), ToYamlNode(property.Value));
        }
        return mapping;
    }

    private static YamlSequenceNode ToYamlSequence(JsonElement element)
    {
        var sequence = new YamlSequenceNode { Style = SequenceStyle.Block };
        foreach (var item in element.EnumerateArray())
        {
            sequence.Add(ToYamlNode(item));
        }
        return sequence;
    }

    private static YamlScalarNode CreateStringScalar(string value, bool isKey = false)
    {
        var style = value.Contains('\n')
            ? ScalarStyle.Literal
            : IsPlainStringSafe(value, isKey)
                ? ScalarStyle.Plain
                : ScalarStyle.DoubleQuoted;
        return new YamlScalarNode(value) { Style = style };
    }

    private static bool IsPlainStringSafe(string value, bool isKey)
    {
        if (string.IsNullOrEmpty(value) || !string.Equals(value, value.Trim(), StringComparison.Ordinal))
        {
            return false;
        }

        if (value is "---" or "..." || "-?:,[]{}#&*!|>'\"%@`".Contains(value[0]))
        {
            return false;
        }

        if (value.Contains(": ", StringComparison.Ordinal) || value.EndsWith(':'))
        {
            return false;
        }

        for (var index = 0; index < value.Length; index++)
        {
            var character = value[index];
            if (char.IsControl(character))
            {
                return false;
            }
            if (character == '#' && (index == 0 || char.IsWhiteSpace(value[index - 1])))
            {
                return false;
            }
        }

        if (!isKey && LooksLikeNonStringScalar(value))
        {
            return false;
        }

        return true;
    }

    private static bool LooksLikeNonStringScalar(string value)
    {
        if (
            value is "~"
            || value.Equals("null", StringComparison.OrdinalIgnoreCase)
            || value.Equals("true", StringComparison.OrdinalIgnoreCase)
            || value.Equals("false", StringComparison.OrdinalIgnoreCase)
            || value.Equals("yes", StringComparison.OrdinalIgnoreCase)
            || value.Equals("no", StringComparison.OrdinalIgnoreCase)
            || value.Equals("on", StringComparison.OrdinalIgnoreCase)
            || value.Equals("off", StringComparison.OrdinalIgnoreCase)
        )
        {
            return true;
        }

        if (
            long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out _)
            || decimal.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out _)
            || DateTimeOffset.TryParse(
                value,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AllowWhiteSpaces | DateTimeStyles.AssumeUniversal,
                out _
            )
        )
        {
            return true;
        }

        return value.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
            || value.StartsWith("0o", StringComparison.OrdinalIgnoreCase)
            || value.Equals(".nan", StringComparison.OrdinalIgnoreCase)
            || value.Equals(".inf", StringComparison.OrdinalIgnoreCase)
            || value.Equals("-.inf", StringComparison.OrdinalIgnoreCase);
    }

    private static string RemoveDocumentEndMarker(string yaml)
    {
        const string WindowsMarker = "...\r\n";
        const string UnixMarker = "...\n";
        if (yaml.EndsWith(WindowsMarker, StringComparison.Ordinal))
        {
            return yaml[..^WindowsMarker.Length];
        }
        if (yaml.EndsWith(UnixMarker, StringComparison.Ordinal))
        {
            return yaml[..^UnixMarker.Length];
        }
        return yaml;
    }
}
