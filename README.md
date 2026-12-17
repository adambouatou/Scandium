**English** · [Français](README.fr.md)

# Scandium

A **fast, lightweight PDF reader** for Windows 10/11: [MuPDF](https://mupdf.com/) 1.28.7 rendering, a native WinUI 3 (Fluent) interface and Windows GDI printing.

Scandium follows the behavior of [SumatraPDF](https://www.sumatrapdfreader.org/) 3.6.1 (page layouts, zoom, scrolling, keyboard shortcuts, annotations) on top of the same engine, MuPDF, with a modern Windows 11 look. See [FEATURES.md](FEATURES.md).

- Tabs, home page (recent files, favorites), annotations, search, several page layouts
- Files open in a new tab or in a new window (setting), including several files opened at once from File Explorer
- Light / dark theme (follows Windows by default); interface in 13 languages: French, English, Spanish, German, Portuguese, Italian, Dutch, Russian, Turkish, Arabic (right-to-left), Chinese, Japanese and Korean (menus, settings and common messages are translated; the rest falls back to English)
- x64 only · .NET 8 · Windows App SDK 1.6 · self-contained (nothing else to install)

## Install

Download the latest **Scandium-Setup.exe** from the *Releases* tab and double-click it (administrator prompt).
One window: it trusts the Scandium certificate and installs, updates or uninstalls Scandium (MSIX package).

> The package is signed with a **self-signed** certificate. The assistant adds it only to "Trusted People" (`LocalMachine\TrustedPeople`), which requires administrator rights.
> To uninstall: *Windows Settings → Apps*, or run `Uninstall-Scandium.bat`.

## Build

Requirements: Windows 10/11, .NET 8 SDK, and either Visual Studio 2022 (".NET desktop development" workload) or the `dotnet` CLI.

```powershell
dotnet build Scandium.sln -c Debug -p:Platform=x64      # or open Scandium.sln in Visual Studio
.\Run.bat                                            # runs the built program
```

### Build the MSIX installer

```powershell
.\Build-Installer.bat          # or: .\msix\Build-Msix.ps1 -Version 0.1.0.1
```

Output goes to `msix\output`: `Scandium-Setup.exe`, `Scandium_<version>_x64.msix`, `Scandium.cer`, `Uninstall-Scandium.bat`, …
Missing tools (.NET 8 SDK, Windows SDK) can be installed with winget (`-AutoInstall`).
To sign with your own certificate: `-PfxPath my.pfx -PfxPassword ...`.

### Publish a release on GitHub

The workflow `.github/workflows/build.yml` builds the installer on every push (logic tests, MSIX package, `Scandium-Setup.exe`) and attaches it to a GitHub *Release* in two ways:

- push a `vX.Y.Z` or `vX.Y.Z.W` tag (for example `v0.1.0.1`):

  ```powershell
  git tag v0.1.0.1
  git push origin v0.1.0.1
  ```
- or run the workflow by hand (*Actions → Installeur MSIX → Run workflow*) and type the version in `release_version` (`0.1.0.1`).

The release contains `Scandium-Setup.exe`, the `.msix` package and `Scandium.cer`. The package version is always four numbers (`0.1.0.1`).

## Project layout

| Folder | Contents |
|---|---|
| `Scandium/` | C# / WinUI 3 application (`Core/` = logic without WinUI) |
| `native/` | source of `MuPdfNative.dll` (C++ / MuPDF) and rebuild instructions (`BUILD.txt`) |
| `msix/` | MSIX packaging and the install / uninstall assistant |
| `gfx/` | icons (SVG sources, PNG, ICO) and the generation script |
| `tests/` | logic tests (`dotnet run --project tests/LogiqueTests.csproj`) |

Some scripts and the in-app text are in French; the app itself is translated (see `Scandium/Core/Translations.cs`).

## Credits

- **[MuPDF](https://mupdf.com/)** (Artifex Software), the document engine, statically linked into `MuPdfNative.dll`.
- **[SumatraPDF](https://www.sumatrapdfreader.org/)** (Krzysztof Kowalczyk and contributors): the reference for Scandium's reading behavior and the layout of the `gfx/` icon folder. Scandium is an independent project and is not affiliated with SumatraPDF or Artifex.

## License

**To be chosen before making the repository public.** Scandium uses [MuPDF](https://mupdf.com/), distributed under the **AGPL-3.0** (or a commercial license from Artifex). SumatraPDF itself is released under the GPL-3.0 with parts under other licenses. A program that incorporates it must be released under a compatible license (in practice AGPL-3.0) unless a commercial license is obtained. A `LICENSE` file is therefore intentionally not included yet.
