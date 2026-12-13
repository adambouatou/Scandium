[English](README.md) · **Français**

# Scandium

Lecteur PDF **rapide et léger** pour Windows 10/11 : affichage [MuPDF](https://mupdf.com/) 1.28.7, interface WinUI 3 (Fluent), impression Windows (GDI).

- Onglets, page d'accueil (récents, favoris), annotations, recherche, plusieurs modes d'affichage
- Thème clair / sombre (celui de Windows par défaut), interface en français, anglais, espagnol et allemand
- x64 uniquement · .NET 8 · Windows App SDK 1.6 · application autonome (rien à installer)

## Installer

Téléchargez le dernier **Scandium-Installer-*.zip** dans l'onglet *Releases*, extrayez-le, puis double-cliquez sur **Scandium-Setup.bat**.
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
.\Build-Installer.bat          # ou : .\msix\Build-Msix.ps1 -Version 0.1.0.0
```

Résultat dans `msix\output` : `Scandium-Setup.exe`, `Scandium_<version>_x64.msix`, `Scandium.cer`, `Uninstall-Scandium.bat`…
Les outils manquants (SDK .NET 8, SDK Windows) peuvent être installés avec winget (`-AutoInstall`).
Pour signer avec votre propre certificat : `-PfxPath mon.pfx -PfxPassword ...`.

### Publier une version sur GitHub

Le workflow `.github/workflows/build.yml` fabrique l'installeur à chaque push et, pour une étiquette `vX.Y.Z`, le joint à une *Release* :

```powershell
git tag v0.1.0
git push origin v0.1.0
```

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

**À choisir avant de rendre le dépôt public.** Scandium utilise [MuPDF](https://mupdf.com/), distribué sous licence **AGPL-3.0** (ou licence commerciale Artifex) : un programme qui l'incorpore doit être publié sous une licence compatible (en pratique AGPL-3.0), sauf licence commerciale. Le fichier `LICENSE` n'est donc volontairement pas fourni ici.
