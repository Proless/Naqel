# Notifications

Three plugins that come with Naqel tell another service when a transfer completes or fails. Each has a list, so you can add as many as you like, and each entry says which of the two it wants. *Send a test notification* in an entry's dialog tries it with what's typed, saved or not. The desktop app also shows its own notifications, without any plugin.

## ntfy

[ntfy](https://ntfy.sh) sends notifications to a phone or a browser, through its public server or one of your own.

1. In the ntfy app, subscribe to a topic. On the public server, whoever knows a topic's name can read it, so choose one nobody guesses.
2. In *Settings* › *Plugins* › *ntfy*, add the topic with its URL, such as `https://ntfy.sh/your-topic`, and an access token if its server needs one.

## Gotify

[Gotify](https://gotify.net) is a server of your own with an app for Android.

1. In Gotify, make an application, and copy its token.
2. In *Settings* › *Plugins* › *Gotify*, add the server with its URL and that token.

## Webhooks

Add webhooks on the Webhook plugin's page in the settings (*Settings* › *Plugins* › *Webhook*), each with a name, a URL, its authentication and a switch for transfers that complete and for those that fail:

| Authentication | Sent as |
|---|---|
| None | Nothing |
| Bearer token | `Authorization: Bearer <token>` |
| Basic | `Authorization: Basic <user name:password in Base64>` |
| Custom header | A header you name, such as `X-Api-Key`, with its value |

Tokens, passwords and header values are kept encrypted, as Naqel keeps every secret, and never shown again; basic authentication and tokens are for https or a trusted network. Each transfer goes to every webhook that wants it at once, as a `POST` with `Content-Type: application/json; charset=utf-8`, `User-Agent: Naqel/<version>` and `X-Naqel-Event: completed` or `failed`. A webhook that can't be reached, or answers with anything but a 2xx status, is a warning in the server's log; the others get it all the same.

The body, for a transfer that failed:

```json
{
  "event": "failed",
  "title": "Transfer failed",
  "message": "Große Datei.iso: The server has no such file",
  "time": "2026-12-16T12:00:00+00:00",
  "webhook": "Home Assistant",
  "transfer": {
    "id": "3f2a9c1e5b7d4e8a9c0b1d2e3f4a5b6c",
    "name": "Große Datei.iso",
    "reference": "https://example.com/files/Gro%C3%9Fe%20Datei.iso",
    "destination": "location://downloads/",
    "engine": "naqel",
    "state": "Failed",
    "error": {
      "kind": "NotFound",
      "message": "The server has no such file"
    }
  }
}
```

| Field | What |
|---|---|
| `event` | `completed` or `failed`, or `test` for a test, whose `webhook` and `transfer` are `null` |
| `title`, `message` | What a notification says, in Naqel's language: the transfer's name, and for a failure why, in English |
| `time` | When it happened, ISO 8601 |
| `webhook` | The webhook's name |
| `transfer.id` | The transfer's id in Naqel's API (`/api/v1/jobs/<id>`) |
| `transfer.name` | Its name as the web UI shows it: its one file's, or the last part of its link |
| `transfer.reference` | What it transfers: a link, or a file in a location |
| `transfer.destination` | Where it saves, such as a location's folder |
| `transfer.engine` | The engine that ran it: `naqel`, Naqel's own, for HTTP and the locations, or one a plugin brings, such as `bittorrent` |
| `transfer.state` | `Completed` or `Failed` |
| `transfer.error` | For a failure, its kind, such as `NotFound`, `Network` or `Unauthorized`, and its message; `null` for one that completed |

Letters beyond ASCII come escaped, such as `Gro\u00DFe` for `Große`, which any JSON parser reads as the same text.

*Send a test notification* in a webhook's dialog sends a test with its settings as they're typed, saved or not, with `X-Naqel-Event: test` and this body, its `time` when it's sent:

```json
{
  "event": "test",
  "title": "Test from Naqel",
  "message": "This is a test notification.",
  "time": "2026-12-16T12:00:00+00:00",
  "webhook": null,
  "transfer": null
}
```
