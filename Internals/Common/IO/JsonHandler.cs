using System.IO;
using System.Text.Json;

namespace TanksRebirth.Internals.Common.IO;

public struct JsonHandler<T> {
    public JsonSerializerOptions Options;
    public readonly string JsonPath, JsonDir;
    public T Object;

    public JsonHandler(T type, JsonSerializerOptions options, string path) {
        Object = type;
        JsonPath = path;
        Options = options;

        JsonDir = JsonPath[..^Path.GetFileName(JsonPath).Length];
    }

    public readonly string Serialize(bool writeToFile = false) {
        var serialized = JsonSerializer.Serialize(Object, Options);
        if (writeToFile) {
            if (!string.IsNullOrEmpty(JsonDir))
                Directory.CreateDirectory(JsonDir);
            File.WriteAllText(JsonPath, serialized);
        }
        return serialized;
    }

    public T Deserialize() {
        if (!File.Exists(JsonPath)) return Object;

        var text = File.ReadAllText(JsonPath);
        if (string.IsNullOrWhiteSpace(text)) return Object;

        T? asDeserialized;
        try { asDeserialized = JsonSerializer.Deserialize<T>(text, Options); } catch (JsonException) { return Object; }

        // in case the file is just "null" l;ol
        if (asDeserialized is null) return Object;

        Object = asDeserialized;
        return asDeserialized;
    }

    public readonly string ReadDeserialized() {
        using StreamReader reader = File.OpenText(JsonPath);

        var deserialized = JsonSerializer.Deserialize<T>(File.ReadAllText(JsonPath));

        var def = "";
        var i = 0;
        def += "\nDeserialized: {\n";
        foreach (var fld in Object.GetType().GetProperties()) {
            if (i < Object.GetType().GetProperties().Length - 1)
                def += $"  \"{fld.Name}\": {fld.GetValue(Object)},\n";
            else
                def += $"  \"{fld.Name}\": {fld.GetValue(Object)}\n";
            i++;
        }
        def += "}";
        return def;
    }
}