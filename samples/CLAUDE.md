# samples

- The samples show the public API as a user would write it: only public members, no shortcuts into internals. When the libraries' API changes, keep `Naqel.Samples` building and correct.
- They run against real public servers; run them (`-- all`) when HTTP behaviour changes, besides the tests.
- `Naqel.ConsoleHost` is the smallest host of `NaqelApp`; keep it on the contracts only.
