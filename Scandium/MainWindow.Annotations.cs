// =============================================================================
//  MainWindow.Annotations.cs  -  fenetre principale : annotations
//  Menu "Annotations" (barre d'outils et clic droit), fenetre de proprietes
//  (champs proposes selon le type, comme SumatraPDF), enregistrement dans le
//  fichier (incremental) ou dans un nouveau fichier, confirmation a la fermeture.
// =============================================================================
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Storage.Pickers;
using WinRT.Interop;
using IOPath = System.IO.Path;

namespace Scandium;

public sealed partial class MainWindow
{
    // ---- commande -> type d'annotation ----
    private static readonly Dictionary<Cmd, AnnotType> AnnotCommandTypes = new()
    {
        [Cmd.CreateAnnotHighlight] = AnnotType.Highlight, [Cmd.CreateAnnotUnderline] = AnnotType.Underline,
        [Cmd.CreateAnnotSquiggly] = AnnotType.Squiggly, [Cmd.CreateAnnotStrikeOut] = AnnotType.StrikeOut,
        [Cmd.CreateAnnotText] = AnnotType.Text, [Cmd.CreateAnnotFreeText] = AnnotType.FreeText,
        [Cmd.CreateAnnotLine] = AnnotType.Line, [Cmd.CreateAnnotSquare] = AnnotType.Square,
        [Cmd.CreateAnnotCircle] = AnnotType.Circle, [Cmd.CreateAnnotPolygon] = AnnotType.Polygon,
        [Cmd.CreateAnnotPolyLine] = AnnotType.PolyLine, [Cmd.CreateAnnotInk] = AnnotType.Ink,
        [Cmd.CreateAnnotStamp] = AnnotType.Stamp, [Cmd.CreateAnnotCaret] = AnnotType.Caret,
        [Cmd.CreateAnnotRedact] = AnnotType.Redact, [Cmd.CreateAnnotFileAttachment] = AnnotType.FileAttachment,
    };

    // Ordre et libelles du menu (comme SumatraPDF : d'abord ce qui s'applique au texte selectionne)
    private static readonly (AnnotType Type, string Text, string Shortcut)[] AnnotMenuTypes =
    {
        (AnnotType.Highlight, L.T("Surligner le texte sélectionné"), "A"),
        (AnnotType.Underline, L.T("Souligner le texte sélectionné"), "U"),
        (AnnotType.Squiggly, L.T("Souligner en ondulé le texte sélectionné"), ""),
        (AnnotType.StrikeOut, L.T("Barrer le texte sélectionné"), ""),
        (AnnotType.Text, L.T("Note"), ""),
        (AnnotType.FreeText, L.T("Texte libre"), ""),
        (AnnotType.Line, L.T("Ligne"), ""),
        (AnnotType.Square, L.T("Rectangle"), ""),
        (AnnotType.Circle, L.T("Cercle"), ""),
        (AnnotType.Polygon, L.T("Polygone"), ""),
        (AnnotType.PolyLine, L.T("Polyligne"), ""),
        (AnnotType.Ink, L.T("Dessin libre"), ""),
        (AnnotType.Stamp, L.T("Tampon"), ""),
        (AnnotType.Caret, L.T("Insertion de texte"), ""),
        (AnnotType.Redact, L.T("Zone de rédaction"), ""),
        (AnnotType.FileAttachment, L.T("Pièce jointe"), ""),
    };

    private readonly List<MenuFlyoutItem> _annotCreateItems = new();      // menu de la barre d'outils
    private readonly List<MenuFlyoutItem> _annotCtxCreateItems = new();   // menu du clic droit
    private MenuFlyoutItem _annotEditItem = null!, _annotDeleteItem = null!, _annotSaveItem = null!, _annotSaveNewItem = null!;
    private MenuFlyoutItem _ctxAnnotEditItem = null!, _ctxAnnotDeleteItem = null!;
    private MenuFlyoutSubItem _ctxAnnotSub = null!;
    private MenuFlyoutSeparator _ctxAnnotSeparator = null!;
    private ToggleMenuFlyoutItem _annotHideItem = null!;
    private bool _forceClose;

    private bool SelectionIsMarkupType(AnnotType t) => t is AnnotType.Highlight or AnnotType.Underline or AnnotType.Squiggly or AnnotType.StrikeOut;

    private void BuildAnnotationMenus()
    {
        // ---- menu de la barre d'outils ----
        foreach ((AnnotType type, string text, string sc) in AnnotMenuTypes)
        {
            AnnotType t = type;
            var item = new MenuFlyoutItem { Text = text };
            if (sc.Length > 0) item.KeyboardAcceleratorTextOverride = sc;
            item.Click += (_, _) => _viewer.CreateAnnotation(t, atContext: false);
            _annotCreateItems.Add(item);
            AnnotFlyout.Items.Add(item);
            if (t == AnnotType.StrikeOut) AnnotFlyout.Items.Add(new MenuFlyoutSeparator());
        }
        AnnotFlyout.Items.Add(new MenuFlyoutSeparator());
        _annotHideItem = new ToggleMenuFlyoutItem { Text = L.T("Masquer les annotations") };
        _annotHideItem.Click += (_, _) => Execute(Cmd.HideAnnotations);
        AnnotFlyout.Items.Add(_annotHideItem);
        AnnotFlyout.Items.Add(new MenuFlyoutSeparator());
        _annotEditItem = new MenuFlyoutItem { Text = L.T("Propriétés de l'annotation sélectionnée…") };
        _annotEditItem.Click += (_, _) => Execute(Cmd.EditAnnotation);
        _annotDeleteItem = new MenuFlyoutItem { Text = L.T("Supprimer l'annotation sélectionnée"), KeyboardAcceleratorTextOverride = L.T("Suppr") };
        _annotDeleteItem.Click += (_, _) => Execute(Cmd.DeleteAnnotation);
        AnnotFlyout.Items.Add(_annotEditItem);
        AnnotFlyout.Items.Add(_annotDeleteItem);
        AnnotFlyout.Items.Add(new MenuFlyoutSeparator());
        _annotSaveItem = new MenuFlyoutItem { Text = L.T("Enregistrer les annotations"), KeyboardAcceleratorTextOverride = L.T("Ctrl+Maj+S") };
        _annotSaveItem.Click += (_, _) => Execute(Cmd.SaveAnnotations);
        _annotSaveNewItem = new MenuFlyoutItem { Text = L.T("Enregistrer dans un nouveau fichier…") };
        _annotSaveNewItem.Click += (_, _) => Execute(Cmd.SaveAnnotationsNewFile);
        AnnotFlyout.Items.Add(_annotSaveItem);
        AnnotFlyout.Items.Add(_annotSaveNewItem);
        AnnotFlyout.Opening += (_, _) => UpdateAnnotMenuState();

        // ---- menu du clic droit ----
        _ctxAnnotSeparator = new MenuFlyoutSeparator();
        _ctxAnnotSub = new MenuFlyoutSubItem { Text = L.T("Ajouter une annotation") };
        foreach ((AnnotType type, string text, string unusedShortcut) in AnnotMenuTypes)
        {
            AnnotType t = type;
            var item = new MenuFlyoutItem { Text = text };
            item.Click += (_, _) => _viewer.CreateAnnotation(t, atContext: true);
            _annotCtxCreateItems.Add(item);
            _ctxAnnotSub.Items.Add(item);
            if (t == AnnotType.StrikeOut) _ctxAnnotSub.Items.Add(new MenuFlyoutSeparator());
        }
        _ctxAnnotEditItem = new MenuFlyoutItem { Text = L.T("Propriétés de l'annotation…") };
        _ctxAnnotEditItem.Click += (_, _) => Execute(Cmd.EditAnnotation);
        _ctxAnnotDeleteItem = new MenuFlyoutItem { Text = L.T("Supprimer l'annotation"), KeyboardAcceleratorTextOverride = L.T("Suppr") };
        _ctxAnnotDeleteItem.Click += (_, _) => Execute(Cmd.DeleteAnnotation);
        _pageMenu.Items.Add(_ctxAnnotSeparator);
        _pageMenu.Items.Add(_ctxAnnotSub);
        _pageMenu.Items.Add(_ctxAnnotEditItem);
        _pageMenu.Items.Add(_ctxAnnotDeleteItem);

        // ---- evenements du lecteur et de la fenetre ----
        _viewer.AnnotationsChanged += OnAnnotationsChanged;
        _viewer.AnnotationEditRequested += async (page, index) =>
        {
            try { await EditAnnotationAsync(page, index); }
            catch (Exception ex) { ShowToast(L.T("Erreur : ") + ex.Message); }
        };
        AppWindow.Closing += OnAppWindowClosing;
    }

    private void UpdateAnnotMenuState()
    {
        DocumentTab? tab = CurrentTab;
        bool pdf = tab != null && tab.Doc.SupportsAnnotations;
        bool hidden = tab?.HideAnnots ?? false;
        bool hasText = tab?.TextSel != null;
        for (int i = 0; i < _annotCreateItems.Count; i++)
        {
            AnnotType t = AnnotMenuTypes[i].Type;
            _annotCreateItems[i].IsEnabled = pdf && !hidden && (!SelectionIsMarkupType(t) || hasText);
        }
        _annotHideItem.IsEnabled = pdf;
        _annotHideItem.IsChecked = hidden;
        bool sel = pdf && _viewer.HasAnnotSelection;
        _annotEditItem.IsEnabled = sel;
        _annotDeleteItem.IsEnabled = sel;
        _annotSaveItem.IsEnabled = pdf && tab!.AnnotsDirty;
        _annotSaveNewItem.IsEnabled = pdf;
    }

    private void UpdateAnnotContext(ContextInfo info)
    {
        DocumentTab? tab = CurrentTab;
        bool pdf = tab != null && tab.Doc.SupportsAnnotations;
        bool hidden = tab?.HideAnnots ?? false;
        bool hasText = tab?.TextSel != null;
        _ctxAnnotSeparator.Visibility = pdf ? Visibility.Visible : Visibility.Collapsed;
        _ctxAnnotSub.Visibility = pdf ? Visibility.Visible : Visibility.Collapsed;
        _ctxAnnotSub.IsEnabled = !hidden;
        for (int i = 0; i < _annotCtxCreateItems.Count; i++)
        {
            AnnotType t = AnnotMenuTypes[i].Type;
            _annotCtxCreateItems[i].IsEnabled = !SelectionIsMarkupType(t) || hasText;
        }
        _ctxAnnotEditItem.Visibility = pdf && info.OverAnnotation ? Visibility.Visible : Visibility.Collapsed;
        _ctxAnnotDeleteItem.Visibility = pdf && info.OverAnnotation ? Visibility.Visible : Visibility.Collapsed;
    }

    // =========================================================================
    //  EVENEMENTS
    // =========================================================================
    private void OnAnnotationsChanged()
    {
        DocumentTab? tab = CurrentTab;
        if (tab == null) return;
        tab.AnnotsDirty = true;
        Title = $"● {IOPath.GetFileName(tab.Path)} – Scandium";
        UpdateUi();
    }

    private void ResetAnnotTitle(DocumentTab tab)
    {
        if (CurrentTab == tab) Title = $"{IOPath.GetFileName(tab.Path)} – Scandium";
    }

    // =========================================================================
    //  COMMANDES
    // =========================================================================
    private async Task ExecuteAnnotationCommandAsync(Cmd cmd)
    {
        DocumentTab? tab = CurrentTab;
        if (tab == null) return;

        if (AnnotCommandTypes.TryGetValue(cmd, out AnnotType type))
        {
            _viewer.CreateAnnotation(type, atContext: false);
            return;
        }

        switch (cmd)
        {
            case Cmd.HideAnnotations:
                if (!tab.Doc.SupportsAnnotations) { ShowToast(L.T("Les annotations ne sont possibles que dans les fichiers PDF.")); break; }
                _viewer.SetHideAnnotations(!tab.HideAnnots);
                ShowToast(tab.HideAnnots ? L.T("Annotations masquées") : L.T("Annotations affichées"));
                break;

            case Cmd.EditAnnotation:
                if (_viewer.HasAnnotSelection) await EditAnnotationAsync(_viewer.SelectedAnnotationPage, _viewer.SelectedAnnotation!.Index);
                break;

            case Cmd.DeleteAnnotation:
                _viewer.DeleteSelectedAnnotation();
                break;

            case Cmd.SaveAnnotations:
                await SaveAnnotationsAsync(tab, toNewFile: false);
                break;

            case Cmd.SaveAnnotationsNewFile:
                await SaveAnnotationsAsync(tab, toNewFile: true);
                break;
        }
    }

    // =========================================================================
    //  FENETRE DE PROPRIETES
    // =========================================================================
    private static readonly (string Name, uint Argb)[] AnnotPalette =
    {
        (L.T("Transparent"), 0x00000000), (L.T("Aqua"), 0xff00ffff), (L.T("Noir"), 0xff000000), (L.T("Bleu"), 0xff0000ff), (L.T("Fuchsia"), 0xffff00ff),
        (L.T("Gris"), 0xff808080), (L.T("Vert"), 0xff008000), (L.T("Vert clair"), 0xff00ff00), (L.T("Bordeaux"), 0xff800000), (L.T("Bleu marine"), 0xff000080),
        (L.T("Olive"), 0xff808000), (L.T("Orange"), 0xffffa500), (L.T("Violet"), 0xff800080), (L.T("Rouge"), 0xffff0000), (L.T("Argent"), 0xffc0c0c0),
        (L.T("Sarcelle"), 0xff008080), (L.T("Blanc"), 0xffffffff), (L.T("Jaune"), 0xffffff00),
    };

    private static float[] RgbOf(uint argb) => new[] { ((argb >> 16) & 255) / 255f, ((argb >> 8) & 255) / 255f, (argb & 255) / 255f };

    private static bool SameRgb(float[] a, float[] b) =>
        Math.Abs(a[0] - b[0]) < 0.005f && Math.Abs(a[1] - b[1]) < 0.005f && Math.Abs(a[2] - b[2]) < 0.005f;

    /// <summary>Liste deroulante de couleurs. Les valeurs renvoyees par Value() : null = transparent / aucune.</summary>
    private sealed class ColorChoice
    {
        public readonly ComboBox Box = new() { MinWidth = 240 };
        private readonly List<float[]?> _values = new();

        public ColorChoice(bool has, float[] rgb, bool allowTransparent)
        {
            int selected = -1;
            foreach ((string name, uint argb) in AnnotPalette)
            {
                if (argb == 0)
                {
                    if (!allowTransparent) continue;
                    Box.Items.Add(name); _values.Add(null);
                    if (!has) selected = _values.Count - 1;
                    continue;
                }
                Box.Items.Add(name);
                float[] v = RgbOf(argb);
                _values.Add(v);
                if (has && selected < 0 && SameRgb(v, rgb)) selected = _values.Count - 1;
            }
            if (selected < 0)
            {
                string hex = $"#{(int)Math.Round(rgb[0] * 255):X2}{(int)Math.Round(rgb[1] * 255):X2}{(int)Math.Round(rgb[2] * 255):X2}";
                Box.Items.Add(L.T("Personnalisée (") + hex + ")");
                _values.Add((float[])rgb.Clone());
                selected = _values.Count - 1;
            }
            Box.SelectedIndex = selected;
            _initial = selected;
        }

        private readonly int _initial;
        /// <summary>true seulement si l'utilisateur a change le choix (evite d'ecrire une couleur par defaut sans le vouloir).</summary>
        public bool Changed => Box.SelectedIndex != _initial;

        public float[]? Value() => Box.SelectedIndex >= 0 && Box.SelectedIndex < _values.Count ? _values[Box.SelectedIndex] : null;
    }

    private static readonly string[] TextIcons = { "Comment", "Help", "Insert", "Key", "NewParagraph", "Note", "Paragraph" };
    private static readonly string[] StampIcons = { "Approved", "AsIs", "Confidential", "Departmental", "Draft", "Experimental", "Expired", "Final", "ForComment", "ForPublicRelease", "NotApproved", "NotForPublicRelease", "Sold", "TopSecret" };
    private static readonly string[] FileIcons = { "Graph", "Paperclip", "PushPin", "Tag" };
    private static readonly string[] SoundIcons = { "Speaker", "Mic" };
    private static readonly string[] LineEndNames = { L.T("Aucune"), L.T("Carré"), L.T("Cercle"), L.T("Losange"), L.T("Flèche ouverte"), L.T("Flèche fermée"), L.T("Trait"), L.T("Flèche ouverte inversée"), L.T("Flèche fermée inversée"), L.T("Barre oblique") };
    private static readonly string[] FontCodes = { "Cour", "Helv", "TiRo" };
    private static readonly string[] FontNames = { L.T("Courier"), L.T("Helvetica"), L.T("Times") };
    private static readonly string[] QuaddingNames = { L.T("Gauche"), L.T("Centre"), L.T("Droite") };

    private static StackPanel Field(string label, UIElement control)
    {
        var p = new StackPanel { Spacing = 4 };
        p.Children.Add(new TextBlock { Text = label, Opacity = 0.8 });
        p.Children.Add(control);
        return p;
    }

    private async Task EditAnnotationAsync(int page, int index)
    {
        DocumentTab? tab = CurrentTab;
        if (tab == null) return;
        AnnotInfo? info = tab.Doc.GetAnnotation(page - 1, index);
        if (info == null) { ShowToast(L.T("Annotation introuvable")); return; }

        // valeurs de depart (pour ne renvoyer que ce qui a change)
        string origContents = info.Contents, origIcon = info.Icon;
        int origQuad = info.Quadding, origStart = info.LineStart, origEnd = info.LineEnd;
        float origBorder = info.Border, origOpacity = info.Opacity, origTextSize = info.TextSize;
        float[] origTextColor = (float[])info.TextColor.Clone();

        var panel = new StackPanel { Spacing = 12, MinWidth = 380 };
        string author = string.IsNullOrWhiteSpace(info.Author) ? "—" : info.Author;
        panel.Children.Add(new TextBlock { Text = L.F($"{info.TypeText} · page {page} · auteur : {author}"), Opacity = 0.75, TextWrapping = TextWrapping.Wrap });

        var contents = new TextBox { Text = info.Contents, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 80, MaxHeight = 180, MaxLength = 8000 };
        if (info.Contents.Length >= 8000) contents.IsReadOnly = true;      // texte tres long : on ne le coupe jamais
        panel.Children.Add(Field(info.Type == AnnotType.FreeText ? L.T("Texte") : L.T("Contenu (note)"), contents));

        ComboBox? icon = null; string[] icons = Array.Empty<string>();
        if (info.HasIcon)
        {
            icons = info.Type switch
            {
                AnnotType.Text => TextIcons, AnnotType.Stamp => StampIcons, AnnotType.FileAttachment => FileIcons,
                AnnotType.Sound => SoundIcons, _ => Array.Empty<string>()
            };
            if (icons.Length > 0)
            {
                icon = new ComboBox { MinWidth = 240 };
                foreach (string s in icons) icon.Items.Add(s);
                int ix = Array.FindIndex(icons, s => string.Equals(s, info.Icon, StringComparison.OrdinalIgnoreCase));
                if (ix < 0) { icon.Items.Add(string.IsNullOrEmpty(info.Icon) ? L.T("(par défaut)") : info.Icon); ix = icon.Items.Count - 1; }
                icon.SelectedIndex = ix;
                panel.Children.Add(Field(L.T("Icône"), icon));
            }
        }

        Slider? textSize = null; ColorChoice? textColor = null; ComboBox? font = null;
        string origFont = info.Font;
        if (info.HasTextAppearance)
        {
            font = new ComboBox { MinWidth = 240 };
            foreach (string s in FontNames) font.Items.Add(s);
            int fi = Array.FindIndex(FontCodes, s => string.Equals(s, info.Font, StringComparison.OrdinalIgnoreCase));
            font.SelectedIndex = fi < 0 ? 1 : fi;
            panel.Children.Add(Field(L.T("Police"), font));
            textSize = new Slider { Minimum = 6, Maximum = 72, StepFrequency = 1, Value = Math.Clamp(info.TextSize, 6, 72), MinWidth = 240 };
            panel.Children.Add(Field(L.T("Taille du texte"), textSize));
            textColor = new ColorChoice(true, info.TextColor, allowTransparent: false);
            panel.Children.Add(Field(L.T("Couleur du texte"), textColor.Box));
        }

        ComboBox? quad = null;
        if (info.HasQuadding)
        {
            quad = new ComboBox { MinWidth = 240 };
            foreach (string s in QuaddingNames) quad.Items.Add(s);
            quad.SelectedIndex = Math.Clamp(info.Quadding, 0, 2);
            panel.Children.Add(Field(L.T("Alignement"), quad));
        }

        ComboBox? lineStart = null, lineEnd = null;
        if (info.HasLineEnds && info.Type == AnnotType.Line)
        {
            lineStart = new ComboBox { MinWidth = 240 }; lineEnd = new ComboBox { MinWidth = 240 };
            foreach (string s in LineEndNames) { lineStart.Items.Add(s); lineEnd.Items.Add(s); }
            lineStart.SelectedIndex = Math.Clamp(info.LineStart, 0, LineEndNames.Length - 1);
            lineEnd.SelectedIndex = Math.Clamp(info.LineEnd, 0, LineEndNames.Length - 1);
            panel.Children.Add(Field(L.T("Début de la ligne"), lineStart));
            panel.Children.Add(Field(L.T("Fin de la ligne"), lineEnd));
        }

        Slider? border = null;
        if (info.SupportsBorder && info.HasBorder)
        {
            border = new Slider { Minimum = 0, Maximum = 12, StepFrequency = 1, Value = Math.Clamp(info.Border, 0, 12), MinWidth = 240 };
            panel.Children.Add(Field(L.T("Épaisseur du trait"), border));
        }

        ColorChoice? color = null;
        if (info.SupportsColor)
        {
            bool bg = info.Type == AnnotType.FreeText;
            color = new ColorChoice(info.HasColor, info.Color, allowTransparent: bg);
            panel.Children.Add(Field(bg ? L.T("Couleur de fond") : L.T("Couleur"), color.Box));
        }

        ColorChoice? interior = null;
        if (info.SupportsInterior)
        {
            interior = new ColorChoice(info.HasInterior, info.Interior, allowTransparent: true);
            panel.Children.Add(Field(L.T("Couleur de remplissage"), interior.Box));
        }

        Slider? opacity = null;
        if (info.SupportsColor)
        {
            opacity = new Slider { Minimum = 0, Maximum = 100, StepFrequency = 1, Value = Math.Clamp(Math.Round(info.Opacity * 100), 0, 100), MinWidth = 240 };
            panel.Children.Add(Field(L.T("Opacité (%)"), opacity));
        }

        var dialog = new ContentDialog
        {
            Title = L.T("Propriétés de l'annotation"),
            Content = new ScrollViewer { Content = panel, MaxHeight = 560, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(0, 0, 14, 0) },
            PrimaryButtonText = L.T("Appliquer"), SecondaryButtonText = L.T("Supprimer"), CloseButtonText = L.T("Annuler"),
            DefaultButton = ContentDialogButton.Primary
        };
        ContentDialogResult result = await ShowDialogAsync(dialog);

        if (result == ContentDialogResult.Secondary)
        {
            _viewer.EditSelect(page, index);          // s'assure que c'est bien cette annotation qui est selectionnee
            _viewer.DeleteSelectedAnnotation();
            return;
        }
        if (result != ContentDialogResult.Primary) return;

        int mask = 0;
        if (contents.Text != origContents) { info.Contents = contents.Text; mask |= PdfDocument.AmContents; }
        if (icon != null && icon.SelectedIndex >= 0 && icon.SelectedIndex < icons.Length && icons[icon.SelectedIndex] != origIcon)
        { info.Icon = icons[icon.SelectedIndex]; mask |= PdfDocument.AmIcon; }
        if (quad != null && quad.SelectedIndex != origQuad) { info.Quadding = quad.SelectedIndex; mask |= PdfDocument.AmQuadding; }
        if (lineStart != null && lineEnd != null && (lineStart.SelectedIndex != origStart || lineEnd.SelectedIndex != origEnd))
        { info.LineStart = lineStart.SelectedIndex; info.LineEnd = lineEnd.SelectedIndex; mask |= PdfDocument.AmLineEnd; }
        if (border != null && Math.Abs((float)border.Value - origBorder) > 0.01f) { info.Border = (float)border.Value; mask |= PdfDocument.AmBorder; }
        if (opacity != null && Math.Abs((float)opacity.Value / 100f - origOpacity) > 0.004f) { info.Opacity = (float)opacity.Value / 100f; mask |= PdfDocument.AmOpacity; }
        if (textSize != null && textColor != null && font != null)
        {
            float[] tc = textColor.Changed ? (textColor.Value() ?? origTextColor) : origTextColor;
            string fc = font.SelectedIndex >= 0 && font.SelectedIndex < FontCodes.Length ? FontCodes[font.SelectedIndex] : origFont;
            if (Math.Abs((float)textSize.Value - origTextSize) > 0.01f || !SameRgb(tc, origTextColor) || !string.Equals(fc, origFont, StringComparison.OrdinalIgnoreCase))
            { info.TextSize = (float)textSize.Value; info.TextColor = tc; info.Font = fc; mask |= PdfDocument.AmText; }
        }
        if (color != null)
        {
            float[]? c = color.Value();
            bool changed = color.Changed;
            if (changed) { info.HasColor = c != null; if (c != null) info.Color = c; mask |= PdfDocument.AmColor; }
        }
        if (interior != null)
        {
            float[]? c = interior.Value();
            bool changed = interior.Changed;
            if (changed) { info.HasInterior = c != null; if (c != null) info.Interior = c; mask |= PdfDocument.AmInterior; }
        }
        if (mask == 0) return;

        try { _viewer.ApplyAnnotation(page, info, mask); }
        catch (Exception ex) { await ShowMessageAsync(L.T("Modification impossible"), ex.Message); }
    }

    // =========================================================================
    //  ENREGISTREMENT
    // =========================================================================
    /// <summary>Enregistre les annotations. Renvoie true si le fichier a bien ete ecrit.</summary>
    private async Task<bool> SaveAnnotationsAsync(DocumentTab tab, bool toNewFile, bool closing = false)
    {
        if (!tab.Doc.SupportsAnnotations) { ShowToast(L.T("Enregistrement possible seulement pour un PDF.")); return false; }
        if (_busy) { ShowToast(L.T("Une impression est en cours.")); return false; }
        PdfDocument doc = tab.Doc;

        if (!toNewFile)
        {
            try
            {
                tab.IgnoreChangesUntilUtc = DateTime.UtcNow.AddSeconds(6);
                // Document ouvert depuis une copie temporaire (onglet venu d'une autre fenetre) : l'enregistrement reecrit tout le fichier d'origine.
                bool fromBacking = tab.BackingPath != null;
                bool ok = await Task.Run(() => doc.Save(tab.Path, incremental: !fromBacking));
                if (ok)
                {
                    tab.AnnotsDirty = false;
                    tab.RetireBacking();               // supprimee des que son fichier est ferme (rechargement ci-dessous, ou fermeture de l'onglet)
                    ResetAnnotTitle(tab);
                    if (!closing) await ReloadAsync(tab, silent: true);
                    ShowToast(L.T("Annotations enregistrées : ") + IOPath.GetFileName(tab.Path));
                    UpdateUi();
                    return true;
                }
                ShowToast(L.T("Enregistrement dans le fichier impossible : choisissez un nouveau fichier."));
            }
            catch (Exception ex)
            {
                tab.IgnoreChangesUntilUtc = default;
                await ShowMessageAsync(L.T("Enregistrement impossible"), ex.Message + L.T("\n\nVous pouvez enregistrer dans un nouveau fichier."));
            }
        }

        // ---- nouveau fichier ----
        string baseName = IOPath.GetFileNameWithoutExtension(tab.Path);
        var picker = new FileSavePicker { SuggestedFileName = baseName + L.T(" (annoté)") };
        picker.FileTypeChoices.Add(L.T("PDF (.pdf)"), new List<string> { ".pdf" });
        InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(this));
        Windows.Storage.StorageFile? file = await picker.PickSaveFileAsync();
        if (file == null) return false;

        if (string.Equals(IOPath.GetFullPath(file.Path), IOPath.GetFullPath(tab.Path), StringComparison.OrdinalIgnoreCase))
            return await SaveAnnotationsAsync(tab, toNewFile: false, closing);       // meme fichier : ajout a la fin du fichier

        try
        {
            await Task.Run(() => doc.Save(file.Path, incremental: false));
        }
        catch (Exception ex)
        {
            await ShowMessageAsync(L.T("Enregistrement impossible"), ex.Message);
            return false;
        }

        tab.AnnotsDirty = false;
        ResetAnnotTitle(tab);
        ShowToast(L.T("Enregistré : ") + file.Name);
        if (!closing)
        {
            // Le nouveau fichier s'ouvre a la place de l'onglet courant (qui contenait des modifications non enregistrees ailleurs).
            TabViewItem? old = Tabs.TabItems.OfType<TabViewItem>().FirstOrDefault(t => t.Tag == tab);
            DocumentTab? opened = await OpenPathAsync(file.Path);
            if (opened != null && old != null) await CloseTabAsync(old, skipSavePrompt: true);
        }
        UpdateUi();
        return true;
    }

    private enum SaveChoice { Save, Discard, Cancel }

    private async Task<SaveChoice> AskSaveAnnotationsAsync(DocumentTab tab)
    {
        var dialog = new ContentDialog
        {
            Title = L.T("Enregistrer les annotations ?"),
            Content = new TextBlock
            {
                Text = L.F($"« {IOPath.GetFileName(tab.Path)} » contient des annotations non enregistrées."),
                TextWrapping = TextWrapping.Wrap
            },
            PrimaryButtonText = L.T("Enregistrer"), SecondaryButtonText = L.T("Ne pas enregistrer"), CloseButtonText = L.T("Annuler"),
            DefaultButton = ContentDialogButton.Primary
        };
        ContentDialogResult r = await ShowDialogAsync(dialog);
        return r switch { ContentDialogResult.Primary => SaveChoice.Save, ContentDialogResult.Secondary => SaveChoice.Discard, _ => SaveChoice.Cancel };
    }

    /// <summary>Avant de fermer un onglet : propose d'enregistrer. Renvoie false si l'utilisateur annule.</summary>
    private async Task<bool> ConfirmCloseTabAsync(DocumentTab tab)
    {
        if (!tab.AnnotsDirty) return true;
        // L'onglet concerne doit etre visible pour que l'utilisateur sache de quoi il s'agit.
        TabViewItem? item = Tabs.TabItems.OfType<TabViewItem>().FirstOrDefault(t => t.Tag == tab);
        if (item != null && !ReferenceEquals(Tabs.SelectedItem, item)) Tabs.SelectedItem = item;
        switch (await AskSaveAnnotationsAsync(tab))
        {
            case SaveChoice.Discard: return true;
            case SaveChoice.Save: return await SaveAnnotationsAsync(tab, toNewFile: false, closing: true);
            default: return false;
        }
    }

    private bool _closePrompting;

    private async void OnAppWindowClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (_forceClose) return;
        if (_busy) { args.Cancel = true; _restartWith = null; ShowToast(L.T("Impression en cours : attendez la fin avant de fermer la fenêtre.")); return; }
        List<DocumentTab> dirty = Tabs.TabItems.OfType<TabViewItem>().Select(t => t.Tag).OfType<DocumentTab>().Where(t => t.AnnotsDirty).ToList();
        if (dirty.Count == 0) return;

        args.Cancel = true;
        if (_closePrompting) return;          // deuxieme clic sur la croix pendant les questions : on ne pose pas les questions deux fois
        _closePrompting = true;
        try
        {
            foreach (DocumentTab tab in dirty)
                if (!await ConfirmCloseTabAsync(tab)) { _restartWith = null; return; }
            _forceClose = true;
            Close();
        }
        catch (Exception ex) { ShowToast(L.T("Erreur : ") + ex.Message); }
        finally { _closePrompting = false; }
    }
}
