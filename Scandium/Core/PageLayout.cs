// =============================================================================
//  PageLayout.cs - moteur de mise en page des pages
//  Portage en C# de la logique de DisplayModel.cpp de SumatraPDF 3.6.1 :
//    * modes une page / deux pages / livre, continus ou non, lecture droite->gauche
//    * zoom virtuel (pourcentage, ajuster la page / la largeur / le contenu)
//    * calcul de la position de chaque page sur une grande "feuille" (le canevas)
//    * page courante, pages visibles, aller a la page, defilement avec changement de page
//    * pas de zoom (Ctrl +/-), etat de defilement, historique de navigation
//
//  Unites : toutes les tailles de page sont en "unites a 100 %" = pixels independants
//  de l'ecran (DIP) a 100 % de zoom, c'est-a-dire points PDF x 96/72.
//  Ce fichier ne depend pas de WinUI : il est teste sur Linux.
// =============================================================================
using System;
using System.Collections.Generic;

namespace Scandium;

internal sealed class PageInfo
{
    public SizeD Size;                 // taille de la page (unites a 100 %), avant rotation
    public RectD ContentBox;           // zone de contenu (unites a 100 %), avant rotation ; vide = inconnue
    public bool ContentKnown;

    public bool Shown;                 // la page fait-elle partie de la mise en page courante ?
    public RectD Pos;                  // position sur le canevas (apres zoom)
    public double ZoomReal;            // zoom reel applique a cette page
    public double VisibleRatio;        // fraction visible (0 a 1)
    public RectD OnScreen;             // position dans la zone visible
}

internal sealed class PageLayout
{
    public const double DipPerPt = 96.0 / 72.0;

    private readonly PageInfo[] _pages;
    private readonly Func<int, RectD?>? _contentBoxProvider;

    // --- Reglages de mise en page (valeurs de SumatraPDF : marges 2/4 + 3/3/5/1, espacement 4/4) ---
    public ThicknessD WindowMargin { get; set; } = new(Top: 5, Right: 7, Bottom: 7, Left: 5);
    public SizeD PageSpacing { get; set; } = new(4, 4);

    // --- Etat ---
    public int PageCount { get; }
    public PageArrangement Kind { get; private set; } = PageArrangement.Single;
    public bool Continuous { get; private set; } = true;
    public bool R2L { get; set; }                                    // lecture droite -> gauche (manga)
    public int Rotation { get; private set; }
    public double ZoomVirtual { get; private set; } = Z.FitPage;
    public double ZoomReal { get; private set; } = 1.0;
    public int StartPage { get; private set; } = 1;                  // 1ere page affichee (modes non continus)
    public SizeD Viewport { get; private set; } = new(800, 600);
    public double ViewX { get; private set; }
    public double ViewY { get; private set; }
    public SizeD Canvas { get; private set; }

    public NavHistory History { get; } = new();

    public int Columns => Z.Columns(Kind);
    public bool IsBook => Kind == PageArrangement.Book;

    public PageLayout(IReadOnlyList<SizeD> pageSizesPt, Func<int, RectD?>? contentBoxPtProvider = null)
    {
        PageCount = pageSizesPt.Count;
        _pages = new PageInfo[PageCount];
        for (int i = 0; i < PageCount; i++)
            _pages[i] = new PageInfo { Size = new SizeD(pageSizesPt[i].W * DipPerPt, pageSizesPt[i].H * DipPerPt) };

        if (contentBoxPtProvider != null)
        {
            _contentBoxProvider = p =>
            {
                RectD? r = contentBoxPtProvider(p);
                return r is { } b ? new RectD(b.X * DipPerPt, b.Y * DipPerPt, b.W * DipPerPt, b.H * DipPerPt) : null;
            };
        }
    }

    public PageInfo Page(int pageNo) => _pages[pageNo - 1];
    public bool ValidPageNo(int pageNo) => pageNo >= 1 && pageNo <= PageCount;

    // =========================================================================
    //  TAILLES ET ZOOM
    // =========================================================================
    private static RectD RotateRect(RectD r, SizeD page, int rot) => rot switch
    {
        90 => new RectD(page.H - r.Y - r.H, r.X, r.H, r.W),
        180 => new RectD(page.W - r.X - r.W, page.H - r.Y - r.H, r.W, r.H),
        270 => new RectD(r.Y, page.W - r.X - r.W, r.H, r.W),
        _ => r
    };

    private RectD ContentBoxOf(int pageNo)
    {
        PageInfo p = Page(pageNo);
        if (!p.ContentKnown)
        {
            RectD? box = _contentBoxProvider?.Invoke(pageNo);
            p.ContentBox = box ?? new RectD(0, 0, 0, 0);
            p.ContentKnown = true;
        }
        return p.ContentBox;
    }

    /// <summary>Taille de la page apres rotation, ou de son contenu si fitToContent.</summary>
    public SizeD PageSizeAfterRotation(int pageNo, bool fitToContent = false)
    {
        PageInfo p = Page(pageNo);
        SizeD s = p.Size;
        if (fitToContent)
        {
            RectD box = ContentBoxOf(pageNo);
            if (!box.IsEmpty) s = new SizeD(box.W, box.H);
        }
        return Rotation % 180 == 90 ? new SizeD(s.H, s.W) : s;
    }

    public double ZoomRealFromVirtualForPage(double zoomVirtual, int pageNo)
    {
        if (zoomVirtual != Z.FitWidth && zoomVirtual != Z.FitPage && zoomVirtual != Z.FitContent)
            return zoomVirtual * 0.01;

        int columns = Columns;
        bool fitContent = zoomVirtual == Z.FitContent;
        SizeD row;

        if (fitContent && columns > 1)
        {
            // Ajuste le contenu de toutes les pages de la rangee (on ne rogne que les bords exterieurs).
            int first = Z.FirstPageInRow(pageNo, columns, IsBook);
            int last = Z.LastPageInRow(pageNo, columns, IsBook, PageCount);
            RectD box = new(0, 0, 0, 0);
            double rowDx = 0;
            for (int i = first; i <= last; i++)
            {
                PageInfo p = Page(i);
                RectD pageBox = RotateRect(new RectD(0, 0, p.Size.W, p.Size.H), p.Size, Rotation);
                RectD cb = RotateRect(ContentBoxOf(i), p.Size, Rotation);
                if (cb.IsEmpty) cb = pageBox;
                box = box.Union(cb.Offset(rowDx, 0));
                rowDx += pageBox.W + PageSpacing.W;
            }
            row = new SizeD(box.W, box.H);
        }
        else
        {
            row = PageSizeAfterRotation(pageNo, fitContent);
            row = new SizeD(row.W * columns + PageSpacing.W * (columns - 1), row.H);
        }

        if (row.IsEmpty) return 0;
        double areaDx = Viewport.W - WindowMargin.Left - WindowMargin.Right;
        double areaDy = Viewport.H - WindowMargin.Top - WindowMargin.Bottom;
        if (areaDx <= 0 || areaDy <= 0) return 0;

        double zoomX = areaDx / row.W;
        double zoomY = areaDy / row.H;
        return zoomX < zoomY || zoomVirtual == Z.FitWidth ? zoomX : zoomY;
    }

    private void CalcZoomReal(double newZoomVirtual)
    {
        ZoomVirtual = newZoomVirtual;

        if (newZoomVirtual == Z.FitWidth || newZoomVirtual == Z.FitPage)
        {
            // Meme zoom pour toutes les pages : le plus petit, pour que la plus grande tienne.
            double minZoom = double.PositiveInfinity;
            for (int n = 1; n <= PageCount; n++)
            {
                if (!Page(n).Shown) continue;
                double z = ZoomRealFromVirtualForPage(newZoomVirtual, n);
                Page(n).ZoomReal = z;
                if (z < minZoom) minZoom = z;
            }
            if (!double.IsInfinity(minZoom)) ZoomReal = minZoom;
        }
        else if (newZoomVirtual == Z.FitContent)
        {
            double newZoom = ZoomRealFromVirtualForPage(newZoomVirtual, CurrentPageNo());
            if (newZoom > 8.0) newZoom = 8.0;           // pas plus de 800 % sur une page presque vide
            // on ne zoome pas pour quelques pixels seulement
            if (newZoom < ZoomReal || ZoomReal / newZoom < 0.95 ||
                ZoomReal < ZoomRealFromVirtualForPage(Z.FitPage, CurrentPageNo()))
                ZoomReal = newZoom;
            for (int n = 1; n <= PageCount; n++) Page(n).ZoomReal = ZoomReal;
        }
        else
        {
            ZoomReal = newZoomVirtual * 0.01;
            for (int n = 1; n <= PageCount; n++) Page(n).ZoomReal = ZoomReal;
        }
    }

    public double GetZoomReal(int pageNo)
    {
        if (Continuous) return Page(pageNo).ZoomReal;
        if (Kind == PageArrangement.Single) return ZoomRealFromVirtualForPage(ZoomVirtual, pageNo);

        pageNo = Z.FirstPageInRow(pageNo, Columns, IsBook);
        if (pageNo == PageCount || (pageNo == 1 && IsBook))
            return ZoomRealFromVirtualForPage(ZoomVirtual, pageNo);

        return Math.Min(ZoomRealFromVirtualForPage(ZoomVirtual, pageNo),
                        ZoomRealFromVirtualForPage(ZoomVirtual, pageNo + 1));
    }

    // =========================================================================
    //  MISE EN PAGE
    // =========================================================================
    /// <summary>Calcule la position de chaque page sur le canevas pour le zoom et la rotation donnes.</summary>
    public void Relayout(double newZoomVirtual, int newRotation)
    {
        Rotation = ((newRotation % 360) + 360) % 360;
        double currZoomReal = ZoomReal;
        CalcZoomReal(newZoomVirtual);
        double newViewX = currZoomReal > 0 ? ViewX * ZoomReal / currZoomReal : 0;
        ViewX = newViewX;

        int columns = Columns;
        bool book = IsBook;
        double currPosY = WindowMargin.Top;
        double[] colMax = { 0, 0 };
        int inRow = 0;
        double rowMaxDy = 0;

        for (int n = 1; n <= PageCount; n++)
        {
            PageInfo info = Page(n);
            if (!info.Shown) continue;

            SizeD size = PageSizeAfterRotation(n);
            double zoom = GetZoomReal(n);
            double dx = Math.Floor(size.W * zoom + 0.499);
            double dy = Math.Floor(size.H * zoom + 0.499);
            rowMaxDy = Math.Max(rowMaxDy, dy);

            // Livre : la couverture occupe la colonne de droite, la colonne de gauche reste vide.
            if (book && n == 1 && columns - inRow > 1) inRow++;
            colMax[inRow] = Math.Max(colMax[inRow], dx);

            info.Pos = new RectD(0, currPosY, dx, dy);
            inRow++;
            if (inRow == columns)
            {
                currPosY += rowMaxDy + PageSpacing.H;
                rowMaxDy = 0;
                inRow = 0;
            }
        }
        if (inRow != 0) currPosY += rowMaxDy + PageSpacing.H;

        double canvasDy = currPosY + WindowMargin.Bottom - PageSpacing.H;
        if (columns == 2 && PageCount == 1)
        {
            if (book) colMax[0] = colMax[1]; else colMax[1] = colMax[0];
        }
        double canvasDx = WindowMargin.Left + colMax[0] + (columns == 2 ? PageSpacing.W + colMax[1] : 0) + WindowMargin.Right;

        // Contenu plus etroit que la fenetre : on le centre.
        double offX = 0;
        if (canvasDx < Viewport.W)
        {
            ViewX = 0;
            offX = (Viewport.W - canvasDx) / 2;
            canvasDx = Viewport.W;
        }

        // Positions horizontales.
        inRow = 0;
        double pageOffX = offX + WindowMargin.Left;
        for (int n = 1; n <= PageCount; n++)
        {
            PageInfo info = Page(n);
            if (!info.Shown) continue;

            if (book && n == 1)
            {
                pageOffX += colMax[inRow] + PageSpacing.W;
                inRow++;
            }

            double dx = info.Pos.W;
            double x;
            if (columns == 1) x = pageOffX + (colMax[0] - dx) / 2;
            else if (inRow == 0) x = pageOffX + colMax[0] - dx;     // colonne de gauche : alignee a droite
            else x = pageOffX;                                       // colonne de droite : alignee a gauche

            if (book && n == 1 && !Continuous)      // couverture seule, centree
                x = offX + WindowMargin.Left + (colMax[0] + PageSpacing.W + colMax[1] - dx) / 2;

            if (R2L && columns > 1)
                x = canvasDx - x - dx;

            info.Pos = info.Pos with { X = x };
            pageOffX += colMax[inRow] + PageSpacing.W;
            inRow++;
            if (inRow == columns)
            {
                pageOffX = offX + WindowMargin.Left;
                inRow = 0;
            }
        }

        // Ne pas laisser d'espace vide a droite apres un dezoom.
        if (Viewport.W - (canvasDx - newViewX) > 0)
            ViewX = Math.Max(0, canvasDx - Viewport.W);

        // Contenu plus bas que la fenetre : on le centre verticalement.
        if (canvasDy < Viewport.H)
        {
            double offY = WindowMargin.Top + (Viewport.H - canvasDy) / 2 - WindowMargin.Top;
            for (int n = 1; n <= PageCount; n++)
                if (Page(n).Shown) Page(n).Pos = Page(n).Pos.Offset(0, offY);
            canvasDy = Viewport.H;
        }

        Canvas = new SizeD(Math.Max(canvasDx, Viewport.W), Math.Max(canvasDy, Viewport.H));
        ClampView();
        RecalcVisibleParts();
    }

    private void ClampView()
    {
        ViewX = Math.Clamp(ViewX, 0, Math.Max(0, Canvas.W - Viewport.W));
        ViewY = Math.Clamp(ViewY, 0, Math.Max(0, Canvas.H - Viewport.H));
    }

    public double MaxViewY => Math.Max(0, Canvas.H - Viewport.H);

    /// <summary>Met a jour la taille de la zone visible (fenetre redimensionnee) et recalcule.</summary>
    public void SetViewport(SizeD size)
    {
        if (size.IsEmpty || size == Viewport) return;
        ScrollState ss = GetScrollState();
        Viewport = size;
        Relayout(ZoomVirtual, Rotation);
        // Un zoom "ajuster" change quand la fenetre change : on garde la position de lecture.
        if (ZoomVirtual <= 0) SetScrollState(ss);
    }

    // =========================================================================
    //  PAGES VISIBLES / PAGE COURANTE
    // =========================================================================
    public void RecalcVisibleParts()
    {
        var view = new RectD(ViewX, ViewY, Viewport.W, Viewport.H);
        for (int n = 1; n <= PageCount; n++)
        {
            PageInfo p = Page(n);
            p.VisibleRatio = 0;
            if (!p.Shown) continue;

            RectD vis = p.Pos.Intersect(view);
            if (!vis.IsEmpty) p.VisibleRatio = (vis.W * vis.H) / (p.Pos.W * p.Pos.H);
            p.OnScreen = p.Pos.Offset(-ViewX, -ViewY);
        }
    }

    public int FirstVisiblePageNo()
    {
        for (int n = 1; n <= PageCount; n++)
            if (Page(n).Shown && Page(n).VisibleRatio > 0) return n;
        return StartPage;
    }

    /// <summary>Page courante : la premiere page en mode non continu, la plus visible en mode continu.</summary>
    /// <summary>
    /// Derniere page demandee par l'utilisateur (saisie, liens, changement de disposition...). En deux pages / livre,
    /// la rangee affichee commence par une page paire ou impaire selon le mode : on garde ici la page voulue pour l'afficher
    /// (numero de page, changement de disposition) au lieu de la premiere page de la rangee.
    /// </summary>
    public int FocusPage { get; private set; } = 1;

    /// <summary>Page a afficher dans la zone de numero de page : la page voulue si elle est dans la rangee visible.</summary>
    public int DisplayPageNo()
    {
        int cur = CurrentPageNo();
        if (Columns > 1 && ValidPageNo(FocusPage) && Z.FirstPageInRow(FocusPage, Columns, IsBook) == cur) return FocusPage;
        return cur;
    }

    public int CurrentPageNo()
    {
        if (!Continuous) return StartPage;

        int mostVisible = 0;
        double ratio = 0;
        int firstVisible = 0;
        bool anyVisible = false;
        for (int n = 1; n <= PageCount; n++)
        {
            PageInfo p = Page(n);
            if (!p.Shown || p.VisibleRatio <= 0) continue;
            if (!anyVisible) { firstVisible = n; anyVisible = true; }
            if (p.VisibleRatio > ratio + 0.0001) { ratio = p.VisibleRatio; mostVisible = n; }
        }
        if (mostVisible == 0)
        {
            if (anyVisible) return firstVisible;
            // Aucune page visible (vue dans un espace vide) : la page la plus proche du centre de la vue.
            int near = PageNextToPoint(new PointD(ViewX + Viewport.W / 2, ViewY + Viewport.H / 2));
            if (near == 0) return StartPage;
            return Columns > 1 ? Z.FirstPageInRow(near, Columns, IsBook) : near;
        }

        // Deux pages a egalite (modes a deux colonnes) : on garde la premiere de la rangee.
        if (Columns > 1) mostVisible = Z.FirstPageInRow(mostVisible, Columns, IsBook);
        return mostVisible;
    }

    /// <summary>Page situee sous un point du canevas (0 si aucune).</summary>
    public int PageNoByPoint(PointD canvasPt)
    {
        for (int n = 1; n <= PageCount; n++)
            if (Page(n).Shown && Page(n).Pos.Contains(canvasPt)) return n;
        return 0;
    }

    /// <summary>Page la plus proche d'un point du canevas (pour une selection qui sort des pages).</summary>
    public int PageNextToPoint(PointD canvasPt)
    {
        int best = 0;
        double bestDist = double.MaxValue;
        for (int n = 1; n <= PageCount; n++)
        {
            PageInfo p = Page(n);
            if (!p.Shown) continue;
            double dx = canvasPt.X < p.Pos.X ? p.Pos.X - canvasPt.X : canvasPt.X > p.Pos.Right ? canvasPt.X - p.Pos.Right : 0;
            double dy = canvasPt.Y < p.Pos.Y ? p.Pos.Y - canvasPt.Y : canvasPt.Y > p.Pos.Bottom ? canvasPt.Y - p.Pos.Bottom : 0;
            double d = dx * dx + dy * dy;
            if (d < bestDist) { bestDist = d; best = n; }
        }
        return best;
    }

    // =========================================================================
    //  MODE D'AFFICHAGE
    // =========================================================================
    private void SetShownPages(int newStartPage)
    {
        int columns = Columns;
        StartPage = newStartPage;
        if (IsBook && newStartPage == 1 && columns > 1) newStartPage--;

        for (int n = 1; n <= PageCount; n++)
        {
            PageInfo p = Page(n);
            p.Shown = Continuous || (n >= newStartPage && n < newStartPage + columns);
            p.VisibleRatio = 0;
        }
    }

    /// <summary>Premier calcul apres creation : choisit le mode et le zoom de depart.</summary>
    public void Initialize(PageArrangement kind, bool continuous, double zoom, int rotation, int startPage = 1)
    {
        Kind = kind;
        Continuous = continuous;
        Rotation = ((rotation % 360) + 360) % 360;
        SetShownPages(Math.Clamp(startPage, 1, PageCount));
        Relayout(zoom, Rotation);
        GoToPage(Math.Clamp(startPage, 1, PageCount), 0);     // comme SumatraPDF : on se place sur la page de depart (couverture, sens de lecture...)
    }

    public void SetDisplayMode(PageArrangement kind, bool continuous)
    {
        // On garde la PAGE que l'utilisateur regarde (SumatraPDF decale d'une page de Livre vers Deux pages : on evite).
        int currPage = DisplayPageNo();
        Kind = kind;
        Continuous = continuous;
        SetShownPages(Math.Clamp(currPage, 1, PageCount));
        Relayout(ZoomVirtual, Rotation);
        GoToPage(currPage, 0);
    }

    public void SetRotation(int rotation)
    {
        ScrollState ss = GetScrollState();
        Relayout(ZoomVirtual, rotation);
        SetScrollState(ss);
    }

    // =========================================================================
    //  NAVIGATION
    // =========================================================================
    private PointD ContentStart(int pageNo)
    {
        RectD box = RotateRect(ContentBoxOf(pageNo), Page(pageNo).Size, Rotation);
        if (box.IsEmpty) return new PointD(0, 0);
        double z = GetZoomReal(pageNo);
        return new PointD(Math.Floor(box.X * z), Math.Floor(box.Y * z));
    }

    /// <summary>Va a une page. scrollY = decalage dans la page ; scrollX < 0 = position horizontale par defaut.</summary>
    public void GoToPage(int pageNo, double scrollY = 0, bool addNavPoint = false, double scrollX = -1)
    {
        if (!ValidPageNo(pageNo)) return;
        if (addNavPoint) AddNavPoint();
        FocusPage = pageNo;

        // Deux colonnes : on demarre toujours sur la premiere page de la rangee.
        bool scrollToNextPage = false;
        if (Kind != PageArrangement.Single)
        {
            int requested = pageNo;
            pageNo = Z.FirstPageInRow(pageNo, Columns, IsBook);
            scrollToNextPage = requested != pageNo;      // on demandait la 2e page de la rangee
        }

        if (!Continuous)
        {
            SetShownPages(pageNo);
            Relayout(ZoomVirtual, Rotation);
        }
        else if (ZoomVirtual == Z.FitContent)
        {
            for (int i = PageCount; i > 0; i--) Page(i).VisibleRatio = i == pageNo ? 1.0 : 0;
            Relayout(ZoomVirtual, Rotation);
        }

        PageInfo info = Page(pageNo);

        if (ZoomVirtual == Z.FitContent)
        {
            // On ignore scrollX / scrollY : on se place la ou commence le contenu.
            PointD start = ContentStart(pageNo);
            scrollX = start.X;
            scrollY = start.Y;
            if (Columns > 1)
            {
                int last = Z.LastPageInRow(pageNo, Columns, IsBook, PageCount);
                scrollY = Math.Min(scrollY, ContentStart(last).Y);
            }
            ViewX = scrollX + info.Pos.X - WindowMargin.Left;
        }
        else if (scrollX >= 0) ViewX = scrollX;
        else if (pageNo == 1 && IsBook)
            ViewX = info.Pos.X - WindowMargin.Left;        // couverture : pas de vide a cote (comme SumatraPDF)
        else if (ViewX >= info.Pos.X + info.Pos.W)
            ViewX = info.Pos.X;                            // au moins une partie de la page doit etre visible
        else if (ViewX + Viewport.W <= info.Pos.X)
            ViewX = info.Pos.X - WindowMargin.Left;        // page entierement a droite de la vue (lecture droite -> gauche, forts zooms)
        // sinon : ViewX est conserve (deja ajuste par Relayout)
        if (scrollX >= 0 && scrollToNextPage) ViewX += info.Pos.W;      // on demandait la 2e page de la rangee (aussi en "Ajuster au contenu", comme SumatraPDF)

        ViewY = Continuous ? info.Pos.Y - WindowMargin.Top + scrollY : scrollY;
        if (!Continuous && ZoomVirtual == Z.FitContent) ViewY = scrollY + info.Pos.Y - WindowMargin.Top;

        ClampView();
        RecalcVisibleParts();
    }

    /// <summary>Hauteur de contenu a defiler ? (SumatraPDF : NeedVScroll)</summary>
    /// <summary>Une "ligne" de defilement : 16 DIP, mais 1 en page par page + "Ajuster a la page" (SumatraPDF OnVScroll).</summary>
    public double LineHeight => !Continuous && ZoomVirtual == Z.FitPage ? 1 : 16;
    // Marge de quelques pixels : en "Ajuster a la page" l'arrondi peut depasser la fenetre de 1 a 3 px, sans vrai besoin de defiler.
    private double ScrollSlack => ZoomVirtual == Z.FitPage ? 4 : 0.5;
    public bool NeedVScroll => Canvas.H > Viewport.H + ScrollSlack;
    public bool NeedHScroll => Canvas.W > Viewport.W + ScrollSlack;

    /// <summary>Page suivante (SumatraPDF : GoToNextPage). Si la page courante n'est que partiellement affichee, on commence par l'afficher en entier.</summary>
    public bool GoToNextPage(double scrollY = 0)
    {
        int columns = Columns;
        int current = CurrentPageNo();

        if (Continuous && ValidPageNo(current - columns) && ValidPageNo(current))
        {
            PageInfo prevInfo = Page(current - columns), cur = Page(current);
            double target = cur.Pos.Y - WindowMargin.Top;
            if (prevInfo.Shown && prevInfo.VisibleRatio > 0 && cur.VisibleRatio < 1.0 && Math.Abs(ViewY - target) > 1)
            {
                GoToPage(current, 0, false);
                return true;
            }
        }

        int firstPageInNewRow = Z.FirstPageInRow(Math.Min(current, PageCount), columns, IsBook) + columns;
        if (IsBook && current == 1 && columns > 1) firstPageInNewRow = 2;
        if (firstPageInNewRow > PageCount) return false;
        GoToPage(firstPageInNewRow, Math.Max(scrollY, 0), false);
        return true;
    }

    /// <summary>
    /// Page precedente (SumatraPDF : GoToPrevPage). scrollY = -1 : on arrive en bas de la page precedente.
    /// En continu, si le haut de la page courante est deja au-dessus de la vue, on commence par y revenir.
    /// </summary>
    public bool GoToPrevPage(double scrollY = 0)
    {
        int columns = Columns;
        int current = CurrentPageNo();
        if (!ValidPageNo(current)) return false;
        current = Z.FirstPageInRow(current, columns, IsBook);

        PageInfo cur = Page(current);
        double scrolledIn = ViewY - (cur.Pos.Y - WindowMargin.Top);     // de combien on est descendu dans la page courante
        if (ZoomVirtual == Z.FitContent)
        {
            if (scrolledIn <= ContentStart(current).Y) scrollY = 0;
        }
        else if (Continuous && scrolledIn > Math.Max(scrollY, 0) + 1)
        {
            GoToPage(current, Math.Max(scrollY, 0), false);
            return true;
        }

        if (current <= 1) return false;
        int prev = current - 1;
        if (columns > 1) prev = Z.FirstPageInRow(prev, columns, IsBook);
        if (prev < 1) return false;

        if (scrollY < 0)    // -1 : se placer en bas de la page precedente
        {
            GoToPage(prev, 0, false);
            ViewY = Continuous ? Math.Max(0, Page(prev).Pos.Bottom + WindowMargin.Bottom - Viewport.H) : MaxViewY;
            ClampView();
            RecalcVisibleParts();
            return true;
        }
        GoToPage(prev, scrollY, false);
        return true;
    }

    // ---- commandes clavier, comme SumatraPDF ----------------------------------------------------
    /// <summary>Fleche haut/bas, demi-page : defile s'il y a de quoi defiler (sans tourner la page), sinon change de page.</summary>
    public void KeyScrollV(int dir, double amount)
    {
        if (NeedVScroll) SetViewOffset(ViewX, ViewY + dir * amount);
        else if (dir > 0) GoToNextPage(0);
        else GoToPrevPage(-1);
    }

    /// <summary>Hauteur d'un "ecran" (SumatraPDF : nPage de la barre de defilement) : 95 % de la vue, 100 % en "Ajuster a la page".</summary>
    public double PageStep => Viewport.H * (ZoomVirtual == Z.FitPage ? 1.0 : 0.95);

    /// <summary>Maj + fleche haut/bas (SumatraPDF : SB_HALF_PAGEUP/DOWN = nPage / 2) ; sans rien a defiler, change de page (en haut de la page precedente).</summary>
    public void KeyScrollHalfPage(int dir)
    {
        if (NeedVScroll) SetViewOffset(ViewX, ViewY + dir * PageStep / 2);
        else if (dir > 0) GoToNextPage(0);
        else GoToPrevPage(0);
    }

    /// <summary>Fleche gauche/droite : defile s'il y a de quoi defiler, sinon change de page.</summary>
    public void KeyScrollH(int dir, double amount)
    {
        if (NeedHScroll) SetViewOffset(ViewX + dir * amount, ViewY);
        else if (dir > 0) GoToNextPage(0);
        else GoToPrevPage(0);
    }

    /// <summary>Espace / Page suiv. / Entree (et Maj+) : defile d'un ecran (95 %, 100 % en "page entiere") puis, au bout, change de page.</summary>
    public void KeyScrollPage(int dir)
    {
        double before = ViewY;
        if (ZoomVirtual != Z.FitContent) SetViewOffset(ViewX, ViewY + dir * PageStep);
        if (Math.Abs(ViewY - before) >= 0.5) return;
        if (dir > 0) GoToNextPage(0); else GoToPrevPage(-1);
    }

    public void GoToFirstPage()
    {
        if (Continuous) GoToPage(1, 0, true);
        else if (StartPage != 1) GoToPage(1, 0, true);
        else { ViewY = 0; RecalcVisibleParts(); }
    }

    public void GoToLastPage()
    {
        int target = Z.FirstPageInRow(PageCount, Columns, IsBook);
        if (CurrentPageNo() != target) GoToPage(target, 0, true);
        else { ViewY = MaxViewY; RecalcVisibleParts(); }       // deja sur la derniere rangee : on va tout en bas (SumatraPDF : SB_BOTTOM)
    }

    // =========================================================================
    //  DEFILEMENT
    // =========================================================================
    public void SetViewOffset(double x, double y)
    {
        ViewX = x;
        ViewY = y;
        ClampView();
        RecalcVisibleParts();
    }

    public void ScrollXBy(double dx) => SetViewOffset(ViewX + dx, ViewY);

    /// <summary>
    /// Defile verticalement. En mode non continu, quand on atteint le bord de la page,
    /// passe a la page suivante / precedente si changePage (comme SumatraPDF).
    /// </summary>
    public void ScrollYBy(double dy, bool changePage)
    {
        double newY = ViewY + dy;

        if (!Continuous && changePage)
        {
            double max = MaxViewY;
            if (dy < 0 && ViewY <= 0.5)
            {
                if (GoToPrevPage(-1)) return;
            }
            else if (dy > 0 && ViewY >= max - 0.5)
            {
                if (GoToNextPage(0)) return;
            }
        }

        if (Continuous && changePage)
        {
            // En continu le changement de page est naturel ; on ne fait que defiler.
        }

        SetViewOffset(ViewX, newY);
    }

    /// <summary>Amene un rectangle du canevas dans la zone visible (resultat de recherche, lien...).</summary>
    public void ScrollToRect(int pageNo, RectD canvasRect, double padding = 24)
    {
        if (!ValidPageNo(pageNo)) return;

        if (!Page(pageNo).Shown)
            GoToPage(pageNo, 0, false);

        // Les coordonnees du rectangle sont relatives a la page : on les replace sur le canevas.
        var view = new RectD(ViewX, ViewY, Viewport.W, Viewport.H);
        bool fullyVisible = canvasRect.X >= view.X + padding && canvasRect.Right <= view.Right - padding &&
                            canvasRect.Y >= view.Y + padding && canvasRect.Bottom <= view.Bottom - padding;
        if (fullyVisible) return;

        double x = ViewX, y = ViewY;
        if (canvasRect.X < view.X + padding || canvasRect.Right > view.Right - padding)
            x = canvasRect.X + canvasRect.W / 2 - Viewport.W / 2;
        y = canvasRect.Y + canvasRect.H / 2 - Viewport.H / 2;
        SetViewOffset(x, y);
    }

    // =========================================================================
    //  ETAT DE DEFILEMENT / HISTORIQUE
    // =========================================================================
    public ScrollState GetScrollState()
    {
        int page = Continuous ? FirstVisiblePageNo() : StartPage;
        if (!ValidPageNo(page)) page = 1;
        PageInfo p = Page(page);

        // Marges encore visibles : rien de special a retenir.
        double sx = p.Pos.X - ViewX, sy = p.Pos.Y - ViewY;
        double x = sx <= 0 && p.Pos.W > 0 ? -sx / p.Pos.W : -1;
        double y = sy <= 0 && p.Pos.H > 0 ? -sy / p.Pos.H : -1;
        return new ScrollState(page, x, y);
    }

    public void SetScrollState(ScrollState ss)
    {
        if (!ValidPageNo(ss.Page)) return;
        GoToPage(ss.Page, 0, false);
        if (ss.X < 0 && ss.Y < 0) return;

        PageInfo p = Page(ss.Page);
        double x = ss.X < 0 ? ViewX : p.Pos.X + ss.X * p.Pos.W;
        double y = ss.Y < 0 ? ViewY : p.Pos.Y + ss.Y * p.Pos.H;
        SetViewOffset(x, y);
    }

    public void AddNavPoint() => History.Add(GetScrollState());

    public bool CanNavigate(int dir) => History.CanNavigate(dir);

    public void Navigate(int dir)
    {
        ScrollState? target = History.Navigate(dir, GetScrollState());
        if (target is { } t) SetScrollState(t);
    }

    // =========================================================================
    //  ZOOM
    // =========================================================================
    /// <summary>
    /// Change le zoom. fixViewportPt : point de la zone visible qui doit rester fixe
    /// (zoom a la molette sous le curseur).
    /// </summary>
    public void SetZoomVirtual(double zoom, PointD? fixViewportPt = null)
    {
        if (zoom > 0) zoom = Math.Clamp(zoom, Z.Min, Z.Max);
        if (!Z.IsValid(zoom)) return;

        bool scrollToFit = zoom == Z.FitPage || zoom == Z.FitContent;
        if (ZoomVirtual == zoom && (fixViewportPt.HasValue || !scrollToFit)) return;

        ScrollState ss = GetScrollState();
        int centerPage = 0;
        double fx = 0, fy = 0;
        if (fixViewportPt is { } fix)
        {
            var canvasPt = new PointD(fix.X + ViewX, fix.Y + ViewY);
            centerPage = PageNoByPoint(canvasPt);
            if (centerPage > 0)
            {
                PageInfo p = Page(centerPage);
                fx = (canvasPt.X - p.Pos.X) / p.Pos.W;
                fy = (canvasPt.Y - p.Pos.Y) / p.Pos.H;
            }
        }
        if (scrollToFit) ss = new ScrollState(CurrentPageNo(), -1, -1);

        Relayout(zoom, Rotation);
        SetScrollState(ss);

        if (centerPage > 0 && fixViewportPt is { } f && Page(centerPage).Shown)
        {
            // Remet le point choisi la ou il etait a l'ecran.
            PageInfo p = Page(centerPage);
            double nx = p.Pos.X + fx * p.Pos.W - f.X;
            double ny = p.Pos.Y + fy * p.Pos.H - f.Y;
            SetViewOffset(nx, ny);
        }
    }

    /// <summary>Zoom courant en %, ou (asReal) la valeur reelle quand un mode "ajuster" est actif.</summary>
    public double GetZoomVirtual(bool asReal = false) => ZoomVirtual > 0 || !asReal ? ZoomVirtual : ZoomReal * 100;

    /// <summary>
    /// Niveau de zoom suivant / precedent (Ctrl + / Ctrl -). Meme logique que SumatraPDF :
    /// on suit la suite de niveaux standard, avec "Ajuster la page" et "Ajuster la largeur"
    /// comme etapes intermediaires quand on les rencontre ; renvoie alors le MODE (Z.FitPage...).
    /// </summary>
    public double GetNextZoomStep(bool zoomIn)
    {
        double towards = zoomIn ? Z.Max : Z.Min;
        double curr = GetZoomVirtual(true);
        if (curr == towards) return towards;

        double pageZoom = double.PositiveInfinity, widthZoom = double.PositiveInfinity;
        for (int n = 1; n <= PageCount; n++)
        {
            if (!Page(n).Shown) continue;
            pageZoom = Math.Min(pageZoom, ZoomRealFromVirtualForPage(Z.FitPage, n));
            widthZoom = Math.Min(widthZoom, ZoomRealFromVirtualForPage(Z.FitWidth, n));
        }
        pageZoom *= 100;
        widthZoom *= 100;

        const double Fuzz = 0.01;
        double newZoom = towards;
        if (curr + Fuzz < towards)
        {
            foreach (double level in Z.Levels)
                if (level - Fuzz > curr) { newZoom = level; break; }

            if (curr + Fuzz < pageZoom && pageZoom < newZoom - Fuzz) newZoom = Z.FitPage;
            else if (curr + Fuzz < widthZoom && widthZoom < newZoom - Fuzz) newZoom = Z.FitWidth;
        }
        else if (curr - Fuzz > towards)
        {
            for (int i = Z.Levels.Length - 1; i >= 0; i--)
                if (Z.Levels[i] + Fuzz < curr) { newZoom = Z.Levels[i]; break; }

            // On saute "Ajuster la largeur" s'il donne la meme valeur que "Ajuster la page".
            if (newZoom + Fuzz < widthZoom && widthZoom < curr - Fuzz && widthZoom != pageZoom) newZoom = Z.FitWidth;
            else if (newZoom + Fuzz < pageZoom && pageZoom < curr - Fuzz) newZoom = Z.FitPage;
        }
        return newZoom;
    }

    public void ZoomIn(PointD? fix = null) => SetZoomVirtual(GetNextZoomStep(true), fix);
    public void ZoomOut(PointD? fix = null) => SetZoomVirtual(GetNextZoomStep(false), fix);
}
