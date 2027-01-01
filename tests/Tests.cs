using System;
using System.Collections.Generic;
using System.Linq;
using Scandium;

static class T
{
    static int fails, total;
    static void Eq(string name, double actual, double expected, double tol = 0.51)
    {
        total++;
        if (Math.Abs(actual - expected) > tol) { fails++; Console.WriteLine($"  ECHEC {name}: obtenu {actual:0.###}, attendu {expected:0.###}"); }
    }
    static void True(string name, bool cond) { total++; if (!cond) { fails++; Console.WriteLine($"  ECHEC {name}"); } }

    static PageLayout Make(int n, double wPt = 595, double hPt = 842, double vw = 800, double vh = 600)
    {
        var sizes = Enumerable.Range(0, n).Select(_ => new SizeD(wPt, hPt)).ToList();
        var pl = new PageLayout(sizes, null);
        pl.SetViewport(new SizeD(vw, vh));
        return pl;
    }

    static int Main()
    {
        const double U = 96.0 / 72.0;
        double pw = 595 * U, ph = 842 * U;

        Console.WriteLine("1. Une page continue, ajuster à la largeur");
        var a = Make(3); a.Initialize(PageArrangement.Single, true, Z.FitWidth, 0);
        Eq("zoom largeur", a.ZoomReal, (800 - 12) / pw, 0.0005);
        Eq("page1 Y = marge haute", a.Page(1).Pos.Y, 5);
        Eq("page2 Y", a.Page(2).Pos.Y, a.Page(1).Pos.Bottom + 4);
        Eq("hauteur canevas", a.Canvas.H, a.Page(3).Pos.Bottom + 7);
        Eq("page courante au départ", a.CurrentPageNo(), 1);

        Console.WriteLine("2. Une page non continue, ajuster à la page");
        var b = Make(3); b.Initialize(PageArrangement.Single, false, Z.FitPage, 0);
        double zfp = Math.Min((800 - 12) / pw, (600 - 12) / ph);
        Eq("zoom page", b.ZoomReal, zfp, 0.0005);
        True("seule la page 1 est affichée", b.Page(1).Shown && !b.Page(2).Shown);
        Eq("canevas = fenêtre (tient entièrement)", b.Canvas.H, 600);
        Eq("page centrée horizontalement", b.Page(1).Pos.X + b.Page(1).Pos.W / 2, 400, 1.0);

        Console.WriteLine("3. Deux pages (facing)");
        var c = Make(5, vw: 1400, vh: 700); c.Initialize(PageArrangement.Facing, true, Z.FitPage, 0);
        True("page2 à droite de page1", c.Page(2).Pos.X > c.Page(1).Pos.Right);
        Eq("même rangée", c.Page(2).Pos.Y, c.Page(1).Pos.Y);
        Eq("page3 sous page1", c.Page(3).Pos.Y, c.Page(1).Pos.Bottom + 4);
        Eq("espacement entre colonnes", c.Page(2).Pos.X - c.Page(1).Pos.Right, 4, 0.01);

        Console.WriteLine("4. Livre (couverture seule)");
        var d = Make(5, vw: 1400, vh: 700); d.Initialize(PageArrangement.Book, true, Z.FitPage, 0);
        True("couverture à droite (colonne vide à gauche)", d.Page(1).Pos.X > 1400 / 2 - 5);
        Eq("pages 2 et 3 sur la même rangée", d.Page(3).Pos.Y, d.Page(2).Pos.Y);
        True("page 2 avant page 3", d.Page(2).Pos.X < d.Page(3).Pos.X);
        var d2 = Make(5, vw: 1400, vh: 700); d2.Initialize(PageArrangement.Book, false, Z.FitPage, 0);
        Eq("couverture seule centrée (non continu)", d2.Page(1).Pos.X + d2.Page(1).Pos.W / 2, 700, 1.0);
        d2.GoToPage(3);
        True("après GoToPage(3) : pages 2 et 3 affichées", d2.StartPage == 2 && d2.Page(2).Shown && d2.Page(3).Shown && !d2.Page(1).Shown);

        Console.WriteLine("5. Lecture droite -> gauche");
        var e = Make(4, vw: 1400, vh: 700); e.R2L = true; e.Initialize(PageArrangement.Facing, true, Z.FitPage, 0);
        True("page1 à droite de page2", e.Page(1).Pos.X > e.Page(2).Pos.X);

        Console.WriteLine("6. Aller à une page, défilement");
        var f = Make(10); f.Initialize(PageArrangement.Single, true, 100, 0);
        f.GoToPage(4);
        Eq("ViewY = haut de la page 4 - marge", f.ViewY, f.Page(4).Pos.Y - 5);
        Eq("page courante = 4", f.CurrentPageNo(), 4);
        f.GoToPage(7, 100);
        Eq("avec décalage", f.ViewY, f.Page(7).Pos.Y - 5 + 100);
        f.GoToLastPage();
        Eq("dernière page", f.CurrentPageNo(), 10);
        f.GoToFirstPage();
        Eq("première page", f.CurrentPageNo(), 1);

        Console.WriteLine("7. Défilement avec changement de page (mode non continu)");
        var g = Make(4); g.Initialize(PageArrangement.Single, false, 100, 0);
        g.GoToPage(1);
        g.ScrollYBy(100000, false);
        Eq("tout en bas de la page 1", g.ViewY, g.MaxViewY, 0.6);
        g.ScrollYBy(50, true);
        Eq("passage à la page 2", g.StartPage, 2);
        Eq("en haut de la page 2", g.ViewY, 0, 0.6);
        g.ScrollYBy(-50, true);
        Eq("retour à la page 1", g.StartPage, 1);
        Eq("en bas de la page 1", g.ViewY, g.MaxViewY, 0.6);

        Console.WriteLine("8. Changement de mode : la page courante est conservée");
        var h = Make(10); h.Initialize(PageArrangement.Single, true, 100, 0);
        h.GoToPage(6);
        h.SetDisplayMode(PageArrangement.Facing, true);
        True("page 6 (ou sa rangée 5) visible", h.CurrentPageNo() == 5 || h.CurrentPageNo() == 6);
        h.SetDisplayMode(PageArrangement.Single, false);
        True("une seule page affichée", h.Page(h.StartPage).Shown && h.Page(h.StartPage + 1).Shown == false);

        Console.WriteLine("9. Zoom : pas de zoom (logique de SumatraPDF)");
        var z = Make(3, vw: 3000, vh: 3000); z.Initialize(PageArrangement.Single, true, 100, 0);
        Eq("zoom + depuis 100", z.GetNextZoomStep(true), 125);
        Eq("zoom - depuis 100", z.GetNextZoomStep(false), 75);
        z.SetZoomVirtual(125); Eq("zoom 125 appliqué", z.ZoomReal, 1.25, 0.0001);
        z.ZoomIn(); Eq("puis 150", z.ZoomVirtual, 150);
        z.SetZoomVirtual(10000); Eq("plafonné à 6400", z.ZoomVirtual, 6400);
        z.SetZoomVirtual(1); Eq("plancher à 8,33", z.ZoomVirtual, 8.33, 0.001);
        var z1 = Make(3); z1.Initialize(PageArrangement.Single, true, 100, 0);    // fenêtre 800x600 : largeur = 99,3 %
        Eq("zoom - depuis 100 passe par 'Ajuster la largeur' (99,3 %)", z1.GetNextZoomStep(false), Z.FitWidth);
        var z2 = Make(3); z2.Initialize(PageArrangement.Single, true, Z.FitPage, 0);
        double up = z2.GetNextZoomStep(true);
        True($"depuis 'Ajuster la page' (52 %) le zoom + donne {up} : niveau ou mode supérieur", up == Z.FitWidth || up == 66.67);
        Eq("depuis 'Ajuster la page' le zoom - donne 50", z2.GetNextZoomStep(false), 50);

        Console.WriteLine("10. Zoom sous le curseur : le point reste fixe");
        var m = Make(3); m.Initialize(PageArrangement.Single, true, 100, 0);
        m.GoToPage(2, 200);
        var fix = new PointD(300, 250);
        var cpt = new PointD(fix.X + m.ViewX, fix.Y + m.ViewY);
        int pg = m.PageNoByPoint(cpt);
        double fxr = (cpt.X - m.Page(pg).Pos.X) / m.Page(pg).Pos.W, fyr = (cpt.Y - m.Page(pg).Pos.Y) / m.Page(pg).Pos.H;
        m.SetZoomVirtual(200, fix);
        var p2 = m.Page(pg);
        Eq("X du point conservé", p2.Pos.X + fxr * p2.Pos.W - m.ViewX, fix.X, 1.0);
        Eq("Y du point conservé", p2.Pos.Y + fyr * p2.Pos.H - m.ViewY, fix.Y, 1.0);

        Console.WriteLine("11. Rotation");
        var r = Make(2); r.Initialize(PageArrangement.Single, true, 100, 0);
        double w0 = r.Page(1).Pos.W, h0 = r.Page(1).Pos.H;
        r.SetRotation(90);
        Eq("largeur ↔ hauteur après rotation", r.Page(1).Pos.W, h0, 1.0);
        Eq("hauteur ↔ largeur après rotation", r.Page(1).Pos.H, w0, 1.0);

        Console.WriteLine("12. Historique de navigation (Alt+Gauche / Alt+Droite)");
        var n = Make(10); n.Initialize(PageArrangement.Single, true, 100, 0);
        n.GoToPage(1);
        n.GoToPage(5, 0, true);    // saut mémorisé
        n.GoToPage(9, 0, true);
        True("on peut revenir", n.CanNavigate(-1));
        n.Navigate(-1); Eq("retour à la page 5", n.CurrentPageNo(), 5);
        n.Navigate(-1); Eq("retour à la page 1", n.CurrentPageNo(), 1);
        True("plus de retour possible", !n.CanNavigate(-1));
        n.Navigate(+1); Eq("suivant : page 5", n.CurrentPageNo(), 5);
        n.Navigate(+1); Eq("suivant : page 9", n.CurrentPageNo(), 9);
        True("plus de suivant", !n.CanNavigate(+1));

        Console.WriteLine("13. Ajuster au contenu");
        var sizes = Enumerable.Range(0, 3).Select(_ => new SizeD(595, 842)).ToList();
        var cc = new PageLayout(sizes, p => new RectD(100, 100, 395, 600));     // contenu au centre de la page
        cc.SetViewport(new SizeD(800, 600));
        cc.Initialize(PageArrangement.Single, true, Z.FitContent, 0);
        double zc = (800 - 12) / (395 * U);
        Eq("zoom contenu (limité par la largeur ou la hauteur)", cc.ZoomReal, Math.Min(zc, (600 - 12) / (600 * U)), 0.01);
        cc.GoToPage(2);
        True("la vue démarre au début du contenu (marge blanche rognée)", cc.ViewY > cc.Page(2).Pos.Y - 5);

        Console.WriteLine("14. Redimensionnement de la fenêtre garde la page (ajuster la page)");
        var s = Make(5); s.Initialize(PageArrangement.Single, true, Z.FitPage, 0);
        s.GoToPage(3);
        s.SetViewport(new SizeD(1000, 800));
        Eq("page courante conservée", s.CurrentPageNo(), 3);


        Console.WriteLine("15. Raccourcis (table de SumatraPDF)");
        True("Ctrl+O -> ouvrir", Commands.TryFind('O', Mod.Ctrl, out var c1) && c1 == Cmd.OpenFile);
        True("F3 -> suivant", Commands.TryFind(114, Mod.None, out var c2) && c2 == Cmd.FindNext);
        True("Maj+F3 -> précédent", Commands.TryFind(114, Mod.Shift, out var c3) && c3 == Cmd.FindPrev);
        True("Alt+Gauche -> retour", Commands.TryFind(37, Mod.Alt, out var c4) && c4 == Cmd.NavigateBack);
        True("Retour arrière -> retour", Commands.TryFind(8, Mod.None, out var c5) && c5 == Cmd.NavigateBack);
        True("Ctrl+Maj+T -> rouvrir", Commands.TryFind('T', Mod.Ctrl | Mod.Shift, out var c6) && c6 == Cmd.ReopenLastClosed);
        True("J -> défiler bas", Commands.TryFind('J', Mod.None, out var c7) && c7 == Cmd.ScrollDown);
        True("F12 -> panneau", Commands.TryFind(123, Mod.None, out var c8) && c8 == Cmd.ToggleSidebar);
        True("Ctrl+B -> favori", Commands.TryFind('B', Mod.Ctrl, out var c9) && c9 == Cmd.FavoriteToggle);
        True("'[' -> pivoter gauche", Commands.TryFind(219, Mod.None, out var c10) && c10 == Cmd.RotateLeft);
        True("Maj+Ctrl+'+' -> pivoter droite", Commands.TryFind(187, Mod.Ctrl | Mod.Shift, out var c11) && c11 == Cmd.RotateRight);
        True("Ctrl+'+' -> zoom avant", Commands.TryFind(187, Mod.Ctrl, out var c12) && c12 == Cmd.ZoomIn);
        True("Ctrl+0 -> ajuster page", Commands.TryFind('0', Mod.Ctrl, out var c13) && c13 == Cmd.ZoomFitPage);
        True("Ctrl+K -> palette", Commands.TryFind('K', Mod.Ctrl, out var c14) && c14 == Cmd.CommandPalette);
        True("A -> surligner", Commands.TryFind('A', Mod.None, out var a1) && a1 == Cmd.CreateAnnotHighlight);
        True("U -> souligner", Commands.TryFind('U', Mod.None, out var a2) && a2 == Cmd.CreateAnnotUnderline);
        True("Ctrl+Suppr -> supprimer l'annotation", Commands.TryFind(46, Mod.Ctrl, out var a3) && a3 == Cmd.DeleteAnnotation);
        True("Ctrl+Maj+S -> enregistrer les annotations", Commands.TryFind('S', Mod.Ctrl | Mod.Shift, out var a4) && a4 == Cmd.SaveAnnotations);
        True("Ctrl+S reste enregistrer sous", Commands.TryFind('S', Mod.Ctrl, out var a5) && a5 == Cmd.SaveAs);
        True("texte du raccourci", Commands.ShortcutText(Cmd.OpenFile) == "Ctrl+O");
        True("Maj+Ctrl+T affiché", Commands.Describe(new Shortcut('T', Mod.Ctrl | Mod.Shift)) == "Ctrl+Maj+T");
        // aucune commande ne doit avoir deux raccourcis identiques avec une autre commande
        var seen = new Dictionary<(int, Mod), Cmd>(); int dup = 0;
        foreach (var cd in Commands.All) foreach (var sc in cd.Shortcuts)
            if (seen.TryGetValue((sc.Key, sc.Mods), out var other) && other != cd.Id) { dup++; Console.WriteLine($"  doublon {Commands.Describe(sc)} : {other} / {cd.Id}"); } else seen[(sc.Key, sc.Mods)] = cd.Id;
        Eq("pas de raccourci en double", dup, 0, 0.1);
        True("toutes les commandes ont un nom", Commands.All.All(d => d.Name.Length > 0));
        True("chaque commande n'apparaît qu'une fois", Commands.All.Select(d => d.Id).Distinct().Count() == Commands.All.Count);

        Console.WriteLine("16. Données : historique, favoris, réglages (JSON)");
        string tmp = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "fpr_test_" + Guid.NewGuid().ToString("N"));
        var data = AppData.Load(tmp);
        string f1 = System.IO.Path.Combine(tmp, "a.pdf"); System.IO.Directory.CreateDirectory(tmp); System.IO.File.WriteAllText(f1, "x");
        data.MarkOpened(f1); data.MarkOpened(f1);
        var rec = data.GetOrCreate(f1); rec.Page = 7; rec.Zoom = Z.FitWidth; rec.Layout = PageArrangement.Book; rec.R2L = true;
        data.Settings.Colors = ColorMode.Sepia; data.Settings.DefaultZoom = 125;
        True("favori ajouté", data.ToggleFavorite(f1, 3, "Page 3"));
        True("favori retiré au 2e appel", !data.ToggleFavorite(f1, 3, "Page 3"));
        data.ToggleFavorite(f1, 5, "Page 5");
        data.Save();
        var back = AppData.Load(tmp);
        var rb = back.Find(f1)!;
        True("ouvertures comptées", rb.OpenCount == 2);
        True("état de lecture relu", rb.Page == 7 && rb.Zoom == Z.FitWidth && rb.Layout == PageArrangement.Book && rb.R2L);
        True("réglages relus", back.Settings.Colors == ColorMode.Sepia && back.Settings.DefaultZoom == 125);
        True("favoris relus", back.Favorites.Count == 1 && back.Favorites[0].Page == 5);
        System.IO.File.WriteAllText(System.IO.Path.Combine(tmp, "data.json"), "{ ceci n'est pas du json");
        var broken = AppData.Load(tmp);
        True("fichier corrompu : repart de zéro sans erreur", broken.Files.Count == 0 && broken.Settings.RememberState);
        System.IO.Directory.Delete(tmp, true);


        Console.WriteLine("17. Ligne de commande");
        var so = StartupOptions.Parse(new[] { "a.pdf", "-page", "12", "-zoom", "fitwidth", "b.epub", "-view", "continuous book", "-presentation", "-invert-colors" });
        True("fichiers", so.Files.Count == 2 && so.Files[0] == "a.pdf" && so.Files[1] == "b.epub");
        True("page", so.Page == 12);
        True("zoom ajuster largeur", so.Zoom == Z.FitWidth);
        True("vue livre continue", so.View == PageArrangement.Book && so.Continuous == true);
        True("présentation et couleurs", so.Presentation && so.InvertColors && !so.Fullscreen);
        var so2 = StartupOptions.Parse(new[] { "-zoom", "150%", "-fullscreen", "x y.pdf" });
        True("zoom 150 %", so2.Zoom == 150 && so2.Fullscreen && so2.Files[0] == "x y.pdf");
        var so3 = StartupOptions.Parse(new[] { "-page", "abc", "-zoom", "99999", "-view", "n'importe quoi" });
        True("valeurs invalides ignorées / plafonnées", so3.Page == null && so3.Zoom == 6400 && so3.View == null);
        True("sans argument", StartupOptions.Parse(Array.Empty<string>()).Files.Count == 0);
        True("zoom illisible ou < 1 : taille réelle (SumatraPDF)", StartupOptions.Parse(new[] { "-zoom", "abc" }).Zoom == 100 && StartupOptions.Parse(new[] { "-zoom", "0.2" }).Zoom == 100);
        True("zoom « fit page » avec espace", StartupOptions.Parse(new[] { "-zoom", "fit page" }).Zoom == Z.FitPage);


        Console.WriteLine("18. Présentation : dates, formats de papier, recherche sans accents");
        { bool okR = PrintLogic.TryParseRange("１-３، ٥", 10, out var rp, out _);
          True("étendue : chiffres pleine chasse et arabes, virgule arabe", okR && string.Join(",", rp) == "1,2,3,5");
          okR = PrintLogic.TryParseRange("1 3", 10, out rp, out _);
          True("étendue : espace = séparateur", okR && string.Join(",", rp) == "1,3");
          okR = PrintLogic.TryParseRange("1 - 3", 10, out rp, out _);
          True("étendue : espaces autour du tiret conservés", okR && string.Join(",", rp) == "1,2,3"); }
        {   // mise en page : suite aleatoire d'actions (modes, zoom, rotation, defilement), les invariants doivent toujours tenir
            var rnd = new Random(5); int bad = 0, exc = 0;
            var kinds = (PageArrangement[])Enum.GetValues(typeof(PageArrangement));
            double[] zooms = { Z.FitPage, Z.FitWidth, Z.FitContent, 50, 100, 800, 6400 };
            for (int it = 0; it < 300; it++)
            {
                int fn = rnd.Next(1, 40); var sz = new List<SizeD>();
                for (int fi = 0; fi < fn; fi++) sz.Add(new SizeD(rnd.Next(10) == 0 ? rnd.Next(1, 20) : rnd.Next(50, 5000), rnd.Next(10) == 0 ? rnd.Next(1, 20) : rnd.Next(50, 5000)));
                try
                {
                    var fl = new PageLayout(sz);
                    fl.SetViewport(new SizeD(rnd.Next(50, 3000), rnd.Next(50, 2000)));
                    fl.Initialize(kinds[rnd.Next(kinds.Length)], rnd.Next(2) == 0, zooms[rnd.Next(7)], rnd.Next(4) * 90, rnd.Next(1, fn + 1));
                    for (int fk = 0; fk < 25; fk++)
                    {
                        switch (rnd.Next(10))
                        {
                            case 0: fl.SetViewport(new SizeD(rnd.Next(50, 3000), rnd.Next(50, 2000))); break;
                            case 1: fl.SetZoomVirtual(zooms[rnd.Next(7)], new PointD(rnd.Next(0, 1000), rnd.Next(0, 1000))); break;
                            case 2: fl.SetRotation(rnd.Next(4) * 90); break;
                            case 3: fl.SetDisplayMode(kinds[rnd.Next(kinds.Length)], rnd.Next(2) == 0); break;
                            case 4: fl.GoToPage(rnd.Next(1, fn + 1), rnd.Next(0, 500)); break;
                            case 5: fl.GoToNextPage(); fl.GoToPrevPage(); break;
                            case 6: fl.ScrollYBy(rnd.Next(-3000, 3000), rnd.Next(2) == 0); break;
                            case 7: fl.ZoomIn(); fl.ZoomOut(); break;
                            case 8: fl.KeyScrollPage(rnd.Next(2) * 2 - 1); fl.KeyScrollHalfPage(1); break;
                            case 9: fl.SetViewOffset(rnd.Next(-500, 9000), rnd.Next(-500, 90000)); break;
                        }
                        int cp = fl.CurrentPageNo(), dp = fl.DisplayPageNo();
                        if (cp < 1 || cp > fn || dp < 1 || dp > fn || double.IsNaN(fl.ViewX) || double.IsNaN(fl.ViewY) || fl.ZoomReal <= 0 || double.IsNaN(fl.Canvas.W)
                            || fl.ViewX < -0.5 || fl.ViewY < -0.5 || fl.ViewY > fl.MaxViewY + 1) bad++;
                    }
                }
                catch (Exception) { exc++; }
            }
            True("mise en page : 7500 actions aleatoires, invariants respectes", bad == 0 && exc == 0);
        }
        True("zoom NaN en ligne de commande -> 100 %", StartupOptions.Parse(new[] { "-zoom", "NaN", "a.pdf" }).Zoom == Z.Actual);
        True("texte colle avec moitie de caractere : pas d'exception", SearchText.NormalizeNeedle("a\uD800b") == "ab" && Formatting.Fold("a\uD800B").Length > 0);
        True("emoji conservé dans la recherche", SearchText.NormalizeNeedle(" 😀  x ") == "😀 x");
        {   // tri naturel : relation d'ordre coherente (antisymetrie, transitivite) meme avec des chiffres non latins
            var nr = new Random(1); string pl = "aA0123 -éдело١٢٣漢"; int nbad = 0; var nc = NaturalComparer.Instance;
            string Rs2() { var c = new char[nr.Next(0, 8)]; for (int q = 0; q < c.Length; q++) c[q] = pl[nr.Next(pl.Length)]; return new string(c); }
            for (int q = 0; q < 20000; q++)
            {
                string na = Rs2(), nb = Rs2(), ncc = Rs2();
                if (Math.Sign(nc.Compare(na, nb)) != -Math.Sign(nc.Compare(nb, na))) nbad++;
                if (Math.Sign(nc.Compare(na, nb)) <= 0 && Math.Sign(nc.Compare(nb, ncc)) <= 0 && Math.Sign(nc.Compare(na, ncc)) > 0) nbad++;
            }
            True("tri naturel : ordre coherent (20000 triplets)", nbad == 0);
        }
        True("date PDF", Formatting.PdfDate("D:20240131123045+01'00'") == "31/01/2024 12:30");
        True("date PDF sans heure", Formatting.PdfDate("D:20200615") == "15/06/2020 00:00");
        True("date illisible conservée", Formatting.PdfDate("n'importe quoi") == "n'importe quoi");
        True("date vide", Formatting.PdfDate("") == "");
        { string keep = L.Code; L.Set("ja"); True("date PDF localisée (ja)", Formatting.PdfDateLocal("D:20240131123045") == "2024年1月31日 12:30");
          L.Set("fr"); True("date PDF localisée (fr)", Formatting.PdfDateLocal("D:20240131123045").EndsWith("2024 12:30") && Formatting.PdfDateLocal("zzz") == "zzz"); L.Set(keep); }
        True("A4 portrait", Formatting.PageSize(595, 842).StartsWith("A4 portrait"));
        True("A4 paysage", Formatting.PageSize(842, 595).StartsWith("A4 paysage"));
        True("Lettre", Formatting.PageSize(612, 792).StartsWith("Lettre"));
        True("format inconnu : dimensions seules", Formatting.PageSize(300, 300) == "106 × 106 mm");
        True("sans accents", Formatting.MatchesAllWords("Pivoter à gauche", "pivoter gauche"));
        True("casse ignorée", Formatting.MatchesAllWords("Ajuster à la largeur", "LARGEUR ajuster"));
        True("mot absent", !Formatting.MatchesAllWords("Zoom avant", "zoom arrière"));
        True("taille de fichier", Formatting.FileSize(4404019) == "4,2 Mo" && Formatting.FileSize(2048) == "2,0 Ko" && Formatting.FileSize(12) == "12 octets");

        Console.WriteLine("18b. Défilement et dispositions comme SumatraPDF");
        var defSet = new AppSettings();
        True("par défaut : automatique", defSet.DefaultDisplay == DisplayChoice.Automatic);
        var tmpd = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "fpr_t_" + Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(tmpd);
        string F(string n, string c = "") { var f = System.IO.Path.Combine(tmpd, n); System.IO.File.WriteAllText(f, c); return f; }
        var auto = DisplayChoice.Automatic;
        True("auto, PDF : une page, continu", PdfPreferences.Resolve(auto, F("a.pdf", "%PDF")) == new InitialView(PageArrangement.Single, true, false));
        True("auto, PDF /TwoPageRight : livre continu", PdfPreferences.Resolve(auto, F("b.pdf", "/PageLayout /TwoPageRight")) == new InitialView(PageArrangement.Book, true, false));
        True("auto, PDF /TwoColumnLeft + R2L : deux pages continu, droite à gauche", PdfPreferences.Resolve(auto, F("c.pdf", "/PageLayout /TwoColumnLeft /Direction /R2L")) == new InitialView(PageArrangement.Facing, true, true));
        True("auto, CBZ : une page, PAS continu", PdfPreferences.Resolve(auto, F("d.cbz")) == new InitialView(PageArrangement.Single, false, false));
        True("auto, image PNG : une page, PAS continu", PdfPreferences.Resolve(auto, F("e.PNG")) == new InitialView(PageArrangement.Single, false, false));
        True("auto, EPUB : livre continu", PdfPreferences.Resolve(auto, F("f.epub")) == new InitialView(PageArrangement.Book, true, false));
        True("auto, XPS : une page continu", PdfPreferences.Resolve(auto, F("g.xps")) == new InitialView(PageArrangement.Single, true, false));
        True("mode explicite : Deux pages (non continu)", PdfPreferences.Resolve(DisplayChoice.Facing, F("h.pdf")) == new InitialView(PageArrangement.Facing, false, false));
        True("mode explicite : Continu livre sur un CBZ", PdfPreferences.Resolve(DisplayChoice.ContinuousBookView, F("i.cbz")) == new InitialView(PageArrangement.Book, true, false));
        True("mode explicite : le sens R2L du PDF reste", PdfPreferences.Resolve(DisplayChoice.Continuous, F("j.pdf", "/Direction /R2L")) == new InitialView(PageArrangement.Single, true, true));
        try { System.IO.Directory.Delete(tmpd, true); } catch (Exception) { }
        True("PDF sans /PageLayout : une page", PdfPreferences.Parse("%PDF-1.4 /Type /Catalog /Pages 2 0 R").Kind == PageArrangement.Single);
        True("/PageLayout /TwoPageRight : livre", PdfPreferences.Parse("<< /Type /Catalog /PageLayout /TwoPageRight >>").Kind == PageArrangement.Book);
        True("/PageLayout/TwoColumnLeft : deux pages", PdfPreferences.Parse("<</PageLayout/TwoColumnLeft>>").Kind == PageArrangement.Facing);
        True("/PageLayout /SinglePage : une page", PdfPreferences.Parse("/PageLayout /SinglePage").Kind == PageArrangement.Single);
        True("/Direction /R2L", PdfPreferences.Parse("/ViewerPreferences << /Direction /R2L >>").R2L && !PdfPreferences.Parse("/Direction /L2R").R2L);
        True("/PageLayoutX ignoré", PdfPreferences.Parse("/PageLayoutX /TwoPageRight").Kind == PageArrangement.Single);

        // Livre en page par page : couverture seule, puis deux pages par feuille ; la page courante suit le changement de disposition
        var bk = Make(10); bk.Initialize(PageArrangement.Single, true, Z.FitPage, 0);
        bk.GoToPage(4);
        bk.SetDisplayMode(PageArrangement.Book, false);
        True("Livre page par page : on reste sur la page 4 (rangée 4-5)", bk.Columns == 2 && !bk.Continuous && bk.CurrentPageNo() == 4);
        bk.GoToPage(1);
        True("Livre : la couverture est seule", bk.Page(1).Shown && !bk.Page(2).Shown);
        bk.GoToNextPage();
        True("Livre : après la couverture, page 2", bk.CurrentPageNo() == 2 && bk.Page(2).Shown && bk.Page(3).Shown);
        bk.SetDisplayMode(PageArrangement.Facing, false);
        True("Livre -> Deux pages : on reste sur la page 2 (rangée 1-2)", bk.CurrentPageNo() == 1 && bk.DisplayPageNo() == 2);
        var ch = Make(10); ch.Initialize(PageArrangement.Single, true, Z.FitPage, 0); ch.GoToPage(4);
        ch.SetDisplayMode(PageArrangement.Facing, true);
        True("Une page -> Deux pages : la page 4 reste la page affichée", ch.DisplayPageNo() == 4);
        ch.SetDisplayMode(PageArrangement.Book, false);
        True("Deux pages -> Livre : toujours la page 4", ch.DisplayPageNo() == 4);
        ch.SetDisplayMode(PageArrangement.Single, true);
        True("Livre -> Une page : on revient à la page 4", ch.DisplayPageNo() == 4 && ch.CurrentPageNo() == 4);
        ch.SetDisplayMode(PageArrangement.Facing, true); ch.GoToNextPage(0);
        True("après avoir tourné la page, le numéro suit", ch.DisplayPageNo() == ch.CurrentPageNo());

        Console.WriteLine("18c. Molette et clavier comme SumatraPDF");
        {
            // Page par page, page entière visible : 3 crans = 1 page, dans les deux sens, sans délai
            var w1 = Make(10); w1.Initialize(PageArrangement.Single, false, Z.FitPage, 0);
            var wp = new WheelPager { NotchesPerPage = 3 };
            True("page entière : pas de défilement nécessaire", !w1.NeedVScroll);
            wp.Handle(w1, -120, false); wp.Handle(w1, -120, false);
            True("2 crans : toujours page 1", w1.CurrentPageNo() == 1);
            wp.Handle(w1, -120, false);
            True("3 crans : page 2", w1.CurrentPageNo() == 2);
            wp.Handle(w1, 120, false); wp.Handle(w1, 120, false); wp.Handle(w1, 120, false);
            True("3 crans vers le haut : page 1", w1.CurrentPageNo() == 1);
            wp.Handle(w1, -120, false); wp.Handle(w1, 120, false); wp.Handle(w1, -120, false); wp.Handle(w1, -120, false);
            var w1b = Make(10); w1b.Initialize(PageArrangement.Single, false, Z.FitPage, 0);
            new WheelPager().Handle(w1b, -120, false);
            True("réglage par défaut : 1 cran = 1 page", w1b.CurrentPageNo() == 2);
            True("cumul signé (bas, haut, bas, bas = 1 cran net)", w1.CurrentPageNo() == 1);

            // Page par page, zoom 200 % : défilement par 48, puis la page tourne au bord
            var w2 = Make(5); w2.Initialize(PageArrangement.Single, false, 200, 0);
            var wq = new WheelPager();
            True("zoom 200 % : défilement nécessaire", w2.NeedVScroll);
            double y0 = w2.ViewY;
            True("un cran : géré (ligne par ligne)", wq.Handle(w2, -120, false));
            Eq("1 cran = 48 (3 lignes de 16)", w2.ViewY - y0, 48);
            w2.SetViewOffset(w2.ViewX, w2.MaxViewY);
            wq.Handle(w2, -120, false);
            True("au bas de la page : un cran tourne la page", w2.CurrentPageNo() == 2);
            Eq("page suivante : en haut", w2.ViewY, 0, 1);
            wq.Handle(w2, 120, false);
            True("au haut de la page : un cran vers le haut revient à la page 1", w2.CurrentPageNo() == 1);
            Eq("... arrivée en bas de la page", w2.ViewY, w2.MaxViewY, 1);

            // Ajuster à la page : un dépassement d'arrondi de quelques pixels ne doit pas rendre la molette « morte »
            var w4 = Make(4, 421, 613, 733, 517); w4.Initialize(PageArrangement.Single, false, Z.FitPage, 0);
            True("Ajuster à la page : pas de défilement requis malgré l'arrondi", !w4.NeedVScroll && !w4.NeedHScroll);
            new WheelPager { NotchesPerPage = 1 }.Handle(w4, -120, false);
            True("... et un cran tourne la page", w4.CurrentPageNo() == 2);

            // Lecture droite -> gauche, fort zoom : la page de départ doit être visible, la page suivante ne doit jamais faire revenir en arrière
            var rl = Make(7, 400, 500, 493, 387); rl.R2L = true; rl.Initialize(PageArrangement.Facing, true, 100, 0);
            bool vis1 = rl.Page(1).VisibleRatio > 0 || rl.Page(2).VisibleRatio > 0;
            True("R2L : une page du départ est visible", vis1);
            int prevP = 0; bool wentBack = false;
            for (int i = 0; i < 12; i++) { rl.GoToNextPage(0); int curRl = rl.CurrentPageNo(); if (curRl < prevP) wentBack = true; prevP = curRl; }
            True("R2L : suivante ne revient jamais en arrière", !wentBack);
            var cover = Make(6, 400, 500, 500, 400); cover.Initialize(PageArrangement.Book, false, 400, 0);
            True("Livre zoomé : la couverture est visible dès l'ouverture", cover.Page(1).VisibleRatio > 0);

            // Continu : la molette est laissée au ScrollViewer
            var w3 = Make(5); w3.Initialize(PageArrangement.Single, true, Z.FitWidth, 0);
            True("continu : géré ici, 1 cran = 48", new WheelPager().Handle(w3, -120, false) && Math.Abs(w3.ViewY - 48) < 0.5);
            var wc = new WheelPager(); double yc = w3.ViewY;
            for (int i = 0; i < 6; i++) wc.Handle(w3, -20, false);     // pavé tactile : petits deltas cumulés
            Eq("continu : 6 x -20 = 3 lignes", w3.ViewY - yc, 48);
            w3.SetViewOffset(0, 0); new WheelPager().Handle(w3, 120, false);
            True("continu : en haut du document, rien ne tourne", w3.CurrentPageNo() == 1 && w3.ViewY < 0.5);

            // Clavier, page par page, page entière : flèches = changement de page
            var k1 = Make(5); k1.Initialize(PageArrangement.Single, false, Z.FitPage, 0);
            k1.KeyScrollV(1, 16); True("Bas, page entière : page 2", k1.CurrentPageNo() == 2);
            k1.KeyScrollV(-1, 16); True("Haut : page 1", k1.CurrentPageNo() == 1);
            k1.KeyScrollH(1, 16); True("Droite : page 2", k1.CurrentPageNo() == 2);
            k1.KeyScrollPage(1); True("Espace, page entière : page 3", k1.CurrentPageNo() == 3);
            k1.KeyScrollPage(-1); True("Maj+Espace : page 2", k1.CurrentPageNo() == 2);

            // Clavier, page par page avec défilement : la flèche défile sans jamais tourner la page
            var k2 = Make(5); k2.Initialize(PageArrangement.Single, false, 200, 0);
            k2.SetViewOffset(k2.ViewX, k2.MaxViewY);
            k2.KeyScrollV(1, 16);
            True("flèche bas au bord : reste sur la page", k2.CurrentPageNo() == 1);
            k2.KeyScrollPage(1);
            True("Espace au bord : page suivante", k2.CurrentPageNo() == 2);
            k2.KeyScrollPage(1);
            Eq("Espace : défile de 95 % de la hauteur", k2.ViewY, Math.Min(k2.MaxViewY, k2.Viewport.H * 0.95), 1);
            k2.SetViewOffset(k2.ViewX, 0); k2.KeyScrollPage(-1);
            True("Maj+Espace en haut : page précédente en bas", k2.CurrentPageNo() == 1 && Math.Abs(k2.ViewY - k2.MaxViewY) < 1);

            // Continu : Espace défile d'un écran et ne saute pas de page tant qu'il y a de quoi défiler
            var k3 = Make(5); k3.Initialize(PageArrangement.Single, true, Z.FitWidth, 0);
            k3.KeyScrollPage(1);
            Eq("continu : Espace = 95 % de la vue", k3.ViewY, k3.Viewport.H * 0.95, 1);

            // Maj+flèche : demi-écran (nPage / 2 de SumatraPDF = 47,5 % de la vue) ; sans rien à défiler, change de page (haut de la page précédente)
            var kh = Make(5); kh.Initialize(PageArrangement.Single, true, Z.FitWidth, 0);
            kh.KeyScrollHalfPage(1);
            Eq("demi-page : 47,5 % de la vue", kh.ViewY, kh.Viewport.H * 0.95 / 2, 1);
            var kh2 = Make(5); kh2.Initialize(PageArrangement.Single, false, Z.FitPage, 0);
            kh2.KeyScrollHalfPage(1); True("demi-page, page entière : page suivante", kh2.CurrentPageNo() == 2);
            kh2.KeyScrollHalfPage(-1); True("demi-page vers le haut : page précédente", kh2.CurrentPageNo() == 1);

            // Fin : dernière page, puis tout en bas si on y est déjà (SB_BOTTOM)
            var kl = Make(5); kl.Initialize(PageArrangement.Single, true, Z.FitWidth, 0);
            kl.GoToLastPage(); True("Fin : dernière page", kl.CurrentPageNo() == 5);
            double yTop = kl.ViewY; kl.GoToLastPage();
            True("Fin encore : tout en bas", kl.ViewY >= yTop && Math.Abs(kl.ViewY - kl.MaxViewY) < 1);

            // Page suivante en continu : d'abord afficher entièrement la page courante
            var k4 = Make(5); k4.Initialize(PageArrangement.Single, true, Z.FitWidth, 0);
            k4.GoToPage(2);
            k4.SetViewOffset(k4.ViewX, k4.ViewY + 300);
            int before = k4.CurrentPageNo();
            k4.GoToNextPage(0);
            True("continu : page suivante atteinte", k4.CurrentPageNo() >= before);
            for (int i = 0; i < 10; i++) k4.GoToNextPage(0);
            True("continu : on finit par atteindre la dernière page", k4.CurrentPageNo() == 5);
        }

        Console.WriteLine("19. Impression : étendues, copies, placement");
        List<int> plist; string err;
        True("1-5, 8, 11-13", PrintLogic.TryParseRange("1-5, 8, 11-13", 20, out plist, out err) && string.Join(",", plist) == "1,2,3,4,5,8,11,12,13");
        True("désordre + doublons triés", PrintLogic.TryParseRange("8; 3, 3-4 ,1", 20, out plist, out err) && string.Join(",", plist) == "1,3,4,8");
        True("fin ouverte 18-", PrintLogic.TryParseRange("18-", 20, out plist, out err) && string.Join(",", plist) == "18,19,20");
        True("début ouvert -3", PrintLogic.TryParseRange("-3", 20, out plist, out err) && string.Join(",", plist) == "1,2,3");
        True("inversée 5-3", PrintLogic.TryParseRange("5-3", 20, out plist, out err) && string.Join(",", plist) == "3,4,5");
        True("espaces et tiret long", PrintLogic.TryParseRange(" 2 – 4 ", 20, out plist, out err) && string.Join(",", plist) == "2,3,4");
        True("hors limites refusé", !PrintLogic.TryParseRange("1-21", 20, out plist, out err) && err.Contains("20"));
        True("page 0 refusée", !PrintLogic.TryParseRange("0", 20, out plist, out err));
        True("texte refusé", !PrintLogic.TryParseRange("a-b", 20, out plist, out err));
        True("vide refusé", !PrintLogic.TryParseRange("   ", 20, out plist, out err));
        True("virgules seules refusées", !PrintLogic.TryParseRange(",,", 20, out plist, out err));
        True("nombre géant refusé sans planter", !PrintLogic.TryParseRange("99999999999999999999", 20, out plist, out err));
        True("tiret seul refusé", !PrintLogic.TryParseRange("-", 20, out plist, out err));
        True("toutes les pages", PrintLogic.TryBuildPages(PrintScope.All, 1, "", PrintSubset.All, 5, out plist, out err) && plist.Count == 5);
        True("page actuelle", PrintLogic.TryBuildPages(PrintScope.Current, 4, "", PrintSubset.All, 5, out plist, out err) && string.Join(",", plist) == "4");
        True("page actuelle bornée", PrintLogic.TryBuildPages(PrintScope.Current, 99, "", PrintSubset.All, 5, out plist, out err) && string.Join(",", plist) == "5");
        True("pages paires", PrintLogic.TryBuildPages(PrintScope.All, 1, "", PrintSubset.Even, 6, out plist, out err) && string.Join(",", plist) == "2,4,6");
        True("pages impaires d'une étendue", PrintLogic.TryBuildPages(PrintScope.Range, 1, "2-7", PrintSubset.Odd, 9, out plist, out err) && string.Join(",", plist) == "3,5,7");
        True("paires sur une seule page impaire : refus", !PrintLogic.TryBuildPages(PrintScope.Current, 3, "", PrintSubset.Even, 9, out plist, out err));
        string Sh(List<int[]> l) => string.Join("|", l.Select(x => string.Join(",", x)));
        True("copies assemblées", Sh(PrintLogic.BuildSheets(new[] { 1, 2, 3 }, 1, false, 2, true)) == "1|2|3|1|2|3");
        True("copies non assemblées", Sh(PrintLogic.BuildSheets(new[] { 1, 2, 3 }, 1, false, 2, false)) == "1|1|2|2|3|3");
        True("1 copie : assemblage sans effet", Sh(PrintLogic.BuildSheets(new[] { 4, 5 }, 1, false, 1, true)) == "4|5");
        True("copies plafonnées", PrintLogic.BuildSheets(new[] { 1 }, 1, false, 5000, false).Count == 999 && PrintLogic.ClampCopies(double.NaN) == 1 && PrintLogic.ClampCopies(0) == 1 && PrintLogic.ClampCopies(2.6) == 3);
        True("2 pages par feuille", Sh(PrintLogic.BuildSheets(new[] { 1, 2, 3, 4, 5 }, 2, false, 1, false)) == "1,2|3,4|5");
        True("ordre inverse (feuilles)", Sh(PrintLogic.BuildSheets(new[] { 1, 2, 3, 4, 5 }, 2, true, 1, false)) == "5|3,4|1,2");
        True("inverse + assemblées", Sh(PrintLogic.BuildSheets(new[] { 1, 2, 3 }, 1, true, 2, true)) == "3|2|1|3|2|1");
        var same = PrintLogic.BuildSheets(new[] { 1, 2 }, 1, false, 3, false);
        True("non assemblées : même feuille = même instance (un seul rendu)", ReferenceEquals(same[0], same[1]) && ReferenceEquals(same[1], same[2]) && !ReferenceEquals(same[2], same[3]));
        True("pages choisies non contiguës en 4 par feuille", Sh(PrintLogic.BuildSheets(new[] { 1, 5, 9, 12, 20 }, 4, false, 1, false)) == "1,5,9,12|20");
        True("échelle plafonnée", PrintLogic.ClampScale(5) == 10 && PrintLogic.ClampScale(900) == 400 && PrintLogic.ClampScale(double.NaN) == 100 && PrintLogic.ClampScale(75) == 75);

        // N pages par feuille : cases
        foreach (int nn in new[] { 1, 2, 4, 6, 9 })
        {
            var cells = PrintLogic.CellRects(4960, 7016, 600, 600, nn);
            bool inside = cells.All(c => c.X >= 0 && c.Y >= 0 && c.X + c.W <= 4960 && c.Y + c.H <= 7016 && c.W > 0 && c.H > 0);
            bool overlap = false;
            for (int i = 0; i < cells.Count; i++) for (int j = i + 1; j < cells.Count; j++)
                if (cells[i].X < cells[j].X + cells[j].W && cells[j].X < cells[i].X + cells[i].W && cells[i].Y < cells[j].Y + cells[j].H && cells[j].Y < cells[i].Y + cells[i].H) overlap = true;
            True($"{nn} par feuille : {nn} cases dans la zone, sans chevauchement", cells.Count == nn && inside && !overlap);
        }
        True("orientation auto : 1 page portrait", !PrintLogic.AutoLandscape(595, 842, 0, 1));
        True("orientation auto : 2 pages portrait -> paysage", PrintLogic.AutoLandscape(595, 842, 0, 2));
        True("orientation auto : 4 pages -> portrait", !PrintLogic.AutoLandscape(595, 842, 0, 4));
        True("orientation auto : 6 pages -> paysage", PrintLogic.AutoLandscape(595, 842, 0, 6));
        True("orientation auto : 9 pages -> portrait", !PrintLogic.AutoLandscape(595, 842, 0, 9));
        True("orientation auto : page paysage seule", PrintLogic.AutoLandscape(842, 595, 0, 1));

        // Feuille A4 paysage (7016x4960), 2 pages A4 portrait : chacune dans sa moitié, sans pivot
        var two = PrintLogic.PlaceSheet(new List<(double, double)> { (595, 842), (595, 842) }, 0, 600, 600, 7016, 4960, 2, PrintFit.Shrink, 100);
        True("2 pages : 2 placements, pas de rotation", two.Count == 2 && two[0].Rotation == 0 && two[1].Rotation == 0);
        True("2 pages : côte à côte, dans la zone", two[0].X + two[0].DestW <= two[1].X && two[1].X + two[1].DestW <= 7016 && two[0].Y >= 0 && two[0].Y + two[0].DestH <= 4960);
        var nine = PrintLogic.PlaceSheet(new List<(double, double)> { (842, 595) }, 0, 600, 600, 4960, 7016, 9, PrintFit.Shrink, 100);
        True("page paysage dans une case : jamais pivotée", nine.Count == 1 && nine[0].Rotation == 0);
        True("N pages : ajustées même si petites (agrandies)", nine[0].DestW > 1000);
        var cust = PrintLogic.ComputeLayout(595, 842, 0, 600, 600, 4960, 7016, PrintFit.Custom, 50);
        True("échelle 50 %", Math.Abs(cust.DestW - 2479) <= 2);
        var cust2 = PrintLogic.ComputeLayout(595, 842, 0, 600, 600, 4960, 7016, PrintFit.Custom, 9999);
        True("échelle plafonnée à 400 %", Math.Abs(cust2.DestW - 4 * 4958) <= 8);

        // A4 (595x842 pt) sur A4 a 600 dpi : zone 4960x7016
        SheetLayout l = PrintLogic.ComputeLayout(595, 842, 0, 600, 600, 4960, 7016, PrintFit.Shrink);
        True("A4 sur A4 : pas de rotation, plein format", l.Rotation == 0 && Math.Abs(l.DestW - 4958) <= 2 && l.X >= 0 && l.Y >= 0);
        l = PrintLogic.ComputeLayout(842, 595, 0, 600, 600, 4960, 7016, PrintFit.Shrink);
        True("paysage sur portrait : pivoté de 270° (comme SumatraPDF, jamais à l'envers)", l.Rotation == 270 && l.DestW < l.DestH);
        l = PrintLogic.ComputeLayout(595, 842, 0, 600, 600, 3000, 4000, PrintFit.Shrink);
        True("trop grand : réduit sans déborder", l.DestW <= 3000 && l.DestH <= 4000 && l.X >= 0 && l.Y >= 0);
        l = PrintLogic.ComputeLayout(300, 300, 0, 600, 600, 4960, 7016, PrintFit.Shrink);
        True("petite page : pas agrandie", Math.Abs(l.DestW - 2500) <= 1);
        l = PrintLogic.ComputeLayout(300, 300, 0, 600, 600, 4960, 7016, PrintFit.Fit);
        True("ajuster : agrandie jusqu'au bord", l.DestW == 4960 && l.X == 0);
        l = PrintLogic.ComputeLayout(595, 842, 0, 600, 600, 3000, 4000, PrintFit.Actual);
        True("taille réelle : 100 %, centrée (peut déborder)", Math.Abs(l.DestW - 4958) <= 2 && l.X < 0);
        // marges choisies + rotation automatique
        var pl0 = PrintLogic.PlaceSheet(new[] { (595.0, 842.0) }, 0, 600, 600, 4960, 7016, 1, PrintFit.Fit, 100);
        var plM = PrintLogic.PlaceSheet(new[] { (595.0, 842.0) }, 0, 600, 600, 4960, 7016, 1, PrintFit.Fit, 100, true, (200, 200, 200, 200));
        True("marges : la page rétrécit et reste dans la zone", plM[0].DestW < pl0[0].DestW && plM[0].X >= 200 && plM[0].Y >= 200 && plM[0].X + plM[0].DestW <= 4960 - 200 && plM[0].Y + plM[0].DestH <= 7016 - 200);
        var plNoRot = PrintLogic.PlaceSheet(new[] { (842.0, 595.0) }, 0, 600, 600, 4960, 7016, 1, PrintFit.Shrink, 100, false);
        True("rotation automatique désactivée : page paysage non pivotée", plNoRot[0].Rotation == 0);
        var mpx = PrintLogic.MarginPx(10, 600, 600, 4960, 7016, 50, 50, 4860, 6916);
        True("marge 10 mm = 236 px moins la zone non imprimable (50 px)", mpx.L == 186 && mpx.T == 186);
        True("marge 0 = aucune", PrintLogic.MarginPx(0, 600, 600, 4960, 7016, 50, 50, 4860, 6916) == (0, 0, 0, 0));
        l = PrintLogic.ComputeLayout(595, 842, 90, 600, 600, 4960, 7016, PrintFit.Shrink);
        True("rotation utilisateur 90° sur portrait : repivoté pour tenir", l.Rotation == 180 || l.Rotation == 0 || l.Rotation == 270 || l.Rotation == 90);
        True("rotation 90 sur portrait : paysage, remis droit par 270 -> 0", l.Rotation == 0);
        l = PrintLogic.ComputeLayout(0, 0, 0, 0, 0, 0, 0, PrintFit.Shrink);
        True("valeurs absurdes : pas de crash, taille >= 1", l.DestW >= 1 && l.DestH >= 1);
        True("gris : blanc, noir", PrintLogic.Gray(255, 255, 255) == 255 && PrintLogic.Gray(0, 0, 0) == 0);
        True("gris : vert plus clair que bleu", PrintLogic.Gray(0, 255, 0) > PrintLogic.Gray(255, 0, 0));

        {
            var zw = new ZoomWheel();
            True("zoom molette : 1 cran = +10 %", Math.Abs(zw.Next(1000, 120, 100) - 110) < 1e-9);
            True("zoom molette : meme geste, cumul des crans", Math.Abs(zw.Next(1050, 120, 100) - 120) < 1e-9);
            True("zoom molette : nouveau geste, zoom de depart repris", Math.Abs(zw.Next(2000, 120, 200) - 220) < 1e-9);
            True("zoom molette : arriere = inverse du facteur", Math.Abs(zw.Next(5000, -120, 100) - 100 / 1.1) < 1e-9);
            True("zoom molette : petits crans tactiles", Math.Abs(zw.Next(5050, -30, 100) - 100 / 1.4) < 1e-9);
        }

        Console.WriteLine("\n20. Langues de l'interface");
        L.Set("fr");
        True("français : le texte reste tel quel", L.T("Fermer") == "Fermer" && L.F($"Page {3} / {9}") == "Page 3 / 9");
        bool tableOk = true, placeholdersOk = true;
        foreach (var kv in Translations.Table)
        {
            if (kv.Value.Length != 3) tableOk = false;
            foreach (string tr in kv.Value)
            {
                if (tr.Length == 0 && kv.Key.Trim().Length > 0) tableOk = false;
                for (int i = 0; i < 6; i++)
                    if (kv.Key.Contains("{" + i) != tr.Contains("{" + i)) placeholdersOk = false;
            }
        }
        True("table : une traduction par langue, jamais vide", tableOk);
        True("table : mêmes valeurs {0}, {1}… que le français", placeholdersOk);
        bool moreOk = true;
        foreach (var kv in TranslationsMore.Table)
        {
            if (kv.Value.Length != L.Languages.Length - 4 || !Translations.Table.ContainsKey(kv.Key)) moreOk = false;
            foreach (string tr in kv.Value)
            {
                if (tr.Length == 0) moreOk = false;
                for (int i = 0; i < 6; i++)
                    if (kv.Key.Contains("{" + i) != tr.Contains("{" + i)) moreOk = false;
            }
        }
        True("langues ajoutées : 9 colonnes, clés connues, valeurs {0} identiques", moreOk);
        L.Set("ja"); True("japonais : Fermer traduit ou anglais", L.T("Ouvrir un fichier…") != "Ouvrir un fichier…");
        L.Set("ar"); True("arabe : RTL", L.IsRtl && L.T("Fichier") == "ملف");
        L.Set("ru"); True("russe : phrase manquante -> anglais", L.T("Fermer") != "Fermer");
        L.Set("ja"); True("date japonaise", L.Date(new DateTime(2026, 12, 12)) == "2026年12月12日");
        L.Set("en");
        True("anglais : Fermer = Close", L.T("Fermer") == "Close");
        True("anglais : texte avec valeur", L.F($"Page {3} ajoutée aux favoris") == "Page 3 added to favorites");
        L.Set("de");
        True("allemand : Fermer = Schließen", L.T("Fermer") == "Schließen");
        L.Set("es");
        True("espagnol : Fermer = Cerrar", L.T("Fermer") == "Cerrar");
        True("phrase inconnue : reste en français", L.T("Phrase inconnue 123") == "Phrase inconnue 123");
        var dt = new DateTime(2026, 12, 12);
        L.Set("fr"); True("date : français", L.Date(dt) == "12 déc. 2026");
        L.Set("en"); True("date : anglais", L.Date(dt) == "12 Dec 2026");
        L.Set("es"); True("date : espagnol", L.Date(new DateTime(2026, 8, 3)) == "3 ago 2026");
        L.Set("de"); True("date : allemand", L.Date(new DateTime(2026, 3, 9)) == "9 März 2026");
        L.Set("en"); True("hier : traduit", L.T("hier") == "yesterday");
        L.Set("xx");
        True("langue inconnue : français", L.Code == "fr");
        L.Set("Auto");
        True("Auto : une langue gérée (français si celle de la machine ne l'est pas)", L.Code is "fr" or "en" or "es" or "de");
        L.Set("fr");

        Console.WriteLine("\n20b. Recherche multilingue (variantes d'écriture)");
        True("arabe : مرحبا -> formes de présentation (ce qu'extrait MuPDF)", SearchText.ArabicShape("مرحبا") == "\uFEE3\uFEAE\uFEA3\uFE92\uFE8E");
        True("arabe : lam-alef en ligature", SearchText.ArabicShape("لا") == "\uFEFB" && SearchText.ArabicShape("بلا") == "\uFE91\uFEFC");
        True("arabe : les mots ne se lient pas entre eux", SearchText.ArabicShape("با با") == "\uFE91\uFE8E \uFE91\uFE8E");
        True("arabe : variantes = tel quel + liée + inversée", SearchText.Variants("مرحبا", false).Contains("\uFEE3\uFEAE\uFEA3\uFE92\uFE8E") && SearchText.Variants("مرحبا", false)[0] == "مرحبا");
        True("cyrillique : majuscule initiale essayée", SearchText.Variants("привет", false).Contains("Привет") && SearchText.Variants("привет", false).Contains("ПРИВЕТ"));
        True("cyrillique : casse respectée = pas de variante de casse", !SearchText.Variants("привет", true).Contains("Привет"));
        True("accents : école -> École / ÉCOLE", SearchText.Variants("école", false).Contains("École") && SearchText.Variants("école", false).Contains("ÉCOLE"));
        True("grec : sigma final", SearchText.Variants("ΣΊΣΥΦΟΣ", false).Contains("σίσυφος"));
        True("turc : istanbul -> İstanbul", SearchText.Variants("istanbul", false, true).Contains("İstanbul") && SearchText.Variants("istanbul", false, true).Contains("İSTANBUL"));
        True("turc : ISIK -> ışık", SearchText.Variants("ışık", false).Contains("IŞIK"));
        True("ligature : final -> ﬁnal", SearchText.Variants("final", false).Contains("\uFB01nal"));
        True("décomposé : é essayé aussi en e + accent", SearchText.Variants("café", true).Contains("cafe\u0301"));
        True("texte ASCII : peu de variantes", SearchText.Variants("hello world", false).Count <= 3);
        True("jamais plus de 10 variantes", SearchText.Variants("مرحبا بالعالم Привет École", false, true).Count <= 10);
        var merged = SearchText.MergeAdjacent(new[] { (30, 10, 40, 30), (20, 10, 30, 30), (10, 10, 20, 30), (80, 10, 90, 30), (10, 50, 20, 70) });
        True("arabe/hébreu : rectangles par lettre fusionnés par occurrence", merged.Count == 3 && merged.Contains((10, 10, 40, 30)) && merged.Contains((80, 10, 90, 30)));
        var nat = new[] { "fichier10.pdf", "Fichier2.pdf", "fichier1.pdf", "fichier02.pdf", "дело10.pdf", "дело9.pdf" }.OrderBy(x => x, NaturalComparer.Instance).ToArray();
        True("tri naturel : 1, 2, 02, 10 (sans tenir compte de la casse)", nat[0] == "fichier1.pdf" && nat[1] == "Fichier2.pdf" && nat[2] == "fichier02.pdf" && nat[3] == "fichier10.pdf");
        True("tri naturel : cyrillique 9 avant 10", Array.IndexOf(nat, "дело9.pdf") < Array.IndexOf(nat, "дело10.pdf"));
        True("tri naturel : égalité", NaturalComparer.Instance.Compare("A1", "a1") == 0 && NaturalComparer.Instance.Compare("a", "a1") < 0);
        True("recherche : retours à la ligne, tabulations, espaces multiples -> un espace", SearchText.NormalizeNeedle("  hello\r\n\tworld   again ") == "hello world again");
        True("recherche : caractères invisibles retirés (marques RTL, largeur nulle, trait d'union conditionnel)", SearchText.NormalizeNeedle("\u200Fمرحبا\u200B\u00AD") == "مرحبا");
        True("recherche : espaces insécables = espaces", SearchText.NormalizeNeedle("a\u00A0b") == "a b");
        True("recherche : texte vide ou espaces seuls -> vide", SearchText.NormalizeNeedle(" \r\n\t ") == "");
        True("copie : formes de présentation arabes -> lettres normales", SearchText.NormalizeCopied("\uFEE3\uFEAE\uFEA3\uFE92\uFE8E Hello ＡＢＣ ﬁ") == "مرحبا Hello ＡＢＣ ﬁ");
        True("RTL : détection hébreu / arabe", SearchText.HasRtl("שלום") && SearchText.HasRtl("ﻣﺮﺣﺒﺎ") && !SearchText.HasRtl("Привет 你好"));

        Console.WriteLine("\n20c. Sélection sur plusieurs pages avec rotation");
        {
            // point de la page non tournee (u, v) -> position sur la page tournee (convention MuPDF : rotation horaire)
            static (double, double) View(double u, double v, int q) => q switch { 90 => (1 - v, u), 180 => (1 - u, 1 - v), 270 => (v, 1 - u), _ => (u, v) };
            bool ok = true;
            foreach (int rot in new[] { 0, 90, 180, 270, -90, 360 })
            {
                var (sx, sy, ex, ey) = SelectionMath.PageStartEnd(rot);
                int rr = ((rot % 360) + 360) % 360;
                var s0 = View(0, 0, rr); var e0 = View(1, 1, rr);
                if (Math.Abs(s0.Item1 - sx) > 1e-9 || Math.Abs(s0.Item2 - sy) > 1e-9 || Math.Abs(e0.Item1 - ex) > 1e-9 || Math.Abs(e0.Item2 - ey) > 1e-9) ok = false;
            }
            var ev = SelectionMath.ExtentToView(90, (0.1, 0.2, 0.9, 0.8));
            True("début/fin du texte : conversion avec rotation 90°", Math.Abs(ev.sx - 0.8) < 1e-9 && Math.Abs(ev.sy - 0.1) < 1e-9 && Math.Abs(ev.ex - 0.2) < 1e-9 && Math.Abs(ev.ey - 0.9) < 1e-9);
            True("début/fin du texte : rotation 0 = inchangé", SelectionMath.ExtentToView(0, (0.1, 0.2, 0.9, 0.8)) == (0.1, 0.2, 0.9, 0.8));
            True("début/fin de page = coins haut-gauche / bas-droite de la page non tournée, quelle que soit la rotation", ok);
        }

        Console.WriteLine("\n21. Fenêtre détachée : -pos et -size");
        var po = StartupOptions.Parse(new[] { "a.pdf", "-pos", "-120,340", "-size", "1360,860" });
        True("-pos accepte une valeur négative (écran à gauche)", po.WindowPos is { X: -120, Y: 340 } && po.Files.Count == 1);
        True("-size lu", po.WindowSize is { W: 1360, H: 860 });
        True("-size absurde ignoré", StartupOptions.Parse(new[] { "-size", "10,10" }).WindowSize == null);
        True("-pos invalide ignoré", StartupOptions.Parse(new[] { "-pos", "abc" }).WindowPos == null);

        Console.WriteLine("\n22. Plusieurs fenêtres : les réglages ne s'écrasent pas");
        string mw = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "fpr_mw_" + Guid.NewGuid().ToString("N"));
        var winA = AppData.Load(mw); winA.Save();
        var winB = AppData.Load(mw);
        winA.Settings.Theme = "Dark"; winA.Save();                 // la fenêtre A change le thème
        winB.Settings.ShowToolbar = false; winB.Save();           // la fenêtre B change un AUTRE réglage et enregistre ensuite
        var mwCheck = AppData.Load(mw);
        True("thème de A conservé après l'enregistrement de B", mwCheck.Settings.Theme == "Dark");
        True("réglage de B enregistré", mwCheck.Settings.ShowToolbar == false);
        var winC = AppData.Load(mw); var winD = AppData.Load(mw);
        winC.Settings.Theme = "Light"; winC.Save();
        winD.Settings.Theme = "System"; winD.Save();               // même réglage changé des deux côtés : le dernier gagne
        True("même réglage : le dernier enregistré gagne", AppData.Load(mw).Settings.Theme == "System");
        try { System.IO.Directory.Delete(mw, true); } catch (Exception) { }

        Console.WriteLine("\n23. Barre d'outils : boutons masqués et séparateurs");
        {
            var tbl = new List<(bool, bool)> { (false, true), (true, false), (false, true), (true, false), (false, true) };
            bool[] dv = ToolbarLayout.DividerVisibility(tbl);
            True("tout visible : les 2 séparateurs apparaissent", !dv[0] && dv[1] && dv[3]);
            tbl[2] = (false, false);                                  // groupe du milieu masqué
            dv = ToolbarLayout.DividerVisibility(tbl);
            True("groupe du milieu masqué : un seul séparateur", (dv[1] ? 1 : 0) + (dv[3] ? 1 : 0) == 1);
            tbl[0] = (false, false);                                  // premier groupe masqué aussi
            dv = ToolbarLayout.DividerVisibility(tbl);
            True("rien avant : aucun séparateur en tête", !dv[1] && !dv[3]);
            var one = new List<(bool, bool)> { (true, false), (false, true), (true, false) };
            dv = ToolbarLayout.DividerVisibility(one);
            True("séparateurs de bord masqués", !dv[0] && !dv[2]);
            var dbl = new List<(bool, bool)> { (false, true), (true, false), (true, false), (false, true) };
            dv = ToolbarLayout.DividerVisibility(dbl);
            True("pas de séparateur double", (dv[1] ? 1 : 0) + (dv[2] ? 1 : 0) == 1);
            True("IsHidden", ToolbarLayout.IsHidden(new[] { "print", "rotate" }, "rotate") && !ToolbarLayout.IsHidden(new[] { "print" }, "open") && !ToolbarLayout.IsHidden(null, "open"));
            var ids = ToolbarLayout.Items.Select(t => t.Id).ToList();
            True("identifiants uniques", ids.Distinct().Count() == ids.Count && ids.Count == 20);
            var h1 = AppData.Load(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "fpr_tb_" + Guid.NewGuid().ToString("N")));
            h1.Settings.HiddenToolbarItems.Add("print"); h1.Settings.ShowMenuBar = true; h1.Save();
            var h2 = AppData.Load(System.IO.Path.GetDirectoryName(h1.FilePath));
            True("boutons masqués et barre de menus enregistrés", h2.Settings.HiddenToolbarItems.SequenceEqual(new[] { "print" }) && h2.Settings.ShowMenuBar);
            try { System.IO.Directory.Delete(System.IO.Path.GetDirectoryName(h1.FilePath)!, true); } catch (Exception) { }
        }

        Console.WriteLine("\n24. Journaux partagés entre processus (LogFile)");
        {
            string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "fpr_log_" + Guid.NewGuid().ToString("N"));
            string lf = System.IO.Path.Combine(dir, "t.log");
            True("dossier créé et ligne écrite", LogFile.Append(lf, "a\r\n", 1000) && System.IO.File.ReadAllText(lf) == "a\r\n");
            using (var other = new System.IO.FileStream(lf, System.IO.FileMode.Append, System.IO.FileAccess.Write, System.IO.FileShare.ReadWrite | System.IO.FileShare.Delete))
                True("écriture possible pendant qu'un autre processus a le fichier ouvert", LogFile.Append(lf, "b\r\n", 1000));
            True("les deux lignes sont présentes", System.IO.File.ReadAllText(lf) == "a\r\nb\r\n");
            using (var locked = new System.IO.FileStream(lf, System.IO.FileMode.Open, System.IO.FileAccess.Read, System.IO.FileShare.None))
                True("fichier verrouillé : renvoie false sans lever d'exception", !LogFile.Append(lf, "c\r\n", 1000));
            LogFile.Append(lf, new string('x', 2000), 1000);
            True("rotation à l'écriture suivante : nouveau fichier minuscule", LogFile.Append(lf, "z", 1000) && new System.IO.FileInfo(lf).Length == 1);
            True("rotation : l'ancien contenu est dans .old", System.IO.File.Exists(lf + ".old") && new System.IO.FileInfo(lf + ".old").Length > 2000);
            var par = new System.Threading.Tasks.Task[8];
            string lg = System.IO.Path.Combine(dir, "p.log");
            for (int i = 0; i < par.Length; i++) { int wr = i; par[i] = System.Threading.Tasks.Task.Run(() => { for (int k = 0; k < 50; k++) LogFile.Append(lg, $"{wr}:{k}\n", 1_000_000); }); }
            System.Threading.Tasks.Task.WaitAll(par);
            int lines = System.IO.File.ReadAllLines(lg).Length;
            True($"8 écrivains en parallèle : aucune ligne perdue ({lines}/400)", lines == 400);
            try { System.IO.Directory.Delete(dir, true); } catch (System.IO.IOException) { }
        }

        Console.WriteLine("\n25. Limitation des lignes de journal répétées (LogThrottle)");
        {
            var th = new LogThrottle(1000, 3);
            True("première occurrence écrite", th.Allow("a", 0, out int sk) && sk == 0);
            True("répétition immédiate ignorée", !th.Allow("a", 10, out _) && !th.Allow("a", 20, out _));
            True("autre clé indépendante", th.Allow("b", 30, out _));
            True("après l'intervalle : écrite avec le nombre d'ignorées", th.Allow("a", 1500, out sk) && sk == 2);
            th.Allow("c", 1600, out _); th.Allow("d", 1700, out _);
            True("trop de clés : la table est vidée sans erreur", th.Allow("e", 1800, out _) && th.Allow("a", 1801, out _));
        }

        Console.WriteLine("\n26. Onglet glissé entre fenêtres (TabTransfer)");
        {
            string td = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "fpr_tr_" + Guid.NewGuid().ToString("N"));
            string doc = System.IO.Path.Combine(td, "doc.pdf");
            string tbk = TabTransfer.NewBackingPath(doc, td);
            var ok = new TabTransfer { SourcePid = 42, SourceHwnd = 1234, Token = "abc", Path = doc, BackingPath = tbk };
            True("aller-retour complet", TabTransfer.TryParse(ok.Serialize(), td, out var tback, out _) && tback!.Path == doc && tback.BackingPath == tbk && tback.SourceHwnd == 1234 && tback.Token == "abc");
            True("sans copie temporaire (onglet sans modification)", TabTransfer.TryParse(new TabTransfer { Token = "t", Path = doc }.Serialize(), td, out tback, out _) && tback!.BackingPath == null);
            True("texte vide refusé", !TabTransfer.TryParse("", td, out _, out _) && !TabTransfer.TryParse(null, td, out _, out _));
            True("JSON invalide refusé", !TabTransfer.TryParse("{pas du json", td, out _, out _));
            True("trop long refusé", !TabTransfer.TryParse(new string('x', 20000), td, out _, out _));
            True("version inconnue refusée", !TabTransfer.TryParse("{\"V\":99,\"Token\":\"t\",\"Path\":\"" + doc.Replace("\\", "\\\\") + "\"}", td, out _, out _));
            True("chemin relatif refusé", !TabTransfer.TryParse(new TabTransfer { Token = "t", Path = "doc.pdf" }.Serialize(), td, out _, out _));
            True("chemin avec « .. » refusé", !TabTransfer.TryParse(new TabTransfer { Token = "t", Path = td + "/x/../doc.pdf" }.Serialize(), td, out _, out _));
            True("identifiant manquant refusé", !TabTransfer.TryParse(new TabTransfer { Token = "", Path = doc }.Serialize(), td, out _, out _));
            string other = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "autre_dossier", "x.pdf");
            True("copie hors du dossier prévu refusée", !TabTransfer.TryParse(new TabTransfer { Token = "t", Path = doc, BackingPath = other }.Serialize(), td, out _, out _));
            True("copie qui s'échappe par « .. » refusée", !TabTransfer.TryParse(new TabTransfer { Token = "t", Path = doc, BackingPath = td + "/../evil.pdf" }.Serialize(), td, out _, out _));
            True("copie non PDF refusée", !TabTransfer.TryParse(new TabTransfer { Token = "t", Path = doc, BackingPath = System.IO.Path.Combine(td, "x.exe") }.Serialize(), td, out _, out _));
            True("dossier voisin de même préfixe refusé", !TabTransfer.IsUnder(td + "_autre/x.pdf", td) && TabTransfer.IsUnder(td + "/x.pdf", td));
            True("nom de copie sans caractère interdit", !System.IO.Path.GetFileName(TabTransfer.NewBackingPath("C:/a/b:c?.pdf", td)).Any(c => System.IO.Path.GetInvalidFileNameChars().Contains(c)));
            System.IO.Directory.CreateDirectory(td);
            string oldF = System.IO.Path.Combine(td, "vieux.pdf"), newF = System.IO.Path.Combine(td, "neuf.pdf");
            System.IO.File.WriteAllText(oldF, "x"); System.IO.File.WriteAllText(newF, "x");
            System.IO.File.SetLastWriteTimeUtc(oldF, DateTime.UtcNow.AddDays(-3));
            True("nettoyage : seul le vieux fichier est supprimé", TabTransfer.CleanOld(td, TimeSpan.FromDays(1), DateTime.UtcNow) == 1 && !System.IO.File.Exists(oldF) && System.IO.File.Exists(newF));
            True("nettoyage d'un dossier absent sans erreur", TabTransfer.CleanOld(td + "_absent", TimeSpan.FromDays(1), DateTime.UtcNow) == 0);
            var tso = StartupOptions.Parse(new[] { "a.pdf", "-backing", "C:\\t\\x.pdf", "-pos", "10,20" });
            True("-backing lu par la ligne de commande", tso.BackingPath == "C:\\t\\x.pdf" && tso.Files.Count == 1 && tso.WindowPos == (10, 20));
            True("sans -backing : null", StartupOptions.Parse(new[] { "a.pdf" }).BackingPath == null);
            try { System.IO.Directory.Delete(td, true); } catch (System.IO.IOException) { }
        }

        Console.WriteLine($"\n{total - fails}/{total} vérifications réussies");
        return fails == 0 ? 0 : 1;
    }
}
