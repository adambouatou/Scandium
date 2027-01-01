// =============================================================================
//  WindowInterop.cs  -  liens entre fenetres Scandium (chaque fenetre est un processus separe)
//    - le glisser-deposer d'onglet lui-meme est fait par Windows (voir MainWindow.TabDrag.cs) ;
//    - ici : reperer une autre fenetre Scandium sous le curseur, lui envoyer un onglet (WM_COPYDATA) quand le depot a lieu sur une zone
//      que Windows ne traite pas comme cible (zone vide de la barre de titre), et renvoyer « bien recu » a la fenetre d'origine ;
//    - cote reception : un "subclass" de la fenetre ecoute WM_COPYDATA et impose la taille minimale de la fenetre.
// =============================================================================
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Scandium;

internal static class WindowInterop
{
    private const uint WM_COPYDATA = 0x004A;
    private const uint GA_ROOT = 2;
    private const uint SMTO_ABORTIFHUNG = 0x0002;
    private static readonly UIntPtr TransferMagic = (UIntPtr)0x5CA4D11;  // identifie nos messages "voici un onglet" (JSON TabTransfer)
    private static readonly UIntPtr AckMagic = (UIntPtr)0x5CA4D12;       // identifie nos messages "onglet bien recu, tu peux le fermer" (identifiant du glisser)

    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct COPYDATASTRUCT { public UIntPtr dwData; public uint cbData; public IntPtr lpData; }

    [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(POINT p);
    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr hWnd, uint flags);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hWnd, out RECT r);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hWnd, int cmd);
    [DllImport("user32.dll", EntryPoint = "SendMessageTimeoutW")]
    private static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint msg, IntPtr wParam, ref COPYDATASTRUCT lParam, uint flags, uint timeoutMs, out UIntPtr result);

    public static (int X, int Y) CursorPosition()
    {
        return GetCursorPos(out POINT p) ? (p.X, p.Y) : (0, 0);
    }

    public enum DropTarget { Nothing, OwnWindow, OtherWindow }

    /// <summary>Qui est sous le curseur ? Notre fenetre (on ne fait rien), une autre fenetre Scandium (hwnd renvoye) ou rien.</summary>
    public static DropTarget WhatIsUnderCursor(IntPtr myWindow, out IntPtr otherWindow)
    {
        otherWindow = IntPtr.Zero;
        try
        {
            if (!GetCursorPos(out POINT p)) return DropTarget.Nothing;
            IntPtr hit = WindowFromPoint(p);
            if (hit == IntPtr.Zero) return DropTarget.Nothing;
            IntPtr root = GetAncestor(hit, GA_ROOT);
            if (root == IntPtr.Zero) root = hit;
            if (root == myWindow) return DropTarget.OwnWindow;

            GetWindowThreadProcessId(root, out uint pid);
            if (pid == 0 || pid == (uint)Environment.ProcessId) return DropTarget.Nothing;
            using Process other = Process.GetProcessById((int)pid);
            using Process me = Process.GetCurrentProcess();
            if (!string.Equals(other.ProcessName, me.ProcessName, StringComparison.OrdinalIgnoreCase)) return DropTarget.Nothing;
            otherWindow = root;
            return DropTarget.OtherWindow;
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { return DropTarget.Nothing; }   // processus disparu entre-temps
    }

    /// <summary>Envoie un onglet (JSON TabTransfer) a une autre fenetre Scandium. Vrai si elle l'a pris en charge.</summary>
    public static bool SendTransfer(IntPtr targetWindow, IntPtr senderWindow, string json) => SendText(targetWindow, senderWindow, TransferMagic, json);

    /// <summary>Dit a la fenetre d'origine que l'onglet est bien ouvert ici : elle peut le fermer.</summary>
    public static bool SendAck(IntPtr targetWindow, IntPtr senderWindow, string token) => SendText(targetWindow, senderWindow, AckMagic, token);

    private static bool SendText(IntPtr targetWindow, IntPtr senderWindow, UIntPtr magic, string text)
    {
        IntPtr mem = Marshal.StringToHGlobalUni(text);
        try
        {
            var cds = new COPYDATASTRUCT { dwData = magic, cbData = (uint)((text.Length + 1) * 2), lpData = mem };
            IntPtr ok = SendMessageTimeout(targetWindow, WM_COPYDATA, senderWindow, ref cds, SMTO_ABORTIFHUNG, 4000, out UIntPtr result);
            return ok != IntPtr.Zero && result != UIntPtr.Zero;
        }
        finally { Marshal.FreeHGlobal(mem); }
    }

    /// <summary>Met la fenetre au premier plan (ouverte, reduite ou derriere les autres).</summary>
    public static void BringToFront(IntPtr hwnd)
    {
        try
        {
            if (IsIconic(hwnd)) ShowWindow(hwnd, 9 /* SW_RESTORE */);
            SetForegroundWindow(hwnd);
        }
        catch (Exception swallowed) { Diag.Note("WindowInterop:89", swallowed); }
    }

    // ---- reception ---------------------------------------------------------------------
    private delegate IntPtr SubclassProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam, UIntPtr id, UIntPtr data);
    [DllImport("comctl32.dll")] private static extern bool SetWindowSubclass(IntPtr hWnd, SubclassProc proc, UIntPtr id, UIntPtr data);
    [DllImport("comctl32.dll")] private static extern bool RemoveWindowSubclass(IntPtr hWnd, SubclassProc proc, UIntPtr id);
    [DllImport("comctl32.dll")] private static extern IntPtr DefSubclassProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    /// <summary>Taille minimale de la fenetre (pixels ecran) : la barre d'outils ne doit pas etre rognee.</summary>
    public static int MinWidthPx, MinHeightPx;

    private static SubclassProc? _proc;           // garde en vie : le delegue ne doit jamais etre collecte
    private static Action<string>? _onTransfer;
    private static Action<string>? _onAck;
    private static IntPtr _hwnd;

    /// <summary>Ecoute les onglets et accuses de reception venant d'une autre fenetre Scandium.</summary>
    public static void Listen(IntPtr hwnd, Action<string> onTransfer, Action<string> onAck)
    {
        _hwnd = hwnd; _onTransfer = onTransfer; _onAck = onAck;
        _proc = (h, msg, wParam, lParam, id, data) =>
        {
            if (msg == 0x0024 /* WM_GETMINMAXINFO */ && lParam != IntPtr.Zero && (MinWidthPx > 0 || MinHeightPx > 0))
            {
                IntPtr r = DefSubclassProc(h, msg, wParam, lParam);
                try
                {
                    // MINMAXINFO : ptReserved, ptMaxSize, ptMaxPosition, ptMinTrackSize (decalage 24), ptMaxTrackSize
                    if (MinWidthPx > 0) Marshal.WriteInt32(lParam, 24, MinWidthPx);
                    if (MinHeightPx > 0) Marshal.WriteInt32(lParam, 28, MinHeightPx);
                }
                catch (Exception swallowed) { Diag.Note("WindowInterop:120", swallowed); }
                return r;
            }
            if (msg == WM_COPYDATA && lParam != IntPtr.Zero)
            {
                try
                {
                    var cds = Marshal.PtrToStructure<COPYDATASTRUCT>(lParam);
                    if ((cds.dwData == TransferMagic || cds.dwData == AckMagic) && cds.lpData != IntPtr.Zero && cds.cbData >= 2 && cds.cbData < 65536)
                    {
                        string text = Marshal.PtrToStringUni(cds.lpData, (int)(cds.cbData / 2)).TrimEnd('\0');
                        (cds.dwData == TransferMagic ? _onTransfer : _onAck)?.Invoke(text);      // l'appelant remet le travail sur le fil de l'interface
                        return (IntPtr)1;
                    }
                }
                catch (Exception swallowed) { Diag.Note("WindowInterop:135", swallowed); }
            }
            return DefSubclassProc(h, msg, wParam, lParam);
        };
        SetWindowSubclass(hwnd, _proc, (UIntPtr)1, UIntPtr.Zero);
    }

    public static void StopListening()
    {
        try { if (_proc != null && _hwnd != IntPtr.Zero) RemoveWindowSubclass(_hwnd, _proc, (UIntPtr)1); } catch (Exception swallowed) { Diag.Note("WindowInterop:144", swallowed); }
    }

    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vKey);
    /// <summary>Touche actuellement enfoncee (vKey : code de touche Windows).</summary>
    public static bool IsKeyDown(int vKey) => (GetAsyncKeyState(vKey) & 0x8000) != 0;

    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr hWnd);
    private const int TabStripHeightDip = 44;

    /// <summary>Le curseur est-il dans la bande « barre de titre / onglets » de cette fenetre ?</summary>
    public static bool IsOnTabStrip(IntPtr window)
    {
        if (!GetCursorPos(out POINT p) || !GetWindowRect(window, out RECT r)) return false;
        double scale = GetDpiForWindow(window) / 96.0;
        return p.Y >= r.Top && p.Y <= r.Top + (int)(TabStripHeightDip * scale) && p.X >= r.Left && p.X <= r.Right;
    }
}
