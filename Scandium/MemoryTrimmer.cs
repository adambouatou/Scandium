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
    public static void Trim()
    {
        try
        {
            GC.Collect(2, GCCollectionMode.Optimized, blocking: false);
        }
        catch (Exception)
        {
            // Optimisation facultative : ne jamais faire echouer le programme pour ca.
        }
    }
}
