// Banc d'essai du moteur : charge une DLL MuPdfNative, rend toutes les pages d'un PDF (tuiles 1920x1080 a 150 %) et affiche
// le temps moyen par tuile + une somme de controle de l'image (pour verifier que deux DLL dessinent la meme chose).
#include <windows.h>
#include <stdio.h>
#include <stdint.h>
typedef void* (*OpenDocFn)(const wchar_t*);
typedef int   (*CountFn)(void*);
typedef int   (*RenderFn)(void*, int, float, float, int, int, int, int, int, int, uint8_t**, int*, int*, int*);
typedef void  (*FreeFn)(uint8_t*);
typedef void  (*CloseFn)(void*);
typedef void  (*TrimFn)(void*);
#include <psapi.h>
static double PrivMB(){ PROCESS_MEMORY_COUNTERS_EX c; GetProcessMemoryInfo(GetCurrentProcess(), (PROCESS_MEMORY_COUNTERS*)&c, sizeof(c)); return c.PrivateUsage/1048576.0; }
int wmain(int argc, wchar_t** argv)
{
    if (argc < 3) return 2;
    HMODULE m = LoadLibraryW(argv[1]);
    if (!m) { printf("LOAD FAILED %lu\n", GetLastError()); return 3; }
    auto open = (OpenDocFn)GetProcAddress(m, "OpenDoc");
    auto cnt = (CountFn)GetProcAddress(m, "GetPageCount");
    auto rr = (RenderFn)GetProcAddress(m, "RenderRegion");
    auto fr = (FreeFn)GetProcAddress(m, "FreeBuffer");
    auto cl = (CloseFn)GetProcAddress(m, "CloseDoc");
    if (!open || !cnt || !rr || !fr || !cl) { printf("EXPORTS MISSING\n"); return 4; }
    auto trim = (TrimFn)GetProcAddress(m, "TrimMemory");
    printf("private_mb_after_load=%.1f\n", PrivMB());
    void* d = open(argv[2]);
    printf("private_mb_after_open=%.1f\n", PrivMB());
    if (!d) { printf("OPEN FAILED\n"); return 5; }
    int n = cnt(d);
    double peak = 0;
    uint64_t sum = 0; double total = 0; int tiles = 0;
    LARGE_INTEGER f, a, b; QueryPerformanceFrequency(&f);
    for (int pass = 0; pass < 2; pass++)            // passe 0 : a froid, passe 1 : cache MuPDF chaud
    {
        double t = 0; int c = 0;
        for (int p = 0; p < n; p++)
        {
            uint8_t* buf = 0; int w = 0, h = 0, s = 0;
            QueryPerformanceCounter(&a);
            int ok = rr(d, p, 2.0f, 2.0f, 0, 0, 0, 1920, 1080, 0, &buf, &w, &h, &s);
            QueryPerformanceCounter(&b);
            if (!ok || !buf) { printf("RENDER FAILED page %d\n", p); return 6; }
            { double pm = PrivMB(); if (pm > peak) peak = pm; }
            t += (double)(b.QuadPart - a.QuadPart) * 1000.0 / f.QuadPart; c++;
            if (pass == 0) for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) { const uint8_t* q = buf + (size_t)y * s + x * 4; sum = (sum ^ q[0]) * 1099511628211ULL; sum = (sum ^ q[1]) * 1099511628211ULL; sum = (sum ^ q[2]) * 1099511628211ULL; }
            if (pass == 0 && argc > 3 && (p == 0 || p == 10)) { wchar_t fn[512]; swprintf(fn, 512, L"%s_p%d.bgra", argv[3], p); FILE* f = _wfopen(fn, L"wb"); if (f) { for (int y = 0; y < h; y++) fwrite(buf + (size_t)y * s, 1, (size_t)w * 4, f); fclose(f); } printf("dump %d %dx%d\n", p, w, h); }
            fr(buf);
        }
        printf("pass%d ms_per_tile=%.2f tiles=%d\n", pass, t / c, c);
        if (pass == 0) { total = t; tiles = c; printf("private_mb_after_pass0=%.1f\n", PrivMB()); if (trim) { trim(d); printf("private_mb_after_trim=%.1f\n", PrivMB()); } else printf("NO_TRIM_EXPORT\n"); }
    }
    printf("private_mb_peak=%.1f\n", peak);
    printf("cold_ms_per_tile=%.2f checksum=%llu pages=%d\n", total / tiles, (unsigned long long)sum, n);
    cl(d);
    return 0;
}
