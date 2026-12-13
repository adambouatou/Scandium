// =============================================================================
//  PdfPrinter.cs  -  V1
//  Impression GDI (CreateDC / StartDoc / StretchDIBits). La boite Win32 PrintDlg ne sert plus qu'a lire l'imprimante par defaut.
//
//  IMPORTANT : la structure PRINTDLG ci-dessous est la version 64 bits
//  (x64 / ARM64, alignement par defaut). En x86 il faudrait Pack = 1.
//  La V1 cible donc x64 uniquement.
// =============================================================================
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;

namespace Scandium;

// -----------------------------------------------------------------------------
//  Declarations Win32 (comdlg32 / gdi32 / kernel32)
// -----------------------------------------------------------------------------
internal static class Win32
{
    // Drapeaux de PRINTDLG
    public const uint PD_PAGENUMS = 0x00000002;                    // l'utilisateur a choisi une plage
    public const uint PD_NOSELECTION = 0x00000004;                 // pas d'option "Selection"
    public const uint PD_RETURNDC = 0x00000100;                    // renvoyer un HDC d'imprimante
    public const uint PD_USEDEVMODECOPIESANDCOLLATE = 0x00040000;  // copies/assemblage geres par le pilote

    // Indices de GetDeviceCaps
    public const int HORZRES = 8;       // largeur imprimable (pixels peripherique)
    public const int VERTRES = 10;      // hauteur imprimable
    public const int LOGPIXELSX = 88;   // DPI horizontal
    public const int LOGPIXELSY = 90;   // DPI vertical

    public const int COLORONCOLOR = 3;
    public const uint DIB_RGB_COLORS = 0;
    public const uint SRCCOPY = 0x00CC0020;

    [StructLayout(LayoutKind.Sequential)]
    public struct PRINTDLG
    {
        public uint lStructSize;
        public IntPtr hwndOwner;
        public IntPtr hDevMode;
        public IntPtr hDevNames;
        public IntPtr hDC;
        public uint Flags;
        public ushort nFromPage;
        public ushort nToPage;
        public ushort nMinPage;
        public ushort nMaxPage;
        public ushort nCopies;
        public IntPtr hInstance;
        public IntPtr lCustData;
        public IntPtr lpfnPrintHook;
        public IntPtr lpfnSetupHook;
        public IntPtr lpPrintTemplateName;
        public IntPtr lpSetupTemplateName;
        public IntPtr hPrintTemplate;
        public IntPtr hSetupTemplate;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct DOCINFO
    {
        public int cbSize;
        [MarshalAs(UnmanagedType.LPWStr)] public string? lpszDocName;
        [MarshalAs(UnmanagedType.LPWStr)] public string? lpszOutput;
        [MarshalAs(UnmanagedType.LPWStr)] public string? lpszDatatype;
        public int fwType;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct BITMAPINFOHEADER
    {
        public uint biSize;
        public int biWidth;
        public int biHeight;          // NEGATIF = image "top-down" (premiere ligne en haut)
        public ushort biPlanes;
        public ushort biBitCount;
        public uint biCompression;    // 0 = BI_RGB (non compresse)
        public uint biSizeImage;
        public int biXPelsPerMeter;
        public int biYPelsPerMeter;
        public uint biClrUsed;
        public uint biClrImportant;
    }

    [DllImport("comdlg32.dll", EntryPoint = "PrintDlgW", CharSet = CharSet.Unicode)]
    public static extern bool PrintDlg(ref PRINTDLG pd);

    [DllImport("gdi32.dll")] public static extern int GetDeviceCaps(IntPtr hdc, int index);
    [DllImport("gdi32.dll")] public static extern bool DeleteDC(IntPtr hdc);

    [DllImport("gdi32.dll", EntryPoint = "StartDocW", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern int StartDoc(IntPtr hdc, ref DOCINFO di);
    [DllImport("gdi32.dll", SetLastError = true)] public static extern int StartPage(IntPtr hdc);
    [DllImport("gdi32.dll", SetLastError = true)] public static extern int EndPage(IntPtr hdc);
    [DllImport("gdi32.dll")] public static extern int EndDoc(IntPtr hdc);
    [DllImport("gdi32.dll")] public static extern int AbortDoc(IntPtr hdc);
    [DllImport("gdi32.dll")] public static extern int SetStretchBltMode(IntPtr hdc, int mode);

    [DllImport("gdi32.dll")]
    public static extern int StretchDIBits(IntPtr hdc,
        int xDest, int yDest, int destWidth, int destHeight,
        int xSrc, int ySrc, int srcWidth, int srcHeight,
        IntPtr bits, ref BITMAPINFOHEADER bitmapInfo, uint usage, uint rop);

    [DllImport("kernel32.dll")]
    public static extern IntPtr GlobalFree(IntPtr hMem);
}

// -----------------------------------------------------------------------------
//  PrintJob : tout ce que PrintDlg nous remet, et qu'il FAUT liberer ensuite.
// -----------------------------------------------------------------------------
internal sealed class PrintJob : IDisposable
{
    public IntPtr Hdc { get; private set; }       // contexte de peripherique de l'imprimante
    public IntPtr DevMode { get; private set; }   // HGLOBAL : parametres (orientation, papier...)
    public IntPtr DevNames { get; private set; }  // HGLOBAL : nom du pilote / de l'imprimante
    public int FromPage { get; set; }             // 1-based, inclus
    public int ToPage { get; set; }               // 1-based, inclus (boite classique)

    /// <summary>Les feuilles a imprimer, dans l'ordre, copies comprises. Chaque feuille = ses pages (1-based).</summary>
    public IReadOnlyList<int[]> Sheets { get; set; } = Array.Empty<int[]>();
    public PrintFit Fit { get; set; } = PrintFit.Shrink;
    public double ScalePercent { get; set; } = 100;   // pour PrintFit.Custom
    public int PagesPerSheet { get; set; } = 1;       // 1, 2, 4, 6 ou 9
    public bool Border { get; set; }                  // cadre autour de chaque page
    public bool Gray { get; set; }                    // noir et blanc : conversion en niveaux de gris
    public bool AutoRotate { get; set; } = true;      // pivoter les pages pour remplir la feuille
    public double MarginMm { get; set; }              // 0 = marges du pilote

    public PrintJob(IntPtr hdc, IntPtr devMode, IntPtr devNames)
    {
        Hdc = hdc; DevMode = devMode; DevNames = devNames;
    }

    /// <summary>Nettoyage : DeleteDC pour le HDC, GlobalFree pour hDevMode et hDevNames.</summary>
    public void Dispose()
    {
        if (Hdc != IntPtr.Zero) { Win32.DeleteDC(Hdc); Hdc = IntPtr.Zero; }
        if (DevMode != IntPtr.Zero) { Win32.GlobalFree(DevMode); DevMode = IntPtr.Zero; }
        if (DevNames != IntPtr.Zero) { Win32.GlobalFree(DevNames); DevNames = IntPtr.Zero; }
    }
}

// -----------------------------------------------------------------------------
//  PdfPrinter : boite de dialogue + boucle d'impression
// -----------------------------------------------------------------------------
internal static class PdfPrinter
{
    // Au-dela de ce nombre de pixels, on rend a une resolution plus basse puis
    // StretchDIBits agrandit : evite des buffers de plusieurs centaines de Mo
    // sur les imprimantes 1200 DPI et plus.
    private const double MaxPrintPixels = 40.0 * 1000 * 1000;

    /// <summary>
    /// Cree le travail d'impression pour la boite Fluent : contexte GDI de l'imprimante choisie.
    /// Les copies sont gerees ICI (job.Sheets) : le pilote ne recoit qu'un exemplaire.
    /// A appeler depuis n'importe quel thread. Leve une exception si l'imprimante ne repond pas.
    /// </summary>
    public static PrintJob CreateJob(string printer, byte[]? devMode, IReadOnlyList<int[]> sheets, PrintFit fit,
                                     double scalePercent, int pagesPerSheet, bool border, bool gray,
                                     bool autoRotate = true, double marginMm = 0)
    {
        IntPtr hdc = PrinterApi.CreatePrinterDc(printer, devMode);
        if (hdc == IntPtr.Zero)
            throw new InvalidOperationException(L.F($"Impossible de se connecter à l'imprimante « {printer} ». Vérifiez qu'elle est allumée et connectée."));
        return new PrintJob(hdc, IntPtr.Zero, IntPtr.Zero)
        {
            Sheets = sheets, Fit = fit, ScalePercent = scalePercent, PagesPerSheet = pagesPerSheet, Border = border, Gray = gray, AutoRotate = autoRotate, MarginMm = marginMm
        };
    }

    /// <summary>Une page deja rendue, avec sa position sur la feuille.</summary>
    private sealed class RenderedPage : IDisposable
    {
        public NativeDib Dib = null!;
        public SheetLayout Where;
        public void Dispose() { Dib?.Dispose(); }
    }

    private static bool IsCancelCode(int err) => err == 1223 || err == 63;    // ERROR_CANCELLED / ERROR_PRINT_CANCELLED
    private const int SP_USERABORT = -3;

    /// <summary>
    /// Imprime job.Sheets. A appeler depuis un thread de fond.
    /// progress recoit le numero de la feuille en cours (1 a Sheets.Count).
    /// Leve OperationCanceledException si l'utilisateur annule (ex. enregistrement PDF, file d'attente).
    /// </summary>
    public static void Print(PrintJob job, PdfDocument doc, int userRotation, IProgress<int>? progress)
    {
        IntPtr hdc = job.Hdc;
        if (job.Sheets.Count == 0) throw new InvalidOperationException(L.T("Aucune page à imprimer."));

        // 1) Caracteristiques REELLES de l'imprimante
        int dpiX = Win32.GetDeviceCaps(hdc, Win32.LOGPIXELSX);
        int dpiY = Win32.GetDeviceCaps(hdc, Win32.LOGPIXELSY);
        int areaW = Win32.GetDeviceCaps(hdc, Win32.HORZRES);   // zone imprimable, en pixels
        int areaH = Win32.GetDeviceCaps(hdc, Win32.VERTRES);

        if (dpiX <= 0 || dpiY <= 0 || areaW <= 0 || areaH <= 0)
            throw new InvalidOperationException(L.T("Caractéristiques de l'imprimante invalides."));

        PrinterGeometry? geo = PrinterApi.GeometryOf(hdc);
        (int L, int T, int R, int B)? margins = geo == null || job.MarginMm <= 0 ? null
            : PrintLogic.MarginPx(job.MarginMm, dpiX, dpiY, geo.PhysW, geo.PhysH, geo.OffX, geo.OffY, geo.AreaW, geo.AreaH);

        var di = new Win32.DOCINFO
        {
            lpszDocName = Path.GetFileName(doc.FilePath),
            lpszOutput = null,       // null = vers l'imprimante (pas vers un fichier)
            lpszDatatype = null
        };
        di.cbSize = Marshal.SizeOf<Win32.DOCINFO>();

        // 2) Debut du travail d'impression
        if (Win32.StartDoc(hdc, ref di) <= 0)
        {
            int err = Marshal.GetLastWin32Error();
            if (IsCancelCode(err)) throw new OperationCanceledException();
            throw new InvalidOperationException(L.F($"L'imprimante a refusé le travail (StartDoc, code {err})."));
        }

        bool success = false;
        List<RenderedPage>? cached = null;     // meme feuille de suite (copies non assemblees) : un seul rendu
        int[]? cachedSheet = null;
        try
        {
            Win32.SetStretchBltMode(hdc, Win32.COLORONCOLOR);

            for (int i = 0; i < job.Sheets.Count; i++)
            {
                int[] sheet = job.Sheets[i];
                progress?.Report(i + 1);

                if (cached == null || !ReferenceEquals(sheet, cachedSheet))
                {
                    DisposeAll(cached);
                    cached = null;
                    cached = RenderSheet(job, doc, sheet, userRotation, dpiX, dpiY, areaW, areaH, margins);
                    cachedSheet = sheet;
                }
                EmitSheet(hdc, cached);
            }
            success = true;
        }
        finally
        {
            DisposeAll(cached);
            // 3) EndDoc si tout va bien, AbortDoc sinon (annule le travail en spooler).
            if (success) Win32.EndDoc(hdc);
            else Win32.AbortDoc(hdc);
        }
    }

    private static void DisposeAll(List<RenderedPage>? pages)
    {
        if (pages == null) return;
        foreach (RenderedPage p in pages) p.Dispose();
    }

    /// <summary>Rend toutes les pages d'une feuille (meme calcul de placement que l'apercu).</summary>
    private static List<RenderedPage> RenderSheet(PrintJob job, PdfDocument doc, int[] pages, int userRotation,
                                                  int dpiX, int dpiY, int areaW, int areaH,
                                                  (int L, int T, int R, int B)? margins)
    {
        var sizes = new List<(double W, double H)>(pages.Length);
        foreach (int page in pages)
        {
            (float w, float h) = doc.GetPageSize(page - 1);
            sizes.Add((w, h));
        }
        List<SheetLayout> places = PrintLogic.PlaceSheet(sizes, userRotation, dpiX, dpiY, areaW, areaH,
                                                         job.PagesPerSheet, job.Fit, job.ScalePercent, job.AutoRotate, margins);

        var result = new List<RenderedPage>(pages.Length);
        try
        {
            for (int i = 0; i < pages.Length && i < places.Count; i++)
            {
                SheetLayout lay = places[i];

                // Si le rendu a pleine resolution est trop gros, on rend moins fin (StretchDIBits agrandit).
                double q = Math.Min(1.0, Math.Sqrt(MaxPrintPixels / ((double)lay.DestW * lay.DestH)));

                // Taille de la page apres rotation, en points : le facteur d'echelle vient de la destination.
                bool swap = lay.Rotation % 180 != 0;
                double rotW = swap ? sizes[i].H : sizes[i].W, rotH = swap ? sizes[i].W : sizes[i].H;
                float scaleX = (float)(lay.DestW * q / rotW);
                float scaleY = (float)(lay.DestH * q / rotH);

                NativeDib dib = doc.RenderDib(pages[i] - 1, scaleX, scaleY, lay.Rotation);
                var rp = new RenderedPage { Dib = dib, Where = lay };
                result.Add(rp);
                if (job.Gray) ToGray(dib);
                if (job.Border) DrawBorder(dib);
            }
        }
        catch (Exception)
        {
            DisposeAll(result);
            throw;
        }
        return result;
    }

    /// <summary>Envoie les pages deja rendues sur UNE feuille de l'imprimante.</summary>
    private static void EmitSheet(IntPtr hdc, List<RenderedPage> pages)
    {
        if (Win32.StartPage(hdc) <= 0) throw PageFailure("StartPage");

        foreach (RenderedPage rp in pages)
        {
            NativeDib dib = rp.Dib;
            // En-tete DIB. Hauteur negative = lignes dans l'ordre naturel (haut -> bas).
            var bmi = new Win32.BITMAPINFOHEADER
            {
                biWidth = dib.Width,
                biHeight = -dib.Height,
                biPlanes = 1,
                biBitCount = 24,
                biCompression = 0
            };
            bmi.biSize = (uint)Marshal.SizeOf<Win32.BITMAPINFOHEADER>();

            int lines = Win32.StretchDIBits(hdc,
                rp.Where.X, rp.Where.Y, rp.Where.DestW, rp.Where.DestH,   // destination (pixels imprimante)
                0, 0, dib.Width, dib.Height,                              // source (tout le bitmap)
                dib.Pointer, ref bmi,
                Win32.DIB_RGB_COLORS, Win32.SRCCOPY);

            if (lines < 0)      // GDI_ERROR = -1 ; 0 = rien a dessiner dans la zone imprimable (pas une erreur)
                throw new InvalidOperationException(L.T("StretchDIBits a échoué (l'imprimante n'a pas accepté l'image)."));
        }

        int end = Win32.EndPage(hdc);
        if (end <= 0)
        {
            int err = Marshal.GetLastWin32Error();
            if (end == SP_USERABORT || IsCancelCode(err)) throw new OperationCanceledException();
            throw new InvalidOperationException(L.F($"EndPage a échoué (code {err})."));
        }
    }

    private static Exception PageFailure(string api)
    {
        int err = Marshal.GetLastWin32Error();
        if (IsCancelCode(err)) return new OperationCanceledException();
        return new InvalidOperationException(L.F($"{api} a échoué (code {err})."));
    }

    /// <summary>Convertit un DIB 24 bits (BGR) en niveaux de gris, sur place.</summary>
    public static unsafe void ToGray(NativeDib dib)
    {
        for (int y = 0; y < dib.Height; y++)
        {
            byte* row = (byte*)dib.Pointer + (long)y * dib.Stride;
            for (int x = 0; x < dib.Width; x++)
            {
                byte g = PrintLogic.Gray(row[0], row[1], row[2]);
                row[0] = row[1] = row[2] = g;
                row += 3;
            }
        }
    }

    /// <summary>Trace un cadre gris fonce de 1 a quelques pixels sur le bord du bitmap, sur place.</summary>
    public static unsafe void DrawBorder(NativeDib dib)
    {
        int t = Math.Clamp(dib.Width / 400, 1, 6);
        if (dib.Width < 2 * t + 1 || dib.Height < 2 * t + 1) return;
        const byte shade = 90;
        for (int y = 0; y < dib.Height; y++)
        {
            byte* row = (byte*)dib.Pointer + (long)y * dib.Stride;
            bool fullRow = y < t || y >= dib.Height - t;
            for (int x = 0; x < dib.Width; x++)
            {
                if (fullRow || x < t || x >= dib.Width - t)
                {
                    byte* px = row + x * 3;
                    px[0] = px[1] = px[2] = shade;
                }
            }
        }
    }
}
