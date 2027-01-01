// =============================================================================
//  MainWindow.Commands.cs  -  fenetre principale (2/3) : commandes et raccourcis
//  Toute action passe par Execute(Cmd) : boutons, menus, raccourcis clavier et
//  palette de commandes appellent la meme fonction (comme dans SumatraPDF).
// =============================================================================
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage.Pickers;
using Windows.System;
using Windows.UI.Core;
using WinRT.Interop;
using IOPath = System.IO.Path;

namespace Scandium;

public sealed partial class MainWindow
{
    private const double LineStep = 16;       // defilement d'une "ligne" (touches fleches)

    private readonly MenuFlyout _pageMenu = new();
    private readonly MenuFlyoutItem _copyItem = new() { Text = L.T("Copier"), KeyboardAcceleratorTextOverride = "Ctrl+C" };
    private readonly MenuFlyoutItem _copyImageItem = new() { Text = L.T("Copier l'image") };
    private readonly MenuFlyoutItem _copyLinkItem = new() { Text = L.T("Copier l'adresse du lien") };
    private readonly MenuFlyoutItem _selectAllItem = new() { Text = L.T("Tout sélectionner"), KeyboardAcceleratorTextOverride = "Ctrl+A" };
    private readonly MenuFlyoutItem _favoriteItem = new() { Text = L.T("Ajouter / retirer des favoris"), KeyboardAcceleratorTextOverride = "Ctrl+B" };
    private ContextInfo? _context;

    private readonly Dictionary<string, RadioMenuFlyoutItem> _layoutItems = new();
    private readonly Dictionary<ColorMode, RadioMenuFlyoutItem> _colorItems = new();
    private ToggleMenuFlyoutItem _continuousItem = null!, _r2lItem = null!, _linksItem = null!, _scrollbarsItem = null!;

    private bool _fullscreen, _presentation;
    private (Visibility Title, Visibility Toolbar, Visibility Status, bool Sidebar) _savedChrome;
    private (PageArrangement Kind, bool Continuous, double Zoom) _savedView;

    // =========================================================================
    //  MENUS
    // =========================================================================
    private MenuFlyoutItem MenuItem(string text, string tag, RoutedEventHandler click, string shortcut = "")
    {
        var item = new MenuFlyoutItem { Text = text, Tag = tag };
        if (shortcut.Length > 0) item.KeyboardAcceleratorTextOverride = shortcut;
        item.Click += click;
        return item;
    }

    private void BuildZoomMenu()
    {
        ZoomFlyout.Items.Add(MenuItem(L.T("Ajuster à la page"), "fitp", OnZoomMenuClick, "Ctrl+0"));
        ZoomFlyout.Items.Add(MenuItem(L.T("Ajuster à la largeur"), "fitw", OnZoomMenuClick, "Ctrl+2"));
        ZoomFlyout.Items.Add(MenuItem(L.T("Ajuster au contenu"), "fitc", OnZoomMenuClick, "Ctrl+3"));
        ZoomFlyout.Items.Add(new MenuFlyoutSeparator());
        foreach (int z in new[] { 25, 50, 75, 100, 125, 150, 200, 300, 400, 800, 1600 })
            ZoomFlyout.Items.Add(MenuItem($"{z} %", z.ToString(), OnZoomMenuClick, z == 100 ? "Ctrl+1" : ""));
        ZoomFlyout.Items.Add(new MenuFlyoutSeparator());
        ZoomFlyout.Items.Add(MenuItem(L.T("Personnalisé…"), "custom", OnZoomMenuClick, "Ctrl+Y"));
    }

    private void OnZoomMenuClick(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuFlyoutItem { Tag: string tag }) return;
        switch (tag)
        {
            case "fitp": Execute(Cmd.ZoomFitPage); break;
            case "fitw": Execute(Cmd.ZoomFitWidth); break;
            case "fitc": Execute(Cmd.ZoomFitContent); break;
            case "custom": Execute(Cmd.ZoomCustom); break;
            default: _viewer.SetZoom(double.Parse(tag, System.Globalization.CultureInfo.InvariantCulture)); break;
        }
    }

    private void BuildLayoutMenu()
    {
        RadioMenuFlyoutItem Radio(string text, string key, string shortcut)
        {
            var r = new RadioMenuFlyoutItem { Text = text, GroupName = "layout", Tag = key, KeyboardAcceleratorTextOverride = shortcut };
            r.Click += OnLayoutMenuClick;
            _layoutItems[key] = r;
            LayoutFlyout.Items.Add(r);
            return r;
        }
        // Menu simple : 3 modes (un seul choix), le défilement continu (indépendant), puis le sens de lecture.
        Radio(L.T("Une page"), "Single", "Ctrl+6");
        Radio(L.T("Deux pages"), "Facing", "Ctrl+7");
        Radio(L.T("Livre (couverture seule)"), "Book", "Ctrl+8");
        LayoutFlyout.Items.Add(new MenuFlyoutSeparator());

        // Le défilement continu s'active / se désactive sans changer le mode (une page, deux pages, livre).
        _continuousItem = new ToggleMenuFlyoutItem { Text = L.T("Défilement continu"), KeyboardAcceleratorTextOverride = "C" };
        _continuousItem.Click += (_, _) => Execute(Cmd.ToggleContinuousView);
        LayoutFlyout.Items.Add(_continuousItem);

        // Ces éléments restent mis à jour par le code mais ne sont plus affichés (raccourcis et Paramètres suffisent).
        _linksItem = new ToggleMenuFlyoutItem();
        _scrollbarsItem = new ToggleMenuFlyoutItem();
        _r2lItem = new ToggleMenuFlyoutItem { Text = L.T("Lecture de droite à gauche") };
        _r2lItem.Click += (_, _) => Execute(Cmd.ToggleReadingDirection);
        LayoutFlyout.Items.Add(_r2lItem);
    }

    /// <summary>
    /// Boutons "Ajuster a la largeur" / "Ajuster a la page" de la barre d'outils, comme SumatraPDF (ChangeZoomLevel) :
    /// largeur = une page en continu, page = une page page par page ; un second clic rend l'etat d'avant.
    /// </summary>
    private void ChangeZoomLevel(double newZoom, bool continuous)
    {
        DocumentTab? tab = CurrentTab;
        if (tab == null) return;
        PageLayout layout = tab.Layout;
        double zoom = layout.ZoomVirtual;
        PageArrangement kind = layout.Kind;
        bool wasContinuous = layout.Continuous;
        bool already = kind == PageArrangement.Single && wasContinuous == continuous;

        if (!already || zoom != newZoom)
        {
            double? prevZoom = tab.PrevZoom;
            PageArrangement prevKind = tab.PrevKind;
            bool prevCont = tab.PrevContinuous;
            _viewer.SetArrangementAndZoom(PageArrangement.Single, continuous, newZoom);
            if (prevZoom == null) { tab.PrevZoom = zoom; tab.PrevKind = kind; tab.PrevContinuous = wasContinuous; }
            else { tab.PrevZoom = prevZoom; tab.PrevKind = prevKind; tab.PrevContinuous = prevCont; }   // on garde l'etat d'origine entre les deux boutons
        }
        else if (tab.PrevZoom is double back)
        {
            tab.PrevZoom = null;
            _viewer.SetArrangementAndZoom(tab.PrevKind, tab.PrevContinuous, back);
        }
    }

    private void OnLayoutMenuClick(object sender, RoutedEventArgs e)
    {
        if (sender is RadioMenuFlyoutItem { Tag: string key })
            Execute(key == "Single" ? Cmd.SinglePageView : key == "Facing" ? Cmd.FacingView : Cmd.BookView);   // garde le défilement actuel
    }

    private void BuildColorsMenu()
    {
        void Add(ColorMode mode, string text, string shortcut)
        {
            var r = new RadioMenuFlyoutItem { Text = text, GroupName = "colors", Tag = mode.ToString(), KeyboardAcceleratorTextOverride = shortcut };
            r.Click += (_, _) => SetColorMode(mode);
            _colorItems[mode] = r;
            ColorsFlyout.Items.Add(r);
        }
        Add(ColorMode.Normal, L.T("Couleurs normales"), "");
        Add(ColorMode.Inverted, L.T("Couleurs inversées (lecture de nuit)"), "Maj+I");
        Add(ColorMode.Sepia, L.T("Sépia"), "");
    }

    private void UpdateMenuChecks(PageLayout layout)
    {
        foreach (var kv in _layoutItems) kv.Value.IsChecked = kv.Key == layout.Kind.ToString();
        _continuousItem.IsChecked = layout.Continuous;
        _r2lItem.IsChecked = layout.R2L;
        _linksItem.IsChecked = Settings.ShowLinks;
        _scrollbarsItem.IsChecked = Settings.ShowScrollbars;
        foreach (var kv in _colorItems) kv.Value.IsChecked = kv.Key == Settings.Colors;
    }

    /// <summary>Menu principal "…" : toutes les commandes, rangees par groupe, avec leur raccourci.</summary>
    private void BuildMainMenu()
    {
        string[] skip = { L.T("Défilement"), L.T("Présentation") };
        foreach (IGrouping<string, CommandDef> group in Commands.All.Where(c => !skip.Contains(c.Group)).GroupBy(c => c.Group))
        {
            var sub = new MenuFlyoutSubItem { Text = group.Key };
            foreach (CommandDef def in group)
            {
                var item = new MenuFlyoutItem { Text = def.Name, Tag = def.Id.ToString() };
                string sc = Commands.ShortcutText(def.Id);
                if (sc.Length > 0) item.KeyboardAcceleratorTextOverride = sc;
                item.Click += (_, _) => Execute(def.Id);
                _menuCmdItems.Add((item, def.Id));
                sub.Items.Add(item);
            }
            MainMenu.Items.Add(sub);
        }
        MainMenu.Opening += (_, _) => RefreshMenuEnabled();
    }

    /// <summary>Elements de menu qui executent une commande : grises quand la commande n'est pas possible (pas de document, impression en cours...), comme la palette Ctrl+K.</summary>
    private readonly List<(MenuFlyoutItem Item, Cmd Id)> _menuCmdItems = new();

    private void RefreshMenuEnabled()
    {
        foreach ((MenuFlyoutItem item, Cmd id) in _menuCmdItems)
        {
            bool ok = CanExecute(id);
            if (item.IsEnabled != ok) item.IsEnabled = ok;
        }
    }

    // ---- menu contextuel de la page (clic droit) ---------------------------------------
    private void BuildPageMenu()
    {
        _copyItem.Click += async (_, _) => await _viewer.CopySelectionAsync();
        _copyImageItem.Click += async (_, _) => await _viewer.CopySelectionAsync();     // l'image est deja selectionnee par le clic droit
        _copyLinkItem.Click += (_, _) => { if (_context?.Link != null) CopyText(_context.Link.Uri); };
        _selectAllItem.Click += (_, _) => _viewer.SelectAll();
        _favoriteItem.Click += (_, _) => ToggleFavorite();

        _pageMenu.Items.Add(_copyItem);
        _pageMenu.Items.Add(_copyImageItem);
        _pageMenu.Items.Add(_copyLinkItem);
        _pageMenu.Items.Add(new MenuFlyoutSeparator());
        _pageMenu.Items.Add(_selectAllItem);
        _pageMenu.Items.Add(new MenuFlyoutSeparator());
        _pageMenu.Items.Add(_favoriteItem);
    }

    private void OnContextRequested(ContextInfo info)
    {
        _context = info;
        _copyItem.IsEnabled = info.HasSelection;
        _copyImageItem.Visibility = info.OverImage ? Visibility.Visible : Visibility.Collapsed;
        _copyLinkItem.Visibility = info.Link != null ? Visibility.Visible : Visibility.Collapsed;
        UpdateAnnotContext(info);
        _pageMenu.ShowAt(PageScroll, info.Position);
    }

    // =========================================================================
    //  BOUTONS, CLAVIER
    // =========================================================================
    private void OnCommandClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string tag } && Enum.TryParse(tag, out Cmd cmd))
            Execute(cmd);
    }

    private static Mod CurrentMods()
    {
        static bool Down(VirtualKey k) => InputKeyboardSource.GetKeyStateForCurrentThread(k).HasFlag(CoreVirtualKeyStates.Down);
        Mod m = Mod.None;
        if (Down(VirtualKey.Control)) m |= Mod.Ctrl;
        if (Down(VirtualKey.Shift)) m |= Mod.Shift;
        if (Down(VirtualKey.Menu)) m |= Mod.Alt;
        return m;
    }

    private void OnPreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        int key = (int)e.Key;
        if (key is 16 or 17 or 18 or 91 or 92) return;                                // Maj, Ctrl, Alt, Windows seuls
        if (key == 27 && CancelTabPointerDrag()) { e.Handled = true; return; }      // Echap pendant le glisser d'un onglet : annule
        if (_dialogOpen) return;           // une boite de dialogue est ouverte (mot de passe, aller a la page...) : les touches lui appartiennent

        Mod mods = CurrentMods();
        bool inText = FocusManager.GetFocusedElement(RootGrid.XamlRoot) is TextBox or PasswordBox or RichEditBox;

        if (_presentation && HandlePresentationKey(key, mods)) { e.Handled = true; return; }

        // Page Paramètres ouverte : Echap (ou le raccourci des paramètres) la ferme ; les autres raccourcis ne touchent pas au document caché.
        if (_settingsOpen)
        {
            if (key == 27 || (Commands.TryFind(key, mods, out Cmd sc) && sc == Cmd.Settings)) { CloseSettingsPage(); e.Handled = true; }
            else if (!inText && mods.HasFlag(Mod.Ctrl) && Commands.TryFind(key, mods, out Cmd tc) && tc is Cmd.CloseTab or Cmd.NewTab or Cmd.OpenFile or Cmd.NextTab or Cmd.PrevTab or Cmd.NextTabSmart or Cmd.PrevTabSmart) { Execute(tc); e.Handled = true; }
            return;
        }

        // Echap : quitte le plein ecran / la presentation, sinon efface la selection.
        if (key == 27)
        {
            if (_fullscreen) { ExitFullscreen(); e.Handled = true; }
            else if (!inText && CurrentTab != null && (CurrentTab.HasSelection || _viewer.HasAnnotSelection)) { _viewer.ClearSelection(); e.Handled = true; }
            return;
        }

        if (inText && !Commands.WorksInTextBox(key, mods)) return;      // on tape dans une zone de saisie
        if (!Commands.TryFind(key, mods, out Cmd cmd)) return;
        if (inText && cmd is Cmd.CopySelection or Cmd.SelectAll) return;   // Ctrl+C / Ctrl+A restent ceux de la zone de saisie
        if (!CanExecute(cmd)) return;

        e.Handled = true;
        Execute(cmd);
    }

    /// <summary>Met le curseur dans la zone de recherche ; si elle est masquee (barre d'outils ou bouton masque), le dit au lieu de ne rien faire.</summary>
    private void FocusSearchBox()
    {
        if (SearchBox.Visibility != Visibility.Visible || Toolbar.Visibility != Visibility.Visible)
        {
            ShowToast(L.T("La recherche est masquée (barre d'outils ou bouton masqué : voir Paramètres)."));
            return;
        }
        SearchBox.Focus(FocusState.Keyboard);
    }

    private bool CanExecute(Cmd cmd)
    {
        switch (cmd)
        {
            case Cmd.OpenFile: case Cmd.NewTab: case Cmd.NewWindow: case Cmd.ReopenLastClosed: case Cmd.Exit: case Cmd.CommandPalette:
            case Cmd.ShortcutsHelp:
                return !_busy;
            case Cmd.ToggleToolbar: case Cmd.ToggleSidebar: case Cmd.ShowToc: case Cmd.ShowThumbnails: case Cmd.ShowFavorites: case Cmd.ToggleScrollbars:
                return !_busy && !_fullscreen;           // plein ecran : l'interface reste masquee
            case Cmd.CloseTab: case Cmd.NextTab: case Cmd.PrevTab: case Cmd.NextTabSmart: case Cmd.PrevTabSmart:
            case Cmd.MoveTabLeft: case Cmd.MoveTabRight: case Cmd.CloseOthers: case Cmd.CloseToLeft: case Cmd.CloseToRight:
                return Tabs.TabItems.Count > 0 && !_busy;
            case Cmd.Settings:
                return !_busy && !_fullscreen;           // en plein ecran la barre d'onglets est masquee : on ne pourrait pas fermer l'onglet
            case Cmd.PresentationWhiteBackground: case Cmd.PresentationBlackBackground:
                return _presentation;
            case Cmd.DeleteAnnotation: case Cmd.EditAnnotation:
                return CurrentTab != null && !_busy && !_presentation && _viewer.HasAnnotSelection;
            default:
                return CurrentTab != null && !_busy;
        }
    }

    // =========================================================================
    //  EXECUTION DES COMMANDES
    // =========================================================================
    private async void Execute(Cmd cmd)
    {
        try { await ExecuteAsync(cmd); }
        catch (Exception ex) { ShowToast(L.T("Erreur : ") + ex.Message); }
    }

    private async Task ExecuteAsync(Cmd cmd)
    {
        if (cmd is Cmd.DeleteAnnotation or Cmd.EditAnnotation && CurrentTab != null && !_busy && !_viewer.HasAnnotSelection)
        {
            ShowToast(L.T("Cliquez d'abord sur une annotation pour la sélectionner."));
            return;
        }
        if (!CanExecute(cmd)) return;
        DocumentTab? tab = CurrentTab;
        PageLayout? layout = tab?.Layout;

        switch (cmd)
        {
            // ---- fichier ----
            case Cmd.OpenFile: await PickAndOpenAsync(); break;
            case Cmd.NewTab: NewTab(); break;
            case Cmd.CloseTab: if (Tabs.SelectedItem is TabViewItem sel) await CloseTabAsync(sel); break;
            case Cmd.CloseOthers: await CloseTabsAsync(t => t != Tabs.SelectedItem); break;
            case Cmd.CloseToRight: { int i = Tabs.SelectedIndex; await CloseTabsAsync(t => Tabs.TabItems.IndexOf(t) > i); break; }
            case Cmd.CloseToLeft: { int i = Tabs.SelectedIndex; await CloseTabsAsync(t => Tabs.TabItems.IndexOf(t) < i); break; }
            case Cmd.NewWindow: Process.Start(new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = true }); break;
            case Cmd.ReopenLastClosed:
                while (_closedFiles.Count > 0)
                {
                    string f = _closedFiles.Pop();
                    if (File.Exists(f)) { await OpenPathAsync(f); break; }
                }
                break;
            case Cmd.OpenNextFileInFolder: await OpenSiblingAsync(+1); break;
            case Cmd.OpenPrevFileInFolder: await OpenSiblingAsync(-1); break;
            case Cmd.SaveAs: await SaveAsAsync(); break;
            case Cmd.Print: await PrintAsync(); break;
            case Cmd.Properties: await ShowPropertiesAsync(); break;
            case Cmd.Exit: Close(); break;
            case Cmd.ReloadDocument:
                if (tab != null)
                {
                    if (tab.AnnotsDirty && !await ConfirmAsync(L.T("Recharger le document ?"), L.T("Les annotations non enregistrées seront perdues."), L.T("Recharger"))) break;
                    await ReloadAsync(tab, silent: false);
                }
                break;

            // ---- annotations ----
            case Cmd.CreateAnnotHighlight: case Cmd.CreateAnnotUnderline: case Cmd.CreateAnnotSquiggly: case Cmd.CreateAnnotStrikeOut:
            case Cmd.CreateAnnotText: case Cmd.CreateAnnotFreeText: case Cmd.CreateAnnotLine: case Cmd.CreateAnnotSquare:
            case Cmd.CreateAnnotCircle: case Cmd.CreateAnnotPolygon: case Cmd.CreateAnnotPolyLine: case Cmd.CreateAnnotInk:
            case Cmd.CreateAnnotStamp: case Cmd.CreateAnnotCaret: case Cmd.CreateAnnotRedact: case Cmd.CreateAnnotFileAttachment:
            case Cmd.HideAnnotations: case Cmd.EditAnnotation: case Cmd.DeleteAnnotation:
            case Cmd.SaveAnnotations: case Cmd.SaveAnnotationsNewFile:
                await ExecuteAnnotationCommandAsync(cmd);
                break;
            case Cmd.ShowInFolder: if (tab != null) ShowInExplorer(tab.Path); break;
            case Cmd.CopyFilePath: if (tab != null) { CopyText(tab.Path); ShowToast(L.T("Chemin copié")); } break;

            // ---- defilement ----
            case Cmd.ScrollUp: _viewer.KeyScrollV(-1, layout?.LineHeight ?? LineStep); break;
            case Cmd.ScrollDown: _viewer.KeyScrollV(1, layout?.LineHeight ?? LineStep); break;
            case Cmd.ScrollLeft: _viewer.KeyScrollH(-1, LineStep); break;
            case Cmd.ScrollRight: _viewer.KeyScrollH(1, LineStep); break;
            case Cmd.ScrollUpHalfPage: _viewer.KeyScrollHalfPage(-1); break;
            case Cmd.ScrollDownHalfPage: _viewer.KeyScrollHalfPage(1); break;
            case Cmd.ScrollLeftPage: _viewer.ScrollBy(-(layout?.Viewport.W ?? 400), 0, false); break;
            case Cmd.ScrollRightPage: _viewer.ScrollBy(layout?.Viewport.W ?? 400, 0, false); break;
            case Cmd.ScrollUpPage: _viewer.KeyScrollPage(-1); break;
            case Cmd.ScrollDownPage: _viewer.KeyScrollPage(1); break;

            // ---- navigation ----
            case Cmd.GoToNextPage: _viewer.GoNext(); break;
            case Cmd.GoToPrevPage: _viewer.GoPrev(); break;
            case Cmd.GoToFirstPage: _viewer.GoFirst(); break;
            case Cmd.GoToLastPage: _viewer.GoLast(); break;
            case Cmd.GoToPage: await GoToPageDialogAsync(); break;
            case Cmd.NavigateBack: _viewer.Navigate(-1); break;
            case Cmd.NavigateForward: _viewer.Navigate(+1); break;

            // ---- zoom ----
            case Cmd.ZoomFitPage: _viewer.SetZoom(Z.FitPage); break;
            case Cmd.ZoomFitWidth: _viewer.SetZoom(Z.FitWidth); break;
            case Cmd.ZoomFitWidthAndContinuous: ChangeZoomLevel(Z.FitWidth, true); break;
            case Cmd.ZoomFitPageAndSinglePage: ChangeZoomLevel(Z.FitPage, false); break;
            case Cmd.ZoomFitContent: _viewer.SetZoom(Z.FitContent); break;
            case Cmd.ZoomActualSize: _viewer.SetZoom(100); break;
            case Cmd.ZoomIn: _viewer.ZoomStep(true); break;
            case Cmd.ZoomOut: _viewer.ZoomStep(false); break;
            case Cmd.ZoomCustom: await ZoomDialogAsync(); break;
            case Cmd.ToggleZoom:
                _viewer.SetZoom(layout!.ZoomVirtual == Z.FitPage ? Z.FitWidth : layout.ZoomVirtual == Z.FitWidth ? Z.FitContent : Z.FitPage);     // comme SumatraPDF (WindowTab::ToggleZoom)
                break;

            // ---- affichage ----
            case Cmd.SinglePageView: _viewer.SetArrangement(PageArrangement.Single, layout!.Continuous); break;
            case Cmd.FacingView: _viewer.SetArrangement(PageArrangement.Facing, layout!.Continuous); break;
            case Cmd.BookView: _viewer.SetArrangement(PageArrangement.Book, layout!.Continuous); break;
            case Cmd.ToggleContinuousView: _viewer.SetArrangement(layout!.Kind, !layout.Continuous); break;
            case Cmd.ToggleReadingDirection: _viewer.SetReadingDirection(!layout!.R2L); break;
            case Cmd.RotateLeft: _viewer.Rotate(-90); break;
            case Cmd.RotateRight: _viewer.Rotate(90); break;
            case Cmd.InvertColors: SetColorMode(Settings.Colors == ColorMode.Inverted ? ColorMode.Normal : ColorMode.Inverted); break;
            case Cmd.SepiaColors: SetColorMode(ColorMode.Sepia); break;
            case Cmd.NormalColors: SetColorMode(ColorMode.Normal); break;
            case Cmd.TogglePageInfo: _pageInfoVisible = !_pageInfoVisible; UpdateUi(); break;
            case Cmd.ToggleToolbar: Settings.ShowToolbar = !Settings.ShowToolbar; ApplySettings(); UpdateUi(); break;
            case Cmd.ToggleSidebar: SetSidebarVisible(!Settings.ShowSidebar); break;
            case Cmd.ShowToc: SelectSidebar(OutlineItem); break;
            case Cmd.ShowThumbnails: SelectSidebar(ThumbsItem); break;
            case Cmd.ShowFavorites: if (Settings.ShowHome && Settings.ShowFavoritesHome) OpenHomeTab(); else ShowToast(L.T("Les favoris sont désactivés dans les Paramètres.")); break;
            case Cmd.ToggleFullscreen: if (_fullscreen) ExitFullscreen(); else EnterFullscreen(); break;
            case Cmd.TogglePresentation: if (_presentation) ExitPresentation(); else EnterPresentation(); break;
            case Cmd.ToggleLinks:
                Settings.ShowLinks = !Settings.ShowLinks;
                foreach (TabViewItem ti in Tabs.TabItems.OfType<TabViewItem>()) if (ti.Tag is DocumentTab dt) dt.ShowLinks = Settings.ShowLinks;
                _viewer.InvalidateOverlays();
                UpdateUi();
                break;
            case Cmd.ToggleScrollbars:
                Settings.ShowScrollbars = !Settings.ShowScrollbars;
                ApplySettings();
                UpdateUi();
                break;

            // ---- recherche, selection ----
            case Cmd.FindFirst: FocusSearchBox(); break;
            case Cmd.FindNext: if (!string.IsNullOrEmpty(SearchBox.Text)) await FindAsync(true); else FocusSearchBox(); break;
            case Cmd.FindPrev: if (!string.IsNullOrEmpty(SearchBox.Text)) await FindAsync(false); else FocusSearchBox(); break;
            case Cmd.FindNextSel: case Cmd.FindPrevSel:
            {
                string selected = (await _viewer.GetSelectedTextAsync()).Trim();
                if (selected.Length > 300) selected = selected[..300];                  // tout selectionner puis F3 : pas de recherche d'un livre entier
                if (selected.Length > 0) SetSearchBoxText(SearchText.NormalizeNeedle(selected));   // plusieurs lignes : une seule phrase (la recherche passe les fins de ligne)
                await FindAsync(cmd == Cmd.FindNextSel);
                break;
            }
            case Cmd.SelectAll: _viewer.SelectAll(); break;
            case Cmd.CopySelection: await _viewer.CopySelectionAsync(); break;

            // ---- onglets ----
            case Cmd.NextTab: case Cmd.NextTabSmart: SelectTabOffset(+1); break;
            case Cmd.PrevTab: case Cmd.PrevTabSmart: SelectTabOffset(-1); break;
            case Cmd.MoveTabLeft: MoveTab(-1); break;
            case Cmd.MoveTabRight: MoveTab(+1); break;

            // ---- divers ----
            case Cmd.FavoriteToggle: ToggleFavorite(); break;
            case Cmd.CommandPalette: await ShowCommandPaletteAsync(); break;
            case Cmd.Settings: ToggleSettingsPage(); break;
            case Cmd.ShortcutsHelp: await ShowShortcutsAsync(); break;
            case Cmd.PresentationWhiteBackground: ToggleBlank(white: true); break;
            case Cmd.PresentationBlackBackground: ToggleBlank(white: false); break;
        }
    }

    private void SetColorMode(ColorMode mode)
    {
        Settings.Colors = mode;
        _viewer.SetColors(mode);
        UpdateUi();
        ShowToast(mode == ColorMode.Normal ? L.T("Couleurs normales") : mode == ColorMode.Inverted ? L.T("Couleurs inversées") : L.T("Sépia"));
    }

    private void SelectSidebar(SelectorBarItem item)
    {
        if (!Settings.ShowSidebar) SetSidebarVisible(true);
        SideBar.SelectedItem = item;
    }

    private void SelectTabOffset(int delta)
    {
        int n = Tabs.TabItems.Count;
        if (n == 0) return;
        Tabs.SelectedIndex = ((Tabs.SelectedIndex + delta) % n + n) % n;
    }

    private void MoveTab(int delta)
    {
        int i = Tabs.SelectedIndex, j = i + delta;
        if (i < 0 || j < 0 || j >= Tabs.TabItems.Count) return;
        object item = Tabs.TabItems[i];
        _reordering = true;               // le lecteur reste sur le meme onglet : pas de detachement / rechargement de la vue
        try
        {
            Tabs.TabItems.RemoveAt(i);
            Tabs.TabItems.Insert(j, item);
            Tabs.SelectedItem = item;
        }
        finally { _reordering = false; }
    }

    // =========================================================================
    //  FICHIERS : dossier, enregistrer sous, presse-papiers, impression
    // =========================================================================
    private async Task OpenSiblingAsync(int delta)
    {
        DocumentTab? tab = CurrentTab;
        if (tab == null) return;

        string? dir = IOPath.GetDirectoryName(tab.Path);
        if (dir == null) return;
        List<string> files = Directory.EnumerateFiles(dir).Where(IsSupported)
            .OrderBy(f => IOPath.GetFileName(f), NaturalComparer.Instance).ToList();
        int i = files.FindIndex(f => string.Equals(f, tab.Path, StringComparison.OrdinalIgnoreCase));
        int j = i + delta;
        if (i < 0 || j < 0 || j >= files.Count) { ShowToast(delta > 0 ? L.T("Dernier fichier du dossier") : L.T("Premier fichier du dossier")); return; }

        TabViewItem? old = Tabs.SelectedItem as TabViewItem;
        DocumentTab? opened = await OpenPathAsync(files[j]);
        if (opened != null && old != null) await CloseTabAsync(old);     // le fichier remplace l'onglet courant
    }

    private async Task SaveAsAsync()
    {
        DocumentTab? tab = CurrentTab;
        if (tab == null) return;

        string ext = IOPath.GetExtension(tab.Path);
        var picker = new FileSavePicker { SuggestedFileName = IOPath.GetFileNameWithoutExtension(tab.Path) };
        picker.FileTypeChoices.Add(ext.TrimStart('.').ToUpperInvariant() + " (" + ext + ")", new List<string> { ext });
        InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(this));

        Windows.Storage.StorageFile? file = await picker.PickSaveFileAsync();
        if (file == null) return;
        bool samePath = string.Equals(IOPath.GetFullPath(file.Path), IOPath.GetFullPath(tab.Path), StringComparison.OrdinalIgnoreCase);
        if (tab.AnnotsDirty && tab.Doc.SupportsAnnotations)
        {
            // Des annotations ne sont pas encore enregistrees : la copie du fichier d'origine les perdrait.
            if (samePath) { await SaveAnnotationsAsync(tab, toNewFile: false); return; }
            try
            {
                await Task.Run(() => tab.Doc.Save(file.Path, incremental: false));
                ShowToast(L.T("Enregistré avec les annotations : ") + file.Name);
            }
            catch (Exception ex) { await ShowMessageAsync(L.T("Enregistrement impossible"), ex.Message); }
            return;
        }
        if (samePath) return;                       // rien a faire : c'est deja ce fichier
        try
        {
            await Task.Run(() => File.Copy(tab.Path, file.Path, overwrite: true));
            ShowToast(L.T("Enregistré : ") + file.Name);
        }
        catch (Exception ex) { await ShowMessageAsync(L.T("Enregistrement impossible"), ex.Message); }
    }

    private static void CopyText(string text)
    {
        var package = new DataPackage { RequestedOperation = DataPackageOperation.Copy };
        package.SetText(text);
        Clipboard.SetContent(package);
        try { Clipboard.Flush(); }                  // sans Flush, le contenu disparait si l'application se ferme juste apres
        catch (Exception swallowed) { /* presse-papiers occupe : le contenu est quand meme copie */ Diag.Note("MainWindow.Commands:580", swallowed); }
    }

    private static void ShowInExplorer(string path)
    {
        try { Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true }); }
        catch (Exception swallowed) { Diag.Note("MainWindow.Commands:586", swallowed); }
    }

    private async Task PrintAsync()
    {
        DocumentTab? tab = CurrentTab;
        if (tab == null || _busy) return;

        PdfDocument doc = tab.Doc;
        int rotation = tab.Layout.Rotation;
        PrintJob? job = null;

        // Des maintenant : plus de commande, plus de rechargement automatique du fichier
        // (il fermerait le document que l'on est en train d'imprimer).
        SetBusy(true);
        try
        {
            // 1) Boite de dialogue Fluent (imprimante, pages, copies, apercu...)
            PrintRequest? request = await ShowPrintDialogAsync(doc, tab.Layout.DisplayPageNo(), rotation);
            if (request == null) return;

            Settings.LastPrinter = request.Printer;
            _data.Save();

            // 2) Contexte d'impression GDI de l'imprimante choisie.
            ShowStatus(L.T("Connexion à l'imprimante…"));
            List<int[]> sheets = PrintLogic.BuildSheets(request.Pages, request.PagesPerSheet, request.Reverse, request.Copies, request.Collate);
            job = await Task.Run(() =>
            {
                byte[]? devMode = request.DevMode == null ? null : PrinterApi.Validate(request.Printer, request.DevMode);
                return PdfPrinter.CreateJob(request.Printer, devMode, sheets, request.Fit, request.ScalePercent,
                                            request.PagesPerSheet, request.Border, request.Gray, request.AutoRotate, request.MarginMm);
            });

            // 3) Impression sur un thread de fond.
            PrintJob current = job;
            int total = sheets.Count;
            var progress = new Progress<int>(n => ShowStatus(L.F($"Impression : feuille {n} / {total}…")));
            await Task.Run(() => PdfPrinter.Print(current, doc, rotation, progress));
            ShowStatus(L.T("Impression terminée"));
            ShowToast(total == 1 ? L.T("1 feuille envoyée à l'imprimante") : L.F($"{total} feuilles envoyées à l'imprimante"));
        }
        catch (OperationCanceledException)
        {
            ShowStatus(L.T("Impression annulée"));
        }
        catch (Exception ex)
        {
            ShowStatus(L.T("L'impression a échoué"));
            await ShowMessageAsync(L.T("Erreur d'impression"), ex.Message);
        }
        finally
        {
            job?.Dispose();      // DeleteDC(hdc)
            SetBusy(false);
            RequestTrim();
        }
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        Toolbar.IsHitTestVisible = !busy;
        MenuBarHost.IsHitTestVisible = !busy;
        Toolbar.Opacity = busy ? 0.5 : 1.0;
        Tabs.IsEnabled = !busy;
        SidePanel.IsHitTestVisible = !busy;
        SidePanel.Opacity = busy ? 0.5 : 1.0;
        UpdateUi();
    }

    // =========================================================================
    //  PLEIN ECRAN ET PRESENTATION
    // =========================================================================
    private void HideChrome()
    {
        _savedChrome = (TitleRow.Visibility, Toolbar.Visibility, StatusBar.Visibility, Settings.ShowSidebar);
        TitleRow.Visibility = Visibility.Collapsed;
        Toolbar.Visibility = Visibility.Collapsed;
        MenuBarHost.Visibility = Visibility.Collapsed;
        StatusBar.Visibility = Visibility.Collapsed;
        SidebarColumn.Width = new GridLength(0);
        SidePanel.Visibility = Visibility.Collapsed;
    }

    private void RestoreChrome()
    {
        TitleRow.Visibility = _savedChrome.Title;
        Toolbar.Visibility = _savedChrome.Toolbar;
        MenuBarHost.Visibility = Settings.ShowMenuBar ? Visibility.Visible : Visibility.Collapsed;
        StatusBar.Visibility = _savedChrome.Status;
        SetSidebarVisible(_savedChrome.Sidebar);
    }

    private void EnterFullscreen()
    {
        if (_fullscreen || CurrentTab == null) return;
        _fullscreen = true;
        HideChrome();
        AppWindow.SetPresenter(AppWindowPresenterKind.FullScreen);
        ShowToast(L.T("Plein écran : Échap ou F11 pour quitter"));
    }

    private void ExitFullscreen()
    {
        if (_presentation) { ExitPresentation(); return; }
        if (!_fullscreen) return;
        _fullscreen = false;
        AppWindow.SetPresenter(AppWindowPresenterKind.Default);
        RestoreChrome();
    }

    private void EnterPresentation()
    {
        DocumentTab? tab = CurrentTab;
        if (_presentation || tab == null) return;

        PageLayout layout = tab.Layout;
        _savedView = (layout.Kind, layout.Continuous, layout.ZoomVirtual);
        if (!_fullscreen) { _fullscreen = true; HideChrome(); AppWindow.SetPresenter(AppWindowPresenterKind.FullScreen); }
        _presentation = true;

        ViewerCard.Background = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 0, 0, 0));
        ViewerCard.BorderThickness = new Thickness(0);
        ViewerCard.CornerRadius = new CornerRadius(0);
        PageScroll.VerticalScrollBarVisibility = ScrollBarVisibility.Hidden;
        PageScroll.HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden;

        _viewer.Presentation = true;
        _viewer.SetPresentationLayout(true);
        _viewer.SetArrangement(PageArrangement.Single, false);
        _viewer.SetZoom(Z.FitPage);
    }

    private void ExitPresentation()
    {
        if (!_presentation) return;
        _presentation = false;
        _viewer.Presentation = false;
        BlankCover.Visibility = Visibility.Collapsed;

        ViewerCard.Background = ViewerCardBrush();
        ViewerCard.BorderThickness = new Thickness(1, 1, 0, 0);
        ViewerCard.CornerRadius = new CornerRadius(8, 0, 0, 0);

        _fullscreen = false;
        AppWindow.SetPresenter(AppWindowPresenterKind.Default);
        RestoreChrome();
        ApplySettings();

        _viewer.SetPresentationLayout(false);
        _viewer.SetArrangement(_savedView.Kind, _savedView.Continuous);
        _viewer.SetZoom(_savedView.Zoom);
    }

    private bool HandlePresentationKey(int key, Mod mods)
    {
        // Ecran blanc / noir affiche : toute touche (hors W, B, point, Echap, Q) revient au document, sans tourner la page derriere le masque.
        if (BlankCover.Visibility == Visibility.Visible && key is not (27 or 'Q' or 'W' or 'B' or 190))
        {
            BlankCover.Visibility = Visibility.Collapsed;
            return true;
        }
        switch (key)
        {
            case 27: case 'Q': ExitPresentation(); return true;                                     // Echap, Q
            case 37: case 38: case 33: case 8: case 'P': case 'K': _viewer.GoPrev(); return true;     // <- ^ PgPrec Retour P K
            case 39: case 40: case 34: case 32: case 13: case 'N': case 'J': _viewer.GoNext(); return true;
            case 36: _viewer.GoFirst(); return true;
            case 35: _viewer.GoLast(); return true;
            case 'W': ToggleBlank(white: true); return true;
            case 190: case 'B': ToggleBlank(white: false); return true;
            case 116: ExitPresentation(); return true;                                             // F5
        }
        return false;
    }

    /// <summary>Ecran blanc ou noir pendant une presentation ; un second appui revient au document.</summary>
    private void ToggleBlank(bool white)
    {
        var color = white ? Windows.UI.Color.FromArgb(255, 255, 255, 255) : Windows.UI.Color.FromArgb(255, 0, 0, 0);
        bool sameShown = BlankCover.Visibility == Visibility.Visible &&
                         BlankCover.Background is SolidColorBrush b && b.Color == color;
        BlankCover.Background = new SolidColorBrush(color);
        BlankCover.Visibility = sameShown ? Visibility.Collapsed : Visibility.Visible;
    }
}
