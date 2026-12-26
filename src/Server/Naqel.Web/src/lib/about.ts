/** Where Naqel lives, for the About page. */
export const project = {
  repository: 'https://github.com/Proless/Naqel',
  issues: 'https://github.com/Proless/Naqel/issues',
  docs: 'https://github.com/Proless/Naqel/tree/main/docs',
  licence: 'https://github.com/Proless/Naqel/blob/main/LICENSE.md',
}

/** An open-source library Naqel is built on: its name, licence, home, and the packages that bring it. */
export interface Library {
  name: string
  licence: string
  url: string
  /** The npm or NuGet packages it comes in; about.test.ts checks that every package Naqel ships is one of these. */
  packages: string[]
}

/** The libraries in the web UI, from npm. */
export const webLibraries: Library[] = [
  { name: 'Vue', licence: 'MIT', url: 'https://vuejs.org', packages: ['vue'] },
  { name: 'Vue Router', licence: 'MIT', url: 'https://router.vuejs.org', packages: ['vue-router'] },
  { name: 'Vue I18n', licence: 'MIT', url: 'https://vue-i18n.intlify.dev', packages: ['vue-i18n'] },
  { name: 'FormatJS Intl MessageFormat', licence: 'BSD-3-Clause', url: 'https://formatjs.github.io', packages: ['intl-messageformat'] },
  { name: 'Pinia', licence: 'MIT', url: 'https://pinia.vuejs.org', packages: ['pinia'] },
  { name: 'VueUse', licence: 'MIT', url: 'https://vueuse.org', packages: ['@vueuse/core'] },
  { name: 'Nuxt UI', licence: 'MIT', url: 'https://ui.nuxt.com', packages: ['@nuxt/ui'] },
  { name: 'Reka UI', licence: 'MIT', url: 'https://reka-ui.com', packages: ['reka-ui'] },
  { name: 'Tailwind CSS', licence: 'MIT', url: 'https://tailwindcss.com', packages: ['tailwindcss'] },
  { name: 'openapi-fetch', licence: 'MIT', url: 'https://openapi-ts.dev/openapi-fetch/', packages: ['openapi-fetch'] },
  { name: 'SignalR client', licence: 'MIT', url: 'https://github.com/dotnet/aspnetcore', packages: ['@microsoft/signalr'] },
  { name: 'Iconify', licence: 'MIT', url: 'https://iconify.design', packages: ['@iconify/vue'] },
  { name: 'Lucide icons', licence: 'ISC', url: 'https://lucide.dev', packages: ['@iconify-json/lucide'] },
  { name: 'Funnel Sans and Funnel Display', licence: 'OFL-1.1', url: 'https://github.com/Dicotype/Funnel', packages: ['@fontsource-variable/funnel-sans', '@fontsource-variable/funnel-display'] },
  { name: 'Readex Pro', licence: 'OFL-1.1', url: 'https://github.com/ThomasJockin/readexpro', packages: ['@fontsource-variable/readex-pro'] },
]

/** The libraries in the app and the server, and the plugins that come with them, from NuGet; those of the desktop app are only in it. */
export const appLibraries: Library[] = [
  {
    name: '.NET and ASP.NET Core',
    licence: 'MIT',
    url: 'https://dotnet.microsoft.com',
    packages: [
      'Microsoft.AspNetCore.DataProtection.Extensions',
      'Microsoft.AspNetCore.OpenApi',
      'Microsoft.AspNetCore.SignalR.Client',
      'Microsoft.Bcl.AsyncInterfaces',
      'Microsoft.Bcl.Cryptography',
      'Microsoft.Bcl.HashCode',
      'Microsoft.Extensions.Logging.Abstractions',
      'System.Diagnostics.DiagnosticSource',
      'System.Memory',
      'System.Security.Cryptography.Pkcs',
      'System.Threading.Tasks.Extensions',
    ],
  },
  { name: 'Entity Framework Core', licence: 'MIT', url: 'https://learn.microsoft.com/ef/core/', packages: ['Microsoft.EntityFrameworkCore.Sqlite'] },
  { name: 'SQLitePCLRaw', licence: 'Apache-2.0', url: 'https://github.com/ericsink/SQLitePCL.raw', packages: [] },
  { name: 'SQLite', licence: 'Public domain', url: 'https://sqlite.org', packages: [] },
  { name: 'NuGet client', licence: 'Apache-2.0', url: 'https://github.com/NuGet/NuGet.Client', packages: ['NuGet.Protocol'] },
  { name: 'SSH.NET', licence: 'MIT', url: 'https://github.com/sshnet/SSH.NET', packages: ['SSH.NET'] },
  { name: 'SMBLibrary', licence: 'LGPL-3.0', url: 'https://github.com/TalAloni/SMBLibrary', packages: ['SMBLibrary'] },
  { name: 'Bouncy Castle', licence: 'MIT', url: 'https://www.bouncycastle.org/csharp/', packages: [] },
  { name: 'MonoTorrent', licence: 'MIT', url: 'https://github.com/alanmcgovern/monotorrent', packages: ['MonoTorrent'] },
  { name: 'Mono.Nat', licence: 'MIT', url: 'https://github.com/mono/Mono.Nat', packages: [] },
  { name: 'ReusableTasks', licence: 'MIT', url: 'https://github.com/alanmcgovern/ReusableTasks', packages: [] },
  { name: 'SharpCompress', licence: 'MIT', url: 'https://github.com/adamhathcock/sharpcompress', packages: ['SharpCompress'] },
]

export const desktopLibraries: Library[] = [
  {
    name: 'Avalonia',
    licence: 'MIT',
    url: 'https://avaloniaui.net',
    packages: ['Avalonia', 'Avalonia.Desktop', 'Avalonia.Controls.WebView', 'Avalonia.Fonts.Inter'],
  },
  { name: 'SkiaSharp and HarfBuzzSharp', licence: 'MIT', url: 'https://github.com/mono/SkiaSharp', packages: [] },
  { name: 'Semi.Avalonia', licence: 'MIT', url: 'https://github.com/irihitech/Semi.Avalonia', packages: ['Semi.Avalonia'] },
  { name: 'Tmds.DBus', licence: 'MIT', url: 'https://github.com/tmds/Tmds.DBus', packages: ['Tmds.DBus.Protocol'] },
  { name: 'MessageFormat.NET', licence: 'MIT', url: 'https://github.com/jeffijoe/messageformat.net', packages: ['MessageFormat'] },
]
