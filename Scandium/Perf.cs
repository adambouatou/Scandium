// =============================================================================
//  Perf.cs - journal de performance facultatif.
//  Actif seulement si le fichier "perf.on" existe dans %LOCALAPPDATA%\Scandium (il suffit de le creer, vide, puis de relancer Scandium).
//  Ecrit %LOCALAPPDATA%\Scandium\perf.log : pour chaque rendu, le temps passe dans la file d'attente et le temps de rendu du moteur.
//  Sert a savoir OU se perd le temps quand l'affichage d'une page est lent.
// =============================================================================
using System;
using System.Diagnostics;
using System.IO;

namespace Scandium;

internal static class Perf
{
    private static readonly string Dir = Path.Combine(Environment.GetEnvironmentVariable("LOCALAPPDATA") ?? Path.GetTempPath(), "Scandium");
    public static readonly bool Enabled = SafeExists(Path.Combine(Dir, "perf.on"));
    private static readonly object Gate = new();
    private static readonly long Origin = Stopwatch.GetTimestamp();

    private static bool SafeExists(string p) { try { return File.Exists(p); } catch (Exception) { return false; } }

    public static long Ms(long from, long to) => (to - from) * 1000 / Stopwatch.Frequency;

    public static void Log(string text)
    {
        if (!Enabled) return;
        try
        {
            lock (Gate)
            {
                string file = Path.Combine(Dir, "perf.log");
                if (File.Exists(file) && new FileInfo(file).Length > 2 * 1024 * 1024) File.Delete(file);
                File.AppendAllText(file, $"[{Ms(Origin, Stopwatch.GetTimestamp()),8} ms] {text}\r\n");
            }
        }
        catch (Exception swallowed) { Diag.Note("Perf:36", swallowed); }
    }
}
