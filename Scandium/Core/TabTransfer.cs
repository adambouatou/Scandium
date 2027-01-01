// =============================================================================
//  TabTransfer.cs  -  ce qui voyage avec un onglet glisse d'une fenetre a l'autre
//  Chaque fenetre est un processus : seule une chaine serialisable peut traverser le glisser-deposer de Windows.
//  Les annotations non enregistrees ne tiennent pas dans une chaine : la fenetre d'origine les ecrit dans une COPIE temporaire du PDF
//  (BackingPath) et la fenetre d'arrivee l'ouvre a la place du fichier d'origine, en la marquant « modifiee ».
// =============================================================================
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace Scandium;

public sealed class TabTransfer
{
    /// <summary>Nom du format dans le DataPackage : les fenetres Scandium ne reconnaissent que celui-la.</summary>
    public const string Format = "Scandium.Tab.v1";
    public const int Version = 1;
    private const int MaxJsonChars = 16 * 1024;

    public int V { get; set; } = Version;
    public int SourcePid { get; set; }
    public long SourceHwnd { get; set; }
    /// <summary>Identifiant unique de ce glisser : la fenetre d'arrivee le renvoie pour que l'origine ferme l'onglet.</summary>
    public string Token { get; set; } = "";
    /// <summary>Fichier d'origine (c'est lui qui recevra l'enregistrement).</summary>
    public string Path { get; set; } = "";
    /// <summary>Copie temporaire contenant les annotations non enregistrees ; null si l'onglet n'avait rien de non enregistre.</summary>
    public string? BackingPath { get; set; }

    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = false };

    public string Serialize() => JsonSerializer.Serialize(this, Json);

    /// <summary>Lit et VALIDE les donnees recues d'un autre processus (jamais de confiance aveugle : chemin absolu, copie dans le dossier prevu).</summary>
    public static bool TryParse(string? json, string allowedBackingDir, out TabTransfer? transfer, out string error)
    {
        transfer = null; error = "";
        if (string.IsNullOrWhiteSpace(json)) { error = "vide"; return false; }
        if (json.Length > MaxJsonChars) { error = "trop long"; return false; }
        TabTransfer? t;
        try { t = JsonSerializer.Deserialize<TabTransfer>(json, Json); }
        catch (JsonException) { error = "JSON invalide"; return false; }
        if (t == null) { error = "vide"; return false; }
        if (t.V != Version) { error = "version inconnue"; return false; }
        if (string.IsNullOrEmpty(t.Token) || t.Token.Length > 64) { error = "identifiant invalide"; return false; }
        if (!IsPlainAbsolutePath(t.Path)) { error = "chemin invalide"; return false; }
        if (t.BackingPath != null)
        {
            if (!IsPlainAbsolutePath(t.BackingPath) || !IsUnder(t.BackingPath, allowedBackingDir)
                || !string.Equals(System.IO.Path.GetExtension(t.BackingPath), ".pdf", StringComparison.OrdinalIgnoreCase))
            { error = "copie temporaire hors du dossier prevu"; return false; }
        }
        transfer = t;
        return true;
    }

    private static bool IsPlainAbsolutePath(string? p)
    {
        if (string.IsNullOrEmpty(p) || p.Length > 32000 || p.IndexOf('\0') >= 0) return false;
        try { return System.IO.Path.IsPathRooted(p) && string.Equals(System.IO.Path.GetFullPath(p), p, StringComparison.OrdinalIgnoreCase); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return false; }
    }

    /// <summary>Vrai si <paramref name="path"/> est dans <paramref name="dir"/> (ou un sous-dossier), sans se laisser tromper par « .. ».</summary>
    public static bool IsUnder(string path, string dir)
    {
        try
        {
            string d = System.IO.Path.GetFullPath(dir).TrimEnd(System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar) + System.IO.Path.DirectorySeparatorChar;
            return System.IO.Path.GetFullPath(path).StartsWith(d, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return false; }
    }

    /// <summary>Dossier des copies temporaires (un sous-dossier propre a Scandium).</summary>
    public static string TransferDir => System.IO.Path.Combine(System.IO.Path.GetTempPath(), "Scandium", "transfer");

    public static string NewBackingPath(string sourcePath, string dir)
    {
        string name = System.IO.Path.GetFileNameWithoutExtension(sourcePath);
        foreach (char c in System.IO.Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
        if (name.Length > 60) name = name.Substring(0, 60);
        return System.IO.Path.Combine(dir, $"{name}.{Guid.NewGuid():N}.pdf");
    }

    /// <summary>Supprime les copies plus vieilles que <paramref name="maxAge"/> (restes d'une session interrompue). Renvoie le nombre supprime.</summary>
    public static int CleanOld(string dir, TimeSpan maxAge, DateTime nowUtc)
    {
        int n = 0;
        try
        {
            if (!Directory.Exists(dir)) return 0;
            foreach (string f in Directory.EnumerateFiles(dir, "*.pdf"))
            {
                try
                {
                    if (nowUtc - File.GetLastWriteTimeUtc(f) > maxAge) { File.Delete(f); n++; }
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* utilisee par une autre fenetre : on la garde */ }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* dossier illisible : rien a nettoyer */ }
        return n;
    }
}
