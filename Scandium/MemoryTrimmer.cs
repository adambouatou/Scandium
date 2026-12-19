// =============================================================================
//  MemoryTrimmer.cs
//  Gestion de la mémoire alignée sur SumatraPDF : SumatraPDF ne force JAMAIS Windows à reprendre la mémoire du processus (pas de
//  EmptyWorkingSet) ; il libère simplement ce qui n'est plus utile (RenderCache::FreeNotVisible, fermeture d'un document) et laisse
//  le système gérer. Forcer le « working set » à zéro obligeait Windows à relire les pages au retour dans la fenêtre : saccades et
//  pages blanches. Ici : un simple ramasse-miettes (sans compactage agressif) après une fermeture d'onglet ou un passage en arrière-plan.
// =============================================================================
using System;

namespace Scandium;

internal static class MemoryTrimmer
{
    // Les bitmaps (WriteableBitmap) et les objets WinUI pesent des millions d'octets de memoire NATIVE que le ramasse-miettes ne voit pas :
    // un bitmap abandonne n'est libere qu'au prochain passage du ramasse-miettes, qui peut tarder tres longtemps (le tas gere est minuscule).
    // Resultat : la memoire monte pendant la lecture, puis retombe d'un coup. On declenche donc nous-memes un nettoyage, en arriere-plan,
    // des qu'une quantite raisonnable de bitmaps a ete creee (NoteBitmap), et apres une pause (Trim).
    private const long BudgetBytes = 24L * 1024 * 1024;
    private static long _sinceCollect;
    private static int _running;

    /// <summary>A appeler a chaque creation d'un bitmap : declenche un nettoyage quand 24 Mo de bitmaps ont ete crees depuis le dernier.</summary>
    public static void NoteBitmap(int width, int height)
    {
        if (System.Threading.Interlocked.Add(ref _sinceCollect, (long)width * height * 4) < BudgetBytes) return;
        System.Threading.Interlocked.Exchange(ref _sinceCollect, 0);
        Trim();
    }

    /// <summary>Nettoyage complet, sur un thread de fond (l'interface ne l'attend pas). Un seul a la fois.</summary>
    public static void Trim()
    {
        if (System.Threading.Interlocked.Exchange(ref _running, 1) == 1) return;
        System.Threading.Tasks.Task.Run(() =>
        {
            try
            {
                GC.Collect(2, GCCollectionMode.Forced, blocking: true);
                GC.WaitForPendingFinalizers();                 // les bitmaps WinRT rendent leur memoire native dans leur finaliseur
                GC.Collect(0, GCCollectionMode.Forced, blocking: true);
            }
            catch (Exception)
            {
                // Optimisation facultative : ne jamais faire echouer le programme pour ca.
            }
            finally { System.Threading.Volatile.Write(ref _running, 0); }
        });
    }
}
