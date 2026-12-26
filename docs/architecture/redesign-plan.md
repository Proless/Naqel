# Redesign plan

**Status: approved on 2026-12-25. What's built is in the [steps](#6-steps).**

This is phase 20 of the [phases](app.md#8-phases). It started as a new look for the web UI and now also changes the plugin contracts, the server's API and the words Naqel uses. The names come first, so the new UI is built on the final ones.

Once the phase is done, its result goes into [app.md](app.md), the [SRS](../requirements/srs.md) and the [UI design guide](../guides/ui-design.md), and this file is deleted.

## 1. What's decided

| Topic | Decision |
|---|---|
| Design | One modern design, in light and dark. *Kufic ledger* and *Plain* are removed, and with them the choice of a design |
| Look | A tinted page, each group on a raised sheet, its heading strip in a light tint of the group's colour |
| Logo | The new one: three bars filling up |
| Transfers page | Four groups instead of filters by state: *Needs attention*, *In progress*, *Queue*, *Completed* |
| Failed transfers | Under *Needs attention*. Those that failed at the same site for the same reason are one row, with one button for all |
| Paused transfers | In *Queue* |
| Seeding torrents | In *Completed* |
| Order of the queue | Can't be changed by hand |
| Every transfer | The page is about transfers, never about downloads alone: each shows its type, where it's from and where it goes |
| Navigation | Plugins, accounts and access move into *Settings*; the locations are in the side bar |
| Asking the user | *Prompt* and *response* replace *question*, *answer* and *interaction* everywhere |
| Plugin categories | A plugin names its category from a fixed list, and the UI groups by it. One that names none, or an unknown one, is under *Uncategorized* |

## 2. Prompt and response

| Where | Now | New |
|---|---|---|
| Plugin contracts | `IInteraction.AskAsync` | `IUserPrompt.PromptAsync` |
| | `InteractionRequest`, its `Answers` | `PromptRequest`, its `Responses` |
| | `InteractionAnswer` | `PromptResponse` |
| | `IEngineHost.InteractionFor` | `IEngineHost.PromptFor` |
| | `JobContext.Interaction` | `JobContext.Prompt` |
| | `PageAnswer` | `PageResponse`, to go with `PageRequest` |
| | `JobState.NeedsAttention` | `JobState.AwaitingResponse` |
| App contracts | `INaqel.Interactions`, `IInteractionOperations` | `INaqel.Prompts`, `IPromptOperations` |
| | `AnswerAsync`, `InteractionInfo` | `RespondAsync`, `PromptInfo` |
| | `InteractionAsked`, `InteractionEnded` (events) | `PromptOpened`, `PromptClosed` |
| Manager | `Interactions`, `PendingInteraction`, `Asker`, `AttentionChange` | `Prompts`, `PendingPrompt`, `UserPrompt`, `PromptChange` |
| API | `GET /api/v1/interactions` | `GET /api/v1/prompts` |
| | `POST /api/v1/interactions/{id}/answer` | `POST /api/v1/prompts/{id}/response` |
| Web UI | `stores/questions.ts`, `QuestionDialog.vue`, messages `questions.*` | `stores/prompts.ts`, `PromptDialog.vue`, messages `prompts.*` |
| Plugin translations | `questions.<key>` | `prompts.<key>` |
| Shown to the user | *Answer* | *Respond* |
| | *Needs your answer*, *Naqel needs your answer* | *Response required* |
| | *This question was already answered* | *Already responded* |

The state gets a name of its own because *Needs attention* is now the group, which also has the failed transfers.

In the glossary, *prompt* and *response* become terms, and *question*, *answer* and *interaction* go into their *Avoid* columns. The Arabic and German words for them are drafts, as all are until a native speaker reviews them.

## 3. Plugin categories

| Id | Shown as | For plugins that | Today |
|---|---|---|---|
| `protocol` | Protocols | add a way to transfer, such as FTP, tus or Usenet | HTTP, BitTorrent |
| `media` | Media | get videos, music, podcasts or pictures from sites | yt-dlp |
| `file-host` | File hosts | download from file hosts, or through a service for them | Real-Debrid |
| `storage` | Storage | add a kind of storage for locations, such as SMB or S3 | SFTP, WebDAV |
| `search` | Search | have a page to find something to transfer | |
| `automation` | Automation | add transfers by themselves, such as links another program hands over | |
| `processing` | Processing | do something with files once they're transferred, such as unpacking or a virus scan | |
| `notification` | Notifications | tell the user or a service what happened | ntfy, Gotify, Webhook |
| `integration` | Integrations | connect Naqel to another app, such as a media server or a home automation system | |
| none | Uncategorized | name no category, or one Naqel doesn't know | |

- **One category for each plugin,** the one it's mostly for. yt-dlp also has a search page, but it's *Media*.
- **The approved group *Protocols and sites* is split** into *Protocols*, *Media* and *File hosts*, as it would grow the most.
- **A category without a plugin isn't shown.** The order is the table's, with *Uncategorized* last.
- **Automation and Processing are for other people's plugins.** Naqel itself still neither follows feeds nor processes files ([out of scope](../requirements/srs.md#7-out-of-scope)), but the plugin contracts allow both.
- **Extending the list** later is an addition to the contracts, so it raises their minor version and leaves existing plugins alone.

### How a plugin says it

```xml
<PropertyGroup>
	<NaqelPlugin>true</NaqelPlugin>
	<NaqelPluginCategory>storage</NaqelPluginCategory>
</PropertyGroup>
```

NuGet has no field for data of our own, but a package's tags take any word, and a search returns them. Naqel already says this way which contracts a plugin is built against. So the build targets write the category to two places:

| Where | What | Read for |
|---|---|---|
| `naqel-plugin.json` | `"category": "storage"` | installed plugins |
| the package's tags | `naqel-category-storage` | plugins found in a source, without downloading them |

- **In the build:** a category that isn't in the list fails the build and names those that are. None at all is allowed.
- **In Naqel:** an unknown category is never an error, only *Uncategorized*.
- **In the contracts:** `PluginManifest.Category` is text rather than an enum, so an unknown one can still be read. The known ones are constants in `PluginCategories`. `PluginInfo` and `PluginPackage` have it too.
- **The list exists twice,** in C# and in the build targets, so a test compares them.

The contracts are at 2.0.0, which isn't released yet, so neither this nor the renames raise the version again.

## 4. Other names and texts

I read every public name in `Naqel.Abstractions` and `Naqel.Contracts`, and the texts of the web UI, the desktop app and the plugins. These stand out. Everything not listed stays as it is.

### In the code

| Now | New | Why |
|---|---|---|
| `Takes`, `TakesByItself`, `TakersOf` | `CanHandle`, `HandlesAutomatically`, `FindHandlers` | *Can handle* is the usual .NET wording |
| `AnyLink` | `AcceptsAnyLink` | Says what it is without its comment |
| `ShownWhen` | `VisibleWhen` | The usual name for a field shown only under a condition |
| `JobToAdd` | `NewJob` | A noun, as the other records have |
| `KeepFileAsync`, `KeptFile`, `KeptFiles` | `StoreFileAsync`, `StoredFile`, `StoredFiles` | *Store* is the usual word for keeping a file |
| `HandOver`, `HandOverToEngines` | `FollowUp`, `StartFollowUps` | A transfer that starts from a completed one, such as a torrent from its torrent file |
| `ILinkReader.ReadAsync(link, most)` | `ReadAsync(link, maxBytes)` | Says what the number counts |

### In the UI

| Now | New |
|---|---|
| The location itself | None |
| Used before | Recent |
| What it shows | Sections |
| Looking at the link… | Analyzing the link… |
| {resolver} found nothing there: {reason} | No results from {resolver}: {reason} |
| As in the settings | Default |
| By your rules | Use rules |
| Leave out {name} | Remove {name} |
| Downloads save to | Default location |
| Nothing to set | No settings |
| Nothing to show now. | No data |
| Not known | Unknown |
| Done (a part's state) | Completed |
| {name} works, {name} doesn't work | Connection successful, Connection failed |
| Its location doesn't exist anymore | Location not found |
| The two passwords aren't the same. | The passwords don't match. |
| There's already something at {path} | {path} already exists |
| There's no {path} in location {name} | {path} not found in location {name} |
| The location couldn't do it: {reason} | The operation failed: {reason} |
| Couldn't ask the location how much room it has: {reason} | Couldn't get the free space: {reason} |
| At most {most} links at once | Maximum of {most} links at once |

### In the plugins

| Plugin | Now | New |
|---|---|---|
| yt-dlp | Pick the formats | Choose the formats |
| | Go easy on YouTube | Limit requests to YouTube |
| | Plays everywhere (a preset) | Maximum compatibility |
| | As the site plays it | Default |
| | All that's known of it (JSON) | Metadata (JSON) |
| | Keep beside it | Save as separate files |
| | That isn't a video's link | Not a video link |
| | Those aren't cookies. | Invalid cookies. |
| | The preset it was added with is gone | The preset no longer exists |
| | The sign-in to {account} is gone | The account {account} no longer exists |
| Real-Debrid | I've allowed it | Continue |
| | Real-Debrid doesn't have your answer yet. | Real-Debrid hasn't confirmed the code yet. |
| | The torrent waits for its turn at Real-Debrid | Queued at Real-Debrid |
| | This is larger than Real-Debrid takes | Larger than Real-Debrid allows |
| | This isn't a torrent Real-Debrid can read | Real-Debrid can't read this torrent |
| | Nobody shares this torrent anymore, so Real-Debrid can't download it | This torrent has no seeds, so Real-Debrid can't download it |
| BitTorrent | There's no torrent file {file} | Torrent file {file} not found |
| | This torrent is a transfer already | This torrent has already been added |

## 5. The new UI

| Page | What it has |
|---|---|
| Frame | A side bar with *Transfers*, the plugins' pages, the locations with their free space, and *Settings*. On a phone, a bar at the bottom with *New transfer* above it |
| Transfers | A bar with *From*, *To* and *New transfer*, then the four groups. The running transfers show their real parts as their progress. Filters by name, type and location, over every group |
| One group | All its transfers in a table, with several to select and act on together |
| New transfer | Opens in the page, not in a dialog. *From* takes links and files, *To* a location or an upload link; what's given decides whether each is a download, an upload or a copy |
| Details | A panel beside the list: progress and parts, *Overview*, *Limits*, *Labels*, and the tabs an engine brings, such as a torrent's peers |
| Settings | *Transfers*, *Plugins* by category, *Accounts*, *Access*, *Appearance* with light and dark only, *Language*, *About* |
| First run | *No transfers yet*, the same bar, and what each type of transfer is |

A location's files, the plugins' pages, *Sign in* and *About* get the new look without a new layout.

### What the server needs for it

| Need | Why | How |
|---|---|---|
| Actions on several transfers | Pausing or removing sends one request for each transfer today, so 312 for *Select all 312* | `PauseManyAsync`, `ResumeManyAsync` and `RemoveManyAsync` in the contracts, one request each, saying for each transfer that couldn't be why |
| The last five minutes of the total speed | Otherwise the speed graph starts empty each time the page opens | Kept in memory only, written with the progress reports, so an idle server stays idle |
| Free space in the side bar | Every location is asked, also remote ones | Asked when the page opens and after a transfer completes, at most every five minutes for each location. The server keeps the last result |

### Long lists

- The page of groups shows the first few of each group and *Show all*. With more than five running, each running transfer takes one line.
- A group's table draws only the rows in view, with what Nuxt UI already brings, so there's no new dependency.
- The server sends all transfers at once today. The target: with 5,000 transfers, the page opens in under two seconds and scrolls without a visible delay. If the measurement misses it, the completed ones are loaded in pages.

### Dependencies

| | Package | Licence |
|---|---|---|
| Added | `@fontsource-variable/funnel-display`, `@fontsource-variable/funnel-sans` | OFL-1.1, as today's fonts |
| Removed | `@fontsource-variable/reem-kufi`, `@fontsource-variable/martian-mono` | |

`@fontsource-variable/readex-pro` stays for Arabic. The fonts come with Naqel, so nothing is loaded from Google.

## 6. Steps

Each step is a branch of its own, merged into `main` once it builds and its tests and checks pass. Naqel works after every step, and the test instance is updated with each.

### 20a. Prompt and response (done)

- Rename everything in section 2, with its tests, the glossary, the SRS, the architecture and the plugins' README.
- Make the OpenAPI description, the web UI's types and the public API lists anew.
- **Done when** a search for the old names finds nothing but the glossary's *Avoid* columns and the changelog.

### 20b. Plugin categories (done)

- Add the category to the manifest, the build targets, the package's tags, the catalog, the contracts and the API. Give each plugin that comes with Naqel its category.
- Group the installed and the available plugins by category in today's UI already, so the step can be tried on its own.
- **Tests:** a plugin with a category, without one and with an unknown one, installed and from a source; a build with a wrong category fails; the list in C# and in the build targets is the same.

### 20c. Other names and texts (done)

- Change everything in section 4, in English, Arabic and German, and the glossary with it.
- Correct the example texts in the UI design guide that speak of downloads where transfers are meant, such as *No downloads yet*.
- **Tests:** the catalog test refuses the replaced words that are always wrong.

### 20d. One design (done)

- New tokens for light and dark, the fonts, the logo in the web UI, the desktop app's icon and window, and a page icon, which is missing today.
- Remove *Kufic ledger* and *Plain*, the `designs` folder, the setting, its field in the API and its database column.
- The new frame: side bar, phone bar, and plugins, accounts and access inside *Settings*.
- Every page has the new look after this step, with its old layout.

### 20e. Transfers page (done)

- The four groups, the three kinds of rows, the combined failures, the parts as progress, the speed graph and the details panel.
- The speed history and the free space on the server.
- **Tests:** which state belongs to which group, and what's combined; each type of transfer in each group.

### 20f. Long lists (done)

- A group's table, selecting several, and the actions on several transfers in the contracts, the API and the client.
- Measure with 5,000 transfers and compare with the target. Measured: the page opens in 0.9 seconds, so nothing is loaded in pages; pausing all took 29 seconds, waiting for the disk once for each, and takes 2 since they're kept in one step.

### 20g. New transfer (done)

- The *From* and *To* bar and the panel, for links and files together, with what engines ask, such as a video's quality. It replaces the dialog.
- **Tests:** a download, an upload and a copy, and links and files added in one go.

### 20h. The remaining pages (done)

- *Settings* page by page, first run, *Sign in*, a location's files, the plugins' pages, *About*.

### 20i. Finish

- Rewrite the [UI design guide](../guides/ui-design.md) for the new design, and update the SRS, `app.md`, the READMEs, their pictures and [manual testing](../guides/manual-testing.md). Delete this file.
- Go through every page in English, Arabic and German, in light and dark, at 1440 and 390 pixels, with the keyboard alone, and for contrast.

## 7. Requirements that change

| Requirement | Change |
|---|---|
| FR-INT-01 to FR-INT-03, FR-EVT-01, FR-DSK-03, FR-WEB-05 | Worded with *prompt* and *response* |
| FR-WEB-04 | *Transfers* instead of *downloads* |
| FR-WEB-11 | Groups instead of a filter by state; one bar for downloads, uploads and copies |
| FR-WEB-12 | The new side bar and what's inside *Settings* |
| FR-WEB-15 | Light and dark instead of designs to choose from |
| FR-WEB-16 | A plugin's settings page is reached from its row alone |
| NFR-USA-06 | No longer names the Kufic ledger |
| FR-PLG-22 (new) | A plugin's category, and *Uncategorized* |
| FR-JOB-15 (new) | Actions on several transfers in one step |
| FR-WEB-17 (new) | Combined failures |
| FR-WEB-18 (new) | Long lists, with the target from section 5 |

NFR-PRF-02 stays as it is. Measured in 20d, the web UI's libraries were at 244 KB, not the 195 KB the SRS said, and are at 206 KB without Nuxt UI's dashboard, 6 KB over the 200 KB allowed. In 20f they're at 208 KB; 20i measures again.

## 8. Not part of it

- Changing the order of the queue by hand.
- Following feeds or channels, schedules, and processing files.
- An app for Android, and a combined view of several servers.
- Moving anything over from the old design or the old names: Naqel is still in development.
