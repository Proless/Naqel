# Templates for Naqel

A template for plugins for [Naqel](https://github.com/Proless/Naqel), the self-hosted hub for data transfers:

```bash
dotnet new install Naqel.Templates
dotnet new naqel-plugin --name Acme.GitHub --title "GitHub" --authors "Acme"
```

It makes a small plugin that works as it is, with its tests and translations. [Writing a plugin](https://github.com/Proless/Naqel/blob/main/docs/plugins/writing.md) explains it and what else a plugin can do.
