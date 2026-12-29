using System.Text.Json;
using Microsoft.Data.Sqlite;
using Naqel.Application;
using Naqel.Client;
using Naqel.Contracts;
using Naqel.Files;
using Naqel.Manager.Tests.Fakes;
using Naqel.Plugins;
using Naqel.Storage;

namespace Naqel.Server.Tests;

// The contracts: where kept secrets may go
public sealed partial class NaqelContractTests
{
    [Fact]
    public async Task A_locations_secrets_never_go_to_another_server_than_they_were_given_for()
    {
        var used = new List<string>();
        var remote = new BuiltInPlugin("test.remote", registry => registry.AddStorageKind(new StorageKind("remote", "Remote",
        [
            new SettingDefinition("url", "URL", SettingKind.Text) { Required = true, IsAddress = true },
            new SettingDefinition("port", "Port", SettingKind.Number) { Default = "22", IsAddress = true },
            new SettingDefinition("password", "Password", SettingKind.Secret)
        ], settings =>
        {
            used.Add($"{settings["url"]} {settings.GetValueOrDefault("password") ?? "none"}");
            return new FileStorage(Downloads);
        })));
        var naqel = await StartAsync(builtIns: remote);
        static Dictionary<string, string> At(string url, params (string Key, string Value)[] more) => new(more.Select(each => KeyValuePair.Create(each.Key, each.Value))) { ["url"] = url };
        await naqel.Locations.AddAsync(new AddLocationRequest("dav", "remote") { Settings = At("https://nas.test/dav", ("password", "s3cret")) }, Token);

        // Another folder of the same server, however it's written, keeps it
        await naqel.Locations.UpdateAsync("dav", new UpdateLocationRequest { Settings = At("https://NAS.test:443/other", ("port", "22")) }, Token);
        Assert.Equal("https://NAS.test:443/other s3cret", used[^1]);

        used.Clear();
        foreach (var elsewhere in new[] { At("https://evil.test/dav"), At("http://nas.test/dav"), At("https://nas.test:8443/dav"), At("https://nas.test/dav", ("port", "2222")) })
        {
            Assert.Equal("settings.secretAgain", await KeyOfAsync(() => naqel.Locations.UpdateAsync("dav", new UpdateLocationRequest { Settings = elsewhere }, Token)));
            Assert.Equal("settings.secretAgain", await KeyOfAsync(() => naqel.Locations.TestSettingsAsync(new TestLocationRequest("remote") { Name = "dav", Settings = elsewhere }, Token)));
        }
        Assert.Empty(used);

        // Given again, or given as none, it goes there
        await naqel.Locations.UpdateAsync("dav", new UpdateLocationRequest { Settings = At("https://new.test/dav", ("password", "another")) }, Token);
        var without = await naqel.Locations.UpdateAsync("dav", new UpdateLocationRequest { Settings = At("https://newer.test/dav", ("password", "")) }, Token);
        Assert.Equal(["https://new.test/dav another", "https://newer.test/dav none"], used);
        Assert.Empty(without.Secrets);
    }

    [Fact]
    public async Task An_entrys_secrets_never_go_to_another_server_than_they_were_given_for()
    {
        var sent = new List<string>();
        var hooks = new BuiltInPlugin("test.hooks", registry =>
        {
            registry.AddEntryKind(new EntryKind("hook", "Hook",
            [
                new SettingDefinition("url", "URL", SettingKind.Text) { Required = true, IsAddress = true },
                new SettingDefinition("signs", "Signs", SettingKind.Boolean) { Default = "true" },
                new SettingDefinition("token", "Token", SettingKind.Secret) { VisibleWhen = new SettingCondition("signs", ["true"]) }
            ]));
            registry.AddAction(new PluginAction("test", "Test") { EntryKind = "hook" }, (values, _) =>
            {
                sent.Add($"{values["url"]} {values.GetValueOrDefault("token")}");
                return Task.FromResult("Sent");
            });
        });
        var naqel = await StartAsync(builtIns: hooks);
        var hook = await naqel.Plugins.AddEntryAsync("test.hooks", new AddPluginEntryRequest("hook", "Mine")
        {
            Settings = new Dictionary<string, string> { ["url"] = "https://hooks.test/a", ["token"] = "s3cret" }
        }, Token);

        var elsewhere = new Dictionary<string, string> { ["url"] = "https://evil.test/a" };
        Assert.Equal("settings.secretAgain", await KeyOfAsync(() => naqel.Plugins.RunActionAsync("test.hooks", "test", new RunPluginActionRequest { EntryKind = "hook", EntryId = hook.Id, Settings = elsewhere }, Token)));
        Assert.Equal("settings.secretAgain", await KeyOfAsync(() => naqel.Plugins.UpdateEntryAsync("test.hooks", hook.Id, new UpdatePluginEntryRequest("Mine") { Settings = elsewhere }, Token)));
        Assert.Empty(sent);

        await naqel.Plugins.RunActionAsync("test.hooks", "test", new RunPluginActionRequest { EntryKind = "hook", EntryId = hook.Id, Settings = new Dictionary<string, string> { ["url"] = "https://hooks.test/b" } }, Token);
        Assert.Equal(["https://hooks.test/b s3cret"], sent);
        // Where the token no longer applies, it's gone, so there's none to give again
        var unsigned = await naqel.Plugins.UpdateEntryAsync("test.hooks", hook.Id, new UpdatePluginEntryRequest("Mine") { Settings = new Dictionary<string, string>(elsewhere) { ["signs"] = "false" } }, Token);
        Assert.Empty(unsigned.Secrets);
    }
}
