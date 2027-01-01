#!/usr/bin/env pwsh
# Installs the desktop app's Windows installer that build/package.py made as a user would, starts the app, and removes
# it again, and starts the portable app and the server from their archives. It installs for the user it runs as, so run
# it where no Naqel is installed, as CI does.
#
#   pwsh build/Test-Packages.ps1 [folder]     # artifacts unless given
param([string] $Folder = "artifacts")
$ErrorActionPreference = "Stop"
$Folder = (Resolve-Path $Folder).Path
$app = Join-Path $env:LOCALAPPDATA "Programs\Naqel"
if (Test-Path $app) { throw "Naqel is installed in $app already" }
$work = Join-Path ([IO.Path]::GetTempPath()) "naqel-packages-$PID"
New-Item -ItemType Directory $work | Out-Null

function Wait-Until([scriptblock] $Condition, [string] $Failure) {
    foreach ($i in 1..60) { if (& $Condition) { return }; Start-Sleep 1 }
    throw $Failure
}

# Those that came with the app are installed as it starts, all of them
function Test-Plugins([string] $Data) {
    $expected = @(Get-ChildItem (Join-Path $PSScriptRoot "../plugins/*/src/*/*.csproj")).Count
    $installed = @(Get-ChildItem (Join-Path $Data "plugins") -Directory | Where-Object Name -NotLike ".*").Count
    if ($installed -ne $expected) { throw "$installed of $expected plugins are installed" }
}

# The first start asks how Naqel is used, which is answered here beforehand
function Test-App([string] $Program, [string] $Data, [switch] $OnlyServers) {
    New-Item -ItemType Directory $Data | Out-Null
    @{ onlyServers = [bool] $OnlyServers } | ConvertTo-Json | Set-Content (Join-Path $Data "desktop.json")
    $process = Start-Process $Program -ArgumentList "--data", "`"$Data`"" -PassThru
    Wait-Until { Test-Path (Join-Path $Data $(if ($OnlyServers) { "naqel-icon.png" } else { "naqel.db" })) } "$Program didn't start"
    Start-Sleep 5
    if ($process.HasExited) { throw "$Program ended by itself with $($process.ExitCode)" }
    if ($OnlyServers -and ((Test-Path (Join-Path $Data "naqel.db")) -or (Test-Path (Join-Path $Data "plugins")))) { throw "With only servers, $Program started this computer's Naqel" }
    Write-Host "$Program starts$(if ($OnlyServers) { ' with only servers' })"
    $process
}

try {
    foreach ($kind in "", "-full") {
        $setup = Start-Process (Join-Path $Folder "naqel-desktop-windows-x64$kind-setup.exe") -ArgumentList "/VERYSILENT", "/SUPPRESSMSGBOXES", "/NORESTART", "/LOG=`"$work\setup.log`"" -Wait -PassThru
        if ($setup.ExitCode -ne 0) { Get-Content "$work\setup.log" -Tail 40; throw "The installer ended with $($setup.ExitCode)" }
        $installed = Test-App (Join-Path $app "Naqel.exe") "$work\installed$kind"
        # Removed while it runs, as a user may
        Start-Process (Join-Path $app "unins000.exe") -ArgumentList "/VERYSILENT", "/SUPPRESSMSGBOXES", "/NORESTART" -Wait
        Wait-Until { -not (Test-Path (Join-Path $app "Naqel.exe")) } "Removing Naqel left it in $app"
        if (-not $installed.HasExited) { throw "Removing Naqel left it running" }
        if ($kind) { Test-Plugins "$work\installed$kind" }
        "It installs and is removed$(if ($kind) { ', with all plugins' })"
    }

    Expand-Archive (Join-Path $Folder "naqel-desktop-windows-x64.zip") $work
    Stop-Process (Test-App "$work\naqel-desktop-windows-x64\Naqel.exe" "$work\portable").Id
    Stop-Process (Test-App "$work\naqel-desktop-windows-x64\Naqel.exe" "$work\servers" -OnlyServers).Id

    Expand-Archive (Join-Path $Folder "naqel-server-windows-x64.zip") $work
    $env:ASPNETCORE_URLS = "http://127.0.0.1:18080"
    $env:NAQEL_DATA = "$work\server"
    $server = Start-Process "$work\naqel-server-windows-x64\Naqel.Server.exe" -WorkingDirectory "$work\naqel-server-windows-x64" -PassThru
    Wait-Until { try { (Invoke-RestMethod http://127.0.0.1:18080/api/info) -and $true } catch { $false } } "The server didn't answer"
    "The server answers: $((Invoke-RestMethod http://127.0.0.1:18080/api/info | ConvertTo-Json -Compress))"
    Stop-Process $server.Id
}
finally {
    Get-Process Naqel, Naqel.Server -ErrorAction SilentlyContinue | Where-Object { $_.Path -like "$work*" } | Stop-Process -Force
    Start-Sleep 1
    Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue
}
