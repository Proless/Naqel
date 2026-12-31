# Writing a plugin

A plugin is a .NET class library that adds something to Naqel: a site, a protocol, a kind of storage, a service that's told about transfers. This guide makes a small one that works, then says what else a plugin can do. You need the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) and a Naqel to try it in.

- [Start from the template](#start-from-the-template)
- [Try it](#try-it)
- [How it works](#how-it-works)
- [What a plugin can add](#what-a-plugin-can-add)
- [Settings](#settings), [engines](#engines), [what the user sees](#what-the-user-sees), [translations](#translations)
- [Testing](#testing)
- [Sharing it](#sharing-it)
- [Versions](#versions)

## Start from the template

```bash
dotnet new install Naqel.Templates
dotnet new naqel-plugin --name Acme.GitHub --title "GitHub files" --authors "Acme"
cd Acme.GitHub
dotnet test
```

> `Naqel.Templates`, `Naqel.Plugins.Testing` and `Naqel.Plugins` come to nuget.org with Naqel's next release. Until then, make them from a clone of the repository, and have NuGet look there:
>
> ```bash
> dotnet build Naqel.slnx
> dotnet pack Naqel.slnx --no-build --configuration Debug --output artifacts/nuget
> dotnet nuget add source "$PWD/artifacts/nuget" --name naqel-dev
> dotnet new install Naqel.Templates@0.4.0-dev
> ```

| In the folder | What it is |
|---|---|
| `src/Acme.GitHub` | The plugin: its project, two classes and its German |
| `tests/Acme.GitHub.Tests` | Its tests, which need no Naqel |
| `.github/workflows/plugin.yml` | What builds, tests and [releases](#sharing-it) it on GitHub |

It's a whole plugin: paste a link to a file's page on GitHub, or to a repository, and Naqel transfers the file, or the repository as a ZIP file.

## Try it

1. `dotnet build`
2. In Naqel, choose *Settings* › *Plugins* › *Add plugin* › *Install from folder*, and `src/Acme.GitHub/bin/Debug/net10.0`. For a server on another computer, install the package instead, which `dotnet pack` makes.
3. Paste `https://github.com/Proless/Naqel` in *New transfer*.

After a change, build and install it again. The same version may be installed any number of times, and it loads at once.

To debug it, attach your debugger to the running `Naqel`, or `Naqel.Server`, and set a breakpoint in the plugin.

## How it works

The plugin's class says what it adds. Naqel makes one and calls `Register` once, as it loads the plugin:

```csharp
public sealed class Plugin : INaqelPlugin
{
    public void Register(IPluginRegistry registry, IPluginContext context)
    {
        registry.AddSettings(new SettingSet([ /* "Repositories as ZIP files", a Boolean */ ]));
        registry.AddResolver(new TransferResolver { Sources = new GitHubResolver(context.Settings, context.Localizer) });
    }
}
```

`context` is what Naqel gives it: its settings, its entries, the user's accounts, the transfers, a localizer, and a `DataDirectory` of its own.

The resolver does the work. `CanResolve` is asked for every link the user pastes, so it only looks at the link, and never at the network: a plugin that takes longer than ten seconds to answer is left out until it does. `ResolveAsync` says what a link leads to. Here that's another link, which Naqel resolves in turn, so its own HTTP does the transfer:

```csharp
Resolved next = new ResolvedReference(new Uri($"https://github.com/{file}"));
```

A resolver can also yield files, with names and lengths, each with a source of its own. Resolving is how *New transfer* shows a link too, so leave what costs something to the source.

What fails is a `TransferException`, with a message for the user in Naqel's language, and whether trying again can help (`isTransient`).

The project says what Naqel shows of it:

```xml
<NaqelPlugin>true</NaqelPlugin>
<Version>1.0.0</Version>
<Title>GitHub files</Title>
<Description>Files and repositories on GitHub as sources, by the links of their pages.</Description>
<Authors>Acme</Authors>
<NaqelPluginCategory>file-host</NaqelPluginCategory>
```

`NaqelPlugin` has the build write the plugin's manifest, `plugin.json`, from these, and `dotnet pack` pack it as Naqel installs it. `PackageProjectUrl` and `PackageLicenseExpression` are shown too. The id is `PackageId`, which is the project's name unless you set it. Choose it well: it names the plugin for good. A plugin that runs only on Windows or only on Linux says so with `NaqelPluginOnlyOn`, `windows` or `linux`, and isn't installed on the other. One that uses [the user's website accounts](#what-a-plugin-gets) says so with `NaqelPluginUses`, which Naqel shows before it's installed.

## What a plugin can add

Everything is in the package `Naqel.Plugins`, whose XML docs say the details. What a transfer is, such as a source or a resolver, is in `Naqel.Abstractions`, which comes with it. Register with:

| To add | Use | Example |
|---|---|---|
| A site or a protocol | `AddResolver` with a `TransferResolver` without a name. Its `Role` says when it's asked: sites before protocols | [Real-Debrid](../../plugins/real-debrid) |
| A service the user chooses for a link | `AddResolver` with a name, for links, destinations or both | [Real-Debrid](../../plugins/real-debrid) |
| A kind of storage for locations | `AddStorageKind`. Its `Prepare` can have the user confirm a value first (`SettingConfirmationException`), such as a host key | [SFTP](../../plugins/sftp) |
| A program or library that transfers by itself | `AddEngine` with an `ITransferEngine` | [BitTorrent](../../plugins/bittorrent), [yt-dlp](../../plugins/yt-dlp) |
| Something that follows transfers | `AddObserver` with an `ITransferObserver` | [Webhook](../../plugins/webhook) |
| Signing in to a service | `AddAccountProvider` with an `IAccountProvider` | [Real-Debrid](../../plugins/real-debrid) |
| A page in the side bar | `AddPage` with a `PluginPage` | [Real-Debrid](../../plugins/real-debrid) |
| Work that goes on all the time | `AddBackgroundWork`. It starts once Naqel is ready, and has to end soon after its token is canceled | |

Prefer a resolver to an engine wherever the content comes over a protocol Naqel knows: then Naqel's own engine does the parallel parts, the retries, the speed limits and going on after a restart.

A plugin may be unloaded while Naqel runs. If its class is `IAsyncDisposable`, it's disposed then. Close what you opened, and keep nothing in static fields.

## What a plugin gets

`Register` gets an `IPluginContext`, which is all of Naqel a plugin can use:

| Of the context | What it's for |
|---|---|
| `Settings`, `Entries` | What the user set ([settings](#settings)) |
| `Downloads` | Files over HTTP, for a service that hands out links to them: `Downloads.SourceOf(link, options)` is a source with Naqel's parallel parts and resuming. Its options have headers to send, a name, and a way to get a new link once one expires. Where the user is signed in to the link's website, Naqel signs in, and your plugin doesn't see it |
| `Accounts` | The accounts and tokens of the services your plugin signs in to with `AddAccountProvider`, and of no others |
| `Websites` | The websites the user is signed in to, with their cookies or a password, for a plugin that needs the sign-in itself, such as for a program it runs. Only with `<NaqelPluginUses>website-accounts</NaqelPluginUses>` in its project |
| `Transfers` | The transfers there are, and adding one |
| `DataDirectory` | A folder of its own, which stays when the plugin is updated |
| `Localizer`, `Environment` | Its messages in the user's language, and Naqel's version and language |
| `Manifest` | What it says about itself |

For a service's API, use an `HttpClient` of your own. **Send a website's sign-in only to that website**: `WebsiteSignIn.IsFor(link)` says whether it's for a link, and never keep or log one. Give back the cookies a site renewed with `Websites.RenewAsync`; `CookiesFile` reads and writes them as programs do, in `cookies.txt`. A resolver that only finds out where a file is needs no download at all: it answers with a `ResolvedReference` to the link, as the template does.

## Settings

| For | Use |
|---|---|
| Values the user sets | `AddSettings` with a `SettingSet` of `SettingDefinition`s, and a check of them together where they depend on each other. Read them from `context.Settings` each time, as they change while Naqel runs |
| Many of them | `AddSettingGroup`, and each setting's `Group` |
| Something there can be several of, such as webhooks | `AddEntryKind`, and `context.Entries` |
| A button, such as *Send a test notification* | `AddAction`. It gets the values as they're typed, saved or not |

Naqel makes a page of them. A setting with a password or a token is a `Secret`: it's kept encrypted and never shown again. **Mark the settings that say which server a secret is for with `IsAddress`**, such as its URL, host or port. Naqel then asks for the secret again when one of them changes, rather than send it to another server.

## Engines

An engine runs whole transfers itself. What to know beyond the XML docs:

- **What it's asked first:** `InspectAsync` looks at a link in *New transfer* and answers with a view of it, including fields and items to choose from. Settings of a single transfer are its `TransferSettings`.
- **Where to save:** ask `IEngineHost.PlaceAsync` once you know what the transfer holds and before saving anything, as the user can have rules for it.
- **How to save:** `IEngineHost.OpenFilesAsync` gives an `ITransferFiles`. Work in its `WorkFolder` and save each whole file with `SaveAsync`, into any kind of storage, or write into the storage yourself and say so with `AddAsync`. Naqel then knows the files, to delete them with the transfer or to find them where the user moves them.
- **While it runs:** `IEngineTransfer.GetViewAsync` shows more than progress, such as a torrent's peers. The details ask every two seconds, so answer from what's at hand.

## What the user sees

A plugin never says how something looks, only what it is, as each app draws it its own way, on a wide screen or a phone. Pages, inspected links, running transfers and prompts are all a `PluginView`: a title, a picture, facts, and blocks.

| Block | What it is | Where |
|---|---|---|
| `TextBlock`, `NoticeBlock`, `FactsBlock` | A text, a notice (info, warning or danger), facts | everywhere |
| `FieldsBlock` | Settings to fill in | links, pages, prompts |
| `ItemsBlock` | A list or a tree to choose from, such as a torrent's files | links |
| `TableBlock` | Rows and columns | transfers, pages |
| `GroupBlock` | Blocks under a title | transfers |
| `ActionsBlock` | Buttons, which can ask first (`Confirm`) or copy a text (`Copies`) | pages, prompts |

**A page** answers each `PageRequest` with a `PageResponse`: the view, links for *New transfer*, and what happened. It never adds transfers itself. Refuse what's typed with an `ArgumentException`.

**A prompt** asks the user something while a transfer runs or an account signs in, instead of failing: `IUserPrompt.PromptAsync`, from `IEngineHost.PromptFor`, the `TransferContext` or `IAccountProvider.SignInAsync`. It answers with the button and what's typed, or `null` if the user declined.

## Translations

The English is in the code. Other languages are `locales/<language>.json`, such as `de.json` or `ar.json`, in [ICU MessageFormat](https://unicode-org.github.io/icu/userguide/format_parse/messages/), nested by the ids you gave things. What has no translation shows in English.

| Text | Key |
|---|---|
| The plugin's description | `description` |
| A setting | `settings.<key>.title`, `.description`, `.choices.<value>` |
| A group of settings | `settingGroups.<key>.title`, `.description` |
| A kind of entry | `entryKinds.<kind>.title`, `.description`, and its `.settings.<key>.…` and `.actions.<key>.…` |
| An action | `actions.<key>.title`, `.description` |
| A setting of one transfer | `transferSettings.<key>.…` |
| An engine | `engines.<name>.title` |
| A fact | `facts.<key>.title`, `.values.<text>` |
| A page | `pages.<key>.title`, `.description`, `.fields.<field>.…`, `.actions.<action>.title`, `.confirm` |
| A group or a table in a view | `groups.<key>.title`; `tables.<key>.title`, `.empty`, `.columns.<column>.title`, `.columns.<column>.values.<text>` |
| A notice | `<key>.title`, `<key>.text` |
| A prompt | `<key>.title`, `.fields.<field>.…`, `.actions.<action>.title` |
| What the code says itself, such as an error | `messages.<key>`, through `context.Localizer.Format(key, english, …)` |

## Testing

`Naqel.Plugins.Testing` has a Naqel that's only for tests, in memory and for any test framework:

```csharp
await using var naqel = new FakeNaqel();
naqel.Settings["repositories"] = "false";
naqel.Register(new Plugin());

Assert.False(naqel.Resolvers[0].Sources!.CanResolve(new Uri("https://github.com/acme/tools")));
```

| Of `FakeNaqel` | What it's for |
|---|---|
| `Settings`, `Entries`, `Accounts`, `Transfers`, `Downloads`, `Environment` | What the plugin finds in Naqel, for the test to set |
| `Resolvers`, `Engines`, `StorageKinds`, `Observers`, `Pages`, … | What the plugin registered |
| `CheckSettings`, `CheckEntry` | Whether values would be accepted |
| `RunActionAsync`, `ShowPageAsync` | Pressing its buttons and opening its pages |
| `FindTranslationProblems` | Every text that a language lacks, or has for nothing. Name the messages, facts and other texts that only your code knows in its `PluginTexts` |

Fake the service itself with an `HttpMessageHandler` of your own.

## Sharing it

`dotnet pack --output artifacts` makes a NuGet package with the plugin and every library it uses. Anyone can install that file with *Install from file*. To have it listed under *Add plugin* in everyone's Naqel, publish it on nuget.org. It's found there by its package type, `NaqelPlugin`, whatever its id.

The template brings a GitHub workflow that does both, `.github/workflows/plugin.yml`. It builds and tests every push. To release a version, set it in the project, commit it, and push a tag with it:

```bash
git tag v1.0.0
git push origin v1.0.0
```

The package is then a file of a release on GitHub. For nuget.org too, set this up once, with no key to keep:

1. On nuget.org, under *Trusted Publishing* in your account's menu, add a policy with your repository's owner and name, and the workflow `plugin.yml`.
2. On GitHub, in the repository's *Settings* › *Secrets and variables* › *Actions* › *Variables*, add `NUGET_USER` with your profile name on nuget.org.

Without GitHub, push the package yourself:

```bash
dotnet nuget push artifacts/Acme.GitHub.1.0.0.nupkg --source https://api.nuget.org/v3/index.json --api-key <your key>
```

A company or a group can also keep its plugins to itself, in any NuGet feed or a folder with packages that each Naqel has among its *Plugin sources*.

Before you share one:

- Set `PackageProjectUrl` and `PackageLicenseExpression`, so people can see whom they trust. A plugin runs with all of Naqel's rights.
- Don't start its id with `Naqel.`, which is for Naqel's own.
- Keep to the terms of the sites it's for. Naqel doesn't get around copy protection.

### Categories

`NaqelPluginCategory` is what the plugin is mostly for. Plugins are listed by it, and any other value fails the build.

| Category | Shown as | For plugins that |
|---|---|---|
| `protocol` | Protocols | add a way to transfer, such as FTP, tus or Usenet |
| `media` | Media | get videos, music, podcasts or pictures from sites |
| `file-host` | File hosts | transfer from file hosts, or through a service for them |
| `storage` | Storage | add a kind of storage for locations, such as FTP or S3 |
| `search` | Search | have a page to find something to transfer |
| `automation` | Automation | add transfers by themselves, such as links another program hands over |
| `notification` | Notifications | tell the user or a service what happened |
| `integration` | Integrations | connect Naqel to another app, such as a media server |

Without one it's listed as *Uncategorized*.

## Versions

The plugin's version is yours, and has nothing to do with Naqel's. Raise it with each release, so Naqel offers the update.

Which Naqel it runs on is decided by the version of `Naqel.Plugins` it's built against, which the build records. It runs with the same major version that's no older: built against 3.1, with 3.1 and 3.4, but not with 3.0, which may lack something it uses, nor with 4.0. So refer to the oldest version that has what you need, and publish a new version of the plugin for each new major one.

`Naqel.Plugins`, with `Naqel.Abstractions`, is all a plugin shares with Naqel, so its reference has `ExcludeAssets="runtime"`. Every other library comes along in the plugin's own folder, in the version you built and tested with. A plugin that needs a library it doesn't bring isn't loaded, even if Naqel has that library itself. The app's own parts, such as `Naqel.Core`, aren't for plugins, and a plugin that references one doesn't build. Until Naqel's first stable release, the contracts may change with any release.
