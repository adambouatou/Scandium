// =============================================================================
//  DocumentTab.cs  -  etat d'un onglet (un document ouvert)
//  Regroupe : le document MuPDF, le moteur de mise en page (PageLayout), la
//  selection, la recherche, le sommaire et les miniatures.
// =============================================================================
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;

namespace Scandium;

/// <summary>Selection de texte, eventuellement sur plusieurs pages. Les points sont des FRACTIONS (0 a 1) de chaque page.</summary>
internal sealed record TextSelection(int PageA, double Ax, double Ay, int PageB, double Bx, double By, SelectGranularity Granularity);

/// <summary>Selection rectangulaire (Ctrl + glisser) sur une page.</summary>
internal sealed record RectSelection(int Page, double X0, double Y0, double X1, double Y1);

/// <summary>Image selectionnee : un point (fraction de la page) situe dans l'image.</summary>
internal sealed record ImageSelection(int Page, double Fx, double Fy);

/// <summary>Resultat de recherche : page (1-based) et indice du resultat dans la page.</summary>
internal readonly record struct FindHit(int Page, int Index);

internal sealed class DocumentTab : IDisposable
{
    public PdfDocument Doc { get; private set; }
    public string Path { get; }
    public string? Password { get; set; }
    public string FileSizeText { get; private set; } = "";
    public string FormatText { get; }
    public DateTime FileTimeUtc { get; set; }

    public PageLayout Layout { get; private set; } = null!;
    public IList? Thumbs { get; set; }
    public Queue<int> LoadedThumbPages { get; } = new();

    /// <summary>Sommaire du document (charge a la demande ; null = pas encore lu).</summary>
    public IReadOnlyList<OutlineEntry>? Outline { get; set; }
    public bool OutlineChecked;          // vérification des pages du sommaire déjà faite pour ce document
    public HashSet<OutlineEntry> OutlineOpen { get; } = new();      // entrées dépliées du sommaire (mémorisé par document)

    // Selection (une seule a la fois)
    public TextSelection? TextSel { get; set; }
    public RectSelection? RectSel { get; set; }
    public ImageSelection? ImageSel { get; set; }

    public bool HasSelection => TextSel != null || RectSel != null || ImageSel != null;
    public void ClearSelection() { TextSel = null; RectSel = null; ImageSel = null; }

    // Recherche
    public string? SearchText { get; set; }
    public bool MatchCase { get; set; }
    public FindHit? CurrentHit { get; set; }
    public int SearchGeneration;                       // change a chaque nouvelle recherche (invalide les caches)
    public CancellationTokenSource Cancellation { get; private set; } = new();

    public bool ShowLinks { get; set; }

    /// <summary>Annotations masquees (menu Annotations) : reapplique si le document est recharge.</summary>
    public bool HideAnnots { get; set; }
    /// <summary>Des annotations ont ete creees / modifiees / supprimees et pas encore enregistrees.</summary>
    public bool AnnotsDirty { get; set; }

    /// <summary>
    /// Copie temporaire du PDF contenant des annotations non enregistrees venues d'une autre fenetre (onglet glisse) : c'est elle qui est ouverte,
    /// Path reste le fichier d'origine (destination de l'enregistrement). null : le document vient directement de Path.
    /// </summary>
    public string? BackingPath { get; private set; }
    private readonly List<string> _retiredBackings = new();

    public void UseBacking(string path) { BackingPath = path; AnnotsDirty = true; }

    /// <summary>Le document ne depend plus de la copie (enregistre dans Path) : elle sera supprimee des que son fichier sera ferme.</summary>
    public void RetireBacking()
    {
        if (BackingPath != null) _retiredBackings.Add(BackingPath);
        BackingPath = null;
    }

    /// <summary>A appeler quand plus aucun document ouvert ne lit ces copies.</summary>
    public void DeleteRetiredBackings()
    {
        foreach (string p in _retiredBackings)
        {
            try { File.Delete(p); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Diag.Note("DocumentTab.DeleteBacking", e); }
        }
        _retiredBackings.Clear();
    }
    /// <summary>Jusqu'a cette date, les changements du fichier (notre propre enregistrement) ne declenchent pas de rechargement.</summary>
    public DateTime IgnoreChangesUntilUtc { get; set; }

    /// <summary>Etat d'avant un clic sur "Ajuster a la largeur / a la page" de la barre d'outils (rendu au second clic).</summary>
    public double? PrevZoom { get; set; }
    public PageArrangement PrevKind { get; set; }
    public bool PrevContinuous { get; set; }

    public DocumentTab(PdfDocument doc, string path, string? password)
    {
        Doc = doc;
        Path = path;
        Password = password;
        FormatText = System.IO.Path.GetExtension(path).TrimStart('.').ToUpperInvariant();
        RefreshFileInfo();
    }

    public void RefreshFileInfo()
    {
        try
        {
            var info = new FileInfo(Path);
            double mb = info.Length / (1024.0 * 1024.0);
            FileSizeText = mb >= 0.1 ? mb.ToString("0.0", CultureInfo.InvariantCulture).Replace('.', L.DecimalSeparator) + L.T(" Mo")
                                     : Math.Max(1, info.Length / 1024) + L.T(" Ko");
            FileTimeUtc = info.LastWriteTimeUtc;
        }
        catch (Exception)
        {
            FileSizeText = "";
        }
    }

    /// <summary>
    /// Cree le moteur de mise en page avec la taille de toutes les pages (a appeler hors du thread d'interface).
    /// </summary>
    public void BuildLayout(SizeD[] pageSizesPt, SizeD viewport, FileRecord? state, AppSettings defaults)
    {
        // Les "Ajuster au contenu" interrogent le document page par page, a la demande.
        PdfDocument doc = Doc;
        Layout = new PageLayout(pageSizesPt, p =>
        {
            try { return doc.GetContentBox(p - 1); }
            catch (Exception) { return null; }
        });
        Layout.SetViewport(viewport);

        // Premier affichage (sans etat memorise) : meme choix que SumatraPDF, selon le format et le mode par defaut.
        InitialView start = state == null ? PdfPreferences.Resolve(defaults.DefaultDisplay, Path)
                                          : new InitialView(state.Layout, state.Continuous, state.R2L);
        PageArrangement kind = start.Kind;
        bool continuous = start.Continuous;
        double zoom = state?.Zoom ?? defaults.DefaultZoom;
        if (!Z.IsValid(zoom)) zoom = Z.FitPage;
        int rotation = state?.Rotation ?? 0;
        Layout.R2L = start.R2L;

        Layout.Initialize(kind, continuous, zoom, rotation, 1);

        if (state != null && state.Page >= 1 && state.Page <= Layout.PageCount)
            Layout.SetScrollState(new ScrollState(state.Page, state.ScrollX, state.ScrollY));
    }

    /// <summary>Remplace le document (rechargement apres modification du fichier) en gardant la position.</summary>
    public void ReplaceDocument(PdfDocument newDoc, SizeD[] pageSizesPt, SizeD viewport)
    {
        ScrollState? ss = Layout?.GetScrollState();
        PageArrangement kind = Layout?.Kind ?? PageArrangement.Single;
        bool continuous = Layout?.Continuous ?? true;
        double zoom = Layout?.ZoomVirtual ?? Z.FitPage;
        int rotation = Layout?.Rotation ?? 0;
        bool r2l = Layout?.R2L ?? false;

        PdfDocument old = Doc;
        Doc = newDoc;
        AnnotsDirty = false;
        try { if (HideAnnots) newDoc.HideAnnotations = true; } catch (Exception swallowed) { Diag.Note("DocumentTab:142", swallowed); }
        Outline = null;
        OutlineOpen.Clear();
        OutlineChecked = false;
        Thumbs = null;
        LoadedThumbPages.Clear();
        ClearSelection();
        CurrentHit = null;
        RefreshFileInfo();

        PdfDocument doc = Doc;
        Layout = new PageLayout(pageSizesPt, p =>
        {
            try { return doc.GetContentBox(p - 1); }
            catch (Exception) { return null; }
        });
        Layout.SetViewport(viewport);
        Layout.R2L = r2l;
        Layout.Initialize(kind, continuous, zoom, rotation, 1);
        if (ss is { } s && s.Page <= Layout.PageCount) Layout.SetScrollState(s);

        old.Dispose();
        DeleteRetiredBackings();
    }

    /// <summary>Etat a memoriser dans l'historique des fichiers.</summary>
    public void SaveStateTo(FileRecord r)
    {
        if (Layout == null) return;
        ScrollState ss = Layout.GetScrollState();
        r.Page = ss.Page;
        r.PageCount = Layout.PageCount;
        r.ScrollX = ss.X;
        r.ScrollY = ss.Y;
        r.Zoom = Layout.ZoomVirtual;
        r.Rotation = Layout.Rotation;
        r.Layout = Layout.Kind;
        r.Continuous = Layout.Continuous;
        r.R2L = Layout.R2L;
    }

    public void CancelSearch()
    {
        Cancellation.Cancel();
        Cancellation.Dispose();
        Cancellation = new CancellationTokenSource();
    }

    public void Dispose()
    {
        Cancellation.Cancel();
        Doc.Dispose();
        RetireBacking();
        DeleteRetiredBackings();
    }
}
