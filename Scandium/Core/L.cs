// =============================================================================
//  L.cs  -  traduction de l'interface (francais = langue de reference)
//    L.T("Texte francais")          -> le texte dans la langue choisie (sinon le francais)
//    L.F($"Page {n} sur {total}")   -> idem pour un texte avec valeurs ; la traduction garde {0}, {1}...
//  Les traductions sont dans Translations.cs (une ligne par phrase : anglais, espagnol, allemand).
//  Une phrase absente de la table reste en francais : jamais d'erreur, jamais de texte vide.
//  Pour ajouter une langue : ajouter son code dans Languages, une colonne dans chaque ligne de Translations.cs.
// =============================================================================
using System;
using System.Runtime.InteropServices;

namespace Scandium;

internal static class L
{
    /// <summary>Langues proposees : code, nom dans sa propre langue, colonne dans Translations (-1 = francais).</summary>
    public static readonly (string Code, string Name, int Column)[] Languages =
    {
        ("fr", "Français", -1),
        ("en", "English", 0),
        ("es", "Español", 1),
        ("de", "Deutsch", 2),
    };

    public static string Code { get; private set; } = "fr";
    private static int _column = -1;

    /// <summary>Separateur decimal des tailles (12,9 Mo / 12.9 MB).</summary>
    public static char DecimalSeparator => Code == "en" ? '.' : ',';

    /// <summary>"Auto" = langue d'affichage de Windows (francais si elle n'est pas geree).</summary>
    public static void Set(string? setting)
    {
        string code = string.IsNullOrWhiteSpace(setting) || setting.Equals("Auto", StringComparison.OrdinalIgnoreCase)
            ? SystemLanguage() : setting.Trim().ToLowerInvariant();
        foreach (var l in Languages)
            if (l.Code == code) { Code = l.Code; _column = l.Column; return; }
        Code = "fr"; _column = -1;
    }

    public static string T(string fr)
    {
        if (_column < 0) return fr;
        return Translations.Table.TryGetValue(fr, out string[]? v) && v.Length > _column && v[_column].Length > 0 ? v[_column] : fr;
    }

    private static readonly string[][] Months =
    {
        new[] { "janv.", "févr.", "mars", "avr.", "mai", "juin", "juil.", "août", "sept.", "oct.", "nov.", "déc." },
        new[] { "Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec" },
        new[] { "ene", "feb", "mar", "abr", "may", "jun", "jul", "ago", "sep", "oct", "nov", "dic" },
        new[] { "Jan.", "Feb.", "März", "Apr.", "Mai", "Juni", "Juli", "Aug.", "Sept.", "Okt.", "Nov.", "Dez." },
    };

    /// <summary>Date courte dans la langue de l'interface ("12 déc. 2026"). Le mode InvariantGlobalization ne fournit que des noms de mois anglais.</summary>
    public static string Date(DateTime d) => $"{d.Day} {Months[_column + 1][d.Month - 1]} {d.Year}";

    public static string F(FormattableString fs)
    {
        if (_column < 0) return fs.ToString();
        try { return string.Format(T(fs.Format), fs.GetArguments()); }
        catch (FormatException) { return fs.ToString(); }
    }

    // ---- langue de Windows ----------------------------------------------------------
    [DllImport("kernel32.dll")] private static extern ushort GetUserDefaultUILanguage();

    private static string SystemLanguage()
    {
        try
        {
            if (!OperatingSystem.IsWindows()) return "fr";
            switch (GetUserDefaultUILanguage() & 0x3FF)       // langue principale
            {
                case 0x09: return "en";
                case 0x0A: return "es";
                case 0x07: return "de";
                default: return "fr";
            }
        }
        catch (Exception) { return "fr"; }
    }
}
