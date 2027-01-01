// =============================================================================
//  PdfDocument.cs  -  V1
//  Enveloppe C# (propre et sure) autour des fonctions de MuPdfNative.dll.
//  Le reste de l'application n'appelle JAMAIS la DLL directement.
// =============================================================================
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace Scandium;

/// <summary>Declarations P/Invoke : un reflet exact des fonctions exportees en C++.</summary>
internal static partial class MuPdfNative
{
    private const string Dll = "MuPdfNative.dll";

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int GetPageCount(IntPtr doc);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int GetPageSize(IntPtr doc, int pageIndex, out float width, out float height);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int RenderPageDib(IntPtr doc, int pageIndex, float scaleX, float scaleY, int rotation,
                                           out IntPtr buffer, out int width, out int height, out int stride);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int GetOutlineCount(IntPtr doc);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int GetOutlineItem(IntPtr doc, int index, byte[] titleBuffer, int capacity,
                                            out int level, out int page);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int GetSelectionRects(IntPtr doc, int pageIndex, float scaleX, float scaleY, int rotation,
                                               float ax, float ay, float bx, float by, int mode,
                                               [Out] int[] rects, int maxRects);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int GetSelectionText(IntPtr doc, int pageIndex, float scaleX, float scaleY, int rotation,
                                              float ax, float ay, float bx, float by, int mode,
                                              byte[] buffer, int capacity);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int HitTest(IntPtr doc, int pageIndex, float scaleX, float scaleY, int rotation,
                                     float px, float py, [Out] int[] imageRect);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int ExtractImage(IntPtr doc, int pageIndex, float scaleX, float scaleY, int rotation,
                                          float px, float py,
                                          out IntPtr buffer, out int width, out int height, out int stride);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    public static extern IntPtr OpenDocEx(string path, [MarshalAs(UnmanagedType.LPUTF8Str)] string? password, out int status);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int RenderRegion(IntPtr doc, int pageIndex, float scaleX, float scaleY, int rotation,
                                          int x0, int y0, int x1, int y1, int flags,
                                          out IntPtr buffer, out int width, out int height, out int stride);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int RelayoutDoc(IntPtr doc, float width, float height, float em);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int IsReflowable(IntPtr doc);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int LinkCount(IntPtr doc, int pageIndex);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int LinkRects(IntPtr doc, int pageIndex, float scaleX, float scaleY, int rotation,
                                       [Out] int[] rects, int maxLinks);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int LinkInfo(IntPtr doc, int pageIndex, int index, out int external, out int targetPage,
                                      out float targetX, out float targetY, byte[] uri, int capacity);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int LinkAt(IntPtr doc, int pageIndex, float scaleX, float scaleY, int rotation, float px, float py);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int GetContentBox(IntPtr doc, int pageIndex, [Out] float[] box);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int GetMetadata(IntPtr doc, [MarshalAs(UnmanagedType.LPUTF8Str)] string key, byte[] buffer, int capacity);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int GetRectText(IntPtr doc, int pageIndex, float scaleX, float scaleY, int rotation,
                                         float x0, float y0, float x1, float y1, byte[] buffer, int capacity);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int SearchPageEx(IntPtr doc, int pageIndex, [MarshalAs(UnmanagedType.LPUTF8Str)] string needle,
                                          float scaleX, float scaleY, int rotation, [Out] int[] rects, int maxHits, int matchCase);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern void FreeBuffer(IntPtr buffer);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern void CloseDoc(IntPtr doc);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern void TrimMemory(IntPtr doc);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr GetLastErrorText();

    /// <summary>Lit le dernier message d'erreur de la DLL (texte UTF-8).</summary>
    public static string LastError()
    {
        IntPtr p = GetLastErrorText();
        return (p == IntPtr.Zero ? null : Marshal.PtrToStringUTF8(p)) ?? L.T("Erreur inconnue");
    }
}

/// <summary>Resultat d'une tentative d'ouverture.</summary>
internal enum OpenStatus { Ok = 0, PasswordRequired = 1, WrongPassword = 2, Error = 3 }

/// <summary>Un lien de la page : adresse web ou destination dans le document.</summary>
internal sealed record PdfLink(bool External, int TargetPage, double TargetX, double TargetY, string Uri);

/// <summary>Une entree du sommaire (signets) : titre, niveau d'imbrication, page (0-based, -1 = aucune).</summary>
internal sealed record OutlineEntry(string Title, int Level, int Page, double DestY = -1)
{
    // Le TreeView affiche Content.ToString() : on y met simplement le titre.
    public override string ToString() => Title;

    // Deux entrées identiques (même titre, niveau et page) restent deux entrées distinctes : égalité par référence.
    public bool Equals(OutlineEntry? other) => ReferenceEquals(this, other);
    public override int GetHashCode() => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(this);
}

/// <summary>Rectangle en pixels (coin haut-gauche inclus, coin bas-droit exclu).</summary>
internal readonly record struct PixelRect(int X0, int Y0, int X1, int Y1)
{
    public int Width => X1 - X0;
    public int Height => Y1 - Y0;
}

/// <summary>Granularite de la selection de texte (simple clic = caracteres, double = mots, triple = lignes).</summary>
internal enum SelectGranularity
{
    Char = 0,
    Word = 1,
    Line = 2
}

/// <summary>Ce qui se trouve sous le curseur sur la page.</summary>
internal enum HitKind
{
    Busy = -1,   // le document est occupe (rendu en cours) : on reessaiera au prochain mouvement
    None = 0,
    Text = 1,
    Image = 2
}

/// <summary>
/// Buffer image qui reste dans la memoire native (aucune copie dans un tableau gere).
/// - RenderFrame : BGRA 32 bits, copie ensuite directement dans le WriteableBitmap
/// - RenderDib   : BGR 24 bits, passe tel quel a StretchDIBits (impression)
/// Dispose() le libere via FreeBuffer.
/// </summary>
internal sealed class NativeDib : IDisposable
{
    public IntPtr Pointer { get; private set; }
    public int Width { get; }
    public int Height { get; }
    public int Stride { get; }

    public NativeDib(IntPtr pointer, int width, int height, int stride)
    {
        Pointer = pointer; Width = width; Height = height; Stride = stride;
    }

    public void Dispose()
    {
        if (Pointer != IntPtr.Zero)
        {
            MuPdfNative.FreeBuffer(Pointer);
            Pointer = IntPtr.Zero;
        }
    }
}

/// <summary>Un document ouvert. Thread-safe : les appels natifs sont serialises par un verrou.</summary>
internal sealed partial class PdfDocument : IDisposable
{
    private IntPtr _handle;
    private readonly object _sync = new();
    private static bool _noTrimExport;      // la DLL livree ne possede pas TrimMemory (ancienne version) : on n'insiste pas

    /// <summary>Vide le cache du moteur (images decodees, polices) et rend la memoire a Windows. A appeler apres une pause de lecture : il se reconstruit au rendu suivant.</summary>
    public void TrimEngineMemory()
    {
        if (_noTrimExport) return;
        try
        {
            lock (_sync)
            {
                if (_handle == IntPtr.Zero) return;
                MuPdfNative.TrimMemory(_handle);
            }
        }
        catch (EntryPointNotFoundException) { _noTrimExport = true; }
        catch (DllNotFoundException) { _noTrimExport = true; }
        catch (Exception swallowed) { Diag.Note("PdfDocument:208", swallowed); }
    }

    public int PageCount { get; private set; }
    public string FilePath { get; }

    // ---- File de rendu (comme SumatraPDF) : la demande la PLUS RECENTE passe d'abord, les demandes devenues inutiles sont ignorees,
    //      le travail de fond (pages d'avance, vignettes, liens, recherche) ne passe que s'il n'y a plus rien de visible a faire.
    //      Un seul thread dedie : plus de pile de threads bloques qui retardent la page affichee.
    private readonly object _queueLock = new();
    private readonly record struct Job(Action Run, Action Cancel, Func<double>? Priority = null);
    private readonly List<Job> _foreground = new();
    private readonly Queue<Job> _backgroundQueue = new();
    private Thread? _worker;
    private bool _stopWorker;

    private System.Threading.Tasks.Task<T?> Enqueue<T>(Func<T> work, Func<bool>? wanted, bool background, string? tag = null, Func<double>? priority = null)
    {
        long queuedAt = Perf.Enabled ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
        var tcs = new System.Threading.Tasks.TaskCompletionSource<T?>(System.Threading.Tasks.TaskCreationOptions.RunContinuationsAsynchronously);
        Action run = () =>
        {
            try
            {
                if (wanted != null && !wanted()) { tcs.TrySetResult(default); return; }     // plus utile (page quittee) : on ne rend pas
                if (queuedAt != 0)
                {
                    long started = System.Diagnostics.Stopwatch.GetTimestamp();
                    T r = work();
                    long ended = System.Diagnostics.Stopwatch.GetTimestamp();
                    Perf.Log($"{tag ?? "travail"}{(background ? " (fond)" : "")} : attente {Perf.Ms(queuedAt, started)} ms, execution {Perf.Ms(started, ended)} ms");
                    tcs.TrySetResult(r);
                    return;
                }
                tcs.TrySetResult(work());
            }
            catch (Exception ex) { tcs.TrySetException(ex); }
        };
        var job = new Job(run, () => tcs.TrySetResult(default), priority);
        lock (_queueLock)
        {
            if (_stopWorker) { tcs.SetResult(default); return tcs.Task; }
            if (background) _backgroundQueue.Enqueue(job); else _foreground.Add(job);
            if (_worker == null)
            {
                _worker = new Thread(WorkerLoop) { IsBackground = true, Name = L.T("Rendu PDF") };
                _worker.Start();
            }
            Monitor.Pulse(_queueLock);
        }
        return tcs.Task;
    }

    private static double Score(Job j)
    {
        if (j.Priority == null) return 0;
        try { return j.Priority(); }
        catch (Exception) { return 0; }
    }

    private void WorkerLoop()
    {
        while (true)
        {
            Job job;
            lock (_queueLock)
            {
                while (!_stopWorker && _foreground.Count == 0 && _backgroundQueue.Count == 0) Monitor.Wait(_queueLock);
                if (_stopWorker) return;
                if (_foreground.Count > 0)
                {
                    // Le travail le PLUS URGENT d'abord, evalue maintenant (pas au moment de la demande) : pendant un defilement la vue bouge, et la tuile
                    // demandee en dernier est celle qui est le plus LOIN. "La plus recente d'abord" faisait passer l'avance avant ce qui est deja a l'ecran.
                    // A urgence egale, la plus recente d'abord.
                    int best = _foreground.Count - 1;
                    double bestScore = Score(_foreground[best]);
                    for (int i = _foreground.Count - 2; i >= 0 && bestScore > 0; i--)
                    {
                        double sc = Score(_foreground[i]);
                        if (sc < bestScore) { best = i; bestScore = sc; }
                    }
                    job = _foreground[best];
                    _foreground.RemoveAt(best);
                }
                else job = _backgroundQueue.Dequeue();
            }
            job.Run();
        }
    }

    /// <summary>Rend une zone de page dans la file. Renvoie null si la demande n'etait plus utile (wanted() faux au moment de son tour).</summary>
    public System.Threading.Tasks.Task<NativeDib?> RenderRegionAsync(int pageIndex, float scale, int rotation, int x0, int y0, int x1, int y1,
                                                                     int flags, Func<bool>? wanted, bool background = false, Func<double>? priority = null)
        => Enqueue(() => RenderRegion(pageIndex, scale, rotation, x0, y0, x1, y1, flags), wanted, background, $"rendu page {pageIndex + 1} {x1 - x0}x{y1 - y0}", priority);

    /// <summary>Travail de fond quelconque (liens, recherche...) : passe apres tous les rendus de pages visibles.</summary>
    public System.Threading.Tasks.Task<T?> RunBackground<T>(Func<T> work) => Enqueue(work, null, true, "travail de fond");

    private PdfDocument(IntPtr handle, int pageCount, string filePath)
    {
        _handle = handle;
        PageCount = pageCount;
        FilePath = filePath;
    }

    /// <summary>Ouvre un document. Leve une exception avec le message de MuPDF en cas d'echec.</summary>
    public static PdfDocument Open(string path) => TryOpen(path, null, out PdfDocument? doc, out OpenStatus status)
        ? doc!
        : throw new InvalidOperationException(status == OpenStatus.PasswordRequired ? L.T("Ce document est protégé par un mot de passe.") : MuPdfNative.LastError());

    /// <summary>Ouvre un document, avec un mot de passe eventuel. Renvoie le statut (mot de passe requis, incorrect...).</summary>
    public static bool TryOpen(string path, string? password, out PdfDocument? document, out OpenStatus status)
    {
        document = null;
        IntPtr h = MuPdfNative.OpenDocEx(path, password, out int st);
        status = (OpenStatus)st;
        if (h == IntPtr.Zero) return false;

        int count = MuPdfNative.GetPageCount(h);
        if (count <= 0)
        {
            MuPdfNative.CloseDoc(h);
            status = OpenStatus.Error;
            return false;
        }
        document = new PdfDocument(h, count, path);
        return true;
    }

    /// <summary>Taille de la page en points PDF (1 point = 1/72 pouce).</summary>
    public (float Width, float Height) GetPageSize(int pageIndex)
    {
        lock (_sync)
        {
            ThrowIfDisposed();
            if (MuPdfNative.GetPageSize(_handle, pageIndex, out float w, out float h) == 0)
                throw Fail();
            return IsSanePageSize(w, h) ? (w, h) : (595f, 842f);      // meme repli que GetAllPageSizes : l'impression et l'apercu restent coherents avec la mise en page
        }
    }

    /// <summary>Rend une page en DIB 24 bits (impression). L'appelant doit faire Dispose().</summary>
    public NativeDib RenderDib(int pageIndex, float scaleX, float scaleY, int rotation)
    {
        lock (_sync)
        {
            ThrowIfDisposed();
            if (MuPdfNative.RenderPageDib(_handle, pageIndex, scaleX, scaleY, rotation,
                                          out IntPtr buf, out int w, out int h, out int stride) == 0)
                throw Fail();
            return new NativeDib(buf, w, h, stride);
        }
    }

    /// <summary>Sommaire du document (liste a plat, avec le niveau de chaque entree).</summary>
    public IReadOnlyList<OutlineEntry> GetOutline()
    {
        lock (_sync)
        {
            ThrowIfDisposed();
            int count = MuPdfNative.GetOutlineCount(_handle);
            var list = new List<OutlineEntry>(Math.Max(count, 0));
            var buffer = new byte[1024];

            for (int i = 0; i < count; i++)
            {
                if (MuPdfNative.GetOutlineItem(_handle, i, buffer, buffer.Length, out int level, out int page) == 0)
                    continue;

                int len = Array.IndexOf(buffer, (byte)0);
                if (len < 0) len = buffer.Length;
                list.Add(new OutlineEntry(Encoding.UTF8.GetString(buffer, 0, len), level, page));
            }
            return list;
        }
    }

    // ---------------------------------------------------------------------
    //  Selection de texte, survol, copie d'image
    //  Coordonnees en PIXELS du bitmap rendu avec les memes scale et rotation.
    // ---------------------------------------------------------------------
    private const int MaxSelectionRects = 4000;

    /// <summary>Rectangles a surligner pour la selection A-B. Renvoie null si le document est occupe.</summary>
    public IReadOnlyList<PixelRect>? GetSelectionRects(int pageIndex, float scale, int rotation,
        double ax, double ay, double bx, double by, SelectGranularity granularity, int lockTimeoutMs = 20)
    {
        if (!Monitor.TryEnter(_sync, lockTimeoutMs)) return null;
        try
        {
            ThrowIfDisposed();
            var rects = new int[MaxSelectionRects * 4];
            int n = MuPdfNative.GetSelectionRects(_handle, pageIndex, scale, scale, rotation,
                (float)ax, (float)ay, (float)bx, (float)by, (int)granularity, rects, MaxSelectionRects);
            if (n < 0) throw Fail();

            return ToRects(rects, n);
        }
        finally { Monitor.Exit(_sync); }
    }

    /// <summary>Texte de la selection A-B (fins de ligne Windows). Chaine vide s'il n'y a rien.</summary>
    public string GetSelectionText(int pageIndex, float scale, int rotation,
        double ax, double ay, double bx, double by, SelectGranularity granularity)
    {
        lock (_sync)
        {
            ThrowIfDisposed();
            var buffer = new byte[64 * 1024];
            int len = MuPdfNative.GetSelectionText(_handle, pageIndex, scale, scale, rotation,
                (float)ax, (float)ay, (float)bx, (float)by, (int)granularity, buffer, buffer.Length);
            if (len < 0) throw Fail();

            // Texte plus long que le tampon : on recommence avec la taille exacte.
            if (len > buffer.Length - 1)
            {
                buffer = new byte[len + 1];
                len = MuPdfNative.GetSelectionText(_handle, pageIndex, scale, scale, rotation,
                    (float)ax, (float)ay, (float)bx, (float)by, (int)granularity, buffer, buffer.Length);
                if (len < 0) throw Fail();
            }

            int end = Array.IndexOf(buffer, (byte)0);
            return SearchText.NormalizeCopied(Encoding.UTF8.GetString(buffer, 0, end < 0 ? buffer.Length : end));
        }
    }

    /// <summary>
    /// Que trouve-t-on sous le point ? (texte, image, rien). Ne bloque pas : renvoie
    /// HitKind.Busy si le document est occupe, pour ne jamais figer l'interface.
    /// </summary>
    public HitKind HitTest(int pageIndex, float scale, int rotation, double px, double py,
                           out PixelRect imageRect, int lockTimeoutMs = 20)
    {
        imageRect = default;
        if (!Monitor.TryEnter(_sync, lockTimeoutMs)) return HitKind.Busy;
        try
        {
            ThrowIfDisposed();
            var r = new int[4];
            int kind = MuPdfNative.HitTest(_handle, pageIndex, scale, scale, rotation, (float)px, (float)py, r);
            if (kind < 0) throw Fail();
            if (kind == 2) imageRect = new PixelRect(r[0], r[1], r[2], r[3]);
            return (HitKind)kind;
        }
        finally { Monitor.Exit(_sync); }
    }

    /// <summary>Extrait l'image situee sous le point (BGRA). L'appelant doit faire Dispose().</summary>
    public NativeDib ExtractImage(int pageIndex, float scale, int rotation, double px, double py)
    {
        lock (_sync)
        {
            ThrowIfDisposed();
            if (MuPdfNative.ExtractImage(_handle, pageIndex, scale, scale, rotation, (float)px, (float)py,
                                         out IntPtr buf, out int w, out int h, out int stride) == 0)
                throw Fail();
            return new NativeDib(buf, w, h, stride);
        }
    }

    // ---------------------------------------------------------------------
    //  Rendu par zone, tailles, contenu
    // ---------------------------------------------------------------------
    /// <summary>Taille de toutes les pages en points (appele une fois a l'ouverture, hors du thread d'interface).</summary>
    /// <summary>Une taille de page exploitable : finie et d'au moins 1 point de chaque cote.</summary>
    private static bool IsSanePageSize(float w, float h) => float.IsFinite(w) && float.IsFinite(h) && w >= 1 && h >= 1 && w <= 100000 && h <= 100000;

    public SizeD[] GetAllPageSizes()
    {
        var sizes = new SizeD[PageCount];
        for (int i = 0; i < sizes.Length; i++)
        {
            lock (_sync)
            {
                ThrowIfDisposed();
                sizes[i] = MuPdfNative.GetPageSize(_handle, i, out float w, out float h) != 0 && IsSanePageSize(w, h) ? new SizeD(w, h) : new SizeD(595, 842);   // page degeneree (0, NaN...) : A4, sinon zoom nul et defilement faux
            }
        }
        return sizes;
    }

    /// <summary>
    /// Rend une zone d'une page (coordonnees en pixels du bitmap complet de la page a cette echelle).
    /// flags : 1 = couleurs inversees, 2 = sepia. L'appelant doit faire Dispose().
    /// </summary>
    public NativeDib RenderRegion(int pageIndex, float scale, int rotation, int x0, int y0, int x1, int y1, int flags)
    {
        lock (_sync)
        {
            ThrowIfDisposed();
            if (MuPdfNative.RenderRegion(_handle, pageIndex, scale, scale, rotation, x0, y0, x1, y1, flags,
                                         out IntPtr buf, out int w, out int h, out int stride) == 0)
                throw Fail();
            return new NativeDib(buf, w, h, stride);
        }
    }

    /// <summary>Rectangle de contenu de la page, en points (null si la page est vide).</summary>
    public RectD? GetContentBox(int pageIndex)
    {
        lock (_sync)
        {
            ThrowIfDisposed();
            var box = new float[4];
            return MuPdfNative.GetContentBox(_handle, pageIndex, box) != 0
                ? new RectD(box[0], box[1], box[2] - box[0], box[3] - box[1])
                : null;
        }
    }

    public bool IsReflowable
    {
        get { lock (_sync) { ThrowIfDisposed(); return MuPdfNative.IsReflowable(_handle) != 0; } }
    }

    /// <summary>Nouvelle mise en page d'un livre numerique (taille de page en points, taille du texte).</summary>
    public int Relayout(float widthPt, float heightPt, float fontPt)
    {
        lock (_sync)
        {
            ThrowIfDisposed();
            int n = MuPdfNative.RelayoutDoc(_handle, widthPt, heightPt, fontPt);
            if (n < 0) throw Fail();
            PageCount = n;
            return n;
        }
    }

    /// <summary>Metadonnee ("info:Title", "info:Author", "format"...). Chaine vide si absente.</summary>
    public string GetMetadata(string key)
    {
        lock (_sync)
        {
            ThrowIfDisposed();
            var buffer = new byte[1024];
            int len = MuPdfNative.GetMetadata(_handle, key, buffer, buffer.Length);
            if (len < 0) return "";
            int end = Array.IndexOf(buffer, (byte)0);
            return Encoding.UTF8.GetString(buffer, 0, end < 0 ? buffer.Length : end);
        }
    }

    // ---------------------------------------------------------------------
    //  Liens
    // ---------------------------------------------------------------------
    /// <summary>Rectangles (pixels) et details des liens de la page. Null si le document est occupe.</summary>
    public (PixelRect Rect, PdfLink Link)[]? GetLinks(int pageIndex, float scale, int rotation, int lockTimeoutMs = -1)
    {
        if (!(lockTimeoutMs < 0 ? Lock() : Monitor.TryEnter(_sync, lockTimeoutMs))) return null;
        try
        {
            ThrowIfDisposed();
            int n = MuPdfNative.LinkCount(_handle, pageIndex);
            if (n <= 0) return Array.Empty<(PixelRect, PdfLink)>();
            n = Math.Min(n, 2000);

            var rects = new int[n * 4];
            int m = MuPdfNative.LinkRects(_handle, pageIndex, scale, scale, rotation, rects, n);
            var result = new List<(PixelRect, PdfLink)>(Math.Max(m, 0));
            var uri = new byte[2048];
            for (int i = 0; i < m; i++)
            {
                if (MuPdfNative.LinkInfo(_handle, pageIndex, i, out int ext, out int page, out float tx, out float ty, uri, uri.Length) == 0)
                    continue;
                int end = Array.IndexOf(uri, (byte)0);
                string text = Encoding.UTF8.GetString(uri, 0, end < 0 ? uri.Length : end);
                result.Add((new PixelRect(rects[i * 4], rects[i * 4 + 1], rects[i * 4 + 2], rects[i * 4 + 3]),
                            new PdfLink(ext != 0, page, tx, ty, text)));
            }
            return result.ToArray();
        }
        finally { Monitor.Exit(_sync); }
    }

    private bool Lock() { Monitor.Enter(_sync); return true; }

    /// <summary>Lien situe sous le point (pixels de la page), ou null. Ne bloque pas.</summary>
    public PdfLink? LinkAt(int pageIndex, float scale, int rotation, double px, double py, int lockTimeoutMs = 20)
    {
        if (!Monitor.TryEnter(_sync, lockTimeoutMs)) return null;
        try
        {
            ThrowIfDisposed();
            int index = MuPdfNative.LinkAt(_handle, pageIndex, scale, scale, rotation, (float)px, (float)py);
            if (index < 0) return null;

            var uri = new byte[2048];
            if (MuPdfNative.LinkInfo(_handle, pageIndex, index, out int ext, out int page, out float tx, out float ty, uri, uri.Length) == 0)
                return null;
            int end = Array.IndexOf(uri, (byte)0);
            return new PdfLink(ext != 0, page, tx, ty, Encoding.UTF8.GetString(uri, 0, end < 0 ? uri.Length : end));
        }
        finally { Monitor.Exit(_sync); }
    }

    // ---------------------------------------------------------------------
    //  Recherche et texte d'un rectangle
    // ---------------------------------------------------------------------
    /// <summary>Resultats de recherche d'une page avec option de casse (rectangles en pixels). Peut bloquer.</summary>
    /// <summary>Resultats de recherche d'une page, UN rectangle par occurrence (pour passer au resultat suivant). Une occurrence coupee en fin de ligne n'est comptee qu'une fois (premiere partie).</summary>
    public IReadOnlyList<PixelRect> SearchPageEx(int pageIndex, string needle, float scale, int rotation, bool matchCase)
    {
        lock (_sync)
        {
            List<PixelRect> all = SearchRects(pageIndex, needle, scale, rotation, matchCase);
            // Les coupures de ligne sont reperees a l'echelle 1, sans rotation : le meme resultat quel que soit le zoom (la liste des
            // resultats doit etre la meme pour la recherche de page en page et pour l'affichage).
            List<PixelRect> basis = scale == 1f && rotation == 0 ? all : SearchRects(pageIndex, needle, 1f, 0, matchCase);
            bool[] cont = basis.Count == all.Count ? ContinuationFlags(pageIndex, basis, needle, 1f, 0) : new bool[all.Count];
            var first = new List<PixelRect>(all.Count);
            for (int i = 0; i < all.Count; i++) if (!cont[i]) first.Add(all[i]);
            return first;
        }
    }

    /// <summary>Tous les rectangles a surligner (une occurrence sur deux lignes en a deux) et, pour chacun, le numero de son occurrence (celui de SearchPageEx).</summary>
    public (List<PixelRect> Rects, int[] Occurrence) SearchPageAll(int pageIndex, string needle, float scale, int rotation, bool matchCase)
    {
        lock (_sync)
        {
            List<PixelRect> all = SearchRects(pageIndex, needle, scale, rotation, matchCase);
            List<PixelRect> basis = scale == 1f && rotation == 0 ? all : SearchRects(pageIndex, needle, 1f, 0, matchCase);
            bool[] cont = basis.Count == all.Count ? ContinuationFlags(pageIndex, basis, needle, 1f, 0) : new bool[all.Count];
            var occ = new int[all.Count];
            int n = -1;
            for (int i = 0; i < all.Count; i++) { if (!cont[i]) n++; occ[i] = Math.Max(n, 0); }
            return (all, occ);
        }
    }

    /// <summary>
    /// MuPDF renvoie un rectangle par ligne : "internationalisation" coupe en "interna-" / "tionalisation", ou une phrase sur deux lignes, donne deux rectangles.
    /// cont[i] = vrai si le rectangle i prolonge l'occurrence commencee au rectangle i-1. On ne teste que les paires qui ressemblent a
    /// une coupure de ligne (ligne suivante, debut a gauche) et on verifie par le texte que le mot cherche n'est entier dans aucun des deux.
    /// </summary>
    private bool[] ContinuationFlags(int pageIndex, List<PixelRect> rects, string needle, float scale, int rotation)
    {
        var cont = new bool[rects.Count];
        if (rects.Count < 2 || rotation != 0 || SearchText.HasRtl(needle)) return cont;
        string want = Squash(SearchText.NormalizeNeedle(needle));
        if (want.Length == 0) return cont;
        try
        {
            for (int i = 1; i < rects.Count; i++)
            {
                PixelRect p = rects[i - 1], r = rects[i];
                int h = Math.Max(1, p.Height);
                bool nextLine = r.Y0 >= p.Y0 + h * 0.6 && r.Y0 <= p.Y0 + h * 3 && r.X0 <= p.X0;
                if (!nextLine) continue;
                string t1 = Squash(BandText(pageIndex, scale, rotation, p));
                if (t1.Contains(want, StringComparison.Ordinal)) continue;            // l'occurrence est entiere sur la premiere ligne
                string t2 = Squash(BandText(pageIndex, scale, rotation, r));
                if ((t1 + t2).Contains(want, StringComparison.Ordinal)) cont[i] = true;
            }
        }
        catch (InvalidOperationException) { /* texte illisible : un resultat par rectangle */ }
        return cont;
    }

    /// <summary>Texte d'un resultat : bande centrale de la ligne (les lignes voisines se chevauchent) un peu elargie sur les cotes (dernier caractere).</summary>
    private string BandText(int pageIndex, float scale, int rotation, PixelRect r)
    {
        double h = Math.Max(1, r.Height);
        return GetRectText(pageIndex, scale, rotation, r.X0 - 2, r.Y0 + h * 0.3, r.X1 + 2, r.Y1 - h * 0.3);
    }

    /// <summary>Texte reduit a ses lettres et chiffres, sans casse ni accents : pour comparer une phrase coupee en fin de ligne.</summary>
    private static string Squash(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (char c in Formatting.Fold(s)) if (char.IsLetterOrDigit(c)) sb.Append(c);
        return sb.ToString();
    }

    private List<PixelRect> SearchRects(int pageIndex, string needle, float scale, int rotation, bool matchCase)
    {
        lock (_sync)
        {
            ThrowIfDisposed();
            var all = new List<PixelRect>();
            needle = SearchText.NormalizeNeedle(needle);
            if (needle.Length == 0) return all;
            var variants = SearchText.Variants(needle, matchCase, L.Code == "tr");
            int contributing = 0;                       // variantes qui ont apporte au moins un resultat nouveau
            foreach (string variant in variants)
            {
                var rects = new int[MaxHitsPerPage * 4];
                int n = MuPdfNative.SearchPageEx(_handle, pageIndex, variant, scale, scale, rotation, rects, MaxHitsPerPage, matchCase ? 1 : 0);
                if (n < 0) throw Fail();
                IEnumerable<PixelRect> found = ToRects(rects, n);
                // Arabe / hebreu : MuPDF renvoie un rectangle par lettre ; on les regroupe pour n'avoir qu'un resultat par occurrence.
                if (SearchText.HasRtl(variant))
                    found = SearchText.MergeAdjacent(found.Select(r => (r.X0, r.Y0, r.X1, r.Y1)), 1 + (int)scale)
                                      .Select(r => new PixelRect(r.X0, r.Y0, r.X1, r.Y1));
                bool added = false;
                foreach (PixelRect r in found)
                    if (!all.Any(a => Overlaps(a, r))) { all.Add(r); added = true; }
                if (added) contributing++;
            }
            // Une seule variante a trouve quelque chose : on garde l'ordre de lecture du moteur (colonnes comprises).
            // Plusieurs : on les remet dans l'ordre ligne par ligne, de gauche a droite.
            if (contributing > 1) all = SortReadingOrder(all);
            return all;
        }
    }

    private static List<PixelRect> SortReadingOrder(List<PixelRect> rects)
    {
        var byY = rects.OrderBy(r => r.Y0).ToList();
        var result = new List<PixelRect>(rects.Count);
        var line = new List<PixelRect>();
        int lineY = int.MinValue;
        foreach (PixelRect r in byY)
        {
            if (line.Count > 0 && r.Y0 - lineY > 3) { result.AddRange(line.OrderBy(x => x.X0)); line.Clear(); }
            if (line.Count == 0) lineY = r.Y0;
            line.Add(r);
        }
        result.AddRange(line.OrderBy(x => x.X0));
        return result;
    }

    /// <summary>Deux rectangles de resultat se recouvrent sur la meme ligne : c'est la meme occurrence trouvee par deux variantes.</summary>
    private static bool Overlaps(PixelRect a, PixelRect b) =>
        Math.Abs(a.Y0 - b.Y0) <= 3 && Math.Min(a.X1, b.X1) - Math.Max(a.X0, b.X0) > 0;

    /// <summary>Texte contenu dans un rectangle de la page (selection rectangulaire, Ctrl + glisser).</summary>
    public string GetRectText(int pageIndex, float scale, int rotation, double x0, double y0, double x1, double y1)
    {
        lock (_sync)
        {
            ThrowIfDisposed();
            var buffer = new byte[64 * 1024];
            int len = MuPdfNative.GetRectText(_handle, pageIndex, scale, scale, rotation,
                (float)x0, (float)y0, (float)x1, (float)y1, buffer, buffer.Length);
            if (len < 0) throw Fail();
            if (len > buffer.Length - 1)         // texte plus long que le tampon : on recommence avec la taille exacte
            {
                buffer = new byte[len + 1];
                len = MuPdfNative.GetRectText(_handle, pageIndex, scale, scale, rotation,
                    (float)x0, (float)y0, (float)x1, (float)y1, buffer, buffer.Length);
                if (len < 0) throw Fail();
            }
            int end = Array.IndexOf(buffer, (byte)0);
            return SearchText.NormalizeCopied(Encoding.UTF8.GetString(buffer, 0, end < 0 ? buffer.Length : end));
        }
    }

    // ---------------------------------------------------------------------
    //  Debut et fin du texte d'une page (pour "tout selectionner" et les selections sur plusieurs pages)
    // ---------------------------------------------------------------------
    private readonly Dictionary<int, (double Sx, double Sy, double Ex, double Ey)> _textExtent = new();
    private readonly byte[] _probeBuf = new byte[1];

    /// <summary>
    /// Points de depart et d'arrivee (fractions de la page non tournee) qui selectionnent TOUT le texte de la page.
    /// MuPDF choisit mal l'extremite quand le point est hors des lignes : au-dessus de la premiere ligne, avec deux colonnes,
    /// il demarre dans la derniere colonne ; avec des colonnes de hauteurs differentes la selection "coin a coin" peut meme etre vide.
    /// On verifie donc que la selection coin a coin contient tout le texte de la page ; sinon on cherche, en balayant la page,
    /// le point de depart et le point d'arrivee qui donnent le texte le plus long. Resultat memorise par page.
    /// </summary>
    public (double Sx, double Sy, double Ex, double Ey) PageTextExtent(int pageIndex, int lockTimeoutMs = -1)
    {
        // Resultat deja connu : pas besoin du verrou du moteur (le dessin de la selection ne doit jamais attendre un rendu).
        lock (_textExtent) { if (_textExtent.TryGetValue(pageIndex, out var known)) return known; }
        if (!Monitor.TryEnter(_sync, lockTimeoutMs)) return (0, 0, 1, 1);          // moteur occupe : coins de la page, on recalculera
        try
        {
            ThrowIfDisposed();
            if (_textExtent.TryGetValue(pageIndex, out var cached)) return cached;
            (double, double, double, double) result = (0, 0, 1, 1);
            try
            {
                (float w, float h) = GetPageSize(pageIndex);
                static int NonSpace(string t) { int n = 0; foreach (char c in t) if (!char.IsWhiteSpace(c)) n++; return n; }
                int target = NonSpace(GetRectText(pageIndex, 1f, 0, 0, 0, w, h));
                int corner = NonSpace(GetSelectionText(pageIndex, 1f, 0, -1, -1, w + 1, h + 1, SelectGranularity.Char));
                if (target > 0 && corner < target)
                {
                    const float Step = 3f;
                    int count = (int)(h / Step) + 2;
                    int bestLen = -1; (float x, float y) a = (0, 0);
                    foreach (float x in new[] { 0f, w })
                        for (int i = 0; i < count; i++)
                        {
                            float y = Math.Min(h, i * Step);
                            int len = ProbeLength(pageIndex, x, y, 2 * w, 2 * h);
                            if (len > bestLen) { bestLen = len; a = (x, y); }
                        }
                    int bestEnd = -1; (float x, float y) b = (w, h);
                    foreach (float x in new[] { w, 0f })
                        for (int i = 0; i < count; i++)
                        {
                            float y = Math.Min(h, (count - 1 - i) * Step);
                            int len = ProbeLength(pageIndex, a.x, a.y, x, y);
                            if (len > bestEnd) { bestEnd = len; b = (x, y); }
                        }
                    if (bestEnd > 0) result = (a.x / w, a.y / h, b.x / w, b.y / h);
                }
            }
            catch (InvalidOperationException) { /* page sans texte exploitable : coins de la page */ }
            lock (_textExtent) _textExtent[pageIndex] = result;
            return result;
        }
        finally { Monitor.Exit(_sync); }
    }

    /// <summary>Longueur (en octets) du texte entre deux points d'une page a l'echelle 1 : un tampon d'un octet suffit, le moteur renvoie la longueur complete.</summary>
    private int ProbeLength(int pageIndex, float ax, float ay, float bx, float by) =>
        MuPdfNative.GetSelectionText(_handle, pageIndex, 1f, 1f, 0, ax, ay, bx, by, (int)SelectGranularity.Char, _probeBuf, _probeBuf.Length);

    /// <summary>Nombre maximum de resultats retournes pour une page.</summary>
    public const int MaxHitsPerPage = 256;

    private static InvalidOperationException Fail() => new(MuPdfNative.LastError());

    /// <summary>Convertit le tableau de rectangles rempli par la DLL (4 entiers par rectangle).</summary>
    private static List<PixelRect> ToRects(int[] r, int n)
    {
        var list = new List<PixelRect>(n);
        for (int i = 0; i < n; i++) list.Add(new PixelRect(r[i * 4], r[i * 4 + 1], r[i * 4 + 2], r[i * 4 + 3]));
        return list;
    }

    private void ThrowIfDisposed()
    {
        if (_handle == IntPtr.Zero)
            throw new ObjectDisposedException(nameof(PdfDocument));
    }

    public void Dispose()
    {
        List<Job> pending;
        lock (_queueLock)
        {
            _stopWorker = true;
            pending = new List<Job>(_foreground);
            pending.AddRange(_backgroundQueue);
            _foreground.Clear(); _backgroundQueue.Clear();
            Monitor.PulseAll(_queueLock);
        }
        // Les demandes jamais executees doivent se terminer : sinon les indicateurs "occupe" de l'affichage (prefetch, liens, tuiles) restent bloques.
        foreach (Job j in pending) { try { j.Cancel(); } catch (Exception swallowed) { Diag.Note("PdfDocument:851", swallowed); } }
        lock (_sync)
        {
            if (_handle != IntPtr.Zero)
            {
                MuPdfNative.CloseDoc(_handle);
                _handle = IntPtr.Zero;
            }
        }
    }
}
