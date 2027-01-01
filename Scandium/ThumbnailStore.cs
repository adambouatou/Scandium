// =============================================================================
//  ThumbnailStore.cs - vignettes de la page d'accueil ("Frequemment lus")
//  La premiere page de chaque document ouvert est rendue en petit et enregistree
//  dans %LOCALAPPDATA%\Scandium\thumbs\<empreinte>.png
// =============================================================================
using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Windows.Storage.Streams;

namespace Scandium;

internal static class ThumbnailStore
{
    private static string Folder => Path.Combine(AppPaths.DataDir, "thumbs");

    public static string PathFor(string documentPath)
    {
        byte[] hash = SHA1.HashData(Encoding.UTF8.GetBytes(documentPath.ToLowerInvariant()));
        return Path.Combine(Folder, Convert.ToHexString(hash, 0, 10) + ".png");
    }

    /// <summary>Vignette existante pour ce fichier, ou null.</summary>
    public static string? Existing(string documentPath)
    {
        string p = PathFor(documentPath);
        return File.Exists(p) ? p : null;
    }

    /// <summary>Cree la vignette (largeur ~ 220 pixels) si elle n'existe pas ou si le fichier a change.</summary>
    public static async Task CreateAsync(PdfDocument doc, string documentPath)
    {
        try
        {
            string target = PathFor(documentPath);
            if (File.Exists(target) && File.GetLastWriteTimeUtc(target) >= File.GetLastWriteTimeUtc(documentPath)) return;

            (float wPt, _) = doc.GetPageSize(0);
            float scale = 220f / Math.Max(1f, wPt);
            using NativeDib dib = await Task.Run(() => doc.RenderRegion(0, scale, 0, 0, 0, 0, 0, 0));

            Directory.CreateDirectory(Folder);
            using InMemoryRandomAccessStream stream = await DocumentViewer.EncodePngStreamAsync(dib);

            stream.Seek(0);
            var bytes = new byte[stream.Size];
            using (var reader = new DataReader(stream)) { await reader.LoadAsync((uint)stream.Size); reader.ReadBytes(bytes); }
            await File.WriteAllBytesAsync(target, bytes);
        }
        catch (Exception)
        {
            // Une vignette manquante n'est pas grave : la carte affichera une icone.
        }
    }

    public static void Delete(string documentPath)
    {
        try { File.Delete(PathFor(documentPath)); } catch (Exception swallowed) { Diag.Note("ThumbnailStore:60", swallowed); }
    }
}
