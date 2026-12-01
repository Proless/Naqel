# Samples

| Project | What |
|---|---|
| `Naqel.Samples` | A console app showing how to use the libraries, against real servers |
| `Naqel.ConsoleHost` | Runs the Naqel app from the console through its contracts, on its data folder, with plugin commands |

## Naqel.Samples

Download your own files, optionally in parallel parts and with a speed limit. If a download stops, even because the process was killed, running the same command again continues it:

```bash
dotnet run --project samples/Naqel.Samples -- get https://example.com/file.zip --parallel 4 --limit 1024 --out ./downloads
```

Upload a file with PUT, POST or a multipart form; without a URL it goes to httpbin.org, which echoes what it received:

```bash
dotnet run --project samples/Naqel.Samples -- upload ./photo.jpg --method form
```

Run the demo scenarios against public test servers (ping.online.net, httpbin.org, speed.cloudflare.com):

```bash
dotnet run --project samples/Naqel.Samples -- all
```

The default test file is served over plain HTTP. To use HTTPS, or if that server is unreachable, pass another file that supports byte ranges with `--url`, for example `--url https://fra-de-ping.vultr.com/vultr.com.100MB.bin` (100 MB). The scenarios are `simple`, `parallel`, `resume`, `throttle`, `auth`, `upload` and `errors`; `help` lists every command and option. Ctrl+C cancels the running transfer.

## Naqel.ConsoleHost

```bash
dotnet run --project samples/Naqel.ConsoleHost -- <links> --to ./downloads
dotnet run --project samples/Naqel.ConsoleHost -- plugins search|install|remove|list [<id>] [--source <feed>]
```

It needs the HTTP plugin for HTTP links: pack it into a feed and install it from there ([development](../docs/guides/development.md#plugins)).
