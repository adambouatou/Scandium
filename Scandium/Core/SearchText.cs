// =============================================================================
//  SearchText.cs  -  variantes de recherche pour les textes multilingues (sans WinUI : testable)
//  MuPDF compare les caracteres tels que le PDF les stocke et ne replie la casse que pour l'ASCII.
//  Une recherche "arabe", "cyrillique", "turque"... doit donc essayer plusieurs ecritures du meme texte.
// =============================================================================
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Scandium;

internal static class SearchText
{
    /// <summary>Nombre maximal de variantes essayees pour un mot (chaque variante = un appel de recherche par page).</summary>
    private const int MaxVariants = 10;

    public static bool IsRtlChar(char c) =>
        (c >= '\u0590' && c <= '\u08FF') || (c >= '\uFB1D' && c <= '\uFDFF') || (c >= '\uFE70' && c <= '\uFEFF');

    public static bool HasRtl(string s) => s.Any(IsRtlChar);

    /// <summary>
    /// Nettoie un texte tape ou colle dans la barre de recherche : caracteres invisibles (espace de largeur nulle, marques de direction
    /// copiees avec de l'arabe ou de l'hebreu, trait d'union conditionnel), retours a la ligne, tabulations et espaces multiples
    /// deviennent un seul espace ; espaces de debut et de fin retires.
    /// </summary>
    public static string NormalizeNeedle(string s)
    {
        var sb = new StringBuilder(s.Length);
        bool space = false;
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (char.IsHighSurrogate(c) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1])) { space = Flush(sb, space); sb.Append(c).Append(s[++i]); continue; }   // caractere hors BMP (emoji, idéogrammes rares)
            if (char.IsSurrogate(c)) continue;      // moitie orpheline (texte colle abime) : Normalize() leverait une exception
            if (c is '\u200B' or '\u200E' or '\u200F' or '\u2060' or '\uFEFF' or '\u00AD' or (>= '\u202A' and <= '\u202E') or (>= '\u2066' and <= '\u2069')) continue;
            if (char.IsWhiteSpace(c)) { space = true; continue; }
            space = Flush(sb, space);
            sb.Append(c);
        }
        return sb.ToString();
    }

    private static bool Flush(StringBuilder sb, bool space)
    {
        if (space && sb.Length > 0) sb.Append(' ');
        return false;
    }

    /// <summary>Ecritures a essayer pour un texte cherche. La premiere est toujours le texte tel que tape.</summary>
    public static IReadOnlyList<string> Variants(string needle, bool matchCase, bool turkish = false)
    {
        var list = new List<string>();
        void Add(string? v) { if (!string.IsNullOrEmpty(v) && list.Count < MaxVariants && !list.Contains(v)) list.Add(v); }

        Add(needle);
        string nfc = needle.Normalize(NormalizationForm.FormC);
        Add(nfc);
        Add(needle.Normalize(NormalizationForm.FormD));                 // PDF dont les accents sont des caracteres combinants
        string compat = needle.Normalize(NormalizationForm.FormKC);      // pleine chasse, ligatures, formes de presentation
        Add(compat);
        Add(Ligatures(nfc));                                            // texte contenant "fi", "fl"... stocke sous forme de ligature

        if (!matchCase)
        {
            // Repli de casse hors ASCII : "привет" -> "Привет", "école" -> "École", "ΣΊΣΥΦΟΣ" -> "σίσυφος".
            string lower = nfc.ToLowerInvariant(), upper = nfc.ToUpperInvariant();
            if (needle.Any(c => c > 127))
            {
                Add(lower); Add(upper); Add(TitleCase(lower)); Add(FirstUpper(lower));
                Add(FinalSigma(lower));
                Add(FinalSigma(TitleCase(lower)));
            }
            if (turkish || needle.Any(c => c is '\u0130' or '\u0131'))
            {
                string tl = nfc.Replace('I', '\u0131').Replace('\u0130', 'i').ToLowerInvariant();   // I -> ı, İ -> i
                string tu = nfc.Replace('i', '\u0130').Replace('\u0131', 'I').ToUpperInvariant();   // i -> İ, ı -> I
                Add(tl); Add(tu); Add(TitleCaseTurkish(nfc));
            }
        }

        if (HasRtl(needle))
        {
            // Arabe : beaucoup de PDF stockent les formes de presentation (lettres deja liees) et parfois dans l'ordre visuel.
            string shaped = ArabicShape(nfc);
            Add(shaped);
            Add(Reverse(nfc));
            Add(Reverse(shaped));
            Add(StripArabicMarks(nfc));
            Add(ArabicShape(StripArabicMarks(nfc)));
        }
        return list;
    }

    private static string Ligatures(string s) =>
        s.Replace("ffi", "\uFB03").Replace("ffl", "\uFB04").Replace("ff", "\uFB00").Replace("fi", "\uFB01").Replace("fl", "\uFB02");

    private static string FirstUpper(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s.Substring(1);

    private static string TitleCase(string lower)
    {
        var sb = new StringBuilder(lower.Length);
        bool start = true;
        foreach (char c in lower)
        {
            sb.Append(start ? char.ToUpperInvariant(c) : c);
            start = char.IsWhiteSpace(c) || c == '-' || c == '\'';
        }
        return sb.ToString();
    }

    private static string TitleCaseTurkish(string s)
    {
        string lower = s.Replace('I', '\u0131').Replace('\u0130', 'i').ToLowerInvariant();
        var sb = new StringBuilder(lower.Length);
        bool start = true;
        foreach (char c in lower)
        {
            sb.Append(start ? (c == 'i' ? '\u0130' : c == '\u0131' ? 'I' : char.ToUpperInvariant(c)) : c);
            start = char.IsWhiteSpace(c) || c == '-' || c == '\'';
        }
        return sb.ToString();
    }

    /// <summary>Sigma en fin de mot : "σίσυφοσ" -> "σίσυφος" (la minuscule de Σ en fin de mot est ς).</summary>
    private static string FinalSigma(string s)
    {
        var sb = new StringBuilder(s);
        for (int i = 0; i < sb.Length; i++)
            if (sb[i] == '\u03C3' && i > 0 && char.IsLetter(sb[i - 1]) && (i == sb.Length - 1 || !char.IsLetter(sb[i + 1])))
                sb[i] = '\u03C2';
        return sb.ToString();
    }

    private static string Reverse(string s)
    {
        var arr = s.ToCharArray();
        Array.Reverse(arr);
        return new string(arr);
    }

    private static bool IsArabicMark(char c) => (c >= '\u064B' && c <= '\u065F') || c == '\u0670' || c == '\u0640' || (c >= '\u06D6' && c <= '\u06ED');

    public static string StripArabicMarks(string s) => new string(s.Where(c => !IsArabicMark(c)).ToArray());

    // lettre de base -> (isolee, finale, initiale, mediane) ; 0 = forme inexistante
    private static readonly Dictionary<int, (int Iso, int Fin, int Ini, int Med)> Forms = new()
    {
        [0x0621] = (0xFE80, 0x0000, 0x0000, 0x0000),
        [0x0622] = (0xFE81, 0xFE82, 0x0000, 0x0000),
        [0x0623] = (0xFE83, 0xFE84, 0x0000, 0x0000),
        [0x0624] = (0xFE85, 0xFE86, 0x0000, 0x0000),
        [0x0625] = (0xFE87, 0xFE88, 0x0000, 0x0000),
        [0x0626] = (0xFE89, 0xFE8A, 0xFE8B, 0xFE8C),
        [0x0627] = (0xFE8D, 0xFE8E, 0x0000, 0x0000),
        [0x0628] = (0xFE8F, 0xFE90, 0xFE91, 0xFE92),
        [0x0629] = (0xFE93, 0xFE94, 0x0000, 0x0000),
        [0x062A] = (0xFE95, 0xFE96, 0xFE97, 0xFE98),
        [0x062B] = (0xFE99, 0xFE9A, 0xFE9B, 0xFE9C),
        [0x062C] = (0xFE9D, 0xFE9E, 0xFE9F, 0xFEA0),
        [0x062D] = (0xFEA1, 0xFEA2, 0xFEA3, 0xFEA4),
        [0x062E] = (0xFEA5, 0xFEA6, 0xFEA7, 0xFEA8),
        [0x062F] = (0xFEA9, 0xFEAA, 0x0000, 0x0000),
        [0x0630] = (0xFEAB, 0xFEAC, 0x0000, 0x0000),
        [0x0631] = (0xFEAD, 0xFEAE, 0x0000, 0x0000),
        [0x0632] = (0xFEAF, 0xFEB0, 0x0000, 0x0000),
        [0x0633] = (0xFEB1, 0xFEB2, 0xFEB3, 0xFEB4),
        [0x0634] = (0xFEB5, 0xFEB6, 0xFEB7, 0xFEB8),
        [0x0635] = (0xFEB9, 0xFEBA, 0xFEBB, 0xFEBC),
        [0x0636] = (0xFEBD, 0xFEBE, 0xFEBF, 0xFEC0),
        [0x0637] = (0xFEC1, 0xFEC2, 0xFEC3, 0xFEC4),
        [0x0638] = (0xFEC5, 0xFEC6, 0xFEC7, 0xFEC8),
        [0x0639] = (0xFEC9, 0xFECA, 0xFECB, 0xFECC),
        [0x063A] = (0xFECD, 0xFECE, 0xFECF, 0xFED0),
        [0x0641] = (0xFED1, 0xFED2, 0xFED3, 0xFED4),
        [0x0642] = (0xFED5, 0xFED6, 0xFED7, 0xFED8),
        [0x0643] = (0xFED9, 0xFEDA, 0xFEDB, 0xFEDC),
        [0x0644] = (0xFEDD, 0xFEDE, 0xFEDF, 0xFEE0),
        [0x0645] = (0xFEE1, 0xFEE2, 0xFEE3, 0xFEE4),
        [0x0646] = (0xFEE5, 0xFEE6, 0xFEE7, 0xFEE8),
        [0x0647] = (0xFEE9, 0xFEEA, 0xFEEB, 0xFEEC),
        [0x0648] = (0xFEED, 0xFEEE, 0x0000, 0x0000),
        [0x0649] = (0xFEEF, 0xFEF0, 0xFBE8, 0xFBE9),
        [0x064A] = (0xFEF1, 0xFEF2, 0xFEF3, 0xFEF4),
        [0x0671] = (0xFB50, 0xFB51, 0x0000, 0x0000),
        [0x0677] = (0xFBDD, 0x0000, 0x0000, 0x0000),
        [0x0679] = (0xFB66, 0xFB67, 0xFB68, 0xFB69),
        [0x067A] = (0xFB5E, 0xFB5F, 0xFB60, 0xFB61),
        [0x067B] = (0xFB52, 0xFB53, 0xFB54, 0xFB55),
        [0x067E] = (0xFB56, 0xFB57, 0xFB58, 0xFB59),
        [0x067F] = (0xFB62, 0xFB63, 0xFB64, 0xFB65),
        [0x0680] = (0xFB5A, 0xFB5B, 0xFB5C, 0xFB5D),
        [0x0683] = (0xFB76, 0xFB77, 0xFB78, 0xFB79),
        [0x0684] = (0xFB72, 0xFB73, 0xFB74, 0xFB75),
        [0x0686] = (0xFB7A, 0xFB7B, 0xFB7C, 0xFB7D),
        [0x0687] = (0xFB7E, 0xFB7F, 0xFB80, 0xFB81),
        [0x0688] = (0xFB88, 0xFB89, 0x0000, 0x0000),
        [0x068C] = (0xFB84, 0xFB85, 0x0000, 0x0000),
        [0x068D] = (0xFB82, 0xFB83, 0x0000, 0x0000),
        [0x068E] = (0xFB86, 0xFB87, 0x0000, 0x0000),
        [0x0691] = (0xFB8C, 0xFB8D, 0x0000, 0x0000),
        [0x0698] = (0xFB8A, 0xFB8B, 0x0000, 0x0000),
        [0x06A4] = (0xFB6A, 0xFB6B, 0xFB6C, 0xFB6D),
        [0x06A6] = (0xFB6E, 0xFB6F, 0xFB70, 0xFB71),
        [0x06A9] = (0xFB8E, 0xFB8F, 0xFB90, 0xFB91),
        [0x06AD] = (0xFBD3, 0xFBD4, 0xFBD5, 0xFBD6),
        [0x06AF] = (0xFB92, 0xFB93, 0xFB94, 0xFB95),
        [0x06B1] = (0xFB9A, 0xFB9B, 0xFB9C, 0xFB9D),
        [0x06B3] = (0xFB96, 0xFB97, 0xFB98, 0xFB99),
        [0x06BA] = (0xFB9E, 0xFB9F, 0x0000, 0x0000),
        [0x06BB] = (0xFBA0, 0xFBA1, 0xFBA2, 0xFBA3),
        [0x06BE] = (0xFBAA, 0xFBAB, 0xFBAC, 0xFBAD),
        [0x06C0] = (0xFBA4, 0xFBA5, 0x0000, 0x0000),
        [0x06C1] = (0xFBA6, 0xFBA7, 0xFBA8, 0xFBA9),
        [0x06C5] = (0xFBE0, 0xFBE1, 0x0000, 0x0000),
        [0x06C6] = (0xFBD9, 0xFBDA, 0x0000, 0x0000),
        [0x06C7] = (0xFBD7, 0xFBD8, 0x0000, 0x0000),
        [0x06C8] = (0xFBDB, 0xFBDC, 0x0000, 0x0000),
        [0x06C9] = (0xFBE2, 0xFBE3, 0x0000, 0x0000),
        [0x06CB] = (0xFBDE, 0xFBDF, 0x0000, 0x0000),
        [0x06CC] = (0xFBFC, 0xFBFD, 0xFBFE, 0xFBFF),
        [0x06D0] = (0xFBE4, 0xFBE5, 0xFBE6, 0xFBE7),
        [0x06D2] = (0xFBAE, 0xFBAF, 0x0000, 0x0000),
        [0x06D3] = (0xFBB0, 0xFBB1, 0x0000, 0x0000),
    };

    // lam + alef -> (isolee, finale)
    private static readonly Dictionary<char, (int Iso, int Fin)> LamAlef = new()
    {
        ['\u0622'] = (0xFEF5, 0xFEF6), ['\u0623'] = (0xFEF7, 0xFEF8), ['\u0625'] = (0xFEF9, 0xFEFA), ['\u0627'] = (0xFEFB, 0xFEFC),
    };

    private static bool JoinsToNext(char c) => Forms.TryGetValue(c, out var f) && f.Ini != 0;     // lettre a liaison double
    private static bool JoinsToPrev(char c) => Forms.TryGetValue(c, out var f) && f.Fin != 0;

    /// <summary>Met un texte arabe en formes de presentation (ce que stockent de nombreux PDF) : lettres liees, ligature lam-alef.</summary>
    public static string ArabicShape(string s)
    {
        var sb = new StringBuilder(s.Length);
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (!Forms.TryGetValue(c, out var f)) { sb.Append(c); continue; }
            bool prev = i > 0 && JoinsToNext(s[i - 1]);
            if (c == '\u0644' && i + 1 < s.Length && LamAlef.TryGetValue(s[i + 1], out var lig))
            {
                sb.Append(char.ConvertFromUtf32(prev ? lig.Fin : lig.Iso));
                i++;
                continue;
            }
            bool next = i + 1 < s.Length && JoinsToPrev(s[i + 1]) && f.Ini != 0;
            int cp = prev && next && f.Med != 0 ? f.Med
                   : prev && f.Fin != 0 ? f.Fin
                   : next && f.Ini != 0 ? f.Ini
                   : f.Iso != 0 ? f.Iso : c;
            sb.Append(char.ConvertFromUtf32(cp));
        }
        return sb.ToString();
    }

    /// <summary>Fusionne les rectangles contigus d'une meme ligne : pour l'arabe et l'hebreu, MuPDF renvoie un rectangle par lettre.</summary>
    public static List<(int X0, int Y0, int X1, int Y1)> MergeAdjacent(IEnumerable<(int X0, int Y0, int X1, int Y1)> rects, int gap = 1)
    {
        var result = new List<(int X0, int Y0, int X1, int Y1)>();
        foreach (var r in rects)
        {
            int idx = result.FindIndex(m => Math.Abs(m.Y0 - r.Y0) <= 2 && Math.Abs(m.Y1 - r.Y1) <= 2 && r.X0 <= m.X1 + gap && r.X1 >= m.X0 - gap);
            if (idx < 0) { result.Add(r); continue; }
            var m2 = result[idx];
            result[idx] = (Math.Min(m2.X0, r.X0), Math.Min(m2.Y0, r.Y0), Math.Max(m2.X1, r.X1), Math.Max(m2.Y1, r.Y1));
        }
        return result;
    }

    /// <summary>
    /// Texte copie : remet les formes de presentation arabes (ﻣﺮﺣﺒﺎ) en lettres normales (مرحبا) pour que le texte colle
    /// et se recherche normalement ailleurs. Le reste (pleine chasse CJK, ligatures latines) n'est pas touche.
    /// </summary>
    public static string NormalizeCopied(string s)
    {
        if (!s.Any(c => (c >= '\uFB50' && c <= '\uFDFF') || (c >= '\uFE70' && c <= '\uFEFF'))) return s;
        var sb = new StringBuilder(s.Length);
        foreach (char c in s)
            if ((c >= '\uFB50' && c <= '\uFDFF') || (c >= '\uFE70' && c <= '\uFEFF')) sb.Append(c.ToString().Normalize(NormalizationForm.FormKC));
            else sb.Append(c);
        return sb.ToString();
    }
}
