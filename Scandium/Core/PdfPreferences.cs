using System;
using System.IO;
using System.Text;

namespace Scandium;

/// <summary>
/// Disposition souhaitee par le PDF lui-meme (/PageLayout et /ViewerPreferences /Direction), comme le mode
/// "Automatique" de SumatraPDF : TwoPageRight / TwoColumnRight = Livre, TwoPageLeft / TwoColumnLeft = Deux pages,
/// sinon Une page ; le defilement reste continu. Lecture legere du texte brut du fichier (debut + fin).
/// Les catalogues stockes dans des flux compresses ne sont pas visibles : on reste alors sur "Une page".
/// </summary>
/// <summary>Les 7 modes d'affichage par defaut de SumatraPDF (Options > Disposition par defaut), dans le meme ordre.</summary>
internal enum DisplayChoice { Automatic, SinglePage, Facing, BookView, Continuous, ContinuousFacing, ContinuousBookView }

/// <summary>Disposition de depart d'un document.</summary>
internal readonly record struct InitialView(PageArrangement Kind, bool Continuous, bool R2L);

internal static class PdfPreferences
{
    private static readonly string[] ImageExtensions =
        { ".jpg", ".jpeg", ".png", ".gif", ".bmp", ".tif", ".tiff", ".jp2", ".webp", ".cbz", ".cbr", ".cb7", ".cbt" };

    /// <summary>
    /// Disposition de depart d'un fichier sans etat memorise, comme SumatraPDF (DisplayModel.cpp) :
    /// "Automatique" = ce que prefere le document : PDF = /PageLayout, toujours continu ; images et bandes dessinees
    /// (CBZ...) = UNE page, PAS continu ; EPUB = livre continu ; autres = une page continu.
    /// Un mode choisi dans les parametres s'applique tel quel. Le sens de lecture (R2L) vient toujours du document.
    /// </summary>
    public static InitialView Resolve(DisplayChoice choice, string path)
    {
        string ext = Path.GetExtension(path).ToLowerInvariant();
        PageArrangement kind = PageArrangement.Single;
        bool continuous = true, r2l = false;

        if (Array.IndexOf(ImageExtensions, ext) >= 0) continuous = false;
        else if (ext == ".epub") kind = PageArrangement.Book;
        else if (ext == ".pdf") { var pdf = Read(path); kind = pdf.Kind; r2l = pdf.R2L; }

        switch (choice)
        {
            case DisplayChoice.SinglePage: return new(PageArrangement.Single, false, r2l);
            case DisplayChoice.Facing: return new(PageArrangement.Facing, false, r2l);
            case DisplayChoice.BookView: return new(PageArrangement.Book, false, r2l);
            case DisplayChoice.Continuous: return new(PageArrangement.Single, true, r2l);
            case DisplayChoice.ContinuousFacing: return new(PageArrangement.Facing, true, r2l);
            case DisplayChoice.ContinuousBookView: return new(PageArrangement.Book, true, r2l);
            default: return new(kind, continuous, r2l);
        }
    }

    private const int Chunk = 256 * 1024;

    public static (PageArrangement Kind, bool R2L) Read(string path)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            long len = fs.Length;
            int n = (int)Math.Min(len, Chunk);
            var head = new byte[n];
            ReadAt(fs, 0, head);
            string tail = "";
            if (len > n)
            {
                int m = (int)Math.Min(len - n, Chunk);
                var t = new byte[m];
                ReadAt(fs, len - m, t);
                tail = Encoding.Latin1.GetString(t);
            }
            // La fin du fichier prime (mises a jour incrementales) : on la lit en premier.
            return Parse(tail + "\n" + Encoding.Latin1.GetString(head));
        }
        catch (Exception)
        {
            return (PageArrangement.Single, false);
        }
    }

    private static void ReadAt(FileStream fs, long pos, byte[] buf)
    {
        fs.Seek(pos, SeekOrigin.Begin);
        int got = 0;
        while (got < buf.Length) { int r = fs.Read(buf, got, buf.Length - got); if (r <= 0) break; got += r; }
    }

    /// <summary>Analyse du texte d'un PDF (le premier /PageLayout et /Direction rencontres l'emportent).</summary>
    public static (PageArrangement Kind, bool R2L) Parse(string text)
    {
        PageArrangement kind = PageArrangement.Single;
        string? name = NameAfter(text, "/PageLayout");
        if (name != null)
        {
            if (name.EndsWith("Right", StringComparison.Ordinal)) kind = PageArrangement.Book;
            else if (name.StartsWith("Two", StringComparison.Ordinal)) kind = PageArrangement.Facing;
        }
        bool r2l = string.Equals(NameAfter(text, "/Direction"), "R2L", StringComparison.Ordinal);
        return (kind, r2l);
    }

    private static string? NameAfter(string text, string key)
    {
        int from = 0;
        while (true)
        {
            int i = text.IndexOf(key, from, StringComparison.Ordinal);
            if (i < 0) return null;
            int p = i + key.Length;
            // une cle plus longue (/PageLayoutX) n'est pas la bonne
            if (p < text.Length && IsRegular(text[p])) { from = p; continue; }
            while (p < text.Length && char.IsWhiteSpace(text[p])) p++;
            if (p < text.Length && text[p] == '/')
            {
                int q = p + 1;
                while (q < text.Length && IsRegular(text[q])) q++;
                return text.Substring(p + 1, q - p - 1);
            }
            from = p;
        }
    }

    private static bool IsRegular(char c) =>
        !char.IsWhiteSpace(c) && c != '/' && c != '<' && c != '>' && c != '[' && c != ']' && c != '(' && c != ')' && c != '%' && c != '{' && c != '}';
}
