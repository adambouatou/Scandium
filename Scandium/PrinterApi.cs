// =============================================================================
//  PrinterApi.cs  -  acces Win32 aux imprimantes (winspool.drv / gdi32.dll)
//  - liste des imprimantes et imprimante par defaut
//  - DEVMODE (orientation, couleur, recto-verso) : un tableau d'octets par imprimante
//  - boite "Preferences" du PILOTE (DocumentProperties)
//  - creation du contexte d'impression GDI (CreateDC)
//  Le DEVMODE est manipule par decalages d'octets (structure x64 documentee).
// =============================================================================
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

namespace Scandium;

internal sealed record PrinterInfo(string Name, string? Port, uint Attributes = 0)
{
    public bool IsNetwork => (Attributes & 0x10) != 0;       // PRINTER_ATTRIBUTE_NETWORK
    public bool WorkOffline => (Attributes & 0x400) != 0;    // PRINTER_ATTRIBUTE_WORK_OFFLINE
}

/// <summary>Un bac / une source de papier (DMBIN_* ou numero propre au pilote).</summary>
internal sealed record BinInfo(short Id, string Name);

/// <summary>Un type de papier (DMMEDIA_* ou propre au pilote : ordinaire, photo, transparent...).</summary>
internal sealed record MediaInfo(int Id, string Name);

/// <summary>Une resolution proposee par le pilote, en points par pouce.</summary>
internal sealed record ResolutionInfo(int X, int Y)
{
    public string Label => X == Y ? L.F($"{X} ppp") : L.F($"{X} × {Y} ppp");
}

/// <summary>Etat de l'imprimante vu par le spouleur Windows (GetPrinter niveau 2).</summary>
internal sealed record PrinterState(uint Status, uint Jobs, string? Location, string? Comment, string? Driver, string? Port, bool Network, bool Offline)
{
    public static readonly PrinterState Unknown = new(0, 0, null, null, null, null, false, false);
}

/// <summary>Un format de papier propose par le pilote (identifiant DMPAPER_* + nom affichable).</summary>
internal sealed record PaperInfo(short Id, string Name);

/// <summary>Ce que l'imprimante sait faire (pour griser les options inutiles).</summary>
internal sealed record PrinterCaps(
    bool Color, bool Duplex,
    bool CanOrient = true,                                   // le pilote sait imprimer en paysage
    int MaxCopies = 999, bool Collate = false,               // copies gerees par le pilote (nous, nous les faisons nous-memes)
    IReadOnlyList<BinInfo>? Bins = null,                     // bacs / sources
    IReadOnlyList<MediaInfo>? MediaTypes = null,             // types de papier
    IReadOnlyList<ResolutionInfo>? Resolutions = null,       // resolutions / qualite
    bool Staple = false, uint Fields = 0xFFFFFFFF)           // Fields = DEVMODE.dmFields geres par le pilote
{
    public IReadOnlyList<BinInfo> BinList => Bins ?? Array.Empty<BinInfo>();
    public IReadOnlyList<MediaInfo> MediaList => MediaTypes ?? Array.Empty<MediaInfo>();
    public IReadOnlyList<ResolutionInfo> ResolutionList => Resolutions ?? Array.Empty<ResolutionInfo>();
    public bool Supports(uint dmField) => (Fields & dmField) != 0;
}

/// <summary>Geometrie de la feuille en pixels de l'imprimante.</summary>
internal sealed record PrinterGeometry(int PhysW, int PhysH, int OffX, int OffY, int AreaW, int AreaH, int DpiX, int DpiY)
{
    /// <summary>A4 a 600 dpi, sans marges : valeur de secours si l'imprimante ne repond pas.</summary>
    public static PrinterGeometry Fallback(bool landscape) => landscape
        ? new PrinterGeometry(7016, 4960, 0, 0, 7016, 4960, 600, 600)
        : new PrinterGeometry(4960, 7016, 0, 0, 4960, 7016, 600, 600);
}

internal static class PrinterApi
{
    // --- constantes -----------------------------------------------------------
    private const uint PRINTER_ENUM_LOCAL = 0x2;
    private const uint PRINTER_ENUM_CONNECTIONS = 0x4;
    private const int DM_OUT_BUFFER = 2, DM_PROMPT = 4, DM_IN_BUFFER = 8;
    private const int IDOK = 1;
    // Valeurs de wingdi.h (ATTENTION : une erreur ici fait ecrire le pilote dans un tampon trop petit = plantage 0xC0000374)
    private const ushort DC_FIELDS = 1, DC_PAPERS = 2, DC_BINS = 6, DC_DUPLEX = 7, DC_BINNAMES = 12, DC_ENUMRESOLUTIONS = 13,
                         DC_PAPERNAMES = 16, DC_ORIENTATION = 17, DC_COPIES = 18, DC_COLLATE = 22, DC_STAPLE = 30,
                         DC_COLORDEVICE = 32, DC_MEDIATYPENAMES = 34, DC_MEDIATYPES = 35;
    private const int Slack = 4096;      // marge de securite ajoutee a chaque tampon recu par le pilote
    private const int PHYSICALWIDTH = 110, PHYSICALHEIGHT = 111, PHYSICALOFFSETX = 112, PHYSICALOFFSETY = 113;

    // Decalages dans DEVMODEW (identiques en x86 et x64 jusqu'a dmCollate)
    private const int OFF_SIZE = 68, OFF_FIELDS = 72, OFF_ORIENTATION = 76, OFF_PAPERSIZE = 78, OFF_COPIES = 86,
                      OFF_COLOR = 92, OFF_DUPLEX = 94, OFF_COLLATE = 100, MIN_SIZE = 102;
    private const int OFF_SOURCE = 88, OFF_QUALITY = 90, OFF_YRES = 96, OFF_MEDIATYPE = 196, MIN_MEDIA = 200;
    public const uint DM_DEFAULTSOURCE = 0x200, DM_PRINTQUALITY = 0x400, DM_YRESOLUTION = 0x2000, DM_MEDIATYPE = 0x1000000;
    private const uint DM_ORIENTATION = 0x1, DM_PAPERSIZE = 0x2, DM_PAPERLENGTH = 0x4, DM_PAPERWIDTH = 0x8, DM_FORMNAME = 0x10000, DM_COPIES = 0x100, DM_COLOR = 0x800, DM_DUPLEX = 0x1000, DM_COLLATE = 0x8000;

    [StructLayout(LayoutKind.Sequential)]
    private struct PRINTER_INFO_4 { public IntPtr pPrinterName; public IntPtr pServerName; public uint Attributes; }

    [StructLayout(LayoutKind.Sequential)]
    private struct PRINTER_INFO_5
    {
        public IntPtr pPrinterName; public IntPtr pPortName; public uint Attributes;
        public uint DeviceNotSelectedTimeout; public uint TransmissionRetryTimeout;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PRINTER_INFO_2
    {
        public IntPtr pServerName, pPrinterName, pShareName, pPortName, pDriverName, pComment, pLocation, pDevMode,
                      pSepFile, pPrintProcessor, pDatatype, pParameters, pSecurityDescriptor;
        public uint Attributes, Priority, DefaultPriority, StartTime, UntilTime, Status, cJobs, AveragePPM;
    }

    [DllImport("winspool.drv", EntryPoint = "GetPrinterW", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool GetPrinter(IntPtr handle, uint level, IntPtr buffer, uint size, out uint needed);

    [DllImport("winspool.drv", EntryPoint = "EnumPrintersW", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool EnumPrinters(uint flags, string? name, uint level, IntPtr buffer, uint size, out uint needed, out uint returned);

    [DllImport("winspool.drv", EntryPoint = "GetDefaultPrinterW", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool GetDefaultPrinter(StringBuilder? buffer, ref uint size);

    [DllImport("winspool.drv", EntryPoint = "OpenPrinterW", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool OpenPrinter(string name, out IntPtr handle, IntPtr defaults);

    [DllImport("winspool.drv", SetLastError = true)]
    private static extern bool ClosePrinter(IntPtr handle);

    [DllImport("winspool.drv", EntryPoint = "DocumentPropertiesW", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern int DocumentProperties(IntPtr hwnd, IntPtr printer, string deviceName, byte[]? output, byte[]? input, int mode);

    [DllImport("winspool.drv", EntryPoint = "DeviceCapabilitiesW", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern int DeviceCapabilities(string device, string? port, ushort capability, IntPtr output, IntPtr devMode);

    [DllImport("gdi32.dll", EntryPoint = "CreateDCW", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateDC(string? driver, string device, string? port, byte[]? devMode);

    // -------------------------------------------------------------------------
    //  Liste des imprimantes
    // -------------------------------------------------------------------------
    public static List<PrinterInfo> ListPrinters()
    {
        List<PrinterInfo> list = Enumerate(5);
        if (list.Count == 0) list = Enumerate(4);
        list.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
        return list;
    }

    private static List<PrinterInfo> Enumerate(uint level)
    {
        var result = new List<PrinterInfo>();
        const uint flags = PRINTER_ENUM_LOCAL | PRINTER_ENUM_CONNECTIONS;
        uint needed = 0;
        EnumPrinters(flags, null, level, IntPtr.Zero, 0, out needed, out _);
        if (needed == 0) return result;

        for (int attempt = 0; attempt < 3; attempt++)
        {
            IntPtr buffer = Marshal.AllocHGlobal((int)needed);
            try
            {
                if (EnumPrinters(flags, null, level, buffer, needed, out uint need2, out uint count))
                {
                    int size = level == 5 ? Marshal.SizeOf<PRINTER_INFO_5>() : Marshal.SizeOf<PRINTER_INFO_4>();
                    for (int i = 0; i < count; i++)
                    {
                        IntPtr item = IntPtr.Add(buffer, i * size);
                        IntPtr pName, pPort = IntPtr.Zero; uint attrs;
                        if (level == 5)
                        {
                            var info = Marshal.PtrToStructure<PRINTER_INFO_5>(item);
                            pName = info.pPrinterName; pPort = info.pPortName; attrs = info.Attributes;
                        }
                        else { var i4 = Marshal.PtrToStructure<PRINTER_INFO_4>(item); pName = i4.pPrinterName; attrs = i4.Attributes; }

                        string? name = pName == IntPtr.Zero ? null : Marshal.PtrToStringUni(pName);
                        if (string.IsNullOrEmpty(name)) continue;
                        string? port = pPort == IntPtr.Zero ? null : Marshal.PtrToStringUni(pPort);
                        result.Add(new PrinterInfo(name, string.IsNullOrEmpty(port) ? null : port, attrs));
                    }
                    return result;
                }
                needed = need2 > needed ? need2 : needed + 1024;   // la liste a change : on recommence
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }
        return result;
    }

    [DllImport("kernel32.dll")] private static extern IntPtr GlobalLock(IntPtr h);
    [DllImport("kernel32.dll")] private static extern bool GlobalUnlock(IntPtr h);
    [DllImport("kernel32.dll")] private static extern UIntPtr GlobalSize(IntPtr h);

    /// <summary>
    /// Imprimante par defaut ET ses reglages tels que les donne l'ancienne boite Windows (PrintDlg, PD_RETURNDEFAULT, sans l'afficher).
    /// C'est la reference de Windows : meme imprimante et memes reglages que la boite classique.
    /// </summary>
    public static (string Name, byte[]? DevMode)? GetClassicDefault()
    {
        try
        {
            const uint PD_RETURNDEFAULT = 0x400;
            var pd = new Win32.PRINTDLG { Flags = PD_RETURNDEFAULT };
            pd.lStructSize = (uint)Marshal.SizeOf<Win32.PRINTDLG>();
            if (!Win32.PrintDlg(ref pd)) return null;
            try
            {
                string? name = null;
                byte[]? dm = null;
                if (pd.hDevNames != IntPtr.Zero)
                {
                    IntPtr p = GlobalLock(pd.hDevNames);
                    if (p != IntPtr.Zero)
                    {
                        try { name = Marshal.PtrToStringUni(IntPtr.Add(p, (ushort)Marshal.ReadInt16(p, 2) * 2)); }   // wDeviceOffset (en caracteres)
                        finally { GlobalUnlock(pd.hDevNames); }
                    }
                }
                if (pd.hDevMode != IntPtr.Zero)
                {
                    IntPtr p = GlobalLock(pd.hDevMode);
                    if (p != IntPtr.Zero)
                    {
                        try
                        {
                            int size = (int)Math.Min((ulong)GlobalSize(pd.hDevMode), 1 << 20);
                            if (size >= 72) { dm = new byte[size]; Marshal.Copy(p, dm, 0, size); }
                        }
                        finally { GlobalUnlock(pd.hDevMode); }
                    }
                }
                return string.IsNullOrEmpty(name) ? null : (name!, dm);
            }
            finally
            {
                if (pd.hDevMode != IntPtr.Zero) Win32.GlobalFree(pd.hDevMode);
                if (pd.hDevNames != IntPtr.Zero) Win32.GlobalFree(pd.hDevNames);
            }
        }
        catch (Exception) { return null; }
    }

    public static string? DefaultPrinterName()
    {
        uint size = 0;
        GetDefaultPrinter(null, ref size);
        if (size == 0) return null;
        var sb = new StringBuilder((int)size);
        return GetDefaultPrinter(sb, ref size) ? sb.ToString() : null;
    }

    // -------------------------------------------------------------------------
    //  Capacites
    // -------------------------------------------------------------------------
    public static PrinterCaps GetCaps(PrinterInfo p)
    {
        try
        {
            int color = DeviceCapabilities(p.Name, p.Port, DC_COLORDEVICE, IntPtr.Zero, IntPtr.Zero);
            int duplex = DeviceCapabilities(p.Name, p.Port, DC_DUPLEX, IntPtr.Zero, IntPtr.Zero);
            int orient = DeviceCapabilities(p.Name, p.Port, DC_ORIENTATION, IntPtr.Zero, IntPtr.Zero);
            int copies = DeviceCapabilities(p.Name, p.Port, DC_COPIES, IntPtr.Zero, IntPtr.Zero);
            int collate = DeviceCapabilities(p.Name, p.Port, DC_COLLATE, IntPtr.Zero, IntPtr.Zero);
            int staple = DeviceCapabilities(p.Name, p.Port, DC_STAPLE, IntPtr.Zero, IntPtr.Zero);
            int fields = DeviceCapabilities(p.Name, p.Port, DC_FIELDS, IntPtr.Zero, IntPtr.Zero);
            // -1 = information indisponible : on ne bloque pas (couleur, orientation), mais on ne promet pas le recto-verso.
            return new PrinterCaps(color != 0, duplex == 1,
                CanOrient: orient != 0,
                MaxCopies: copies > 0 ? copies : 999, Collate: collate == 1,
                Bins: GetBins(p), MediaTypes: GetMediaTypes(p), Resolutions: GetResolutions(p),
                Staple: staple == 1, Fields: fields > 0 ? (uint)fields : 0xFFFFFFFF);
        }
        catch (Exception) { return new PrinterCaps(true, false); }
    }

    /// <summary>Tampon zero, avec une grande marge : meme un pilote qui ecrit trop ne corrompt pas le tas.</summary>
    private static IntPtr Alloc(int bytes)
    {
        int size = bytes + Slack;
        IntPtr p = Marshal.AllocHGlobal(size);
        unsafe { new Span<byte>((void*)p, size).Clear(); }
        return p;
    }

    private static string ReadName(IntPtr names, int index, int chars)
    {
        string name = Marshal.PtrToStringUni(IntPtr.Add(names, index * chars * 2), chars) ?? "";
        int z = name.IndexOf('\0');
        return (z >= 0 ? name.Substring(0, z) : name).Trim();
    }

    /// <summary>Bacs d'alimentation (liste vide si le pilote n'en declare pas).</summary>
    public static List<BinInfo> GetBins(PrinterInfo p)
    {
        var list = new List<BinInfo>();
        try
        {
            int n = DeviceCapabilities(p.Name, p.Port, DC_BINS, IntPtr.Zero, IntPtr.Zero);
            if (n <= 0 || n > 200) return list;
            IntPtr ids = Alloc(n * 8), names = Alloc(n * 128);
            try
            {
                int n1 = DeviceCapabilities(p.Name, p.Port, DC_BINS, ids, IntPtr.Zero);
                int n2 = DeviceCapabilities(p.Name, p.Port, DC_BINNAMES, names, IntPtr.Zero);
                var seen = new HashSet<short>();
                for (int i = 0; i < Math.Min(Math.Min(n1, n2), n); i++)
                {
                    short id = Marshal.ReadInt16(ids, i * 2);
                    string name = ReadName(names, i, 24);
                    if (name.Length > 0 && seen.Add(id)) list.Add(new BinInfo(id, name));
                }
            }
            finally { Marshal.FreeHGlobal(ids); Marshal.FreeHGlobal(names); }
        }
        catch (Exception) { list.Clear(); }
        return list;
    }

    /// <summary>Types de papier (ordinaire, photo, transparent...).</summary>
    public static List<MediaInfo> GetMediaTypes(PrinterInfo p)
    {
        var list = new List<MediaInfo>();
        try
        {
            int n = DeviceCapabilities(p.Name, p.Port, DC_MEDIATYPES, IntPtr.Zero, IntPtr.Zero);
            if (n <= 0 || n > 200) return list;
            IntPtr ids = Alloc(n * 8), names = Alloc(n * 256);
            try
            {
                int n1 = DeviceCapabilities(p.Name, p.Port, DC_MEDIATYPES, ids, IntPtr.Zero);
                int n2 = DeviceCapabilities(p.Name, p.Port, DC_MEDIATYPENAMES, names, IntPtr.Zero);
                var seen = new HashSet<int>();
                for (int i = 0; i < Math.Min(Math.Min(n1, n2), n); i++)
                {
                    int id = Marshal.ReadInt32(ids, i * 4);
                    string name = ReadName(names, i, 64);
                    if (name.Length > 0 && seen.Add(id)) list.Add(new MediaInfo(id, name));
                }
            }
            finally { Marshal.FreeHGlobal(ids); Marshal.FreeHGlobal(names); }
        }
        catch (Exception) { list.Clear(); }
        return list;
    }

    /// <summary>Resolutions proposees (qualite d'impression), de la plus basse a la plus haute.</summary>
    public static List<ResolutionInfo> GetResolutions(PrinterInfo p)
    {
        var list = new List<ResolutionInfo>();
        try
        {
            int n = DeviceCapabilities(p.Name, p.Port, DC_ENUMRESOLUTIONS, IntPtr.Zero, IntPtr.Zero);
            if (n <= 0 || n > 100) return list;
            IntPtr buf = Alloc(n * 16);
            try
            {
                int got = DeviceCapabilities(p.Name, p.Port, DC_ENUMRESOLUTIONS, buf, IntPtr.Zero);
                for (int i = 0; i < Math.Min(got, n); i++)
                {
                    int x = Marshal.ReadInt32(buf, i * 8), y = Marshal.ReadInt32(buf, i * 8 + 4);
                    if (x > 0 && y > 0 && x <= 32767 && !list.Exists(r => r.X == x && r.Y == y)) list.Add(new ResolutionInfo(x, y));
                }
                list.Sort((a, b) => (a.X * a.Y).CompareTo(b.X * b.Y));
            }
            finally { Marshal.FreeHGlobal(buf); }
        }
        catch (Exception) { list.Clear(); }
        return list;
    }

    /// <summary>Etat de l'imprimante selon le spouleur Windows : pret, hors ligne, bourrage, documents en attente, emplacement...</summary>
    public static PrinterState GetState(string printer)
    {
        if (!OpenPrinter(printer, out IntPtr h, IntPtr.Zero)) return PrinterState.Unknown;
        try
        {
            GetPrinter(h, 2, IntPtr.Zero, 0, out uint needed);
            if (needed == 0 || needed > 1 << 20) return PrinterState.Unknown;
            IntPtr buf = Marshal.AllocHGlobal((int)needed);
            try
            {
                if (!GetPrinter(h, 2, buf, needed, out _)) return PrinterState.Unknown;
                var i2 = Marshal.PtrToStructure<PRINTER_INFO_2>(buf);
                string? S(IntPtr q) => q == IntPtr.Zero ? null : Marshal.PtrToStringUni(q);
                string? loc = S(i2.pLocation), com = S(i2.pComment);
                return new PrinterState(i2.Status, i2.cJobs,
                    string.IsNullOrWhiteSpace(loc) ? null : loc, string.IsNullOrWhiteSpace(com) ? null : com,
                    S(i2.pDriverName), S(i2.pPortName), (i2.Attributes & 0x10) != 0, (i2.Attributes & 0x400) != 0);
            }
            finally { Marshal.FreeHGlobal(buf); }
        }
        catch (Exception) { return PrinterState.Unknown; }
        finally { ClosePrinter(h); }
    }

    /// <summary>Texte lisible de l'etat (PRINTER_STATUS_*). Vide si tout va bien. warning : probleme qui empechera sans doute d'imprimer.</summary>
    public static string DescribeState(PrinterState st, out bool warning)
    {
        var parts = new List<string>();
        bool warn = false;
        void Add(uint flag, string text, bool isProblem) { if ((st.Status & flag) != 0) { parts.Add(text); warn |= isProblem; } }
        if (st.Offline) { parts.Add(L.T("Hors ligne")); warn = true; }
        Add(0x80, L.T("Hors ligne"), true);
        Add(0x1, L.T("En pause"), true);
        Add(0x2, L.T("Erreur"), true);
        Add(0x8, L.T("Bourrage papier"), true);
        Add(0x10, L.T("Plus de papier"), true);
        Add(0x40, L.T("Problème de papier"), true);
        Add(0x1000, L.T("Non disponible"), true);
        Add(0x400000, L.T("Capot ouvert"), true);
        Add(0x40000, L.T("Plus de toner / d'encre"), true);
        Add(0x100000, L.T("Intervention requise"), true);
        Add(0x800, L.T("Bac de sortie plein"), true);
        Add(0x20000, L.T("Niveau de toner / d'encre bas"), false);
        Add(0x400, L.T("Impression en cours"), false);
        Add(0x10000, L.T("Préchauffage"), false);
        Add(0x1000000, L.T("Économie d'énergie"), false);
        var uniq = new List<string>(); foreach (string t in parts) if (!uniq.Contains(t)) uniq.Add(t);
        warning = warn;
        return string.Join(" · ", uniq);
    }

    /// <summary>Les formats de papier du pilote (liste vide si l'imprimante ne les donne pas).</summary>
    public static List<PaperInfo> GetPapers(PrinterInfo p)
    {
        var list = new List<PaperInfo>();
        try
        {
            int n = DeviceCapabilities(p.Name, p.Port, DC_PAPERS, IntPtr.Zero, IntPtr.Zero);
            if (n <= 0 || n > 500) return list;
            IntPtr ids = Alloc(n * 8);
            IntPtr names = Alloc(n * 256);
            try
            {
                int n1 = DeviceCapabilities(p.Name, p.Port, DC_PAPERS, ids, IntPtr.Zero);
                int n2 = DeviceCapabilities(p.Name, p.Port, DC_PAPERNAMES, names, IntPtr.Zero);
                int count = Math.Min(Math.Min(n1, n2), n);
                var seen = new HashSet<short>();
                for (int i = 0; i < count; i++)
                {
                    short id = Marshal.ReadInt16(ids, i * 2);
                    string name = Marshal.PtrToStringUni(IntPtr.Add(names, i * 128), 64) ?? "";
                    int z = name.IndexOf('\0');
                    if (z >= 0) name = name.Substring(0, z);
                    name = name.Trim();
                    if (name.Length == 0 || !seen.Add(id)) continue;
                    list.Add(new PaperInfo(id, name));
                }
            }
            finally { Marshal.FreeHGlobal(ids); Marshal.FreeHGlobal(names); }
        }
        catch (Exception) { list.Clear(); }
        return list;
    }

    // -------------------------------------------------------------------------
    //  DEVMODE
    // -------------------------------------------------------------------------
    /// <summary>Parametres par defaut du pilote pour cette imprimante (null si indisponible).</summary>
    public static byte[]? GetDefaultDevMode(string printer)
    {
        if (!OpenPrinter(printer, out IntPtr h, IntPtr.Zero)) return null;
        try
        {
            int size = DocumentProperties(IntPtr.Zero, h, printer, null, null, 0);
            if (size <= 0) return null;
            var buf = new byte[size];
            return DocumentProperties(IntPtr.Zero, h, printer, buf, null, DM_OUT_BUFFER) == IDOK ? buf : null;
        }
        finally { ClosePrinter(h); }
    }

    /// <summary>Fait verifier / corriger les parametres par le pilote. Renvoie l'original en cas d'echec.</summary>
    public static byte[] Validate(string printer, byte[] devMode)
    {
        if (!OpenPrinter(printer, out IntPtr h, IntPtr.Zero)) return devMode;
        try
        {
            var output = new byte[Math.Max(devMode.Length, DocumentProperties(IntPtr.Zero, h, printer, null, null, 0))];
            return DocumentProperties(IntPtr.Zero, h, printer, output, devMode, DM_IN_BUFFER | DM_OUT_BUFFER) == IDOK ? output : devMode;
        }
        finally { ClosePrinter(h); }
    }

    /// <summary>
    /// Boite "Preferences" du pilote (papier, qualite, bac...). Bloquante.
    /// Renvoie les nouveaux parametres, ou null si l'utilisateur annule.
    /// </summary>
    public static byte[]? ShowProperties(IntPtr owner, string printer, byte[] devMode)
    {
        if (!OpenPrinter(printer, out IntPtr h, IntPtr.Zero)) return null;
        try
        {
            var output = new byte[Math.Max(devMode.Length, DocumentProperties(IntPtr.Zero, h, printer, null, null, 0))];
            int rc = DocumentProperties(owner, h, printer, output, devMode, DM_IN_BUFFER | DM_OUT_BUFFER | DM_PROMPT);
            return rc == IDOK ? output : null;
        }
        finally { ClosePrinter(h); }
    }

    private static bool Usable(byte[] dm) =>
        dm.Length >= MIN_SIZE + 2 && BinaryPrimitives.ReadUInt16LittleEndian(dm.AsSpan(OFF_SIZE)) >= MIN_SIZE;

    private static void SetField(byte[] dm, int offset, uint flag, short value)
    {
        if (!Usable(dm)) return;
        BinaryPrimitives.WriteInt16LittleEndian(dm.AsSpan(offset), value);
        uint fields = BinaryPrimitives.ReadUInt32LittleEndian(dm.AsSpan(OFF_FIELDS));
        BinaryPrimitives.WriteUInt32LittleEndian(dm.AsSpan(OFF_FIELDS), fields | flag);
    }

    private static short? GetField(byte[] dm, int offset, uint flag)
    {
        if (!Usable(dm)) return null;
        uint fields = BinaryPrimitives.ReadUInt32LittleEndian(dm.AsSpan(OFF_FIELDS));
        return (fields & flag) == 0 ? null : BinaryPrimitives.ReadInt16LittleEndian(dm.AsSpan(offset));
    }

    public static void SetLandscape(byte[] dm, bool landscape) => SetField(dm, OFF_ORIENTATION, DM_ORIENTATION, (short)(landscape ? 2 : 1));
    public static bool? GetLandscape(byte[] dm) => GetField(dm, OFF_ORIENTATION, DM_ORIENTATION) is short v ? v == 2 : null;

    /// <summary>Choisit un format de papier (DMPAPER_*) ; efface les indications qui l'annuleraient (nom de formulaire, taille libre).</summary>
    public static void SetPaper(byte[] dm, short paperId)
    {
        if (!Usable(dm)) return;
        SetField(dm, OFF_PAPERSIZE, DM_PAPERSIZE, paperId);
        uint fields = BinaryPrimitives.ReadUInt32LittleEndian(dm.AsSpan(OFF_FIELDS));
        BinaryPrimitives.WriteUInt32LittleEndian(dm.AsSpan(OFF_FIELDS), fields & ~(DM_FORMNAME | DM_PAPERLENGTH | DM_PAPERWIDTH));
    }
    public static short? GetPaper(byte[] dm) => GetField(dm, OFF_PAPERSIZE, DM_PAPERSIZE);

    public static void SetColor(byte[] dm, bool color) => SetField(dm, OFF_COLOR, DM_COLOR, (short)(color ? 2 : 1));
    public static bool? GetColor(byte[] dm) => GetField(dm, OFF_COLOR, DM_COLOR) is short v ? v != 1 : null;

    public static void SetDuplex(byte[] dm, PrintDuplex d) => SetField(dm, OFF_DUPLEX, DM_DUPLEX, (short)(d == PrintDuplex.LongEdge ? 2 : d == PrintDuplex.ShortEdge ? 3 : 1));
    public static PrintDuplex? GetDuplex(byte[] dm) => GetField(dm, OFF_DUPLEX, DM_DUPLEX) is short v
        ? (v == 2 ? PrintDuplex.LongEdge : v == 3 ? PrintDuplex.ShortEdge : PrintDuplex.None) : null;

    private static bool UsableMedia(byte[] dm) => Usable(dm) && dm.Length >= MIN_MEDIA + 4 && BinaryPrimitives.ReadUInt16LittleEndian(dm.AsSpan(OFF_SIZE)) >= MIN_MEDIA + 4;
    private static void AddFields(byte[] dm, uint flags) =>
        BinaryPrimitives.WriteUInt32LittleEndian(dm.AsSpan(OFF_FIELDS), BinaryPrimitives.ReadUInt32LittleEndian(dm.AsSpan(OFF_FIELDS)) | flags);

    public static void SetBin(byte[] dm, short bin) => SetField(dm, OFF_SOURCE, DM_DEFAULTSOURCE, bin);
    public static short? GetBin(byte[] dm) => GetField(dm, OFF_SOURCE, DM_DEFAULTSOURCE);

    public static void SetMediaType(byte[] dm, int type)
    {
        if (!UsableMedia(dm)) return;
        BinaryPrimitives.WriteInt32LittleEndian(dm.AsSpan(OFF_MEDIATYPE), type);
        AddFields(dm, DM_MEDIATYPE);
    }
    public static int? GetMediaType(byte[] dm)
    {
        if (!UsableMedia(dm) || (BinaryPrimitives.ReadUInt32LittleEndian(dm.AsSpan(OFF_FIELDS)) & DM_MEDIATYPE) == 0) return null;
        return BinaryPrimitives.ReadInt32LittleEndian(dm.AsSpan(OFF_MEDIATYPE));
    }

    /// <summary>Resolution en points par pouce (dmPrintQuality = horizontale, dmYResolution = verticale).</summary>
    public static void SetResolution(byte[] dm, int x, int y)
    {
        if (!Usable(dm) || x <= 0 || x > short.MaxValue || y <= 0 || y > short.MaxValue) return;
        BinaryPrimitives.WriteInt16LittleEndian(dm.AsSpan(OFF_QUALITY), (short)x);
        BinaryPrimitives.WriteInt16LittleEndian(dm.AsSpan(OFF_YRES), (short)y);
        AddFields(dm, DM_PRINTQUALITY | DM_YRESOLUTION);
    }
    public static (int X, int Y)? GetResolution(byte[] dm)
    {
        if (!Usable(dm)) return null;
        uint f = BinaryPrimitives.ReadUInt32LittleEndian(dm.AsSpan(OFF_FIELDS));
        if ((f & DM_PRINTQUALITY) == 0 || (f & DM_YRESOLUTION) == 0) return null;
        short x = BinaryPrimitives.ReadInt16LittleEndian(dm.AsSpan(OFF_QUALITY)), y = BinaryPrimitives.ReadInt16LittleEndian(dm.AsSpan(OFF_YRES));
        return x > 0 && y > 0 ? (x, y) : null;
    }

    /// <summary>Les copies sont gerees par l'application (1 exemplaire envoye au pilote, toujours).</summary>
    public static void SetSingleCopy(byte[] dm)
    {
        SetField(dm, OFF_COPIES, DM_COPIES, 1);
        SetField(dm, OFF_COLLATE, DM_COLLATE, 0);
    }

    // -------------------------------------------------------------------------
    //  Contexte d'impression GDI
    // -------------------------------------------------------------------------
    /// <summary>HDC de l'imprimante (a liberer avec DeleteDC). IntPtr.Zero en cas d'echec.</summary>
    public static IntPtr CreatePrinterDc(string printer, byte[]? devMode) => CreateDC("WINSPOOL", printer, null, devMode);

    /// <summary>Taille du papier, marges non imprimables et resolution (null si l'imprimante ne repond pas).</summary>
    public static PrinterGeometry? GetGeometry(string printer, byte[]? devMode)
    {
        IntPtr dc = CreatePrinterDc(printer, devMode);
        if (dc == IntPtr.Zero) return null;
        try { return GeometryOf(dc); }
        finally { Win32.DeleteDC(dc); }
    }

    /// <summary>Geometrie de la feuille d'un contexte d'imprimante deja ouvert (pas de fermeture).</summary>
    public static PrinterGeometry? GeometryOf(IntPtr dc)
    {
        {
            int dpiX = Win32.GetDeviceCaps(dc, Win32.LOGPIXELSX), dpiY = Win32.GetDeviceCaps(dc, Win32.LOGPIXELSY);
            int areaW = Win32.GetDeviceCaps(dc, Win32.HORZRES), areaH = Win32.GetDeviceCaps(dc, Win32.VERTRES);
            int physW = Win32.GetDeviceCaps(dc, PHYSICALWIDTH), physH = Win32.GetDeviceCaps(dc, PHYSICALHEIGHT);
            int offX = Win32.GetDeviceCaps(dc, PHYSICALOFFSETX), offY = Win32.GetDeviceCaps(dc, PHYSICALOFFSETY);
            if (dpiX <= 0 || dpiY <= 0 || areaW <= 0 || areaH <= 0) return null;
            if (physW < areaW) physW = areaW;     // valeurs incoherentes : on se rabat sur la zone imprimable
            if (physH < areaH) physH = areaH;
            if (offX < 0 || offX + areaW > physW) offX = 0;
            if (offY < 0 || offY + areaH > physH) offY = 0;
            return new PrinterGeometry(physW, physH, offX, offY, areaW, areaH, dpiX, dpiY);
        }
    }
}
