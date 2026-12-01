using System.Text.Json;
using Naqel.Contracts;

namespace Naqel.Server;

/// <summary>
/// The API writes JSON as <see cref="NaqelJson"/> does, so <c>Naqel.Client</c> and the web UI read what they'd read
/// from the contracts themselves.
/// </summary>
internal static class ServerJson
{
    public static void Apply(JsonSerializerOptions options)
    {
        // Numbers are numbers, as the contracts write them, so the OpenAPI description and its clients say so
        options.NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.Strict;
        foreach (var converter in NaqelJson.Options.Converters)
        {
            options.Converters.Add(converter);
        }
    }
}
