# Company.NaqelPlugin

A plugin for [Naqel](https://github.com/Proless/Naqel).

```bash
dotnet build
dotnet test
```

To try it, choose *Settings* › *Plugins* › *Add plugin* › *Install from folder* in Naqel, and the folder `src/Company.NaqelPlugin/bin/Debug/net10.0`. After a change, build it and install it again.

`dotnet pack --output artifacts` makes the package to share, which *Install from file* takes, and which Naqel finds once it's on nuget.org. On GitHub, a tag with the project's version, such as `v1.0.0`, does that ([how](https://github.com/Proless/Naqel/blob/main/docs/plugins/writing.md#sharing-it)).

[Writing a plugin](https://github.com/Proless/Naqel/blob/main/docs/plugins/writing.md) says what's in here and what else a plugin can do.
