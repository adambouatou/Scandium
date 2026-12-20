using System.Runtime.InteropServices;

// Securite : les DLL natives (MuPdfNative.dll, DLL Windows) ne sont cherchees que dans le dossier de l'application et dans System32,
// jamais dans le dossier courant ni dans le PATH (detournement de DLL : un fichier piege place a cote d'un PDF ne peut pas etre charge).
[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.System32)]
