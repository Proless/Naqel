using System.Text.Json;
using Naqel.Application;
using Naqel.Contracts;
using Naqel.Manager;
using Naqel.Server.Access;

namespace Naqel.Server.Tests;

/// <summary>
/// The server's errors carry their message's key, which the web UI words from its catalogs'
/// <c>server.&lt;key&gt;</c>: every key is there, with the same English the server says.
/// </summary>
public sealed class ErrorMessagesTests
{
    private static Dictionary<string, string> Catalog(params string[] section)
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder != null && !File.Exists(Path.Combine(folder.FullName, "Naqel.slnx")))
        {
            folder = folder.Parent;
        }
        Assert.NotNull(folder);
        using var json = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder.FullName, "src", "Server", "Naqel.Web", "src", "locales", "en.json")));
        var messages = new Dictionary<string, string>(StringComparer.Ordinal);
        Flatten(section.Aggregate(json.RootElement, (element, name) => element.GetProperty(name)), "", messages);
        return messages;
    }

    private static void Flatten(JsonElement element, string prefix, Dictionary<string, string> into)
    {
        foreach (var property in element.EnumerateObject())
        {
            var key = prefix.Length == 0 ? property.Name : $"{prefix}.{property.Name}";
            if (property.Value.ValueKind == JsonValueKind.Object)
            {
                Flatten(property.Value, key, into);
            }
            else
            {
                into[key] = property.Value.GetString()!;
            }
        }
    }

    [Fact]
    public void Every_error_the_server_names_is_in_the_web_catalog_with_the_same_english()
    {
        var catalog = Catalog("server");
        var english = ErrorMessages.Templates.Concat(AccessErrors.Templates).ToList();

        Assert.Empty(english.Where(message => !catalog.ContainsKey(message.Key)).Select(message => message.Key));
        Assert.Empty(english.Where(message => catalog.TryGetValue(message.Key, out var text) && text != message.Value).Select(message => message.Key));
        // And the catalog has no server message the server doesn't name
        Assert.Empty(catalog.Keys.Except(english.Select(message => message.Key)));
    }

    [Fact]
    public void What_a_transfer_waits_for_is_in_the_web_catalog_with_the_same_english_too()
    {
        var english = new Dictionary<string, string>
        {
            [FileInUse.Key] = FileInUse.Template,
            [MoveErrors.InUseKey] = MoveErrors.InUse,
            [MoveErrors.ChangedKey] = MoveErrors.Changed,
            [DiskErrors.FullKey] = DiskErrors.Full,
            [DiskErrors.TooLargeKey] = DiskErrors.TooLarge,
            [DeviceErrors.AbsentKey] = DeviceErrors.AbsentText,
            [DeviceErrors.ChangedKey] = DeviceErrors.ChangedText,
            ["naqel.locations.missing"] = ErrorMessages.Templates["locations.missing"],
            ["naqel.locations.silent"] = ErrorMessages.Templates["locations.silent"],
            [WorkFolderErrors.FullKey] = WorkFolderErrors.Full,
            [WorkFolderErrors.TooLargeKey] = WorkFolderErrors.TooLarge,
            ["naqel.workFolder.missing"] = ErrorMessages.Templates["workFolder.missing"],
            ["naqel.workFolder.silent"] = ErrorMessages.Templates["workFolder.silent"],
            ["naqel.workFolder.notFound"] = ErrorMessages.Templates["workFolder.notFound"]
        };

        Assert.Equal(english.OrderBy(message => message.Key), Catalog("builtIn", "naqel").Select(message => KeyValuePair.Create("naqel." + message.Key, message.Value)).OrderBy(message => message.Key));
    }

    [Fact]
    public void An_error_says_its_english_with_its_arguments_and_plurals()
    {
        var one = ErrorMessages.Create(NaqelErrorCode.InvalidState, "plugins.inUse", ("name", "HTTP"), ("count", 1), ("links", "https://a.test/x"));
        var two = ErrorMessages.Create(NaqelErrorCode.InvalidState, "plugins.inUse", ("name", "HTTP"), ("count", 2), ("links", "https://a.test/x, https://a.test/y"));

        Assert.Equal("HTTP is used by a running transfer (https://a.test/x). Pause them or wait until they finish, then try again.", one.Message);
        Assert.Equal("HTTP is used by 2 running transfers (https://a.test/x, https://a.test/y). Pause them or wait until they finish, then try again.", two.Message);
        Assert.Equal("plugins.inUse", one.Key);
        Assert.Equal("2", two.Arguments["count"]);
    }
}
