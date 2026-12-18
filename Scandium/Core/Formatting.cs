// =============================================================================
//  Formatting.cs - petites fonctions de presentation (testees sur Linux)
//    * dates PDF ("D:20240131123045+01'00'") -> texte lisible
//    * nom du format de papier (A4, Lettre...) pour la fenetre Proprietes
//    * comparaison de texte sans accents ni casse (palette de commandes)
// =============================================================================
using System;
using System.Globalization;
using System.Text;

namespace Scandium;

internal static class Formatting
{
    /// <summary>"D:20240131123045+01'00'" -> "31/01/2024 12:30". Chaine vide si illisible.</summary>
    public static string PdfDate(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        string s = raw.Trim();
        if (s.StartsWith("D:", StringComparison.Ordinal)) s = s[2..];

        string Part(int start, int len) => s.Length >= start + len ? s.Substring(start, len) : "";
        if (!int.TryParse(Part(0, 4), NumberStyles.None, CultureInfo.InvariantCulture, out int y)) return raw;

        int Num(int start, int fallback) =>
            int.TryParse(Part(start, 2), NumberStyles.None, CultureInfo.InvariantCulture, out int v) ? v : fallback;
        int mo = Num(4, 1), d = Num(6, 1), h = Num(8, 0), mi = Num(10, 0);
        try
        {
            var dt = new DateTime(y, Math.Clamp(mo, 1, 12), Math.Clamp(d, 1, 28 + 3), h, mi, 0);
            return dt.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);
        }
        catch (ArgumentException)
        {
            return raw;
        }
    }

    /// <summary>Date PDF dans la langue de l'interface (meme style que les dates de fichiers : "31 janv. 2024 12:30", "2024年1月31日 12:30").</summary>
    public static string PdfDateLocal(string raw)
    {
        string inv = PdfDate(raw);
        if (DateTime.TryParseExact(inv, "dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime dt))
            return L.Date(dt) + " " + dt.ToString("HH:mm", CultureInfo.InvariantCulture);
        return inv;
    }

    /// <summary>"A4 portrait (210 × 297 mm)" a partir d'une taille en points.</summary>
    public static string PageSize(double wPt, double hPt)
    {
        double wMm = wPt * 25.4 / 72, hMm = hPt * 25.4 / 72;
        bool portrait = hMm >= wMm;
        double a = Math.Min(wMm, hMm), b = Math.Max(wMm, hMm);

        string? name = null;
        (string Name, double W, double H)[] known =
        {
            ("A5", 148, 210), ("A4", 210, 297), ("A3", 297, 420), ("A2", 420, 594),
            (L.T("Lettre"), 215.9, 279.4), (L.T("Légal"), 215.9, 355.6), ("B5", 176, 250)
        };
        foreach (var k in known)
            if (Math.Abs(a - k.W) < 2.5 && Math.Abs(b - k.H) < 2.5) { name = k.Name; break; }

        string dims = $"{wMm.ToString("0", CultureInfo.InvariantCulture)} × {hMm.ToString("0", CultureInfo.InvariantCulture)} mm";
        return name == null ? dims : $"{name} {L.T(portrait ? "portrait" : "paysage")} ({dims})";
    }

    /// <summary>Minuscules et sans accents, pour comparer "Rotation" et "rotatión".</summary>
    public static string Fold(string text)
    {
        string d;
        try { d = text.Normalize(NormalizationForm.FormD); }
        catch (ArgumentException) { d = text; }          // moitie de caractere hors BMP : on compare tel quel
        var sb = new StringBuilder(d.Length);
        foreach (char c in d)
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) sb.Append(char.ToLowerInvariant(c));
        return sb.ToString();
    }

    /// <summary>Vrai si tous les mots de la recherche apparaissent dans le texte (sans accent ni casse).</summary>
    public static bool MatchesAllWords(string text, string query)
    {
        string t = Fold(text);
        foreach (string w in Fold(query).Split(' ', StringSplitOptions.RemoveEmptyEntries))
            if (!t.Contains(w, StringComparison.Ordinal)) return false;
        return true;
    }

    public static string FileSize(long bytes)
    {
        string inv(double v, string unit) => v.ToString("0.0", CultureInfo.InvariantCulture).Replace('.', L.DecimalSeparator) + " " + unit;
        return bytes >= 1024 * 1024 ? inv(bytes / 1048576.0, L.T("Mo")) : bytes >= 1024 ? inv(bytes / 1024.0, L.T("Ko")) : bytes + L.T(" octets");
    }
}
