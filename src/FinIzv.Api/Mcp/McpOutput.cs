using System.Collections;
using System.Reflection;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using FinIzv.Domain.Common;

namespace FinIzv.Api.Mcp;

/// <summary>
/// Formatira izlaz za MCP chat po skill-neapp standardu:
/// - izbacuje sva [NotForChat] polja;
/// - ograničava liste na 500 redova uz napomenu „suzi filter“;
/// - ograničava ukupnu dužinu na 90.000 znakova;
/// - polja ...Url ostavlja samo kad je odgovor jedan zapis;
/// - čuva čitljiva slova č, ć, š, ž i đ.
/// </summary>
public static class McpOutput
{
    public const int MaxRowsPerList = 500;
    public const int MaxChars = 90_000;

    public static JsonSerializerOptions Json { get; } = CreateJsonOptions();

    private static JsonSerializerOptions CreateJsonOptions()
    {
        var resolver = new DefaultJsonTypeInfoResolver();
        resolver.Modifiers.Add(StripNotForChatProperties);

        var opts = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            TypeInfoResolver = resolver,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
        };
        opts.Converters.Add(new JsonStringEnumConverter());
        return opts;
    }

    private static void StripNotForChatProperties(JsonTypeInfo typeInfo)
    {
        if (typeInfo.Kind != JsonTypeInfoKind.Object)
            return;

        for (var i = typeInfo.Properties.Count - 1; i >= 0; i--)
        {
            var prop = typeInfo.Properties[i];
            if (prop.AttributeProvider is MemberInfo member &&
                member.GetCustomAttribute<NotForChatAttribute>() is not null)
            {
                typeInfo.Properties.RemoveAt(i);
            }
        }
    }

    public static (string Payload, int RowCount) FormatResult(object? data)
    {
        if (data is null)
            return ("{\"ok\":true}", 0);

        if (data is string s)
            return (s.Length <= MaxChars ? s : s[..MaxChars], 1);

        var isTopLevelCollection = data is IEnumerable and not IDictionary;
        var node = JsonSerializer.SerializeToNode(data, Json);

        if (node is null)
            return ("{\"ok\":true}", 0);

        var rowCount = 1;
        var truncated = false;

        if (node is JsonArray arr)
        {
            rowCount = arr.Count;
            StripUrlPropertiesFromArray(arr);

            if (arr.Count > MaxRowsPerList)
            {
                while (arr.Count > MaxRowsPerList)
                    arr.RemoveAt(arr.Count - 1);
                truncated = true;
            }

            node = BuildListEnvelope(arr, rowCount, truncated);
        }
        else if (node is JsonObject obj)
        {
            rowCount = EnforceNestedArrays(obj, ref truncated);
        }

        var serialized = node.ToJsonString(Json);

        // Ako pređe 90.000 znakova, skraćuj najdužu listu dok ne stane
        while (serialized.Length > MaxChars)
        {
            var longest = FindLongestArray(node);
            if (longest is null || longest.Count <= 1)
            {
                return (JsonSerializer.Serialize(new
                {
                    greska = "Odgovor prelazi dozvoljenu veličinu (90.000 znakova). Suzi filter i pokušaj ponovo."
                }, Json), rowCount);
            }

            var targetSize = Math.Max(1, longest.Count / 2);
            while (longest.Count > targetSize)
                longest.RemoveAt(longest.Count - 1);

            if (node is JsonObject rootObj)
                rootObj["napomena"] = "Rezultat je skraćen zbog ograničenja veličine — suzi filter.";

            serialized = node.ToJsonString(Json);
        }

        return (serialized, isTopLevelCollection ? rowCount : Math.Max(1, rowCount));
    }

    private static JsonObject BuildListEnvelope(JsonArray items, int totalRows, bool truncated)
    {
        var envelope = new JsonObject
        {
            ["stavke"] = items,
            ["ukupno"] = totalRows
        };
        if (truncated)
            envelope["napomena"] = $"Prikazano je prvih {MaxRowsPerList} redova — suzi filter.";
        return envelope;
    }

    private static int EnforceNestedArrays(JsonObject obj, ref bool truncated)
    {
        var maxRows = 1;
        foreach (var kvp in obj.ToList())
        {
            if (kvp.Value is JsonArray arr)
            {
                StripUrlPropertiesFromArray(arr);
                maxRows = Math.Max(maxRows, arr.Count);
                if (arr.Count > MaxRowsPerList)
                {
                    while (arr.Count > MaxRowsPerList)
                        arr.RemoveAt(arr.Count - 1);
                    truncated = true;
                    obj["napomena"] = $"Lista '{kvp.Key}' je skraćena na {MaxRowsPerList} redova — suzi filter.";
                }
            }
            else if (kvp.Value is JsonObject child)
            {
                maxRows = Math.Max(maxRows, EnforceNestedArrays(child, ref truncated));
            }
        }
        return maxRows;
    }

    private static void StripUrlPropertiesFromArray(JsonArray arr)
    {
        foreach (var item in arr)
        {
            if (item is not JsonObject obj) continue;
            foreach (var key in obj.Select(k => k.Key).Where(k => k.EndsWith("Url", StringComparison.OrdinalIgnoreCase)).ToList())
                obj.Remove(key);
        }
    }

    private static JsonArray? FindLongestArray(JsonNode? node)
    {
        JsonArray? best = null;
        void Walk(JsonNode? n)
        {
            if (n is JsonArray a)
            {
                if (best is null || a.Count > best.Count) best = a;
                foreach (var child in a) Walk(child);
            }
            else if (n is JsonObject o)
            {
                foreach (var kvp in o) Walk(kvp.Value);
            }
        }
        Walk(node);
        return best;
    }
}
