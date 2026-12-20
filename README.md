# APO Switcher

[![build](https://github.com/Niels27/apo-switcher/actions/workflows/build.yml/badge.svg)](https://github.com/Niels27/apo-switcher/actions/workflows/build.yml)
[![codeql](https://github.com/Niels27/apo-switcher/actions/workflows/codeql.yml/badge.svg)](https://github.com/Niels27/apo-switcher/actions/workflows/codeql.yml)

Switch headphone EQ presets in one click, adjust them by dragging the curve, and find out when a Windows update
breaks them.

APO Switcher is a lightweight Windows tray app for [Equalizer APO](https://sourceforge.net/projects/equalizerapo/).
It replaces Peace if all you want is to apply a correction preset, like oratory1990's, compare a few and adjust them
to taste. You get a preset list, the response curve and a device list. There are no per-channel settings or effects.

![Main window with the preset list, response curve and device list](docs/main.png)

![Editing a preset by dragging dots on its curve](docs/editor.png)

![Browsing the AutoEq database](docs/find-online.png)

## Features

- Switch presets from the window, or your favorites from the tray menu (up to 10). Star a preset to make it a
  favorite and keep it on top, drag to reorder, or sort by name or date added.
- Import Peace `.peace` files and APO/AutoEq `ParametricEQ.txt` files.
- Find online: browse the whole [AutoEq](https://github.com/jaakkopasanen/AutoEq) database (including
  oratory1990's measurements), preview a preset's curve and filters, add it in one click.
- Edit a preset by dragging dots on its curve, or type exact values. You hear changes as you make them, the preamp
  follows so boosts do not clip, and you can save the result under your own name.
- Choose which playback devices get the EQ, with a status per device.
- Every minute it checks that the EQ is still in effect, and notifies you if:
  - a Windows or driver update removed Equalizer APO from a device
  - audio enhancements were turned off for a device
  - another program, such as Peace, rewrote Equalizer APO's config
  - Windows re-created a device under a new ID
  - Equalizer APO was set up on a device but Windows has not restarted since
- Light and dark theme. Can start with Windows, minimized to the tray.

## Download

Get the latest release from the [Releases](../../releases) page:

| File | Size | Notes |
|---|---|---|
| `ApoSwitcher.exe` | ~50 MB | Runs on 64-bit Windows 10 and 11. |
| `ApoSwitcher-small.exe` | ~0.3 MB | Needs the [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0). |

Both are a single exe with no installer. Equalizer APO must be installed.

The exe is not code-signed, so Windows SmartScreen may warn the first time you run it.
[Is it safe?](#is-it-safe) explains how to check your download.

## Getting started

1. Run `ApoSwitcher.exe`.
2. Pick a preset, or add one with **Import** or **Find online**.
3. Tick your headphones' playback device. If it says **Not set up**, click
   **Set up devices in Equalizer APO…**, tick the device in Equalizer APO's Configurator, and restart Windows.

To change a preset, click the pencil above its curve.

Changes apply immediately. Closing the window keeps the app in the tray; exit from the tray icon's menu,
or choose in the settings menu (gear icon) to exit on close.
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
- The health check reads configuration and the registry. It does not listen to the audio itself.

## Is it safe?

This is a young project from a single developer, so check it yourself:

- The app is open source (MIT) and uses no third-party libraries, only .NET.
- GitHub Actions builds every release from this repository. From v1.2.1 on, GitHub also signs a statement of which
  commit each exe was built from. Check it with the [GitHub CLI](https://cli.github.com):

  ```
  gh attestation verify ApoSwitcher.exe --repo Niels27/apo-switcher
  ```

  Each release also has a `SHA256SUMS.txt`; compare it with `Get-FileHash ApoSwitcher.exe` in PowerShell.
- There is no telemetry. The app only connects to `raw.githubusercontent.com`, and only when you open **Find online**
  (the AutoEq index is cached for a week). All network code is in
  [AutoEqClient.cs](src/ApoSwitcher/Online/AutoEqClient.cs).
- It runs without admin rights. The one thing that asks for them is Equalizer APO's own Configurator, when you open it
  from the app.
- It writes `ApoSwitcher.txt` and `config.txt` in Equalizer APO's config folder (after saving a copy of the original
  `config.txt`), its own data folder, and a per-user startup entry if you turn on **Start with Windows**.
  **Reset** undoes the config change and the startup entry.

To report a security problem, see [SECURITY.md](SECURITY.md).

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

[MIT](LICENSE). Not affiliated with Equalizer APO or AutoEq. The online presets come from AutoEq and the
people who measured the headphones.
