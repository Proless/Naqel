using System.Security;
using System.Text.Json;
using Naqel.Contracts;

namespace Naqel.Desktop.Host;

/// <summary>
/// What a page in the window talks to the app through. The page sends JSON messages through the web view's
/// <c>invokeCSharpAction</c>, each a <c>call</c> with an <c>id</c> to answer; the app answers by running a script that calls
/// <c>window.naqelHost</c>. What a page may ask is up to whose it is: this computer's (<see cref="DesktopBridge"/>) or a
/// server's (<see cref="ServerPageBridge"/>).
/// </summary>
/// <param name="runScript">Runs a script in the page, as long as it's still the one that talks to this</param>
internal abstract class PageBridge(Func<PageBridge, string, Task> runScript)
{
    protected static JsonSerializerOptions Json { get; } = new(JsonSerializerDefaults.Web);

    /// <summary>Takes a message from the page, does what it asks, and answers it.</summary>
    public async Task ReceiveAsync(string body)
    {
        JsonElement message;
        try
        {
            message = JsonSerializer.Deserialize<JsonElement>(body, Json);
        }
        catch (JsonException)
        {
            return;
        }
        if (message.ValueKind != JsonValueKind.Object || !message.TryGetProperty("call", out var call) || call.ValueKind != JsonValueKind.String)
        {
            return;
        }
        var id = message.TryGetProperty("id", out var number) && number.ValueKind == JsonValueKind.Number && number.TryGetInt32(out var value) ? value : (int?)null;

        object? result = null;
        string? error = null;
        try
        {
            result = await DoAsync(call.GetString()!, message).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is NaqelException or IOException or UnauthorizedAccessException or SecurityException or InvalidOperationException or ArgumentException or FormatException or JsonException)
        {
            error = ex.Message;
        }
        if (id is { } answered)
        {
            await CallAsync("answer", answered, result, error).ConfigureAwait(true);
        }
    }

    /// <summary>Does what the page asks; what it gives is the answer.</summary>
    /// <param name="call">What it asks</param>
    /// <param name="message">All it says</param>
    protected virtual Task<object?> DoAsync(string call, JsonElement message) => throw new ArgumentException($"The app doesn't know '{call}'");

    /// <summary>Calls a function of the page's <c>window.naqelHost</c>, with its arguments as JSON, which escapes what could end the script early.</summary>
    protected Task CallAsync(string function, params object?[] arguments) =>
        runScript(this, $"window.naqelHost && window.naqelHost.{function}({string.Join(", ", arguments.Select(argument => JsonSerializer.Serialize(argument, Json)))});");
}
