# Contributing

Thanks for your interest in Scandium!

- **Bugs**: open an issue with the Scandium version (Settings → About), Windows version, steps, and the content of `%LOCALAPPDATA%\Scandium\startup.log` / `crash.log` if relevant. Do not attach private documents.
- **Translations**: the UI texts are in `Scandium/Core/Translations.cs` (en, es, de) and `Scandium/Core/TranslationsMore.cs` (pt, it, nl, ru, tr, ar, zh, ja, ko). The key is the French sentence; keep `{0}`, `{1}` placeholders. A missing sentence falls back to English.
- **Code**: logic that does not need WinUI belongs in `Scandium/Core/` and must be covered by `tests/Tests.cs` (`dotnet run --project tests/LogiqueTests.csproj`). Build with `dotnet build Scandium.sln -c Debug -p:Platform=x64` on Windows.
- By contributing you agree that your contribution is released under the project's license, **AGPL-3.0-or-later**.
- Do not copy code from sources with an incompatible license. Code from SumatraPDF (GPL-3.0) is compatible; say where it comes from.
