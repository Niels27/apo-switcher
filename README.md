# APO Switcher

A small Windows tray app for [Equalizer APO](https://sourceforge.net/projects/equalizerapo/). Pick a headphone
EQ preset, tick the devices it applies to, done. It also tells you when a Windows update quietly breaks your EQ.

It replaces Peace and the Configuration Editor for the common case: you have one or two correction presets
(e.g. oratory1990's) and just want them applied. There is no editor and no mixer, only a preset list, the
response curve and a device list.

![Main window with the preset list open](docs/main.png)

![Browsing the AutoEq database](docs/find-online.png)

## Features

- Switch presets from the window or the tray menu. Star favorites to keep them on top.
- Import Peace `.peace` files and APO/AutoEq `ParametricEQ.txt` files.
- Find online: browse the whole [AutoEq](https://github.com/jaakkopasanen/AutoEq) database (including
  oratory1990's measurements), preview a preset's curve and filters, add it in one click.
- Choose which playback devices get the EQ, with a status per device.
- Health check every minute, with a notification when:
  - a Windows or driver update removed Equalizer APO from a device,
  - audio enhancements were turned off for a device,
  - another program (e.g. Peace) rewrote Equalizer APO's config,
  - Windows re-created a device under a new ID,
  - Equalizer APO was set up on a device but Windows has not restarted yet.
- Light and dark theme, start with Windows (optionally minimized to the tray).

## Download

Get the latest release from the [Releases](../../releases) page:

| File | Size | Notes |
|---|---|---|
| `ApoSwitcher.exe` | ~50 MB | Runs on any Windows 10/11 PC. |
| `ApoSwitcher-small.exe` | ~0.3 MB | Needs the [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0). |

Both are a single exe with no installer. Equalizer APO must be installed.

Windows may show a SmartScreen warning because the exe is not code-signed. The release files are built from
this repository by GitHub Actions; see the workflow run attached to each release.

## Getting started

1. Run `ApoSwitcher.exe`.
2. Pick a preset, or add one with **Import** or **Find online**.
3. Tick your headphones' playback device. If it says **Not set up**, click
   **Set up devices in Equalizer APO…**, tick the device in Equalizer APO's Configurator, and restart Windows.

Changes apply immediately. Closing the window keeps the app in the tray; exit from the tray icon's menu.
The **?** button explains the device statuses.

## How it works

APO Switcher writes the active preset to `ApoSwitcher.txt` in Equalizer APO's config folder and points
`config.txt` at it with a single `Include:` line. Equalizer APO reloads the file by itself. The original
`config.txt` is saved once as `config.txt.before-aposwitcher`.

- Imported and downloaded presets are checked against a whitelist: only `Preamp` and `Filter` lines with
  peaking, shelf and low/high-pass filters are accepted, so a preset can never make Equalizer APO load other
  files or plugins.
- Device status comes from the Windows audio registry (read-only). A device counts as "Restart needed" when
  Equalizer APO's Configurator registered it after Windows last started, because Windows only loads Equalizer
  APO into a device's audio chain at startup.
- The health check reads configuration, not audio. It cannot hear whether the EQ is audible.

## Privacy and permissions

- No telemetry. The only network access is to `raw.githubusercontent.com`, and only when you open
  **Find online** (the AutoEq index is cached for a week).
- No admin rights needed. The only elevated action is opening Equalizer APO's own Configurator, which asks.
- Files it writes: `ApoSwitcher.txt` and `config.txt` in Equalizer APO's config folder, its own data folder,
  and a per-user startup entry if you enable **Start with Windows**.

## Data folder

Settings, presets and the log live in `%LOCALAPPDATA%\APO Switcher`. To run portable instead, put an empty
file named `portable` next to the exe; the data is then kept in the exe's folder.

## Uninstall

Settings (gear icon) > **Reset APO Switcher…** restores Equalizer APO's original config, removes the startup
entry and clears the settings. Then delete the exe, and the data folder if you no longer want your presets.

## Command line

```
ApoSwitcher.exe                          open the window, or bring up the running one
ApoSwitcher.exe --tray                   start hidden in the tray
ApoSwitcher.exe --import a.peace b.txt   import preset files and exit
```

## Building

Requires the .NET 10 SDK.

```
dotnet test
dotnet publish src/ApoSwitcher -c Release -r win-x64 -p:PublishSingleFile=true --self-contained false
```

## License

[MIT](LICENSE). Not affiliated with Equalizer APO or AutoEq. Presets from AutoEq are produced by that project
and its measurement sources.
