// =============================================================================
//  WindowInterop.cs  -  glisser un onglet d'une fenetre Scandium a l'autre
//    - trouver la fenetre Scandium (un AUTRE processus) sous le curseur au moment du depot ;
//    - lui envoyer le chemin du fichier par WM_COPYDATA ; elle l'ouvre dans un nouvel onglet ;
//    - cote reception : un "subclass" de la fenetre ecoute WM_COPYDATA.
//  Chaque fenetre Scandium est un processus separe (comme avant) : c'est le moyen le plus simple et le plus sur.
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
    private static readonly UIntPtr OpenMagic = (UIntPtr)0x5CA4D10;      // identifie nos messages "ouvrir ce fichier"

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
        catch (Exception) { return DropTarget.Nothing; }
    }

    /// <summary>Envoie le chemin d'un fichier a une autre fenetre Scandium. Vrai si elle l'a recu.</summary>
    public static bool SendOpenRequest(IntPtr targetWindow, IntPtr senderWindow, string path)
    {
        IntPtr mem = Marshal.StringToHGlobalUni(path);
        try
        {
            var cds = new COPYDATASTRUCT { dwData = OpenMagic, cbData = (uint)((path.Length + 1) * 2), lpData = mem };
            IntPtr ok = SendMessageTimeout(targetWindow, WM_COPYDATA, senderWindow, ref cds, SMTO_ABORTIFHUNG, 4000, out UIntPtr result);
            return ok != IntPtr.Zero && result != UIntPtr.Zero;
        }
        finally { Marshal.FreeHGlobal(mem); }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool SetPropW(IntPtr hWnd, string name, IntPtr data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetPropW(IntPtr hWnd, string name);
    private const string ReadyProp = "Scandium.Ready";

    /// <summary>Marque cette fenêtre comme prête à recevoir des fichiers venant d'autres lancements (Explorateur).</summary>
    public static void MarkReadyForFiles(IntPtr hwnd) { try { SetPropW(hwnd, ReadyProp, (IntPtr)1); } catch (Exception) { } }

    private delegate bool EnumProc(IntPtr hWnd, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc cb, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr hWnd, uint cmd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassNameW(IntPtr hWnd, System.Text.StringBuilder sb, int max);

    /// <summary>Fenêtre principale d'une AUTRE instance de Scandium déjà ouverte (zéro si aucune).</summary>
    public static IntPtr FindOtherWindow()
    {
        IntPtr found = IntPtr.Zero;
        try
        {
            using Process me = Process.GetCurrentProcess();
            var ids = new HashSet<uint>();
            foreach (Process p in Process.GetProcessesByName(me.ProcessName))
            {
                try { if (p.Id != me.Id) ids.Add((uint)p.Id); } finally { p.Dispose(); }
            }
            if (ids.Count == 0) return IntPtr.Zero;
            EnumWindows((h, _) =>
            {
                GetWindowThreadProcessId(h, out uint pid);
                if (!ids.Contains(pid) || !IsWindowVisible(h) || GetWindow(h, 4 /* GW_OWNER */) != IntPtr.Zero || GetPropW(h, ReadyProp) == IntPtr.Zero) return true;
                var sb = new System.Text.StringBuilder(256);
                GetClassNameW(h, sb, 256);
                if (!sb.ToString().Contains("WinUIDesktopWin32WindowClass", StringComparison.Ordinal)) return true;     // fenêtre WinUI 3 (pas une boîte de dialogue ni un fantôme)
                found = h;
                return false;
            }, IntPtr.Zero);
        }
        catch (Exception) { }
        return found;
    }

    /// <summary>Met la fenetre au premier plan (ouverte, reduite ou derriere les autres).</summary>
    public static void BringToFront(IntPtr hwnd)
    {
        try
        {
            if (IsIconic(hwnd)) ShowWindow(hwnd, 9 /* SW_RESTORE */);
            SetForegroundWindow(hwnd);
        }
        catch (Exception) { }
    }

    // ---- reception ---------------------------------------------------------------------
    private delegate IntPtr SubclassProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam, UIntPtr id, UIntPtr data);
    [DllImport("comctl32.dll")] private static extern bool SetWindowSubclass(IntPtr hWnd, SubclassProc proc, UIntPtr id, UIntPtr data);
    [DllImport("comctl32.dll")] private static extern bool RemoveWindowSubclass(IntPtr hWnd, SubclassProc proc, UIntPtr id);
    [DllImport("comctl32.dll")] private static extern IntPtr DefSubclassProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    /// <summary>Taille minimale de la fenetre (pixels ecran) : la barre d'outils ne doit pas etre rognee.</summary>
    public static int MinWidthPx, MinHeightPx;

    private static SubclassProc? _proc;           // garde en vie : le delegue ne doit jamais etre collecte
    private static Action<string>? _onOpen;
    private static IntPtr _hwnd;

    /// <summary>Ecoute les demandes "ouvrir ce fichier" venant d'une autre fenetre Scandium.</summary>
    public static void Listen(IntPtr hwnd, Action<string> onOpen)
    {
        _hwnd = hwnd; _onOpen = onOpen;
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
                catch (Exception) { }
                return r;
            }
            if (msg == WM_COPYDATA && lParam != IntPtr.Zero)
            {
                try
                {
                    var cds = Marshal.PtrToStructure<COPYDATASTRUCT>(lParam);
                    if (cds.dwData == OpenMagic && cds.lpData != IntPtr.Zero && cds.cbData >= 2 && cds.cbData < 65536)
                    {
                        string path = Marshal.PtrToStringUni(cds.lpData, (int)(cds.cbData / 2)).TrimEnd('\0');
                        _onOpen?.Invoke(path);             // l'appelant remet le travail sur le fil de l'interface
                        return (IntPtr)1;
                    }
                }
                catch (Exception) { }
            }
            return DefSubclassProc(h, msg, wParam, lParam);
        };
        SetWindowSubclass(hwnd, _proc, (UIntPtr)1, UIntPtr.Zero);
    }

    public static void StopListening()
    {
        try { if (_proc != null && _hwnd != IntPtr.Zero) RemoveWindowSubclass(_hwnd, _proc, (UIntPtr)1); } catch (Exception) { }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowExW(uint exStyle, string cls, string? name, uint style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr inst, IntPtr param);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr hWnd);

    private const int TabStripHeightDip = 44;
    // ---- image de l'onglet qui suit le curseur pendant le glisser (comme l'Explorateur de Windows 11) ----
    [StructLayout(LayoutKind.Sequential)] private struct SIZE { public int cx, cy; }
    [StructLayout(LayoutKind.Sequential)] private struct BLENDFUNCTION { public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat; }
    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER
    {
        public uint biSize; public int biWidth, biHeight; public ushort biPlanes, biBitCount; public uint biCompression, biSizeImage;
        public int biXPelsPerMeter, biYPelsPerMeter; public uint biClrUsed, biClrImportant;
    }
    [DllImport("gdi32.dll")] private static extern IntPtr CreateDIBSection(IntPtr hdc, ref BITMAPINFOHEADER bmi, uint usage, out IntPtr bits, IntPtr section, uint offset);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr hdc);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr hdc, IntPtr obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr hdc);
    [DllImport("user32.dll")] private static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, ref POINT pptDst, ref SIZE psize,
                                                                           IntPtr hdcSrc, ref POINT pptSrc, uint crKey, ref BLENDFUNCTION pblend, uint flags);

    private static int _ghostW, _ghostH;
    private static bool _ghostCentered;

    /// <summary>
    /// Affiche une image (BGRA pre-multiplie, par exemple l'onglet lui-meme) centree sur le curseur, comme l'Explorateur de Windows 11.
    /// Faux si la fenetre n'a pas pu etre creee.
    /// </summary>
    public static bool ShowBitmapGhost(byte[] bgra, int w, int h)
    {
        HideTabGhost();
        IntPtr dc = IntPtr.Zero, dib = IntPtr.Zero, old = IntPtr.Zero;
        try
        {
            if (w <= 0 || h <= 0 || bgra.Length < w * h * 4) return false;
            IntPtr g = CreateWindowExW(0x08000000 | 0x80000 | 0x80 | 0x8 | 0x20, "Static", null, 0x80000000, 0, 0, w, h,
                                       IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
            if (g == IntPtr.Zero) return false;
            var bi = new BITMAPINFOHEADER { biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(), biWidth = w, biHeight = -h, biPlanes = 1, biBitCount = 32 };
            dc = CreateCompatibleDC(IntPtr.Zero);
            dib = CreateDIBSection(dc, ref bi, 0, out IntPtr bits, IntPtr.Zero, 0);
            if (dib == IntPtr.Zero || bits == IntPtr.Zero) { DestroyWindow(g); return false; }
            Marshal.Copy(bgra, 0, bits, w * h * 4);
            old = SelectObject(dc, dib);
            GetCursorPos(out POINT cur);
            var dst = new POINT { X = cur.X - w / 2, Y = cur.Y - h / 2 };
            var size = new SIZE { cx = w, cy = h };
            var src = new POINT();
            var blend = new BLENDFUNCTION { BlendOp = 0, BlendFlags = 0, SourceConstantAlpha = 255, AlphaFormat = 1 /* AC_SRC_ALPHA */ };
            if (!UpdateLayeredWindow(g, IntPtr.Zero, ref dst, ref size, dc, ref src, 0, ref blend, 2 /* ULW_ALPHA */)) { DestroyWindow(g); return false; }
            SetWindowPos(g, (IntPtr)(-1), 0, 0, 0, 0, 0x0010 | 0x0040 | 0x0001 | 0x0002);     // NOACTIVATE | SHOWWINDOW | NOSIZE | NOMOVE
            _ghost = g; _ghostW = w; _ghostH = h; _ghostCentered = true;
            return true;
        }
        catch (Exception) { HideTabGhost(); return false; }
        finally
        {
            if (dc != IntPtr.Zero) { if (old != IntPtr.Zero) SelectObject(dc, old); DeleteDC(dc); }
            if (dib != IntPtr.Zero) DeleteObject(dib);
        }
    }

    private static IntPtr _ghost;

    public static bool GhostVisible => _ghost != IntPtr.Zero;

    public static void MoveTabGhost()
    {
        if (_ghost == IntPtr.Zero || !GetCursorPos(out POINT p)) return;
        // NOACTIVATE | SHOWWINDOW | NOSIZE ; decale pour ne jamais se trouver sous le curseur
        int x = _ghostCentered ? p.X - _ghostW / 2 : p.X, y = _ghostCentered ? p.Y - _ghostH / 2 : p.Y;
        SetWindowPos(_ghost, (IntPtr)(-1), x, y, 0, 0, 0x0010 | 0x0040 | 0x0001);
    }

    public static void HideTabGhost()
    {
        try
        {
            if (_ghost != IntPtr.Zero) DestroyWindow(_ghost);
        }
        catch (Exception) { }
        _ghost = IntPtr.Zero; _ghostCentered = false;
    }

    /// <summary>Hauteur (en pixels ecran) de la zone "barre de titre / onglets" d'une fenetre.</summary>
    public static bool IsOnTabStrip(IntPtr window)
    {
        try
        {
            if (!GetCursorPos(out POINT p) || !GetWindowRect(window, out RECT r)) return false;
            double scale = GetDpiForWindow(window) / 96.0;
            return p.Y >= r.Top && p.Y <= r.Top + (int)(TabStripHeightDip * scale) && p.X >= r.Left && p.X <= r.Right;
        }
        catch (Exception) { return false; }
    }
}
