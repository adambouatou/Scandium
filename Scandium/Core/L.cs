// =============================================================================
//  L.cs  -  traduction de l'interface (francais = langue de reference)
//    L.T("Texte francais")          -> le texte dans la langue choisie (sinon le francais)
//    L.F($"Page {n} sur {total}")   -> idem pour un texte avec valeurs ; la traduction garde {0}, {1}...
//  Les traductions sont dans Translations.cs (une ligne par phrase : anglais, espagnol, allemand ; TranslationsMore.cs : pt, it, nl, ru, tr, ar, zh, ja, ko).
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
        ("pt", "Português", 3),
        ("it", "Italiano", 4),
        ("nl", "Nederlands", 5),
        ("ru", "Русский", 6),
        ("tr", "Türkçe", 7),
        ("ar", "العربية", 8),
        ("zh", "中文（简体）", 9),
        ("ja", "日本語", 10),
        ("ko", "한국어", 11),
    };

    public static string Code { get; private set; } = "fr";
    private static int _column = -1;

    /// <summary>Separateur decimal des tailles (12,9 Mo / 12.9 MB).</summary>
    public static char DecimalSeparator => Code is "en" or "zh" or "ja" or "ko" or "ar" ? '.' : ',';

    /// <summary>Langue ecrite de droite a gauche (arabe) : l'interface est miroir, pas les pages du document.</summary>
    public static bool IsRtl => Code == "ar";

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
        if (_column >= 3)
        {
            // Langues ajoutees : table a part ; phrase manquante -> anglais, puis francais.
            if (TranslationsMore.Table.TryGetValue(fr, out string[]? m) && m.Length > _column - 3 && m[_column - 3].Length > 0) return m[_column - 3];
            return Translations.Table.TryGetValue(fr, out string[]? en) && en.Length > 0 && en[0].Length > 0 ? en[0] : fr;
        }
        return Translations.Table.TryGetValue(fr, out string[]? v) && v.Length > _column && v[_column].Length > 0 ? v[_column] : fr;
    }

    private static readonly string[][] Months =
    {
        new[] { "janv.", "févr.", "mars", "avr.", "mai", "juin", "juil.", "août", "sept.", "oct.", "nov.", "déc." },
        new[] { "Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec" },
        new[] { "ene", "feb", "mar", "abr", "may", "jun", "jul", "ago", "sep", "oct", "nov", "dic" },
        new[] { "Jan.", "Feb.", "März", "Apr.", "Mai", "Juni", "Juli", "Aug.", "Sept.", "Okt.", "Nov.", "Dez." },
        new[] { "jan.", "fev.", "mar.", "abr.", "mai.", "jun.", "jul.", "ago.", "set.", "out.", "nov.", "dez." },
        new[] { "gen", "feb", "mar", "apr", "mag", "giu", "lug", "ago", "set", "ott", "nov", "dic" },
        new[] { "jan.", "feb.", "mrt.", "apr.", "mei", "jun.", "jul.", "aug.", "sep.", "okt.", "nov.", "dec." },
        new[] { "янв.", "февр.", "мар.", "апр.", "мая", "июн.", "июл.", "авг.", "сент.", "окт.", "нояб.", "дек." },
        new[] { "Oca", "Şub", "Mar", "Nis", "May", "Haz", "Tem", "Ağu", "Eyl", "Eki", "Kas", "Ara" },
        new[] { "يناير", "فبراير", "مارس", "أبريل", "مايو", "يونيو", "يوليو", "أغسطس", "سبتمبر", "أكتوبر", "نوفمبر", "ديسمبر" },
        new[] { "1月", "2月", "3月", "4月", "5月", "6月", "7月", "8月", "9月", "10月", "11月", "12月" },
        new[] { "1月", "2月", "3月", "4月", "5月", "6月", "7月", "8月", "9月", "10月", "11月", "12月" },
        new[] { "1월", "2월", "3월", "4월", "5월", "6월", "7월", "8월", "9월", "10월", "11월", "12월" },
    };

    /// <summary>Date courte dans la langue de l'interface ("12 déc. 2026"). Le mode InvariantGlobalization ne fournit que des noms de mois anglais.</summary>
    public static string Date(DateTime d) => Code switch
    {
        "zh" or "ja" => $"{d.Year}年{d.Month}月{d.Day}日",
        "ko" => $"{d.Year}년 {d.Month}월 {d.Day}일",
        _ => $"{d.Day} {Months[_column + 1][d.Month - 1]} {d.Year}",
    };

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
                case 0x16: return "pt";
                case 0x10: return "it";
                case 0x13: return "nl";
                case 0x19: return "ru";
                case 0x1F: return "tr";
                case 0x01: return "ar";
                case 0x11: return "ja";
                case 0x12: return "ko";
                case 0x04: return "zh";
                case 0x0C: return "fr";
                default: return "en";                           // langue non geree (polonais, hindi, hebreu...) : anglais, plus comprehensible que le francais
            }
        }
        catch (Exception) { return "fr"; }
    }
}
