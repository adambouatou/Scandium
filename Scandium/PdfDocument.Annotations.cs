// =============================================================================
//  PdfDocument.Annotations.cs
//  Annotations PDF (meme logique que SumatraPDF) : liaison avec les fonctions
//  Annot* de MuPdfNative.dll et methodes sures de PdfDocument.
// =============================================================================
using System;
using System.Runtime.InteropServices;
using System.IO;
using System.Threading;
using System.Text;

namespace Scandium;

/// <summary>Types d'annotation (meme ordre que l'enumeration pdf_annot_type de MuPDF).</summary>
internal enum AnnotType
{
    Text = 0, Link = 1, FreeText = 2, Line = 3, Square = 4, Circle = 5, Polygon = 6, PolyLine = 7,
    Highlight = 8, Underline = 9, Squiggly = 10, StrikeOut = 11, Redact = 12, Stamp = 13, Caret = 14,
    Ink = 15, Popup = 16, FileAttachment = 17, Sound = 18, Movie = 19, Widget = 21
}

/// <summary>Structure echangee avec la DLL (doit rester identique a "struct AnnotData" du C++).</summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
internal unsafe struct NativeAnnot
{
    public int Type, Flags;
    public float X0, Y0, X1, Y1;
    public int HasColor; public fixed float Color[3];
    public int HasInterior; public fixed float Interior[3];
    public float Opacity;
    public float Border; public int HasBorder;
    public int Quadding; public int HasQuad;
    public int HasDA; public float TextSize; public fixed float TextColor[3];
    public int HasLineEnd; public int LineStart; public int LineEnd;
    public int HasIcon; public fixed byte Icon[32];
    public int HasAuthor; public fixed byte Author[128];
    public int HasLine; public float Lx0, Ly0, Lx1, Ly1;
    public int Moveable; public int Resizable;
    public fixed byte Font[16];
    public fixed byte Contents[32768];
}

internal static partial class MuPdfNative
{
    private const string Dll2 = "MuPdfNative.dll";

    [DllImport(Dll2, CallingConvention = CallingConvention.Cdecl)] public static extern unsafe int AnnotGet(IntPtr doc, int page, int index, NativeAnnot* data);
    [DllImport(Dll2, CallingConvention = CallingConvention.Cdecl)] public static extern int AnnotRects(IntPtr doc, int page, float sx, float sy, int rot, [Out] int[] rects, int max);
    [DllImport(Dll2, CallingConvention = CallingConvention.Cdecl)]
    public static extern int AnnotCreate(IntPtr doc, int page, int type, float sx, float sy, int rot, float px, float py,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string? author, [MarshalAs(UnmanagedType.LPUTF8Str)] string? contents, float textSize);
    [DllImport(Dll2, CallingConvention = CallingConvention.Cdecl)]
    public static extern int AnnotCreateMarkup(IntPtr doc, int page, int type, float sx, float sy, int rot,
        float ax, float ay, float bx, float by, int mode, [MarshalAs(UnmanagedType.LPUTF8Str)] string? author);
    [DllImport(Dll2, CallingConvention = CallingConvention.Cdecl)] public static extern unsafe int AnnotSet(IntPtr doc, int page, int index, NativeAnnot* data, int mask);
    [DllImport(Dll2, CallingConvention = CallingConvention.Cdecl)]
    public static extern int AnnotSetRectPx(IntPtr doc, int page, int index, float sx, float sy, int rot, float x0, float y0, float x1, float y1);
    [DllImport(Dll2, CallingConvention = CallingConvention.Cdecl)] public static extern int AnnotDelete(IntPtr doc, int page, int index);
    [DllImport(Dll2, CallingConvention = CallingConvention.Cdecl)] public static extern void SetHideAnnots(IntPtr doc, int hide);
    [DllImport(Dll2, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)] public static extern int DocSave(IntPtr doc, string path, int incremental);
}

/// <summary>Une annotation lue dans le document (valeurs modifiables, puis renvoyees avec Update).</summary>
internal sealed class AnnotInfo
{
    public int Index;
    public AnnotType Type;
    public double X0, Y0, X1, Y1;                  // espace page (points)
    public bool Moveable, Resizable;
    public bool HasColor; public float[] Color = new float[3];
    public bool HasInterior; public float[] Interior = new float[3];
    public float Opacity = 1;
    public bool HasBorder; public float Border;
    public bool HasQuadding; public int Quadding;
    public bool HasTextAppearance; public float TextSize = 12; public float[] TextColor = new float[3]; public string Font = "";
    public bool HasLineEnds; public int LineStart, LineEnd;
    public bool HasIcon; public string Icon = "";
    public string Author = "";
    public string Contents = "";

    // ---- ce que l'on peut modifier selon le type (listes de SumatraPDF : EditAnnotations.cpp) ----
    public bool SupportsColor => Type is AnnotType.Stamp or AnnotType.Text or AnnotType.FileAttachment or AnnotType.Sound or AnnotType.Caret
        or AnnotType.FreeText or AnnotType.Ink or AnnotType.Line or AnnotType.Square or AnnotType.Circle or AnnotType.Polygon
        or AnnotType.PolyLine or AnnotType.Highlight or AnnotType.Underline or AnnotType.StrikeOut or AnnotType.Squiggly;
    public bool SupportsInterior => Type is AnnotType.Circle or AnnotType.Line or AnnotType.PolyLine or AnnotType.Polygon or AnnotType.Square;
    public bool SupportsBorder => Type is AnnotType.FreeText or AnnotType.Ink or AnnotType.Line or AnnotType.Square or AnnotType.Circle
        or AnnotType.Polygon or AnnotType.PolyLine;
    public bool IsMarkup => Type is AnnotType.Highlight or AnnotType.Underline or AnnotType.Squiggly or AnnotType.StrikeOut;

    public static string TypeName(AnnotType t) => t switch
    {
        AnnotType.Text => L.T("Note"), AnnotType.FreeText => L.T("Texte libre"), AnnotType.Line => L.T("Ligne"), AnnotType.Square => L.T("Rectangle"),
        AnnotType.Circle => L.T("Cercle"), AnnotType.Polygon => L.T("Polygone"), AnnotType.PolyLine => L.T("Polyligne"), AnnotType.Highlight => L.T("Surlignage"),
        AnnotType.Underline => L.T("Soulignement"), AnnotType.Squiggly => L.T("Soulignement ondulé"), AnnotType.StrikeOut => L.T("Texte barré"),
        AnnotType.Redact => L.T("Rédaction"), AnnotType.Stamp => L.T("Tampon"), AnnotType.Caret => L.T("Insertion"), AnnotType.Ink => L.T("Dessin libre"),
        AnnotType.FileAttachment => L.T("Pièce jointe"), AnnotType.Sound => L.T("Son"), AnnotType.Movie => L.T("Vidéo"), _ => t.ToString()
    };
    public string TypeText => TypeName(Type);
}

internal sealed partial class PdfDocument
{
    private static unsafe string FixedString(byte* p, int max)
    {
        int n = 0;
        while (n < max && p[n] != 0) n++;
        return Encoding.UTF8.GetString(p, n);
    }

    private static unsafe void PutString(byte* dst, int cap, string s)
    {
        byte[] b = Encoding.UTF8.GetBytes(s ?? "");
        int n = Math.Min(b.Length, cap - 1);
        // ne coupe pas un caractere UTF-8 en deux
        while (n > 0 && n < b.Length && (b[n] & 0xC0) == 0x80) n--;
        for (int i = 0; i < n; i++) dst[i] = b[i];
        dst[n] = 0;
    }

    private static unsafe AnnotInfo ToInfo(int index, NativeAnnot a)
    {
        var o = new AnnotInfo
        {
            Index = index, Type = (AnnotType)a.Type,
            X0 = a.X0, Y0 = a.Y0, X1 = a.X1, Y1 = a.Y1,
            Moveable = a.Moveable != 0, Resizable = a.Resizable != 0,
            HasColor = a.HasColor != 0, HasInterior = a.HasInterior != 0,
            Opacity = a.Opacity, HasBorder = a.HasBorder != 0, Border = a.Border,
            HasQuadding = a.HasQuad != 0, Quadding = a.Quadding,
            HasTextAppearance = a.HasDA != 0, TextSize = a.TextSize,
            HasLineEnds = a.HasLineEnd != 0, LineStart = a.LineStart, LineEnd = a.LineEnd,
            HasIcon = a.HasIcon != 0
        };
        for (int i = 0; i < 3; i++) { o.Color[i] = a.Color[i]; o.Interior[i] = a.Interior[i]; o.TextColor[i] = a.TextColor[i]; }
        o.Icon = FixedString(a.Icon, 32);
        o.Author = FixedString(a.Author, 128);
        o.Contents = FixedString(a.Contents, 32768);
        o.Font = FixedString(a.Font, 16);
        return o;
    }

    /// <summary>True si le document est un PDF (les annotations n'existent que dans les PDF).</summary>
    public bool SupportsAnnotations => Path.GetExtension(FilePath).Equals(".pdf", StringComparison.OrdinalIgnoreCase);

    public unsafe AnnotInfo? GetAnnotation(int pageIndex, int index)
    {
        lock (_sync)
        {
            ThrowIfDisposed();
            NativeAnnot a = default;
            return MuPdfNative.AnnotGet(_handle, pageIndex, index, &a) != 0 ? ToInfo(index, a) : null;
        }
    }

    /// <summary>Rectangles (pixels) et types des annotations de la page, dans l'ordre des index. Null si le document est occupe.</summary>
    public (AnnotType Type, PixelRect Rect)[]? GetAnnotationRects(int pageIndex, float scale, int rotation, int lockTimeoutMs = -1)
    {
        if (!(lockTimeoutMs < 0 ? Lock() : Monitor.TryEnter(_sync, lockTimeoutMs))) return null;
        try
        {
            ThrowIfDisposed();
            if (!SupportsAnnotations) return Array.Empty<(AnnotType, PixelRect)>();
            int max = 512;
            var buf = new int[max * 5];
            int n = MuPdfNative.AnnotRects(_handle, pageIndex, scale, scale, rotation, buf, max);
            if (n <= 0) return Array.Empty<(AnnotType, PixelRect)>();
            var res = new (AnnotType, PixelRect)[n];
            for (int i = 0; i < n; i++)
                res[i] = ((AnnotType)buf[i * 5], new PixelRect(buf[i * 5 + 1], buf[i * 5 + 2], buf[i * 5 + 3], buf[i * 5 + 4]));
            return res;
        }
        finally { Monitor.Exit(_sync); }
    }

    /// <summary>Cree une annotation a un point (pixels de la page, pour l'echelle et la rotation donnees). Renvoie son index.</summary>
    public int CreateAnnotation(int pageIndex, AnnotType type, float scale, int rotation, double px, double py, string author, string contents = "", float textSize = 0)
    {
        lock (_sync)
        {
            ThrowIfDisposed();
            int idx = MuPdfNative.AnnotCreate(_handle, pageIndex, (int)type, scale, scale, rotation, (float)px, (float)py, author, contents, textSize);
            if (idx < 0) throw Fail();
            return idx;
        }
    }

    /// <summary>Surlignage, soulignement, ondule ou barre sur la selection de texte. -2 = rien de selectionne.</summary>
    public int CreateMarkupAnnotation(int pageIndex, AnnotType type, float scale, int rotation,
        double ax, double ay, double bx, double by, SelectGranularity g, string author)
    {
        lock (_sync)
        {
            ThrowIfDisposed();
            int idx = MuPdfNative.AnnotCreateMarkup(_handle, pageIndex, (int)type, scale, scale, rotation,
                (float)ax, (float)ay, (float)bx, (float)by, (int)g, author);
            if (idx == -1) throw Fail();
            return idx;
        }
    }

    public const int AmColor = 1, AmInterior = 2, AmOpacity = 4, AmBorder = 8, AmContents = 16, AmIcon = 32, AmQuadding = 64, AmText = 128, AmLineEnd = 256;

    /// <summary>Applique les proprietes de 'a' designees par le masque.</summary>
    public unsafe void UpdateAnnotation(int pageIndex, AnnotInfo a, int mask)
    {
        lock (_sync)
        {
            ThrowIfDisposed();
            NativeAnnot n = default;
            n.HasColor = a.HasColor ? 1 : 0;
            n.HasInterior = a.HasInterior ? 1 : 0;
            for (int i = 0; i < 3; i++) { n.Color[i] = a.Color[i]; n.Interior[i] = a.Interior[i]; n.TextColor[i] = a.TextColor[i]; }
            n.Opacity = a.Opacity; n.Border = a.Border; n.Quadding = a.Quadding; n.TextSize = a.TextSize;
            n.LineStart = a.LineStart; n.LineEnd = a.LineEnd;
            PutString(n.Icon, 32, a.Icon);
            PutString(n.Contents, 32768, a.Contents);
            PutString(n.Font, 16, a.Font);
            if (MuPdfNative.AnnotSet(_handle, pageIndex, a.Index, &n, mask) == 0)
                throw Fail();
        }
    }

    public void MoveAnnotation(int pageIndex, int index, float scale, int rotation, double x0, double y0, double x1, double y1)
    {
        lock (_sync)
        {
            ThrowIfDisposed();
            if (MuPdfNative.AnnotSetRectPx(_handle, pageIndex, index, scale, scale, rotation, (float)x0, (float)y0, (float)x1, (float)y1) == 0)
                throw Fail();
        }
    }

    public void DeleteAnnotation(int pageIndex, int index)
    {
        lock (_sync)
        {
            ThrowIfDisposed();
            if (MuPdfNative.AnnotDelete(_handle, pageIndex, index) == 0)
                throw Fail();
        }
    }

    private bool _hideAnnots;
    public bool HideAnnotations
    {
        get => _hideAnnots;
        set { lock (_sync) { ThrowIfDisposed(); _hideAnnots = value; MuPdfNative.SetHideAnnots(_handle, value ? 1 : 0); } }
    }

    /// <summary>
    /// Enregistre. incremental = ajout a la fin du fichier ouvert (rapide, signatures conservees) ;
    /// sinon ecriture complete vers 'path' (autre fichier). Renvoie false si l'ecriture incrementale est impossible.
    /// </summary>
    public bool Save(string path, bool incremental)
    {
        lock (_sync)
        {
            ThrowIfDisposed();
            int r = MuPdfNative.DocSave(_handle, path, incremental ? 1 : 0);
            if (r == -2) return false;
            if (r == 0) throw Fail();
            return true;
        }
    }
}
