// =============================================================================
//  Finder.cs - recherche du resultat suivant / precedent
//  Meme comportement que la recherche de SumatraPDF : on parcourt les pages a partir
//  du resultat courant, dans le sens demande, puis on reboucle (avec un message).
// =============================================================================
using System;
using System.Threading;

namespace Scandium;

internal static class Finder
{
    /// <summary>
    /// Renvoie le resultat suivant (forward) ou precedent. current = resultat actuel (null = depart a startPage).
    /// wrapped = vrai si la recherche a du repartir du debut (ou de la fin) du document.
    /// </summary>
    public static FindHit? Next(PdfDocument doc, string needle, bool matchCase, FindHit? current, bool forward,
                                int startPage, CancellationToken cancel, IProgress<int>? progress, out bool wrapped)
    {
        wrapped = false;
        int count = doc.PageCount;
        if (count <= 0 || string.IsNullOrEmpty(needle)) return null;

        int origin = current?.Page ?? Math.Clamp(startPage, 1, count);

        for (int step = 0; step <= count; step++)
        {
            cancel.ThrowIfCancellationRequested();

            int raw = origin - 1 + (forward ? step : -step);
            if (raw < 0 || raw >= count) wrapped = true;
            int page = ((raw % count) + count) % count + 1;
            if (step % 8 == 0) progress?.Report(page);

            int hits = CountHits(doc, page, needle, matchCase);
            if (hits == 0) continue;

            if (step == 0 && current is { } cur)
            {
                // Meme page que le resultat courant : on prend le suivant / precedent dans la page.
                int index = forward ? cur.Index + 1 : Math.Min(cur.Index, hits) - 1;
                if (index >= 0 && index < hits) return new FindHit(page, index);
                continue;
            }
            return new FindHit(page, forward ? 0 : hits - 1);
        }
        return null;
    }

    private static int CountHits(PdfDocument doc, int page, string needle, bool matchCase) =>
        doc.SearchPageEx(page - 1, needle, 1f, 0, matchCase).Count;
}
