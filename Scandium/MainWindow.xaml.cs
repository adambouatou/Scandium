// =============================================================================
//  MainWindow.xaml.cs  -  fenetre principale (1/3) : onglets, panneau lateral,
//  recherche, favoris, page d'accueil, mise a jour de l'interface.
//  Les commandes et raccourcis sont dans MainWindow.Commands.cs, les boites de
//  dialogue dans MainWindow.Dialogs.cs.
// =============================================================================
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading.Tasks;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.UI;
using WinRT.Interop;
using IOPath = System.IO.Path;

namespace Scandium;

public sealed partial class MainWindow : Window
{
    private static readonly string[] SupportedExtensions =
    {
        ".pdf", ".xps", ".oxps", ".epub", ".mobi", ".fb2", ".cbz", ".svg",
        ".jpg", ".jpeg", ".png", ".gif", ".bmp", ".tif", ".tiff", ".jp2", ".webp"
    };

    private const int MaxLoadedThumbs = 60;

    private readonly AppData _data = AppData.Load();
    private readonly PageSurface _surface = new();
    private readonly DocumentViewer _viewer;
    private readonly DispatcherQueueTimer _saveTimer, _trimTimer, _toastTimer, _reloadTimer;
    private readonly Stack<string> _closedFiles = new();
    private readonly Dictionary<DocumentTab, FileSystemWatcher> _watchers = new();
    private readonly HashSet<DocumentTab> _reloadPending = new(), _reloading = new();

    private List<string>? _restartWith;   // non nul : on relance l'application apres la fermeture (changement de langue)
    private bool _busy;             // impression en cours
    private bool _updating;         // evite les boucles d'evenements pendant UpdateUi()
    private bool _matchCase;
    private bool _pageInfoVisible;

    private static Uri AssetUri(string name) => new(IOPath.Combine(AppContext.BaseDirectory, "Assets", name));

    private DocumentTab? CurrentTab => (Tabs.SelectedItem as TabViewItem)?.Tag as DocumentTab;
    private AppSettings Settings => _data.Settings;

    public MainWindow()
    {
        InitializeComponent();
        if (L.IsRtl)
        {
            // Arabe : interface en miroir ; la barre de titre (onglets + boutons systeme) et les pages du document restent de gauche a droite.
            RootGrid.FlowDirection = FlowDirection.RightToLeft;
            TitleRow.FlowDirection = FlowDirection.LeftToRight;
            PageScroll.FlowDirection = FlowDirection.LeftToRight;
        }
        HookTabDrag();
        Title = "Scandium";
        try { AppWindow.SetIcon(IOPath.Combine(AppContext.BaseDirectory, "Assets", "Scandium.ico")); } catch (Exception swallowed) { Diag.Note("MainWindow.xaml:73", swallowed); }
        UiLocalizer.Apply(RootGrid);                  // textes fixes du XAML dans la langue choisie
        OutlineItem.Text = L.T("Sommaire"); ThumbsItem.Text = L.T("Miniatures");
        try { HomeLogo.Source = new BitmapImage(AssetUri("scandium-128.png")); } catch (Exception swallowed) { Diag.Note("MainWindow.xaml:76", swallowed); }

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(DragRegion);
        AppWindow.Resize(new SizeInt32(1360, 860));
        ApplyStartupPlacement(App.Startup);
        WindowInterop.Listen(Hwnd, OnExternalOpenRequest);      // recoit les onglets glisses depuis une autre fenetre Scandium

        // La zone de lecture : le visualiseur gere les pages, la souris et la molette.
        PageScroll.Content = _surface;
        PageScroll.IsTabStop = true;                // un clic sur la page retire le focus des champs de saisie
        PageScroll.UseSystemFocusVisuals = false;
        _viewer = new DocumentViewer(PageScroll, _surface, DispatcherQueue);
        _viewer.WheelNotchesPerPage = Settings.WheelNotchesPerPage;
        _viewer.StateChanged += OnViewerStateChanged;
        _viewer.Notify += text => ShowToast(text);
        _viewer.ContextRequested += OnContextRequested;

        // Minuteries : enregistrement differe, liberation de la memoire, messages, rechargement.
        _saveTimer = MakeTimer(1500, () => { SaveCurrentState(); _data.Save(); });
        _trimTimer = MakeTimer(4000, MemoryTrimmer.Trim);
        _toastTimer = MakeTimer(3500, () => { Toast.IsOpen = false; if (_settingsToast != null) _settingsToast.IsOpen = false; });
        _reloadTimer = MakeTimer(700, ReloadPendingDocuments);

        Activated += (_, e) =>
        {
            _windowActive = e.WindowActivationState != WindowActivationState.Deactivated;
            if (!_windowActive) RequestTrim();
        };

        BuildZoomMenu();
        BuildLayoutMenu();
        BuildColorsMenu();
        BuildMainMenu();
        BuildAppMenuBar();
        BuildPageMenu();
        BuildAnnotationMenus();
        ApplySettings();

        RootGrid.PreviewKeyDown += OnPreviewKeyDown;
        RootGrid.ActualThemeChanged += (_, _) => OnThemeChanged();
        OnThemeChanged();
        Closed += OnWindowClosed;
        RootGrid.Loaded += async (_, _) =>
        {
            try { DisableNativeTabDrag(); UpdateTitleBarInsets(); OnThemeChanged(); UpdateMinimumWindowSize(); await StartupAsync(); }
            catch (Exception ex) { CrashLog.Show(L.T("Erreur au démarrage (chargement de la fenêtre)"), ex); }
        };
        RootGrid.SizeChanged += (_, _) => UpdateTitleBarInsets();
        Tabs.TabItemsChanged += (_, _) => { UpdateDragRegion(); UpdateHomeClosable(); };     // zone de deplacement : s'etire quand il n'y a plus d'onglet

        UpdateUi();
    }

    private static Style BodyStrongStyle => Res<Style>("BodyStrongTextBlockStyle", null!);
    private static Style CaptionStyle => Res<Style>("CaptionTextBlockStyle", null!);

    /// <summary>Ressource de theme (pinceau, style...) ou valeur de secours si elle n'existe pas.</summary>
    internal static T Res<T>(string key, T fallback) where T : class
    {
        // Couleurs Fluent courantes : valeurs explicites par theme (la lecture des ressources renvoyait parfois celles du mauvais theme).
        if (typeof(T).IsAssignableFrom(typeof(SolidColorBrush)) && FixedBrushes.TryGetValue(key, out var pair))
        {
            uint argb = _themeKey == "Dark" ? pair.Dark : pair.Light;
            return (T)(object)new SolidColorBrush(Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb));
        }
        // Le theme de la fenetre peut differer de celui de Windows (reglage Clair/Sombre) : on lit donc
        // d'abord le dictionnaire du theme effectivement affiche, puis seulement les ressources globales.
        if (FindThemed(Application.Current.Resources, _themeKey, key, 0) is T themed) return themed;
        return Application.Current.Resources.TryGetValue(key, out object? v) && v is T t ? t : fallback;
    }

    private static string _themeKey = "Default";

    /// <summary>Couleurs Fluent courantes (valeurs officielles de Windows 11) : sombre / clair, format ARGB.</summary>
    private static readonly Dictionary<string, (uint Dark, uint Light)> FixedBrushes = new()
    {
        ["SolidBackgroundFillColorSecondaryBrush"] = (0xFF1C1C1C, 0xFFEEEEEE),
        ["ControlStrokeColorDefaultBrush"] = (0x12FFFFFF, 0x0F000000),
        ["CardStrokeColorDefaultBrush"] = (0x19000000, 0x0F000000),
        ["CardBackgroundFillColorSecondaryBrush"] = (0x08FFFFFF, 0x80F6F6F6),
        ["LayerOnMicaBaseAltFillColorDefaultBrush"] = (0x4C3A3A3A, 0x80FFFFFF),
        ["TextFillColorPrimaryBrush"] = (0xFFFFFFFF, 0xE4000000),
        ["TextFillColorSecondaryBrush"] = (0xC5FFFFFF, 0x9E000000),
        ["SystemFillColorCriticalBrush"] = (0xFFFF99A4, 0xFFC42B1C),
        ["SystemFillColorCautionBrush"] = (0xFFFCE100, 0xFF9D5D00),
    };

    /// <summary>Cherche une ressource dans le dictionnaire du theme demande, puis dans les dictionnaires fusionnes.</summary>
    private static object? FindThemed(ResourceDictionary dict, string themeKey, string key, int depth)
    {
        if (depth > 8) return null;
        if (dict.ThemeDictionaries.TryGetValue(themeKey, out object? td) && td is ResourceDictionary tdict
            && tdict.TryGetValue(key, out object? found))
            return found;
        foreach (ResourceDictionary merged in dict.MergedDictionaries)
        {
            object? r = FindThemed(merged, themeKey, key, depth + 1);
            if (r != null) return r;
        }
        return null;
    }

    /// <summary>Fond de la zone de lecture : couleur standard de Windows pour le theme courant (fenetre en Mica).</summary>
    private static Brush ViewerCardBrush() => Res<Brush>("SolidBackgroundFillColorSecondaryBrush", new SolidColorBrush(Color.FromArgb(255, 243, 243, 243)));

    /// <summary>Pinceau du dictionnaire de theme demande (sombre / clair) : utilise pour la notification.</summary>
    internal static Brush ThemeBrush(string key, bool dark, Brush fallback) =>
        FindThemed(Application.Current.Resources, dark ? "Dark" : "Light", key, 0) as Brush ?? fallback;

    /// <summary>Applique le theme effectif : titre de fenetre, fonds et cartes construits en code.</summary>
    private void OnThemeChanged()
    {
        _themeKey = RootGrid.ActualTheme == ElementTheme.Dark ? "Dark" : "Light";
        try
        {
            var tb = AppWindow.TitleBar;
            bool dark = RootGrid.ActualTheme == ElementTheme.Dark;
            Windows.UI.Color fg = dark ? Windows.UI.Color.FromArgb(255, 255, 255, 255) : Windows.UI.Color.FromArgb(255, 0, 0, 0);
            Windows.UI.Color inactive = dark ? Windows.UI.Color.FromArgb(255, 150, 150, 150) : Windows.UI.Color.FromArgb(255, 120, 120, 120);
            Windows.UI.Color hover = dark ? Windows.UI.Color.FromArgb(40, 255, 255, 255) : Windows.UI.Color.FromArgb(25, 0, 0, 0);
            Windows.UI.Color press = dark ? Windows.UI.Color.FromArgb(25, 255, 255, 255) : Windows.UI.Color.FromArgb(15, 0, 0, 0);
            Windows.UI.Color none = Windows.UI.Color.FromArgb(0, 0, 0, 0);
            tb.ButtonBackgroundColor = none; tb.ButtonInactiveBackgroundColor = none;
            tb.ButtonForegroundColor = fg; tb.ButtonInactiveForegroundColor = inactive;
            tb.ButtonHoverBackgroundColor = hover; tb.ButtonHoverForegroundColor = fg;
            tb.ButtonPressedBackgroundColor = press; tb.ButtonPressedForegroundColor = fg;
        }
        catch (Exception swallowed) { Diag.Note("MainWindow.xaml:204", swallowed); }
        if (_presentation) return;
        try
        {
            ViewerCard.Background = CurrentTab == null
                ? new SolidColorBrush(Color.FromArgb(0, 0, 0, 0))
                : ViewerCardBrush();
            RefreshHome();
        }
        catch (Exception ex) { CrashLog.Write(L.T("Erreur changement de thème (ignorée)"), ex); }
    }

    private DispatcherQueueTimer MakeTimer(int ms, Action tick)
    {
        DispatcherQueueTimer t = DispatcherQueue.CreateTimer();
        t.Interval = TimeSpan.FromMilliseconds(ms);
        t.IsRepeating = false;
        t.Tick += (_, _) => tick();
        return t;
    }

    private void RequestTrim() { _trimTimer.Stop(); _trimTimer.Start(); }

    private double _toolbarWidthDip;

    /// <summary>La fenetre ne peut pas etre reduite en dessous de la largeur ou toute la barre d'outils reste visible.</summary>
    private void UpdateMinimumWindowSize()
    {
        try
        {
            double scale = RootGrid.XamlRoot?.RasterizationScale ?? 1.0;
            if (Toolbar.Visibility == Visibility.Visible && !_fullscreen)
            {
                // Largeur "au maximum" : avec les boutons precedent / suivant de la recherche visibles (s'ils ne sont pas masques).
                Visibility pv = SearchPrevButton.Visibility, nv = SearchNextButton.Visibility;
                if (!ToolHidden("search")) { SearchPrevButton.Visibility = Visibility.Visible; SearchNextButton.Visibility = Visibility.Visible; }
                try { Toolbar.Measure(new Windows.Foundation.Size(double.PositiveInfinity, Toolbar.Height)); }
                finally { SearchPrevButton.Visibility = pv; SearchNextButton.Visibility = nv; }     // jamais laisser ces boutons affiches de force
                if (Toolbar.DesiredSize.Width > 100) _toolbarWidthDip = Toolbar.DesiredSize.Width;
            }
            double dip = Settings.ShowToolbar && _toolbarWidthDip > 0 ? _toolbarWidthDip : 560;
            if (Settings.ShowMenuBar && !_fullscreen)
            {
                AppMenuBar.Measure(new Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity));
                dip = Math.Max(dip, Math.Min(AppMenuBar.DesiredSize.Width, 900));
            }
            int w = (int)Math.Ceiling((dip + 16) * scale);                 // + bordures de la fenetre
            DisplayArea area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Nearest);
            w = Math.Min(w, (int)(area.WorkArea.Width * 0.95));
            WindowInterop.MinWidthPx = w;
            WindowInterop.MinHeightPx = (int)(420 * scale);
            // La fenetre est deja plus etroite que le nouveau minimum (bouton affiche, menus ajoutes) : on l'elargit.
            if (!_fullscreen && AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Restored } && AppWindow.Size.Width < w)
                AppWindow.Resize(new SizeInt32(w, AppWindow.Size.Height));
        }
        catch (Exception swallowed) { Diag.Note("MainWindow.xaml:259", swallowed); }
    }

    private void UpdateTitleBarInsets()
    {
        double scale = RootGrid.XamlRoot?.RasterizationScale ?? 1.0;
        RightInsetColumn.Width = new GridLength(AppWindow.TitleBar.RightInset / scale);
        UpdateDragRegion();
    }

    private bool _dragRegionCustom;

    /// <summary>
    /// Zone de deplacement de la fenetre. Avec des onglets : la fin de la rangee (DragRegion, via SetTitleBar).
    /// Sans aucun onglet, la rangee est vide : toute la barre du haut (sauf les boutons de la fenetre) devient zone de deplacement,
    /// declaree directement au systeme.
    /// </summary>
    /// <summary>L'onglet Accueil n'a de croix de fermeture que s'il y a d'autres onglets ouverts.</summary>
    private void UpdateHomeClosable()
    {
        try
        {
            bool alone = Tabs.TabItems.Count <= 1;
            foreach (TabViewItem t in Tabs.TabItems.OfType<TabViewItem>())
                if (t.Tag is string s && s == HomeTag) t.IsClosable = !alone;
        }
        catch (Exception swallowed) { Diag.Note("MainWindow.xaml:285", swallowed); }
    }

    private void UpdateDragRegion()
    {
        try
        {
            bool empty = Tabs.TabItems.Count == 0 && TitleRow.Visibility == Visibility.Visible;
            var source = Microsoft.UI.Input.InputNonClientPointerSource.GetForWindowId(AppWindow.Id);
            if (empty)
            {
                double scale = RootGrid.XamlRoot?.RasterizationScale ?? 1.0;
                int w = (int)Math.Max(48, TitleRow.ActualWidth * scale - AppWindow.TitleBar.RightInset);
                int h = (int)Math.Max(1, TitleRow.ActualHeight * scale);
                if (h <= 1) return;       // mise en page pas encore faite : SizeChanged rappellera cette methode
                source.SetRegionRects(Microsoft.UI.Input.NonClientRegionKind.Caption, new[] { new RectInt32(0, 0, w, h) });
                _dragRegionCustom = true;
            }
            else if (_dragRegionCustom)
            {
                source.ClearRegionRects(Microsoft.UI.Input.NonClientRegionKind.Caption);
                SetTitleBar(DragRegion);         // retour a la zone habituelle
                _dragRegionCustom = false;
            }
        }
        catch (Exception ex) { CrashLog.Write(L.T("Zone de déplacement de la fenêtre (ignorée)"), ex); }
    }

    // =========================================================================
    //  REGLAGES
    // =========================================================================
    private void ApplySettings()
    {
        RootGrid.RequestedTheme = Settings.Theme switch { "Light" => ElementTheme.Light, "Dark" => ElementTheme.Dark, _ => ElementTheme.Default };
        try { Tabs.IsAddTabButtonVisible = Settings.ShowHome; } catch (Exception swallowed) { Diag.Note("MainWindow.xaml:319", swallowed); }   // sans page d'accueil : pas de bouton "+"
        Visibility toolbarVis = Settings.ShowToolbar ? Visibility.Visible : Visibility.Collapsed;
        if (_fullscreen)
        {
            // Plein ecran / presentation : l'interface reste masquee ; le reglage sera applique a la sortie.
            _savedChrome.Toolbar = toolbarVis;
            _savedChrome.Sidebar = Settings.ShowSidebar;
        }
        else
        {
            Toolbar.Visibility = toolbarVis;
            MenuBarHost.Visibility = Settings.ShowMenuBar ? Visibility.Visible : Visibility.Collapsed;
            SetSidebarVisible(Settings.ShowSidebar);
        }
        ApplyToolbarButtons();
        ScrollBarVisibility sb = Settings.ShowScrollbars && !_presentation ? ScrollBarVisibility.Auto : ScrollBarVisibility.Hidden;
        PageScroll.VerticalScrollBarVisibility = sb;
        PageScroll.HorizontalScrollBarVisibility = sb;
        _viewer.Colors = Settings.Colors;
        if (RootGrid.IsLoaded) UpdateMinimumWindowSize();
    }

    private void SetSidebarVisible(bool show)
    {
        Settings.ShowSidebar = show;
        SidebarColumn.Width = new GridLength(show ? Settings.SidebarWidth : 0);
        SidePanel.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        SidebarToggle.IsChecked = show;
    }

    // =========================================================================
    //  DEMARRAGE : ligne de commande, session precedente
    // =========================================================================
    private async Task StartupAsync()
    {
        StartupOptions opts = App.Startup;

        var files = opts.Files.Where(File.Exists).ToList();

        if (Program.IsLeader) StartOpenQueue();      // fenêtre qui reçoit les fichiers lancés depuis l'Explorateur (voir Program.TryForwardToLeader)

        bool alone = OtherWindowCount() == 0;
        if (files.Count == 0 && Settings.RestoreSession && alone)       // une 2e fenetre lancee a la main ne duplique pas les onglets deja ouverts
            files = Settings.Session.Concat(Settings.SessionPending).Distinct(StringComparer.OrdinalIgnoreCase).Where(File.Exists).ToList();
        if (alone && Settings.SessionPending.Count > 0) { Settings.SessionPending = new List<string>(); _data.Save(); }

        foreach (string f in files)
            await OpenPathAsync(f, select: f == files.Last(), startPage: opts.Files.Contains(f) ? opts.Page : null, startZoom: opts.Zoom, startView: opts.View, startContinuous: opts.Continuous);

        if (opts.InvertColors) { Settings.Colors = ColorMode.Inverted; _viewer.SetColors(ColorMode.Inverted); }
        EnsureHomeTab();       // rien d'ouvert : la page d'accueil est la page par defaut
        if (CurrentTab == null) RefreshHome();
        if (opts.Presentation && CurrentTab != null) EnterPresentation();
        else if (opts.Fullscreen && CurrentTab != null) EnterFullscreen();
    }

    // =========================================================================
    //  OUVERTURE ET ONGLETS
    // =========================================================================
    private static bool IsSupported(string path) =>
        SupportedExtensions.Contains(IOPath.GetExtension(path).ToLowerInvariant());

    private async Task PickAndOpenAsync()
    {
        if (_busy) return;
        var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
        InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(this));
        foreach (string ext in SupportedExtensions) picker.FileTypeFilter.Add(ext);

        IReadOnlyList<StorageFile> files = await picker.PickMultipleFilesAsync();
        if (files == null) return;
        foreach (StorageFile f in files) await OpenUserFileAsync(f.Path);
    }

    // Comme SumatraPDF : un nouvel onglet est la page d'accueil (fichiers frequemment lus), pas une boite de selection de fichier.
    private void OnAddTabButtonClick(TabView sender, object args) => NewTab();

    private const string HomeTag = "home";

    /// <summary>"+" / Ctrl+T : page d'accueil (sans effet si elle est désactivée).</summary>
    private void NewTab()
    {
        if (Settings.ShowHome) OpenHomeTab();      // page d'accueil désactivée : Ctrl+T ne fait rien
    }

    /// <summary>Aucun onglet ouvert : on affiche la page d'accueil (si elle est activee).</summary>
    private void EnsureHomeTab()
    {
        if (Settings.ShowHome && Tabs.TabItems.Count == 0) OpenHomeTab();
    }

    private void OpenHomeTab()
    {
        foreach (TabViewItem t in Tabs.TabItems.OfType<TabViewItem>())
            if (t.Tag is string s && s == HomeTag) { Tabs.SelectedItem = t; return; }

        var item = new TabViewItem
        {
            Header = L.T("Accueil"), Tag = HomeTag,
            IconSource = new FontIconSource { Glyph = "\uE80F" }
        };
        var menu = new MenuFlyout();
        var close = new MenuFlyoutItem { Text = L.T("Fermer") };
        close.Click += (_, _) => _ = CloseTabAsync(item);
        menu.Items.Add(close);
        item.ContextFlyout = menu;
        LockTabDrag(item);
        Tabs.TabItems.Add(item);
        Tabs.SelectedItem = item;
    }

    private async Task<DocumentTab?> OpenPathAsync(string path, bool select = true, int? startPage = null,
                                                   double? startZoom = null, PageArrangement? startView = null, bool? startContinuous = null)
    {
        try { path = IOPath.GetFullPath(path); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or System.Security.SecurityException)
        {
            ShowToast(L.T("Impossible d'ouvrir le fichier") + " : " + path);        // chemin invalide (caractere interdit...)
            return null;
        }

        // Deja en cours d'ouverture (double clic, glisser-deposer repete) : on n'ouvre pas deux fois le meme fichier.
        if (!_opening.Add(path.ToLowerInvariant())) return null;
        try { return await OpenPathCoreAsync(path, select, startPage, startZoom, startView, startContinuous); }
        finally { _opening.Remove(path.ToLowerInvariant()); }
    }

    private readonly HashSet<string> _opening = new();

    // ---- file d'attente des fichiers lancés depuis l'Explorateur -------------------------------
    // Beaucoup de fichiers = beaucoup de lancements simultanés. Chacun note son fichier dans une petite file (un fichier texte,
    // écriture quasi instantanée) puis s'efface ; la fenêtre « leader » la lit toutes les 250 ms et ouvre les onglets un par un.
    private DispatcherTimer? _queueTimer;
    private bool _drainingQueue;

    private void StartOpenQueue()
    {
        _queueTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _queueTimer.Tick += async (_, _) => await DrainOpenQueueAsync();
        _queueTimer.Start();
    }

    private async Task DrainOpenQueueAsync()
    {
        if (_drainingQueue) return;
        _drainingQueue = true;
        try
        {
            string[] lines;
            try
            {
                if (!File.Exists(Program.QueueFilePath)) return;
                using var fs = new FileStream(Program.QueueFilePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
                if (fs.Length == 0) return;
                using var reader = new StreamReader(fs, System.Text.Encoding.UTF8, true, 1024, leaveOpen: true);
                lines = reader.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries);
                fs.SetLength(0);
            }
            catch (IOException) { return; }          // en cours d'écriture par un autre lancement : au prochain tour
            catch (Exception) { return; }

            // Les chemins valides d'abord, puis ouverture : seul le dernier onglet est sélectionné (afficher chaque document pour rien coûte cher).
            var paths = new List<string>();
            foreach (string line in lines)
            {
                string[] parts = line.TrimEnd('\r').Split('\t', 2);
                if (parts.Length != 2 || !long.TryParse(parts[0], out long ticks)) continue;
                if (DateTime.UtcNow - new DateTime(ticks, DateTimeKind.Utc) > TimeSpan.FromMinutes(15)) continue;      // trop ancien (reste d'une session plantée) : ignoré ; large, car un mot de passe à saisir peut retenir la file longtemps
                string path = parts[1];
                if (!IOPath.IsPathRooted(path) || !IsSupported(path) || !File.Exists(path)) continue;
                if (!paths.Contains(path, StringComparer.OrdinalIgnoreCase)) paths.Add(path);
            }
            bool any = false;
            for (int i = 0; i < paths.Count; i++)
            {
                try { ImportReadingState(paths[i]); await OpenPathAsync(paths[i], select: i == paths.Count - 1); any = true; }
                catch (Exception ex) { ShowToast(L.T("Erreur : ") + ex.Message); }
            }
            if (any) { Activate(); WindowInterop.BringToFront(Hwnd); }
        }
        finally { _drainingQueue = false; }
    }

    /// <summary>Ouverture demandée par l'utilisateur (sélecteur, accueil, favoris, glisser-déposer) :
    /// nouvel onglet, ou nouvelle fenêtre si l'option « Ouvrir dans un nouvel onglet » est désactivée.</summary>
    private async Task<DocumentTab?> OpenUserFileAsync(string path, int? page = null)
    {
        try { path = IOPath.GetFullPath(path); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return await OpenPathAsync(path); }
        bool alreadyHere = Tabs.TabItems.OfType<TabViewItem>().Any(t => t.Tag is DocumentTab d && string.Equals(d.Path, path, StringComparison.OrdinalIgnoreCase));
        if (Settings.OpenInNewTab || alreadyHere) return await OpenPathAsync(path);
        if (!File.Exists(path) || !IsSupported(path)) return await OpenPathAsync(path);      // l'erreur habituelle s'affiche ici
        try
        {
            var psi = new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false };
            psi.ArgumentList.Add(path);
            if (page is > 0) { psi.ArgumentList.Add("-page"); psi.ArgumentList.Add(page.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)); }
            SizeInt32 size = AppWindow.Size;
            psi.ArgumentList.Add("-pos"); psi.ArgumentList.Add($"{AppWindow.Position.X + 40},{AppWindow.Position.Y + 40}");
            psi.ArgumentList.Add("-size"); psi.ArgumentList.Add($"{size.Width},{size.Height}");
            System.Diagnostics.Process.Start(psi);
        }
        catch (Exception ex) { ShowToast(L.T("Impossible d'ouvrir une nouvelle fenêtre : ") + ex.Message); }
        return null;
    }

    private async Task<DocumentTab?> OpenPathCoreAsync(string path, bool select, int? startPage, double? startZoom, PageArrangement? startView, bool? startContinuous)
    {
        // Deja ouvert : on revient simplement sur son onglet.
        foreach (object obj in Tabs.TabItems)
            if (obj is TabViewItem existing && existing.Tag is DocumentTab t && string.Equals(t.Path, path, StringComparison.OrdinalIgnoreCase))
            {
                if (select) Tabs.SelectedItem = existing;
                if (startPage is { } sp) { Tabs.SelectedItem = existing; _viewer.GoToPage(sp); }
                return t;
            }

        // Ouverture, avec demande de mot de passe si necessaire.
        PdfDocument? doc = null;
        string? password = null;
        while (doc == null)
        {
            ShowStatus(L.T("Ouverture…"));
            string? pw = password;
            (bool ok, PdfDocument? d, OpenStatus status, string error) = await Task.Run(() =>
            {
                bool r = PdfDocument.TryOpen(path, pw, out PdfDocument? dd, out OpenStatus st);
                return (r, dd, st, r ? "" : MuPdfNativeLastError());
            });
            if (ok) { doc = d; break; }

            if (status is OpenStatus.PasswordRequired or OpenStatus.WrongPassword)
            {
                password = await PromptPasswordAsync(IOPath.GetFileName(path), status == OpenStatus.WrongPassword);
                if (password == null) { ShowStatus(L.T("Prêt")); return null; }
                continue;
            }
            ShowStatus(L.T("Prêt"));
            await ShowMessageAsync(L.T("Impossible d'ouvrir le fichier"), string.IsNullOrEmpty(error) ? path : error);
            if (!File.Exists(path)) _data.Forget(path);       // fichier disparu : on l'oublie ; sinon (verrouille, reseau...) on garde epingle et position
            return null;
        }

        SizeD[] sizes;
        try { sizes = await Task.Run(doc!.GetAllPageSizes); }
        catch (Exception ex)
        {
            doc!.Dispose();                       // sinon le document reste ouvert (fichier verrouille) alors qu'aucun onglet ne l'affiche
            ShowStatus(L.T("Prêt"));
            await ShowMessageAsync(L.T("Impossible d'ouvrir le fichier"), ex.Message);
            return null;
        }
        ShowStatus(L.T("Prêt"));

        DocumentTab tab;
        try
        {
            tab = new DocumentTab(doc!, path, password);
            FileRecord? state = Settings.RememberState ? _data.Find(path) : null;
            if (startPage != null || startZoom != null || startView != null)
            {
                state ??= new FileRecord { Path = path };
                if (startPage is { } p) { state.Page = p; state.ScrollX = -1; state.ScrollY = -1; }
                if (startZoom is { } z) state.Zoom = z;
                if (startView is { } v) state.Layout = v;
                if (startContinuous is { } c) state.Continuous = c;
            }
            tab.ShowLinks = Settings.ShowLinks;
            tab.BuildLayout(sizes, new SizeD(Math.Max(300, PageScroll.ActualWidth), Math.Max(300, PageScroll.ActualHeight)), state, Settings);
        }
        catch (Exception ex)
        {
            doc!.Dispose();                       // document sans page exploitable (taille nulle...) : on ne laisse pas le fichier verrouille
            await ShowMessageAsync(L.T("Impossible d'ouvrir le fichier"), ex.Message);
            return null;
        }
        _data.MarkOpened(path);

        var item = new TabViewItem
        {
            Header = IOPath.GetFileName(path),
            Tag = tab,
            IconSource = new FontIconSource { Glyph = "\uE8A5", Foreground = new SolidColorBrush(Color.FromArgb(255, 196, 43, 28)) }
        };
        ToolTipService.SetToolTip(item, path);
        item.ContextFlyout = BuildTabMenu(item);

        // Ouvert depuis l'onglet "Nouvel onglet" : le document prend sa place (comme SumatraPDF).
        TabViewItem? homeTab = select && Tabs.SelectedItem is TabViewItem hs && hs.Tag is string ht && ht == HomeTag ? hs : null;
        LockTabDrag(item);
        Tabs.TabItems.Add(item);
        if (select) Tabs.SelectedItem = item;
        if (homeTab != null) Tabs.TabItems.Remove(homeTab);
        WatchFile(tab);
        // Vignette de la page d'accueil : jamais pour un document protege par mot de passe (sa premiere page serait ecrite en clair sur le disque).
        if (password == null) _ = ThumbnailStore.CreateAsync(tab.Doc, path);
        else ThumbnailStore.Delete(path);
        return tab;
    }

    private static string MuPdfNativeLastError() => L.T("Le fichier est illisible, endommagé ou d'un format non pris en charge.");

    // Glisser un onglet hors de la barre d'onglets :
    //   - depose sur une AUTRE fenetre Scandium : le document s'y ouvre dans un nouvel onglet ;
    //   - depose ailleurs (bureau, autre application) : nouvelle fenetre, placee la ou on a lache l'onglet ;
    //   - depose sur la zone de lecture de CETTE fenetre (vers l'interieur) : nouvelle fenetre aussi ; sur sa barre d'onglets : reordonner.
    // Dans les deux cas l'onglet est ensuite ferme ici. Page et zoom suivent (data.json / message).
    private bool _tearing;
    private IntPtr Hwnd => WindowNative.GetWindowHandle(this);

    // =========================================================================
    //  GLISSER UN ONGLET : gere entierement par l'application (aucun glisser-deposer Windows).
    //  Avantage : plus aucun texte "Deplacer" ni icone "interdit" pres du curseur, quelle que soit la langue.
    //   - dans la barre d'onglets : l'onglet suit la souris (reordonnancement)
    //   - lache en dehors de la barre (zone de lecture, bureau, autre fenetre) : nouvelle fenetre / fusion, comme l'Explorateur
    // =========================================================================
    private TabViewItem? _pdItem;
    private Windows.Foundation.Point _pdStart;
    private bool _pdActive, _reordering;
    private int _pdOrigIndex = -1;          // place de l'onglet au debut du glisser (pour Echap)

    private void HookTabDrag()
    {
        Tabs.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler(OnTabsPointerPressed), true);
        Tabs.AddHandler(UIElement.PointerMovedEvent, new PointerEventHandler(OnTabsPointerMoved), true);
        Tabs.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler(OnTabsPointerReleased), true);
        Tabs.AddHandler(UIElement.PointerCaptureLostEvent, new PointerEventHandler(OnTabsPointerCaptureLost), true);
        Tabs.AddHandler(UIElement.PointerCanceledEvent, new PointerEventHandler(OnTabsPointerCaptureLost), true);
        Tabs.AddHandler(UIElement.PointerExitedEvent, new PointerEventHandler((_, _) => { _lastTabPos = null; if (!_pdActive) SyncTabHighlight(null); }), true);
        Activated += (_, _) => DispatcherQueue.TryEnqueue(() => SyncTabHighlight(null));
        StartTabHighlightWatchdog();
    }

    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _hlWatch;
    private int _tipTick;
    private bool _windowActive = true;          // fenetre au premier plan : les veilles periodiques (onglets, infobulles) se reposent sinon

    /// <summary>
    /// Infobulles : style et ACRYLIQUE du systeme (aucune couleur personnalisee) ; on indique seulement le theme de la fenetre a chaque infobulle,
    /// pour qu'elle suive le theme choisi (clair / sombre) meme quand il differe de celui de Windows.
    /// </summary>
    private void SyncToolTipThemes()
    {
        try
        {
            ElementTheme theme = RootGrid.ActualTheme;
            // Rien a faire quand le theme de la fenetre est celui de l'application (cas normal) : les infobulles le suivent d'elles-memes.
            if ((theme == ElementTheme.Dark) == (Application.Current.RequestedTheme == ApplicationTheme.Dark)) return;
            foreach (DependencyObject root in new DependencyObject[] { TitleRow, Toolbar, MenuBarHost, SidePanel, HomePanel, SettingsHost, StatusBar })
                ApplyToolTipTheme(root, theme, 0);
        }
        catch (Exception) { }
    }

    private static void ApplyToolTipTheme(DependencyObject d, ElementTheme theme, int depth)
    {
        if (depth > 40) return;
        try
        {
            object? tip = ToolTipService.GetToolTip(d);
            if (tip is string text && text.Length > 0) ToolTipService.SetToolTip(d, new ToolTip { Content = text, RequestedTheme = theme });
            else if (tip is ToolTip tt && tt.RequestedTheme != theme) tt.RequestedTheme = theme;
            int n = VisualTreeHelper.GetChildrenCount(d);
            for (int i = 0; i < n; i++) ApplyToolTipTheme(VisualTreeHelper.GetChild(d, i), theme, depth + 1);
        }
        catch (Exception) { }
    }

    /// <summary>
    /// Filet de securite : cinq fois par seconde, l'etat visuel de chaque onglet est recale sur la realite (onglet selectionne + onglet
    /// reellement sous la souris). Le TabView laisse parfois un onglet "blanc" (selectionne / survole / enfonce) apres un clic, un
    /// glisser venu d'une autre fenetre, la fermeture d'un onglet... sans qu'aucun evenement ne nous previenne : ce filet corrige
    /// ces cas en moins de 200 ms, quel que soit le chemin qui y a mene.
    /// </summary>
    private void StartTabHighlightWatchdog()
    {
        try
        {
            _hlWatch = DispatcherQueue.CreateTimer();
            _hlWatch.Interval = TimeSpan.FromMilliseconds(300);
            _hlWatch.IsRepeating = true;
            _hlWatch.Tick += (_, _) =>
            {
                try
                {
                    if (!_windowActive) return;                              // fenetre en arriere-plan / reduite : rien a surveiller (le retour au premier plan resynchronise)
                    if (Tabs.TabItems.Count > 0 && Tabs.IsLoaded) SyncTabHighlight(_lastTabPos);
                    if (++_tipTick % 10 == 0) SyncToolTipThemes();           // toutes les 3 s
                }
                catch (Exception) { }
            };
            _hlWatch.Start();
        }
        catch (Exception) { }
    }

    // =========================================================================
    //  MISE EN EVIDENCE DES ONGLETS : un seul onglet est "actif", un seul peut etre "survole".
    //  Le TabView laisse parfois un onglet bloque dans l'etat "survole/enfonce" (apres un clic rapide, un changement d'onglet,
    //  une fenetre qui perd le focus...). On recalcule donc l'etat visuel de chaque onglet d'apres la position reelle de la souris.
    // =========================================================================
    private int _hoverIdx = -2;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _hlTimer;
    private Windows.Foundation.Point? _lastTabPos;       // derniere position connue de la souris dans la barre (null : hors de la barre)

    /// <summary>Remet les onglets dans leur bon etat visuel tout de suite, puis encore apres la mise en page (le TabView
    /// applique parfois ses propres etats avec retard : sans cela deux onglets restent en evidence).</summary>
    private void ScheduleTabHighlightSync()
    {
        SyncTabHighlight(_lastTabPos);
        try
        {
            _hlTimer ??= DispatcherQueue.CreateTimer();
            _hlTimer.Stop();
            _hlTimer.Interval = TimeSpan.FromMilliseconds(120);
            _hlTimer.IsRepeating = false;
            _hlTimer.Tick -= OnHlTimerTick;
            _hlTimer.Tick += OnHlTimerTick;
            _hlTimer.Start();
        }
        catch (Exception) { }
    }
    private void OnHlTimerTick(Microsoft.UI.Dispatching.DispatcherQueueTimer t, object a) { t.Stop(); SyncTabHighlight(_lastTabPos); }

    private void SyncTabHighlight(Windows.Foundation.Point? pos, bool force = true)
    {
        try
        {
            int count = Tabs.TabItems.Count, hit = -1;
            if (pos is { } p)
            {
                for (int i = 0; i < count; i++)
                {
                    if (Tabs.ContainerFromIndex(i) is not FrameworkElement c || c.ActualWidth <= 0) continue;
                    var tl = c.TransformToVisual(Tabs).TransformPoint(new Windows.Foundation.Point(0, 0));
                    if (p.X >= tl.X && p.X < tl.X + c.ActualWidth && p.Y >= tl.Y && p.Y < tl.Y + c.ActualHeight) { hit = i; break; }
                }
            }
            if (!force && hit == _hoverIdx) return;
            _hoverIdx = hit;
            // Etat impose a CHAQUE onglet (le TabView en laisse parfois deux en evidence) : un seul "selectionne" (celui du TabView),
            // et au plus un "survole" (celui qui est reellement sous la souris, pas pendant un glisser).
            for (int i = 0; i < count; i++)
            {
                if (Tabs.TabItems[i] is not TabViewItem t) continue;
                bool selected = ReferenceEquals(t, Tabs.SelectedItem), hover = i == hit && !_pdActive;
                VisualStateManager.GoToState(t, selected ? (hover ? "PointerOverSelected" : "Selected") : (hover ? "PointerOver" : "Normal"), false);
                // Cause reelle du "deuxieme onglet blanc" (vue dans tabs.log) : apres un glisser, le groupe d'etats "glisser-deposer"
                // reste sur DragDropVisualVisible (fond blanc + bordure) alors que l'onglet n'est pas selectionne. Nous gerons le glisser nous-memes : jamais visible.
                VisualStateManager.GoToState(t, "DragDropVisualNotVisible", false);
            }
        }
        catch (Exception) { }
    }

    private void OnTabsPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        try
        {
            _pdItem = null; _pdActive = false;
            DisableNativeTabDrag();          // a chaque appui : plus aucun glisser-deposer "classique" du TabView (son image d'onglet s'ajouterait a la notre)
            var pt = e.GetCurrentPoint(Tabs);
            if (!pt.Properties.IsLeftButtonPressed) return;
            DependencyObject? d = e.OriginalSource as DependencyObject;
            while (d != null && d is not TabViewItem)
            {
                if (d is Microsoft.UI.Xaml.Controls.Primitives.ButtonBase) return;     // bouton de fermeture : pas un glisser
                d = VisualTreeHelper.GetParent(d);
            }
            if (d is TabViewItem item && Tabs.TabItems.Contains(item)) { _pdItem = item; _pdStart = pt.Position; }
        }
        catch (Exception) { _pdItem = null; }
    }

    private void OnTabsPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        try { _lastTabPos = e.GetCurrentPoint(Tabs).Position; } catch (Exception) { }
        if (!_pdActive) { try { SyncTabHighlight(e.GetCurrentPoint(Tabs).Position, force: false); } catch (Exception) { } }
        if (_pdItem == null) return;
        try
        {
            var pt = e.GetCurrentPoint(Tabs);
            if (!pt.Properties.IsLeftButtonPressed) { EndTabPointerDrag(false); return; }
            if (!_pdActive)
            {
                if (Math.Abs(pt.Position.X - _pdStart.X) < 8 && Math.Abs(pt.Position.Y - _pdStart.Y) < 8) return;
                _pdActive = true;
                if (!ReferenceEquals(Tabs.SelectedItem, _pdItem)) Tabs.SelectedItem = _pdItem;    // un seul onglet en evidence : celui que l'on glisse
                _pdItem.CanDrag = false;
                _pdOrigIndex = Tabs.TabItems.IndexOf(_pdItem);
                Tabs.CapturePointer(e.Pointer);          // on suit la souris meme hors de la fenetre
                _ghostReady = false; _ghostPx = null;
                if (_pdItem.Tag is DocumentTab) _ = BeginTabGhostAsync(_pdItem);         // (Accueil / Parametres : pas d'image, ils ne sortent pas) copie d'image de l'onglet (icone, titre, croix) : il "vole" sous le curseur hors de la barre
            }

            // Comme l'Explorateur : dans la barre d'onglets l'onglet se deplace en direct ; hors de la barre il la quitte
            // (les autres se resserrent) et son image suit le curseur.
            // Accueil et Parametres ne peuvent pas quitter la barre : ils restent visibles, sans image qui suit le curseur, et ne se reordonnent que dans la barre.
            bool detachable = _pdItem.Tag is DocumentTab;
            bool onStrip = !detachable || WindowInterop.IsOnTabStrip(Hwnd);
            _pdItem.Visibility = onStrip || Tabs.TabItems.Count <= 1 ? Visibility.Visible : Visibility.Collapsed;
            UpdateGhost(outside: !onStrip);
            if (onStrip) ReorderTabTo(_pdItem, pt.Position.X);
        }
        catch (Exception) { EndTabPointerDrag(false); }
    }

    private int _ghostToken;
    private byte[]? _ghostPx;
    private int _ghostPw, _ghostPh;
    private bool _ghostReady;

    /// <summary>Prepare l'image de l'onglet (RenderTargetBitmap). Elle n'est affichee que lorsque le curseur est hors de la barre d'onglets.</summary>
    private async Task BeginTabGhostAsync(TabViewItem item)
    {
        int token = ++_ghostToken;
        try
        {
            var rtb = new RenderTargetBitmap();
            await rtb.RenderAsync(item);
            if (token != _ghostToken || !_pdActive) return;
            Windows.Storage.Streams.IBuffer buf = await rtb.GetPixelsAsync();
            if (token != _ghostToken || !_pdActive) return;
            _ghostPx = buf.ToArray(); _ghostPw = rtb.PixelWidth; _ghostPh = rtb.PixelHeight;
            // L'onglet est (semi-)transparent sur le Mica : on le pose sur un fond uni du theme, sinon l'image qui suit le curseur est quasi invisible.
            bool darkTheme = _themeKey == "Dark";
            int br = darkTheme ? 0x2C : 0xF9, bgc = darkTheme ? 0x2C : 0xF9, bb = darkTheme ? 0x2C : 0xF9;
            byte[] px = _ghostPx;
            for (int i = 0; i + 3 < px.Length; i += 4)
            {
                int inv = 255 - px[i + 3];                      // pixels pre-multiplies (BGRA) : sortie = source + (1 - alpha) * fond
                px[i] = (byte)Math.Min(255, px[i] + bb * inv / 255);
                px[i + 1] = (byte)Math.Min(255, px[i + 1] + bgc * inv / 255);
                px[i + 2] = (byte)Math.Min(255, px[i + 2] + br * inv / 255);
                px[i + 3] = 255;
            }
        }
        catch (Exception) { _ghostPx = null; }
        if (token != _ghostToken || !_pdActive) return;
        _ghostReady = true;
        UpdateGhost(outside: !WindowInterop.IsOnTabStrip(Hwnd));
    }

    private void UpdateGhost(bool outside)
    {
        if (!outside) { if (WindowInterop.GhostVisible) WindowInterop.HideTabGhost(); return; }
        if (WindowInterop.GhostVisible) { WindowInterop.MoveTabGhost(); return; }
        if (!_ghostReady) return;
        if (_ghostPx != null) WindowInterop.ShowBitmapGhost(_ghostPx, _ghostPw, _ghostPh);
    }

    private void ReorderTabTo(TabViewItem item, double x)
    {
        int count = Tabs.TabItems.Count, from = Tabs.TabItems.IndexOf(item);
        if (count < 2 || from < 0) return;
        int target = -1;
        for (int i = 0; i < count; i++)
        {
            if (Tabs.ContainerFromIndex(i) is not FrameworkElement c || c.ActualWidth <= 0) continue;
            double left = c.TransformToVisual(Tabs).TransformPoint(new Windows.Foundation.Point(0, 0)).X;
            if (x >= left && x < left + c.ActualWidth) { target = i; break; }
        }
        if (target < 0 || target == from) return;

        object? before = Tabs.SelectedItem;
        _reordering = true;
        try
        {
            Tabs.TabItems.RemoveAt(from);
            Tabs.TabItems.Insert(target, item);
            Tabs.SelectedItem = item;
            Tabs.UpdateLayout();                          // positions a jour avant le prochain mouvement
        }
        finally { _reordering = false; }
        if (!ReferenceEquals(before, Tabs.SelectedItem)) { ShowCurrentTab(); SyncSettingsHost(); }
        ScheduleTabHighlightSync();          // le voisin qui a ete selectionne un instant ne doit pas rester en evidence
    }

    private async void OnTabsPointerReleased(object sender, PointerRoutedEventArgs e)
    {
        TabViewItem? item = _pdItem;
        bool active = _pdActive;
        EndTabPointerDrag(true, keepHidden: true);           // l'image disparait avant de chercher la fenetre sous le curseur
        // Sur NOTRE barre d'onglets = simple reordonnancement. Si la barre d'une autre fenetre la recouvre, ce n'est plus la notre.
        bool onOwnStrip = WindowInterop.IsOnTabStrip(Hwnd) && WindowInterop.WhatIsUnderCursor(Hwnd, out _) == WindowInterop.DropTarget.OwnWindow;
        bool outside = active && item?.Tag is DocumentTab && !onOwnStrip;      // seuls les onglets de document sortent de la barre
        if (!outside && item != null) item.Visibility = Visibility.Visible;        // lache hors de la barre : l'onglet reste cache le temps de la decision
        if (item == null || !active) return;
        try
        {
            if (outside) await DetachTabAsync(item, fromDrag: true);
        }
        catch (Exception ex) { ShowToast(L.T("Erreur : ") + ex.Message); }
        finally
        {
            // Rien n'a ete deplace (annule, rien a faire...) : l'onglet reprend sa place dans la barre.
            if (outside && Tabs.TabItems.Contains(item)) item.Visibility = Visibility.Visible;
            ResetTabVisualStates();
        }
    }

    /// <summary>Echap pendant le glisser d'un onglet : on abandonne sans rien deplacer. Renvoie vrai s'il y avait un glisser.</summary>
    private bool CancelTabPointerDrag()
    {
        if (!_pdActive) return false;
        EndTabPointerDrag(false);
        return true;
    }

    private void OnTabsPointerCaptureLost(object sender, PointerRoutedEventArgs e)
    {
        if (_pdActive && _pdItem != null) EndTabPointerDrag(false);
    }

    /// <summary>
    /// Pendant le glisser, la souris est captee par la barre d'onglets : l'onglet saisi ne recoit jamais "bouton relache" ni "souris partie"
    /// et resterait dans l'etat visuel "survole / enfonce" (donc en evidence) en plus de l'onglet selectionne. On remet chaque onglet dans son etat normal.
    /// </summary>
    private void ResetTabVisualStates()
    {
        void Reset()
        {
            try
            {
                foreach (TabViewItem t in Tabs.TabItems.OfType<TabViewItem>())
                    VisualStateManager.GoToState(t, ReferenceEquals(t, Tabs.SelectedItem) ? "Selected" : "Normal", false);
            }
            catch (Exception) { }
        }
        Reset();
        DispatcherQueue.TryEnqueue(Reset);              // et encore apres la mise en page, au cas ou un etat serait remis par le controle
    }

    private void EndTabPointerDrag(bool released, bool keepHidden = false)
    {
        TabViewItem? item = _pdItem;
        bool wasActive = _pdActive;
        _pdItem = null; _pdActive = false;
        _ghostToken++;
        WindowInterop.HideTabGhost();                    // avant de chercher la fenetre sous le curseur
        try { if (item != null) { item.Opacity = 1.0; if (!keepHidden) item.Visibility = Visibility.Visible; } Tabs.ReleasePointerCaptures(); } catch (Exception) { }
        // Glisser annule (Echap, perte de la souris) : l'onglet reprend la place qu'il avait avant le glisser.
        if (!released && wasActive && item != null && _pdOrigIndex >= 0)
        {
            int from = Tabs.TabItems.IndexOf(item), to = Math.Min(_pdOrigIndex, Tabs.TabItems.Count - 1);
            if (from >= 0 && to >= 0 && from != to)
            {
                _reordering = true;
                try { Tabs.TabItems.RemoveAt(from); Tabs.TabItems.Insert(to, item); Tabs.SelectedItem = item; }
                catch (Exception) { }
                finally { _reordering = false; }
            }
        }
        _pdOrigIndex = -1;
        if (wasActive) ResetTabVisualStates();
    }

    private async Task DetachTabAsync(TabViewItem item, bool fromDrag)
    {
        if (_tearing) return;
        _tearing = true;
        try
        {
            if (item.Tag is not DocumentTab tab) return;     // l'onglet d'accueil ne se detache pas

            // Ou a-t-on lache l'onglet ? A noter tout de suite : le curseur bouge pendant les questions eventuelles.
            (int cx, int cy) = WindowInterop.CursorPosition();
            IntPtr other = IntPtr.Zero;
            if (fromDrag && WindowInterop.WhatIsUnderCursor(Hwnd, out other) == WindowInterop.DropTarget.OwnWindow)
            {
                // Lache sur notre barre d'onglets : simple reordonnancement. Lache vers l'interieur (zone de lecture) : nouvelle fenetre,
                // sauf s'il n'y a qu'un seul onglet (ce serait la meme fenetre).
                if (WindowInterop.IsOnTabStrip(Hwnd) || Tabs.TabItems.Count <= 1) return;
            }

            // Dernier document de cette fenetre : le sortir sur le bureau ne ferait que recreer la meme fenetre (rien a faire) ;
            // le deposer sur une autre fenetre Scandium le deplace, et cette fenetre-ci se ferme (comme l'Explorateur).
            bool onlyDocument = Tabs.TabItems.OfType<TabViewItem>().Count(t => t.Tag is DocumentTab) == 1;
            if (fromDrag && onlyDocument && (other == IntPtr.Zero || !WindowInterop.IsOnTabStrip(other))) return;

            if (_busy) { ShowToast(L.T("Impression en cours : attendez la fin pour détacher l'onglet.")); return; }
            if (!File.Exists(tab.Path)) { ShowToast(L.T("Fichier introuvable.")); return; }
            if (!await ConfirmCloseTabAsync(tab)) return;         // annotations non enregistrees : enregistrer / ignorer / annuler
            if (Tabs.TabItems.OfType<TabViewItem>().All(t => t != item)) return;   // ferme entre-temps
            SaveStateOf(tab);
            _data.Save();

            if (other != IntPtr.Zero && !WindowInterop.IsOnTabStrip(other)) other = IntPtr.Zero;   // comme l'Explorateur : on fusionne en lachant sur la barre d'onglets, sinon nouvelle fenetre

            if (other != IntPtr.Zero)
            {
                // Une autre fenetre Scandium : on lui envoie le fichier. Si elle ne repond pas, l'onglet reste ici.
                if (!WindowInterop.SendOpenRequest(other, Hwnd, tab.Path))
                {
                    ShowToast(L.T("Impossible d'ouvrir une nouvelle fenêtre : ") + L.T("Erreur inconnue"));
                    return;
                }
            }
            else
            {
                var psi = new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false };
                psi.ArgumentList.Add(tab.Path);
                SizeInt32 size = AppWindow.Size;
                PointInt32 at = fromDrag
                    ? new PointInt32(cx - 160, cy - 22)                                           // le curseur reste sur la barre d'onglets
                    : new PointInt32(AppWindow.Position.X + 40, AppWindow.Position.Y + 40);        // en cascade
                psi.ArgumentList.Add("-pos"); psi.ArgumentList.Add($"{at.X},{at.Y}");
                psi.ArgumentList.Add("-size"); psi.ArgumentList.Add($"{size.Width},{size.Height}");
                System.Diagnostics.Process.Start(psi);
            }

            await CloseTabAsync(item, skipSavePrompt: true);
            if (_closedFiles.Count > 0 && _closedFiles.Peek() == tab.Path) _closedFiles.Pop();   // il est ouvert ailleurs : pas de "rouvrir"
            // Plus aucun document ici apres un deplacement vers une autre fenetre : cette fenetre n'a plus de raison d'etre ouverte.
            if (fromDrag && other != IntPtr.Zero && !Tabs.TabItems.OfType<TabViewItem>().Any(t => t.Tag is DocumentTab)) Close();
        }
        catch (Exception ex) { ShowToast(L.T("Impossible d'ouvrir une nouvelle fenêtre : ") + ex.Message); }
        finally { _tearing = false; }
    }

    // Une autre fenetre Scandium nous envoie un onglet (voir WindowInterop) : on l'ouvre avec sa page et son zoom.
    private void OnExternalOpenRequest(string path)
    {
        DispatcherQueue.TryEnqueue(async () =>
        {
            try
            {
                if (!IOPath.IsPathRooted(path) || !IsSupported(path) || !File.Exists(path)) return;     // seulement un vrai document pris en charge
                ImportReadingState(path);
                await OpenPathAsync(path);
                Activate();
                WindowInterop.BringToFront(Hwnd);
            }
            catch (Exception ex) { ShowToast(L.T("Erreur : ") + ex.Message); }
        });
    }

    /// <summary>Reprend, depuis le disque, la page/zoom que l'autre fenetre vient d'enregistrer pour ce fichier.</summary>
    private void ImportReadingState(string path)
    {
        try
        {
            AppData disk = AppData.Load(IOPath.GetDirectoryName(_data.FilePath));
            FileRecord? src = disk.Files.FirstOrDefault(f => string.Equals(f.Path, path, StringComparison.OrdinalIgnoreCase));
            if (src == null) return;
            FileRecord dst = _data.GetOrCreate(path);
            dst.Page = src.Page; dst.ScrollX = src.ScrollX; dst.ScrollY = src.ScrollY; dst.Zoom = src.Zoom;
            dst.Rotation = src.Rotation; dst.Layout = src.Layout; dst.Continuous = src.Continuous; dst.R2L = src.R2L;
        }
        catch (Exception) { }
    }

    /// <summary>Position/taille demandees par la ligne de commande (-pos, -size) : fenetre detachee, gardee dans l'ecran.</summary>
    private void ApplyStartupPlacement(StartupOptions opts)
    {
        try
        {
            if (opts.WindowSize is { } sz) AppWindow.Resize(new SizeInt32(sz.W, sz.H));
            if (opts.WindowPos is { } pos)
            {
                DisplayArea area = DisplayArea.GetFromPoint(new PointInt32(pos.X + 100, pos.Y + 20), DisplayAreaFallback.Nearest);
                RectInt32 wa = area.WorkArea;
                SizeInt32 size = AppWindow.Size;
                int x = Math.Clamp(pos.X, wa.X - size.Width + 120, wa.X + wa.Width - 120);     // au moins 120 px visibles
                int y = Math.Clamp(pos.Y, wa.Y, wa.Y + wa.Height - 80);
                AppWindow.Move(new PointInt32(x, y));
            }
        }
        catch (Exception) { }
    }

    private async void OnTabCloseRequested(TabView sender, TabViewTabCloseRequestedEventArgs args) => await CloseTabAsync(args.Tab);

    private async Task CloseTabAsync(TabViewItem item, bool skipSavePrompt = false)
    {
        if (item.Tag is string hTag && hTag == HomeTag && Tabs.TabItems.Count <= 1) return;      // l'accueil seul ne se ferme pas
        if (_busy && item.Tag is DocumentTab) { ShowToast(L.T("Impression en cours : attendez la fin pour fermer l'onglet.")); return; }
        if (item.Tag is DocumentTab tab)
        {
            if (!skipSavePrompt && !await ConfirmCloseTabAsync(tab)) return;     // annotations non enregistrees : l'utilisateur peut annuler
            if (!Tabs.TabItems.Contains(item)) return;                           // deja ferme pendant la question
            SaveStateOf(tab);
            _data.Save();
            _closedFiles.Push(tab.Path);
            UnwatchFile(tab);
            Tabs.TabItems.Remove(item);
            tab.Dispose();
        }
        else
        {
            Tabs.TabItems.Remove(item);                        // onglet "Nouvel onglet" ou "Paramètres"
            if (item.Tag is string st && st == SettingsTag) OnSettingsTabClosed();
        }
        bool closedHome = item.Tag is string ht && ht == HomeTag;
        if (Tabs.TabItems.Count == 0 && !closedHome) EnsureHomeTab();     // dernier document ferme : retour a l'accueil
        if (Tabs.TabItems.Count == 0) ShowCurrentTab();
        RequestTrim();
    }

    private void OnTabSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_reordering) return;       // reordonnancement par glisser : le lecteur reste sur le meme onglet
        ScheduleTabHighlightSync();      // un seul onglet en evidence, meme si le controle garde un ancien etat
        ShowCurrentTab();
        SyncSettingsHost();            // l'onglet "Paramètres" affiche la page des réglages par-dessus la zone de lecture
    }

    private void ShowCurrentTab()
    {
        DocumentTab? tab = CurrentTab;
        _viewer.Colors = Settings.Colors;
        _viewer.Attach(tab);

        if (tab == null)
        {
            ClearOutline();
            ThumbList.ItemsSource = null;
            SetSearchBoxText("");
            Title = "Scandium";
            RefreshHome();
        }
        else
        {
            Title = $"{(tab.AnnotsDirty ? "● " : "")}{IOPath.GetFileName(tab.Path)} – Scandium";
            if (tab.Outline == null)
            {
                try { tab.Outline = tab.Doc.GetOutline(); }
                catch (Exception) { tab.Outline = Array.Empty<OutlineEntry>(); }
            }
            BuildOutlineTree(tab);
            _ = RepairOutlinePagesAsync(tab);

            if (tab.Thumbs == null)
            {
                var list = new ObservableCollection<ThumbItem>();
                for (int i = 0; i < tab.Doc.PageCount; i++) list.Add(new ThumbItem(i));
                tab.Thumbs = list;
            }
            ThumbList.ItemsSource = tab.Thumbs;
            SetSearchBoxText(tab.SearchText ?? "");
            _matchCase = tab.MatchCase;
            MatchCaseToggle.IsChecked = _matchCase;
        }

        RefreshFavoritesTree();
        PageScroll.Visibility = tab == null ? Visibility.Collapsed : Visibility.Visible;
        HomePanel.Visibility = tab == null ? Visibility.Visible : Visibility.Collapsed;
        // Accueil : le fond Mica de la fenêtre reste visible ; document ouvert : fond uni pour la lecture.
        ViewerCard.Background = tab == null
            ? new SolidColorBrush(Color.FromArgb(0, 0, 0, 0))
            : ViewerCardBrush();
        UpdateUi();
    }

    // ---- menu des onglets -----------------------------------------------------------
    private MenuFlyout BuildTabMenu(TabViewItem item)
    {
        var menu = new MenuFlyout();
        MenuFlyoutItem Add(string text, Action action)
        {
            var mi = new MenuFlyoutItem { Text = text };
            mi.Click += (_, _) => action();
            menu.Items.Add(mi);
            return mi;
        }
        Add(L.T("Fermer"), () => _ = CloseTabAsync(item));
        Add(L.T("Fermer les autres onglets"), () => _ = CloseTabsAsync(t => !ReferenceEquals(t, item)));
        Add(L.T("Fermer les onglets à droite"), () => { int i = Tabs.TabItems.IndexOf(item); _ = CloseTabsAsync(t => Tabs.TabItems.IndexOf(t) > i); });
        Add(L.T("Fermer les onglets à gauche"), () => { int i = Tabs.TabItems.IndexOf(item); _ = CloseTabsAsync(t => Tabs.TabItems.IndexOf(t) < i); });
        menu.Items.Add(new MenuFlyoutSeparator());
        Add(L.T("Ouvrir dans une nouvelle fenêtre"), () => _ = DetachTabAsync(item, fromDrag: false));
        Add(L.T("Copier le chemin du fichier"), () => CopyText(((DocumentTab)item.Tag).Path));
        Add(L.T("Afficher dans l'Explorateur"), () => ShowInExplorer(((DocumentTab)item.Tag).Path));
        return menu;
    }

    private async Task CloseTabsAsync(Func<object, bool> predicate)
    {
        foreach (object o in Tabs.TabItems.Where(predicate).ToList())
            if (o is TabViewItem ti) await CloseTabAsync(ti);
    }

    // ---- glisser-deposer -----------------------------------------------------------
    private void OnRootDragOver(object sender, DragEventArgs e)
    {
        if (e.DataView.Contains(StandardDataFormats.StorageItems))
        {
            e.AcceptedOperation = DataPackageOperation.Copy;
            e.DragUIOverride.Caption = L.T("Ouvrir");
        }
    }

    private async void OnRootDrop(object sender, DragEventArgs e)
    {
        if (!e.DataView.Contains(StandardDataFormats.StorageItems)) return;
        var deferral = e.GetDeferral();
        try
        {
            IReadOnlyList<IStorageItem> items = await e.DataView.GetStorageItemsAsync();
            bool any = false;
            foreach (IStorageItem item in items)
                if (item is StorageFile f && IsSupported(f.Path)) { any = true; await OpenUserFileAsync(f.Path); }
            if (!any && items.Count > 0) ShowToast(L.T("Le fichier est illisible, endommagé ou d'un format non pris en charge."));
        }
        finally { deferral.Complete(); }
    }

    // ---- rechargement automatique quand le fichier change -----------------------------
    private void WatchFile(DocumentTab tab)
    {
        try
        {
            var w = new FileSystemWatcher(IOPath.GetDirectoryName(tab.Path)!, IOPath.GetFileName(tab.Path))
            {
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName | NotifyFilters.CreationTime,
                EnableRaisingEvents = true
            };
            // Beaucoup de logiciels (LaTeX, exports...) enregistrent dans un fichier temporaire puis le renomment : il faut aussi ecouter Created / Renamed.
            FileSystemEventHandler changed = (_, _) => DispatcherQueue.TryEnqueue(() => { _reloadRetries.Remove(tab); _reloadPending.Add(tab); _reloadTimer.Stop(); _reloadTimer.Start(); });
            w.Changed += changed; w.Created += changed;
            w.Renamed += (_, _) => changed(null!, null!);
            _watchers[tab] = w;
        }
        catch (Exception swallowed) { /* dossier reseau, droits... : pas de rechargement automatique */ Diag.Note("MainWindow.xaml:1242", swallowed); }
    }

    private readonly Dictionary<DocumentTab, int> _reloadRetries = new();

    private void UnwatchFile(DocumentTab tab)
    {
        _reloadRetries.Remove(tab);
        if (_watchers.Remove(tab, out FileSystemWatcher? w)) w.Dispose();
        _reloadPending.Remove(tab);
    }

    private async void ReloadPendingDocuments()
    {
        if (_busy) { _reloadTimer.Start(); return; }      // impression en cours : on recharge juste apres
        try
        {
            foreach (DocumentTab tab in _reloadPending.ToList())
            {
                _reloadPending.Remove(tab);
                if (Tabs.TabItems.OfType<TabViewItem>().All(t => t.Tag != tab)) continue;
                if (tab.AnnotsDirty || DateTime.UtcNow < tab.IgnoreChangesUntilUtc) continue;     // nos propres modifications : pas de rechargement
                if (!_reloading.Add(tab)) { _reloadPending.Add(tab); _reloadTimer.Start(); continue; }   // deja en cours : on y revient apres
                try { await ReloadAsync(tab, silent: true); }
                finally { _reloading.Remove(tab); }
            }
        }
        catch (Exception ex) { CrashLog.Write(L.T("Erreur rechargement (ignorée)"), ex); }
    }

    private async Task ReloadAsync(DocumentTab tab, bool silent)
    {
        PdfDocument? doc = null;
        bool handedOver = false;
        try
        {
            bool ok;
            (ok, doc, _) = await Task.Run(() =>
            {
                bool r = PdfDocument.TryOpen(tab.Path, tab.Password, out PdfDocument? d, out OpenStatus st);
                return (r, d, st);
            });
            if (!ok || doc == null)
            {
                if (!silent) ShowToast(L.T("Impossible de recharger le document"));
                // Fichier encore en cours d'ecriture (verrouille ou tronque) : le dernier evenement du systeme peut deja etre passe,
                // donc on reessaie quelques fois au lieu d'attendre un changement qui peut ne jamais venir.
                _reloadRetries.TryGetValue(tab, out int tries);
                if (silent && tries < 6) { _reloadRetries[tab] = tries + 1; _reloadPending.Add(tab); _reloadTimer.Start(); }
                return;
            }
            SizeD[] sizes = await Task.Run(doc.GetAllPageSizes);
            if (Tabs.TabItems.OfType<TabViewItem>().All(t => t.Tag != tab)) { doc.Dispose(); return; }     // onglet ferme pendant le chargement
            _reloadRetries.Remove(tab);
            tab.ReplaceDocument(doc, sizes, new SizeD(Math.Max(300, PageScroll.ActualWidth), Math.Max(300, PageScroll.ActualHeight)));
            handedOver = true;
            if (CurrentTab == tab) ShowCurrentTab();
            ShowToast(silent ? L.T("Document modifié : rechargé automatiquement") : L.T("Document rechargé"));
        }
        catch (Exception ex)
        {
            if (!handedOver) { try { doc?.Dispose(); } catch (Exception swallowed) { Diag.Note("MainWindow.xaml:1303", swallowed); } }     // fichier lu a moitie : ne pas laisser un document ouvert et verrouille
            if (!silent) ShowToast(L.T("Rechargement impossible : ") + ex.Message);
        }
    }

    // =========================================================================
    //  ETAT : enregistrement de la position de lecture
    // =========================================================================
    private void SaveStateOf(DocumentTab tab)
    {
        tab.SaveStateTo(_data.GetOrCreate(tab.Path));
    }

    private void SaveCurrentState()
    {
        DocumentTab? tab = CurrentTab;
        if (tab != null) SaveStateOf(tab);
    }

    /// <summary>Nombre d'AUTRES fenetres Scandium (processus) ouvertes.</summary>
    private static int OtherWindowCount()
    {
        try
        {
            using var me = System.Diagnostics.Process.GetCurrentProcess();
            var all = System.Diagnostics.Process.GetProcessesByName(me.ProcessName);
            int n = all.Count(p => p.Id != me.Id);
            foreach (var p in all) p.Dispose();
            return n;
        }
        catch (Exception) { return 0; }
    }

    private void OnWindowClosed(object sender, WindowEventArgs args)
    {
        try { _hlWatch?.Stop(); _hlTimer?.Stop(); } catch (Exception swallowed) { Diag.Note("MainWindow.xaml:1338", swallowed); }
        WindowInterop.HideTabGhost();
        WindowInterop.StopListening();
        List<string> session = Tabs.TabItems.OfType<TabViewItem>().Where(t => t.Tag is DocumentTab).Select(t => ((DocumentTab)t.Tag).Path).ToList();
        try
        {
            // Plusieurs fenetres : une fenetre qui se ferme met ses onglets "en attente" ; la DERNIERE fenetre fermee
            // reunit le tout. Ainsi un onglet ferme volontairement ne revient pas a chaque demarrage.
            List<string> pending = File.Exists(_data.FilePath) ? AppData.Load(IOPath.GetDirectoryName(_data.FilePath)).Settings.SessionPending : new List<string>();
            if (OtherWindowCount() > 0)
            {
                foreach (string p in session) if (!pending.Contains(p, StringComparer.OrdinalIgnoreCase)) pending.Add(p);
                Settings.SessionPending = pending;
                session = Settings.Session;          // la liste de session ne change pas tant qu'il reste des fenetres
            }
            else
            {
                foreach (string p in pending) if (!session.Contains(p, StringComparer.OrdinalIgnoreCase)) session.Add(p);
                Settings.SessionPending = new List<string>();
            }
        }
        catch (Exception swallowed) { Diag.Note("MainWindow.xaml:1359", swallowed); }
        Settings.Session = session;
        foreach (TabViewItem item in Tabs.TabItems.OfType<TabViewItem>())
            if (item.Tag is DocumentTab tab) { SaveStateOf(tab); UnwatchFile(tab); tab.Dispose(); }
        _data.Save();

        // Redemarrage demande (changement de langue) : on relance Scandium avec les memes documents.
        if (_restartWith != null)
        {
            try
            {
                var psi = new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false };
                foreach (string f in _restartWith) psi.ArgumentList.Add(f);
                System.Diagnostics.Process.Start(psi);
            }
            catch (Exception swallowed) { Diag.Note("MainWindow.xaml:1374", swallowed); }
        }
    }

    // =========================================================================
    //  SOMMAIRE
    // =========================================================================
    // Le sommaire est une ListView que l'on remplit nous-mêmes (une ligne par entrée visible : retrait, flèche, titre qui passe à la ligne).
    // Un TreeView n'affichait pas correctement les titres et ne réagissait pas au clic ; ici tout est contrôlé par le code.
    private sealed class OutlineRow
    {
        public OutlineEntry Entry = null!;
        public int Depth;
        public OutlineRow? Parent;
        public bool HasChildren, Expanded;
        public Grid? View;                 // élément affiché (null tant que la ligne est masquée)
    }

    private readonly List<OutlineRow> _outlineRows = new();
    private readonly Dictionary<OutlineEntry, OutlineRow> _outlineByEntry = new();
    private OutlineRow? _lastOutlineGo;
    private DateTime _lastOutlineGoAt;
    private DateTime _chevronAt;           // dernier clic sur une flèche (ne doit pas aussi naviguer)
    private DateTime _outlineKeepUntil;    // SumatraPDF « tocKeepSelection » : juste après un clic, la sélection reste sur l'entrée cliquée

    /// <summary>
    /// Complète le sommaire (comme SumatraPDF, qui va à la page ET à la position de la destination) : le moteur PDF livré ne donne que la page,
    /// et renvoie parfois la page 0 pour toutes les entrées. En arrière-plan, on cherche le titre de chaque entrée dans le texte :
    /// - si aucune entrée n'a de page > 0 (destinations non résolues), la page est retrouvée ainsi (entrées dans l'ordre du document) ;
    /// - la position verticale du titre sur sa page devient la destination (deux entrées d'une même page mènent à deux endroits).
    /// </summary>
    private async Task RepairOutlinePagesAsync(DocumentTab tab)
    {
        IReadOnlyList<OutlineEntry>? entries = tab.Outline;
        if (tab.OutlineChecked || entries == null || entries.Count == 0) return;
        tab.OutlineChecked = true;
        bool findPages = entries.Count >= 2 && !entries.Any(e => e.Page > 0);
        PdfDocument doc = tab.Doc;
        try
        {
            List<OutlineEntry> result = await Task.Run(() =>
            {
                var res = new List<OutlineEntry>(entries.Count);
                int from = 0, pages = doc.PageCount, done = 0;
                foreach (OutlineEntry e in entries)
                {
                    if (done++ >= 600) { res.Add(e); continue; }                 // sommaires énormes : on s'arrête là (la page seule suffit)
                    string title = string.Join(" ", e.Title.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
                    var needles = new List<string>();
                    if (title.Length >= 3) { needles.Add(title); if (title.Length > 40) needles.Add(title[..40]); if (title.Length > 20) needles.Add(title[..20]); }

                    int page = e.Page;
                    double y = -1;
                    foreach (string needle in needles)
                    {
                        int first = findPages ? from : Math.Max(0, e.Page), last = findPages ? pages : Math.Min(pages, e.Page + 1);
                        if (!findPages && e.Page < 0) break;
                        for (int p = first; p < last; p++)
                        {
                            IReadOnlyList<PixelRect> hits = doc.SearchPageEx(p, needle, 1f, 0, false);
                            if (hits.Count > 0) { page = p; y = hits[0].Y0; break; }
                        }
                        if (y >= 0) break;
                    }
                    if (findPages && y < 0) page = -1;
                    if (findPages && page >= 0) from = page;
                    res.Add(e with { Page = page, DestY = y });
                }
                return res;
            });
            tab.Outline = result;
            tab.OutlineOpen.Clear();
            Program.Trace("Sommaire : destinations retrouvées (page/y) : " + string.Join(", ", result.Take(8).Select(e => $"{e.Page}/{e.DestY:0}")));
            if (ReferenceEquals(CurrentTab, tab)) BuildOutlineTree(tab);
        }
        catch (Exception ex) { Program.Trace("Sommaire : destinations impossibles à retrouver : " + ex.Message); }
    }

    private void ClearOutline()
    {
        OutlineList.Items.Clear();
        _outlineRows.Clear();
        _outlineByEntry.Clear();
    }

    private void BuildOutlineTree(DocumentTab tab)
    {
        ClearOutline();
        IReadOnlyList<OutlineEntry> entries = tab.Outline ?? Array.Empty<OutlineEntry>();

        var stack = new List<OutlineRow>();
        foreach (OutlineEntry entry in entries)
        {
            int level = Math.Min(Math.Max(0, entry.Level), stack.Count);
            OutlineRow? parent = level > 0 ? stack[level - 1] : null;
            var row = new OutlineRow { Entry = entry, Depth = level, Parent = parent, Expanded = tab.OutlineOpen.Contains(entry) };
            if (parent != null) parent.HasChildren = true;
            if (stack.Count > level) stack.RemoveRange(level, stack.Count - level);
            stack.Add(row);
            _outlineRows.Add(row);
            _outlineByEntry[entry] = row;
        }
        Program.Trace($"Sommaire : {entries.Count} entrée(s) ; pages = " + string.Join(", ", entries.Take(8).Select(e => e.Page)));
        EmptyOutlineText.Visibility = entries.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        OutlineList.Visibility = entries.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        RefillOutlineList();
    }

    private static bool OutlineRowVisible(OutlineRow r)
    {
        for (OutlineRow? p = r.Parent; p != null; p = p.Parent) if (!p.Expanded) return false;
        return true;
    }

    private void RefillOutlineList()
    {
        OutlineEntry? selected = (OutlineList.SelectedItem as FrameworkElement)?.Tag is OutlineRow sr ? sr.Entry : null;
        OutlineList.Items.Clear();
        foreach (OutlineRow row in _outlineRows)
        {
            row.View = null;
            if (!OutlineRowVisible(row)) continue;
            row.View = BuildOutlineRowView(row);
            OutlineList.Items.Add(row.View);
        }
        _outlineSyncing = true;
        try { if (selected != null && _outlineByEntry.TryGetValue(selected, out OutlineRow? again) && again.View != null) OutlineList.SelectedItem = again.View; }
        finally { _outlineSyncing = false; }
    }

    private Grid BuildOutlineRowView(OutlineRow row)
    {
        var g = new Grid { Tag = row, MinHeight = 32 };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(row.Depth * 16) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var arrow = new Border { Background = new SolidColorBrush(Color.FromArgb(0, 0, 0, 0)), Width = 24 };
        if (row.HasChildren)
        {
            arrow.Child = new FontIcon { Glyph = row.Expanded ? "\uE70D" : "\uE76C", FontSize = 10, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            arrow.PointerPressed += (_, e) => { _chevronAt = DateTime.UtcNow; ToggleOutlineRow(row); e.Handled = true; };
        }
        Grid.SetColumn(arrow, 1);
        g.Children.Add(arrow);

        var text = new TextBlock { Text = row.Entry.Title, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 6, 8, 6) };
        Grid.SetColumn(text, 2);
        g.Children.Add(text);
        return g;
    }

    private void ToggleOutlineRow(OutlineRow row, bool? expand = null)
    {
        if (!row.HasChildren) return;
        row.Expanded = expand ?? !row.Expanded;
        // SumatraPDF : l'état déplié / replié est mémorisé par document.
        if (CurrentTab is { } tab) { if (row.Expanded) tab.OutlineOpen.Add(row.Entry); else tab.OutlineOpen.Remove(row.Entry); }
        RefillOutlineList();
    }

    private void GoToOutlineRow(OutlineRow row)
    {
        if (ReferenceEquals(_lastOutlineGo, row) && (DateTime.UtcNow - _lastOutlineGoAt).TotalMilliseconds < 300) return;       // clic + sélection = une seule navigation
        _lastOutlineGo = row; _lastOutlineGoAt = DateTime.UtcNow;
        Program.Trace($"Sommaire : clic « {row.Entry.Title} » -> page {row.Entry.Page + 1} (index {row.Entry.Page})");
        if (row.Entry.Page < 0) { ShowToast(L.T("Cette entrée du sommaire n'a pas de page de destination dans le fichier.")); return; }
        _outlineKeepUntil = DateTime.UtcNow.AddMilliseconds(800);
        _viewer.GoToDestination(row.Entry.Page + 1, row.Entry.DestY);
    }

    private void OnOutlineItemClick(object sender, ItemClickEventArgs e)
    {
        if ((DateTime.UtcNow - _chevronAt).TotalMilliseconds < 400) return;        // clic sur la flèche : seulement déplier / replier
        if ((e.ClickedItem as FrameworkElement)?.Tag is OutlineRow row) GoToOutlineRow(row);
        else Program.Trace("Sommaire : clic sur un élément inconnu : " + e.ClickedItem?.GetType().Name);
    }

    // Comme SumatraPDF (TocTreeSelectionChanged) : un changement de sélection fait par l'utilisateur (souris ou clavier) navigue ;
    // un changement fait par le programme (suivi de la page) ne navigue pas.
    private bool _outlineSyncing;
    private void OnOutlineSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_outlineSyncing) return;
        if ((OutlineList.SelectedItem as FrameworkElement)?.Tag is OutlineRow row) GoToOutlineRow(row);
    }

    private void OnOutlineKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if ((OutlineList.SelectedItem as FrameworkElement)?.Tag is not OutlineRow row) return;
        switch (e.Key)
        {
            case Windows.System.VirtualKey.Enter: case Windows.System.VirtualKey.Space: GoToOutlineRow(row); e.Handled = true; break;
            case Windows.System.VirtualKey.Right: if (row.HasChildren && !row.Expanded) { ToggleOutlineRow(row, true); e.Handled = true; } break;
            case Windows.System.VirtualKey.Left: if (row.HasChildren && row.Expanded) { ToggleOutlineRow(row, false); e.Handled = true; } break;
        }
    }

    /// <summary>Derniere entree du sommaire qui commence a la page donnee ou avant (la section qui la contient).</summary>
    private static OutlineEntry? SectionOf(DocumentTab tab, int page)
    {
        // SumatraPDF (TreeItemForPageNo) : première entrée qui tombe exactement sur la page ; sinon la dernière entrée de la page la plus proche avant.
        OutlineEntry? best = null;
        if (tab.Outline != null)
            foreach (OutlineEntry e in tab.Outline)
            {
                if (e.Page < 0 || e.Page + 1 > page) continue;
                if (best == null || e.Page >= best.Page) best = e;
                if (e.Page + 1 == page) break;
            }
        return best;
    }

    /// <summary>Met en evidence dans le sommaire la section qui contient la page courante.</summary>
    private void SyncOutlineSelection(DocumentTab tab, int page)
    {
        if (tab.Outline == null || tab.Outline.Count == 0 || SideBar.SelectedItem != OutlineItem) return;
        if (DateTime.UtcNow < _outlineKeepUntil) return;

        OutlineEntry? best = SectionOf(tab, page);
        if (best == null || !_outlineByEntry.TryGetValue(best, out OutlineRow? row)) return;
        // SumatraPDF : on ne déplie rien ; si l'entrée est dans une branche repliée, on sélectionne le parent visible le plus proche.
        OutlineRow target = row;
        for (OutlineRow? p = row.Parent; p != null; p = p.Parent) if (!p.Expanded) target = p;
        if (target.View != null && !ReferenceEquals(OutlineList.SelectedItem, target.View))
        {
            _outlineSyncing = true;
            try { OutlineList.SelectedItem = target.View; OutlineList.ScrollIntoView(target.View); }
            catch (Exception swallowed) { Diag.Note("MainWindow.xaml:1602", swallowed); }
            finally { _outlineSyncing = false; }
        }
    }

    // =========================================================================
    //  PANNEAU LATERAL : MINIATURES
    // =========================================================================
    private void OnSideBarSelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        object? sel = sender.SelectedItem;
        OutlinePane.Visibility = ReferenceEquals(sel, OutlineItem) ? Visibility.Visible : Visibility.Collapsed;
        ThumbList.Visibility = ReferenceEquals(sel, ThumbsItem) ? Visibility.Visible : Visibility.Collapsed;
        UpdateUi();
    }

    private void OnThumbSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updating) return;
        if (ThumbList.SelectedItem is ThumbItem item) _viewer.GoToPage(item.PageIndex + 1);
    }

    private void OnThumbContainerChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        if (args.InRecycleQueue || args.Item is not ThumbItem item) return;
        DocumentTab? tab = CurrentTab;
        if (tab != null && item.Image == null && !item.Loading) _ = LoadThumbAsync(tab, item);
    }

    private async Task LoadThumbAsync(DocumentTab tab, ThumbItem item)
    {
        item.Loading = true;
        try
        {
            double dpi = RootGrid.XamlRoot.RasterizationScale;
            (float wPt, _) = tab.Doc.GetPageSize(item.PageIndex);
            float scale = (float)(140 * dpi / Math.Max(1f, wPt));
            PdfDocument thumbDoc = tab.Doc;
            using NativeDib? frameOrNull = await thumbDoc.RenderRegionAsync(item.PageIndex, scale, 0, 0, 0, 0, 0, 0, null, background: true);
            if (frameOrNull == null) { item.Loading = false; return; }
            NativeDib frame = frameOrNull;
            WriteableBitmap? bitmap = null;
            DocumentViewer.CopyToBitmap(frame, ref bitmap);
            item.Image = bitmap;

            tab.LoadedThumbPages.Enqueue(item.PageIndex);
            while (tab.LoadedThumbPages.Count > MaxLoadedThumbs)        // memoire : 60 miniatures maximum
            {
                int oldest = tab.LoadedThumbPages.Dequeue();
                if (tab.Thumbs != null && oldest < tab.Thumbs.Count && tab.Thumbs[oldest] is ThumbItem old) { old.Image = null; old.Loading = false; }
            }
        }
        catch (Exception) { item.Loading = false; }
    }

    // =========================================================================
    //  FAVORIS
    // =========================================================================
    /// <summary>Les favoris sont sur la page d'accueil (comme SumatraPDF) : on la redessine si elle est affichee.</summary>
    private void RefreshFavoritesTree()
    {
        if (CurrentTab == null) RefreshHome();
    }

    private async Task OpenFavoriteAsync(FavoriteEntry fav)
    {
        if (!File.Exists(fav.Path)) { ShowToast(L.T("Fichier introuvable : ") + fav.Path); return; }
        DocumentTab? tab = await OpenUserFileAsync(fav.Path, fav.Page);
        if (tab != null) _viewer.GoToPage(fav.Page);
    }

    /// <summary>Section "Favoris" de la page d'accueil : mêmes cartes que "Récemment ouverts", une par page favorite.</summary>
    private void BuildFavoritesSection()
    {
        FavoritesGrid.Items.Clear();
        int count = _data.Favorites.Count;
        FavoritesSection.Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;
        FavoritesTitle.Text = count > 0 ? L.F($"Favoris ({count})") : L.T("Favoris");

        foreach (FavoriteEntry fav in _data.Favorites
                     .OrderBy(f => IOPath.GetFileName(f.Path), NaturalComparer.Instance).ThenBy(f => f.Page))
            FavoritesGrid.Items.Add(MakeFavoriteCard(fav));
    }

    /// <summary>Carte Fluent de la page d'accueil (fichiers recents et favoris) : fond de carte, contour fin, survol plus clair.</summary>
    private Button NewCardButton(FrameworkElement content)
    {
        var card = new Button
        {
            Content = content, Width = 188, Height = 316, Padding = new Thickness(10), Margin = new Thickness(0, 0, 10, 10), CornerRadius = new CornerRadius(10),
            HorizontalContentAlignment = HorizontalAlignment.Left, VerticalContentAlignment = VerticalAlignment.Top
        };
        // Fond, contour et texte : style systeme "HomeCard" (XAML) ; seul le contour accentue du survol est pose ici (la couleur d'accent ne depend pas du theme).
        card.Style = (Style)RootGrid.Resources["HomeCard"];
        Brush accent = Res<Brush>("AccentFillColorDefaultBrush", new SolidColorBrush(Color.FromArgb(255, 0, 120, 212)));
        card.Resources["ButtonBorderBrushPointerOver"] = accent;
        card.Resources["ButtonBorderBrushPressed"] = accent;
        // Selection (survol / appui) identique en clair et en sombre : fond teinte de la couleur d'accent + contour accentue.
        Color ac = (accent as SolidColorBrush)?.Color ?? Color.FromArgb(255, 0, 120, 212);
        card.Resources["ButtonBackgroundPointerOver"] = new SolidColorBrush(Color.FromArgb(40, ac.R, ac.G, ac.B));
        card.Resources["ButtonBackgroundPressed"] = new SolidColorBrush(Color.FromArgb(56, ac.R, ac.G, ac.B));
        return card;
    }

    private Button MakeFavoriteCard(FavoriteEntry fav)
    {
        string path = fav.Path;
        var panel = new StackPanel { Spacing = 8, Width = 168 };
        var thumbHost = new Grid();
        thumbHost.Children.Add(MakeThumb(path, 168, 216));
        thumbHost.Children.Add(new Border
        {
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(6, 6, 0, 0),
            Padding = new Thickness(8, 2, 8, 2), CornerRadius = new CornerRadius(10),
            Background = Res<Brush>("AccentFillColorDefaultBrush", new SolidColorBrush(Color.FromArgb(255, 0, 120, 212))),
            Child = new TextBlock { Text = L.F($"p. {fav.Page}"), Foreground = new SolidColorBrush(Microsoft.UI.Colors.White), Style = CaptionStyle }
        });
        panel.Children.Add(thumbHost);
        panel.Children.Add(new TextBlock { Text = fav.Name, TextTrimming = TextTrimming.CharacterEllipsis, MaxLines = 1, Height = 20, Style = BodyStrongStyle, FontSize = 13 });
        panel.Children.Add(new TextBlock
        {
            Text = IOPath.GetFileName(path), TextTrimming = TextTrimming.CharacterEllipsis, MaxLines = 2, TextWrapping = TextWrapping.Wrap, Height = 34,
            Style = CaptionStyle,
            Foreground = Res<Brush>("TextFillColorSecondaryBrush", new SolidColorBrush(Color.FromArgb(160, 128, 128, 128)))
        });

        Button card = NewCardButton(panel);
        ToolTipService.SetToolTip(card, L.F($"{IOPath.GetFileName(path)} — page {fav.Page}"));
        card.Click += async (_, _) => await OpenFavoriteAsync(fav);

        var menu = new MenuFlyout();
        var remove = new MenuFlyoutItem { Text = L.T("Retirer des favoris"), Icon = new FontIcon { Glyph = "\uE74D" } };
        remove.Click += (_, _) => { _data.Favorites.Remove(fav); _data.Save(); RefreshHome(); UpdateUi(); };
        menu.Items.Add(remove);
        card.ContextFlyout = menu;
        return card;
    }

    private void ToggleFavorite()
    {
        DocumentTab? tab = CurrentTab;
        if (tab == null) return;
        int page = tab.Layout.DisplayPageNo();

        // Nom : titre de la section du sommaire, sinon "Page n".
        string name = L.F($"Page {page}");
        if (SectionOf(tab, page) is { } section) name = L.F($"{section.Title} (p. {page})");

        bool added = _data.ToggleFavorite(tab.Path, page, name);
        _data.Save();
        RefreshFavoritesTree();
        ShowToast(added ? L.F($"Page {page} ajoutée aux favoris") : L.F($"Page {page} retirée des favoris"));
        UpdateUi();
    }

    // =========================================================================
    //  RECHERCHE
    // =========================================================================
    private void SetSearchBoxText(string text)
    {
        _updating = true;
        try { SearchBox.Text = text; }
        finally { _updating = false; }
    }

    private void OnSearchTextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (_updating || args.Reason != AutoSuggestionBoxTextChangeReason.UserInput) return;
        if (sender.Text.Length == 0) ClearSearch();
    }

    private async void OnSearchQuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args) =>
        await FindAsync(forward: !Shift());

    private void OnMatchCaseClick(object sender, RoutedEventArgs e)
    {
        _matchCase = MatchCaseToggle.IsChecked == true;
        DocumentTab? tab = CurrentTab;
        if (tab?.SearchText != null) _ = FindAsync(forward: true, restart: true);
    }

    private static bool Shift() =>
        Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(Windows.System.VirtualKey.Shift)
            .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);

    private void ClearSearch()
    {
        DocumentTab? tab = CurrentTab;
        if (tab == null) return;
        tab.CancelSearch();
        tab.SearchText = null;
        tab.CurrentHit = null;
        tab.SearchGeneration++;
        _viewer.InvalidateOverlays();
        SearchInfo.Text = "";
        UpdateUi();
    }

    /// <summary>Cherche le resultat suivant / precedent a partir de la position courante.</summary>
    private async Task FindAsync(bool forward, bool restart = false)
    {
        DocumentTab? tab = CurrentTab;
        if (tab == null) return;

        string text = SearchBox.Text.Trim();
        if (text.Length == 0) { ClearSearch(); return; }

        bool newSearch = restart || tab.SearchText != text || tab.MatchCase != _matchCase;
        if (newSearch)
        {
            tab.CancelSearch();
            tab.SearchText = text;
            tab.MatchCase = _matchCase;
            tab.SearchGeneration++;
            tab.CurrentHit = null;
            _viewer.InvalidateOverlays();
        }

        PdfDocument doc = tab.Doc;
        CancellationToken token = tab.Cancellation.Token;
        FindHit? current = tab.CurrentHit;
        int start = tab.Layout.DisplayPageNo();
        bool matchCase = tab.MatchCase;
        var progress = new Progress<int>(p => ShowStatus(L.F($"Recherche… page {p} sur {doc.PageCount}")));

        try
        {
            bool wrapped = false;
            FindHit? hit = await Task.Run(() => Finder.Next(doc, text, matchCase, current, forward, start, token, progress, out wrapped), token);
            ShowStatus(L.T("Prêt"));
            if (CurrentTab != tab) return;

            if (hit == null) { SearchInfo.Text = L.T("Aucun résultat"); ShowToast(L.F($"« {text} » introuvable")); return; }
            if (wrapped) ShowToast(forward ? L.T("Fin du document : la recherche reprend au début") : L.T("Début du document : la recherche reprend à la fin"));

            SearchInfo.Text = L.F($"Page {hit.Value.Page}");
            tab.Layout.AddNavPoint();
            await _viewer.ShowHitAsync(hit.Value);
        }
        catch (OperationCanceledException) { ShowStatus(L.T("Prêt")); }
        catch (ObjectDisposedException) { ShowStatus(L.T("Prêt")); }
        catch (Exception ex) { ShowStatus(L.T("Prêt")); await ShowMessageAsync(L.T("Recherche impossible"), ex.Message); }
    }

    // =========================================================================
    //  PAGE D'ACCUEIL : fichiers frequemment lus
    // =========================================================================
    private void RefreshHome()
    {
        // Une erreur d'affichage de la page d'accueil ne doit jamais empêcher l'application de démarrer.
        try { RefreshHomeCore(); }
        catch (Exception ex) { CrashLog.Write(L.T("Erreur page d'accueil (ignorée)"), ex); }
    }

    private void RefreshHomeCore()
    {
        HomeGrid.Items.Clear();
        PinnedGrid.Items.Clear();
        List<FileRecord> all = _data.Recent(30).ToList();
        var pinned = all.Where(f => f.Pinned).ToList();
        var others = all.Where(f => !f.Pinned).Take(20).ToList();

        // Page d'accueil desactivee : seuls le logo, le titre et le bouton « Ouvrir un fichier » restent (pas de recents ni de favoris).
        bool showRecent = Settings.ShowHome && Settings.ShowRecent, showFav = Settings.ShowHome && Settings.ShowFavoritesHome;
        BuildFavoritesSection();
        if (!showFav) FavoritesSection.Visibility = Visibility.Collapsed;
        HomeEmpty.Visibility = (showRecent && all.Count == 0) && (!showFav || _data.Favorites.Count == 0) ? Visibility.Visible : Visibility.Collapsed;
        PinnedSection.Visibility = showRecent && pinned.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        FrequentSection.Visibility = showRecent && others.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        foreach (FileRecord rec in pinned) PinnedGrid.Items.Add(MakeHomeCard(rec));
        foreach (FileRecord rec in others) HomeGrid.Items.Add(MakeHomeCard(rec));
    }

    private static string RelativeTime(DateTime utc)
    {
        TimeSpan d = DateTime.UtcNow - utc;
        if (d.TotalMinutes < 1) return L.T("à l'instant");
        if (d.TotalHours < 1) return L.F($"il y a {(int)d.TotalMinutes} min");
        if (d.TotalDays < 1) return L.F($"il y a {(int)d.TotalHours} h");
        if (d.TotalDays < 2) return L.T("hier");
        if (d.TotalDays < 30) return L.F($"il y a {(int)d.TotalDays} jours");
        return L.Date(utc.ToLocalTime());
    }

    /// <summary>Vignette arrondie de la premiere page (ou icone PDF si elle n'existe pas encore).</summary>
    private Border MakeThumb(string path, double w, double h)
    {
        var thumb = new Border
        {
            Width = w, Height = h, CornerRadius = new CornerRadius(6), Background = new SolidColorBrush(Color.FromArgb(255, 255, 255, 255)),
            BorderThickness = new Thickness(1), BorderBrush = Res<Brush>("CardStrokeColorDefaultBrush", new SolidColorBrush(Color.FromArgb(40, 128, 128, 128)))
        };
        string? png = ThumbnailStore.Existing(path);
        if (png != null)
        {
            var img = new Image { Source = new BitmapImage(new Uri(png)), Stretch = Stretch.UniformToFill, VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Center };
            thumb.Child = img;
        }
        else
            thumb.Child = new FontIcon { Glyph = "\uE8A5", FontSize = Math.Min(40, w / 4), Foreground = new SolidColorBrush(Color.FromArgb(255, 196, 43, 28)) };
        return thumb;
    }

    private Button MakeHomeCard(FileRecord rec)
    {
        string path = rec.Path;
        var panel = new StackPanel { Spacing = 8, Width = 168 };
        var thumbHost = new Grid();
        thumbHost.Children.Add(MakeThumb(path, 168, 216));
        if (rec.Pinned)
            thumbHost.Children.Add(new Border
            {
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 6, 6, 0),
                Padding = new Thickness(5), CornerRadius = new CornerRadius(12), Background = Res<Brush>("AccentFillColorDefaultBrush", new SolidColorBrush(Color.FromArgb(255, 0, 120, 212))),
                Child = new FontIcon { Glyph = "\uE840", FontSize = 11, Foreground = new SolidColorBrush(Microsoft.UI.Colors.White) }
            });
        panel.Children.Add(thumbHost);
        panel.Children.Add(new TextBlock { Text = IOPath.GetFileName(path), TextTrimming = TextTrimming.CharacterEllipsis, MaxLines = 2, TextWrapping = TextWrapping.Wrap, Height = 36, Style = BodyStrongStyle, FontSize = 13 });
        panel.Children.Add(new TextBlock
        {
            Text = L.F($"Page {rec.Page} · {RelativeTime(rec.LastOpenedUtc)}"),
            Style = CaptionStyle,
            Foreground = Res<Brush>("TextFillColorSecondaryBrush", new SolidColorBrush(Color.FromArgb(160, 128, 128, 128)))
        });

        Button card = NewCardButton(panel);
        ToolTipService.SetToolTip(card, path);
        card.Click += async (_, _) => await OpenUserFileAsync(path);

        var menu = new MenuFlyout();
        var pin = new MenuFlyoutItem { Text = rec.Pinned ? L.T("Désépingler") : L.T("Épingler en tête"), Icon = new FontIcon { Glyph = rec.Pinned ? "\uE77A" : "\uE718" } };
        pin.Click += (_, _) => { rec.Pinned = !rec.Pinned; _data.Save(); RefreshHome(); };
        var folder = new MenuFlyoutItem { Text = L.T("Afficher dans l'Explorateur"), Icon = new FontIcon { Glyph = "\uE838" } };
        folder.Click += (_, _) => ShowInExplorer(path);
        var remove = new MenuFlyoutItem { Text = L.T("Retirer de la liste"), Icon = new FontIcon { Glyph = "\uE74D" } };
        remove.Click += (_, _) => { _data.Forget(path); ThumbnailStore.Delete(path); _data.Save(); RefreshHome(); };
        menu.Items.Add(pin); menu.Items.Add(folder); menu.Items.Add(remove);
        card.ContextFlyout = menu;
        return card;
    }

    // =========================================================================
    //  NOTIFICATIONS ET BARRE D'ETAT
    // =========================================================================
    private void ShowToast(string text)
    {
        Toast.Message = text;
        Toast.IsOpen = true;
        if (_settingsToast != null) { _settingsToast.Message = text; _settingsToast.IsOpen = true; }   // la page Paramètres cache le message normal
        _toastTimer.Stop();
        _toastTimer.Start();
    }

    private void ShowStatus(string text) => StatusRight.Text = text;

    // =========================================================================
    //  MISE A JOUR DE L'INTERFACE (appelee a chaque changement de page, de zoom...)
    // =========================================================================
    private void OnViewerStateChanged()
    {
        UpdateUi();
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    private void UpdateUi()
    {
        DocumentTab? tab = CurrentTab;
        PageLayout? layout = tab?.Layout;
        bool has = layout != null;
        int count = layout?.PageCount ?? 0;
        int page = layout?.DisplayPageNo() ?? 0;

        _updating = true;
        try
        {
            PageBox.IsEnabled = has && !_busy;
            PageBox.Maximum = Math.Max(1, count);
            if (has && (double.IsNaN(PageBox.Value) || (int)PageBox.Value != page)) PageBox.Value = page;
            if (!has) PageBox.Value = double.NaN;
            PageCountText.Text = has ? $"/ {count}" : "/ –";

            bool canPrev = has && page > 1, canNext = has && page < count;
            FirstButton.IsEnabled = canPrev; PrevButton.IsEnabled = canPrev;
            NextButton.IsEnabled = canNext; LastButton.IsEnabled = canNext;

            double zoomPct = has ? layout!.GetZoomVirtual(asReal: true) : 100;
            ZoomButton.Content = has ? $"{Math.Round(zoomPct)} %" : "100 %";
            ZoomButton.IsEnabled = has;
            ZoomOutButton.IsEnabled = has && zoomPct > Z.Min + 0.01;
            ZoomInButton.IsEnabled = has && zoomPct < Z.Max - 0.01;
            FitWidthButton.IsEnabled = has; FitPageButton.IsEnabled = has;
            FitWidthButton.IsChecked = has && layout!.Kind == PageArrangement.Single && layout.Continuous && layout.ZoomVirtual == Z.FitWidth;
            FitPageButton.IsChecked = has && layout!.Kind == PageArrangement.Single && !layout.Continuous && layout.ZoomVirtual == Z.FitPage;
            if (has && FitWidthButton.IsChecked != true && FitPageButton.IsChecked != true) CurrentTab!.PrevZoom = null;   // l'etat memorise ne vaut plus
            RotateButton.IsEnabled = has;
            LayoutButton.IsEnabled = has; ColorsButton.IsEnabled = has;
            AnnotButton.IsEnabled = has && tab!.Doc.SupportsAnnotations;
            PrintButton.IsEnabled = has && !_busy;
            SearchBox.IsEnabled = has && !_busy;
            MatchCaseToggle.IsEnabled = has;
            bool hasHits = tab?.SearchText != null;
            bool showHits = hasHits && !ToolHidden("search");
            SearchPrevButton.Visibility = showHits ? Visibility.Visible : Visibility.Collapsed;
            SearchNextButton.Visibility = showHits ? Visibility.Visible : Visibility.Collapsed;
            if (!hasHits) SearchInfo.Text = "";

            FavoriteButton.IsEnabled = has;
            FavoriteButton.IsChecked = has && _data.FindFavorite(tab!.Path, page) != null;

            if (has) UpdateMenuChecks(layout!);

            // miniature selectionnee = page courante
            if (has && ThumbList.Visibility == Visibility.Visible && ThumbList.SelectedIndex != page - 1 && page - 1 < ThumbList.Items.Count)
            {
                ThumbList.SelectedIndex = page - 1;
                ThumbList.ScrollIntoView(ThumbList.Items[page - 1]);
            }
            if (has) SyncOutlineSelection(tab!, page);

            StatusLeft.Text = has
                ? L.F($"{tab!.FormatText}  |  {tab.FileSizeText}  |  Page {page} sur {count}  |  {Math.Round(zoomPct)} %")
                : L.T("Aucun document");
            PageInfoChip.Visibility = has && _pageInfoVisible ? Visibility.Visible : Visibility.Collapsed;
            PageInfoText.Text = has ? L.F($"Page {page} / {count}   ·   {Math.Round(zoomPct)} %") : "";

            if (Settings.ShowMenuBar || MenuBarHost.Visibility == Visibility.Visible) RefreshMenuEnabled();

            foreach (Microsoft.UI.Xaml.Controls.Primitives.ButtonBase b in new Microsoft.UI.Xaml.Controls.Primitives.ButtonBase[]
                     { FirstButton, PrevButton, NextButton, LastButton, ZoomOutButton, ZoomInButton, FitWidthButton, FitPageButton, RotateButton, PrintButton, FavoriteButton })
                if (b.Content is FrameworkElement icon) icon.Opacity = b.IsEnabled ? 1.0 : 0.35;
        }
        finally { _updating = false; }
    }

    private void OnPageBoxValueChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (_updating || double.IsNaN(args.NewValue)) return;
        _viewer.GoToPage((int)args.NewValue);
    }
}
