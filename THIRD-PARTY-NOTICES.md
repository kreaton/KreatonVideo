# Third-party notices

**Kreaton Video** is © 2026 Per Hejndorf and is licensed under the [MIT License](LICENSE), except where stated below. This file lists the third-party components and assets it uses, each under its own licence. Licence texts and copyright notices are kept by the upstream projects at the *Source* links; where a licence requires its notice to travel with binaries, the upstream package already carries it.

_Last reviewed: 2026-12-31. Versions are the ones resolved in this repository at that date; Dependabot keeps them current, so check the project files for the exact version of a given release._

## Libraries included in the application

| Library | Version | Licence | Source | Modified |
|---|---|---|---|---|
| Avalonia, Avalonia.Desktop, Avalonia.Themes.Fluent, Avalonia.Skia and the Avalonia packages they bring in | 12.2.2 | MIT | [NuGet](https://www.nuget.org/packages/Avalonia/12.2.2) · [source](https://github.com/AvaloniaUI/Avalonia) | No |
| SkiaSharp, SkiaSharp.HarfBuzz and HarfBuzzSharp (they include Skia and HarfBuzz) | 3.119.4, 8.3.1.5 | MIT (Skia: BSD-3-Clause, HarfBuzz: MIT) | [NuGet](https://www.nuget.org/packages/SkiaSharp/3.119.4) · [source](https://github.com/mono/SkiaSharp) | No |
| ANGLE, through Avalonia | as resolved | BSD-3-Clause | [source](https://github.com/AvaloniaUI/angle) | No |
| Vortice.Direct3D11, Vortice.MediaFoundation and the Vortice packages they bring in | 3.8.3 | MIT | [NuGet](https://www.nuget.org/packages/Vortice.MediaFoundation/3.8.3) · [source](https://github.com/amerkoleci/Vortice.Windows) | No |
| SharpGen.Runtime, through Vortice | 2.4.2-beta | MIT | [NuGet](https://www.nuget.org/packages/SharpGen.Runtime/2.4.2-beta) · [source](https://github.com/SharpGenTools/SharpGenTools) | No |
| NAudio.Wasapi, NAudio.Core | 2.2.1 | MIT | [NuGet](https://www.nuget.org/packages/NAudio.Wasapi/2.2.1) · [source](https://github.com/naudio/NAudio) | No |
| Velopack | 1.3.39-g8d2844f | MIT | [NuGet](https://www.nuget.org/packages/Velopack/1.3.39-g8d2844f) · [source](https://github.com/velopack/velopack) | No |

## Assets

| Asset | Licence | Notes |
|---|---|---|
| App icon (`src/KreatonVideo/Assets/app.ico`, `app-256.png`, `tools/app-512.png`) | MIT, as this repository | Drawn by `tools/make_icon.py` |
| Button icons (`src/KreatonVideo/Icons.cs`) | MIT | Written for this project. Several, such as scissors, bin, undo and redo, closely follow [Feather](https://github.com/feathericons/feather), © 2013-2023 Cole Bemis, MIT |
| Buy Me a Coffee button (`src/KreatonVideo/Assets/bmc-button.png`) | Buy Me a Coffee brand asset, not covered by this project's MIT License | Used as a link to the author's page |
| Screenshot (`images/screenshot.png`) | MIT, as this repository | Made by a test of the app; the pictures in it are drawn by that test |

## Used from Windows, not included

| Component | Notes |
|---|---|
| Media Foundation | Decodes and encodes video and sound, including H.264 and AAC |
| Segoe UI, Segoe UI Emoji | The fonts for text and emoticons. They are drawn into exported videos but don't come with the app |

## Runtime requirements, not included

| Component | Licence | Source |
|---|---|---|
| .NET 10 Desktop Runtime | MIT | [dotnet.microsoft.com](https://dotnet.microsoft.com/download/dotnet/10.0); the installer adds it when missing |

## Development tools, not included

| Tool | Licence | Used for |
|---|---|---|
| xUnit, Microsoft.NET.Test.Sdk, Avalonia.Headless | Apache-2.0 / MIT | The test project |
| Pillow | MIT-CMU (HPND) | `tools/make_icon.py` |
| vpk (Velopack CLI) | MIT | Packing releases |
