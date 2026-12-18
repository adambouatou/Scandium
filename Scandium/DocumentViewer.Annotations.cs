// =============================================================================
//  DocumentViewer.Annotations.cs
//  Annotations dans la zone de lecture (comportement de SumatraPDF) :
//    * creation : surlignage / soulignement / ondule / barre depuis la selection de texte,
//      autres types a l'endroit du clic droit (ou au centre de la zone visible)
//    * clic sur une annotation = la selectionner ; glisser = la deplacer ; poignees = redimensionner
//      (seulement les types deplacables, comme dans SumatraPDF) ; double clic = proprietes
//    * clic droit sur une annotation (y compris un surlignage) = la selectionner pour le menu contextuel
// =============================================================================
using System;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml.Input;
using Windows.UI;

namespace Scandium;

internal sealed partial class DocumentViewer
{
    // ---- selection d'annotation ----
    private int _annPage;                                 // numero de page (1 = premiere), 0 = aucune
    private int _annIndex = -1;
    private AnnotInfo? _annInfo;
    private (double X0, double Y0, double X1, double Y1) _annRect;    // fractions de la page
    private (double X0, double Y0, double X1, double Y1) _annOrig;
    private int _annHandle = -1;                          // 0..3 = coins pendant un redimensionnement
    private double _annStartFx, _annStartFy;
    private int _ctxPage;                                 // page / position du dernier clic droit
    private double _ctxFx, _ctxFy;

    public event Action? AnnotationsChanged;                      // une annotation a ete creee, modifiee ou supprimee
    public event Action<int, int>? AnnotationEditRequested;       // (page, index) : ouvrir la fenetre de proprietes

    public bool HasAnnotSelection => _annPage > 0 && _annIndex >= 0 && _annInfo != null;
    public AnnotInfo? SelectedAnnotation => _annInfo;
    public int SelectedAnnotationPage => _annPage;

    private static string AuthorName => Environment.UserName;

    private void ResetAnnotSelection()
    {
        _annPage = 0; _annIndex = -1; _annInfo = null; _annHandle = -1;
    }

    public void ClearAnnotSelection()
    {
        if (_annPage == 0 && _annIndex < 0) return;
        ResetAnnotSelection();
        RedrawSelection();
    }

    private static (double X0, double Y0, double X1, double Y1) Frac(PixelRect r, double nW, double nH) =>
        (r.X0 / nW, r.Y0 / nH, r.X1 / nW, r.Y1 / nH);

    private static bool IsMarkup(AnnotType t) => t is AnnotType.Highlight or AnnotType.Underline or AnnotType.Squiggly or AnnotType.StrikeOut;

    /// <summary>Redessine une page apres une modification (le fond et les tuiles sont recalcules).</summary>
    public void InvalidatePage(int page)
    {
        _under.Remove(page);
        if (_views.TryGetValue(page, out PageView? v)) { v.UnderKey = null; v.Key = default; }
        RefreshPages();
    }

    private (int Index, AnnotType Type, PixelRect Rect)? AnnotAtPoint(DocumentTab tab, int page, double fx, double fy, bool includeMarkup)
    {
        if (!tab.Doc.SupportsAnnotations || tab.HideAnnots) return null;      // annotations masquees : on ne peut pas les toucher
        PageLayout layout = tab.Layout;
        (float scale, double nW, double nH) = Native(layout, page);
        var rects = tab.Doc.GetAnnotationRects(page - 1, scale, layout.Rotation, -1);
        if (rects == null) return null;
        double px = fx * nW, py = fy * nH;
        const double tol = 3;
        for (int i = rects.Length - 1; i >= 0; i--)        // la derniere dessinee est au-dessus
        {
            (AnnotType t, PixelRect r) = rects[i];
            if (IsMarkup(t) && !includeMarkup) continue;
            if (px >= r.X0 - tol && px <= r.X1 + tol && py >= r.Y0 - tol && py <= r.Y1 + tol) return (i, t, r);
        }
        return null;
    }

    private void SelectAnnotation(DocumentTab tab, int page, int index)
    {
        PageLayout layout = tab.Layout;
        (float scale, double nW, double nH) = Native(layout, page);
        var rects = tab.Doc.GetAnnotationRects(page - 1, scale, layout.Rotation, -1);
        if (rects == null || index < 0 || index >= rects.Length || nW < 1 || nH < 1) return;
        AnnotInfo? info = tab.Doc.GetAnnotation(page - 1, index);
        if (info == null) return;
        tab.ClearSelection();
        _annPage = page; _annIndex = index; _annInfo = info;
        _annRect = _annOrig = Frac(rects[index].Rect, nW, nH);
        RedrawSelection();
    }

    private void ReloadSelectedAnnotation(DocumentTab tab)
    {
        if (!HasAnnotSelection) return;
        PageLayout layout = tab.Layout;
        (float scale, double nW, double nH) = Native(layout, _annPage);
        var rects = tab.Doc.GetAnnotationRects(_annPage - 1, scale, layout.Rotation, -1);
        AnnotInfo? info = tab.Doc.GetAnnotation(_annPage - 1, _annIndex);
        if (rects == null || info == null || _annIndex >= rects.Length || nW < 1 || nH < 1) { ResetAnnotSelection(); return; }
        _annInfo = info;
        _annRect = _annOrig = Frac(rects[_annIndex].Rect, nW, nH);
    }

    // ---- souris : appui ----
    private bool TryBeginAnnotDrag(PointerRoutedEventArgs e, DocumentTab tab, int page, double fx, double fy)
    {
        if (!tab.Doc.SupportsAnnotations || tab.HideAnnots) return false;
        PageInfo p = tab.Layout.Page(page);

        // Poignees de l'annotation deja selectionnee
        if (HasAnnotSelection && _annPage == page && _annInfo is { Resizable: true })
        {
            double tolX = 8 / Math.Max(1, p.Pos.W), tolY = 8 / Math.Max(1, p.Pos.H);
            var r = _annRect;
            (double x, double y)[] corners = { (r.X0, r.Y0), (r.X1, r.Y0), (r.X0, r.Y1), (r.X1, r.Y1) };
            for (int i = 0; i < 4; i++)
                if (Math.Abs(fx - corners[i].x) <= tolX && Math.Abs(fy - corners[i].y) <= tolY)
                {
                    _drag = Drag.AnnotResize; _annHandle = i; _annOrig = _annRect;
                    _movedWhilePressed = false;
                    _surface.CapturePointer(e.Pointer);
                    _surface.SetCursorShape(i is 0 or 3 ? InputSystemCursorShape.SizeNorthwestSoutheast : InputSystemCursorShape.SizeNortheastSouthwest);
                    e.Handled = true;
                    return true;
                }
        }

        var hit = AnnotAtPoint(tab, page, fx, fy, includeMarkup: false);
        if (hit == null)
        {
            if (HasAnnotSelection) ClearAnnotSelection();
            return false;
        }

        SelectAnnotation(tab, page, hit.Value.Index);
        if (!HasAnnotSelection) return false;
        e.Handled = true;

        if (_clickCount == 2) { AnnotationEditRequested?.Invoke(page, hit.Value.Index); return true; }

        if (_annInfo is { Moveable: true })
        {
            _drag = Drag.AnnotMove; _annHandle = -1;
            _annStartFx = fx; _annStartFy = fy; _annOrig = _annRect;
            _movedWhilePressed = false;
            _surface.CapturePointer(e.Pointer);
            _surface.SetCursorShape(InputSystemCursorShape.SizeAll);
        }
        return true;
    }

    // ---- souris : deplacement ----
    private void DragAnnotation(DocumentTab tab, Windows.Foundation.Point pos)
    {
        if (!HasAnnotSelection) return;
        PageInfo p = tab.Layout.Page(_annPage);
        if (p.Pos.W < 1 || p.Pos.H < 1) return;
        double fx = (pos.X - p.Pos.X) / p.Pos.W, fy = (pos.Y - p.Pos.Y) / p.Pos.H;
        var o = _annOrig;

        if (_drag == Drag.AnnotMove)
        {
            double dx = fx - _annStartFx, dy = fy - _annStartFy;
            double w = o.X1 - o.X0, h = o.Y1 - o.Y0;
            double x0 = Math.Clamp(o.X0 + dx, 0, Math.Max(0, 1 - w)), y0 = Math.Clamp(o.Y0 + dy, 0, Math.Max(0, 1 - h));
            _annRect = (x0, y0, x0 + w, y0 + h);
        }
        else if (_drag == Drag.AnnotResize)
        {
            fx = Math.Clamp(fx, 0, 1); fy = Math.Clamp(fy, 0, 1);
            double x0 = o.X0, y0 = o.Y0, x1 = o.X1, y1 = o.Y1;
            if (_annHandle is 0 or 2) x0 = fx; else x1 = fx;
            if (_annHandle is 0 or 1) y0 = fy; else y1 = fy;
            double minW = 6 / p.Pos.W, minH = 6 / p.Pos.H;
            _annRect = (Math.Min(x0, x1), Math.Min(y0, y1), Math.Max(Math.Max(x0, x1), Math.Min(x0, x1) + minW), Math.Max(Math.Max(y0, y1), Math.Min(y0, y1) + minH));
        }
        _movedWhilePressed = true;
        RedrawSelection();
    }

    // ---- souris : relachement ----
    private void CommitAnnotDrag(DocumentTab tab)
    {
        if (!HasAnnotSelection) return;
        var r = _annRect; var o = _annOrig;
        bool changed = Math.Abs(r.X0 - o.X0) > 0.0005 || Math.Abs(r.Y0 - o.Y0) > 0.0005 ||
                       Math.Abs(r.X1 - o.X1) > 0.0005 || Math.Abs(r.Y1 - o.Y1) > 0.0005;
        if (!changed) { _annRect = _annOrig; RedrawSelection(); return; }

        PageLayout layout = tab.Layout;
        (float scale, double nW, double nH) = Native(layout, _annPage);
        int page = _annPage;
        try
        {
            tab.Doc.MoveAnnotation(page - 1, _annIndex, scale, layout.Rotation, r.X0 * nW, r.Y0 * nH, r.X1 * nW, r.Y1 * nH);
        }
        catch (Exception ex)
        {
            _annRect = _annOrig;
            RedrawSelection();
            Notify?.Invoke(L.T("Déplacement impossible : ") + ex.Message);
            return;
        }
        InvalidatePage(page);
        ReloadSelectedAnnotation(tab);
        RedrawSelection();
        AnnotationsChanged?.Invoke();
    }

    // ---- dessin de la selection ----
    private void DrawAnnotSelection(PageView v, PageInfo p)
    {
        if (_annPage != v.No || _annIndex < 0) return;
        var r = _annRect;
        double x = r.X0 * p.Pos.W, y = r.Y0 * p.Pos.H, w = (r.X1 - r.X0) * p.Pos.W, h = (r.Y1 - r.Y0) * p.Pos.H;
        v.Overlay.Children.Add(MakeRect(x, y, w, h, Color.FromArgb(0x14, Accent.R, Accent.G, Accent.B), Accent, 1.5));
        if (_annInfo is { Resizable: true })
        {
            const double s = 9;
            foreach ((double cx, double cy) in new[] { (x, y), (x + w, y), (x, y + h), (x + w, y + h) })
                v.Overlay.Children.Add(MakeRect(cx - s / 2, cy - s / 2, s, s, Color.FromArgb(0xFF, 255, 255, 255), Accent, 1.5));
        }
    }

    // ---- clic droit ----
    /// <summary>Appele au clic droit : retient l'endroit (pour creer une annotation) et selectionne l'annotation visee.</summary>
    private bool PrepareAnnotContext(DocumentTab tab, int page, double fx, double fy)
    {
        _ctxPage = page; _ctxFx = fx; _ctxFy = fy;
        if (page <= 0) { if (HasAnnotSelection) ClearAnnotSelection(); return false; }
        var hit = AnnotAtPoint(tab, page, fx, fy, includeMarkup: true);
        if (hit != null && IsMarkup(hit.Value.Type) && tab.HasSelection) hit = null;     // on garde la selection de texte (pour Copier)
        if (hit != null) { SelectAnnotation(tab, page, hit.Value.Index); return HasAnnotSelection; }
        if (HasAnnotSelection) ClearAnnotSelection();
        return false;
    }

    // =========================================================================
    //  API pour la fenetre principale
    // =========================================================================
    /// <summary>
    /// Cree une annotation du type voulu. Surlignage, soulignement, ondule et barre : sur le texte selectionne.
    /// Les autres : a l'endroit du dernier clic droit (atContext) sinon au centre de la zone visible.
    /// </summary>
    public bool CreateAnnotation(AnnotType type, bool atContext)
    {
        DocumentTab? tab = _tab;
        if (tab?.Layout == null) return false;
        if (!tab.Doc.SupportsAnnotations) { Notify?.Invoke(L.T("Les annotations ne sont possibles que dans les fichiers PDF.")); return false; }
        if (tab.Doc.HideAnnotations) { Notify?.Invoke(L.T("Les annotations sont masquées : réaffichez-les d'abord.")); return false; }
        PageLayout layout = tab.Layout;

        try
        {
            if (IsMarkup(type)) return CreateMarkup(tab, type);

            int page; double fx, fy;
            if (atContext && _ctxPage > 0) { page = _ctxPage; fx = _ctxFx; fy = _ctxFy; }
            else
            {
                var c = new PointD(_scroller.HorizontalOffset + _scroller.ViewportWidth / 2, _scroller.VerticalOffset + _scroller.ViewportHeight / 2);
                page = layout.PageNoByPoint(c);
                if (page == 0) page = layout.PageNextToPoint(c);
                if (page == 0) page = Math.Max(1, layout.DisplayPageNo());
                PageInfo pi = layout.Page(page);
                fx = Math.Clamp((c.X - pi.Pos.X) / Math.Max(1, pi.Pos.W), 0, 1) - 0.1;
                fy = Math.Clamp((c.Y - pi.Pos.Y) / Math.Max(1, pi.Pos.H), 0, 1) - 0.05;
                fx = Math.Clamp(fx, 0, 1); fy = Math.Clamp(fy, 0, 1);
            }

            (float scale, double nW, double nH) = Native(layout, page);
            int idx = tab.Doc.CreateAnnotation(page - 1, type, scale, layout.Rotation, fx * nW, fy * nH, AuthorName);
            AfterCreate(tab, page, idx, type);
            return true;
        }
        catch (Exception ex)
        {
            Notify?.Invoke(L.T("Annotation impossible : ") + ex.Message);
            return false;
        }
    }

    private bool CreateMarkup(DocumentTab tab, AnnotType type)
    {
        PageLayout layout = tab.Layout;
        if (tab.TextSel is not { } s)
        {
            Notify?.Invoke(L.T("Sélectionnez d'abord le texte à annoter."));
            return false;
        }
        int lo = Math.Min(s.PageA, s.PageB), hi = Math.Max(s.PageA, s.PageB);
        int created = 0, lastPage = 0, lastIdx = -1;
        for (int pg = lo; pg <= hi; pg++)
        {
            if (SelectionOnPage(s, pg, layout.Rotation, tab.Doc) is not { } sel) continue;
            (float scale, double nW, double nH) = Native(layout, pg);
            int idx = tab.Doc.CreateMarkupAnnotation(pg - 1, type, scale, layout.Rotation,
                sel.ax * nW, sel.ay * nH, sel.bx * nW, sel.by * nH, sel.g, AuthorName);
            if (idx >= 0) { created++; lastPage = pg; lastIdx = idx; InvalidatePage(pg); }
        }
        tab.TextSel = null;
        if (created == 0) { RedrawSelection(); Notify?.Invoke(L.T("Aucun texte dans la sélection.")); return false; }

        ResetAnnotSelection();
        if (created == 1 && lastPage > 0) SelectAnnotation(tab, lastPage, lastIdx);
        else RedrawSelection();
        AnnotationsChanged?.Invoke();
        return true;
    }

    private void AfterCreate(DocumentTab tab, int page, int idx, AnnotType type)
    {
        InvalidatePage(page);
        tab.ClearSelection();
        SelectAnnotation(tab, page, idx);
        AnnotationsChanged?.Invoke();
        if (type is AnnotType.Text or AnnotType.FreeText) AnnotationEditRequested?.Invoke(page, idx);
    }

    public void DeleteSelectedAnnotation()
    {
        DocumentTab? tab = _tab;
        if (tab?.Layout == null || !HasAnnotSelection) return;
        int page = _annPage, idx = _annIndex;
        try { tab.Doc.DeleteAnnotation(page - 1, idx); }
        catch (Exception ex) { Notify?.Invoke(L.T("Suppression impossible : ") + ex.Message); return; }
        ResetAnnotSelection();
        InvalidatePage(page);
        RedrawSelection();
        AnnotationsChanged?.Invoke();
    }

    /// <summary>Applique les proprietes modifiees d'une annotation (fenetre de proprietes).</summary>
    public void ApplyAnnotation(int page, AnnotInfo info, int mask)
    {
        DocumentTab? tab = _tab;
        if (tab?.Layout == null) return;
        tab.Doc.UpdateAnnotation(page - 1, info, mask);
        InvalidatePage(page);
        if (_annPage == page && _annIndex == info.Index) { ReloadSelectedAnnotation(tab); RedrawSelection(); }
        AnnotationsChanged?.Invoke();
    }

    /// <summary>Selectionne une annotation precise (utilise par la fenetre de proprietes).</summary>
    public void EditSelect(int page, int index)
    {
        DocumentTab? tab = _tab;
        if (tab?.Layout == null) return;
        if (_annPage == page && _annIndex == index) return;
        SelectAnnotation(tab, page, index);
    }

    /// <summary>Masque ou reaffiche toutes les annotations (menu "Masquer les annotations").</summary>
    public void SetHideAnnotations(bool hide)
    {
        DocumentTab? tab = _tab;
        if (tab == null) return;
        tab.HideAnnots = hide;
        tab.Doc.HideAnnotations = hide;
        if (hide) ResetAnnotSelection();
        InvalidateRender();
        foreach (PageView v in _views.Values) { _under.Remove(v.No); v.UnderKey = null; }
        RefreshPages();
        RedrawSelection();
    }
}
