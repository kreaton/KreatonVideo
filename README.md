# Kreaton Video

[![Release](https://img.shields.io/github/v/release/kreaton/KreatonVideo)](https://github.com/kreaton/KreatonVideo/releases/latest)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue)](LICENSE)
![Windows](https://img.shields.io/badge/platform-Windows-lightgrey)
![.NET 10](https://img.shields.io/badge/.NET-10-lightgrey)
![Avalonia](https://img.shields.io/badge/UI-Avalonia-lightgrey)
[![GitHub stars](https://img.shields.io/github/stars/kreaton/KreatonVideo?style=flat&logo=github&color=yellow)](https://github.com/kreaton/KreatonVideo/stargazers)

⭐ If Kreaton Video earns a place on your machine, [star it on GitHub](https://github.com/kreaton/KreatonVideo). It's free, made by one developer, and stars are how other people find it. I'd also be grateful if you <a href="https://www.buymeacoffee.com/phejndorf"><img src="https://img.shields.io/badge/buy%20me%20a%20coffee-FFDD00?style=flat&logo=buymeacoffee&logoColor=black" alt="buy me a coffee ☕" align="top"></a> to show your appreciation.

⬇️ **[Download the installer](https://github.com/kreaton/KreatonVideo/releases/latest/download/KreatonVideo-win-Setup.exe)** · [How to install](#install)

![Kreaton Video with a small project: a picture with text, a callout and a bent arrow, the clip list at the left and the tracks below](images/screenshot.png)

**A screen recorder and simple video editor for Windows.**

Record the screen or a window, put animated arrows, callouts, text and emoticons on top, add transitions and sound, and export an MP4.

## Install

**[Download the installer](https://github.com/kreaton/KreatonVideo/releases/latest/download/KreatonVideo-win-Setup.exe)** and run it. If your PC doesn't have the .NET 10 Desktop Runtime yet, the installer adds it. It needs 64-bit Windows 11, or Windows 10 version 2004 or later.

The installer isn't code-signed and not many people have downloaded it yet, so expect warnings along the way.

The [illustrated install guide](https://kreaton.github.io/WindowsApps/#install) shows each step, and also covers [other blockers](https://kreaton.github.io/WindowsApps/#blocked) such as Smart App Control, antivirus and work PCs.

**You only need to install it once: the app updates itself.** It checks for a newer version each time it starts, downloads it in the background and installs it when you close the app.

## What it does

- **Records** a screen or a window, with the computer's sound and the microphone as separate tracks
- **Draws the mouse pointer afterwards**: change its size and colour, smooth its movement, highlight it and show rings where you click, all after recording
- **Shows keypresses**, if you ask it to record them: choose their place, size and colour afterwards, and remove the ones you don't want
- **A clip list** at the left with all files of the project. Drop files there to have them ready, and drag them to a track when you need them. Click one to see a thumbnail and its details, such as when and how a photo was taken
- **What is this clip?** Rest the mouse on a clip on the tracks to see a small picture of it and its file
- **Objects**: rectangle, ellipse, line, arrow, block arrow, star, callout, text, emoticon, highlight and blur. Lines and arrows can be bent into curves
- **Animation**: ready-made ones such as pop in, slide in and draw on, or your own keyframes for position, size, rotation, opacity and more
- **Transitions**: cross fade, fade through black or white, slide, push, wipe, circle and zoom
- **As many video and audio tracks as you need**, with trimming, splitting, fades and cross fades. Rename a track, drag it to another place, and hide or mute it
- **Volume that changes along the way**: set keyframes on a sound and drag them up, down and sideways
- **Recent projects** are in the File menu
- Exports MP4 (H.264 and AAC) in the picture size and frame rate of the project

## Getting started

1. Click **Record** to record the screen, or **Import** to add video, sound or pictures. You can choose or drop several files at once: they are placed one after another in the order of their names, with sound files on a track below. To collect files without using them yet, drop them on the clip list at the left, and drag them to a track later.
2. Click an icon on the left to add an object; hold the mouse over it to see what it is. It is placed at the playhead, on a track of its own above the video.
3. Move and resize it in the picture, and set its colours and animation on the right.
4. For a transition, click one clip, Ctrl+click the next one on the same track, and pick a transition on the right.
5. Click the project's name in the top bar, or **File > Project settings**, to set the picture size and frame rate.
6. Click **Export MP4**.

## Keyboard shortcuts

| Key | Action |
| --- | --- |
| Space | Play or pause |
| S | Split at the playhead |
| Delete, Shift+Delete | Remove the clip, remove it and close the gap. Right-click a clip for the same. Its file stays on the disk |
| K, Shift+K, Ctrl+Shift+K | Add, remove, clear all keyframes |
| ← →, with Shift | One frame, one second |
| Page Up, Page Down | Previous, next clip |
| Home, End | Start, end |
| Double-click a file in the clip list | Add it at the playhead |
| Ctrl+click | Select several clips |
| Double-click a track's name | Rename it |
| Drag a track's name | Move it up or down |
| Ctrl+wheel | Zoom the tracks |
| Shift+wheel | Pan the tracks |
| Ctrl+C, Ctrl+V | Copy the selected clips, paste them at the playhead |
| Ctrl+Z, Ctrl+Y | Undo, redo |
| Ctrl+N, Ctrl+O, Ctrl+S | New, open, save |

## Good to know

- A recording is a folder in `Videos\KreatonVideo` with the picture, the mouse, the keypresses and each sound as files of their own.
- Keypresses are only recorded when you tick **Keypresses**. It saves shortcuts and special keys such as Ctrl+S and Enter. Ordinary typing is only saved if you choose **Everything that is typed**, and then passwords are in the file too. Only keys pressed in the recorded window, or on the recorded screen, are saved.
- Keys pressed in programs that run as administrator can't be recorded.
- Projects (`.kvproj`) refer to the files they use and don't contain them, so don't move or delete those files. [PROJECT-FORMAT.md](docs/PROJECT-FORMAT.md) describes the format.
- Removing a clip, or a file from the clip list, never deletes the file itself.
- The list of recent projects is kept in `%APPDATA%\KreatonVideo\recent.json`. Clear it in **File > Recent projects**.
- Video and sound are decoded by Windows, so the app opens the formats that Windows itself can play.
- A video and its sound are separate clips. Select both when you want to split or remove them together.
- There is no automatic zoom on clicks and no captions yet.
- **Portable:** unpack [KreatonVideo-win-Portable.zip](https://github.com/kreaton/KreatonVideo/releases/latest/download/KreatonVideo-win-Portable.zip) instead of installing. It needs the [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0).
- The only network traffic is the update check against this repository's releases. Recordings stay on your PC.
- The version is shown in **Help > About and updates**, with the build time and commit.

## Credits

Made by Per Hejndorf, with Claude (Anthropic).

- [Avalonia](https://avaloniaui.net) (MIT), the user interface
- [SkiaSharp](https://github.com/mono/SkiaSharp) (MIT), the drawing
- [Vortice.Windows](https://github.com/amerkoleci/Vortice.Windows) (MIT), for Media Foundation and Direct3D
- [NAudio](https://github.com/naudio/NAudio) (MIT), for sound
- [Velopack](https://velopack.io) (MIT), for installs and updates

© 2026 Per Hejndorf

---

## For developers

The app is built with Avalonia on .NET 10. Installs and updates use Velopack.

| Folder | What's there |
|---|---|
| `src/KreatonVideo.Engine` | Project model, keyframes, drawing, decoding and encoding, sound mixing and recording. No user interface |
| `src/KreatonVideo` | The program: `MainWindow`, `Commands` (the menu and its keys), `ProjectFiles` (open, save, import, export), `HeaderBar` (the title bar), `ClipList`, `PreviewControl`, `TimelineControl`, `ClipInfo` and `PropertiesPanel` |
| `src/KreatonVideo/BuildInfo`, `Updater`, `Program` | Version stamping, background updates and Velopack's start-up hook |
| `tests/KreatonVideo.Tests` | xUnit tests: `ModelTests`, `MediaTests` for drawing, encoding and sound, and `WindowTests` for the real window with a simulated mouse |
| `docs/PROJECT-FORMAT.md` | The project format. A test checks that every setting is described there |
| `tools/make_icon.py` | Draws the icon |

The preview and the export draw with the same `Compositor`, so they look the same.

### Build and run

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0). You can also open `KreatonVideo.slnx` in a Visual Studio version that supports .NET 10, or in Rider.

```powershell
dotnet build KreatonVideo.slnx
```

```powershell
dotnet run --project src/KreatonVideo
```

### Test

```powershell
dotnet test tests/KreatonVideo.Tests
```

The window tests run without showing anything, and save pictures of the window next to the test program. Recording isn't covered by the tests.

### Releases

Every push to `main` runs the tests and, if they pass, builds and publishes the next version as a GitHub release (`.github/workflows/release.yml`, which runs `src/KreatonVideo/BuildRelease.ps1` with [Velopack](https://velopack.io)). To push without releasing, add `[skip ci]` to the commit message. To build an installer locally without publishing, run `src\KreatonVideo\BuildRelease.ps1 -LocalOnly`. It needs the vpk tool at the same version as the Velopack package:

```powershell
dotnet tool install -g vpk --version 1.3.39-g8d2844f
```

The repository must stay public, because the update check reads its releases without logging in.

### Versioning

Major.Minor is set by hand in [`Directory.Build.props`](Directory.Build.props). `BuildRelease.ps1` continues the patch number from the latest GitHub release with that Major.Minor; local builds are x.y.0. The .NET SDK adds the git commit, and `Directory.Build.props` stamps the build time.

## Changelog

See [CHANGELOG.md](https://github.com/kreaton/KreatonVideo/blob/changelog/CHANGELOG.md) for what changed in each release. It is rebuilt from the commit history after every release (`.github/workflows/changelog.yml`).

## License & Authorship

This project is distributed under the terms of the [MIT License](LICENSE).

**AI authorship note:** Most of the source code in this repository was generated with AI coding agents (Claude Code), under my direction and review. Purely AI-generated material may not be eligible for copyright protection in some jurisdictions. To the extent any part of this project is protected by copyright, it is licensed under the MIT License, and the license's warranty and liability disclaimers apply to the project as a whole.

<!-- notices:start -->
### Independent development

Kreaton Video is an independent, personal project developed by Per Hejndorf. It is not affiliated with, endorsed by or sponsored by Microsoft or any other rights holder. Product names and logos are trademarks of their respective owners and are used only to identify the services and tools the project works with.

### Third-party notices and asset provenance

[THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) lists every third-party library the project uses, with version, licence, source and whether it was modified. It also records where the icon and images came from and how they are licensed.
<!-- notices:end -->
