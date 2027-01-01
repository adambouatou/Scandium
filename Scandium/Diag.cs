// =============================================================================
//  Diag.cs  -  erreurs « sans consequence » mais jamais silencieuses
//  Certains appels (WinRT, Win32, presse-papiers...) peuvent echouer sans que l'application ait a s'arreter. Au lieu d'un catch vide,
//  l'erreur est ecrite dans errors.log (une fois par minute et par endroit) : elle reste visible lors d'un diagnostic.
// =============================================================================
using System;
using System.Diagnostics;

namespace Scandium;

internal static class Diag
{
    private static readonly LogThrottle Throttle = new(60_000);

    public static string FilePath => System.IO.Path.Combine(AppPaths.DataDir, "errors.log");

    public static void Note(string where, Exception ex)
    {
        long now = Environment.TickCount64;
        if (!Throttle.Allow(where, now, out int skipped)) return;
        string more = skipped > 0 ? $" (+{skipped} identiques ignorees)" : "";
        LogFile.Append(FilePath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {where}{more} : {ex.GetType().Name} {ex.Message}\r\n", 256 * 1024);
    }
}
