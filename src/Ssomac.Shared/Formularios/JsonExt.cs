using System.Text.Json.Nodes;

namespace Ssomac.Shared.Formularios;

public static class JsonExt
{
    public static string? Str(this JsonNode? n, string clave) =>
        n is JsonObject o && o[clave] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    public static bool Bool(this JsonNode? n, string clave) =>
        n is JsonObject o && o[clave] is JsonValue v && v.TryGetValue<bool>(out var b) && b;

    public static int? Int(this JsonNode? n, string clave) =>
        n is JsonObject o && o[clave] is JsonValue v && v.TryGetValue<int>(out var i) ? i : null;

    public static JsonArray Arr(this JsonNode? n, string clave) =>
        n is JsonObject o && o[clave] is JsonArray a ? a : new JsonArray();

    public static bool EstaVacio(this JsonNode? n) => n switch
    {
        null => true,
        JsonArray a => a.Count == 0,
        JsonValue v when v.TryGetValue<string>(out var s) => string.IsNullOrWhiteSpace(s),
        _ => false
    };
}