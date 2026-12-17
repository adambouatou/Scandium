[English](README.md) · **Français**

# Scandium

Lecteur PDF **rapide et léger** pour Windows 10/11 : affichage [MuPDF](https://mupdf.com/) 1.28.7, interface WinUI 3 (Fluent), impression Windows (GDI).

- Onglets, page d'accueil (récents, favoris), annotations, recherche, plusieurs modes d'affichage
- Les fichiers s'ouvrent dans un nouvel onglet ou une nouvelle fenêtre (réglage), y compris plusieurs fichiers ouverts d'un coup depuis l'Explorateur
- Thème clair / sombre (celui de Windows par défaut), interface en 13 langues : français, anglais, espagnol, allemand, portugais, italien, néerlandais, russe, turc, arabe (de droite à gauche), chinois, japonais et coréen (menus, paramètres et messages courants traduits ; le reste reste en anglais)
- x64 uniquement · .NET 8 · Windows App SDK 1.6 · application autonome (rien à installer)

## Installer

Téléchargez le dernier **Scandium-Setup.exe** dans l'onglet *Releases*, puis double-cliquez dessus (demande de droits administrateur).
L'assistant vérifie les prérequis, installe, répare ou désinstalle Scandium (paquet MSIX).

> Le paquet est signé avec un certificat **auto-signé** : l'assistant l'ajoute uniquement à « Personnes de confiance » (`LocalMachine\TrustedPeople`) et demande les droits administrateur pour cela.
> Pour désinstaller : *Paramètres Windows → Applications*, ou `Uninstall-Scandium.bat`.

## Compiler

Prérequis : Windows 10/11, SDK .NET 8, Visual Studio 2022 (charge de travail .NET Desktop) ou `dotnet` seul.

```powershell
dotnet build Scandium.sln -c Debug -p:Platform=x64      # ou ouvrez Scandium.sln dans Visual Studio
.\Run.bat                                            # lance le programme compilé
```

### Fabriquer l'installeur MSIX

```powershell
.\Build-Installer.bat          # ou : .\msix\Build-Msix.ps1 -Version 0.1.0.2
```

Résultat dans `msix\output` : `Scandium-Setup.exe`, `Scandium_<version>_x64.msix`, `Scandium.cer`, `Uninstall-Scandium.bat`…
Les outils manquants (SDK .NET 8, SDK Windows) peuvent être installés avec winget (`-AutoInstall`).
Pour signer avec votre propre certificat : `-PfxPath mon.pfx -PfxPassword ...`.

### Publier une version sur GitHub

Le workflow `.github/workflows/build.yml` fabrique l'installeur à chaque push (tests de logique, paquet MSIX, `Scandium-Setup.exe`) et le joint à une *Release* de deux façons :

- en poussant une étiquette `vX.Y.Z` ou `vX.Y.Z.W` (par exemple `v0.1.0.2`) :

  ```powershell
  git tag v0.1.0.2
  git push origin v0.1.0.2
  ```
- ou en lançant le workflow à la main (*Actions → Installeur MSIX → Run workflow*) avec la version dans `release_version` (`0.1.0.2`).

La release contient `Scandium-Setup.exe`, le paquet `.msix` et `Scandium.cer`. La version du paquet a toujours quatre nombres (`0.1.0.2`).

## Organisation

| Dossier | Contenu |
|---|---|
| `Scandium/` | application C# / WinUI 3 (`Core/` = logique sans WinUI) |
| `native/` | source de `MuPdfNative.dll` (C++ / MuPDF) et procédure de recompilation (`BUILD.txt`) |
| `msix/` | fabrication du paquet MSIX et assistant d'installation / désinstallation |
| `gfx/` | icônes (SVG source, PNG, ICO) et script de génération |
| `tests/` | tests de logique (`dotnet run --project tests/LogiqueTests.csproj`) |

## Crédits

- **[MuPDF](https://mupdf.com/)** (Artifex Software) : le moteur de documents, lié statiquement dans `MuPdfNative.dll`.
- **[SumatraPDF](https://www.sumatrapdfreader.org/)** : la référence pour le comportement de lecture de Scandium (mise en page, zoom, défilement, raccourcis, annotations) et l'organisation du dossier d'icônes `gfx/`. Scandium est un projet indépendant, sans lien avec SumatraPDF ni Artifex.

## Licence

Scandium est un logiciel libre : vous pouvez le redistribuer et/ou le modifier selon les termes de la **GNU Affero General Public License, version 3 ou (à votre choix) toute version ultérieure** — voir [LICENSE](LICENSE). Cela découle de la licence de [MuPDF](https://mupdf.com/) (AGPL-3.0), lié statiquement dans `MuPdfNative.dll`.

Composants tiers et sources correspondant à la DLL : [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md). Contribuer : [CONTRIBUTING.md](CONTRIBUTING.md). Sécurité : [SECURITY.md](SECURITY.md).

Ce programme est distribué dans l'espoir qu'il sera utile, mais **sans aucune garantie**.
