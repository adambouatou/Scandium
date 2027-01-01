// =============================================================================
//  DocumentViewer.cs  -  la zone de lecture
//  Relie le moteur de mise en page (PageLayout, portage de SumatraPDF) a l'ecran :
//    * un ScrollViewer + un grand canevas aux dimensions du document
//    * uniquement les pages visibles (+ une marge) existent en memoire : elles sont
//      rendues par MuPDF dans un thread de fond, par ZONE quand le zoom est eleve
//    * souris : selection de texte (clic, double clic, triple clic, glisser, sur
//      plusieurs pages), selection rectangulaire (Ctrl + glisser), deplacement de la
//      page (glisser sur une zone sans texte, bouton du milieu), liens, molette,
//      zoom Ctrl + molette sous le curseur
//    * copie du texte et des images
// =============================================================================
using System;
using System.Threading;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading.Tasks;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;
using Windows.UI;
using Rectangle = Microsoft.UI.Xaml.Shapes.Rectangle;

namespace Scandium;

/// <summary>Ce qui se trouve sous un clic droit (pour construire le menu contextuel).</summary>
internal sealed record ContextInfo(Windows.Foundation.Point Position, int Page, bool OverImage, PdfLink? Link, bool HasSelection, bool OverAnnotation = false);

internal sealed partial class DocumentViewer
{
    private readonly ScrollViewer _scroller;
    private readonly PageSurface _surface;
    private readonly DispatcherQueue _dispatcher;
    private readonly Dictionary<int, PageView> _views = new();
    private readonly DispatcherQueueTimer _autoScrollTimer;
    private readonly DispatcherQueueTimer _engineTimer;     // 8 s sans affichage : on vide aussi le cache du moteur (images decodees, polices)
    private readonly DispatcherQueueTimer _memLogTimer;     // journal de performance : memoire toutes les 2 s
    private readonly DispatcherQueueTimer _idleTimer;       // 3 s sans affichage : on rend a Windows la memoire des reserves

    private DocumentTab? _tab;
    private bool _refreshQueued;

    // --- souris ---
    private enum Drag { None, Pan, Text, Rect, AnnotMove, AnnotResize }
    private Drag _drag;
    private SelectGranularity _granularity;
    private int _anchorPage;
    private double _anchorFx, _anchorFy;
    private Windows.Foundation.Point _panStartPointer;
    private double _panStartX, _panStartY;
    private Windows.Foundation.Point _lastPointerInScroller;
    private PdfLink? _pendingLink;
    private bool _movedWhilePressed;
    private long _lastClickTicks;
    private Windows.Foundation.Point _lastClickPos;
    private int _clickCount;
    private readonly WheelPager _wheel = new();
    private readonly ZoomWheel _zoomWheel = new();
    public int WheelNotchesPerPage { get => _wheel.NotchesPerPage; set => _wheel.NotchesPerPage = value; }

    // --- reglages ---
    public ColorMode Colors { get; set; } = ColorMode.Normal;
    public bool Presentation { get; set; }

    public event Action? StateChanged;                 // page courante, zoom, selection... : l'interface se met a jour
    public event Action<string>? Notify;               // message court (barre de notification)
    public event Action<ContextInfo>? ContextRequested;

    public DocumentTab? Tab => _tab;
    private PageLayout? Layout => _tab?.Layout;
    private double Dpi => _scroller.XamlRoot?.RasterizationScale ?? 1.0;

    // Echelle de l'ecran (125 %, 150 %...) : elle change quand la fenetre passe sur un autre ecran ou quand l'utilisateur modifie l'echelle de
    // Windows. Les pages deja rendues ont alors la mauvaise definition (floues ou sur-dimensionnees) : on les refait a la nouvelle echelle.
    private XamlRoot? _scaleRoot;
    private double _lastScale = 1.0;

    private void HookScreenScale()
    {
        XamlRoot? root = _scroller.XamlRoot;
        if (root == null || ReferenceEquals(root, _scaleRoot)) return;
        if (_scaleRoot != null) _scaleRoot.Changed -= OnScreenScaleChanged;
        _scaleRoot = root;
        _lastScale = root.RasterizationScale;
        root.Changed += OnScreenScaleChanged;
    }

    private void OnScreenScaleChanged(XamlRoot sender, XamlRootChangedEventArgs args)
    {
        double scale = sender.RasterizationScale;
        if (Math.Abs(scale - _lastScale) < 0.001) return;
        _lastScale = scale;
        ClearCache();
        if (Layout != null) ApplyLayout(invalidateRenders: true);
    }

    public DocumentViewer(ScrollViewer scroller, PageSurface surface, DispatcherQueue dispatcher)
    {
        _scroller = scroller;
        _surface = surface;
        _dispatcher = dispatcher;

        _surface.Background = new SolidColorBrush(Color.FromArgb(0, 0, 0, 0));   // necessaire pour recevoir la souris
        _scroller.ViewChanged += (_, _) => OnScrolled();
        _scroller.SizeChanged += (_, _) => OnViewportChanged();
        _scroller.Loaded += (_, _) => HookScreenScale();

        _surface.PointerPressed += OnPointerPressed;
        _surface.PointerMoved += OnPointerMoved;
        _surface.PointerReleased += OnPointerReleased;
        _surface.PointerCaptureLost += (_, _) => EndDrag();
        _surface.PointerWheelChanged += OnPointerWheel;
        _surface.RightTapped += OnRightTapped;

        _autoScrollTimer = dispatcher.CreateTimer();
        _autoScrollTimer.Interval = TimeSpan.FromMilliseconds(30);
        _autoScrollTimer.IsRepeating = true;
        _autoScrollTimer.Tick += (_, _) => AutoScrollTick();
        _idleTimer = dispatcher.CreateTimer();
        _idleTimer.Interval = TimeSpan.FromSeconds(3);
        _idleTimer.IsRepeating = false;
        _idleTimer.Tick += (_, _) => ReleaseIdleMemory();
        _engineTimer = dispatcher.CreateTimer();
        _engineTimer.Interval = TimeSpan.FromSeconds(8);
        _engineTimer.IsRepeating = false;
        _engineTimer.Tick += (_, _) => TrimEngine();
        _memLogTimer = dispatcher.CreateTimer();
        _memLogTimer.Interval = TimeSpan.FromSeconds(2);
        _memLogTimer.IsRepeating = true;
        _memLogTimer.Tick += (_, _) => LogMemory();
        if (Perf.Enabled) _memLogTimer.Start();
    }

    /// <summary>Apres une longue pause, le cache du moteur est vide : il se reconstruit tout seul au rendu suivant, et la memoire retombe vers le minimum.</summary>
    private void TrimEngine()
    {
        PdfDocument? doc = _tab?.Doc;
        if (doc == null) return;
        _ = Task.Run(() => { doc.TrimEngineMemory(); MemoryTrimmer.Trim(); });
    }

    /// <summary>Nombre d'onglets de document ouverts (pour le journal de memoire).</summary>
    public int OpenTabCount;

    private void LogMemory()
    {
        try
        {
            var proc = System.Diagnostics.Process.GetCurrentProcess();
            int tiles = 0;
            foreach (PageView pv in _views.Values) tiles += pv.Tiles.Count;
            Perf.Log($"memoire : privee {proc.PrivateMemorySize64 / 1048576} Mo, working set {proc.WorkingSet64 / 1048576} Mo, tas gere {GC.GetTotalMemory(false) / 1048576} Mo, "
                   + $"onglets {OpenTabCount}, tuiles {tiles}, reserve de bitmaps {_tilePoolCount}, apercus {_under.Count}, avance {_prefetch.Count}, pages affichees {_views.Count}");
        }
        catch (Exception swallowed) { Diag.Note("DocumentViewer:137", swallowed); }
    }

    // =========================================================================
    //  AFFICHAGE D'UN ONGLET
    // =========================================================================
    public void Attach(DocumentTab? tab)
    {
        EndDrag();
        ResetAnnotSelection();
        _ctxPage = 0;
        ClearViews();
        ClearCache();
        _wheel.Reset();
        _tab = tab;
        if (tab?.Layout == null) { _surface.Width = 0; _surface.Height = 0; return; }

        tab.Layout.SetViewport(ViewportSize());
        ApplyLayout();
    }

    private SizeD ViewportSize() => new(Math.Max(50, _scroller.ActualWidth), Math.Max(50, _scroller.ActualHeight));

    private void ClearViews()
    {
        foreach (PageView v in _views.Values) { v.Removed = true; v.Version++; ClearTiles(v); }
        _views.Clear();
        _surface.Children.Clear();
    }

    private void OnViewportChanged()
    {
        if (Layout == null) return;
        Layout.SetViewport(ViewportSize());
        ApplyLayout();
    }

    /// <summary>A appeler apres tout changement de la mise en page : dimensions, position, pages visibles.</summary>
    public void ApplyLayout(bool invalidateRenders = false)
    {
        PageLayout? layout = Layout;
        if (layout == null) return;

        // Taille du canevas : on ne force une mise en page XAML que si elle change (sinon c'est lent et saccade).
        if (Math.Abs(_surface.Width - layout.Canvas.W) > 0.01 || Math.Abs(_surface.Height - layout.Canvas.H) > 0.01 ||
            double.IsNaN(_surface.Width) || double.IsNaN(_surface.Height))
        {
            _surface.Width = layout.Canvas.W;
            _surface.Height = layout.Canvas.H;
            _scroller.UpdateLayout();
        }
        MoveScroller(layout);

        if (invalidateRenders) foreach (PageView v in _views.Values) v.Key = default;
        RefreshPages();
        StateChanged?.Invoke();
    }

    /// <summary>Positionne le ScrollViewer sur la position de la mise en page, puis verifie qu'il y est bien (sinon : pages hors ecran = zone grise).</summary>
    private void MoveScroller(PageLayout layout)
    {
        _scroller.ChangeView(layout.ViewX, layout.ViewY, null, true);
        QueueVerify();
    }

    private bool _verifyQueued;
    private void QueueVerify()
    {
        if (_verifyQueued) return;
        _verifyQueued = true;
        _dispatcher.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            _verifyQueued = false;
            PageLayout? l = Layout;
            if (l == null) return;
            double x = _scroller.HorizontalOffset, y = _scroller.VerticalOffset;
            if (Math.Abs(x - l.ViewX) < 1 && Math.Abs(y - l.ViewY) < 1) return;
            // Le ScrollViewer n'a pas suivi (etendue pas encore a jour) : on relance une fois ; s'il ne peut pas, c'est lui qui a raison.
            _scroller.UpdateLayout();
            _scroller.ChangeView(l.ViewX, l.ViewY, null, true);
            if (Math.Abs(_scroller.HorizontalOffset - l.ViewX) >= 1 || Math.Abs(_scroller.VerticalOffset - l.ViewY) >= 1)
                OnScrolled();
        });
    }

    private void OnScrolled()
    {
        PageLayout? layout = Layout;
        if (layout == null) return;

        // Etendue du ScrollViewer pas encore a jour (changement de disposition/zoom) : le decalage rapporte est ecrete,
        // on l'ignore, sinon la page courante derive (60 -> 22 -> 8...). QueueVerify s'en occupe ensuite.
        if (Math.Abs(_scroller.ExtentHeight - layout.Canvas.H) > 2 || Math.Abs(_scroller.ExtentWidth - layout.Canvas.W) > 2)
        {
            QueueVerify();
            return;
        }
        double x = _scroller.HorizontalOffset, y = _scroller.VerticalOffset;
        if (Math.Abs(x - layout.ViewX) < 0.5 && Math.Abs(y - layout.ViewY) < 0.5) return;

        layout.SetViewOffset(x, y);
        RefreshPages();
        ExtendDragToPointer();
        StateChanged?.Invoke();
    }

    /// <summary>
    /// Pendant une selection, la page defile (molette, defilement automatique) alors que la souris ne bouge pas :
    /// la fin de la selection suit le point de la page qui se trouve maintenant sous la souris.
    /// </summary>
    private void ExtendDragToPointer()
    {
        DocumentTab? tab = _tab;
        if (tab?.Layout == null) return;
        var pos = new Windows.Foundation.Point(_lastPointerInScroller.X + _scroller.HorizontalOffset,
                                               _lastPointerInScroller.Y + _scroller.VerticalOffset);
        if (_drag == Drag.Text && tab.TextSel != null)
        {
            if (TryPageAt(pos, nearest: true, out int page, out double fx, out double fy)
                && (tab.TextSel.PageB != page || Math.Abs(tab.TextSel.Bx - fx) > 1e-6 || Math.Abs(tab.TextSel.By - fy) > 1e-6))
            {
                tab.TextSel = tab.TextSel with { PageB = page, Bx = fx, By = fy };
                RedrawSelection();
            }
        }
        else if (_drag == Drag.Rect && tab.RectSel != null)
        {
            PageInfo p = tab.Layout.Page(_anchorPage);
            double fx = Math.Clamp((pos.X - p.Pos.X) / p.Pos.W, 0, 1), fy = Math.Clamp((pos.Y - p.Pos.Y) / p.Pos.H, 0, 1);
            tab.RectSel = tab.RectSel with { X1 = fx, Y1 = fy };
            RedrawSelection();
        }
    }

    /// <summary>Force un nouveau rendu de toutes les pages (couleurs, rotation...).</summary>
    public void InvalidateRender()
    {
        ClearCache();
        foreach (PageView v in _views.Values) v.Key = default;
        RefreshPages();
    }

    /// <summary>Redessine les surbrillances (recherche, liens, selection).</summary>
    public void InvalidateOverlays()
    {
        foreach (PageView v in _views.Values) { v.OverlayKey = default; }
        RefreshPages();
    }

    // =========================================================================
    //  PAGES VISIBLES
    // =========================================================================
    private sealed class Tile
    {
        public Image Img = new() { Stretch = Stretch.Fill, IsHitTestVisible = false };
        public WriteableBitmap? Bmp;
        public bool Busy, Done;
        public volatile bool Removed;
        public int Version;
    }

    private sealed class PageView
    {
        public readonly Dictionary<(int X, int Y), Tile> Tiles = new();
        public int No;
        public Grid Root = new() { Background = new SolidColorBrush(Color.FromArgb(255, 255, 255, 255)) };
        public Image Under = new() { Stretch = Stretch.Fill, IsHitTestVisible = false };     // fond : toute la page en basse définition (jamais de zone blanche)
        public bool UnderBusy;
        public (int Rot, int Flags)? UnderKey;
        public Image Img = new() { Stretch = Stretch.Fill, IsHitTestVisible = false };
        public Canvas ImgHost = new() { IsHitTestVisible = false };
        // Anciennes tuiles (autre echelle) gardees a l'ecran, etirees, pendant que les nouvelles se rendent : evite un flou brutal quand on redimensionne.
        public Canvas StaleHost = new() { IsHitTestVisible = false };
        public Viewbox StaleBox = new() { Stretch = Stretch.Fill, IsHitTestVisible = false, Visibility = Visibility.Collapsed };
        public bool HasStale;
        public double TileRefW, TileRefH;   // taille de la page (DIP) quand ses tuiles ont ete placees
        public Canvas Overlay = new() { IsHitTestVisible = false };
        public bool Layouted;
        public RectD LayPos;

        // rendu : cle des parametres + zone rendue (pixels natifs)
        public (double Scale, int Rot, int Flags, int X0, int Y0, int X1, int Y1) Key;
        public volatile bool Removed;       // la page a quitte l'ecran : son rendu en attente est annule
        public int Version;
        public bool ShowsLow;               // affiche seulement l'image de repli basse définition (jamais de page blanche)

        // surbrillances
        public (int Gen, double Scale, int Rot, bool Links) OverlayKey;
        public PixelRect[] Hits = Array.Empty<PixelRect>();
        public int[] HitOccurrence = Array.Empty<int>();      // numero de l'occurrence de chaque rectangle (deux rectangles pour une occurrence sur deux lignes)
        public (PixelRect Rect, PdfLink Link)[] Links = Array.Empty<(PixelRect, PdfLink)>();
        public bool OverlayBusy;
        public int SelectionStart;      // indice du premier element de selection dans Overlay
        public (PixelRect[]? Hits, (PixelRect, PdfLink)[]? Links, int Current, bool ShowLinks, double W, double H, double NW, double NH) DrawnSig;   // etat du calque deja dessine
    }

    private void ClearCache() { _under.Clear(); _underOrder.Clear(); ClearPrefetch(); }

    private PageView GetView(int no)
    {
        if (_views.TryGetValue(no, out PageView? v)) return v;

        v = new PageView { No = no };
        v.StaleBox.Child = v.StaleHost;
        v.Root.Children.Add(v.Under);
        v.Root.Children.Add(v.StaleBox);
        v.Root.Children.Add(v.ImgHost);
        v.Root.Children.Add(v.Overlay);
        v.Root.BorderBrush = new SolidColorBrush(Color.FromArgb(0x30, 0, 0, 0));
        v.Root.BorderThickness = new Thickness(1);
        v.Root.IsHitTestVisible = false;
        _views[no] = v;
        _surface.Children.Add(v.Root);
        return v;
    }

    private void RemoveView(int no)
    {
        if (!_views.TryGetValue(no, out PageView? v)) return;
        v.Removed = true;
        v.Version++;
        ClearTiles(v);
        _surface.Children.Remove(v.Root);
        _views.Remove(no);
    }

    private void RefreshPages()
    {
        // Une erreur de rendu ne doit jamais fermer l'application : elle est notée dans crash.log et l'affichage continue.
        try { RefreshPagesCore(); }
        catch (Exception ex) { CrashLog.Write(L.T("Erreur d'affichage des pages (ignorée)"), ex); }
    }

    /// <summary>Plus rien ne bouge : les bitmaps de tuiles gardes pour reutilisation sont liberes (ils pesaient plusieurs dizaines de Mo pour rien).</summary>
    private void ReleaseIdleMemory()
    {
        // On en garde 1 : le premier defilement apres une pause n'en cree qu'un (les autres viennent de la reserve de lecture).
        int keep = 1;
        foreach (var key in _tilePool.Keys.ToList())
        {
            Stack<WriteableBitmap> st = _tilePool[key];
            var kept = new Stack<WriteableBitmap>();
            while (st.Count > 0 && keep > 0) { kept.Push(st.Pop()); keep--; }
            if (kept.Count == 0) _tilePool.Remove(key); else _tilePool[key] = kept;
        }
        _tilePoolCount = _tilePool.Values.Sum(x => x.Count);
        MemoryTrimmer.Trim();
    }

    private void RefreshPagesCore()
    {
        _idleTimer.Stop();
        _idleTimer.Start();
        _engineTimer.Stop();
        _engineTimer.Start();
        DocumentTab? tab = _tab;
        PageLayout? layout = tab?.Layout;
        if (tab == null || layout == null) return;

        var view = new RectD(layout.ViewX, layout.ViewY, layout.Viewport.W, layout.Viewport.H);
        var keep = new RectD(view.X - view.W * 0.5, view.Y - view.H * 0.6, view.W * 2, view.H * 2.4);     // seulement les pages visibles et leurs voisines immédiates

        var wanted = new HashSet<int>();
        for (int n = 1; n <= layout.PageCount; n++)
        {
            PageInfo p = layout.Page(n);
            if (p.Shown && !p.Pos.Intersect(keep).IsEmpty) wanted.Add(n);
        }

        foreach (int n in _views.Keys.Where(n => !wanted.Contains(n)).ToList())
            RemoveView(n);

        double cy = view.Y + view.H / 2;
        foreach (int n in wanted.OrderByDescending(n => { RectD r = layout.Page(n).Pos; return cy < r.Y ? r.Y - cy : cy > r.Bottom ? cy - r.Bottom : 0; }))
        {
            PageView v = GetView(n);
            PageInfo p = layout.Page(n);
            if (!v.Layouted || !v.LayPos.Equals(p.Pos))
            {
                v.LayPos = p.Pos;
                Canvas.SetLeft(v.Root, p.Pos.X);
                Canvas.SetTop(v.Root, p.Pos.Y);
                v.Root.Width = p.Pos.W;
                v.Root.Height = p.Pos.H;
                v.Layouted = true;
                if (v.ShowsLow) { v.Img.Source = null; v.ShowsLow = false; }
            }
            EnsureRendered(tab, layout, v, view);
            EnsureOverlay(tab, layout, v);
            DrawSelection(tab, layout, v);
        }
        FreeNotVisible(layout, view);
        PrefetchNeighbors(tab, layout, view);
    }

    /// <summary>
    /// Comme RenderCache::FreeNotVisible de SumatraPDF (gConserveMemory = true) : à chaque affichage, les images des pages qui ne sont
    /// ni visibles ni voisines (DisplayModel::PageVisibleNearby : une ligne avant, une ligne après) sont libérées tout de suite.
    /// </summary>
    private void FreeNotVisible(PageLayout layout, RectD view)
    {
        if (_under.Count == 0) return;
        int first = 0, last = 0;
        for (int n = 1; n <= layout.PageCount; n++)
        {
            PageInfo p = layout.Page(n);
            if (p.Shown && !p.Pos.Intersect(view).IsEmpty) { if (first == 0) first = n; last = n; }
        }
        if (first == 0) return;
        int cols = layout.Kind == PageArrangement.Single ? 1 : 2;
        int lo = first - cols, hi = last + cols;
        foreach (int n in _under.Keys.Where(n => n < lo || n > hi).ToList()) _under.Remove(n);
    }

    // ---- echelle et taille native d'une page -----------------------------------
    private (float Scale, double W, double H) Native(PageLayout layout, int no) => Native(layout, no, Dpi);

    /// <summary>Version sans acces a l'interface (dpi donne par l'appelant) : utilisable depuis un thread de fond.</summary>
    private static (float Scale, double W, double H) Native(PageLayout layout, int no, double dpi)
    {
        double scale = layout.GetZoomReal(no) * PageLayout.DipPerPt * dpi;     // pixels par point
        SizeD pt = layout.PageSizeAfterRotation(no);
        return ((float)scale, pt.W / PageLayout.DipPerPt * scale, pt.H / PageLayout.DipPerPt * scale);
    }

    private int ColorFlags => Colors == ColorMode.Inverted ? 1 : Colors == ColorMode.Sepia ? 2 : 0;

    // ---- fond basse définition de chaque page affichée ----------------------------------------------
    private readonly Dictionary<int, (WriteableBitmap Bmp, int Rot, int Flags)> _under = new();
    private readonly Queue<int> _underOrder = new();
    private const int UnderMaxPages = 24;           // ~250 000 pixels (1 Mo) par page : 24 Mo au plus

    private void EnsureUnder(DocumentTab tab, PageLayout layout, PageView v)
    {
        int rot = layout.Rotation, flags = ColorFlags;
        (float scale, double nW, double nH) = Native(layout, v.No);
        if (scale <= 0 || nW < 1 || nH < 1) return;
        double f = Math.Max(1.0, Math.Sqrt(nW * nH / 250_000.0));
        int w = Math.Max(1, (int)Math.Ceiling(nW / f)), h = Math.Max(1, (int)Math.Ceiling(nH / f));
        // Le fond doit rester assez net : si la page est devenue bien plus grande qu'au premier rendu, on le refait.
        bool sharpEnough = v.Under.Source is WriteableBitmap cur && cur.PixelWidth * 1.4 >= w;
        if (v.UnderKey is { } k && k.Rot == rot && k.Flags == flags && sharpEnough) return;
        if (_under.TryGetValue(v.No, out var u) && u.Rot == rot && u.Flags == flags && u.Bmp.PixelWidth * 1.4 >= w)
        {
            v.Under.Source = u.Bmp; v.UnderKey = (rot, flags); return;
        }
        if (v.UnderBusy) return;
        v.UnderBusy = true;
        _ = UnderAsync(tab, v, rot, flags, (float)(scale / f), w, h);
    }

    private async Task UnderAsync(DocumentTab tab, PageView v, int rot, int flags, float scale, int w, int h)
    {
        NativeDib? frame = null;
        try
        {
            // Priorite : apres ce qui est a l'ecran (l'apercu d'une page visible passe quand meme avant ses tuiles), avant la reserve ; et abandonne si la page
            // a ete depassee entre-temps (defilement rapide : sinon chaque page traversee coutait ~30 ms de rendu inutile devant la page qu'on regarde).
            Func<double> prio = ViewPriority(tab, v.No, w, h, 0, 0, w, h, bias: -0.5);
            frame = await tab.Doc.RenderRegionAsync(v.No - 1, scale, rot, 0, 0, w, h, flags, () => !v.Removed && _tab == tab && prio() <= 1000 + FarLimit(tab), false, prio);
            if (frame == null || v.Removed || _tab != tab) return;
            if (tab.Layout.Rotation != rot || ColorFlags != flags) return;
            WriteableBitmap? bmp = null;
            CopyToBitmap(frame, ref bmp);
            v.Under.Source = bmp;
            v.UnderKey = (rot, flags);
            _under[v.No] = (bmp!, rot, flags);
            _underOrder.Enqueue(v.No);
            while (_under.Count > UnderMaxPages && _underOrder.Count > 0) _under.Remove(_underOrder.Dequeue());
        }
        catch (Exception swallowed) { Diag.Note("DocumentViewer:507", swallowed); }
        finally { frame?.Dispose(); v.UnderBusy = false; }
    }

    private void EnsureRendered(DocumentTab tab, PageLayout layout, PageView v, RectD view)
    {
        EnsureRenderedCore(tab, layout, v, view);
        EnsureUnder(tab, layout, v);       // en dernier : la file de rendu traite d'abord le fond (rapide), puis la page nette
    }

    // =========================================================================
    //  RENDU PAR TUILES (comme RenderCache de SumatraPDF : maxTileSize) : une page est découpée en tuiles de la taille de l'écran (SM_CXSCREEN x SM_CYSCREEN) ;
    //  seules les tuiles visibles (et un peu autour) sont rendues. Les tuiles déjà rendues restent en place pendant le défilement,
    //  celles qui s'éloignent sont libérées tout de suite (gConserveMemory) et leurs bitmaps réutilisés (pas d'allocations de 60 Mo).
    // =========================================================================
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
    // SumatraPDF : maxTileSize = taille de l'écran principal (en pixels), bornée pour rester raisonnable.
    // Plafonnees (2048 x 1152 = 9 Mo par tuile) : sur un ecran 4K une tuile de la taille de l'ecran pesait 33 Mo, et il en faut plusieurs a la fois.
    private static readonly int TileW = Math.Clamp(GetSystemMetrics(0 /* SM_CXSCREEN */), 640, 2048);
    private static readonly int TileH = Math.Clamp(GetSystemMetrics(1 /* SM_CYSCREEN */), 480, 1152);
    private readonly Dictionary<(int W, int H), Stack<WriteableBitmap>> _tilePool = new();
    private int _tilePoolCount;
    private const int PoolMax = 4;      // bitmaps de tuiles gardes pour reutilisation (7 Mo chacun a 1640x1152) : 4 suffisent a suivre un defilement, 8 etaient de la memoire dormante

    private WriteableBitmap? TakeTileBitmap(int w, int h)
    {
        if (_tilePool.TryGetValue((w, h), out Stack<WriteableBitmap>? st) && st.Count > 0) { _tilePoolCount--; return st.Pop(); }
        return null;
    }

    private void ReleaseTile(Tile t)
    {
        t.Removed = true;
        t.Version++;
        t.Img.Source = null;
        RecycleBitmap(t.Bmp);
        t.Bmp = null;
    }

    /// <summary>Remet un bitmap de tuile dans la reserve (8 au plus pendant la lecture, 3 apres 3 s d'inactivite) : le reutiliser evite d'allouer / liberer des millions d'octets a chaque tuile (memoire qui monte et descend).</summary>
    private void RecycleBitmap(WriteableBitmap? bmp)
    {
        if (bmp == null || _tilePoolCount >= PoolMax) return;
        var key = (bmp.PixelWidth, bmp.PixelHeight);
        if (!_tilePool.TryGetValue(key, out Stack<WriteableBitmap>? st)) _tilePool[key] = st = new Stack<WriteableBitmap>();
        st.Push(bmp);
        _tilePoolCount++;
    }

    private static void ClearStale(PageView v)
    {
        if (!v.HasStale) return;
        v.StaleHost.Children.Clear();
        v.StaleBox.Visibility = Visibility.Collapsed;
        v.HasStale = false;
    }

    /// <summary>Echelle changee (redimensionnement, zoom "ajuster") : les tuiles nettes restent affichees, etirees, jusqu'a l'arrivee des nouvelles.</summary>
    private void MoveTilesToStale(PageView v)
    {
        if (v.HasStale || v.TileRefW < 1 || v.TileRefH < 1) { ClearTiles(v); return; }
        bool any = false;
        foreach (Tile t in v.Tiles.Values)
        {
            t.Removed = true; t.Version++;                       // annule un rendu eventuellement en cours
            v.ImgHost.Children.Remove(t.Img);
            if (t.Done && t.Img.Source != null) { v.StaleHost.Children.Add(t.Img); any = true; }
        }
        v.Tiles.Clear();
        if (!any) return;
        v.StaleHost.Width = v.TileRefW; v.StaleHost.Height = v.TileRefH;
        v.StaleBox.Visibility = Visibility.Visible;
        v.HasStale = true;
    }

    private void ClearTiles(PageView v)
    {
        foreach (Tile t in v.Tiles.Values) { ReleaseTile(t); v.ImgHost.Children.Remove(t.Img); }
        v.Tiles.Clear();
    }

    private void EnsureRenderedCore(DocumentTab tab, PageLayout layout, PageView v, RectD view)
    {
        PageInfo p = layout.Page(v.No);
        if (p.Pos.W < 1 || p.Pos.H < 1) return;

        (float scale, double nW, double nH) = Native(layout, v.No);
        if (scale <= 0 || nW < 1 || nH < 1) return;
        int rot = layout.Rotation, flags = ColorFlags;

        // Paramètres changés (zoom, rotation, couleurs) : les anciennes tuiles ne servent plus (le fond basse définition reste affiché).
        var k = v.Key;
        bool same = Math.Abs(k.Scale - scale) < 1e-6 && k.Rot == rot && k.Flags == flags && k.X1 > k.X0;
        if (!same)
        {
            if (k.X1 > k.X0 && k.Rot == rot && k.Flags == flags) MoveTilesToStale(v);     // seule l'echelle change
            else { ClearStale(v); ClearTiles(v); }
            v.Key = (scale, rot, flags, 0, 0, 1, 1);
        }

        // Zone voulue en pixels natifs : la fenêtre + une marge (tuiles préparées avant d'arriver à l'écran).
        RectD want = new(view.X - view.W * 0.25, view.Y - view.H * 0.6, view.W * 1.5, view.H * 2.2);      // une demi a une page et demie d'avance : defilement sans page blanche
        RectD r = p.Pos.Intersect(want);
        int tx0 = 0, ty0 = 0, tx1 = -1, ty1 = -1;
        if (!r.IsEmpty)
        {
            tx0 = Math.Max(0, (int)Math.Floor((r.X - p.Pos.X) / p.Pos.W * nW / TileW));
            ty0 = Math.Max(0, (int)Math.Floor((r.Y - p.Pos.Y) / p.Pos.H * nH / TileH));
            tx1 = Math.Min((int)Math.Ceiling(nW / TileW) - 1, (int)Math.Ceiling((r.Right - p.Pos.X) / p.Pos.W * nW / TileW) - 1);
            ty1 = Math.Min((int)Math.Ceiling(nH / TileH) - 1, (int)Math.Ceiling((r.Bottom - p.Pos.Y) / p.Pos.H * nH / TileH) - 1);
        }

        // Libère les tuiles hors de la zone (avec une petite hystérésis pour éviter de rendre / libérer en boucle).
        foreach (var key in v.Tiles.Keys.Where(t => t.X < tx0 - 1 || t.X > tx1 + 1 || t.Y < ty0 - 1 || t.Y > ty1 + 1).ToList())
        {
            Tile t = v.Tiles[key];
            ReleaseTile(t);
            v.ImgHost.Children.Remove(t.Img);
            v.Tiles.Remove(key);
        }

        // Tuiles à rendre : les plus éloignées du centre de la vue d'abord (la file traite la dernière demandée en premier).
        double cy = view.Y + view.H / 2, cx = view.X + view.W / 2;
        var todo = new List<(int X, int Y, double D)>();
        double kx = p.Pos.W / nW, ky = p.Pos.H / nH;
        bool allDone = true;
        for (int ty = ty0; ty <= ty1; ty++)
            for (int tx = tx0; tx <= tx1; tx++)
            {
                if (!(v.Tiles.TryGetValue((tx, ty), out Tile? ex0) && ex0.Done)) allDone = false;
                if (v.Tiles.TryGetValue((tx, ty), out Tile? ex) && (ex.Done || ex.Busy)) continue;
                double mx = p.Pos.X + (tx + 0.5) * TileW * kx, my = p.Pos.Y + (ty + 0.5) * TileH * ky;
                todo.Add((tx, ty, Math.Abs(mx - cx) + Math.Abs(my - cy)));
            }
        if (allDone && v.HasStale) ClearStale(v);          // toutes les nouvelles tuiles sont la : on retire l'ancienne image
        foreach (var c in todo.OrderByDescending(c => c.D))
        {
            int x0 = c.X * TileW, y0 = c.Y * TileH;
            int x1 = (int)Math.Min(nW, x0 + TileW), y1 = (int)Math.Min(nH, y0 + TileH);
            if (x1 <= x0 || y1 <= y0) continue;
            if (!v.Tiles.TryGetValue((c.X, c.Y), out Tile? t))
            {
                if (TryAdoptPrefetched(v, p, c.X, c.Y, x0, y0, x1, y1, scale, rot, flags, nW, nH)) continue;      // deja rendue en avance : affichee tout de suite
                t = new Tile();
                v.Tiles[(c.X, c.Y)] = t;
                v.ImgHost.Children.Add(t.Img);
            }
            t.Busy = true;
            int version = ++t.Version;
            _ = RenderTileAsync(tab, v, t, version, tab.Doc, v.No - 1, scale, rot, flags, x0, y0, x1, y1, nW, nH);
        }
    }

    /// <summary>
    /// Urgence d'un rendu (plus petit = plus urgent), evaluee par le fil de rendu AU MOMENT de choisir le prochain travail : distance entre la zone
    /// (en pixels natifs de la page) et la fenetre actuellement visible. 0 = a l'ecran. Le centre departage les zones a l'ecran.
    /// </summary>
    private static Func<double> ViewPriority(DocumentTab tab, int pageNo, double nW, double nH, int x0, int y0, int x1, int y1, double bias = 0)
    {
        return () =>
        {
            PageLayout? l = tab.Layout;
            if (l == null || pageNo < 1 || pageNo > l.PageCount || nW < 1 || nH < 1) return 0;
            PageInfo p = l.Page(pageNo);
            double kx = p.Pos.W / nW, ky = p.Pos.H / nH;
            double rx0 = p.Pos.X + x0 * kx, ry0 = p.Pos.Y + y0 * ky, rx1 = p.Pos.X + x1 * kx, ry1 = p.Pos.Y + y1 * ky;
            double vx0 = l.ViewX, vy0 = l.ViewY, vx1 = vx0 + l.Viewport.W, vy1 = vy0 + l.Viewport.H;
            double dx = Math.Max(0, Math.Max(vx0 - rx1, rx0 - vx1)), dy = Math.Max(0, Math.Max(vy0 - ry1, ry0 - vy1));
            double cx = (rx0 + rx1) / 2 - (vx0 + vx1) / 2, cy = (ry0 + ry1) / 2 - (vy0 + vy1) / 2;
            double outside = dx + dy;
            // hors de l'ecran : plus c'est loin, moins c'est urgent ; a l'ecran : du centre vers les bords
            return bias + (outside > 0 ? 1000 + outside : 0) + (Math.Abs(cx) + Math.Abs(cy)) * 0.001 + 1e-9;
        };
    }

    /// <summary>Distance (au dela de l'ecran) a partir de laquelle une tuile en attente est abandonnee : au-dela de la reserve d'avance (0,6 hauteur / 0,25 largeur).</summary>
    private static double FarLimit(DocumentTab tab)
    {
        PageLayout? l = tab.Layout;
        return l == null ? 1e9 : Math.Max(l.Viewport.H, l.Viewport.W * 0.3);
    }

    private async Task RenderTileAsync(DocumentTab tab, PageView v, Tile t, int version, PdfDocument doc, int pageIndex, float scale,
                                       int rot, int flags, int x0, int y0, int x1, int y1, double nW, double nH)
    {
        NativeDib? frame = null;
        bool done = false;
        long requested = Perf.Enabled ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
        try
        {
            Func<double> prio = ViewPriority(tab, v.No, nW, nH, x0, y0, x1, y1);
            // Une tuile que le lecteur a deja depassee (defilement rapide, saut de page) est abandonnee AU MOMENT ou le fil de rendu la prendrait :
            // sinon la file dessinait des dizaines de tuiles devenues inutiles et celles qu'on regarde attendaient derriere. Si la tuile redevient utile,
            // le prochain rafraichissement la redemande.
            Func<bool> wanted = () => !v.Removed && !t.Removed && Volatile.Read(ref t.Version) == version
                                      && prio() <= 1000 + FarLimit(tab);
            frame = await doc.RenderRegionAsync(pageIndex, scale, rot, x0, y0, x1, y1, flags, wanted, false, prio);
            if (frame == null || t.Removed || v.Removed || t.Version != version || _tab != tab) return;
            var k = v.Key;
            if (Math.Abs(k.Scale - scale) > 1e-6 || k.Rot != rot || k.Flags != flags) return;       // zoom / rotation changés entre-temps

            PageInfo p = tab.Layout.Page(v.No);
            double kx = p.Pos.W / nW, ky = p.Pos.H / nH;
            long c0 = requested != 0 ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
            WriteableBitmap? bmp = TakeTileBitmap(frame.Width, frame.Height);
            CopyToBitmap(frame, ref bmp);
            if (c0 != 0) Perf.Log($"tuile page {v.No} : retour vers l'interface {Perf.Ms(requested, c0)} ms apres la demande, copie {Perf.Ms(c0, System.Diagnostics.Stopwatch.GetTimestamp())} ms");
            t.Bmp = bmp;
            t.Img.Source = bmp;
            Canvas.SetLeft(t.Img, x0 * kx);
            Canvas.SetTop(t.Img, y0 * ky);
            t.Img.Width = frame.Width * kx;
            t.Img.Height = frame.Height * ky;
            v.TileRefW = p.Pos.W; v.TileRefH = p.Pos.H;
            t.Done = true;
            done = true;
            if (requested != 0) Perf.Log($"tuile page {v.No} affichee {Perf.Ms(requested, System.Diagnostics.Stopwatch.GetTimestamp())} ms apres la demande (rendu + copie)");
        }
        catch (ObjectDisposedException) { }
        catch (Exception ex)
        {
            if (version == t.Version) Notify?.Invoke(L.T("Erreur de rendu : ") + ex.Message);
        }
        finally
        {
            frame?.Dispose();
            t.Busy = false;
            if (_tab == tab && done) RequestRefresh();
        }
    }

    // =========================================================================
    //  PAGES VOISINES RENDUES D'AVANCE (modes une page / deux pages / livre)
    //  En defilement continu les pages voisines font deja partie de la zone rendue. Quand on tourne les pages, la suivante (et la precedente)
    //  est rendue des que la page courante est nette, a basse priorite, et gardee sous forme de tuiles : au changement de page elle s'affiche
    //  sans attente. Reserve limitee (quelques millions de pixels) : la memoire ne grandit pas avec la taille du document.
    // =========================================================================
    private sealed class PrefetchEntry
    {
        public float Scale; public int Rot, Flags;
        public readonly Dictionary<(int X, int Y), WriteableBitmap> Tiles = new();
        public readonly HashSet<(int X, int Y)> Pending = new();
        public volatile bool Dead;
    }

    private readonly Dictionary<int, PrefetchEntry> _prefetch = new();

    private void ClearPrefetch()
    {
        foreach (PrefetchEntry e in _prefetch.Values) DropPrefetch(e);
        _prefetch.Clear();
    }

    private void DropPrefetch(PrefetchEntry e)
    {
        e.Dead = true;
        foreach (WriteableBitmap b in e.Tiles.Values) RecycleBitmap(b);
        e.Tiles.Clear();
    }

    private void PrefetchNeighbors(DocumentTab tab, PageLayout layout, RectD view)
    {
        try
        {
            if (layout.Continuous || Presentation) { if (_prefetch.Count > 0) ClearPrefetch(); return; }
            int first = 0, last = 0;
            for (int n = 1; n <= layout.PageCount; n++)
                if (layout.Page(n).Shown) { if (first == 0) first = n; last = n; }
            if (first == 0) return;

            // La page affichee passe toujours avant : tant qu'une de ses tuiles est en cours de rendu, on ne prepare rien (un seul fil de rendu :
            // un travail d'avance deja commence ferait attendre la page que l'on regarde). Idem s'il reste un travail d'avance en cours : un a la fois.
            foreach (PageView pv in _views.Values)
                foreach (Tile tl in pv.Tiles.Values) if (!tl.Done) return;
            foreach (PrefetchEntry pe in _prefetch.Values) if (pe.Pending.Count > 0) return;

            int cols = Math.Max(1, layout.Columns);
            // pages voulues : la ou la suivante, puis la precedente (celle d'avant les pages affichees)
            var targets = new List<(int Page, bool Top)>();
            for (int i = 1; i <= cols && last + i <= layout.PageCount; i++) targets.Add((last + i, true));
            for (int i = 1; i <= cols && first - i >= 1; i++) targets.Add((first - i, false));
            if (targets.Count > 3) targets.RemoveRange(3, targets.Count - 3);

            int rot = layout.Rotation, flags = ColorFlags;
            double dpi = Dpi;
            double viewPxW = view.W * dpi, viewPxH = view.H * dpi;
            double budget = Math.Max(6_000_000.0, viewPxW * viewPxH * 1.2);       // pixels : ~24 Mo au plus (une seule page en 4K)
            var keepPages = new HashSet<int>();
            bool started = false;                           // une tuile d'avance a la fois

            foreach ((int page, bool top) in targets)
            {
                (float scale, double nW, double nH) = Native(layout, page);
                if (scale <= 0 || nW < 1 || nH < 1) continue;

                // tuiles de la zone qui sera visible : le haut de la page (suivante) ou son bas (precedente)
                int tcols = (int)Math.Ceiling(nW / TileW), trows = (int)Math.Ceiling(nH / TileH);
                int needCols = Math.Min(tcols, (int)Math.Ceiling(Math.Min(nW, viewPxW) / TileW));
                int needRows = Math.Min(trows, (int)Math.Ceiling(Math.Min(nH, viewPxH) / TileH));
                double cost = (double)needCols * TileW * needRows * TileH;
                if (cost > budget) continue;
                budget -= cost;
                keepPages.Add(page);

                if (!_prefetch.TryGetValue(page, out PrefetchEntry? e) || Math.Abs(e.Scale - scale) > 1e-6 || e.Rot != rot || e.Flags != flags)
                {
                    if (e != null) DropPrefetch(e);
                    e = new PrefetchEntry { Scale = scale, Rot = rot, Flags = flags };
                    _prefetch[page] = e;
                }
                int ty0 = top ? 0 : trows - needRows;
                for (int ty = ty0; ty < ty0 + needRows; ty++)
                    for (int tx = 0; tx < needCols; tx++)
                    {
                        if (started || e.Tiles.ContainsKey((tx, ty)) || !e.Pending.Add((tx, ty))) continue;
                        int x0 = tx * TileW, y0 = ty * TileH;
                        int x1 = (int)Math.Min(nW, x0 + TileW), y1 = (int)Math.Min(nH, y0 + TileH);
                        if (x1 <= x0 || y1 <= y0) { e.Pending.Remove((tx, ty)); continue; }
                        started = true;
                        _ = PrefetchTileAsync(tab, e, page, tx, ty, x0, y0, x1, y1);
                    }
            }

            // pages qui ne sont plus voisines (ou trop grosses pour la reserve) : liberees
            foreach (int n in _prefetch.Keys.Where(n => !keepPages.Contains(n)).ToList())
            {
                DropPrefetch(_prefetch[n]);
                _prefetch.Remove(n);
            }
        }
        catch (Exception ex) { CrashLog.Write(L.T("Erreur de prechargement (ignoree)"), ex); }
    }

    private async Task PrefetchTileAsync(DocumentTab tab, PrefetchEntry e, int page, int tx, int ty, int x0, int y0, int x1, int y1)
    {
        NativeDib? frame = null;
        try
        {
            frame = await tab.Doc.RenderRegionAsync(page - 1, e.Scale, e.Rot, x0, y0, x1, y1, e.Flags, () => !e.Dead, background: true);
            if (frame == null || e.Dead || _tab != tab) return;
            WriteableBitmap? bmp = TakeTileBitmap(frame.Width, frame.Height);
            CopyToBitmap(frame, ref bmp);
            if (bmp != null) e.Tiles[(tx, ty)] = bmp;
        }
        catch (ObjectDisposedException) { }
        catch (Exception swallowed) { /* un prechargement rate ne gene personne : la tuile sera rendue normalement */ Diag.Note("DocumentViewer:852", swallowed); }
        finally
        {
            frame?.Dispose();
            e.Pending.Remove((tx, ty));
            if (!e.Dead && _tab == tab) RequestRefresh();          // la tuile d'avance suivante
        }
    }

    /// <summary>La tuile a deja ete rendue en avance (memes parametres) : on la place telle quelle, sans nouveau rendu.</summary>
    private bool TryAdoptPrefetched(PageView v, PageInfo p, int tx, int ty, int x0, int y0, int x1, int y1,
                                    float scale, int rot, int flags, double nW, double nH)
    {
        if (!_prefetch.TryGetValue(v.No, out PrefetchEntry? e) || e.Dead) return false;
        if (Math.Abs(e.Scale - scale) > 1e-6 || e.Rot != rot || e.Flags != flags) return false;
        if (!e.Tiles.Remove((tx, ty), out WriteableBitmap? bmp)) return false;
        if (bmp.PixelWidth != x1 - x0 || bmp.PixelHeight != y1 - y0) { RecycleBitmap(bmp); return false; }

        double kx = p.Pos.W / nW, ky = p.Pos.H / nH;
        var t = new Tile { Bmp = bmp, Done = true };
        t.Img.Source = bmp;
        Canvas.SetLeft(t.Img, x0 * kx);
        Canvas.SetTop(t.Img, y0 * ky);
        t.Img.Width = (x1 - x0) * kx;
        t.Img.Height = (y1 - y0) * ky;
        v.Tiles[(tx, ty)] = t;
        v.ImgHost.Children.Add(t.Img);
        v.TileRefW = p.Pos.W; v.TileRefH = p.Pos.H;
        if (e.Tiles.Count == 0 && e.Pending.Count == 0) { _prefetch.Remove(v.No); e.Dead = true; }
        return true;
    }

    private void RequestRefresh()
    {
        if (_refreshQueued) return;
        _refreshQueued = true;
        _dispatcher.TryEnqueue(() => { _refreshQueued = false; RefreshPages(); });
    }

    /// <summary>Copie le buffer natif BGRA dans un WriteableBitmap reutilise si la taille est identique.</summary>
    public static unsafe void CopyToBitmap(NativeDib frame, ref WriteableBitmap? bitmap)
    {
        if (bitmap == null || bitmap.PixelWidth != frame.Width || bitmap.PixelHeight != frame.Height)
        {
            bitmap = new WriteableBitmap(frame.Width, frame.Height);
            MemoryTrimmer.NoteBitmap(frame.Width, frame.Height);
        }

        using (Stream stream = bitmap.PixelBuffer.AsStream())
            stream.Write(new ReadOnlySpan<byte>((void*)frame.Pointer, frame.Stride * frame.Height));
        bitmap.Invalidate();
    }

    // =========================================================================
    //  SURBRILLANCES : recherche, liens, selection
    // =========================================================================
    private void EnsureOverlay(DocumentTab tab, PageLayout layout, PageView v)
    {
        (float scale, _, _) = Native(layout, v.No);
        var key = (tab.SearchGeneration, (double)scale, layout.Rotation, tab.ShowLinks);
        if (v.OverlayKey.Equals(key)) { DrawOverlay(tab, layout, v); return; }
        if (v.OverlayBusy) return;

        v.OverlayBusy = true;
        string? needle = tab.SearchText;
        bool matchCase = tab.MatchCase, links = tab.ShowLinks;
        int rot = layout.Rotation, pageIndex = v.No - 1;
        PdfDocument doc = tab.Doc;
        _ = LoadOverlayAsync(tab, v, key, doc, pageIndex, scale, rot, needle, matchCase, links);
    }

    private async Task LoadOverlayAsync(DocumentTab tab, PageView v, (int, double, int, bool) key, PdfDocument doc, int pageIndex,
                                        float scale, int rot, string? needle, bool matchCase, bool links)
    {
        try
        {
            var result = await doc.RunBackground(() =>
            {
                (List<PixelRect> hits, int[] occ) = string.IsNullOrEmpty(needle)
                    ? (new List<PixelRect>(), Array.Empty<int>()) : doc.SearchPageAll(pageIndex, needle, scale, rot, matchCase);
                (PixelRect, PdfLink)[] l = links ? doc.GetLinks(pageIndex, scale, rot) ?? Array.Empty<(PixelRect, PdfLink)>()
                                                  : Array.Empty<(PixelRect, PdfLink)>();
                return (hits: hits.ToArray(), occ, links: l);
            });
            if (_tab != tab || !_views.TryGetValue(v.No, out PageView? cur) || !ReferenceEquals(cur, v)) return;
            v.Hits = result.hits;
            v.HitOccurrence = result.occ;
            v.Links = result.links;
            v.OverlayKey = key;
        }
        catch (ObjectDisposedException) { }
        catch (Exception) { v.Hits = Array.Empty<PixelRect>(); v.HitOccurrence = Array.Empty<int>(); v.Links = Array.Empty<(PixelRect, PdfLink)>(); v.OverlayKey = key; }
        finally
        {
            v.OverlayBusy = false;
            if (_tab == tab && _views.ContainsKey(v.No)) { DrawOverlay(tab, tab.Layout, v); DrawSelection(tab, tab.Layout, v); }
        }
    }

    private static Rectangle MakeRect(double x, double y, double w, double h, Color fill, Color? stroke = null, double thickness = 0)
    {
        var r = new Rectangle { Width = Math.Max(1, w), Height = Math.Max(1, h), Fill = new SolidColorBrush(fill), IsHitTestVisible = false };
        if (stroke is { } s) { r.Stroke = new SolidColorBrush(s); r.StrokeThickness = thickness; }
        Canvas.SetLeft(r, x);
        Canvas.SetTop(r, y);
        return r;
    }

    private void DrawOverlay(DocumentTab tab, PageLayout layout, PageView v)
    {
        // On reconstruit le calque (recherche + liens) seulement si quelque chose a change : cette fonction est appelee a CHAQUE evenement de defilement,
        // et recreer des dizaines de rectangles XAML a chaque fois occupait le fil d'interface (a-coups, pages en retard).
        PageInfo p = layout.Page(v.No);
        (_, double nW, double nH) = Native(layout, v.No);
        int currentIdx = tab.CurrentHit is { } cur && cur.Page == v.No ? cur.Index : -1;
        (PixelRect[]? Hits, (PixelRect, PdfLink)[]? Links, int Current, bool ShowLinks, double W, double H, double NW, double NH) sig = (v.Hits, v.Links, currentIdx, tab.ShowLinks, p.Pos.W, p.Pos.H, nW, nH);
        if (v.SelectionStart > 0 && sig.Equals(v.DrawnSig) && v.Overlay.Children.Count >= v.SelectionStart) return;
        v.DrawnSig = sig;
        v.Overlay.Children.Clear();
        if (nW < 1 || nH < 1) { v.SelectionStart = 0; return; }
        double kx = p.Pos.W / nW, ky = p.Pos.H / nH;

        for (int hi = 0; hi < v.Hits.Length; hi++)
        {
            PixelRect r = v.Hits[hi];
            int hitIndex = hi < v.HitOccurrence.Length ? v.HitOccurrence[hi] : hi;
            bool current = tab.CurrentHit is { } ch && ch.Page == v.No && ch.Index == hitIndex;
            v.Overlay.Children.Add(MakeRect(r.X0 * kx, r.Y0 * ky, r.Width * kx, r.Height * ky,
                current ? Color.FromArgb(0x90, 0xFF, 0x8C, 0x00) : Color.FromArgb(0x70, 0xFF, 0xD6, 0x0A)));
        }
        if (tab.ShowLinks)
            foreach ((PixelRect r, PdfLink link) in v.Links)
                v.Overlay.Children.Add(MakeRect(r.X0 * kx, r.Y0 * ky, r.Width * kx, r.Height * ky,
                    Color.FromArgb(0x14, 0x00, 0x78, 0xD4), Color.FromArgb(0xB0, 0x00, 0x78, 0xD4), 1));
        v.SelectionStart = v.Overlay.Children.Count;
    }

    // ---- selection ---------------------------------------------------------------
    private static readonly Color Accent = Color.FromArgb(0xFF, 0x00, 0x78, 0xD4);

    /// <summary>
    /// Extremites (en fractions de la page affichee) de la selection de texte pour une page donnee, ou null.
    /// Sur une page intermediaire, ou sur la partie "jusqu'a la fin" d'une page, les extremites sont le DEBUT et la FIN de la page
    /// dans l'ordre de lecture du document : avec une rotation de 90, 180 ou 270 degres ce ne sont plus les coins (0,0) et (1,1) de l'ecran.
    /// </summary>
    internal static (double ax, double ay, double bx, double by, SelectGranularity g)? SelectionOnPage(TextSelection s, int page, int rotation, PdfDocument doc, int lockTimeoutMs = -1)
    {
        int lo = Math.Min(s.PageA, s.PageB), hi = Math.Max(s.PageA, s.PageB);
        if (page < lo || page > hi) return null;
        if (lo == hi) return (s.Ax, s.Ay, s.Bx, s.By, s.Granularity);

        bool aIsFirst = s.PageA < s.PageB;
        (double fx, double fy) first = aIsFirst ? (s.Ax, s.Ay) : (s.Bx, s.By);
        (double fx, double fy) last = aIsFirst ? (s.Bx, s.By) : (s.Ax, s.Ay);
        // Debut / fin du TEXTE de la page (pas ses coins) : voir PdfDocument.PageTextExtent.
        var (sx, sy, ex, ey) = SelectionMath.ExtentToView(rotation, doc.PageTextExtent(page - 1, lockTimeoutMs));
        if (page == lo) return (first.fx, first.fy, ex, ey, s.Granularity);
        if (page == hi) return (sx, sy, last.fx, last.fy, s.Granularity);
        return (sx, sy, ex, ey, SelectGranularity.Char);
    }

    private void DrawSelection(DocumentTab tab, PageLayout layout, PageView v)
    {
        // retire l'ancienne selection (elements apres ceux de la recherche / des liens)
        while (v.Overlay.Children.Count > v.SelectionStart)
            v.Overlay.Children.RemoveAt(v.Overlay.Children.Count - 1);

        PageInfo p = layout.Page(v.No);
        (float scale, double nW, double nH) = Native(layout, v.No);
        if (nW < 1 || nH < 1) return;
        double kx = p.Pos.W / nW, ky = p.Pos.H / nH;

        if (tab.TextSel is { } s && SelectionOnPage(s, v.No, layout.Rotation, tab.Doc, 20) is { } sel)
        {
            IReadOnlyList<PixelRect>? rects = tab.Doc.GetSelectionRects(v.No - 1, scale, layout.Rotation,
                sel.ax * nW, sel.ay * nH, sel.bx * nW, sel.by * nH, sel.g);
            if (rects != null)
                foreach (PixelRect r in rects)
                    v.Overlay.Children.Add(MakeRect(r.X0 * kx, r.Y0 * ky, r.Width * kx, r.Height * ky,
                        Color.FromArgb(0x55, Accent.R, Accent.G, Accent.B)));
        }

        if (tab.RectSel is { } rs && rs.Page == v.No)
        {
            double x = Math.Min(rs.X0, rs.X1) * p.Pos.W, y = Math.Min(rs.Y0, rs.Y1) * p.Pos.H;
            double w = Math.Abs(rs.X1 - rs.X0) * p.Pos.W, h = Math.Abs(rs.Y1 - rs.Y0) * p.Pos.H;
            v.Overlay.Children.Add(MakeRect(x, y, w, h, Color.FromArgb(0x30, Accent.R, Accent.G, Accent.B), Accent, 1.5));
        }

        if (tab.ImageSel is { } im && im.Page == v.No &&
            tab.Doc.HitTest(v.No - 1, scale, layout.Rotation, im.Fx * nW, im.Fy * nH, out PixelRect box) == HitKind.Image)
        {
            v.Overlay.Children.Add(MakeRect(box.X0 * kx, box.Y0 * ky, box.Width * kx, box.Height * ky,
                Color.FromArgb(0x22, Accent.R, Accent.G, Accent.B), Accent, 2));
        }

        DrawAnnotSelection(v, p);
    }

    private void RedrawSelection()
    {
        DocumentTab? tab = _tab;
        if (tab?.Layout == null) return;
        foreach (PageView v in _views.Values) DrawSelection(tab, tab.Layout, v);
        StateChanged?.Invoke();
    }

    // =========================================================================
    //  COORDONNEES SOURIS
    // =========================================================================
    private bool TryPageAt(Windows.Foundation.Point canvasPt, bool nearest, out int page, out double fx, out double fy)
    {
        page = 0; fx = fy = 0;
        PageLayout? layout = Layout;
        if (layout == null) return false;

        var pt = new PointD(canvasPt.X, canvasPt.Y);
        page = layout.PageNoByPoint(pt);
        if (page == 0 && nearest) page = layout.PageNextToPoint(pt);
        if (page == 0) return false;

        PageInfo p = layout.Page(page);
        fx = Math.Clamp((pt.X - p.Pos.X) / p.Pos.W, 0, 1);
        fy = Math.Clamp((pt.Y - p.Pos.Y) / p.Pos.H, 0, 1);
        return true;
    }

    private PdfLink? LinkUnder(DocumentTab tab, int page, double fx, double fy)
    {
        PageLayout layout = tab.Layout;
        (float scale, double nW, double nH) = Native(layout, page);
        return tab.Doc.LinkAt(page - 1, scale, layout.Rotation, fx * nW, fy * nH);
    }

    private HitKind HitAt(DocumentTab tab, int page, double fx, double fy)
    {
        PageLayout layout = tab.Layout;
        (float scale, double nW, double nH) = Native(layout, page);
        return tab.Doc.HitTest(page - 1, scale, layout.Rotation, fx * nW, fy * nH, out _);
    }

    // =========================================================================
    //  SOURIS : appui, deplacement, relachement
    // =========================================================================
    private void OnPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        DocumentTab? tab = _tab;
        if (tab?.Layout == null) return;

        PointerPoint point = e.GetCurrentPoint(_surface);
        Windows.Foundation.Point pos = point.Position;
        _movedWhilePressed = false;
        _pendingLink = null;

        // Mode presentation : un clic tourne la page (gauche = suivante, droit = precedente).
        if (Presentation)
        {
            if (point.Properties.IsLeftButtonPressed) tab.Layout.GoToNextPage(0);
            else if (point.Properties.IsRightButtonPressed) tab.Layout.GoToPrevPage(0);
            else return;
            ApplyLayout();
            e.Handled = true;
            return;
        }

        // Bouton du milieu : on deplace la page.
        if (point.Properties.IsMiddleButtonPressed)
        {
            BeginPan(e, pos);
            return;
        }
        if (!point.Properties.IsLeftButtonPressed) return;

        bool ctrl = e.KeyModifiers.HasFlag(Windows.System.VirtualKeyModifiers.Control);
        bool shift = e.KeyModifiers.HasFlag(Windows.System.VirtualKeyModifiers.Shift);

        // Le panneau de recherche, les champs de saisie... perdent le focus : les raccourcis visent la page.
        _scroller.Focus(FocusState.Pointer);

        // Compteur de clics : simple / double / triple.
        long now = Environment.TickCount64;
        bool repeat = now - _lastClickTicks < 450 && Math.Abs(pos.X - _lastClickPos.X) < 5 && Math.Abs(pos.Y - _lastClickPos.Y) < 5;
        _clickCount = repeat ? _clickCount % 3 + 1 : 1;
        _lastClickTicks = now;
        _lastClickPos = pos;

        bool onPage = TryPageAt(pos, nearest: false, out int page, out double fx, out double fy);

        if (!ctrl && !shift && onPage && TryBeginAnnotDrag(e, tab, page, fx, fy)) return;    // annotation : selection, deplacement, poignees

        if (shift && !ctrl) { BeginPan(e, pos); return; }                                    // Maj : forcer le deplacement
        if (ctrl && !shift && TryPageAt(pos, true, out int rp, out double rx, out double ry)) // Ctrl : selection rectangulaire
        {
            tab.ClearSelection();
            _drag = Drag.Rect;
            _anchorPage = rp; _anchorFx = rx; _anchorFy = ry;
            tab.RectSel = new RectSelection(rp, rx, ry, rx, ry);
            _surface.CapturePointer(e.Pointer);
            RedrawSelection();
            e.Handled = true;
            return;
        }

        HitKind kind = onPage ? HitAt(tab, page, fx, fy) : HitKind.None;

        if (ctrl && shift && onPage) kind = HitKind.Text;                                    // Ctrl+Maj : forcer la selection de texte

        if (kind == HitKind.Text || (ctrl && shift))
        {
            BeginTextSelection(e, tab, page == 0 ? 1 : page, fx, fy);
            return;
        }

        // Un clic gauche sur une image ne la selectionne plus (on deplace la page) ; "Copier l'image" reste dans le menu du clic droit.

        // Ailleurs : on deplace la page ; un clic sur un lien le suit au relachement.
        if (onPage) _pendingLink = LinkUnder(tab, page, fx, fy);
        if (tab.HasSelection) { tab.ClearSelection(); RedrawSelection(); }
        BeginPan(e, pos);
    }

    private void BeginTextSelection(PointerRoutedEventArgs e, DocumentTab tab, int page, double fx, double fy)
    {
        tab.ClearSelection();
        _granularity = _clickCount == 2 ? SelectGranularity.Word : _clickCount == 3 ? SelectGranularity.Line : SelectGranularity.Char;
        _drag = Drag.Text;
        _anchorPage = page; _anchorFx = fx; _anchorFy = fy;
        tab.TextSel = new TextSelection(page, fx, fy, page, fx, fy, _granularity);
        _surface.CapturePointer(e.Pointer);
        RedrawSelection();
        e.Handled = true;
    }

    private void BeginPan(PointerRoutedEventArgs e, Windows.Foundation.Point surfacePos)
    {
        _drag = Drag.Pan;
        _panStartPointer = e.GetCurrentPoint(_scroller).Position;
        _panStartX = _scroller.HorizontalOffset;
        _panStartY = _scroller.VerticalOffset;
        _surface.CapturePointer(e.Pointer);
        _surface.SetCursorShape(InputSystemCursorShape.SizeAll);
        e.Handled = true;
    }

    private void OnPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        DocumentTab? tab = _tab;
        if (tab?.Layout == null) return;

        Windows.Foundation.Point pos = e.GetCurrentPoint(_surface).Position;
        _lastPointerInScroller = e.GetCurrentPoint(_scroller).Position;

        switch (_drag)
        {
            case Drag.Pan:
            {
                Windows.Foundation.Point now = _lastPointerInScroller;
                double dx = now.X - _panStartPointer.X, dy = now.Y - _panStartPointer.Y;
                if (Math.Abs(dx) + Math.Abs(dy) > 4) _movedWhilePressed = true;
                _scroller.ChangeView(_panStartX - dx, _panStartY - dy, null, true);
                e.Handled = true;
                return;
            }
            case Drag.Text when tab.TextSel != null:
            {
                if (TryPageAt(pos, nearest: true, out int page, out double fx, out double fy))
                {
                    tab.TextSel = tab.TextSel with { PageB = page, Bx = fx, By = fy };
                    RedrawSelection();
                }
                _movedWhilePressed = true;
                UpdateAutoScroll();
                e.Handled = true;
                return;
            }
            case Drag.AnnotMove:
            case Drag.AnnotResize:
            {
                DragAnnotation(tab, pos);
                e.Handled = true;
                return;
            }
            case Drag.Rect when tab.RectSel != null:
            {
                // La zone suit la souris sur la page ou elle a commence.
                PageInfo p = tab.Layout.Page(_anchorPage);
                double fx = Math.Clamp((pos.X - p.Pos.X) / p.Pos.W, 0, 1), fy = Math.Clamp((pos.Y - p.Pos.Y) / p.Pos.H, 0, 1);
                tab.RectSel = tab.RectSel with { X1 = fx, Y1 = fy };
                _movedWhilePressed = true;
                RedrawSelection();
                UpdateAutoScroll();
                e.Handled = true;
                return;
            }
        }

        // Survol : curseur selon ce qui est sous la souris.
        if (!TryPageAt(pos, nearest: false, out int pg, out double hx, out double hy))
        {
            _surface.SetCursorShape(InputSystemCursorShape.Arrow);
            return;
        }
        PdfLink? link = LinkUnder(tab, pg, hx, hy);
        if (link != null) { _surface.SetCursorShape(InputSystemCursorShape.Hand); return; }
        HitKind kind = HitAt(tab, pg, hx, hy);
        if (kind == HitKind.Busy) return;
        _surface.SetCursorShape(kind == HitKind.Text ? InputSystemCursorShape.IBeam
                              : InputSystemCursorShape.Arrow);
    }

    private void OnPointerReleased(object sender, PointerRoutedEventArgs e)
    {
        DocumentTab? tab = _tab;
        Drag mode = _drag;
        EndDrag();
        _surface.ReleasePointerCapture(e.Pointer);
        if (tab?.Layout == null) return;

        if (mode == Drag.AnnotMove || mode == Drag.AnnotResize)
        {
            CommitAnnotDrag(tab);
            _surface.SetCursorShape(InputSystemCursorShape.Arrow);
            return;
        }

        if (mode == Drag.Pan && !_movedWhilePressed && _pendingLink != null)
        {
            FollowLink(_pendingLink);
            _pendingLink = null;
            return;
        }

        // Simple clic sans glissement : on enleve la selection.
        if (mode == Drag.Text && tab.TextSel is { } s && s.Granularity == SelectGranularity.Char &&
            s.PageA == s.PageB && Math.Abs(s.Ax - s.Bx) < 0.002 && Math.Abs(s.Ay - s.By) < 0.002)
        {
            tab.TextSel = null;
            RedrawSelection();
        }
        if (mode == Drag.Rect && tab.RectSel is { } r && Math.Abs(r.X1 - r.X0) < 0.003 && Math.Abs(r.Y1 - r.Y0) < 0.003)
        {
            tab.RectSel = null;
            RedrawSelection();
        }
        _surface.SetCursorShape(InputSystemCursorShape.Arrow);
    }

    private void EndDrag()
    {
        _drag = Drag.None;
        _autoScrollTimer.Stop();
    }

    /// <summary>Pendant une selection, la souris hors de la zone visible fait defiler la page.</summary>
    private void UpdateAutoScroll()
    {
        double h = _scroller.ActualHeight;
        bool outside = _lastPointerInScroller.Y < 8 || _lastPointerInScroller.Y > h - 8;
        if (outside && !_autoScrollTimer.IsRunning) _autoScrollTimer.Start();
        else if (!outside) _autoScrollTimer.Stop();
    }

    private void AutoScrollTick()
    {
        if (_drag != Drag.Text && _drag != Drag.Rect) { _autoScrollTimer.Stop(); return; }
        double h = _scroller.ActualHeight;
        double dy = _lastPointerInScroller.Y < 8 ? -Math.Min(40, 8 - _lastPointerInScroller.Y + 6)
                  : _lastPointerInScroller.Y > h - 8 ? Math.Min(40, _lastPointerInScroller.Y - (h - 8) + 6) : 0;
        if (dy == 0) { _autoScrollTimer.Stop(); return; }
        _scroller.ChangeView(null, _scroller.VerticalOffset + dy, null, true);
    }

    // =========================================================================
    //  MOLETTE, ZOOM
    // =========================================================================
    private void OnPointerWheel(object sender, PointerRoutedEventArgs e)
    {
        DocumentTab? tab = _tab;
        PageLayout? layout = tab?.Layout;
        if (tab == null || layout == null) return;

        PointerPointProperties props = e.GetCurrentPoint(_scroller).Properties;
        if (props.IsHorizontalMouseWheel) return;
        int delta = props.MouseWheelDelta;
        if (delta == 0) return;

        // Ctrl + molette : zoom continu (SumatraPDF 3.6), le point sous le curseur reste fixe.
        if (!Presentation && e.KeyModifiers.HasFlag(Windows.System.VirtualKeyModifiers.Control))      // pas de zoom en presentation : la page occupe tout l'ecran
        {
            Windows.Foundation.Point p = e.GetCurrentPoint(_scroller).Position;
            var fix = new PointD(p.X, p.Y);
            layout.SetZoomVirtual(_zoomWheel.Next(Environment.TickCount64, delta, layout.GetZoomVirtual(true)), fix);     // zoom continu comme SumatraPDF 3.6
            ApplyLayout(invalidateRenders: true);
            e.Handled = true;
            return;
        }

        // Comme SumatraPDF : defilement ligne par ligne (continu et page par page) ; page par page : tourne la page.
        if (_wheel.Handle(layout, delta, e.KeyModifiers.HasFlag(Windows.System.VirtualKeyModifiers.Shift)))
        {
            e.Handled = true;
            ApplyLayout();
        }
    }

    // =========================================================================
    //  LIENS
    // =========================================================================
    public void FollowLink(PdfLink link)
    {
        DocumentTab? tab = _tab;
        PageLayout? layout = tab?.Layout;
        if (tab == null || layout == null) return;

        if (link.External)
        {
            _ = OpenExternalAsync(link.Uri);
            return;
        }
        if (link.TargetPage < 0 || link.TargetPage >= layout.PageCount)
        {
            Notify?.Invoke(L.T("Ce lien ne mène à aucune page"));
            return;
        }
        GoToDestination(link.TargetPage + 1, link.TargetY);
    }

    /// <summary>Saute a une page en memorisant la position pour "Retour" ; yPt : position sur la page en points (-1 = haut).</summary>
    public void GoToDestination(int page, double yPt)
    {
        PageLayout? layout = Layout;
        if (layout == null) return;

        layout.GoToPage(page, 0, addNavPoint: true);
        if (yPt > 0 && layout.Rotation == 0)
        {
            PageInfo p = layout.Page(page);
            double y = p.Pos.Y + yPt * PageLayout.DipPerPt * layout.GetZoomReal(page) - 12;
            layout.SetViewOffset(layout.ViewX, Math.Max(0, y));
        }
        ApplyLayout();
    }

    private async Task OpenExternalAsync(string uri)
    {
        // Seuls les liens web et les adresses de messagerie sont ouverts (jamais de fichier ni de programme).
        if (Uri.TryCreate(uri, UriKind.Absolute, out Uri? u) && (u.Scheme == "http" || u.Scheme == "https" || u.Scheme == "mailto"))
        {
            // mailto: sans le parametre "attach" (certains clients de messagerie joignent alors un fichier local au message).
            if (u.Scheme == "mailto" && u.Query.Contains("attach", StringComparison.OrdinalIgnoreCase))
            {
                Notify?.Invoke(L.T("Lien non ouvert : ") + uri);
                return;
            }
            try { await Windows.System.Launcher.LaunchUriAsync(u); }
            catch (Exception) { Notify?.Invoke(L.T("Impossible d'ouvrir le lien")); }
        }
        else Notify?.Invoke(L.T("Lien non ouvert : ") + uri);
    }

    // =========================================================================
    //  MENU CONTEXTUEL
    // =========================================================================
    private void OnRightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        DocumentTab? tab = _tab;
        if (tab?.Layout == null || Presentation) return;

        Windows.Foundation.Point pos = e.GetPosition(_surface);
        int page = 0; bool overImage = false; PdfLink? link = null; bool overAnnot = false;
        if (TryPageAt(pos, false, out int pg, out double fx, out double fy))
        {
            page = pg;
            overAnnot = PrepareAnnotContext(tab, pg, fx, fy);
            link = LinkUnder(tab, pg, fx, fy);
            overImage = HitAt(tab, pg, fx, fy) == HitKind.Image;
            if (overImage) { tab.ImageSel = new ImageSelection(pg, fx, fy); tab.TextSel = null; tab.RectSel = null; RedrawSelection(); }
        }
        if (page == 0) PrepareAnnotContext(tab, 0, 0, 0);
        ContextRequested?.Invoke(new ContextInfo(e.GetPosition(_scroller), page, overImage, link, tab.HasSelection, overAnnot));
        e.Handled = true;
    }

    // =========================================================================
    //  SELECTION : tout selectionner, copier
    // =========================================================================
    public void SelectAll()
    {
        DocumentTab? tab = _tab;
        PageLayout? layout = Layout;
        if (tab == null || layout == null) return;

        tab.ClearSelection();
        // Page courante seulement (en continu : toutes les pages, comme SumatraPDF).
        int first = layout.Continuous ? 1 : layout.StartPage;
        int last = layout.Continuous ? layout.PageCount : Math.Min(layout.PageCount, layout.StartPage + layout.Columns - 1);
        // Debut du texte de la premiere page, fin du texte de la derniere (pas les coins : voir PdfDocument.PageTextExtent).
        var fe = SelectionMath.ExtentToView(layout.Rotation, tab.Doc.PageTextExtent(first - 1));
        var le = SelectionMath.ExtentToView(layout.Rotation, tab.Doc.PageTextExtent(last - 1));
        tab.TextSel = new TextSelection(first, fe.sx, fe.sy, last, le.ex, le.ey, SelectGranularity.Char);
        RedrawSelection();
    }

    public void ClearSelection()
    {
        DocumentTab? tab = _tab;
        if (tab == null) return;
        bool had = tab.HasSelection || _annPage != 0;
        if (!had) return;
        tab.ClearSelection();
        ResetAnnotSelection();
        RedrawSelection();
    }

    /// <summary>Texte de la selection courante (vide s'il n'y en a pas). Thread d'interface seulement : voir GetSelectedTextAsync pour une grosse selection.</summary>
    public string GetSelectedText()
    {
        DocumentTab? tab = _tab;
        PageLayout? layout = Layout;
        if (tab == null || layout == null) return "";
        return ExtractSelectedText(tab, layout, Dpi);
    }

    /// <summary>
    /// Comme GetSelectedText, mais l'extraction (page par page) se fait en arriere-plan. Tout ce qui touche a l'interface (dpi, selection)
    /// est lu ICI, sur le thread d'interface : un thread de fond qui interroge un element WinUI leve une exception ("copie impossible").
    /// </summary>
    public async Task<string> GetSelectedTextAsync()
    {
        DocumentTab? tab = _tab;
        PageLayout? layout = Layout;
        if (tab == null || layout == null) return "";
        double dpi = Dpi;
        return await Task.Run(() => ExtractSelectedText(tab, layout, dpi));
    }

    private static string ExtractSelectedText(DocumentTab tab, PageLayout layout, double dpi)
    {
        if (tab.TextSel is { } s)
        {
            int lo = Math.Min(s.PageA, s.PageB), hi = Math.Max(s.PageA, s.PageB);
            var parts = new List<string>();
            for (int n = lo; n <= hi; n++)
            {
                if (SelectionOnPage(s, n, layout.Rotation, tab.Doc) is not { } sel) continue;
                (float scale, double nW, double nH) = Native(layout, n, dpi);
                string t = tab.Doc.GetSelectionText(n - 1, scale, layout.Rotation, sel.ax * nW, sel.ay * nH, sel.bx * nW, sel.by * nH, sel.g);
                if (t.Length > 0) parts.Add(t.TrimEnd('\r', '\n'));
            }
            return string.Join("\r\n", parts);
        }
        if (tab.RectSel is { } r)
        {
            (float scale, double nW, double nH) = Native(layout, r.Page, dpi);
            return tab.Doc.GetRectText(r.Page - 1, scale, layout.Rotation, r.X0 * nW, r.Y0 * nH, r.X1 * nW, r.Y1 * nH).TrimEnd('\r', '\n');
        }
        return "";
    }

    /// <summary>Copie la selection dans le presse-papiers : image si une image est selectionnee, sinon le texte (et l'image d'une zone rectangulaire).</summary>
    public async Task CopySelectionAsync()
    {
        DocumentTab? tab = _tab;
        PageLayout? layout = Layout;
        if (tab == null || layout == null) return;

        try
        {
            var package = new DataPackage { RequestedOperation = DataPackageOperation.Copy };

            if (tab.ImageSel is { } im)
            {
                (float scale, double nW, double nH) = Native(layout, im.Page);
                using NativeDib dib = tab.Doc.ExtractImage(im.Page - 1, scale, layout.Rotation, im.Fx * nW, im.Fy * nH);
                package.SetBitmap(await EncodePngAsync(dib));
                SetClipboard(package);
                Notify?.Invoke(L.F($"Image copiée ({dib.Width} × {dib.Height})"));
                return;
            }

            // Tout selectionner dans un gros document : l'extraction du texte (page par page) ne doit pas figer la fenetre.
            if (tab.TextSel is { } ts && Math.Abs(ts.PageB - ts.PageA) > 20) Notify?.Invoke(L.T("Copie en cours…"));
            string text = await GetSelectedTextAsync();
            if (_tab != tab) return;                        // onglet change pendant l'extraction : on ne copie pas le texte d'un autre document
            bool hasRect = tab.RectSel != null;
            if (text.Length == 0 && !hasRect) { Notify?.Invoke(L.T("Rien à copier")); return; }
            if (text.Length > 0) package.SetText(text);

            if (tab.RectSel is { } r)
            {
                // Une zone rectangulaire copie aussi l'image de la zone (comme SumatraPDF).
                (float scale, double nW, double nH) = Native(layout, r.Page);
                int x0 = (int)(Math.Min(r.X0, r.X1) * nW), y0 = (int)(Math.Min(r.Y0, r.Y1) * nH);
                int x1 = (int)Math.Ceiling(Math.Max(r.X0, r.X1) * nW), y1 = (int)Math.Ceiling(Math.Max(r.Y0, r.Y1) * nH);
                if (x1 > x0 && y1 > y0)
                {
                    using NativeDib dib = await Task.Run(() => tab.Doc.RenderRegion(r.Page - 1, scale, layout.Rotation, x0, y0, x1, y1, ColorFlags));
                    package.SetBitmap(await EncodePngAsync(dib));
                }
            }
            SetClipboard(package);
            Notify?.Invoke(text.Length > 0 ? L.F($"{text.Length} caractères copiés") : L.T("Zone copiée"));
        }
        catch (Exception ex)
        {
            Notify?.Invoke(L.T("Copie impossible : ") + ex.Message);
        }
    }

    /// <summary>Encode une image du moteur en PNG (flux en memoire, position a la fin).</summary>
    internal static async Task<InMemoryRandomAccessStream> EncodePngStreamAsync(NativeDib dib)
    {
        var pixels = new byte[dib.Stride * dib.Height];
        Marshal.Copy(dib.Pointer, pixels, 0, pixels.Length);

        var stream = new InMemoryRandomAccessStream();
        BitmapEncoder encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, stream);
        encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, (uint)dib.Width, (uint)dib.Height, 96, 96, pixels);
        await encoder.FlushAsync();
        return stream;
    }

    private static async Task<RandomAccessStreamReference> EncodePngAsync(NativeDib dib) =>
        RandomAccessStreamReference.CreateFromStream(await EncodePngStreamAsync(dib));

    private static void SetClipboard(DataPackage package)
    {
        Clipboard.SetContent(package);
        try { Clipboard.Flush(); }
        catch (Exception swallowed) { /* presse-papiers occupe : le contenu est quand meme copie */ Diag.Note("DocumentViewer:1581", swallowed); }
    }

    // =========================================================================
    //  DEFILEMENT PAR COMMANDES (clavier)
    // =========================================================================
    /// <summary>Fleches haut/bas et demi-page : defile ou tourne la page (comme SumatraPDF).</summary>
    public void KeyScrollV(int dir, double amount) { if (Layout is { } l) { l.KeyScrollV(dir, amount); ApplyLayout(); } }
    public void KeyScrollHalfPage(int dir) { if (Layout is { } l) { l.KeyScrollHalfPage(dir); ApplyLayout(); } }
    public void KeyScrollH(int dir, double amount) { if (Layout is { } l) { l.KeyScrollH(dir, amount); ApplyLayout(); } }
    public void KeyScrollPage(int dir) { if (Layout is { } l) { l.KeyScrollPage(dir); ApplyLayout(); } }

    public void ScrollBy(double dx, double dy, bool changePage)
    {
        PageLayout? layout = Layout;
        if (layout == null) return;
        if (dx != 0) layout.ScrollXBy(dx);
        if (dy != 0) layout.ScrollYBy(dy, changePage);
        ApplyLayout();
    }

    public void SetColors(ColorMode mode)
    {
        Colors = mode;
        InvalidateRender();
    }

    // =========================================================================
    //  ACTIONS APPELEES PAR LES COMMANDES
    // =========================================================================
    private PointD ViewCenter() => new(_scroller.ActualWidth / 2, _scroller.ActualHeight / 2);

    public void SetZoom(double zoomVirtual, bool aroundCenter = true)
    {
        _wheel.Reset();
        PageLayout? layout = Layout;
        if (layout == null) return;
        layout.SetZoomVirtual(zoomVirtual, aroundCenter && zoomVirtual > 0 ? ViewCenter() : null);
        ApplyLayout(invalidateRenders: true);
    }

    public void ZoomStep(bool zoomIn)
    {
        PageLayout? layout = Layout;
        if (layout == null) return;
        if (zoomIn) layout.ZoomIn(ViewCenter()); else layout.ZoomOut(ViewCenter());
        ApplyLayout(invalidateRenders: true);
    }

    public void SetArrangement(PageArrangement kind, bool continuous)
    {
        _wheel.Reset();
        PageLayout? layout = Layout;
        if (layout == null) return;
        ClearSelection();
        layout.SetDisplayMode(kind, continuous);
        ApplyLayout(invalidateRenders: true);
    }

    /// <summary>Change disposition ET zoom en une seule fois (boutons de la barre) : la page courante est conservee.</summary>
    public void SetArrangementAndZoom(PageArrangement kind, bool continuous, double zoomVirtual)
    {
        _wheel.Reset();
        PageLayout? layout = Layout;
        if (layout == null) return;
        ClearSelection();
        layout.SetDisplayMode(kind, continuous);
        layout.SetZoomVirtual(zoomVirtual, null);
        ApplyLayout(invalidateRenders: true);
    }

    public void SetReadingDirection(bool rightToLeft)
    {
        PageLayout? layout = Layout;
        if (layout == null || layout.R2L == rightToLeft) return;
        layout.R2L = rightToLeft;
        ScrollState ss = layout.GetScrollState();
        layout.Relayout(layout.ZoomVirtual, layout.Rotation);
        layout.SetScrollState(ss);
        ApplyLayout(invalidateRenders: true);
    }

    public void Rotate(int delta)
    {
        PageLayout? layout = Layout;
        if (layout == null) return;
        ClearSelection();
        layout.SetRotation(layout.Rotation + delta);
        ApplyLayout(invalidateRenders: true);
    }

    public void GoToPage(int page, bool addNavPoint = true)
    {
        PageLayout? layout = Layout;
        if (layout == null) return;
        layout.GoToPage(Math.Clamp(page, 1, layout.PageCount), 0, addNavPoint);
        ApplyLayout();
    }

    public void GoNext() { if (Layout is { } l) { l.GoToNextPage(0); ApplyLayout(); } }
    public void GoPrev() { if (Layout is { } l) { l.GoToPrevPage(0); ApplyLayout(); } }
    public void GoFirst() { if (Layout is { } l) { l.GoToFirstPage(); ApplyLayout(); } }
    public void GoLast() { if (Layout is { } l) { l.GoToLastPage(); ApplyLayout(); } }

    public void Navigate(int dir)
    {
        if (Layout is { } l && l.CanNavigate(dir)) { l.Navigate(dir); ApplyLayout(); }
    }

    /// <summary>Marges nulles pour la presentation (la page occupe tout l'ecran).</summary>
    public void SetPresentationLayout(bool on)
    {
        PageLayout? layout = Layout;
        if (layout == null) return;
        layout.WindowMargin = on ? new ThicknessD(0, 0, 0, 0) : new ThicknessD(5, 7, 7, 5);
        layout.PageSpacing = on ? new SizeD(0, 0) : new SizeD(4, 4);
        layout.Relayout(layout.ZoomVirtual, layout.Rotation);
    }

    /// <summary>
    /// Affiche un resultat de recherche : calcule son rectangle a l'echelle d'affichage, defile jusqu'a lui
    /// et le met en evidence (orange).
    /// </summary>
    public async Task ShowHitAsync(FindHit hit)
    {
        DocumentTab? tab = _tab;
        PageLayout? layout = Layout;
        if (tab == null || layout == null || tab.SearchText == null) return;

        (float scale, double nW, double nH) = Native(layout, hit.Page);
        PdfDocument doc = tab.Doc;
        string needle = tab.SearchText;
        bool matchCase = tab.MatchCase;
        int rot = layout.Rotation;

        IReadOnlyList<PixelRect> rects;
        try { rects = await Task.Run(() => doc.SearchPageEx(hit.Page - 1, needle, scale, rot, matchCase)); }
        catch (Exception) { return; }
        if (_tab != tab || tab.Layout == null) return;
        layout = tab.Layout;                       // le document a pu etre recharge pendant la recherche : nouvelle mise en page
        if (hit.Page < 1 || hit.Page > layout.PageCount) return;

        tab.CurrentHit = hit;
        if (hit.Index < rects.Count && nW > 0 && nH > 0)
        {
            if (!layout.Page(hit.Page).Shown) layout.GoToPage(hit.Page, 0, false);
            PageInfo p = layout.Page(hit.Page);
            double kx = p.Pos.W / nW, ky = p.Pos.H / nH;
            PixelRect r = rects[hit.Index];
            layout.ScrollToRect(hit.Page, new RectD(p.Pos.X + r.X0 * kx, p.Pos.Y + r.Y0 * ky, r.Width * kx, r.Height * ky));
        }
        else layout.GoToPage(hit.Page, 0, false);

        ApplyLayout();
        InvalidateOverlays();
    }
}
