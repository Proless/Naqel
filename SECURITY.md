# Security

Please report a security problem privately, not in a public issue: use **Report a vulnerability** on the repository's [Security tab](https://github.com/Proless/Naqel/security). Say what's affected (the libraries, the desktop app, the server or the web UI), its version, and how to reproduce it.

You'll get an answer within a week. A fix is released as a new version, and the advisory published with it, crediting you unless you'd rather not.

Naqel is in development, in previews before 1.0: fixes go into `main` and the next release, not into earlier ones.

## What Naqel protects

- Secrets (account tokens, secret settings) are encrypted in the data folder; the server's password and API keys are kept only as hashes.
- A link's user name and password (`https://me:secret@…`) are kept encrypted like the other secrets, in the settings too, and go only to its server; lists, events, notifications and the settings show the link without them; the settings only say that there are some.
- Another website can't use a server through its visitor's browser.
- A server without a password is open to anyone who can reach it, by design, and says so; reachable from outside a trusted network, it needs a password and HTTPS from a reverse proxy.
- Plugins run with Naqel's rights; install them only from sources you trust.
