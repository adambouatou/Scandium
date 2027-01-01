// =============================================================================
//  CrashLog.cs  -  journal des erreurs
//  Toute erreur inattendue est ecrite dans %LOCALAPPDATA%\Scandium\crash.log
//  et affichee dans une fenetre : on voit enfin le VRAI message au lieu d'un
//  simple "le programme s'est arrete avec le code 0xe0434352".
// =============================================================================
using System;
using System.IO;
using System.Runtime.InteropServices;

namespace Scandium;

internal static class CrashLog
{
    public static string FilePath => System.IO.Path.Combine(AppPaths.DataDir, "crash.log");

    [DllImport("user32.dll", EntryPoint = "MessageBoxW", CharSet = CharSet.Unicode)]
    private static extern int MessageBox(IntPtr hWnd, string text, string caption, uint type);

    public static void Write(string where, Exception? ex)
    {
        Program.Trace(where + (ex != null ? " : " + ex.GetType().Name + " " + ex.Message : ""));
        LogFile.Append(FilePath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {where}\r\n{ex}\r\n\r\n", 512 * 1024);     // un journal ne grossit jamais sans limite et ne fait jamais planter
    }

    /// <summary>Ecrit dans le journal ET affiche l'erreur (fenetre Windows simple, fiable meme au demarrage).</summary>
    public static void Show(string where, Exception? ex)
    {
        Write(where, ex);
        try
        {
            string text = $"{where}\r\n\r\n{ex?.GetType().Name}: {ex?.Message}\r\n\r\n{FirstLines(ex?.StackTrace, 8)}\r\n\r\n{L.T("Détails complets : ")}{FilePath}";
            MessageBox(IntPtr.Zero, text, L.T("Scandium - erreur"), 0x10 /* MB_ICONERROR */ | 0x40000 /* MB_TOPMOST */);
        }
        catch (Exception boxFailure) { Program.Trace("Boite d'erreur impossible : " + boxFailure.Message); }
    }

    private static string FirstLines(string? s, int count)
    {
        if (string.IsNullOrEmpty(s)) return "";
        string[] lines = s.Split('\n');
        return string.Join("\n", lines, 0, Math.Min(count, lines.Length)).TrimEnd();
    }
}
