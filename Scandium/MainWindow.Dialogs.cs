// =============================================================================
//  MainWindow.Dialogs.cs  -  fenetre principale (3/3) : boites de dialogue
//  mot de passe, aller a la page, zoom personnalise, proprietes du document,
//  parametres, raccourcis clavier, palette de commandes (Ctrl+K).
// =============================================================================
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using IOPath = System.IO.Path;

namespace Scandium;

public sealed partial class MainWindow
{
    private bool _dialogOpen;

    /// <summary>Un seul ContentDialog peut etre affiche a la fois : on serialise.</summary>
    private async Task<ContentDialogResult> ShowDialogAsync(ContentDialog dialog)
    {
        if (_dialogOpen) return ContentDialogResult.None;
        _dialogOpen = true;
        try
        {
            dialog.XamlRoot = RootGrid.XamlRoot;
            dialog.RequestedTheme = RootGrid.ActualTheme;
            return await dialog.ShowAsync();
        }
        finally { _dialogOpen = false; }
    }

    private Task ShowMessageAsync(string title, string message) =>
        ShowDialogAsync(new ContentDialog { Title = title, Content = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap }, CloseButtonText = "OK" });

    // =========================================================================
    //  MOT DE PASSE
    // =========================================================================
    private async Task<string?> PromptPasswordAsync(string fileName, bool wrong)
    {
        var box = new PasswordBox { PlaceholderText = L.T("Mot de passe"), MinWidth = 320 };
        var panel = new StackPanel { Spacing = 10 };
        panel.Children.Add(new TextBlock { Text = wrong ? L.T("Mot de passe incorrect. Réessayez.") : L.F($"« {fileName} » est protégé par un mot de passe."), TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(box);

        var dialog = new ContentDialog
        {
            Title = L.T("Document protégé"), Content = panel, PrimaryButtonText = L.T("Ouvrir"), CloseButtonText = L.T("Annuler"),
            DefaultButton = ContentDialogButton.Primary
        };
        dialog.Opened += (_, _) => box.Focus(FocusState.Programmatic);
        ContentDialogResult r = await ShowDialogAsync(dialog);
        return r == ContentDialogResult.Primary && box.Password.Length > 0 ? box.Password : null;
    }

    // =========================================================================
    //  ALLER A LA PAGE / ZOOM PERSONNALISE
    // =========================================================================
    private async Task GoToPageDialogAsync()
    {
        DocumentTab? tab = CurrentTab;
        if (tab == null) return;

        int count = tab.Layout.PageCount;
        var box = new NumberBox { Minimum = 1, Maximum = count, Value = tab.Layout.DisplayPageNo(), SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Inline, MinWidth = 220 };
        var dialog = new ContentDialog
        {
            Title = L.F($"Aller à la page (1 – {count})"), Content = box, PrimaryButtonText = L.T("Aller"), CloseButtonText = L.T("Annuler"),
            DefaultButton = ContentDialogButton.Primary
        };
        dialog.Opened += (_, _) => box.Focus(FocusState.Programmatic);
        if (await ShowDialogAsync(dialog) == ContentDialogResult.Primary && !double.IsNaN(box.Value))
            _viewer.GoToPage((int)box.Value);
    }

    private async Task ZoomDialogAsync()
    {
        DocumentTab? tab = CurrentTab;
        if (tab == null) return;

        double current = Math.Round(tab.Layout.GetZoomVirtual(true));
        var box = new NumberBox { Minimum = Z.Min, Maximum = Z.Max, Value = current, SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Inline, MinWidth = 220 };
        var dialog = new ContentDialog
        {
            Title = L.T("Zoom personnalisé (%)"), Content = box, PrimaryButtonText = L.T("Appliquer"), CloseButtonText = L.T("Annuler"),
            DefaultButton = ContentDialogButton.Primary
        };
        dialog.Opened += (_, _) => box.Focus(FocusState.Programmatic);
        if (await ShowDialogAsync(dialog) == ContentDialogResult.Primary && !double.IsNaN(box.Value))
            _viewer.SetZoom(box.Value);
    }

    // =========================================================================
    //  PROPRIETES DU DOCUMENT
    // =========================================================================
    private async Task ShowPropertiesAsync()
    {
        DocumentTab? tab = CurrentTab;
        if (tab == null) return;
        PdfDocument doc = tab.Doc;

        var rows = new List<(string Label, string Value)>();
        void Add(string label, string value) { if (!string.IsNullOrWhiteSpace(value)) rows.Add((label, value)); }

        long size = 0;
        try { size = new FileInfo(tab.Path).Length; } catch (Exception swallowed) { Diag.Note("MainWindow.Dialogs:109", swallowed); }
        (float wPt, float hPt) = doc.GetPageSize(0);

        string encryption = doc.GetMetadata("encryption");

        Add(L.T("Fichier"), IOPath.GetFileName(tab.Path));
        Add(L.T("Dossier"), IOPath.GetDirectoryName(tab.Path) ?? "");
        Add(L.T("Taille"), size > 0 ? $"{Formatting.FileSize(size)} ({size.ToString("N0", System.Globalization.CultureInfo.InvariantCulture).Replace(',', ' ')}{L.T(" octets")})" : "");
        Add(L.T("Format"), doc.GetMetadata("format"));
        Add(L.T("Titre"), doc.GetMetadata("info:Title"));
        Add(L.T("Auteur"), doc.GetMetadata("info:Author"));
        Add(L.T("Sujet"), doc.GetMetadata("info:Subject"));
        Add(L.T("Mots-clés"), doc.GetMetadata("info:Keywords"));
        Add(L.T("Application"), doc.GetMetadata("info:Creator"));
        Add(L.T("Producteur PDF"), doc.GetMetadata("info:Producer"));
        Add(L.T("Création"), Formatting.PdfDateLocal(doc.GetMetadata("info:CreationDate")));
        Add(L.T("Modification"), Formatting.PdfDateLocal(doc.GetMetadata("info:ModDate")));
        Add(L.T("Pages"), tab.Layout.PageCount.ToString());
        Add(L.T("Taille de page"), Formatting.PageSize(wPt, hPt));
        Add(L.T("Protégé"), string.IsNullOrEmpty(encryption) ? L.T("Non") : L.T("Oui (") + encryption + ")");

        var grid = new Grid { ColumnSpacing = 16, RowSpacing = 6, MinWidth = 460 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(130) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        for (int i = 0; i < rows.Count; i++)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var label = new TextBlock { Text = rows[i].Label, Opacity = 0.7 };
            var value = new TextBlock { Text = rows[i].Value, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
            Grid.SetRow(label, i); Grid.SetRow(value, i); Grid.SetColumn(value, 1);
            grid.Children.Add(label); grid.Children.Add(value);
        }

        var dialog = new ContentDialog
        {
            Title = L.T("Propriétés du document"),
            Content = new ScrollViewer { Content = grid, MaxHeight = 480, VerticalScrollBarVisibility = ScrollBarVisibility.Auto },
            PrimaryButtonText = L.T("Copier le chemin"), CloseButtonText = L.T("Fermer")
        };
        if (await ShowDialogAsync(dialog) == ContentDialogResult.Primary) { CopyText(tab.Path); ShowToast(L.T("Chemin copié")); }
    }

    // =========================================================================
    //  PARAMETRES
    // =========================================================================
    // ---- boutons de la page d'accueil (visibles seulement quand la section contient quelque chose) ----
    private async Task<bool> ConfirmAsync(string title, string text, string yes)
    {
        var dialog = new ContentDialog { Title = title, Content = text, PrimaryButtonText = yes, CloseButtonText = L.T("Annuler"), DefaultButton = ContentDialogButton.Close };
        return await ShowDialogAsync(dialog) == ContentDialogResult.Primary;
    }

    private async void OnClearPins(object sender, RoutedEventArgs e)
    {
        if (!await ConfirmAsync(L.T("Désépingler tous les fichiers ?"), L.T("Les fichiers restent dans « Récemment ouverts »."), L.T("Désépingler"))) return;
        foreach (FileRecord r in _data.Files) r.Pinned = false;
        _data.Save(); RefreshHome();
    }

    private async void OnClearRecent(object sender, RoutedEventArgs e)
    {
        if (!await ConfirmAsync(L.T("Effacer la liste des fichiers récents ?"), L.T("Les fichiers eux-mêmes ne sont pas supprimés. La page et le zoom mémorisés pour chaque fichier seront oubliés."), L.T("Effacer"))) return;
        foreach (FileRecord r in _data.Files.ToList()) ThumbnailStore.Delete(r.Path);
        _data.Files.Clear();
        _data.Save(); RefreshHome();
    }

    private async void OnClearFavorites(object sender, RoutedEventArgs e)
    {
        if (!await ConfirmAsync(L.T("Effacer tous les favoris ?"), L.T("Les documents ne sont pas supprimés."), L.T("Effacer"))) return;
        _data.Favorites.Clear();
        _data.Save(); RefreshHome(); UpdateUi();
    }

    // =========================================================================
    //  RACCOURCIS CLAVIER
    // =========================================================================
    private async Task ShowShortcutsAsync()
    {
        var panel = new StackPanel { Spacing = 4, Width = 600 };
        foreach (IGrouping<string, CommandDef> group in Commands.All.Where(c => c.Shortcuts.Length > 0).GroupBy(c => c.Group))
        {
            panel.Children.Add(new TextBlock
            {
                Text = group.Key, Style = BodyStrongStyle,
                Margin = new Thickness(0, 12, 0, 2)
            });
            foreach (CommandDef def in group)
            {
                var row = new Grid { ColumnSpacing = 12 };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var name = new TextBlock { Text = def.Name, TextWrapping = TextWrapping.Wrap };
                var keys = new TextBlock { Text = string.Join("   ·   ", def.Shortcuts.Select(Commands.Describe)), Opacity = 0.75 };
                Grid.SetColumn(keys, 1);
                row.Children.Add(name); row.Children.Add(keys);
                panel.Children.Add(row);
            }
        }
        await ShowDialogAsync(new ContentDialog
        {
            Title = L.T("Raccourcis clavier"), CloseButtonText = L.T("Fermer"),
            Content = new ScrollViewer { Content = panel, MaxHeight = 520, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }
        });
    }

    // =========================================================================
    //  PALETTE DE COMMANDES (Ctrl+K)
    // =========================================================================
    private async Task ShowCommandPaletteAsync()
    {
        Cmd? chosen = null;
        var box = new TextBox { PlaceholderText = L.T("Tapez une commande…") };
        var list = new ListView { Height = 340, IsItemClickEnabled = true, SelectionMode = ListViewSelectionMode.Single };
        var dialog = new ContentDialog
        {
            Title = L.T("Palette de commandes"),
            Content = new StackPanel { Spacing = 8, Width = 540, Children = { box, list } },
            CloseButtonText = L.T("Fermer")
        };

        void Fill()
        {
            list.Items.Clear();
            foreach (CommandDef def in Commands.All.Where(d => CanExecute(d.Id) && Formatting.MatchesAllWords(d.Name + " " + d.Group, box.Text)))
            {
                var row = new Grid { Padding = new Thickness(4, 2, 4, 2) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var name = new TextBlock { Text = def.Name };
                var key = new TextBlock { Text = Commands.ShortcutText(def.Id), Opacity = 0.65 };
                Grid.SetColumn(key, 1);
                row.Children.Add(name); row.Children.Add(key);
                list.Items.Add(new ListViewItem { Content = row, Tag = def.Id });
            }
            if (list.Items.Count > 0) list.SelectedIndex = 0;
        }

        box.TextChanged += (_, _) => Fill();
        box.KeyDown += (_, e) =>
        {
            if (e.Key == Windows.System.VirtualKey.Enter && list.SelectedItem is ListViewItem li && li.Tag is Cmd c)
            {
                chosen = c; dialog.Hide(); e.Handled = true;
            }
            else if (e.Key == Windows.System.VirtualKey.Down && list.SelectedIndex < list.Items.Count - 1) { list.SelectedIndex++; e.Handled = true; }
            else if (e.Key == Windows.System.VirtualKey.Up && list.SelectedIndex > 0) { list.SelectedIndex--; e.Handled = true; }
        };
        list.ItemClick += (_, e) =>
        {
            if (e.ClickedItem is ListViewItem li && li.Tag is Cmd c) { chosen = c; dialog.Hide(); }
        };
        dialog.Opened += (_, _) => box.Focus(FocusState.Programmatic);

        Fill();
        await ShowDialogAsync(dialog);
        if (chosen is { } cmd) Execute(cmd);      // execute apres la fermeture (evite deux dialogues imbriques)
    }
}
