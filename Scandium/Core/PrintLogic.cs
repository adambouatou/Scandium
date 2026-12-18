// =============================================================================
//  PrintLogic.cs  -  logique d'impression PURE (aucune dependance Windows/WinUI)
//  Testable sans interface : lecture d'une etendue de pages ("1-5, 8, 11-"),
//  liste des feuilles a imprimer (copies, assemblage), calcul de la position
//  de la page sur le papier. L'apercu et l'impression utilisent EXACTEMENT
//  le meme calcul (ComputeLayout) : ce que l'on voit est ce qui sort.
// =============================================================================
using System;
using System.Collections.Generic;
using System.Globalization;

namespace Scandium;

internal enum PrintScope { All, Current, Range }
internal enum PrintSubset { All, Even, Odd }

/// <summary>Mise a l'echelle : reduire si trop grand / ajuster a la page / taille reelle (100 %) / pourcentage libre.</summary>
internal enum PrintFit { Shrink, Fit, Actual, Custom }

internal enum PrintDuplex { None, LongEdge, ShortEdge }

/// <summary>Position de la page sur la feuille, en pixels de l'imprimante.</summary>
internal readonly record struct SheetLayout(int Rotation, int DestW, int DestH, int X, int Y);

internal static class PrintLogic
{
    public const int MaxCopies = 999;

    // -------------------------------------------------------------------------
    //  Etendue de pages : "1-5, 8, 11-13", "3-" (jusqu'a la fin), "-4" (jusqu'a 4)
    // -------------------------------------------------------------------------
    /// <summary>
    /// Chiffres pleine chasse (１２３), arabo-indiens (١٢٣) ou persans (۱۲۳) -> chiffres ASCII ; virgules et points-virgules
    /// chinois / japonais / arabes -> ',' ; espaces entre deux nombres ("1 3") -> ',' ; tirets typographiques -> '-'.
    /// </summary>
    public static string NormalizeRangeText(string text)
    {
        var sb = new System.Text.StringBuilder(text.Length);
        foreach (char c in text)
        {
            if (char.IsDigit(c) && c > '9') { int v = (int)char.GetNumericValue(c); sb.Append(v is >= 0 and <= 9 ? (char)('0' + v) : c); }
            else if (c is '，' or '、' or '،' or '；' or '؛') sb.Append(',');
            else if (c is '－' or '‐' or '‑' or '−' or '～' or '〜') sb.Append('-');
            else sb.Append(c);
        }
        string t = sb.ToString();
        // espace(s) entre deux chiffres, sans tiret autour : separateur
        return System.Text.RegularExpressions.Regex.Replace(t, @"(?<=\d)\s+(?=\d)", ",");
    }

    /// <summary>Renvoie la liste CROISSANTE, SANS doublon, des pages (1-based).</summary>
    public static bool TryParseRange(string? text, int pageCount, out List<int> pages, out string error)
    {
        pages = new List<int>();
        error = "";
        if (pageCount < 1) { error = L.T("Le document est vide."); return false; }
        if (string.IsNullOrWhiteSpace(text))
        {
            error = L.T("Entrez un numéro de page ou une étendue, par exemple 1-5, 8.");
            return false;
        }

        text = NormalizeRangeText(text);
        var wanted = new bool[pageCount + 1];
        foreach (string rawToken in text.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries))
        {
            string token = StripSpaces(rawToken).Replace('–', '-').Replace('—', '-');
            if (token.Length == 0) continue;

            int dash = token.IndexOf('-');
            int from, to;
            if (dash < 0)
            {
                if (!TryNumber(token, out from)) { error = L.F($"« {rawToken.Trim()} » n'est pas un numéro de page."); return false; }
                to = from;
            }
            else
            {
                string a = token.Substring(0, dash), b = token.Substring(dash + 1);
                if (a.Length == 0 && b.Length == 0) { error = L.T("Étendue incomplète."); return false; }
                if (a.Length == 0) from = 1;
                else if (!TryNumber(a, out from)) { error = L.F($"« {rawToken.Trim()} » n'est pas une étendue valide."); return false; }
                if (b.Length == 0) to = pageCount;
                else if (!TryNumber(b, out to)) { error = L.F($"« {rawToken.Trim()} » n'est pas une étendue valide."); return false; }
                if (from > to) (from, to) = (to, from);
            }

            if (from < 1 || to < 1) { error = L.T("Les pages commencent à 1."); return false; }
            if (from > pageCount || to > pageCount)
            {
                error = pageCount > 1 ? L.F($"Ce document n'a que {pageCount} pages.") : L.F($"Ce document n'a que {pageCount} page.");
                return false;
            }
            for (int p = from; p <= to; p++) wanted[p] = true;
        }

        for (int p = 1; p <= pageCount; p++) if (wanted[p]) pages.Add(p);
        if (pages.Count == 0) { error = L.T("Aucune page à imprimer."); return false; }
        return true;
    }

    private static string StripSpaces(string s)
    {
        var sb = new System.Text.StringBuilder(s.Length);
        foreach (char c in s) if (!char.IsWhiteSpace(c)) sb.Append(c);
        return sb.ToString();
    }

    private static bool TryNumber(string s, out int value)
    {
        value = 0;
        if (s.Length == 0 || s.Length > 9) return false;
        foreach (char c in s) if (c < '0' || c > '9') return false;
        return int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out value);
    }

    // -------------------------------------------------------------------------
    //  Pages a imprimer (etendue + pages paires / impaires)
    // -------------------------------------------------------------------------
    public static bool TryBuildPages(PrintScope scope, int currentPage, string? rangeText, PrintSubset subset,
                                     int pageCount, out List<int> pages, out string error)
    {
        error = "";
        pages = new List<int>();
        if (pageCount < 1) { error = L.T("Le document est vide."); return false; }

        List<int> basePages;
        switch (scope)
        {
            case PrintScope.Current:
                basePages = new List<int> { Math.Clamp(currentPage, 1, pageCount) };
                break;
            case PrintScope.Range:
                if (!TryParseRange(rangeText, pageCount, out basePages, out error)) return false;
                break;
            default:
                basePages = new List<int>(pageCount);
                for (int p = 1; p <= pageCount; p++) basePages.Add(p);
                break;
        }

        foreach (int p in basePages)
        {
            if (subset == PrintSubset.Even && p % 2 != 0) continue;
            if (subset == PrintSubset.Odd && p % 2 == 0) continue;
            pages.Add(p);
        }
        if (pages.Count == 0)
        {
            error = subset == PrintSubset.Even ? L.T("Aucune page paire dans cette sélection.")
                  : subset == PrintSubset.Odd ? L.T("Aucune page impaire dans cette sélection.")
                  : L.T("Aucune page à imprimer.");
            return false;
        }
        return true;
    }

    // -------------------------------------------------------------------------
    //  Feuilles : N pages par feuille, ordre inverse, copies
    //  Chaque feuille est la liste de ses pages (1-based). Avec des copies non
    //  assemblees, la MEME feuille revient de suite (meme instance) : un seul rendu.
    //  Assemblees : A B C - A B C      Non assemblees : A A - B B - C C
    // -------------------------------------------------------------------------
    public static readonly int[] PagesPerSheetChoices = { 1, 2, 4, 6, 9 };

    public static int ClampCopies(double value)
    {
        if (double.IsNaN(value) || double.IsInfinity(value)) return 1;
        return (int)Math.Clamp(Math.Round(value), 1, MaxCopies);
    }

    public static double ClampScale(double percent)
    {
        if (double.IsNaN(percent) || double.IsInfinity(percent)) return 100;
        return Math.Clamp(percent, 10, 400);
    }

    public static List<int[]> BuildSheets(IReadOnlyList<int> pages, int pagesPerSheet, bool reverse, int copies, bool collate)
    {
        pagesPerSheet = Math.Max(1, pagesPerSheet);
        copies = Math.Clamp(copies, 1, MaxCopies);

        var one = new List<int[]>();
        for (int i = 0; i < pages.Count; i += pagesPerSheet)
        {
            int n = Math.Min(pagesPerSheet, pages.Count - i);
            var sheet = new int[n];
            for (int k = 0; k < n; k++) sheet[k] = pages[i + k];
            one.Add(sheet);
        }
        if (reverse) one.Reverse();

        var result = new List<int[]>(one.Count * copies);
        if (collate && copies > 1)
        {
            for (int c = 0; c < copies; c++) result.AddRange(one);
        }
        else
        {
            foreach (int[] sheet in one)
                for (int c = 0; c < copies; c++) result.Add(sheet);
        }
        return result;
    }

    // -------------------------------------------------------------------------
    //  N pages par feuille : grille et cases
    // -------------------------------------------------------------------------
    public static (int Cols, int Rows) Grid(int pagesPerSheet) => pagesPerSheet switch
    {
        2 => (2, 1),
        4 => (2, 2),
        6 => (3, 2),
        9 => (3, 3),
        _ => (1, 1)
    };

    /// <summary>Les cases de la feuille (pixels imprimante, relatives a la zone imprimable). Un petit espace separe les cases.</summary>
    public static List<(int X, int Y, int W, int H)> CellRects(int areaW, int areaH, int dpiX, int dpiY, int pagesPerSheet)
    {
        (int cols, int rows) = Grid(pagesPerSheet);
        areaW = Math.Max(1, areaW); areaH = Math.Max(1, areaH);
        int gapX = cols > 1 ? Math.Max(1, dpiX / 8) : 0;       // environ 3 mm
        int gapY = rows > 1 ? Math.Max(1, dpiY / 8) : 0;
        int cellW = Math.Max(1, (areaW - gapX * (cols - 1)) / cols);
        int cellH = Math.Max(1, (areaH - gapY * (rows - 1)) / rows);

        var list = new List<(int, int, int, int)>(cols * rows);
        for (int r = 0; r < rows; r++)
            for (int c = 0; c < cols; c++)
                list.Add((c * (cellW + gapX), r * (cellH + gapY), cellW, cellH));
        return list;
    }

    /// <summary>La feuille doit-elle etre en paysage pour bien contenir ces pages ? (orientation automatique)</summary>
    public static bool AutoLandscape(double wPt, double hPt, int userRotation, int pagesPerSheet)
    {
        int rot = ((userRotation % 360) + 360) % 360;
        if (rot % 180 != 0) (wPt, hPt) = (hPt, wPt);
        (int cols, int rows) = Grid(pagesPerSheet);
        return cols * wPt > rows * hPt;
    }

    /// <summary>
    /// Calcule rotation, taille et position de la page dans la zone imprimable.
    /// wPt/hPt : taille de la page PDF en points ; areaW/areaH : zone imprimable en pixels.
    /// Une page paysage sur du papier portrait (ou l'inverse) est pivotee de 90 degres.
    /// </summary>
    public static SheetLayout ComputeLayout(double wPt, double hPt, int userRotation,
                                            int dpiX, int dpiY, int areaW, int areaH, PrintFit fit,
                                            double scalePercent = 100, bool autoRotate = true)
    {
        if (!(wPt > 0 && wPt < 1e6) || !(hPt > 0 && hPt < 1e6)) { wPt = 595; hPt = 842; }      // 0, negatif, NaN, infini : A4
        if (dpiX <= 0) dpiX = 300;
        if (dpiY <= 0) dpiY = dpiX;
        if (areaW <= 0) areaW = 1;
        if (areaH <= 0) areaH = 1;

        int rotation = ((userRotation % 360) + 360) % 360;
        if (rotation % 180 != 0) (wPt, hPt) = (hPt, wPt);

        if (autoRotate && (wPt > hPt) != (areaW > areaH))
        {
            // Comme SumatraPDF : page paysage sur papier portrait -> 270 (le haut de la page reste a gauche, jamais a l'envers) ;
            // page portrait sur papier paysage -> 90.
            rotation = (rotation + (wPt > hPt ? 270 : 90)) % 360;
            (wPt, hPt) = (hPt, wPt);
        }

        double devW = wPt * dpiX / 72.0;
        double devH = hPt * dpiY / 72.0;
        double toFit = Math.Min(areaW / devW, areaH / devH);
        double factor = fit switch
        {
            PrintFit.Actual => 1.0,
            PrintFit.Custom => ClampScale(scalePercent) / 100.0,
            PrintFit.Fit => toFit,
            _ => Math.Min(1.0, toFit)
        };

        int destW = (int)Math.Clamp(Math.Round(devW * factor), 1, 100000);
        int destH = (int)Math.Clamp(Math.Round(devH * factor), 1, 100000);
        return new SheetLayout(rotation, destW, destH, (areaW - destW) / 2, (areaH - destH) / 2);
    }

    /// <summary>Niveaux de gris d'un pixel BGR (poids entiers : somme = 256).</summary>
    public static byte Gray(byte b, byte g, byte r) => (byte)((29 * b + 150 * g + 77 * r) >> 8);

    /// <summary>
    /// Place toutes les pages d'une feuille (1 a 9). Les coordonnees sont celles de la zone imprimable.
    /// Avec plusieurs pages par feuille : chaque page est ajustee a sa case et jamais pivotee.
    /// L'apercu et l'impression passent tous les deux par cette fonction.
    /// </summary>
    public static List<SheetLayout> PlaceSheet(IReadOnlyList<(double W, double H)> pageSizes, int userRotation,
                                               int dpiX, int dpiY, int areaW, int areaH,
                                               int pagesPerSheet, PrintFit fit, double scalePercent,
                                               bool autoRotate = true, (int L, int T, int R, int B)? margins = null)
    {
        // Marges choisies : la page est placee dans la zone imprimable reduite de ces marges.
        int ml = 0, mt = 0;
        if (margins is { } m)
        {
            ml = Math.Max(0, m.L); mt = Math.Max(0, m.T);
            areaW = Math.Max(1, areaW - ml - Math.Max(0, m.R));
            areaH = Math.Max(1, areaH - mt - Math.Max(0, m.B));
        }
        var cells = CellRects(areaW, areaH, dpiX, dpiY, pagesPerSheet);
        var result = new List<SheetLayout>(pageSizes.Count);
        bool single = pagesPerSheet <= 1;
        for (int i = 0; i < pageSizes.Count && i < cells.Count; i++)
        {
            var cell = cells[i];
            SheetLayout l = ComputeLayout(pageSizes[i].W, pageSizes[i].H, userRotation, dpiX, dpiY, cell.W, cell.H,
                                          single ? fit : PrintFit.Fit, scalePercent, autoRotate: single && autoRotate);
            result.Add(l with { X = ml + cell.X + l.X, Y = mt + cell.Y + l.Y });
        }
        return result;
    }

    /// <summary>Marges proposees dans la boite (en mm) : 0 = celles du pilote (zone imprimable).</summary>
    public static readonly double[] MarginChoicesMm = { 0, 5, 10, 20 };

    /// <summary>
    /// Marge voulue (mm, mesuree depuis le bord du PAPIER) convertie en pixels a l'interieur de la zone imprimable.
    /// Si la zone non imprimable de l'imprimante est deja plus grande que la marge, rien n'est ajoute de ce cote.
    /// </summary>
    public static (int L, int T, int R, int B) MarginPx(double mm, int dpiX, int dpiY, int physW, int physH, int offX, int offY, int areaW, int areaH)
    {
        if (mm <= 0) return (0, 0, 0, 0);
        double mx = mm * dpiX / 25.4, my = mm * dpiY / 25.4;
        int l = (int)Math.Max(0, Math.Round(mx - offX)), t = (int)Math.Max(0, Math.Round(my - offY));
        int r = (int)Math.Max(0, Math.Round(mx - (physW - offX - areaW))), b = (int)Math.Max(0, Math.Round(my - (physH - offY - areaH)));
        // jamais plus de 40 % de la zone de chaque cote
        l = Math.Min(l, areaW * 2 / 5); r = Math.Min(r, areaW * 2 / 5);
        t = Math.Min(t, areaH * 2 / 5); b = Math.Min(b, areaH * 2 / 5);
        return (l, t, r, b);
    }
}
