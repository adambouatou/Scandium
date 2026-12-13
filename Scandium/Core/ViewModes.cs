// =============================================================================
//  ViewModes.cs - modes d'affichage et niveaux de zoom
//  Reproduit DisplayMode.h / DisplayModel.cpp de SumatraPDF 3.6.1 :
//    une page, deux pages (facing), livre (book view = page de couverture seule),
//    chacun en mode continu ou non ; zoom "virtuel" (pourcentage, ajuster la page,
//    la largeur ou le contenu) et suite de niveaux de zoom standard.
// =============================================================================
using System;

namespace Scandium;

internal enum PageArrangement
{
    Single,   // une page
    Facing,   // deux pages cote a cote
    Book      // livre : la premiere page (couverture) est seule
}

/// <summary>Valeurs speciales du zoom "virtuel" (celles de SumatraPDF).</summary>
internal static class Z
{
    public const double FitPage = -1;
    public const double FitWidth = -2;
    public const double FitContent = -3;
    public const double Invalid = -99;
    public const double Min = 8.33;     // en %
    public const double Max = 6400;     // en %
    public const double Actual = 100;

    public static bool IsValid(double z) => z > 0 || z == FitPage || z == FitWidth || z == FitContent;

    // Niveaux de zoom de SumatraPDF (ceux d'Adobe Reader, plus quelques intermediaires).
    public static readonly double[] Levels =
    {
        8.33, 12.5, 18, 25, 33.33, 50, 66.67, 75,
        100, 125, 150, 200, 300, 400, 600, 800, 1000,
        1200, 1600, 2000, 2400, 3200, 4800, 6400
    };

    public static string Label(double z) => z switch
    {
        FitPage => L.T("Ajuster à la page"),
        FitWidth => L.T("Ajuster à la largeur"),
        FitContent => L.T("Ajuster au contenu"),
        _ => $"{Math.Round(z, z < 100 && Math.Abs(z - Math.Round(z)) > 0.05 ? 1 : 0)} %"
    };

    public static int Columns(PageArrangement kind) => kind == PageArrangement.Single ? 1 : 2;

    /// <summary>Numero de la premiere page de la rangee contenant pageNo (1-based).</summary>
    public static int FirstPageInRow(int pageNo, int columns, bool showCover)
    {
        if (showCover && columns > 1) pageNo++;
        int first = pageNo - ((pageNo - 1) % columns);
        if (showCover && columns > 1 && first > 1) first--;
        return first;
    }

    public static int LastPageInRow(int pageNo, int columns, bool showCover, int pageCount)
    {
        int last = FirstPageInRow(pageNo, columns, showCover) + columns - 1;
        if (showCover && pageNo < columns) last--;
        return Math.Min(last, pageCount);
    }
}
