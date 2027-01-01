// =============================================================================
//  MainWindow.Print.cs  -  boite de dialogue d'impression FLUENT
//  Remplace la boite Win32 "PrintDlg" (style Windows 98) par un ContentDialog :
//  imprimante, preferences du pilote, pages, copies, orientation, couleur,
//  recto-verso, echelle et APERCU. L'impression reste en GDI
//  (CreateDC + StartDoc / StretchDIBits / EndPage / EndDoc, voir PdfPrinter.cs).
// =============================================================================
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using WinRT.Interop;

namespace Scandium;

public sealed partial class MainWindow
{
    /// <summary>Ce que l'utilisateur a choisi dans la boite d'impression.</summary>
    private sealed record PrintRequest(string Printer, byte[]? DevMode, List<int> Pages, int Copies, bool Collate,
                                       bool Reverse, int PagesPerSheet, bool Border, PrintFit Fit, double ScalePercent, bool Gray,
                                       bool AutoRotate = true, double MarginMm = 0);

    /// <summary>Apercu pret a afficher : la FEUILLE entiere, papier blanc compris (calcule sur un thread de fond).</summary>
    private sealed record PreviewData(byte[] Bgra, int W, int H, double PaperW, double PaperH);

    private const double PreviewBoxW = 330, PreviewBoxH = 400;

    // =========================================================================
    //  LA BOITE DE DIALOGUE
    // =========================================================================
    private async Task<PrintRequest?> ShowPrintDialogAsync(PdfDocument doc, int currentPage, int rotation)
    {
        // ---- 1. Les imprimantes (hors du thread d'interface : un reseau lent ne la fige pas)
        List<PrinterInfo> printers;
        string? systemDefault;
        (string Name, byte[]? DevMode)? classic = null;                    // imprimante par defaut + reglages, vus par l'ancienne boite Windows
        try
        {
            printers = await Task.Run(PrinterApi.ListPrinters);
            classic = await Task.Run(PrinterApi.GetClassicDefault);
            systemDefault = classic?.Name ?? await Task.Run(PrinterApi.DefaultPrinterName);
        }
        catch (Exception ex)
        {
            await ShowMessageAsync(L.T("Impression impossible"), ex.Message);
            return null;
        }
        if (printers.Count == 0)
        {
            await ShowMessageAsync(L.T("Aucune imprimante"),
                L.T("Aucune imprimante n'est installée sur cet ordinateur.\nAjoutez-en une dans Paramètres Windows > Bluetooth et appareils > Imprimantes et scanners."));
            return null;
        }

        int pageCount = doc.PageCount;
        currentPage = Math.Clamp(currentPage, 1, pageCount);

        // ---- 2. L'etat de la boite
        var baseModes = new Dictionary<string, byte[]?>();                 // DEVMODE de chaque imprimante (null = indisponible)
        var capsCache = new Dictionary<string, PrinterCaps>();
        var geoCache = new ConcurrentDictionary<string, PrinterGeometry?>();
        PrinterInfo? printer = null;                                       // imprimante chargee et prete
        List<int> pages = new();
        List<int[]> sheets = new();                                        // les feuilles (sans copies) : l'apercu les parcourt
        List<PaperInfo> papers = new();                                    // formats de papier de l'imprimante chargee
        var paperCache = new Dictionary<string, List<PaperInfo>>();
        bool valid = false, ready = false, closed = false;
        int previewIdx = 0, previewVer = 0, printerVer = 0;
        int anchorPage = -1;                                               // page affichee dans l'apercu : elle reste visible quand la disposition change
        int fitBeforeMulti = 0;                                            // echelle choisie avant de passer a plusieurs pages par feuille
        bool multiShown = false;
        IntPtr ownerHwnd = WindowNative.GetWindowHandle(this);

        // ---- 3. Les controles
        var printerBox = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        // Comme la boite Windows : on propose d'abord l'imprimante PAR DEFAUT ; a defaut, la derniere utilisee.
        string remembered = Settings.LastPrinter ?? "";
        int startIndex = printers.FindIndex(p => p.Name == systemDefault);
        if (startIndex < 0) startIndex = printers.FindIndex(p => p.Name == remembered);
        if (startIndex < 0) startIndex = 0;
        foreach (PrinterInfo p in printers)
        {
            string tags = string.Join(", ", new[] { p.Name == systemDefault ? L.T("par défaut") : null, p.WorkOffline ? L.T("hors ligne") : null, p.IsNetwork ? L.T("réseau") : null }.Where(t => t != null));
            printerBox.Items.Add(tags.Length > 0 ? $"{p.Name}  ({tags})" : p.Name);
        }

        var prefsButton = new Button { Content = L.T("Préférences de l'imprimante…"), HorizontalAlignment = HorizontalAlignment.Stretch, IsEnabled = false };
        var printerStatus = new TextBlock { Opacity = 0.7, TextWrapping = TextWrapping.Wrap, Style = CaptionStyle };

        var scopeBox = new RadioButtons();
        scopeBox.Items.Add(L.T("Toutes les pages"));
        scopeBox.Items.Add(L.F($"Page actuelle ({currentPage})"));
        scopeBox.Items.Add(L.T("Pages :"));
        scopeBox.SelectedIndex = 0;
        var rangeBox = new TextBox { PlaceholderText = L.F($"par ex. 1-5, 8, 11-{pageCount}"), Margin = new Thickness(0, -4, 0, 0) };
        var subsetBox = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        subsetBox.Items.Add(L.T("Pages paires et impaires"));
        subsetBox.Items.Add(L.T("Pages paires seulement"));
        subsetBox.Items.Add(L.T("Pages impaires seulement"));
        subsetBox.SelectedIndex = 0;

        var copiesBox = new NumberBox
        {
            Minimum = 1, Maximum = PrintLogic.MaxCopies, Value = 1, SmallChange = 1, LargeChange = 5,
            SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Inline, MinWidth = 130,
            ValidationMode = NumberBoxValidationMode.InvalidInputOverwritten
        };
        var collateBox = new CheckBox { Content = L.T("Copies assemblées"), IsChecked = true, IsEnabled = false, VerticalAlignment = VerticalAlignment.Bottom };

        var orientBox = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        orientBox.Items.Add(L.T("Automatique"));
        orientBox.Items.Add(L.T("Portrait"));
        orientBox.Items.Add(L.T("Paysage"));
        orientBox.SelectedIndex = 0;

        var colorBox = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        colorBox.Items.Add(L.T("Couleur"));
        colorBox.Items.Add(L.T("Noir et blanc"));
        colorBox.SelectedIndex = 0;

        var duplexBox = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        duplexBox.Items.Add(L.T("Recto seul"));
        duplexBox.Items.Add(L.T("Recto verso (bord long)"));
        duplexBox.Items.Add(L.T("Recto verso (bord court)"));
        duplexBox.SelectedIndex = 0;

        var fitBox = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        fitBox.Items.Add(L.T("Réduire si trop grand"));
        fitBox.Items.Add(L.T("Ajuster à la page"));
        fitBox.Items.Add(L.T("Taille réelle (100 %)"));
        fitBox.Items.Add(L.T("Personnalisée"));
        fitBox.SelectedIndex = 0;
        var scaleBox = new NumberBox
        {
            Minimum = 10, Maximum = 400, Value = 100, SmallChange = 5, LargeChange = 25, IsEnabled = false,
            SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Inline, MinWidth = 120,
            ValidationMode = NumberBoxValidationMode.InvalidInputOverwritten
        };

        var paperBox = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch, IsEnabled = false };
        paperBox.Items.Add(L.T("Format du pilote"));
        paperBox.SelectedIndex = 0;

        StackPanel Field(string label, FrameworkElement control) => new()
        {
            Spacing = 4,
            Children = { new TextBlock { Text = label, Opacity = 0.8, Style = CaptionStyle }, control }
        };
        // Options propres a l'imprimante : visibles seulement si le pilote les propose.
        var binBox = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        var mediaBox = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        var qualityBox = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        var binField = Field(L.T("Source du papier (bac)"), binBox);
        var mediaField = Field(L.T("Type de papier"), mediaBox);
        var qualityField = Field(L.T("Qualité / résolution"), qualityBox);
        binField.Visibility = mediaField.Visibility = qualityField.Visibility = Visibility.Collapsed;
        // Autres options du pilote (agrafage, perforation, bac de sortie, economie de toner...) : construites d'apres l'imprimante choisie.
        var extrasPanel = new StackPanel { Spacing = 10, Visibility = Visibility.Collapsed };
        Expander extrasSection = null!;
        bool extrasBusy = false;
        int extrasVer = 0;
        List<BinInfo> bins = new(); List<MediaInfo> medias = new(); List<ResolutionInfo> resolutions = new();

        var nupBox = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        nupBox.Items.Add(L.T("1 page par feuille"));
        nupBox.Items.Add(L.T("2 pages par feuille"));
        nupBox.Items.Add(L.T("4 pages par feuille"));
        nupBox.Items.Add(L.T("6 pages par feuille"));
        nupBox.Items.Add(L.T("9 pages par feuille"));
        nupBox.SelectedIndex = 0;
        var marginBox = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        marginBox.Items.Add(L.T("Marges de l'imprimante"));
        marginBox.Items.Add(L.T("Étroites (5 mm)"));
        marginBox.Items.Add(L.T("Moyennes (10 mm)"));
        marginBox.Items.Add(L.T("Larges (20 mm)"));
        marginBox.SelectedIndex = 0;
        var rotateBox = new CheckBox { Content = L.T("Pivoter les pages pour remplir la feuille"), IsChecked = true };
        var borderBox = new CheckBox { Content = L.T("Cadre autour des pages"), VerticalAlignment = VerticalAlignment.Bottom };
        var reverseBox = new CheckBox { Content = L.T("Imprimer dans l'ordre inverse") };

        var summary = new TextBlock { TextWrapping = TextWrapping.Wrap, Style = BodyStrongStyle };
        var hintText = new TextBlock { TextWrapping = TextWrapping.Wrap, Opacity = 0.75 };
        var errorText = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            Foreground = Res<Brush>("SystemFillColorCriticalBrush", new SolidColorBrush(Microsoft.UI.Colors.Crimson))
        };

        // ---- Apercu
        var previewImage = new Image { Stretch = Stretch.Fill };
        var paper = new Border
        {
            Background = new SolidColorBrush(Microsoft.UI.Colors.White),
            BorderBrush = Res<Brush>("ControlStrokeColorDefaultBrush", new SolidColorBrush(Microsoft.UI.Colors.Gray)),
            BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Child = previewImage, Visibility = Visibility.Collapsed
        };
        var stage = new Border
        {
            Width = PreviewBoxW + 24, Height = PreviewBoxH + 24, CornerRadius = new CornerRadius(8),
            Background = Res<Brush>("LayerOnMicaBaseAltFillColorDefaultBrush", Res<Brush>("CardBackgroundFillColorSecondaryBrush", new SolidColorBrush(Microsoft.UI.Colors.Gray))),
            Child = paper
        };
        var prevButton = new Button { Content = new FontIcon { Glyph = "\uE76B", FontSize = 12 }, IsEnabled = false };
        var nextButton = new Button { Content = new FontIcon { Glyph = "\uE76C", FontSize = 12 }, IsEnabled = false };
        AutomationProperties.SetName(prevButton, L.T("Feuille précédente"));
        AutomationProperties.SetName(nextButton, L.T("Feuille suivante"));
        ToolTipService.SetToolTip(prevButton, L.T("Feuille précédente"));
        ToolTipService.SetToolTip(nextButton, L.T("Feuille suivante"));
        var previewLabel = new TextBlock { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, Opacity = 0.8 };
        var navGrid = new Grid();
        navGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        navGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        navGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(previewLabel, 1); Grid.SetColumn(nextButton, 2);
        navGrid.Children.Add(prevButton); navGrid.Children.Add(previewLabel); navGrid.Children.Add(nextButton);

        // ---- Mise en page de la boite
        Grid Columns(FrameworkElement a, FrameworkElement b)
        {
            var g = new Grid { ColumnSpacing = 12 };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            Grid.SetColumn(b, 1);
            g.Children.Add(a); g.Children.Add(b);
            return g;
        }

        // Sections claires et repliables : l'essentiel d'abord, le detail a la demande.
        Expander Section(string title, bool expanded, params FrameworkElement[] items)
        {
            var body = new StackPanel { Spacing = 12, Padding = new Thickness(0, 4, 0, 4) };
            foreach (FrameworkElement it in items) body.Children.Add(it);
            return new Expander
            {
                Header = title, IsExpanded = expanded, Content = body,
                HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch
            };
        }
        var left = new StackPanel { Spacing = 10, Width = 400 };
        left.Children.Add(Field(L.T("Imprimante"), new StackPanel { Spacing = 6, Children = { printerBox, prefsButton, printerStatus } }));
        left.Children.Add(Section(L.T("Pages et copies"), true,
            Field(L.T("Pages à imprimer"), new StackPanel { Spacing = 6, Children = { scopeBox, rangeBox, subsetBox } }),
            Columns(Field(L.T("Copies"), copiesBox), collateBox), reverseBox));
        left.Children.Add(Section(L.T("Papier et qualité"), true,
            Field(L.T("Format du papier"), paperBox), binField, mediaField,
            Columns(Field(L.T("Orientation"), orientBox), Field(L.T("Couleur"), colorBox)),
            Field(L.T("Recto verso"), duplexBox), qualityField));
        left.Children.Add(Section(L.T("Mise en page"), false,
            Columns(Field(L.T("Pages par feuille"), nupBox), borderBox),
            Columns(Field(L.T("Mise à l'échelle"), fitBox), Field(L.T("Pourcentage"), scaleBox)),
            Field(L.T("Marges"), marginBox), rotateBox));
        extrasPanel.Visibility = Visibility.Visible;
        extrasSection = Section(L.T("Options de finition de l'imprimante"), false, extrasPanel);
        extrasSection.Visibility = Visibility.Collapsed;
        left.Children.Add(extrasSection);
        left.Children.Add(new StackPanel { Spacing = 4, Children = { summary, hintText, errorText } });

        var right = new StackPanel { Spacing = 8, Width = PreviewBoxW + 24 };
        right.Children.Add(new TextBlock { Text = L.T("Aperçu"), Style = BodyStrongStyle });
        right.Children.Add(stage);
        right.Children.Add(navGrid);

        var root = new Grid { ColumnSpacing = 28, Height = 560 };     // hauteur FIXE : replier / deplier une section ne redimensionne plus la boite
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(right, 1);
        root.Children.Add(new ScrollViewer { Content = left, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(0, 0, 14, 0) });
        root.Children.Add(right);

        var dialog = new ContentDialog
        {
            Title = L.T("Imprimer"), Content = root, PrimaryButtonText = L.T("Imprimer"), CloseButtonText = L.T("Annuler"),
            DefaultButton = ContentDialogButton.Primary, IsPrimaryButtonEnabled = false
        };
        dialog.Resources["ContentDialogMaxWidth"] = 960.0;     // large boite : controles + apercu
        dialog.Resources["ContentDialogMinWidth"] = 860.0;

        // ---- 4. Fonctions internes --------------------------------------------------------------
        int PerSheet() => PrintLogic.PagesPerSheetChoices[Math.Clamp(nupBox.SelectedIndex, 0, PrintLogic.PagesPerSheetChoices.Length - 1)];
        PrintFit CurrentFit() => PerSheet() > 1 ? PrintFit.Fit : (PrintFit)Math.Clamp(fitBox.SelectedIndex, 0, 3);
        double CurrentScale() => PrintLogic.ClampScale(scaleBox.Value);
        bool WantGray() => colorBox.SelectedIndex == 1;
        double WantMargin() => PrintLogic.MarginChoicesMm[Math.Clamp(marginBox.SelectedIndex, 0, PrintLogic.MarginChoicesMm.Length - 1)];

        bool WantLandscape()
        {
            if (orientBox.SelectedIndex == 1) return false;
            if (orientBox.SelectedIndex == 2) return true;
            int first = pages.Count > 0 ? pages[0] : currentPage;       // Automatique : suit la premiere page imprimee
            (float w, float h) = doc.GetPageSize(first - 1);
            return PrintLogic.AutoLandscape(w, h, rotation, PerSheet());
        }

        /// <summary>Parametres du pilote + nos choix (papier, orientation, couleur, recto verso, 1 seul exemplaire).</summary>
        byte[]? BuildDevMode()
        {
            if (printer == null || !baseModes.TryGetValue(printer.Name, out byte[]? baseDm) || baseDm == null) return null;
            byte[] dm = (byte[])baseDm.Clone();
            Overlay(dm);
            return dm;
        }

        /// <summary>Applique TOUS les choix de la boite (papier, orientation, couleur, recto verso, bac, type, qualite, 1 exemplaire) sur ces parametres.</summary>
        void Overlay(byte[] dm)
        {
            int paperIndex = paperBox.SelectedIndex - 1;
            if (paperIndex >= 0 && paperIndex < papers.Count) PrinterApi.SetPaper(dm, papers[paperIndex].Id);
            PrinterApi.SetLandscape(dm, WantLandscape());
            if (printer != null && capsCache.TryGetValue(printer.Name, out PrinterCaps? caps))
            {
                if (caps.Color) PrinterApi.SetColor(dm, !WantGray());
                if (caps.Duplex) PrinterApi.SetDuplex(dm, (PrintDuplex)Math.Max(0, duplexBox.SelectedIndex));
            }
            int bi = binBox.SelectedIndex - 1, mi = mediaBox.SelectedIndex - 1, qi = qualityBox.SelectedIndex - 1;
            if (bi >= 0 && bi < bins.Count) PrinterApi.SetBin(dm, bins[bi].Id);
            if (mi >= 0 && mi < medias.Count) PrinterApi.SetMediaType(dm, medias[mi].Id);
            if (qi >= 0 && qi < resolutions.Count) PrinterApi.SetResolution(dm, resolutions[qi].X, resolutions[qi].Y);
            PrinterApi.SetSingleCopy(dm);
        }

        string SheetLabel(int[] sheet)
        {
            if (sheet.Length == 1) return L.F($"Page {sheet[0]}");
            bool consecutive = true;
            for (int k = 1; k < sheet.Length; k++) if (sheet[k] != sheet[k - 1] + 1) consecutive = false;
            if (consecutive) return L.F($"Pages {sheet[0]}–{sheet[^1]}");
            return sheet.Length <= 4 ? L.T("Pages ") + string.Join(", ", sheet) : L.F($"Pages {sheet[0]}, {sheet[1]} … {sheet[^1]}");
        }

        bool recomputing = false;
        void Recompute()
        {
            // Changer un controle ici declenche ses evenements, qui rappellent Recompute : on ignore ces appels imbriques.
            if (closed || recomputing) return;
            recomputing = true;
            try { RecomputeCore(); }
            finally { recomputing = false; }
        }

        void RecomputeCore()
        {
            var scope = (PrintScope)Math.Max(0, scopeBox.SelectedIndex);
            var subset = (PrintSubset)Math.Max(0, subsetBox.SelectedIndex);
            valid = PrintLogic.TryBuildPages(scope, currentPage, rangeBox.Text, subset, pageCount, out pages, out string error);

            int copies = PrintLogic.ClampCopies(copiesBox.Value);
            int perSheet = PerSheet();
            collateBox.IsEnabled = copies > 1;
            // Plusieurs pages par feuille : chaque page est ajustee a sa case. On l'affiche (et on se souvient du choix precedent).
            if (perSheet > 1 && !multiShown) { fitBeforeMulti = fitBox.SelectedIndex; multiShown = true; fitBox.SelectedIndex = 1; }
            else if (perSheet == 1 && multiShown) { multiShown = false; fitBox.SelectedIndex = Math.Clamp(fitBeforeMulti, 0, 3); }
            fitBox.IsEnabled = perSheet == 1;
            rotateBox.IsEnabled = perSheet == 1;
            scaleBox.IsEnabled = perSheet == 1 && fitBox.SelectedIndex == 3;

            hintText.Text = ""; errorText.Text = "";
            sheets = valid ? PrintLogic.BuildSheets(pages, perSheet, reverseBox.IsChecked == true, 1, false) : new List<int[]>();
            if (valid)
            {
                string n = pages.Count == 1 ? L.T("1 page") : pages.Count + L.T(" pages");
                string f = sheets.Count == 1 ? L.T("1 feuille") : sheets.Count + L.T(" feuilles");
                summary.Text = copies > 1 ? L.F($"{n} · {f} × {copies} copies = {sheets.Count * copies} feuilles") : $"{n} · {f}";
            }
            else
            {
                summary.Text = "";
                if (scope == PrintScope.Range && string.IsNullOrWhiteSpace(rangeBox.Text)) hintText.Text = error;
                else errorText.Text = error;
            }

            dialog.IsPrimaryButtonEnabled = valid && ready;
            if (valid)
            {
                // L'apercu reste sur la page qu'on regardait (changement de pages par feuille, ordre inverse, pages paires...).
                int at = anchorPage > 0 ? sheets.FindIndex(sh => Array.IndexOf(sh, anchorPage) >= 0) : -1;
                previewIdx = at >= 0 ? at : Math.Clamp(previewIdx, 0, sheets.Count - 1);
                if (at < 0 && sheets.Count > 0) anchorPage = sheets[previewIdx][0];
            }
            prevButton.IsEnabled = valid && previewIdx > 0;
            nextButton.IsEnabled = valid && previewIdx < sheets.Count - 1;
            SchedulePreview();
        }

        async void SchedulePreview()
        {
            int ver = ++previewVer;
            if (!valid || !ready || printer == null || sheets.Count == 0)
            {
                paper.Visibility = Visibility.Collapsed;
                previewLabel.Text = "";
                return;
            }
            try
            {
                await Task.Delay(150);                       // on attend que la saisie se calme
                if (ver != previewVer || closed) return;

                PrinterInfo p = printer;
                byte[]? dm = BuildDevMode();
                bool landscape = WantLandscape();
                int idx = Math.Clamp(previewIdx, 0, sheets.Count - 1);
                int[] sheet = sheets[idx];
                PrintFit fit = CurrentFit();
                double scale = CurrentScale();
                int perSheet = PerSheet();
                bool border = borderBox.IsChecked == true, gray = WantGray();
                bool autoRot = rotateBox.IsChecked == true; double marginMm = WantMargin();
                int total = sheets.Count;

                PreviewData? data = await Task.Run(() => MakePreview(doc, p, dm, landscape, sheet, rotation, fit, scale, perSheet, border, gray, geoCache, autoRot, marginMm));
                if (ver != previewVer || closed || data == null) return;

                var bmp = new WriteableBitmap(data.W, data.H);
                using (Stream stream = bmp.PixelBuffer.AsStream())
                    stream.Write(data.Bgra, 0, data.Bgra.Length);
                bmp.Invalidate();

                previewImage.Source = bmp;
                previewImage.Width = Math.Max(1, data.PaperW);
                previewImage.Height = Math.Max(1, data.PaperH);
                paper.Visibility = Visibility.Visible;
                previewLabel.Text = total > 1 ? L.F($"{SheetLabel(sheet)}  ·  feuille {idx + 1} / {total}") : SheetLabel(sheet);
            }
            catch (Exception)
            {
                // L'apercu est un confort : en cas de souci on le masque, l'impression reste possible.
                if (ver == previewVer && !closed) { paper.Visibility = Visibility.Collapsed; previewLabel.Text = ""; }
            }
        }

        /// <summary>Reflete dans nos controles ce que le pilote a change entre "avant" et "apres" (boite du pilote, ou option avancee).</summary>
        void SyncFrom(byte[] sent, byte[] back)
        {
            short? s1 = PrinterApi.GetPaper(sent), s2 = PrinterApi.GetPaper(back);
            if (s2 != null && s1 != s2)
            {
                int found = papers.FindIndex(x => x.Id == s2.Value);
                paperBox.SelectedIndex = found >= 0 ? found + 1 : 0;
            }
            bool? o1 = PrinterApi.GetLandscape(sent), o2 = PrinterApi.GetLandscape(back);
            if (o2 != null && o1 != o2) orientBox.SelectedIndex = o2 == true ? 2 : 1;
            bool? c1 = PrinterApi.GetColor(sent), c2 = PrinterApi.GetColor(back);
            if (c2 != null && c1 != c2 && colorBox.IsEnabled) colorBox.SelectedIndex = c2 == true ? 0 : 1;
            PrintDuplex? d1 = PrinterApi.GetDuplex(sent), d2 = PrinterApi.GetDuplex(back);
            if (d2 != null && d1 != d2 && duplexBox.IsEnabled) duplexBox.SelectedIndex = (int)d2.Value;
            short? b1 = PrinterApi.GetBin(sent), b2 = PrinterApi.GetBin(back);
            if (b2 != null && b1 != b2) binBox.SelectedIndex = Math.Max(0, bins.FindIndex(x => x.Id == b2.Value) + 1);
            int? m1 = PrinterApi.GetMediaType(sent), m2 = PrinterApi.GetMediaType(back);
            if (m2 != null && m1 != m2) mediaBox.SelectedIndex = Math.Max(0, medias.FindIndex(x => x.Id == m2.Value) + 1);
            var q1 = PrinterApi.GetResolution(sent); var q2 = PrinterApi.GetResolution(back);
            if (q2 != null && q1 != q2) qualityBox.SelectedIndex = Math.Max(0, resolutions.FindIndex(x => x.X == q2.Value.X && x.Y == q2.Value.Y) + 1);
        }

        /// <summary>Options deja presentes dans nos controles (ou gerees par le programme) : on ne les repete pas.</summary>
        bool CoveredByDialog(string key) => key switch
        {
            "PageMediaSize" or "PageOrientation" or "JobPageOrderAllDocuments" or "JobCopiesAllDocuments" or "DocumentCopiesAllPages" or "JobCollateAllDocuments"
                or "DocumentCollate" or "JobNUpAllDocumentsContiguously" or "DocumentNUp" or "PageScaling" or "PageImageableSize" => true,
            "PageOutputColor" => colorBox.IsEnabled,
            "JobDuplexAllDocumentsContiguously" or "DocumentDuplex" => duplexBox.IsEnabled,
            "JobInputBin" or "PageInputBin" or "DocumentInputBin" => binField.Visibility == Visibility.Visible,
            "PageMediaType" => mediaField.Visibility == Visibility.Visible,
            "PageResolution" or "PageOutputQuality" => qualityField.Visibility == Visibility.Visible,
            _ => false
        };

        /// <summary>Relit les options du pilote pour ces parametres et reconstruit la liste.</summary>
        async void RefreshExtras(byte[]? dm)
        {
            int my = ++extrasVer;
            if (printer == null || dm == null) { extrasPanel.Children.Clear(); extrasSection.Visibility = Visibility.Collapsed; return; }
            string name = printer.Name;
            List<PtFeature> feats;
            try { feats = await Task.Run(() => PrintTicketApi.Query(name, dm)); }
            catch (Exception) { feats = new(); }
            if (my != extrasVer || closed || printer == null || printer.Name != name) return;

            extrasBusy = true;
            try
            {
            extrasPanel.Children.Clear();
            var shown = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (PtFeature f in feats.Where(x => PrintTicketApi.IsFriendly(x.Key) && !CoveredByDialog(x.Key)))
            {
                if (!shown.Add(f.Display)) continue;                     // jamais deux fois la meme option
                var box = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch, PlaceholderText = L.T("Défaut du pilote") };
                foreach (PtOption o in f.Options) box.Items.Add(o.Display);
                box.SelectedIndex = f.Selected;
                PtFeature feat = f;
                box.SelectionChanged += (_, _) =>
                {
                    if (extrasBusy || box.SelectedIndex < 0 || box.SelectedIndex >= feat.Options.Count) return;
                    ApplyExtra(feat.Name, feat.Options[box.SelectedIndex].Name);
                };
                extrasPanel.Children.Add(Field(f.Display, box));
            }
            bool any = extrasPanel.Children.Count > 0;
            extrasSection.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
            extrasSection.Header = L.T("Options de finition de l'imprimante (") + extrasPanel.Children.Count + ")";
            }
            catch (Exception) { extrasSection.Visibility = Visibility.Collapsed; }
            finally { extrasBusy = false; }       // ne jamais rester bloque : sinon plus aucune option ne serait appliquee
        }

        /// <summary>Applique une option du pilote, puis resynchronise tout (le pilote peut corriger d'autres options en conflit).</summary>
        async void ApplyExtra(string feature, string option)
        {
            if (printer == null) return;
            byte[]? sent = BuildDevMode();
            if (sent == null) return;
            string name = printer.Name;
            errorText.Text = "";
            byte[]? back;
            try { back = await Task.Run(() => PrintTicketApi.SetOption(name, sent, feature, option)); }
            catch (Exception) { back = null; }        // pilote qui plante ou imprimante deconnectee : message normal, pas d'erreur
            if (closed || printer == null || printer.Name != name) return;
            if (back == null) { errorText.Text = L.T("Cette option n'a pas pu être appliquée par le pilote."); RefreshExtras(sent); return; }
            baseModes[name] = back;
            SyncFrom(sent, back);
            geoCache.Clear();
            RefreshExtras(back);
            Recompute();
        }

        async void LoadPrinter(PrinterInfo p)
        {
            int my = ++printerVer;
            ready = false;
            dialog.IsPrimaryButtonEnabled = false;
            prefsButton.IsEnabled = false;
            printerStatus.Text = L.T("Connexion à l'imprimante…");

            if (!baseModes.ContainsKey(p.Name) || !capsCache.ContainsKey(p.Name) || !paperCache.ContainsKey(p.Name))
            {
                byte[]? dm = null;
                PrinterCaps caps = new(true, false);
                List<PaperInfo> list = new();
                try
                {
                    // Imprimante par defaut : on part des reglages de l'ancienne boite Windows ; sinon, des reglages du pilote.
                    byte[]? seed = classic is { } cd && cd.Name == p.Name ? cd.DevMode : null;
                    (dm, caps, list) = await Task.Run(() => (seed != null ? PrinterApi.Validate(p.Name, seed) : PrinterApi.GetDefaultDevMode(p.Name), PrinterApi.GetCaps(p), PrinterApi.GetPapers(p)));
                }
                catch (Exception swallowed) { Diag.Note("MainWindow.Print:554", swallowed); }
                baseModes[p.Name] = dm;
                capsCache[p.Name] = caps;
                paperCache[p.Name] = list;
            }
            if (my != printerVer || closed) return;

            PrinterCaps c = capsCache[p.Name];
            printer = p;
            papers = paperCache[p.Name];
            paperBox.Items.Clear();
            paperBox.Items.Add(L.T("Format du pilote"));
            foreach (PaperInfo pi in papers) paperBox.Items.Add(pi.Name);
            paperBox.SelectedIndex = 0;
            paperBox.IsEnabled = papers.Count > 0;

            // Bac, type de papier, qualite : seulement ce que le pilote declare
            bins = c.BinList.ToList(); medias = c.MediaList.ToList(); resolutions = c.ResolutionList.ToList();
            void Fill(ComboBox box, string first, IEnumerable<string> items, FrameworkElement field, bool supported)
            {
                box.Items.Clear(); box.Items.Add(first);
                foreach (string it in items) box.Items.Add(it);
                box.SelectedIndex = 0;
                field.Visibility = supported && box.Items.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
            }
            Fill(binBox, L.T("Sélection automatique"), bins.Select(b => b.Name), binField, c.Supports(PrinterApi.DM_DEFAULTSOURCE));
            Fill(mediaBox, L.T("Défaut du pilote"), medias.Select(m => m.Name), mediaField, c.Supports(PrinterApi.DM_MEDIATYPE));
            Fill(qualityBox, L.T("Défaut du pilote"), resolutions.Select(r => r.Label), qualityField, c.Supports(PrinterApi.DM_PRINTQUALITY) && c.Supports(PrinterApi.DM_YRESOLUTION));
            orientBox.IsEnabled = c.CanOrient;
            if (!c.CanOrient) orientBox.SelectedIndex = 1;

            colorBox.IsEnabled = c.Color;
            if (!c.Color) colorBox.SelectedIndex = 1;
            duplexBox.IsEnabled = c.Duplex;
            if (!c.Duplex) duplexBox.SelectedIndex = 0;
            // Les reglages de depart sont ceux de Windows / du pilote pour CETTE imprimante (papier, couleur, recto verso, bac, type, qualite).
            if (baseModes[p.Name] is { } startDm && startDm.Length >= 76)
            {
                var blank = (byte[])startDm.Clone();
                Array.Clear(blank, 72, 4);              // dmFields = 0 : rien n'est "defini" dans la copie, tout ce que startDm definit est repris
                SyncFrom(blank, startDm);
                if (orientBox.SelectedIndex == 1) orientBox.SelectedIndex = 0;   // portrait = defaut courant : on reste en "Automatique"
            }
            prefsButton.IsEnabled = baseModes[p.Name] != null;
            printerStatus.Text = !c.Color ? L.T("Imprimante monochrome.") : "";
            ready = true;
            Recompute();
            RefreshExtras(baseModes[p.Name]);

            // Etat donne par le spouleur Windows (peut etre lent pour une imprimante reseau : apres l'affichage de la boite)
            PrinterState st = await Task.Run(() => PrinterApi.GetState(p.Name));
            if (my != printerVer || closed) return;
            string problem = PrinterApi.DescribeState(st, out bool warn);
            var info = new List<string>();
            info.Add(problem.Length > 0 ? problem : L.T("Prête"));
            if (st.Jobs > 0) info.Add(st.Jobs == 1 ? L.T("1 document en attente") : st.Jobs + L.T(" documents en attente"));
            if (st.Location != null) info.Add(st.Location);
            if (st.Comment != null) info.Add(st.Comment);
            if (!c.Color) info.Add(L.T("monochrome"));
            if (c.Duplex) info.Add(L.T("recto verso disponible"));
            printerStatus.Text = string.Join("  ·  ", info);
            printerStatus.Foreground = warn ? Res<Brush>("SystemFillColorCautionBrush", new SolidColorBrush(Microsoft.UI.Colors.DarkOrange)) : Res<Brush>("TextFillColorSecondaryBrush", new SolidColorBrush(Microsoft.UI.Colors.Gray));
        }

        // ---- 5. Evenements ------------------------------------------------------------------------
        printerBox.SelectionChanged += (_, _) =>
        {
            int i = printerBox.SelectedIndex;
            if (i >= 0 && i < printers.Count) LoadPrinter(printers[i]);
        };
        scopeBox.SelectionChanged += (_, _) => Recompute();
        rangeBox.TextChanged += (_, _) => { if (scopeBox.SelectedIndex != 2) scopeBox.SelectedIndex = 2; else Recompute(); };
        rangeBox.GotFocus += (_, _) => { if (scopeBox.SelectedIndex != 2) scopeBox.SelectedIndex = 2; };
        subsetBox.SelectionChanged += (_, _) => Recompute();
        copiesBox.ValueChanged += (_, _) => Recompute();
        reverseBox.Click += (_, _) => Recompute();
        paperBox.SelectionChanged += (_, _) => Recompute();
        orientBox.SelectionChanged += (_, _) => Recompute();
        colorBox.SelectionChanged += (_, _) => Recompute();
        duplexBox.SelectionChanged += (_, _) => Recompute();
        binBox.SelectionChanged += (_, _) => Recompute();
        mediaBox.SelectionChanged += (_, _) => Recompute();
        qualityBox.SelectionChanged += (_, _) => Recompute();
        nupBox.SelectionChanged += (_, _) => Recompute();
        borderBox.Click += (_, _) => Recompute();
        fitBox.SelectionChanged += (_, _) => Recompute();
        marginBox.SelectionChanged += (_, _) => Recompute();
        rotateBox.Click += (_, _) => Recompute();
        scaleBox.ValueChanged += (_, _) => Recompute();
        void GoSheet(int idx)
        {
            if (!valid || idx < 0 || idx >= sheets.Count) return;
            previewIdx = idx;
            anchorPage = sheets[idx][0];
            Recompute();
        }
        stage.PointerWheelChanged += (_, e) =>                         // molette sur l'apercu : feuille precedente / suivante
        {
            int delta = e.GetCurrentPoint(stage).Properties.MouseWheelDelta;
            if (delta > 0) GoSheet(previewIdx - 1); else if (delta < 0) GoSheet(previewIdx + 1);
            e.Handled = true;
        };
        prevButton.Click += (_, _) => GoSheet(previewIdx - 1);
        nextButton.Click += (_, _) => GoSheet(previewIdx + 1);

        prefsButton.Click += (_, _) =>
        {
            if (printer == null) return;
            byte[]? sent = BuildDevMode();
            if (sent == null) return;
            try
            {
                byte[]? back = PrinterApi.ShowProperties(ownerHwnd, printer.Name, sent);   // boite du PILOTE (bloquante)
                if (back == null) return;                                                  // annule
                baseModes[printer.Name] = back;

                // Ce que l'utilisateur a change dans le pilote est reflete dans notre boite.
                SyncFrom(sent, back);
                RefreshExtras(back);
                geoCache.Clear();
                Recompute();
            }
            catch (Exception ex) { errorText.Text = L.T("Préférences indisponibles : ") + ex.Message; }
        };

        dialog.PrimaryButtonClick += (_, args) => { if (!valid || !ready) args.Cancel = true; };
        dialog.Closed += (_, _) => closed = true;
        dialog.Opened += (_, _) => { printerBox.SelectedIndex = startIndex; };   // declenche LoadPrinter

        // ---- 6. Affichage et resultat -------------------------------------------------------------
        ContentDialogResult result = await ShowDialogAsync(dialog);
        if (result != ContentDialogResult.Primary || !valid || !ready || printer == null) return null;
        PrinterInfo printerFinal = printer;          // copie figee : l'imprimante ne peut plus changer pendant l'attente ci-dessous

        // Orientation, recto verso et couleur sont imposes aussi par le PrintTicket : certains pilotes ignorent le DEVMODE classique.
        byte[]? finalDm = BuildDevMode();
        if (finalDm != null)
        {
            string pn = printerFinal.Name;
            byte[] sentDm = finalDm;
            bool land = WantLandscape();
            PrintDuplex? dup = duplexBox.IsEnabled ? (PrintDuplex)Math.Max(0, duplexBox.SelectedIndex) : null;
            bool? col = colorBox.IsEnabled ? !WantGray() : null;
            byte[]? forced = await Task.Run(() => PrintTicketApi.Enforce(pn, sentDm, land, dup, col));
            if (forced != null)
            {
                finalDm = forced;
                Overlay(finalDm);                       // on remet tous nos choix par-dessus : rien ne peut etre perdu
            }
        }
        return new PrintRequest(printerFinal.Name, finalDm, pages, PrintLogic.ClampCopies(copiesBox.Value),
                                collateBox.IsChecked == true, reverseBox.IsChecked == true, PerSheet(),
                                borderBox.IsChecked == true, CurrentFit(), CurrentScale(), WantGray(),
                                rotateBox.IsChecked == true, WantMargin());
    }

    // =========================================================================
    //  APERCU : meme calcul de placement que l'impression (PrintLogic.PlaceSheet)
    //  On dessine la FEUILLE entiere (papier blanc) avec ses pages, a 1,5 x la resolution ecran.
    // =========================================================================
    private static unsafe PreviewData? MakePreview(PdfDocument doc, PrinterInfo printer, byte[]? devMode, bool landscape,
                                                   int[] sheet, int rotation, PrintFit fit, double scalePercent,
                                                   int pagesPerSheet, bool border, bool gray,
                                                   ConcurrentDictionary<string, PrinterGeometry?> cache,
                                                   bool autoRotate = true, double marginMm = 0)
    {
        string key = printer.Name + "|" + (devMode == null ? "" : Convert.ToHexString(devMode));
        if (!cache.TryGetValue(key, out PrinterGeometry? g))
        {
            byte[]? validated = devMode == null ? null : PrinterApi.Validate(printer.Name, devMode);
            g = PrinterApi.GetGeometry(printer.Name, validated);
            cache[key] = g;
        }
        g ??= PrinterGeometry.Fallback(landscape);

        const double Sharp = 1.5;
        double k = Sharp * Math.Min(PreviewBoxW / g.PhysW, PreviewBoxH / g.PhysH);     // pixels imprimante -> pixels du bitmap
        int pw = Math.Max(1, (int)Math.Round(g.PhysW * k)), ph = Math.Max(1, (int)Math.Round(g.PhysH * k));

        var sizes = new List<(double W, double H)>(sheet.Length);
        foreach (int page in sheet)
        {
            (float w, float h) = doc.GetPageSize(page - 1);
            sizes.Add((w, h));
        }
        (int, int, int, int)? mg = marginMm > 0 ? PrintLogic.MarginPx(marginMm, g.DpiX, g.DpiY, g.PhysW, g.PhysH, g.OffX, g.OffY, g.AreaW, g.AreaH) : null;
        List<SheetLayout> places = PrintLogic.PlaceSheet(sizes, rotation, g.DpiX, g.DpiY, g.AreaW, g.AreaH, pagesPerSheet, fit, scalePercent, autoRotate, mg);

        var bgra = new byte[pw * ph * 4];
        Array.Fill(bgra, (byte)255);                                                    // papier blanc

        for (int i = 0; i < sheet.Length && i < places.Count; i++)
        {
            SheetLayout lay = places[i];
            double dx = (g.OffX + lay.X) * k, dy = (g.OffY + lay.Y) * k, dw = lay.DestW * k, dh = lay.DestH * k;
            if (dw < 1 || dh < 1) continue;

            double rotW = lay.Rotation % 180 != 0 ? sizes[i].H : sizes[i].W;
            float scale = (float)(Math.Clamp(dw, 8, 2400) / rotW);
            using NativeDib dib = doc.RenderDib(sheet[i] - 1, scale, scale, lay.Rotation);
            if (gray) PdfPrinter.ToGray(dib);
            if (border) PdfPrinter.DrawBorder(dib);

            int x0 = Math.Max(0, (int)Math.Floor(dx)), x1 = Math.Min(pw, (int)Math.Ceiling(dx + dw));
            int y0 = Math.Max(0, (int)Math.Floor(dy)), y1 = Math.Min(ph, (int)Math.Ceiling(dy + dh));
            if (x1 <= x0 || y1 <= y0) continue;

            fixed (byte* dst0 = bgra)
            {
                for (int y = y0; y < y1; y++)
                {
                    int sy = Math.Clamp((int)((y + 0.5 - dy) / dh * dib.Height), 0, dib.Height - 1);
                    byte* srcRow = (byte*)dib.Pointer + (long)sy * dib.Stride;
                    byte* dst = dst0 + ((long)y * pw + x0) * 4;
                    for (int x = x0; x < x1; x++)
                    {
                        int sx = Math.Clamp((int)((x + 0.5 - dx) / dw * dib.Width), 0, dib.Width - 1);
                        byte* src = srcRow + sx * 3;
                        dst[0] = src[0]; dst[1] = src[1]; dst[2] = src[2]; dst[3] = 255;
                        dst += 4;
                    }
                }
            }
        }

        return new PreviewData(bgra, pw, ph, pw / Sharp, ph / Sharp);
    }
}
