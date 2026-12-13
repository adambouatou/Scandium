// =============================================================================
//  MainWindow.Toolbar.cs - boutons de la barre d'outils masquables + barre de menus
// =============================================================================
using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Scandium;

public sealed partial class MainWindow
{
    /// <summary>Elements XAML de chaque bouton masquable (les identifiants sont ceux de ToolbarLayout.Items).</summary>
    private Dictionary<string, FrameworkElement[]> ToolbarElements() => new()
    {
        ["sidebar"] = new FrameworkElement[] { SidebarToggle },
        ["open"] = new FrameworkElement[] { OpenButton },
        ["first"] = new FrameworkElement[] { FirstButton },
        ["prev"] = new FrameworkElement[] { PrevButton },
        ["pagebox"] = new FrameworkElement[] { PageBox, PageCountText },
        ["next"] = new FrameworkElement[] { NextButton },
        ["last"] = new FrameworkElement[] { LastButton },
        ["search"] = new FrameworkElement[] { SearchBox, MatchCaseToggle, SearchPrevButton, SearchNextButton, SearchInfo },
        ["zoomout"] = new FrameworkElement[] { ZoomOutButton },
        ["zoom"] = new FrameworkElement[] { ZoomButton },
        ["zoomin"] = new FrameworkElement[] { ZoomInButton },
        ["layout"] = new FrameworkElement[] { LayoutButton },
        ["fitwidth"] = new FrameworkElement[] { FitWidthButton },
        ["fitpage"] = new FrameworkElement[] { FitPageButton },
        ["rotate"] = new FrameworkElement[] { RotateButton },
        ["colors"] = new FrameworkElement[] { ColorsButton },
        ["annot"] = new FrameworkElement[] { AnnotButton },
        ["fullscreen"] = new FrameworkElement[] { FullScreenButton },
        ["favorite"] = new FrameworkElement[] { FavoriteButton },
        ["print"] = new FrameworkElement[] { PrintButton },
    };

    private bool ToolHidden(string id) => ToolbarLayout.IsHidden(Settings.HiddenToolbarItems, id);

    /// <summary>Masque / affiche les boutons selon les reglages, puis recalcule les separateurs.</summary>
    private void ApplyToolbarButtons()
    {
        try
        {
            foreach (var kv in ToolbarElements())
            {
                bool hidden = ToolHidden(kv.Key);
                foreach (FrameworkElement el in kv.Value)
                {
                    // Precedent / suivant de la recherche : visibles seulement pendant une recherche (UpdateUi s'en charge).
                    if (kv.Key == "search" && (el == SearchPrevButton || el == SearchNextButton))
                    {
                        if (hidden) el.Visibility = Visibility.Collapsed;
                        continue;
                    }
                    el.Visibility = hidden ? Visibility.Collapsed : Visibility.Visible;
                }
            }
            // Barre de menus affichee : elle contient deja toutes les commandes, le bouton « ... » est retire.
            MainMenuButton.Visibility = Settings.ShowMenuBar ? Visibility.Collapsed : Visibility.Visible;
            UpdateToolbarDividers();
        }
        catch (Exception ex) { CrashLog.Write(L.T("Erreur boutons de la barre d'outils (ignorée)"), ex); }
    }

    /// <summary>Un separateur n'est affiche que s'il y a des boutons visibles de chaque cote.</summary>
    private void UpdateToolbarDividers()
    {
        UIElementCollection kids = ToolbarItemsPanel.Children;
        var info = new List<(bool IsDivider, bool Visible)>();
        foreach (UIElement k in kids)
        {
            bool divider = k is Border b && ReferenceEquals(b.Style, RootGrid.Resources["Divider"]);
            info.Add((divider, !divider && k.Visibility == Visibility.Visible));
        }
        // Les boutons de recherche precedent/suivant changent selon la recherche : ils ne comptent pas (la zone de recherche suffit).
        bool[] show = ToolbarLayout.DividerVisibility(info);
        for (int i = 0; i < kids.Count; i++)
            if (info[i].IsDivider) kids[i].Visibility = show[i] ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>
    /// Plus aucun glisser-déposer Windows pour les onglets (il écrivait « Déplacer » dans la langue de Windows) :
    /// on coupe tout ce que le TabView pourrait encore démarrer, y compris la liste interne des onglets.
    /// </summary>
    private ListViewBase? _tabList;
    private bool _tabListHooked;
    private readonly HashSet<TabViewItem> _dragLockedTabs = new();

    /// <summary>Un onglet ne lance jamais le glisser-deposer de Windows (icone "interdit" + "Deplacer") : le glisser est gere par l'application.</summary>
    private void LockTabDrag(TabViewItem item)
    {
        try
        {
            item.CanDrag = false;
            if (_dragLockedTabs.Add(item)) item.DragStarting += (_, e) => e.Cancel = true;
        }
        catch (Exception) { }
    }

    private void DisableNativeTabDrag()
    {
        try
        {
            Tabs.CanDragTabs = false; Tabs.CanReorderTabs = false; Tabs.AllowDrop = false;
            foreach (TabViewItem ti in Tabs.TabItems.OfType<TabViewItem>()) LockTabDrag(ti);     // y compris Accueil et Parametres
            _tabList ??= FindDescendant<ListViewBase>(Tabs);      // liste interne des onglets (modele applique apres le chargement)
            if (_tabList != null)
            {
                _tabList.CanDragItems = false; _tabList.CanReorderItems = false; _tabList.AllowDrop = false;
                if (!_tabListHooked) { _tabList.DragItemsStarting += (_, e) => e.Cancel = true; _tabListHooked = true; }
            }
        }
        catch (Exception ex) { CrashLog.Write(L.T("Erreur glisser des onglets (ignorée)"), ex); }
    }

    private static T? FindDescendant<T>(DependencyObject root) where T : DependencyObject
    {
        int n = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < n; i++)
        {
            DependencyObject c = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(root, i);
            if (c is T t) return t;
            T? r = FindDescendant<T>(c);
            if (r != null) return r;
        }
        return null;
    }

    // =========================================================================
    //  BARRE DE MENUS : un menu par groupe de commandes (memes noms, memes raccourcis affiches que la palette Ctrl+K)
    // =========================================================================
    private void BuildAppMenuBar()
    {
        try
        {
            string[] skip = { L.T("Défilement"), L.T("Présentation") };
            AppMenuBar.Items.Clear();
            foreach (IGrouping<string, CommandDef> group in Commands.All.Where(c => !skip.Contains(c.Group)).GroupBy(c => c.Group))
            {
                var menu = new MenuBarItem { Title = group.Key };
                foreach (CommandDef def in group)
                {
                    var item = new MenuFlyoutItem { Text = def.Name };
                    string sc = Commands.ShortcutText(def.Id);
                    if (sc.Length > 0) item.KeyboardAcceleratorTextOverride = sc;
                    Cmd id = def.Id;
                    item.Click += (_, _) => { if (CanExecute(id)) Execute(id); };
                    _menuCmdItems.Add((item, id));
                    menu.Items.Add(item);
                }
                AppMenuBar.Items.Add(menu);
            }
        }
        catch (Exception ex) { CrashLog.Write(L.T("Erreur barre de menus (ignorée)"), ex); }
    }
}
