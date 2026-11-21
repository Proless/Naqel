using System.Text.Json;
using System.Text.Json.Serialization;

namespace Naqel.Contracts;

/// <summary>
/// How the contracts' data is written as JSON, the same for the server's API and its clients: camel case, and enums
/// by name.
/// </summary>
public static class NaqelJson
{
    /// <summary>
    /// The options; they can't be changed.
    /// </summary>
    public static JsonSerializerOptions Options { get; } = Create();

    private static JsonSerializerOptions Create()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            Converters = { new JsonStringEnumConverter(), new ReadOnlySetConverter() }
        };
        options.MakeReadOnly(populateMissingResolver: true);
        return options;
    }

    // Sets, such as a job's labels, are written as arrays; System.Text.Json can't read an IReadOnlySet back by itself
    private sealed class ReadOnlySetConverter : JsonConverterFactory
    {
        public override bool CanConvert(Type typeToConvert) =>
            typeToConvert.IsGenericType && typeToConvert.GetGenericTypeDefinition() == typeof(IReadOnlySet<>);

        public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options) =>
            (JsonConverter)Activator.CreateInstance(typeof(Converter<>).MakeGenericType(typeToConvert.GetGenericArguments()[0]))!;

        private sealed class Converter<T> : JsonConverter<IReadOnlySet<T>>
        {
            public override IReadOnlySet<T> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
            {
                var items = JsonSerializer.Deserialize<List<T>>(ref reader, options) ?? [];
                return typeof(T) == typeof(string) ? (IReadOnlySet<T>)new HashSet<string>(items.Cast<string>(), StringComparer.Ordinal) : new HashSet<T>(items);
            }

            public override void Write(Utf8JsonWriter writer, IReadOnlySet<T> value, JsonSerializerOptions options) =>
                JsonSerializer.Serialize(writer, value.ToList(), options);
        }
    }
}
