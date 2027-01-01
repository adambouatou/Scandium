// =============================================================================
//  StartupOptions.cs - options de la ligne de commande (comme SumatraPDF)
//    Scandium.exe fichier1.pdf fichier2.pdf -page 12 -zoom fitwidth -view book
//                        -presentation -fullscreen -invert-colors
//  Associer les .pdf a ce programme (clic droit > Ouvrir avec) passe par ici.
// =============================================================================
using System;
using System.Collections.Generic;
using System.Globalization;

namespace Scandium;

internal sealed class StartupOptions
{
    public List<string> Files { get; } = new();
    public int? Page { get; private set; }
    public double? Zoom { get; private set; }
    public PageArrangement? View { get; private set; }
    public bool? Continuous { get; private set; }
    public bool Presentation { get; private set; }
    public bool Fullscreen { get; private set; }
    public bool InvertColors { get; private set; }
    public (int X, int Y)? WindowPos { get; private set; }      // -pos X,Y   : position de la fenetre (onglet detache)
    public (int W, int H)? WindowSize { get; private set; }    // -size L,H   : taille de la fenetre
    /// <summary>-backing FICHIER : copie temporaire contenant des annotations non enregistrees (onglet detache) ; ouverte a la place du fichier.</summary>
    public string? BackingPath { get; private set; }

    public static StartupOptions Parse(IEnumerable<string> args)
    {
        var o = new StartupOptions();
        using IEnumerator<string> e = args.GetEnumerator();
        bool more = e.MoveNext();

        string? Next() => e.MoveNext() ? e.Current : null;

        while (more)
        {
            string a = e.Current;
            bool consumed = false;

            if (a.StartsWith('-') && a.Length > 1)
            {
                switch (a.TrimStart('-').ToLowerInvariant())
                {
                    case "page":
                        if (int.TryParse(Next(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int p) && p > 0) o.Page = p;
                        break;
                    case "zoom":
                        o.Zoom = ParseZoom(Next());
                        break;
                    case "view":
                        ParseView(Next(), o);
                        break;
                    case "presentation": o.Presentation = true; break;
                    case "fullscreen": o.Fullscreen = true; break;
                    case "invert-colors": o.InvertColors = true; break;
                    case "backing": o.BackingPath = Next(); break;
                    case "pos": o.WindowPos = ParsePair(Next()); break;
                    case "size": { var sz = ParsePair(Next()); if (sz is { } z && z.X > 200 && z.Y > 150) o.WindowSize = (z.X, z.Y); break; }
                }
                more = e.MoveNext();
                consumed = true;
            }
            if (!consumed)
            {
                o.Files.Add(a);
                more = e.MoveNext();
            }
        }
        return o;
    }

    private static (int X, int Y)? ParsePair(string? s)
    {
        if (s == null) return null;
        string[] p = s.Split(',');
        return p.Length == 2 && int.TryParse(p[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int a)
            && int.TryParse(p[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int b) ? (a, b) : null;
    }

    /// <summary>Comme SumatraPDF (Flags.cpp, ParseZoomValue) : "fit page" / "fitpage" / "fit-page"..., sinon un pourcentage ("150" ou "150%") ;
    /// une valeur illisible ou inferieure a 1 donne la taille reelle (100 %).</summary>
    private static double? ParseZoom(string? s)
    {
        if (s == null) return null;
        string t = s.Trim().ToLowerInvariant();
        switch (t)
        {
            case "fitpage": case "fit-page": case "fit page": return Z.FitPage;
            case "fitwidth": case "fit-width": case "fit width": return Z.FitWidth;
            case "fitcontent": case "fit-content": case "fit content": return Z.FitContent;
        }
        t = t.TrimEnd('%');
        if (!double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out double z) || !(z >= 1)) return Z.Actual;      // !(z >= 1) : attrape aussi NaN
        return Math.Clamp(z, Z.Min, Z.Max);
    }

    private static void ParseView(string? s, StartupOptions o)
    {
        switch (s?.ToLowerInvariant().Replace(" ", "").Replace("-", ""))
        {
            case "singlepage": case "single": o.View = PageArrangement.Single; o.Continuous = false; break;
            case "continuous": case "continuoussinglepage": o.View = PageArrangement.Single; o.Continuous = true; break;
            case "facing": case "twopages": o.View = PageArrangement.Facing; o.Continuous = false; break;
            case "continuousfacing": o.View = PageArrangement.Facing; o.Continuous = true; break;
            case "book": case "bookview": o.View = PageArrangement.Book; o.Continuous = false; break;
            case "continuousbook": o.View = PageArrangement.Book; o.Continuous = true; break;
        }
    }
}
