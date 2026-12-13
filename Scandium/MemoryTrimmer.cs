// =============================================================================
//  MemoryTrimmer.cs  -  V2.1
//  Rend a Windows la memoire que le programme n'utilise pas : appele apres la
//  fermeture d'un onglet ou quand la fenetre est reduite / en arriere-plan.
//  Le "working set" (RAM visible dans le Gestionnaire des taches) retombe alors
//  a quelques dizaines de Mo ; les pages utiles sont rechargees au besoin.
// =============================================================================
using System;
using System.Runtime;
using System.Runtime.InteropServices;

namespace Scandium;

internal static class MemoryTrimmer
{
    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("psapi.dll")]
    private static extern bool EmptyWorkingSet(IntPtr process);

    public static void Trim()
    {
        try
        {
            // 1) Le ramasse-miettes .NET libere et compacte (y compris le gros tas d'objets).
            GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
            GC.Collect(2, GCCollectionMode.Aggressive, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
            GC.Collect();

            // 2) Windows reprend les pages memoire inutilisees.
            EmptyWorkingSet(GetCurrentProcess());
        }
        catch (Exception)
        {
            // Optimisation facultative : ne jamais faire echouer le programme pour ca.
        }
    }
}
