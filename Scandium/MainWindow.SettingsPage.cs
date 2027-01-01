// =============================================================================
//  MainWindow.SettingsPage.cs  -  page "Parametres" (comme le Bloc-notes de Windows 11)
//    - une vraie page (fleche de retour, grand titre, cartes) et non plus une boite de dialogue ;
//    - les reglages s'appliquent tout de suite et sont enregistres (pas de bouton "Enregistrer") ;
//    - a droite : "A propos de cette application".
//  Echap, la fleche de retour ou un clic sur un onglet ferment la page.
// =============================================================================
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using IOPath = System.IO.Path;

namespace Scandium;

public sealed partial class MainWindow
{
    private const string SettingsTag = "settings";
    private bool _themeChanged;
    private bool _languageChanged;      // langue modifiee : le bouton "Redémarrer" reste affiche meme si la page est reconstruite
    private InfoBar? _settingsToast;      // message affiche PAR-DESSUS la page Paramètres (le message habituel est dessous)

    /// <summary>Vrai quand l'onglet "Paramètres" est l'onglet affiche.</summary>
    private bool _settingsOpen => Tabs.SelectedItem is TabViewItem t && t.Tag is string s && s == SettingsTag;

    private TabViewItem? SettingsTab =>
        Tabs.TabItems.OfType<TabViewItem>().FirstOrDefault(t => t.Tag is string s && s == SettingsTag);

    private void ToggleSettingsPage()
    {
        if (_settingsOpen) CloseSettingsPage(); else OpenSettingsPage();
    }

    /// <summary>Les paramètres sont un onglet à part entière (comme "Nouvel onglet") : on le crée ou on le sélectionne.</summary>
    private void OpenSettingsPage()
    {
        TabViewItem? tab = SettingsTab;
        if (tab == null)
        {
            tab = new TabViewItem { Header = L.T("Paramètres"), Tag = SettingsTag, IconSource = new FontIconSource { Glyph = "\uE713" } };
            var menu = new MenuFlyout();
            var close = new MenuFlyoutItem { Text = L.T("Fermer") };
            TabViewItem created = tab;
            close.Click += (_, _) => _ = CloseTabAsync(created);
            menu.Items.Add(close);
            tab.ContextFlyout = menu;
            LockTabDrag(tab);
            Tabs.TabItems.Add(tab);
        }
        Tabs.SelectedItem = tab;
        SyncSettingsHost();
    }

    private void CloseSettingsPage()
    {
        TabViewItem? tab = SettingsTab;
        if (tab != null) _ = CloseTabAsync(tab);
    }

    /// <summary>Affiche la page quand l'onglet Paramètres est sélectionné, la masque sinon (son contenu est conservé).</summary>
    private void SyncSettingsHost()
    {
        bool want = _settingsOpen;
        if (want && SettingsHost.Visibility != Visibility.Visible)
        {
            // On reconstruit a chaque affichage : un reglage change entre-temps (F8, F12, menus...) ne doit pas apparaitre avec son ancienne valeur.
            SettingsHost.Children.Clear();
            SettingsHost.Children.Add(BuildSettingsContent());
            SettingsHost.Visibility = Visibility.Visible;
            Title = L.T("Paramètres") + " – Scandium";
            // Le focus quitte le document cache : sinon les fleches / PageBas feraient defiler la page derriere les parametres.
            if (SettingsHost.Children[0] is Grid g && g.Children[0] is StackPanel hp && hp.Children[0] is Button b) b.Focus(FocusState.Programmatic);
        }
        else if (want) Title = L.T("Paramètres") + " – Scandium";
        else if (!want && SettingsHost.Visibility == Visibility.Visible)
        {
            SettingsHost.Visibility = Visibility.Collapsed;
            _data.Save();
        }
    }

    /// <summary>L'onglet Paramètres vient d'etre ferme : on libere la page et on enregistre.</summary>
    private void OnSettingsTabClosed()
    {
        SettingsHost.Visibility = Visibility.Collapsed;
        SettingsHost.Children.Clear();
        _settingsToast = null;
        _data.Save();
    }

    /// <summary>Applique un reglage modifie dans la page : prise en compte immediate + enregistrement.</summary>
    private void CommitSetting(bool refreshHome = false)
    {
        ApplySettings();
        if (refreshHome) RefreshHome();
        UpdateUi();
        _data.Save();
    }

    // ---- constructeurs d'elements ---------------------------------------------------
    private Style St(string key) => (Style)RootGrid.Resources[key];

    private static FontIcon Glyph(string glyph, double size = 18) => new()
    {
        Glyph = glyph, FontSize = size, FontFamily = new Microsoft.UI.Xaml.Media.FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets")
    };

    private Border Card(string glyph, string title, string? description, FrameworkElement control)
    {
        var grid = new Grid { ColumnSpacing = 16 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        FontIcon icon = Glyph(glyph);
        icon.VerticalAlignment = VerticalAlignment.Center;
        icon.Width = 24;
        grid.Children.Add(icon);

        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 1 };
        texts.Children.Add(new TextBlock { Text = title, TextWrapping = TextWrapping.Wrap });
        if (!string.IsNullOrEmpty(description))
            texts.Children.Add(new TextBlock { Text = description, Style = St("SecondaryText"), FontSize = 12 });
        Grid.SetColumn(texts, 1);
        grid.Children.Add(texts);

        control.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(control, 2);
        grid.Children.Add(control);

        return new Border { Style = St("SettingCard"), Child = grid };
    }

    private static ComboBox Combo(string[] items, int selected, double minWidth = 220)
    {
        var c = new ComboBox { MinWidth = minWidth };
        foreach (string i in items) c.Items.Add(i);
        c.SelectedIndex = Math.Clamp(selected, 0, items.Length - 1);
        return c;
    }

    private static ToggleSwitch Toggle(bool on) =>
        new() { IsOn = on, OnContent = L.T("Activé"), OffContent = L.T("Désactivé"), MinWidth = 0 };

    private TextBlock SectionTitle(string text) =>
        new() { Text = text, Margin = new Thickness(2, 14, 0, 2), Style = BodyStrongStyle };

    // ---- contenu ----------------------------------------------------------------------
    private FrameworkElement BuildSettingsContent()
    {
        AppSettings s = Settings;

        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        // En-tete : fleche de retour + grand titre
        var header = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(16, 12, 16, 0) };
        var back = new Button { Content = Glyph("\uE72B", 14), Width = 40, Height = 34, Padding = new Thickness(0), VerticalAlignment = VerticalAlignment.Center };
        ToolTipService.SetToolTip(back, L.T("Retour (Échap)"));
        AutomationProperties_SetName(back, L.T("Retour"));
        back.Click += (_, _) => CloseSettingsPage();
        header.Children.Add(back);
        root.Children.Add(header);

        var body = new Grid { Margin = new Thickness(64, 8, 64, 32), ColumnSpacing = 56, MaxWidth = 1280, HorizontalAlignment = HorizontalAlignment.Left };
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 380 });
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(340) });

        var scroll = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        Grid.SetRow(scroll, 1);
        root.Children.Add(scroll);

        // ----- colonne de gauche : les reglages, par rubriques -----
        var left = new StackPanel { Spacing = 4 };
        left.Children.Add(new TextBlock { Text = L.T("Paramètres"), Style = Res<Style>("TitleLargeTextBlockStyle", null!), FontSize = 40, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 8) });
        body.Children.Add(left);

        TextBlock Section(string name, string description)
        {
            var title = SectionTitle(name);
            title.FontSize = 20;
            title.Margin = new Thickness(2, 22, 0, 0);
            left.Children.Add(title);
            var desc = new TextBlock { Text = description, Style = St("SecondaryText"), Margin = new Thickness(2, 0, 0, 6) };
            left.Children.Add(desc);
            return title;
        }

        // 1. Général
        Section(L.T("Général"), L.T("Langue et apparence de l'application."));

        // Theme : "Sombre" = theme sombre de Windows (comme si Windows etait en mode sombre), "Clair" = theme clair, "Suivre Windows" = reglage de Windows.
        var theme = Combo(new[] { L.T("Suivre Windows"), L.T("Clair"), L.T("Sombre") }, s.Theme == "Light" ? 1 : s.Theme == "Dark" ? 2 : 0, 160);
        var themeRestart = new Button { Content = L.T("Redémarrer"), Visibility = _themeChanged ? Visibility.Visible : Visibility.Collapsed };
        ToolTipService.SetToolTip(themeRestart, L.T("Redémarrer pour appliquer le thème partout (menus, infobulles)"));
        theme.SelectionChanged += (_, _) =>
        {
            s.Theme = theme.SelectedIndex == 1 ? "Light" : theme.SelectedIndex == 2 ? "Dark" : "System";
            _data.Save();
            RootGrid.RequestedTheme = s.Theme switch { "Light" => ElementTheme.Light, "Dark" => ElementTheme.Dark, _ => ElementTheme.Default };   // la fenetre change tout de suite
            _themeChanged = true;
            themeRestart.Visibility = Visibility.Visible;
            ShowToast(L.T("Thème appliqué ; redémarrez pour que les menus et infobulles le suivent aussi."));
        };
        themeRestart.Click += (_, _) =>
        {
            _restartWith = Tabs.TabItems.OfType<TabViewItem>().Select(t => t.Tag).OfType<DocumentTab>().Select(t => t.Path).ToList();
            Close();
        };
        left.Children.Add(Card("\uE790", L.T("Apparence"), L.T("Mode clair ou sombre, ou celui de Windows"), new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { themeRestart, theme } }));

        var langs = L.Languages;
        string[] langNames = new[] { L.T("Automatique (Windows)") }.Concat(langs.Select(l => l.Name)).ToArray();
        int curLang = s.Language == "Auto" ? 0 : Array.FindIndex(langs, l => l.Code == s.Language) + 1;
        var lang = Combo(langNames, curLang);
        var restart = new Button { Content = L.T("Redémarrer"), Visibility = _languageChanged ? Visibility.Visible : Visibility.Collapsed };
        ToolTipService.SetToolTip(restart, L.T("Redémarrer pour appliquer la langue"));
        lang.SelectionChanged += (_, _) =>
        {
            int i2 = Math.Max(0, lang.SelectedIndex);
            s.Language = i2 == 0 ? "Auto" : langs[i2 - 1].Code;
            _data.Save();
            _languageChanged = true;
            restart.Visibility = Visibility.Visible;
            ShowToast(L.T("La langue sera appliquée au prochain démarrage."));
        };
        restart.Click += (_, _) =>
        {
            _restartWith = Tabs.TabItems.OfType<TabViewItem>().Select(t => t.Tag).OfType<DocumentTab>().Select(t => t.Path).ToList();
            Close();         // passe par la question "enregistrer les annotations ?" ; la relance se fait a la fermeture
        };
        left.Children.Add(Card("\uE774", L.T("Langue"), L.T("Langue des menus et des messages, appliquée au redémarrage"),
            new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { lang, restart } }));

        // 2. Interface : ce qui est affiche autour du document
        Section(L.T("Interface"), L.T("Choisissez les éléments affichés autour du document."));
        var menubar = Toggle(s.ShowMenuBar);
        menubar.Toggled += (_, _) => { s.ShowMenuBar = menubar.IsOn; CommitSetting(); };
        left.Children.Add(Card("\uE700", L.T("Barre de menus"), L.T("Menus Fichier, Affichage, Navigation… sous les onglets ; remplace le bouton « … » de la barre d'outils"), menubar));

        var toolbarOn = Toggle(s.ShowToolbar);
        toolbarOn.Toggled += (_, _) => { s.ShowToolbar = toolbarOn.IsOn; CommitSetting(); };
        left.Children.Add(Card("\uEC7A", L.T("Barre d'outils"), L.T("Boutons d'accès rapide au-dessus du document (F8)"), toolbarOn));

        // 3. Boutons de la barre d'outils
        Section(L.T("Boutons de la barre d'outils"), L.T("Décochez un bouton pour le masquer. Ses raccourcis restent actifs et le menu « … » (ou la barre de menus) donne accès à toutes les commandes."));
        var buttonsPanel = new StackPanel { Spacing = 6 };
        var checks = new List<CheckBox>();
        foreach (IGrouping<string, ToolbarItemDef> group in ToolbarLayout.Items.GroupBy(t => t.Group))
        {
            buttonsPanel.Children.Add(new TextBlock { Text = group.Key, Style = BodyStrongStyle, Margin = new Thickness(0, 6, 0, 0) });
            var wrap = new VariableSizedWrapGrid { Orientation = Orientation.Horizontal, ItemWidth = 210, ItemHeight = 34 };
            foreach (ToolbarItemDef def in group)
            {
                var cb = new CheckBox { Content = def.Name, IsChecked = !ToolHidden(def.Id), Tag = def.Id, MinWidth = 0 };
                cb.Click += (_, _) =>
                {
                    var hidden = s.HiddenToolbarItems;
                    string id = (string)cb.Tag;
                    hidden.RemoveAll(h => h == id);
                    if (cb.IsChecked != true) hidden.Add(id);
                    CommitSetting();
                };
                checks.Add(cb);
                wrap.Children.Add(cb);
            }
            buttonsPanel.Children.Add(wrap);
        }
        var showAll = new Button { Content = L.T("Tout afficher") };
        showAll.Click += (_, _) =>
        {
            s.HiddenToolbarItems.Clear();
            foreach (CheckBox cb in checks) cb.IsChecked = true;
            CommitSetting();
        };
        var hideAll = new Button { Content = L.T("Tout masquer") };
        hideAll.Click += (_, _) =>
        {
            s.HiddenToolbarItems.Clear();
            s.HiddenToolbarItems.AddRange(ToolbarLayout.Items.Select(t => t.Id));
            foreach (CheckBox cb in checks) cb.IsChecked = false;
            CommitSetting();
        };
        buttonsPanel.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 8, 0, 0), Children = { showAll, hideAll } });
        left.Children.Add(new Border { Style = St("SettingCard"), Child = buttonsPanel });

        // 4. Affichage des documents
        Section(L.T("Ouverture des documents"), L.T("Réglages appliqués à la première ouverture ; ensuite, chaque document garde sa page, son zoom et son affichage."));
        var layout = Combo(new[] { L.T("Automatique"), L.T("Une page"), L.T("Deux pages"), L.T("Livre"), L.T("Continu"), L.T("Continu, deux pages"), L.T("Continu, livre") }, (int)s.DefaultDisplay);
        layout.SelectionChanged += (_, _) => { s.DefaultDisplay = (DisplayChoice)Math.Max(0, layout.SelectedIndex); _data.Save(); };
        left.Children.Add(Card("\uE7C3", L.T("Mode d'affichage"), L.T("Disposition des pages à l'ouverture"), layout));

        string[] zoomNames = { L.T("Ajuster à la page"), L.T("Ajuster à la largeur"), L.T("Ajuster au contenu"), "100 %", "125 %", "150 %", "200 %" };
        double[] zoomValues = { Z.FitPage, Z.FitWidth, Z.FitContent, 100, 125, 150, 200 };
        int zi = Array.IndexOf(zoomValues, s.DefaultZoom);
        var zoom = Combo(zoomNames, zi < 0 ? 0 : zi);
        zoom.SelectionChanged += (_, _) => { s.DefaultZoom = zoomValues[Math.Max(0, zoom.SelectedIndex)]; _data.Save(); };
        left.Children.Add(Card("\uE8A3", L.T("Zoom"), L.T("Niveau de zoom à l'ouverture"), zoom));

        var inTab = Toggle(s.OpenInNewTab);
        inTab.Toggled += (_, _) => { s.OpenInNewTab = inTab.IsOn; _data.Save(); };
        left.Children.Add(Card("\uE8A7", L.T("Ouvrir dans un nouvel onglet"), L.T("Activé : un fichier s'ouvre dans un nouvel onglet. Désactivé : dans une nouvelle fenêtre"), inTab));

        // 5. Page d'accueil
        Section(L.T("Page d'accueil"), L.T("L'onglet Accueil s'ouvre avec le bouton « + » (Ctrl+T)."));
        var showHome = Toggle(s.ShowHome);
        var showRecent = Toggle(s.ShowRecent);
        var showFav = Toggle(s.ShowFavoritesHome);
        bool syncing = false;      // vrai pendant un changement d'affichage fait par le programme (rien n'est enregistre)
        // Sans page d'accueil, les deux interrupteurs s'affichent « Desactive » et sont grises ; leur vrai reglage est conserve
        // et reapparait des que la page d'accueil est reactivee.
        void SyncHomeToggles()
        {
            syncing = true;
            showRecent.IsOn = s.ShowHome && s.ShowRecent;
            showFav.IsOn = s.ShowHome && s.ShowFavoritesHome;
            showRecent.IsEnabled = showFav.IsEnabled = s.ShowHome;
            syncing = false;
        }
        SyncHomeToggles();
        showHome.Toggled += (_, _) =>
        {
            s.ShowHome = showHome.IsOn;
            SyncHomeToggles();
            if (!s.ShowHome)
            {
                foreach (TabViewItem t in Tabs.TabItems.OfType<TabViewItem>().Where(t => t.Tag is string h && h == HomeTag).ToList())
                    if (Tabs.TabItems.Count > 1) Tabs.TabItems.Remove(t);
            }
            CommitSetting(refreshHome: true);
        };
        showRecent.Toggled += (_, _) => { if (syncing) return; s.ShowRecent = showRecent.IsOn; CommitSetting(refreshHome: true); };
        showFav.Toggled += (_, _) => { if (syncing) return; s.ShowFavoritesHome = showFav.IsOn; CommitSetting(refreshHome: true); };
        left.Children.Add(Card("\uE80F", L.T("Utiliser la page d'accueil"), L.T("Désactivée, le bouton « + » disparaît et Ctrl+T ne fait rien"), showHome));
        left.Children.Add(Card("\uE81C", L.T("Fichiers récents"), L.T("Section « Récemment ouverts » de la page d'accueil"), showRecent));
        left.Children.Add(Card("\uE734", L.T("Favoris"), L.T("Section « Favoris » de la page d'accueil"), showFav));

        // 6. Au lancement
        Section(L.T("Au lancement"), L.T("Ce que Scandium restaure au démarrage."));
        var remember = Toggle(s.RememberState);
        remember.Toggled += (_, _) => { s.RememberState = remember.IsOn; _data.Save(); };
        left.Children.Add(Card("\uE768", L.T("Reprendre la lecture"), L.T("Rouvre chaque document à sa dernière page, avec son zoom et son affichage"), remember));
        var session = Toggle(s.RestoreSession);
        session.Toggled += (_, _) => { s.RestoreSession = session.IsOn; _data.Save(); };
        left.Children.Add(Card("\uE8A7", L.T("Rouvrir les onglets"), L.T("Restaure les documents ouverts lors de la dernière session"), session));

        // 7. Clavier
        Section(L.T("Clavier"), L.T("Tous les raccourcis sont aussi accessibles dans la palette de commandes (Ctrl+K)."));
        var keys = new Button { Content = L.T("Afficher") };
        keys.Click += (_, _) => _ = ShowShortcutsAsync();
        left.Children.Add(Card("\uE765", L.T("Raccourcis clavier"), L.T("Afficher la liste complète"), keys));

        // ----- colonne de droite : a propos -----
        Version? v = typeof(MainWindow).Assembly.GetName().Version;
        string version = v == null ? "0.1" : v.Revision > 0 ? $"{v.Major}.{v.Minor}.{Math.Max(0, v.Build)}.{v.Revision}" : v.Build > 0 ? $"{v.Major}.{v.Minor}.{v.Build}" : $"{v.Major}.{v.Minor}";

        var right = new StackPanel { Spacing = 10, Margin = new Thickness(0, 76, 0, 0) };
        Grid.SetColumn(right, 1);
        body.Children.Add(right);

        var brand = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Margin = new Thickness(0, 0, 0, 6) };
        var logo = new Image { Width = 48, Height = 48 };
        try { logo.Source = new BitmapImage(AssetUri("scandium-128.png")); } catch (Exception swallowed) { Diag.Note("MainWindow.SettingsPage:368", swallowed); }
        brand.Children.Add(logo);
        brand.Children.Add(new TextBlock { Text = L.T("À propos de Scandium"), Style = BodyStrongStyle, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, MaxWidth = 250 });
        right.Children.Add(brand);

        right.Children.Add(new TextBlock { Text = L.F($"Scandium {version}"), TextWrapping = TextWrapping.Wrap });
        right.Children.Add(new TextBlock { Text = L.T("Lecteur PDF rapide et léger : affichage MuPDF 1.28.7, impression Windows (GDI)."), Style = St("SecondaryText") });

        var shortcutsBtn = new Button { Content = L.T("Raccourcis clavier"), Margin = new Thickness(0, 8, 0, 0) };
        shortcutsBtn.Click += (_, _) => _ = ShowShortcutsAsync();
        var dataBtn = new Button { Content = L.T("Ouvrir le dossier des données") };
        dataBtn.Click += (_, _) =>
        {
            try
            {
                string dir = IOPath.GetDirectoryName(_data.FilePath) ?? "";
                if (Directory.Exists(dir)) Process.Start(new ProcessStartInfo("explorer.exe", $"\"{dir}\"") { UseShellExecute = true });
            }
            catch (Exception ex) { ShowToast(L.T("Impossible d'ouvrir le dossier : ") + ex.Message); }
        };
        right.Children.Add(shortcutsBtn);
        right.Children.Add(dataBtn);

        _settingsToast = new InfoBar { IsOpen = false, Severity = InfoBarSeverity.Informational, IsClosable = true,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(16), MaxWidth = 520 };
        // Fond acrylique dense du theme : assigne ici puis re-assigne quand le theme change (pas de ThemeResource possible en code).
        InfoBar st = _settingsToast;
        void ApplyToastBackground() => st.Background = ThemeBrush("ScandiumNotifBackground", st.ActualTheme == ElementTheme.Dark, new Microsoft.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb(255, 43, 43, 43)));
        ApplyToastBackground();
        st.ActualThemeChanged += (_, _) => ApplyToastBackground();
        Grid.SetRowSpan(_settingsToast, 2);
        root.Children.Add(_settingsToast);

        return root;
    }

    private static void AutomationProperties_SetName(DependencyObject o, string name) =>
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(o, name);
}
