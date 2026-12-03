using System.Globalization;
using System.Text.Json;

namespace DvaLabs.Agent24.Infrastructure.Wuzapi;

/// <summary>Lecture tolérante (insensible à la casse) : la casse exacte des champs Wuzapi / whatsmeow n'est pas documentée.</summary>
internal static class JsonHelpers
{
    public static JsonElement? Prop(this JsonElement element, string name)
    {
        if (element.ValueKind != JsonValueKind.Object) return null;
        foreach (var property in element.EnumerateObject())
        {
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
                return property.Value;
        }
        return null;
    }

    public static JsonElement? Prop(this JsonElement? element, string name) =>
        element is JsonElement e ? e.Prop(name) : null;

    public static string? Str(this JsonElement? element, string name)
    {
        var value = element.Prop(name);
        if (value is JsonElement v && v.ValueKind == JsonValueKind.String) return v.GetString();
        return null;
    }

    /// <summary>Entier lu comme nombre JSON ou comme chaîne de chiffres (les entiers 64 bits de protobuf sont parfois sérialisés en chaîne).</summary>
    public static long? Long(this JsonElement? element, string name)
    {
        var value = element.Prop(name);
        if (value is not JsonElement v) return null;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var number)) return number;
        if (v.ValueKind == JsonValueKind.String
            && long.TryParse(v.GetString(), NumberStyles.None, CultureInfo.InvariantCulture, out var parsed)) return parsed;
        return null;
    }

    public static bool Flag(this JsonElement? element, string name)
    {
        var value = element.Prop(name);
        return value is JsonElement v && v.ValueKind == JsonValueKind.True;
    }
}
