using System;

namespace Scandium;

/// <summary>
/// Molette de la souris : portage direct de SumatraPDF 3.6.1 (Canvas.cpp, CanvasOnMouseWheel + OnVScroll/OnHScroll).
///  - continu : meme defilement ligne par ligne, sans jamais tourner de page (la page change naturellement) ;
///  - page par page, page(s) entierement visible(s) ou zoom "contenu" : N crans = 1 page (3 chez Sumatra ; reglable, 1 par defaut), accumulateur signe ;
///  - page par page avec defilement : une "ligne" (16 DIP) toutes les 40 unites de molette (3 lignes par cran) ;
///    si une ligne a ete demandee et que rien n'a bouge (bord atteint), la page tourne :
///    haut = page precedente (arrivee en bas), bas = page suivante.
/// Maj + molette = horizontal, sans jamais tourner la page.
/// </summary>
internal sealed class WheelPager
{
    public const int WheelDelta = 120;
    /// <summary>Crans de molette pour tourner une page quand la page tient a l'ecran (SumatraPDF : 3 ; ici 1 par defaut, reglable).</summary>
    public int NotchesPerPage { get; set; } = 1;
    private int PageFlipDelta => WheelDelta * Math.Clamp(NotchesPerPage, 1, 3);
    public const int DeltaPerLine = WheelDelta / 3;       // 40 : reglage Windows "3 lignes par cran"
    public const double HLineDip = 16;

    private int _accum;

    public void Reset() => _accum = 0;

    /// <summary>delta > 0 : vers le haut. Renvoie true si le mouvement est gere ici.</summary>
    public bool Handle(PageLayout layout, int delta, bool shift)
    {
        if (delta == 0) return false;
        bool continuous = layout.Continuous;
        if (!shift && !continuous)
        {
            bool flipPage = layout.ZoomVirtual == Z.FitContent || !layout.NeedVScroll;
            if (flipPage)
            {
                _accum += delta;
                if (_accum >= PageFlipDelta) { layout.GoToPrevPage(0); _accum -= PageFlipDelta; }
                else if (_accum <= -PageFlipDelta) { layout.GoToNextPage(0); _accum += PageFlipDelta; }
                return true;
            }
        }

        _accum += delta;
        double prevY = layout.ViewY;
        bool didScrollByLine = false;
        double line = shift ? HLineDip : layout.LineHeight;
        while (_accum <= -DeltaPerLine)
        {
            if (shift) layout.ScrollXBy(line); else layout.SetViewOffset(layout.ViewX, layout.ViewY + line);
            _accum += DeltaPerLine; didScrollByLine = true;
        }
        while (_accum >= DeltaPerLine)
        {
            if (shift) layout.ScrollXBy(-line); else layout.SetViewOffset(layout.ViewX, layout.ViewY - line);
            _accum -= DeltaPerLine; didScrollByLine = true;
        }

        // Page par page : si on a voulu defiler mais que rien n'a bouge, on tourne la page.
        if (shift || continuous || !didScrollByLine) return true;
        if (Math.Abs(layout.ViewY - prevY) >= 0.5) return true;
        if (delta > 0) layout.GoToPrevPage(-1); else layout.GoToNextPage(0);
        return true;
    }
}

/// <summary>
/// Ctrl + molette : zoom continu, portage de SumatraPDF 3.6.1 (Canvas.cpp, ZoomByMouseWheel, gWheelZoomRelative = true).
/// Les crans recus a moins de 150 ms les uns des autres forment UN geste : le zoom de depart est memorise et le facteur
/// est calcule sur la somme des crans (un cran de 120 vaut 10 : c'est aussi la valeur d'un pincement de pave tactile).
/// </summary>
internal sealed class ZoomWheel
{
    public const double GestureGapMs = 150;
    private double _lastMs = double.NegativeInfinity, _initialZoom;
    private int _accum;

    /// <summary>Nouveau zoom (en %) pour un cran de molette. nowMs : horloge en millisecondes ; currentZoom : zoom reel actuel en %.</summary>
    public double Next(double nowMs, int delta, double currentZoom)
    {
        bool first = nowMs - _lastMs >= GestureGapMs;
        _lastMs = nowMs;
        if (first) { _initialZoom = currentZoom; _accum = 0; }

        if (delta == WheelPager.WheelDelta) delta = 10;
        else if (delta == -WheelPager.WheelDelta) delta = -10;
        _accum += delta;

        double factor = 1.0 + Math.Abs(_accum) / 100.0;
        if (_accum < 0) factor = 1.0 / factor;
        return _initialZoom * factor;
    }
}
