# Glossary

The words Naqel uses for what it shows, one for each thing, the same in every place: in the UIs, their messages and errors, and the docs for people using Naqel. Code and the API keep their own names, which the *In code* column gives where they differ.

- **Use** is the word to write, in English; a word in *Avoid* is never written for that thing in what users read (the code may have it).
- **Arabic** and **German** are the words their translations use. They're drafts until a native speaker has reviewed them, before the first public release.
- A new term goes in here before it goes into the UI.

## Never in the UI

Words and phrases that mean nothing to someone using Naqel, always mean one of the terms below, or are said the usual way instead: *Use rules*, *Default*, *Recent*, *Unknown*, *No results*, *already exists*. The English catalog never has them; `src/Server/Naqel.Web/src/locales/catalog.test.ts` reads this list and fails on any of them.

<!-- never -->
- job, jobs
- task, tasks
- storage location, storage locations
- finished
- log in, log out, login
- add-on, add-ons
- marketplace
- directory, directories
- absolute
- contract, contracts
- subscribe
- question, questions
- interaction, interactions
- catalog
- hand over, handed over
- by your rules
- as in the settings
- used before
- not known
- found nothing
- something at
- not answering
- doesn't answer
- looks like
- left out
- goes to
- as it is
- nothing found
<!-- /never -->

The *Avoid* column of each term is the same for that thing alone: *delete* is avoided for *remove* but is a term of its own, so it's checked by review, not the test.

## Transfers

| Use | Means | Avoid | In code | Arabic | German | For translators |
|---|---|---|---|---|---|---|
| transfer | Moving content from where it is to where it goes: a download, an upload, a copy or a move. Naqel's list of them is *Transfers*. | job, task, item, entry | `JobInfo`, `/api/v1/jobs` | نقل (pl. عمليات النقل) | Übertragung | The general word; never translate it as *download*. |
| New transfer | What starts transfers: the bar *From* something *To* somewhere, and the panel it opens into, with the links and files to transfer, where they go and how. | add download, new download, add links | `stores/new-transfer.ts` | عملية نقل جديدة | Neue Übertragung | |
| download | A transfer from a link to a location, or to a folder on the desktop. | fetch, grab | `'download'` (`TransferType`) | تنزيل | Download | |
| upload | A transfer from a location or a file to a link, or of files of the user's device to anywhere. | publish, send | `'upload'` | رفع | Upload | |
| copy | A transfer from one location to another, or to another folder of one; what it copied stays. | duplicate | `'copy'` | نسخ | Kopie | *Copy to…* in a location's files: نسخ إلى…, Kopieren nach… |
| move | A transfer from one location to another that deletes each original once its copy is there and verified. Also putting a file or folder into another folder of its location, which is done at once and is no transfer. | relocate, cut | `'move'` (`JobInfo.Move`), `MoveAsync` | نقل | Verschieben | *Move to…* in a location's files: نقل إلى…, Verschieben nach… In Arabic it's the word for a transfer too; as a type it stands alone, نقل. |
| this device, your device | What the user has in front of them, whose files a page or an app sends: *this device* where they're chosen there, *your device* in a transfer, which may be looked at from another. | client, local, browser | `IDeviceFileOperations`, `device-files.ts` | هذا الجهاز، جهازك | dieses Gerät, Ihr Gerät | *This computer* is the one the desktop app runs on. |
| Save to this device | What saves files and folders of a location on the device: the browser downloads them, a folder or several as a ZIP file, which is no transfer; the desktop app asks for a folder and saves them there with transfers of its own. | download, export, Save as | `saveToDevice` | حفظ على هذا الجهاز | Auf diesem Gerät speichern | *Download* would be a transfer from a link to a location. |
| type | Whether a transfer is a download, an upload, a copy or a move; the transfers are filtered by it, *All types* unless one is chosen. | direction, way | `typeOf()` | النوع | Typ | |
| link | What a transfer starts from, or goes to in an upload: a web address, a magnet link, a torrent file, a location's path. | URL, reference, address | `reference` | رابط | Link | *URL* only where only a web address will do. |
| destination | Where a transfer saves: a location, and a folder in it. | target, output | `destination` | الوجهة | Ziel | |
| keep both | What a transfer does with a file that's there, unless the settings or *New transfer* say otherwise: it saves beside it, its name with a number, such as `report (1).pdf`. The others are *Replace* and *Fail the transfer*; the choice is *If the file exists*. | rename | `WriteMode.KeepBoth` | الإبقاء على كليهما | Beide behalten | |
| part | A piece of a transfer moved over a connection of its own. | chunk, segment | `JobPart`, `PartState` | جزء | Teil | |
| connection | One of the links to a server a transfer moves its parts over at once. | thread, stream | `MaxConnections` | اتصال | Verbindung | |
| speed limit | The most bytes per second a transfer, or all of them together, may move. | throttle, bandwidth | `MaxBytesPerSecond` | حد السرعة | Geschwindigkeitsbegrenzung | |
| Single transfer, Separate transfers | Whether several files of a link are one transfer, or one each, chosen under *Add as* in *New transfer*. | one for each, split | `asOne`, `asEach` | عملية نقل واحدة، عمليات نقل منفصلة | Eine Übertragung, Separate Übertragungen | |
| label | A word a transfer is tagged with, to find it again, and for rules to go by. | tag, category | `Labels` | وسم | Label | |
| Overview | What there is to know at a glance: on the transfers' page all the groups, beside each group by itself, and in a transfer's details all it has of its own, beside the tabs of what its engine shows of it now, such as a torrent's *Peers*. | General, Summary, Info | `overview` | نظرة عامة | Übersicht | |

## A transfer's states

| Use | Means | Avoid | In code | Arabic | German | For translators |
|---|---|---|---|---|---|---|
| queued | Waiting for its turn, as only so many run at once. | pending, scheduled | `Queued` | في قائمة الانتظار | In der Warteschlange | |
| waiting | Queued to be tried again at a time, as the other side asked to come back later, such as a file host whose limit is used up; it holds no place meanwhile, and *Retry now* tries it at once. | blocked, throttled, delayed | `WaitsUntil` | قيد الانتظار | Wartet | |
| preparing | Finding out what the link holds. | starting, resolving | `Preparing` | قيد التحضير | Wird vorbereitet | |
| checking | Checking what's saved against what was expected. | verifying, validating | `Checking` | قيد التحقق | Wird geprüft | |
| transferring | Moving bytes. | downloading, running | `Transferring` | قيد النقل | Wird übertragen | *Downloading* is wrong for uploads and copies. |
| waiting for your device | In the queue until the device its files are on is there to send them; it then goes on by itself. | offline, disconnected, client | `naqel.deviceFiles.absent` | في انتظار جهازك | Warten auf Ihr Gerät | The device in the user's hands, not a disk. |
| waiting for disk space | In the queue until a disk, or the work folder, has room for it; it then starts by itself. | out of space, disk full | `naqel.disk.full`, `naqel.workFolder.full` | في انتظار توفّر مساحة على القرص | Warten auf Speicherplatz | |
| response required | Waiting for the user's response to a prompt. | blocked, waiting, needs attention | `AwaitingResponse` | الرد مطلوب | Antwort erforderlich | *Needs attention* is the group it's in, with the failed transfers and those that wait for the user's device. |
| paused | Stopped by the user, to go on where it stopped. | stopped, suspended | `Paused` | متوقف مؤقتًا | Pausiert | |
| finishing | Putting a file that's downloaded whole in its place, also from the work folder to where the transfer goes. | saving, moving | `Finishing`, `Saving` | قيد الإنهاء | Wird abgeschlossen | |
| seeding | Done, and sharing what it got with others over BitTorrent. | sharing, uploading | `Seeding` | قيد المشاركة | Wird geteilt | |
| completed | All of it is saved. A transfer *completes*. | finished, done, succeeded | `Completed` | مكتمل | Abgeschlossen | *Done* only closes a dialog. |
| failed | Ended without all of it, with the reason why. | error, broken | `Failed` | فشل | Fehlgeschlagen | |

## The groups of transfers

| Use | Means | Avoid | In code | Arabic | German | For translators |
|---|---|---|---|---|---|---|
| Needs attention | The transfers that wait for the user: those that need a response, and those that failed. | needs you, errors, blocked | `'attention'` (`Group`) | يحتاج إلى انتباه | Handlungsbedarf | |
| In progress | Those at work now: preparing, checking, transferring or finishing. | active, running | `'in-progress'` | قيد التنفيذ | In Bearbeitung | |
| Queue | Those that aren't at work now: queued, waiting to be tried again, or paused. | up next, pending | `'queue'` | قائمة الانتظار | Warteschlange | |
| Completed | Those whose files are all saved, seeding ones among them. | finished, done, history | `'completed'` | مكتمل | Abgeschlossen | |

## What can be done with a transfer

| Use | Means | Avoid | In code | Arabic | German | For translators |
|---|---|---|---|---|---|---|
| pause | Stop it for now. | stop, suspend | `PauseAsync` | إيقاف مؤقت | Pausieren | |
| resume | Go on with a paused one where it stopped. | continue, restart, start | `ResumeAsync` | استئناف | Fortsetzen | |
| retry | Try a failed one again, from where it stopped. | restart, redo | `ResumeAsync` | إعادة المحاولة | Erneut versuchen | |
| remove | Take it off the list; what it saved stays, unless deleted too. | delete, clear | `RemoveAsync` | إزالة | Entfernen | |
| delete | Throw away what was saved, its files. | remove, erase | `deleteData` | حذف | Löschen | For files and data, and what's in the account at Real-Debrid (*Delete from Real-Debrid*). |

## Places

| Use | Means | Avoid | In code | Arabic | German | For translators |
|---|---|---|---|---|---|---|
| location | A place transfers read from and save to, called what the user likes, such as *Films on the NAS*: a folder, or a service's storage. In links it has a short name of its own, made from that, `location://films-on-the-nas/`. | storage location, storage, drive | `LocationInfo` (`Title`, and `Name` in links), `location://` | موقع | Speicherort | |
| placeholder | A name in braces in a folder or file name, such as `{title}`, that stands for what the transfer has. | variable, field, token | `folderNames`, `VideoName` | عنصر نائب (pl. عناصر نائبة) | Platzhalter | |
| default location | Where downloads go when nothing says. | default destination, default folder | `DefaultDestination` | الموقع الافتراضي | Standardspeicherort | |
| rule | Where new transfers of some kind are saved: those with a file type, from a site or with a label. In *New transfer*, *Use rules* is the choice to go by them. | filter, automation, category | `DestinationRule` | قاعدة (pl. قواعد) | Regel | |
| file type | What a file is, by its name: a video, music, a picture, a document, an archive, a program, or another. | kind, category, format | `FileType` | نوع الملف | Dateityp | *Type* alone is a transfer's. |
| Files (of a location) | A location's page, with what's in it, to rename, copy, move and delete. | file manager, browser, explorer | `LocationFilesView` | الملفات | Dateien | |
| trash | Where what's deleted in a location waits, in the location, until it's restored or *deleted permanently*. | recycle bin, bin, wastebasket | `TrashedItem`, `.naqel-trash` | سلة المهملات | Papierkorb | |
| restore | Put something in the trash back where it was. | recover, undelete | `RestoreAsync` | استعادة | Wiederherstellen | *Undo* is only right after deleting. |
| kind of storage | What a location is: a folder, or a service such as a cloud drive. | storage type, provider | `StorageKind` | نوع التخزين | Speicherart | |
| short name (of a location) | What stands for a location in links, such as `films` in `location://films/`; made from its name unless typed as it's added, and kept. | identifier, slug, ID | `LocationInfo.Name` | الاسم المختصر | Kurzname | Its *name* is what the user calls it, and can be changed. |
| path (of a location) | Where its folder is on what holds it, such as `/downloads`. | address, directory | `LocationDetails.Path` | المسار | Pfad | |
| storage (of a location) | What holds a location: a disk, a network share or a server, and its file system or protocol, such as `10.0.0.2:/films (nfs4)` or `nas.example:22 (SFTP)`. | mount, volume, device, file system | `LocationDetails.Backend`, `BackendType` | التخزين | Speicher | |
| not mounted | Of a location or the work folder, that the network share or disk it's on isn't there; its transfers wait. | offline, disconnected, unavailable | `LocationDetails.Missing`, `WorkFolderInfo.Problem` | غير موصول | Nicht eingehängt | *Not responding* where it's there but silent. |
| work folder | Where transfers work that need a real folder, such as a video's while it's downloaded. | temporary folder, temp, cache, scratch, staging | `WorkFolderInfo`, `IJobFiles.WorkFolder` | مجلد العمل | Arbeitsordner | Its *Usage*, `WorkFolderUse`: *When required* or *When space is available*. |
| folder | A folder on a disk, or in a location. | directory | `FileStorage` | مجلد | Ordner | |
| file | One file. | document, item | | ملف | Datei | |

## Engines and plugins

| Use | Means | Avoid | In code | Arabic | German | For translators |
|---|---|---|---|---|---|---|
| engine | What moves a transfer's bytes: Naqel's own, or one a plugin brings, such as BitTorrent. Its transfers are in *Transfers* with all others; its name is in a transfer's details where it isn't the resolver's. | backend, protocol, downloader | `ITransferEngine` | محرّك | Engine | |
| resolver | What gets at what a link leads to, for an engine to move: Real-Debrid, or an engine itself, such as BitTorrent, for the links it takes. Chosen in *New transfer*, or *Automatic*: the first in the order in *Settings* that takes the link. | method, provider, service, handler | `TransferResolver`, `JobResolver` | مُحلِّل (pl. مُحلِّلات) | Resolver | |
| Direct | Naqel's own engine: links, files and copies it moves itself. | Naqel, HTTP | `naqel` | مباشر | Direkt | A name: keep it short. |
| plugin | Something installed into Naqel that adds protocols, sites, kinds of storage, services or engines. | extension, add-on, module | `PluginInfo` | إضافة | Plugin | |
| category (of a plugin) | What a plugin is mostly for, which it says itself, one of a fixed list: *Protocols*, *Media*, *File hosts*, *Storage*, *Search*, *Automation*, *Processing*, *Notifications* or *Integrations*. Plugins are listed by category; one that names none, or one Naqel doesn't know, is *Uncategorized*. | type, group, tag, other | `PluginCategories` | فئة | Kategorie | A transfer has *labels*, not a category. |
| plugin source | A NuGet feed or folder plugins are installed from. What it offers is *Available plugins*, found with *Search plugins*. | repository, registry, catalog | `PluginSources`, `PluginCatalog` | مصدر الإضافات | Plugin-Quelle | |
| page (of a plugin) | A plugin's page of its own in the side bar, after *Transfers*, such as Real-Debrid's, with buttons that ask the plugin, and links it hands to *New transfer*. | screen, panel, tab, app | `PluginPage` | صفحة | Seite | |
| built-in | What comes with Naqel: the plugins it ships with and their folder. | comes with Naqel, bundled | `BuiltIn` | مدمج | Integriert | |
| torrent | What BitTorrent downloads, from a magnet link or a torrent file. | | | تورنت | Torrent | |
| magnet link | A link to a torrent, starting `magnet:`. | magnet URI | | رابط مغناطيسي | Magnet-Link | |
| download link | The direct link Real-Debrid provides for a file in its *Downloads*. | generated link | `ListedDownload.Download` | رابط التنزيل | Download-Link | |
| original link | The link a transfer was added with, first of those *Copy link* offers. | source link, submitted link | `JobInfo.Reference` | الرابط الأصلي | Ursprünglicher Link | |
| direct link | The link a transfer's file itself is read from, such as the one a file host's link leads to, so any program can download it. It may expire. | real link, resolved link, final URL | `SourceLink.IsDirect` | رابط مباشر | Direkter Link | Real-Debrid's own list calls its direct links *download links*. |
| torrent file | A `.torrent` file that says what a torrent holds. | | | ملف تورنت | Torrent-Datei | |
| peer | Another computer sharing the same torrent. | client, node | `Peers` | قرين (pl. أقران) | Peer | |
| seed | A peer that has all of a torrent, and only shares it. | seeder, host | `Seeds` | بذرة (pl. بذور) | Seed | |
| tracker | A server that tells a torrent's peers about each other; a torrent's details list its trackers and whether each works. | announcer | `trackers` | متتبع (pl. متتبعات) | Tracker | |
| info hash | What a torrent is known by, the same for every peer, in its details. | hash, ID | `infoHash` | بصمة المعلومات | Info-Hash | Keep it as BitTorrent clients call it. |
| yt-dlp | The engine, and its plugin, that downloads videos and their sound from sites such as YouTube, with the program yt-dlp, which it fetches itself. | Video, YouTube, media | `ytdlp`, `Naqel.Plugin.YtDlp` | yt-dlp | yt-dlp | A name: don't translate it, and keep it in lower case. |
| Real-Debrid | The service, and its plugin, that downloads files from file hosts through the user's account there. | debrid, RD | `real-debrid`, `Naqel.Plugin.RealDebrid` | Real-Debrid | Real-Debrid | A name: don't translate it. |
| file host | A site that keeps files for others to download, such as 1fichier. | hoster, one-click host, provider | `Hosters` | موقع استضافة ملفات | Filehoster | German says *Filehoster*. |
| remote traffic | What Real-Debrid calls downloads to a server or a VPN, which it counts apart. | server mode, proxy | `remote` | حركة البيانات عن بُعد | Remote-Traffic | As Real-Debrid calls it. |
| Added, Not added | Whether an item in the Real-Debrid account has a transfer in Naqel that goes through Real-Debrid, completed ones too, on its page. | in Naqel, imported, synced | `AccountPage` | مُضاف، غير مُضاف | Hinzugefügt, Nicht hinzugefügt | |
| Torrents, Downloads | The two lists of the Real-Debrid account on its page, as Real-Debrid's site names them. | entries, files | `AccountPage` | ملفات التورنت، التنزيلات | Torrents, Downloads | *Downloads* only for that list; Naqel's own are transfers. |
| preset | How yt-dlp downloads and saves a video, chosen at once in *New transfer*: Naqel's own, *Music*, *Maximum compatibility* and *Archive*, or the user's. | profile, template, mode | `Preset` | إعداد مسبق (pl. إعدادات مسبقة) | Vorlage | |
| ignored options | The extra options Naqel doesn't pass on to yt-dlp, as they could do harm, are its own to set or are unknown. | left out, skipped, dropped | `ExtraOptions.LeftOut` | خيارات متجاهَلة | Ignorierte Optionen | |
| extra options | yt-dlp's own options, typed as on its command line, for what has no field. Those that could do harm are *ignored*. | flags, arguments, parameters | `ExtraOptions` | خيارات إضافية | Zusätzliche Optionen | |
| More options | What *New transfer* shows of a link's options only once asked for. | advanced | `SettingDefinition.Advanced` | خيارات أكثر | Weitere Optionen | |
| cover | A video's thumbnail, put into its file, as players show it. | artwork, thumbnail | `cover` | الغلاف | Cover | A picture shown in the UI stays a thumbnail. |
| metadata | A video's title, channel, date and description, put into its file. | details, tags | `details` | البيانات الوصفية | Metadaten | *Details* is what's shown of a transfer. |
| SponsorBlock segments | Sponsors, intros and other parts of a YouTube video, as viewers reported them to SponsorBlock, which yt-dlp keeps, marks as chapters or removes; *Segment types* says which. | sponsors, parts | `segments`, `segmentKinds` | مقاطع SponsorBlock | SponsorBlock-Segmente | *SponsorBlock* is a name. |
| chapters | The parts a video is made of, named, to jump between in a player. | sections, markers | `chapters` | الفصول | Kapitel | |
| playlist | A list of videos on a site, which yt-dlp can download whole, in one transfer or one for each video. | list, channel, album | `playlist` | قائمة تشغيل | Playlist | |
| quality | Which of a video's formats is downloaded: the best, up to a height such as 1080p, or audio only. | resolution, format | `quality` | الجودة | Qualität | |
| format | One of the files a site offers for a video, of its picture, its sound or both, which *Choose formats* chooses between. | stream, codec | `videoFormat`, `audioFormat` | صيغة | Format | |
| subtitles | A video's text in a language, put into its file. | captions, subs | `subtitles` | الترجمة | Untertitel | |
| look at (a link) | What an engine does with a link in *New transfer*, before its transfer is added, to show what's there and what it can download. | inspect, probe, query, scan | `InspectAsync`, `PluginView` | يفحص | prüfen | |
| domain | A site's address without `https://` or a path, such as youtube.com; its subdomains go with it. *Excluded domains* are those a plugin leaves alone, *Additional domains* those it takes besides its own. | host, site, URL | `sites`, `excluded` | نطاق | Domain | |
| site | Where a link's content comes from on the web, by its host, such as files.example.com, or as its plugin says; the settings limit how many transfers run at once from one. | host, server, provider | `JobHost` | موقع ويب | Website | Arabic says *موقع ويب*, as *موقع* alone is a location. |
| web page | What a link leads to that isn't a file: *New transfer* offers to look for videos on it. | page, website | `mayBePage` | صفحة ويب | Webseite | *Page* alone is a plugin's. |
| Automatic | In *New transfer*, each link going to the engine for it, rather than one chosen. | default, auto | | تلقائي | Automatisch | |

## Accounts and access

| Use | Means | Avoid | In code | Arabic | German | For translators |
|---|---|---|---|---|---|---|
| cookies | What a browser keeps of being signed in to a site, which yt-dlp signs in with; exported by an extension or read from a browser. | session, token | `SiteCookie` | ملفات تعريف الارتباط | Cookies | |
| Video sites (yt-dlp) | The service of yt-dlp's plugin, with an account for each site the user signed in to. | logins | `ytdlp` (`SiteSignIns`) | مواقع الفيديو (yt-dlp) | Videowebsites (yt-dlp) | |
| service | A site or cloud a plugin reaches, which may need an account, such as a cloud drive. | provider, site | `ServiceInfo` | خدمة | Dienst | |
| account | The user's sign-in at a service, kept by Naqel. | login, credentials, profile | `AccountInfo` | حساب | Konto | |
| sign in, sign out | Start and end using a service, or Naqel's server with its password. | log in, log out, login | `SignInAsync` | تسجيل الدخول، تسجيل الخروج | Anmelden, Abmelden | The verb is two words; *sign-in* is the noun. |
| password | The server's own password, or an account's on a service, such as a WebDAV location's. | passcode, PIN | | كلمة المرور | Passwort | |
| strength | How hard a password looks to guess: weak, fair, good or strong. Only shown; any password is taken. | score, security | `passwordStrength` | القوة | Stärke | |
| user name | Who signs in to a service, such as a WebDAV location's account. | username, login | | اسم المستخدم | Benutzername | |
| API key | A key an app uses to reach the server instead of the password. | token, secret | `ApiKeyInfo` | مفتاح API | API-Schlüssel | |
| prompt | What a plugin shows to get something from the user, such as a code to sign in or a video's quality. | question, interaction, request | `PromptRequest` | مطالبة | Eingabeaufforderung | |
| response, respond | What the user gives back to a prompt: a button pressed, with what's typed and chosen. | answer, reply | `PromptResponse` | رد | Antwort, antworten | |

## Naqel itself

| Use | Means | Avoid | In code | Arabic | German | For translators |
|---|---|---|---|---|---|---|
| Naqel | The app. Written in Latin letters everywhere but beside its logo in Arabic, ناقل. | | | ناقل | Naqel | A name: don't translate it. |
| server | Naqel run as a service of its own, with the web UI. | host, instance, backend | `Naqel.Server` | خادم | Server | |
| desktop app | Naqel on the user's computer, with its window and tray icon. | client, desktop client | `Naqel.Desktop` | تطبيق سطح المكتب | Desktop-App | |
| settings | Naqel's own choices, in *Settings*. | options, preferences | `NaqelSettings` | الإعدادات | Einstellungen | |
| appearance | Whether the UI is light or dark: its color mode. | theme, look | | المظهر | Darstellung | |
| color mode | Whether the UI is *Light*, *Dark* or follows the *System*. | scheme, light or dark, theme | `ColorScheme` | وضع الألوان (فاتح، داكن، النظام) | Farbmodus (Hell, Dunkel, System) | |
| browser default | The language the browser asks for, until one is chosen. | as the browser | `language: null` | افتراضي المتصفح | Browser-Standard | |
| notification | A message Naqel sends to a service, such as ntfy or Gotify, when a transfer completes or fails. | alert, push, message | `Naqel.Plugin.Ntfy`, `Naqel.Plugin.Gotify`, `Naqel.Plugin.Webhook` | إشعار | Benachrichtigung | |
| webhook | A URL the user adds that gets JSON when a transfer completes or fails; there can be many. | hook, callback, endpoint | `Naqel.Plugin.Webhook` | خطاف ويب | Webhook | |
| ntfy topic | A topic on an ntfy server the user adds, by its URL, that gets a notification when a transfer completes or fails; there can be many. | channel, subscription | `topic` (`Naqel.Plugin.Ntfy`) | موضوع ntfy | ntfy-Thema | *ntfy* stays lower case. |
| Gotify server | A Gotify server the user adds, with an app token, that gets a notification when a transfer completes or fails; there can be many. | Gotify app, instance | `server` (`Naqel.Plugin.Gotify`) | خادم Gotify | Gotify-Server | Not Naqel's own *server*. |
| authentication | How a webhook proves where the request is from: none, a bearer token, basic, or a custom header. | auth, credentials, login | `authentication` | المصادقة | Authentifizierung | *Bearer* and *Basic* stay as they are. |
| header | A named value sent with a request, such as `X-Api-Key`. | field | | ترويسة | Header | |

## Words for actions and values

| Use | Means | Avoid | In code | Arabic | German | For translators |
|---|---|---|---|---|---|---|
| enable, disable | Turn a plugin or a plugin source on or off; one that's off is *Disabled*. | turn on, turn off, use, search {name}, turned off | `Enabled` | تفعيل، تعطيل، معطّل | Aktivieren, Deaktivieren, Deaktiviert | |
| create | Make something new, such as an API key; it was *Created* then. | make, made, generate | | إنشاء | Erstellen | *New* and *Add* stay for a transfer, a location and a plugin. |
| choose | Select files, folders, a location or a value. | pick, picked | | اختيار | Auswählen | What's chosen is *Selected*. |
| default | What's used when nothing else is set: *Set as default*, *Default* as a field's placeholder. | | | افتراضي | Standard | |
| unlimited | No limit, as an empty limit's placeholder. | none, empty for none | | غير محدود | Unbegrenzt | |
