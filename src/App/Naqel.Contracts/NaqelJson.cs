using System.Text.Json;
using System.Text.Json.Serialization;

namespace Naqel.Contracts;

/// <summary>
/// How the contracts' data is written as JSON, the same for the server's API and its clients: camel case, enums by
/// name, and links absolute as they are, also ones made from a local path.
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
            Converters = { new JsonStringEnumConverter(), new ReadOnlySetConverter(), new UriConverter() }
        };
        options.MakeReadOnly(populateMissingResolver: true);
        return options;
    }

    // A link made from a local path, such as new Uri("/home/me/a.txt"), is a file: link, but System.Text.Json writes the
    // path it was made from, which reads back as a relative link on Linux; an absolute link is written as one. Text that
    // can't be a link at all, such as https://a*b/, is read as a relative one, which whatever needs a link refuses, so
    // one among many keeps none of the others from being read
    private sealed class UriConverter : JsonConverter<Uri>
    {
        public override Uri Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            var text = reader.GetString()!;
            return Uri.TryCreate(text, UriKind.RelativeOrAbsolute, out var link) ? link : new Uri(Uri.EscapeDataString(text), UriKind.Relative);
        }

        public override void Write(Utf8JsonWriter writer, Uri value, JsonSerializerOptions options) =>
            writer.WriteStringValue(value.IsAbsoluteUri ? value.AbsoluteUri : value.OriginalString);
    }

    // Sets, such as a transfer's labels, are written as arrays; System.Text.Json can't read an IReadOnlySet back by itself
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
