# Third-party notices

Scandium is licensed under the **GNU Affero General Public License v3.0 or later** (see [LICENSE](LICENSE)).
It includes or is built on the following components.

| Component | Use | License |
|---|---|---|
| [MuPDF](https://mupdf.com/) 1.28.7 (Artifex Software, Inc.) | document engine, statically linked into `Scandium/MuPdfNative.dll` (includes FreeType, HarfBuzz, OpenJPEG, JBIG2dec, libjpeg, zlib, Noto fonts and other libraries bundled with MuPDF, each under its own license) | AGPL-3.0 (or commercial license from Artifex) |
| [SumatraPDF](https://www.sumatrapdfreader.org/) 3.6.1 | behavior reference (layouts, zoom, wheel, shortcuts, outline logic) re-implemented in C#; no binary is included | GPL-3.0 and others |
| [Windows App SDK / WinUI 3](https://github.com/microsoft/WindowsAppSDK) 1.6 | user interface | MIT |
| .NET 8 runtime | self-contained runtime | MIT |

Corresponding source for the binary `Scandium/MuPdfNative.dll`:

- MuPDF 1.28.7 source: <https://mupdf.com/releases/> (or <https://github.com/ArtifexSoftware/mupdf>, tag `1.28.7`)
- the wrapper source `native/MuPdfNative.cpp` in this repository, and the build commands in `native/BUILD.txt`.

The same MuPDF version is the one statically linked in the DLL, so anyone can rebuild it from these two sources.

Scandium is an independent project. It is not affiliated with, endorsed by or sponsored by Artifex Software or the SumatraPDF project.
"Windows" and "Fluent" are trademarks of Microsoft Corporation.
