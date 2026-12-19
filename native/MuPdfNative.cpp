// =============================================================================
//  MuPdfNative.cpp  -  V1
//  Petite DLL "pont" entre MuPDF (C) et l'application C# / WinUI 3.
//
//  Fonctions exportees (convention d'appel cdecl) :
//    OpenDoc        : ouvre un document, renvoie un "handle" opaque (ou NULL)
//    GetPageCount   : nombre de pages
//    GetPageSize    : taille d'une page en points PDF (1 pt = 1/72 pouce)
//    RenderPage     : rend une page en BGRA 32 bits (affichage WinUI 3)
//    RenderPageDib  : rend une page en BGR 24 bits, lignes alignees sur 4 octets
//                     (format DIB attendu par StretchDIBits pour l'impression)
//    FreeBuffer     : libere un buffer renvoye par RenderPage / RenderPageDib
//    CloseDoc       : ferme le document et libere le contexte MuPDF
//    GetOutlineCount / GetOutlineItem : sommaire (signets) du PDF, a plat
//    SearchPage     : recherche de texte dans une page (rectangles en pixels)
//    GetSelectionRects / GetSelectionText : selection et copie de texte
//    HitTest / ExtractImage : texte ou image sous le curseur, copie d'image
//    GetLastErrorText : dernier message d'erreur (UTF-8)
//
//  Remarque : on evite les accents dans les chaines C++ pour ne pas dependre
//  de l'encodage du fichier source. Les messages sont lus en UTF-8 cote C#.
// =============================================================================

#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <string.h>
#include <stdlib.h>
#include <string.h>
#include <stdint.h>
#include <math.h>
#include <malloc.h>
#include <time.h>

#include <mupdf/fitz.h>

#define API extern "C" __declspec(dllexport)

// Garde-fous : evite d'allouer un buffer demesure (zoom extreme, page geante).
static const int    STORE_BYTES   = 32 * 1024 * 1024;    // cache MuPDF par document : 32 Mo (256 Mo auparavant : trop de memoire residente ; TrimMemory le vide en plus apres une pause)
static const int    MAX_DIMENSION = 16384;               // pixels par cote
static const double MAX_PIXELS    = 64.0 * 1024 * 1024;  // 64 millions de pixels

// -----------------------------------------------------------------------------
//  Structure interne : un document = un contexte MuPDF + un document.
//  Chaque document possede SON contexte : pas de partage, donc pas de souci
//  de verrouillage entre documents (utile pour les onglets en V3).
// -----------------------------------------------------------------------------
struct OutlineItem
{
    char* title;   // UTF-8, alloue avec malloc
    int   level;   // 0 = racine
    int   page;    // index de page (0-based) ou -1
};

struct LinkItem
{
    fz_rect rect;       // dans l'espace de la page (points)
    char*   uri;
    int     external;   // 1 = adresse externe (http, mailto...), 0 = destination dans le document
    int     page;       // page cible (0-based) pour un lien interne, sinon -1
    float   x, y;       // position cible sur la page (points)
};

static const int DL_MAX = 6;
static const int BAND_CTX = 2;      // contextes supplementaires pour dessiner une grande tuile en plusieurs bandes en parallele (3 fils avec le principal)

struct PdfDoc
{
    fz_context*  ctx;
    fz_document* doc;
    int          pageCount;

    // Sommaire (construit a la demande)
    OutlineItem* outline;
    int          outlineCount;
    int          outlineCap;
    int          outlineBuilt;

    // Texte structure de la derniere page interrogee (selection / copie / survol)
    fz_stext_page* stext;
    int            stextIndex;

    // Liens de la derniere page interrogee
    LinkItem*      links;
    int            linkCount;
    int            linksPage;
    fz_rect        linksBounds;

    int            hideAnnots;   // 1 = ne pas dessiner les annotations (menu "Masquer les annotations")

    // Pages deja interpretees (liste d'affichage du CONTENU de la page, sans annotations) : redessiner une page (aperçu puis tuiles, tuiles voisines,
    // changement de zoom) ne relit plus le PDF. Peu d'entrees : la memoire reste faible.
    fz_display_list* dl[DL_MAX];
    int              dlPage[DL_MAX];
    int              dlNext;

    fz_context*      bandCtx[BAND_CTX];   // clones du contexte (cree a la demande), un par fil supplementaire
};


// Verrous de MuPDF (necessaires pour utiliser le meme cache depuis plusieurs fils avec des contextes clones). Partages par tous les documents.
static CRITICAL_SECTION g_cs[FZ_LOCK_MAX];
static volatile LONG    g_csInit = 0;
static void LockFn(void*, int i)   { EnterCriticalSection(&g_cs[i]); }
static void UnlockFn(void*, int i) { LeaveCriticalSection(&g_cs[i]); }
static fz_locks_context g_locks = { NULL, LockFn, UnlockFn };
static int g_cores = 1;
static void InitLocks()
{
    if (InterlockedCompareExchange(&g_csInit, 1, 0) == 0)
    {
        for (int i = 0; i < FZ_LOCK_MAX; i++) InitializeCriticalSection(&g_cs[i]);
        SYSTEM_INFO si; GetSystemInfo(&si);
        g_cores = (int)si.dwNumberOfProcessors;
        InterlockedExchange(&g_csInit, 2);
    }
    else while (g_csInit != 2) Sleep(0);
}

// Dernier message d'erreur, propre a chaque thread appelant.
static thread_local char g_lastError[512] = "";

static void SetError(const char* msg)
{
    strncpy(g_lastError, msg ? msg : "Erreur inconnue", sizeof(g_lastError) - 1);
    g_lastError[sizeof(g_lastError) - 1] = 0;
}

// -----------------------------------------------------------------------------
//  GetLastErrorText : renvoie le dernier message (valide tant que le thread vit).
// -----------------------------------------------------------------------------
API const char* GetLastErrorText()
{
    return g_lastError;
}

// -----------------------------------------------------------------------------
//  OpenDoc : ouvre un fichier (PDF, et plus tard EPUB, XPS, CBZ... : MuPDF
//  detecte le format tout seul grace aux "document handlers").
// -----------------------------------------------------------------------------
// status : 0 = ouvert, 1 = mot de passe requis, 2 = mot de passe incorrect, 3 = autre erreur
API void* OpenDocEx(const wchar_t* path, const char* password, int* status)
{
    int st = 3;
    if (status) *status = 3;
    g_lastError[0] = 0;

    if (!path || !*path)
    {
        SetError("Chemin de fichier vide");
        return NULL;
    }

    // MuPDF attend un chemin en UTF-8 : on convertit depuis l'UTF-16 de Windows.
    int needed = WideCharToMultiByte(CP_UTF8, 0, path, -1, NULL, 0, NULL, NULL);
    if (needed <= 0)
    {
        SetError("Conversion du chemin en UTF-8 impossible");
        return NULL;
    }
    char* utf8 = (char*)malloc((size_t)needed);
    if (!utf8)
    {
        SetError("Memoire insuffisante");
        return NULL;
    }
    WideCharToMultiByte(CP_UTF8, 0, path, -1, utf8, needed, NULL, NULL);

    // Contexte MuPDF avec un cache limite (economie de memoire).
    InitLocks();
    fz_context* ctx = fz_new_context(NULL, &g_locks, STORE_BYTES);
    if (!ctx)
    {
        free(utf8);
        SetError("Creation du contexte MuPDF impossible");
        return NULL;
    }

    PdfDoc* d = (PdfDoc*)calloc(1, sizeof(PdfDoc));
    if (!d)
    {
        fz_drop_context(ctx);
        free(utf8);
        SetError("Memoire insuffisante");
        return NULL;
    }
    d->ctx = ctx;
    d->stextIndex = -1;
    d->linksPage = -1;      // aucun lien en cache

    fz_document* doc = NULL;
    int ok = 0;
    fz_var(doc);
    fz_var(ok);
    fz_var(st);

    // fz_try / fz_catch : le mecanisme d'exceptions de MuPDF (setjmp/longjmp).
    fz_try(ctx)
    {
        // Enregistre PDF, XPS, EPUB, CBZ, images... (utile des la V1 pour le PDF).
        fz_register_document_handlers(ctx);

        doc = fz_open_document(ctx, utf8);

        if (fz_needs_password(ctx, doc))
        {
            if (!password || !*password)
            {
                st = 1;
                fz_throw(ctx, FZ_ERROR_GENERIC, "Mot de passe requis");
            }
            if (!fz_authenticate_password(ctx, doc, password))
            {
                st = 2;
                fz_throw(ctx, FZ_ERROR_GENERIC, "Mot de passe incorrect");
            }
        }

        // Livres numeriques (EPUB, MOBI, FB2...) : mise en page "page" par defaut.
        if (fz_is_document_reflowable(ctx, doc))
            fz_layout_document(ctx, doc, 560.0f, 800.0f, 12.0f);

        d->doc       = doc;
        d->pageCount = fz_count_pages(ctx, doc);
        st = 0;
        ok = 1;
    }
    fz_catch(ctx)
    {
        SetError(fz_caught_message(ctx));
        fz_drop_document(ctx, doc);   // sans danger si doc == NULL
    }

    free(utf8);
    if (status) *status = ok ? 0 : st;

    if (!ok)
    {
        fz_drop_context(ctx);
        free(d);
        return NULL;
    }
    return d;
}

API void* OpenDoc(const wchar_t* path)
{
    return OpenDocEx(path, NULL, NULL);
}

// -----------------------------------------------------------------------------
//  GetPageCount
// -----------------------------------------------------------------------------
API int GetPageCount(void* handle)
{
    PdfDoc* d = (PdfDoc*)handle;
    return d ? d->pageCount : 0;
}

// -----------------------------------------------------------------------------
//  GetPageSize : taille de la page en points PDF (72 points = 1 pouce).
//  Sert a calculer l'echelle d'impression.
// -----------------------------------------------------------------------------
API int GetPageSize(void* handle, int pageIndex, float* width, float* height)
{
    PdfDoc* d = (PdfDoc*)handle;
    if (!d || !width || !height || pageIndex < 0 || pageIndex >= d->pageCount)
    {
        SetError("Parametres invalides pour GetPageSize");
        return 0;
    }

    fz_context* ctx  = d->ctx;
    fz_page*    page = NULL;
    float w = 0, h = 0;
    int   ok = 0;
    fz_var(page);
    fz_var(ok);

    fz_try(ctx)
    {
        page = fz_load_page(ctx, d->doc, pageIndex);
        fz_rect r = fz_bound_page(ctx, page);
        w = r.x1 - r.x0;
        h = r.y1 - r.y0;
        ok = 1;
    }
    fz_always(ctx)
    {
        fz_drop_page(ctx, page);
    }
    fz_catch(ctx)
    {
        SetError(fz_caught_message(ctx));
    }

    if (ok) { *width = w; *height = h; }
    return ok;
}

// -----------------------------------------------------------------------------
//  ComputeTransform : matrice page -> pixels, identique pour le rendu et la
//  recherche (les rectangles de resultats tombent donc exactement sur l'image).
// -----------------------------------------------------------------------------
static void ComputeTransformFromRect(fz_rect pageBounds, float sx, float sy, int rotation,
                                     fz_matrix* outCtm, fz_irect* outBbox)
{
    // Matrice de transformation : echelle puis rotation.
    fz_matrix ctm = fz_scale(sx, sy);
    ctm = fz_pre_rotate(ctm, (float)rotation);

    // Rectangle de la page apres transformation -> taille en pixels.
    fz_rect  bounds = fz_transform_rect(pageBounds, ctm);
    fz_irect bbox   = fz_round_rect(bounds);

    // On decale pour que le coin haut-gauche tombe en (0,0) du buffer.
    ctm = fz_concat(ctm, fz_translate((float)-bbox.x0, (float)-bbox.y0));

    *outCtm  = ctm;
    *outBbox = bbox;
}

static void ComputeTransform(fz_context* ctx, fz_page* page, float sx, float sy, int rotation,
                             fz_matrix* outCtm, fz_irect* outBbox)
{
    ComputeTransformFromRect(fz_bound_page(ctx, page), sx, sy, rotation, outCtm, outBbox);
}


// Vide les listes d'affichage (changement de mise en page, fermeture, TrimMemory).
static void DropDisplayLists(PdfDoc* d)
{
    for (int i = 0; i < DL_MAX; i++)
    {
        if (d->dl[i]) { fz_drop_display_list(d->ctx, d->dl[i]); d->dl[i] = NULL; }
        d->dlPage[i] = -1;
    }
    d->dlNext = 0;
}

// Liste d'affichage du contenu d'une page : prise dans le cache, sinon construite (et gardee). NULL si impossible : l'appelant dessine alors directement.
static fz_display_list* GetPageList(PdfDoc* d, fz_page* page, int pageIndex)
{
    for (int i = 0; i < DL_MAX; i++)
        if (d->dl[i] && d->dlPage[i] == pageIndex) return d->dl[i];

    fz_context* ctx = d->ctx;
    fz_display_list* list = NULL;
    fz_try(ctx) { list = fz_new_display_list_from_page_contents(ctx, page); }
    fz_catch(ctx) { list = NULL; }
    if (!list) return NULL;

    int slot = d->dlNext;
    d->dlNext = (d->dlNext + 1) % DL_MAX;
    if (d->dl[slot]) fz_drop_display_list(ctx, d->dl[slot]);
    d->dl[slot] = list;
    d->dlPage[slot] = pageIndex;
    return list;
}


// Une bande horizontale de la tuile, dessinee par un fil avec son propre contexte (liste d'affichage partagee : lecture seule).
struct BandJob
{
    fz_context*      ctx;
    fz_display_list* list;
    fz_matrix        ctm;       // deja decale pour que la bande commence en y = 0
    unsigned char*   data;
    int              w, h, stride, alpha;
    int              ok;
};

static DWORD WINAPI BandProc(LPVOID param)
{
    BandJob* j = (BandJob*)param;
    fz_context* c = j->ctx;
    fz_pixmap* pix = NULL;
    fz_device* dev = NULL;
    fz_var(pix); fz_var(dev);
    j->ok = 0;
    fz_try(c)
    {
        pix = fz_new_pixmap_with_data(c, fz_device_bgr(c), j->w, j->h, NULL, j->alpha, j->stride, j->data);
        fz_clear_pixmap_with_value(c, pix, 0xff);
        dev = fz_new_draw_device(c, fz_identity, pix);
        fz_run_display_list(c, j->list, dev, j->ctm, fz_make_rect(0, 0, (float)j->w, (float)j->h), NULL);
        fz_close_device(c, dev);
        j->ok = 1;
    }
    fz_always(c)
    {
        fz_drop_device(c, dev);
        fz_drop_pixmap(c, pix);
    }
    fz_catch(c) { j->ok = 0; }
    return 0;
}

// Dessine le contenu de la liste dans buf (w x h) en plusieurs bandes en parallele. Renvoie 0 si ce n'est pas possible (l'appelant dessine alors seul).
static int RunListParallel(PdfDoc* d, fz_display_list* list, fz_matrix ctm, unsigned char* buf, int w, int h, int stride, int alpha)
{
    double px = (double)w * (double)h;
    int bands = px >= 1.0e6 ? 3 : (px >= 3.0e5 ? 2 : 1);
    if (bands > g_cores) bands = g_cores;
    if (bands > BAND_CTX + 1) bands = BAND_CTX + 1;
    if (bands < 2 || h < bands * 16) return 0;

    for (int i = 0; i < bands - 1; i++)
    {
        if (!d->bandCtx[i])
        {
            d->bandCtx[i] = fz_clone_context(d->ctx);
            if (!d->bandCtx[i]) return 0;
        }
    }

    BandJob jobs[BAND_CTX + 1];
    HANDLE  th[BAND_CTX + 1] = { 0 };
    int y0 = 0;
    for (int i = 0; i < bands; i++)
    {
        int y1 = (i == bands - 1) ? h : (int)((long long)h * (i + 1) / bands);
        jobs[i].ctx    = (i == 0) ? d->ctx : d->bandCtx[i - 1];
        jobs[i].list   = list;
        jobs[i].ctm    = fz_concat(ctm, fz_translate(0.0f, (float)-y0));
        jobs[i].data   = buf + (size_t)y0 * (size_t)stride;
        jobs[i].w      = w;
        jobs[i].h      = y1 - y0;
        jobs[i].stride = stride;
        jobs[i].alpha  = alpha;
        jobs[i].ok     = 0;
        y0 = y1;
    }
    for (int i = 1; i < bands; i++)
    {
        th[i] = CreateThread(NULL, 0, BandProc, &jobs[i], 0, NULL);
        if (!th[i]) { BandProc(&jobs[i]); }       // pas de fil disponible : cette bande est dessinee ici
    }
    BandProc(&jobs[0]);
    int ok = jobs[0].ok;
    for (int i = 1; i < bands; i++)
    {
        if (th[i]) { WaitForSingleObject(th[i], INFINITE); CloseHandle(th[i]); }
        ok = ok && jobs[i].ok;
    }
    return ok ? 1 : -1;       // -1 : une bande a echoue, l'appelant redessine tout seul
}

// -----------------------------------------------------------------------------
//  RenderCore : coeur du rendu, partage par RenderPage et RenderPageDib.
//
//   sx, sy     : echelle horizontale / verticale (1.0 = 72 DPI)
//   rotation   : 0, 90, 180 ou 270 degres
//   withAlpha  : 1 => BGRA 32 bits ; 0 => BGR 24 bits (stride multiple de 4)
//
//  Le buffer est alloue ICI avec malloc et DOIT etre libere avec FreeBuffer.
//  Le pixmap MuPDF ecrit directement dans ce buffer (aucune copie).
// -----------------------------------------------------------------------------
static int RenderCore(PdfDoc* d, int pageIndex, float sx, float sy, int rotation,
                      int withAlpha, int rx0, int ry0, int rx1, int ry1, int flags,
                      uint8_t** outBuffer, int* outW, int* outH, int* outStride)
{
    if (!d || !outBuffer || !outW || !outH || !outStride)
    {
        SetError("Parametres invalides pour le rendu");
        return 0;
    }
    *outBuffer = NULL; *outW = 0; *outH = 0; *outStride = 0;

    if (pageIndex < 0 || pageIndex >= d->pageCount)
    {
        SetError("Numero de page hors limites");
        return 0;
    }
    if (!(sx > 0.0f) || !(sy > 0.0f))
    {
        SetError("Echelle invalide");
        return 0;
    }

    fz_context* ctx  = d->ctx;
    fz_page*    page = NULL;
    fz_device*  dev  = NULL;
    fz_pixmap*  pix  = NULL;
    unsigned char* buf = NULL;
    int w = 0, h = 0, stride = 0;
    int ok = 0;

    // fz_var : indique au compilateur que ces variables changent dans le "try"
    // et doivent rester lisibles dans "always" / "catch".
    fz_var(page); fz_var(dev); fz_var(pix); fz_var(buf); fz_var(ok);

    fz_try(ctx)
    {
        page = fz_load_page(ctx, d->doc, pageIndex);

        // Matrice (echelle + rotation + decalage) et taille en pixels.
        fz_matrix ctm;
        fz_irect  bbox;
        ComputeTransform(ctx, page, sx, sy, rotation, &ctm, &bbox);

        w = bbox.x1 - bbox.x0;
        h = bbox.y1 - bbox.y0;

        // Rendu d'une ZONE de la page seulement (zoom eleve : on ne dessine que ce qui est visible).
        if (rx1 > rx0 && ry1 > ry0)
        {
            if (rx0 < 0) rx0 = 0;
            if (ry0 < 0) ry0 = 0;
            if (rx1 > w) rx1 = w;
            if (ry1 > h) ry1 = h;
            if (rx1 > rx0 && ry1 > ry0)
            {
                ctm = fz_concat(ctm, fz_translate((float)-rx0, (float)-ry0));
                w = rx1 - rx0;
                h = ry1 - ry0;
            }
        }

        if (w <= 0 || h <= 0 || w > MAX_DIMENSION || h > MAX_DIMENSION ||
            (double)w * (double)h > MAX_PIXELS)
        {
            fz_throw(ctx, FZ_ERROR_GENERIC, "Taille de rendu invalide ou trop grande (%d x %d)", w, h);
        }

        // BGRA : 4 octets par pixel. BGR : 3 octets, ligne arrondie a 4 octets
        // (exigence des DIB Windows).
        stride = withAlpha ? (w * 4) : ((w * 3 + 3) & ~3);

        size_t size = (size_t)stride * (size_t)h;
        buf = (unsigned char*)malloc(size);
        if (!buf)
            fz_throw(ctx, FZ_ERROR_GENERIC, "Memoire insuffisante pour le rendu");

        // Pixmap qui "enveloppe" notre buffer. fz_device_bgr : ordre B,G,R(,A)
        // en memoire, exactement ce que veulent WriteableBitmap et les DIB.
        pix = fz_new_pixmap_with_data(ctx, fz_device_bgr(ctx), w, h, NULL,
                                      withAlpha ? 1 : 0, stride, buf);

        // Fond blanc opaque (255 sur tous les canaux, alpha compris).
        fz_clear_pixmap_with_value(ctx, pix, 0xff);

        fz_display_list* list = GetPageList(d, page, pageIndex);
        int par = 0;
        if (list) par = RunListParallel(d, list, ctm, buf, w, h, stride, withAlpha ? 1 : 0);
        if (par == 1)
        {
            // Contenu deja dessine par bandes : il ne reste que les annotations / formulaires, dessines en direct sur le pixmap complet.
            dev = fz_new_draw_device(ctx, fz_identity, pix);
            if (!d->hideAnnots)
            {
                fz_run_page_annots(ctx, page, dev, ctm, NULL);
                fz_run_page_widgets(ctx, page, dev, ctm, NULL);
            }
        }
        else
        {
        if (par == -1) fz_clear_pixmap_with_value(ctx, pix, 0xff);
        // Device de dessin : MuPDF "peint" la page dans le pixmap.
        dev = fz_new_draw_device(ctx, fz_identity, pix);
        if (list)
        {
            // Contenu depuis la liste d'affichage (pas de relecture du PDF), puis annotations / formulaires dessines en direct (ils peuvent changer).
            fz_run_display_list(ctx, list, dev, ctm, fz_make_rect(0, 0, (float)w, (float)h), NULL);
            if (!d->hideAnnots)
            {
                fz_run_page_annots(ctx, page, dev, ctm, NULL);
                fz_run_page_widgets(ctx, page, dev, ctm, NULL);
            }
        }
        else if (d->hideAnnots) fz_run_page_contents(ctx, page, dev, ctm, NULL);
        else                    fz_run_page(ctx, page, dev, ctm, NULL);
        }
        fz_close_device(ctx, dev);

        // Couleurs du document : 1 = inversees (lecture de nuit), 2 = sepia.
        if (flags & 1) fz_invert_pixmap_luminance(ctx, pix);
        if (flags & 2) fz_tint_pixmap(ctx, pix, 0x3a2e22, 0xf3e9d2);

        ok = 1;
    }
    fz_always(ctx)
    {
        fz_drop_device(ctx, dev);
        fz_drop_pixmap(ctx, pix);   // ne libere PAS buf (le pixmap ne le possede pas)
        fz_drop_page(ctx, page);
    }
    fz_catch(ctx)
    {
        SetError(fz_caught_message(ctx));
        free(buf);
        buf = NULL;
        ok = 0;
    }

    if (ok)
    {
        *outBuffer = (uint8_t*)buf;
        *outW      = w;
        *outH      = h;
        *outStride = stride;
    }
    return ok;
}

// Rendu BGRA 32 bits : pour l'ecran (WriteableBitmap).
API int RenderPage(void* handle, int pageIndex, float scaleX, float scaleY, int rotation,
                   uint8_t** outBuffer, int* outWidth, int* outHeight, int* outStride)
{
    return RenderCore((PdfDoc*)handle, pageIndex, scaleX, scaleY, rotation, 1, 0, 0, 0, 0, 0,
                      outBuffer, outWidth, outHeight, outStride);
}

// Rendu BGRA d'une zone (x0,y0)-(x1,y1) du bitmap complet de la page + options de couleur.
API int RenderRegion(void* handle, int pageIndex, float scaleX, float scaleY, int rotation,
                     int x0, int y0, int x1, int y1, int flags,
                     uint8_t** outBuffer, int* outWidth, int* outHeight, int* outStride)
{
    return RenderCore((PdfDoc*)handle, pageIndex, scaleX, scaleY, rotation, 1, x0, y0, x1, y1, flags,
                      outBuffer, outWidth, outHeight, outStride);
}

// Rendu BGR 24 bits aligne : pour l'impression GDI (StretchDIBits).
API int RenderPageDib(void* handle, int pageIndex, float scaleX, float scaleY, int rotation,
                      uint8_t** outBuffer, int* outWidth, int* outHeight, int* outStride)
{
    return RenderCore((PdfDoc*)handle, pageIndex, scaleX, scaleY, rotation, 0, 0, 0, 0, 0, 0,
                      outBuffer, outWidth, outHeight, outStride);
}


// =============================================================================
//  SOMMAIRE (signets du PDF)
// =============================================================================
static void AddOutline(PdfDoc* d, const char* title, int level, int page)
{
    if (d->outlineCount == d->outlineCap)
    {
        int newCap = d->outlineCap ? d->outlineCap * 2 : 64;
        OutlineItem* n = (OutlineItem*)realloc(d->outline, (size_t)newCap * sizeof(OutlineItem));
        if (!n) return;
        d->outline = n;
        d->outlineCap = newCap;
    }

    size_t len = title ? strlen(title) : 0;
    char* copy = (char*)malloc(len + 1);
    if (!copy) return;
    if (len) memcpy(copy, title, len);
    copy[len] = 0;

    OutlineItem* it = &d->outline[d->outlineCount++];
    it->title = copy;
    it->level = level;
    it->page  = page;
}

// Parcours recursif de l'arbre (profondeur limitee pour les PDF malformes).
static void WalkOutline(PdfDoc* d, fz_outline* o, int level)
{
    fz_context* ctx = d->ctx;
    if (level > 32) return;

    for (; o; o = o->next)
    {
        int page = -1;
        fz_var(page);

        fz_try(ctx)
        {
            // On resout d'abord l'URI (c'est ce que fait SumatraPDF) : o->page peut valoir 0 sans avoir ete renseigne.
            fz_location loc = fz_make_location(-1, -1);
            if (o->uri)
            {
                float x = 0, y = 0;
                loc = fz_resolve_link(ctx, d->doc, o->uri, &x, &y);
            }
            if (loc.page < 0 && o->page.page > 0) loc = o->page;
            if (loc.page >= 0)
                page = fz_page_number_from_location(ctx, d->doc, loc);
        }
        fz_catch(ctx)
        {
            page = -1;
        }

        AddOutline(d, o->title ? o->title : "", level, page);

        if (o->down)
            WalkOutline(d, o->down, level + 1);
    }
}

static void BuildOutline(PdfDoc* d)
{
    if (d->outlineBuilt) return;
    d->outlineBuilt = 1;

    fz_context* ctx = d->ctx;
    fz_outline* ol = NULL;
    fz_var(ol);

    fz_try(ctx)
    {
        ol = fz_load_outline(ctx, d->doc);
        WalkOutline(d, ol, 0);
    }
    fz_always(ctx)
    {
        fz_drop_outline(ctx, ol);
    }
    fz_catch(ctx)
    {
        SetError(fz_caught_message(ctx));
    }
}

// Nombre d'entrees du sommaire (0 si le document n'en a pas).
API int GetOutlineCount(void* handle)
{
    PdfDoc* d = (PdfDoc*)handle;
    if (!d) return 0;
    BuildOutline(d);
    return d->outlineCount;
}

// Entree n : titre UTF-8 copie dans titleBuf, niveau d'imbrication, page (0-based, -1 = aucune).
API int GetOutlineItem(void* handle, int index, char* titleBuf, int cap, int* level, int* page)
{
    PdfDoc* d = (PdfDoc*)handle;
    if (!d || !titleBuf || cap <= 0 || !level || !page) return 0;
    BuildOutline(d);
    if (index < 0 || index >= d->outlineCount) return 0;

    const OutlineItem* it = &d->outline[index];
    size_t len = strlen(it->title);
    if (len > (size_t)cap - 1) len = (size_t)cap - 1;

    // Ne pas couper un caractere UTF-8 en deux.
    while (len > 0 && ((unsigned char)it->title[len] & 0xC0) == 0x80) len--;

    memcpy(titleBuf, it->title, len);
    titleBuf[len] = 0;
    *level = it->level;
    *page  = it->page;
    return 1;
}

// =============================================================================
//  RECHERCHE
//  Renvoie le nombre de resultats (0 = aucun, -1 = erreur) et ecrit dans
//  outRects 4 entiers par resultat (x0, y0, x1, y1) en PIXELS du bitmap rendu
//  avec les memes sx, sy, rotation.
// =============================================================================
API int SearchPage(void* handle, int pageIndex, const char* needleUtf8,
                   float sx, float sy, int rotation, int* outRects, int maxHits)
{
    PdfDoc* d = (PdfDoc*)handle;
    if (!d || !needleUtf8 || !*needleUtf8 || maxHits <= 0 || pageIndex < 0 || pageIndex >= d->pageCount)
    {
        SetError("Parametres invalides pour SearchPage");
        return -1;
    }
    if (!(sx > 0.0f) || !(sy > 0.0f)) { SetError("Echelle invalide"); return -1; }

    fz_context* ctx  = d->ctx;
    fz_page*    page = NULL;
    fz_quad*    quads = (fz_quad*)malloc((size_t)maxHits * sizeof(fz_quad));
    int*        marks = (int*)calloc((size_t)maxHits, sizeof(int));
    int count = -1;
    fz_var(page);
    fz_var(count);

    if (!quads || !marks)
    {
        free(quads); free(marks);
        SetError("Memoire insuffisante");
        return -1;
    }

    fz_try(ctx)
    {
        page = fz_load_page(ctx, d->doc, pageIndex);

        fz_matrix ctm;
        fz_irect  bbox;
        ComputeTransform(ctx, page, sx, sy, rotation, &ctm, &bbox);

        int n = fz_search_page(ctx, page, needleUtf8, marks, quads, maxHits);

        for (int i = 0; i < n && outRects; i++)
        {
            fz_rect  r  = fz_transform_rect(fz_rect_from_quad(quads[i]), ctm);
            fz_irect ir = fz_round_rect(r);
            outRects[i * 4 + 0] = ir.x0;
            outRects[i * 4 + 1] = ir.y0;
            outRects[i * 4 + 2] = ir.x1;
            outRects[i * 4 + 3] = ir.y1;
        }
        count = n;
    }
    fz_always(ctx)
    {
        fz_drop_page(ctx, page);
    }
    fz_catch(ctx)
    {
        SetError(fz_caught_message(ctx));
        count = -1;
    }

    free(quads);
    free(marks);
    return count;
}


// =============================================================================
//  SELECTION DE TEXTE, SURVOL, IMAGES
//  Toutes les coordonnees sont en PIXELS du bitmap rendu avec les memes
//  sx, sy, rotation (origine en haut a gauche). Le texte structure de la page
//  est mis en cache : le survol et le glissement de la souris restent rapides.
// =============================================================================

// Texte structure de la page (cache d'une page). A appeler a l'interieur d'un fz_try.
static fz_stext_page* GetStext(PdfDoc* d, int pageIndex)
{
    fz_context* ctx = d->ctx;
    if (d->stext && d->stextIndex == pageIndex)
        return d->stext;

    fz_drop_stext_page(ctx, d->stext);
    d->stext = NULL;
    d->stextIndex = -1;

    fz_page* page = NULL;
    fz_var(page);
    fz_try(ctx)
    {
        fz_stext_options opts;
        memset(&opts, 0, sizeof(opts));
        opts.flags = FZ_STEXT_PRESERVE_IMAGES;   // les images apparaissent comme blocs (pour les copier)
        opts.scale = 1.0f;

        page = fz_load_page(ctx, d->doc, pageIndex);
        d->stext = fz_new_stext_page_from_page(ctx, page, &opts);
        d->stextIndex = pageIndex;
    }
    fz_always(ctx)
    {
        fz_drop_page(ctx, page);
    }
    fz_catch(ctx)
    {
        fz_rethrow(ctx);
    }
    return d->stext;
}

static int CheckSelParams(PdfDoc* d, int pageIndex, float sx, float sy)
{
    if (!d || pageIndex < 0 || pageIndex >= d->pageCount || !(sx > 0.0f) || !(sy > 0.0f))
    {
        SetError("Parametres invalides (selection)");
        return 0;
    }
    return 1;
}

// Rectangles (en pixels) a surligner pour la selection entre les points A et B.
// mode : 0 = caracteres, 1 = mots, 2 = lignes. Renvoie le nombre de rectangles (-1 = erreur).
API int GetSelectionRects(void* handle, int pageIndex, float sx, float sy, int rotation,
                          float ax, float ay, float bx, float by, int mode,
                          int* outRects, int maxRects)
{
    PdfDoc* d = (PdfDoc*)handle;
    if (!CheckSelParams(d, pageIndex, sx, sy) || !outRects || maxRects <= 0) return -1;

    fz_context* ctx = d->ctx;
    fz_quad* quads = (fz_quad*)malloc((size_t)maxRects * sizeof(fz_quad));
    if (!quads) { SetError("Memoire insuffisante"); return -1; }
    int count = -1;
    fz_var(count);

    fz_try(ctx)
    {
        fz_stext_page* st = GetStext(d, pageIndex);

        fz_matrix ctm; fz_irect bbox;
        ComputeTransformFromRect(st->mediabox, sx, sy, rotation, &ctm, &bbox);
        fz_matrix inv = fz_invert_matrix(ctm);

        fz_point a = fz_transform_point_xy(ax, ay, inv);
        fz_point b = fz_transform_point_xy(bx, by, inv);
        if (mode == 1 || mode == 2)
            fz_snap_selection(ctx, st, &a, &b, mode == 1 ? FZ_SELECT_WORDS : FZ_SELECT_LINES);

        int n = fz_highlight_selection(ctx, st, a, b, quads, maxRects);
        for (int i = 0; i < n; i++)
        {
            fz_irect ir = fz_round_rect(fz_transform_rect(fz_rect_from_quad(quads[i]), ctm));
            outRects[i * 4 + 0] = ir.x0;
            outRects[i * 4 + 1] = ir.y0;
            outRects[i * 4 + 2] = ir.x1;
            outRects[i * 4 + 3] = ir.y1;
        }
        count = n;
    }
    fz_catch(ctx)
    {
        SetError(fz_caught_message(ctx));
        count = -1;
    }
    free(quads);
    return count;
}

// Texte (UTF-8, fins de ligne \r\n) de la selection. Copie au plus cap-1 octets dans buf.
// Renvoie la longueur COMPLETE en octets (hors zero final) : si elle depasse cap-1, rappeler
// avec un tampon plus grand. -1 = erreur.
API int GetSelectionText(void* handle, int pageIndex, float sx, float sy, int rotation,
                         float ax, float ay, float bx, float by, int mode,
                         char* buf, int cap)
{
    PdfDoc* d = (PdfDoc*)handle;
    if (!CheckSelParams(d, pageIndex, sx, sy) || !buf || cap <= 0) return -1;

    fz_context* ctx = d->ctx;
    char* text = NULL;
    int len = -1;
    fz_var(text);
    fz_var(len);

    fz_try(ctx)
    {
        fz_stext_page* st = GetStext(d, pageIndex);

        fz_matrix ctm; fz_irect bbox;
        ComputeTransformFromRect(st->mediabox, sx, sy, rotation, &ctm, &bbox);
        fz_matrix inv = fz_invert_matrix(ctm);

        fz_point a = fz_transform_point_xy(ax, ay, inv);
        fz_point b = fz_transform_point_xy(bx, by, inv);
        if (mode == 1 || mode == 2)
            fz_snap_selection(ctx, st, &a, &b, mode == 1 ? FZ_SELECT_WORDS : FZ_SELECT_LINES);

        text = fz_copy_selection(ctx, st, a, b, 1);
        size_t full = text ? strlen(text) : 0;
        size_t n = full < (size_t)cap - 1 ? full : (size_t)cap - 1;

        // Ne pas couper un caractere UTF-8 en deux.
        while (n > 0 && n < full && ((unsigned char)text[n] & 0xC0) == 0x80) n--;

        if (n) memcpy(buf, text, n);
        buf[n] = 0;
        len = (int)full;
    }
    fz_always(ctx)
    {
        fz_free(ctx, text);
    }
    fz_catch(ctx)
    {
        SetError(fz_caught_message(ctx));
        len = -1;
    }
    return len;
}

// Cherche le bloc image sous le point (le plus au-dessus gagne) et signale s'il y a du texte.
static void FindUnderPoint(fz_stext_page* st, fz_point p, fz_stext_block** outImage, int* outText)
{
    *outImage = NULL;
    *outText = 0;
    for (fz_stext_block* b = st->first_block; b; b = b->next)
    {
        if (b->type == FZ_STEXT_BLOCK_TEXT)
        {
            for (fz_stext_line* l = b->u.t.first_line; l; l = l->next)
                if (fz_is_point_inside_rect(p, fz_expand_rect(l->bbox, 1.5f)))
                    *outText = 1;
        }
        else if (b->type == FZ_STEXT_BLOCK_IMAGE && b->u.i.image)
        {
            if (fz_is_point_inside_rect(p, b->bbox))
                *outImage = b;
        }
    }
}

// Qu'y a-t-il sous le point ? 0 = rien, 1 = texte, 2 = image (outRect = cadre de l'image en pixels).
// Sert a choisir le curseur (I / fleche) et a savoir si un clic vise une image. -1 = erreur.
API int HitTest(void* handle, int pageIndex, float sx, float sy, int rotation,
                float px, float py, int* outRect)
{
    PdfDoc* d = (PdfDoc*)handle;
    if (!CheckSelParams(d, pageIndex, sx, sy)) return -1;

    fz_context* ctx = d->ctx;
    int kind = -1;
    fz_var(kind);

    fz_try(ctx)
    {
        fz_stext_page* st = GetStext(d, pageIndex);

        fz_matrix ctm; fz_irect bbox;
        ComputeTransformFromRect(st->mediabox, sx, sy, rotation, &ctm, &bbox);
        fz_point p = fz_transform_point_xy(px, py, fz_invert_matrix(ctm));

        fz_stext_block* image; int text;
        FindUnderPoint(st, p, &image, &text);

        if (text) kind = 1;
        else if (image)
        {
            kind = 2;
            if (outRect)
            {
                fz_irect ir = fz_round_rect(fz_transform_rect(image->bbox, ctm));
                outRect[0] = ir.x0; outRect[1] = ir.y0; outRect[2] = ir.x1; outRect[3] = ir.y1;
            }
        }
        else kind = 0;
    }
    fz_catch(ctx)
    {
        SetError(fz_caught_message(ctx));
        kind = -1;
    }
    return kind;
}

// Extrait l'image situee sous le point, en BGRA 32 bits (buffer a liberer avec FreeBuffer).
API int ExtractImage(void* handle, int pageIndex, float sx, float sy, int rotation,
                     float px, float py,
                     uint8_t** outBuffer, int* outW, int* outH, int* outStride)
{
    PdfDoc* d = (PdfDoc*)handle;
    if (!CheckSelParams(d, pageIndex, sx, sy) || !outBuffer || !outW || !outH || !outStride) return 0;
    *outBuffer = NULL; *outW = 0; *outH = 0; *outStride = 0;

    fz_context* ctx = d->ctx;
    fz_pixmap* pix = NULL;
    fz_pixmap* bgr = NULL;
    unsigned char* buf = NULL;
    int ok = 0, w = 0, h = 0;
    fz_var(pix); fz_var(bgr); fz_var(buf); fz_var(ok);

    fz_try(ctx)
    {
        fz_stext_page* st = GetStext(d, pageIndex);

        fz_matrix ctm; fz_irect bbox;
        ComputeTransformFromRect(st->mediabox, sx, sy, rotation, &ctm, &bbox);
        fz_point p = fz_transform_point_xy(px, py, fz_invert_matrix(ctm));

        fz_stext_block* image; int text;
        FindUnderPoint(st, p, &image, &text);
        if (!image)
            fz_throw(ctx, FZ_ERROR_GENERIC, "Aucune image a cet endroit");

        int iw = 0, ih = 0;
        pix = fz_get_pixmap_from_image(ctx, image->u.i.image, NULL, NULL, &iw, &ih);
        bgr = fz_convert_pixmap(ctx, pix, fz_device_bgr(ctx), NULL, NULL, fz_default_color_params, 1);

        w = bgr->w; h = bgr->h;
        if (w <= 0 || h <= 0 || w > MAX_DIMENSION * 2 || h > MAX_DIMENSION * 2 ||
            (double)w * (double)h > MAX_PIXELS)
            fz_throw(ctx, FZ_ERROR_GENERIC, "Image trop grande (%d x %d)", w, h);

        buf = (unsigned char*)malloc((size_t)w * (size_t)h * 4);
        if (!buf) fz_throw(ctx, FZ_ERROR_GENERIC, "Memoire insuffisante");

        for (int y = 0; y < h; y++)
        {
            const unsigned char* src = bgr->samples + (size_t)y * (size_t)bgr->stride;
            unsigned char* dst = buf + (size_t)y * (size_t)w * 4;
            if (bgr->n == 4)
                memcpy(dst, src, (size_t)w * 4);
            else
                for (int x = 0; x < w; x++)
                {
                    dst[x * 4 + 0] = src[x * bgr->n + 0];
                    dst[x * 4 + 1] = src[x * bgr->n + (bgr->n > 1 ? 1 : 0)];
                    dst[x * 4 + 2] = src[x * bgr->n + (bgr->n > 2 ? 2 : 0)];
                    dst[x * 4 + 3] = 255;
                }
        }
        ok = 1;
    }
    fz_always(ctx)
    {
        fz_drop_pixmap(ctx, bgr);
        fz_drop_pixmap(ctx, pix);
    }
    fz_catch(ctx)
    {
        SetError(fz_caught_message(ctx));
        free(buf);
        buf = NULL;
        ok = 0;
    }

    if (ok) { *outBuffer = (uint8_t*)buf; *outW = w; *outH = h; *outStride = w * 4; }
    return ok;
}


// =============================================================================
//  MISE EN PAGE DES LIVRES NUMERIQUES (EPUB, MOBI, FB2...)
// =============================================================================
static void FreeLinks(PdfDoc* d)
{
    for (int i = 0; i < d->linkCount; i++) free(d->links[i].uri);
    free(d->links);
    d->links = NULL;
    d->linkCount = 0;
    d->linksPage = -1;
}

// Nouvelle mise en page (taille de page en points et taille du texte). Renvoie le nouveau nombre de pages.
API int RelayoutDoc(void* handle, float width, float height, float em)
{
    PdfDoc* d = (PdfDoc*)handle;
    if (!d) return -1;
    fz_context* ctx = d->ctx;
    int count = -1;
    fz_var(count);

    fz_try(ctx)
    {
        if (!fz_is_document_reflowable(ctx, d->doc))
            fz_throw(ctx, FZ_ERROR_GENERIC, "Document a mise en page fixe");

        fz_layout_document(ctx, d->doc, width, height, em);
        count = fz_count_pages(ctx, d->doc);

        // Tous les caches dependent de la mise en page.
        fz_drop_stext_page(ctx, d->stext);
        d->stext = NULL;
        d->stextIndex = -1;
        FreeLinks(d);
        for (int i = 0; i < d->outlineCount; i++) free(d->outline[i].title);
        free(d->outline);
        d->outline = NULL; d->outlineCount = 0; d->outlineCap = 0; d->outlineBuilt = 0;
        DropDisplayLists(d);
        d->pageCount = count;
    }
    fz_catch(ctx)
    {
        SetError(fz_caught_message(ctx));
        count = -1;
    }
    return count;
}

API int IsReflowable(void* handle)
{
    PdfDoc* d = (PdfDoc*)handle;
    if (!d) return 0;
    fz_context* ctx = d->ctx;
    int r = 0;
    fz_try(ctx) { r = fz_is_document_reflowable(ctx, d->doc); }
    fz_catch(ctx) { r = 0; }
    return r;
}

// =============================================================================
//  LIENS
// =============================================================================
static void LoadLinksFor(PdfDoc* d, int pageIndex)
{
    if (d->linksPage == pageIndex) return;

    fz_context* ctx = d->ctx;
    FreeLinks(d);

    fz_page* page = NULL;
    fz_link* head = NULL;
    fz_var(page);
    fz_var(head);

    fz_try(ctx)
    {
        page = fz_load_page(ctx, d->doc, pageIndex);
        d->linksBounds = fz_bound_page(ctx, page);
        head = fz_load_links(ctx, page);

        int n = 0;
        for (fz_link* l = head; l; l = l->next) n++;
        if (n > 0)
        {
            d->links = (LinkItem*)calloc((size_t)n, sizeof(LinkItem));
            if (!d->links) fz_throw(ctx, FZ_ERROR_GENERIC, "Memoire insuffisante");
        }

        for (fz_link* l = head; l && d->linkCount < n; l = l->next)
        {
            if (!l->uri) continue;
            LinkItem* it = &d->links[d->linkCount];
            it->rect = l->rect;
            size_t len = strlen(l->uri);
            it->uri = (char*)malloc(len + 1);
            if (!it->uri) continue;
            memcpy(it->uri, l->uri, len + 1);
            it->external = fz_is_external_link(ctx, l->uri);
            it->page = -1;

            if (!it->external)
            {
                fz_try(ctx)
                {
                    float x = 0, y = 0;
                    fz_location loc = fz_resolve_link(ctx, d->doc, l->uri, &x, &y);
                    if (loc.page >= 0)
                        it->page = fz_page_number_from_location(ctx, d->doc, loc);
                    it->x = x;
                    it->y = y;
                }
                fz_catch(ctx)
                {
                    it->page = -1;
                }
            }
            d->linkCount++;
        }
        d->linksPage = pageIndex;
    }
    fz_always(ctx)
    {
        fz_drop_link(ctx, head);
        fz_drop_page(ctx, page);
    }
    fz_catch(ctx)
    {
        fz_rethrow(ctx);
    }
}

// Nombre de liens de la page.
API int LinkCount(void* handle, int pageIndex)
{
    PdfDoc* d = (PdfDoc*)handle;
    if (!d || pageIndex < 0 || pageIndex >= d->pageCount) return -1;
    fz_context* ctx = d->ctx;
    int n = -1;
    fz_var(n);
    fz_try(ctx) { LoadLinksFor(d, pageIndex); n = d->linkCount; }
    fz_catch(ctx) { SetError(fz_caught_message(ctx)); n = -1; }
    return n;
}

// Rectangles des liens en pixels (4 entiers par lien, dans l'ordre de LinkInfo).
API int LinkRects(void* handle, int pageIndex, float sx, float sy, int rotation, int* outRects, int maxLinks)
{
    PdfDoc* d = (PdfDoc*)handle;
    if (!d || !outRects || maxLinks <= 0 || !(sx > 0.0f) || !(sy > 0.0f)) return -1;
    fz_context* ctx = d->ctx;
    int n = -1;
    fz_var(n);

    fz_try(ctx)
    {
        LoadLinksFor(d, pageIndex);
        fz_matrix ctm; fz_irect bbox;
        ComputeTransformFromRect(d->linksBounds, sx, sy, rotation, &ctm, &bbox);
        n = d->linkCount < maxLinks ? d->linkCount : maxLinks;
        for (int i = 0; i < n; i++)
        {
            fz_irect ir = fz_round_rect(fz_transform_rect(d->links[i].rect, ctm));
            outRects[i * 4 + 0] = ir.x0; outRects[i * 4 + 1] = ir.y0;
            outRects[i * 4 + 2] = ir.x1; outRects[i * 4 + 3] = ir.y1;
        }
    }
    fz_catch(ctx) { SetError(fz_caught_message(ctx)); n = -1; }
    return n;
}

// Details d'un lien : externe ou interne, page cible, position cible (points), adresse (UTF-8).
API int LinkInfo(void* handle, int pageIndex, int index, int* external, int* targetPage,
                 float* targetX, float* targetY, char* uriBuf, int cap)
{
    PdfDoc* d = (PdfDoc*)handle;
    if (!d || !external || !targetPage || !targetX || !targetY || !uriBuf || cap <= 0) return 0;
    fz_context* ctx = d->ctx;
    int ok = 0;
    fz_var(ok);

    fz_try(ctx)
    {
        LoadLinksFor(d, pageIndex);
        if (index >= 0 && index < d->linkCount)
        {
            const LinkItem* it = &d->links[index];
            *external = it->external;
            *targetPage = it->page;
            *targetX = it->x;
            *targetY = it->y;
            size_t len = strlen(it->uri);
            if (len > (size_t)cap - 1) len = (size_t)cap - 1;
            while (len > 0 && ((unsigned char)it->uri[len] & 0xC0) == 0x80) len--;
            memcpy(uriBuf, it->uri, len);
            uriBuf[len] = 0;
            ok = 1;
        }
    }
    fz_catch(ctx) { SetError(fz_caught_message(ctx)); ok = 0; }
    return ok;
}

// Numero (0-based) du lien situe sous le point (pixels), -1 = aucun, -2 = erreur.
API int LinkAt(void* handle, int pageIndex, float sx, float sy, int rotation, float px, float py)
{
    PdfDoc* d = (PdfDoc*)handle;
    if (!d || !(sx > 0.0f) || !(sy > 0.0f)) return -2;
    fz_context* ctx = d->ctx;
    int found = -1;
    fz_var(found);

    fz_try(ctx)
    {
        LoadLinksFor(d, pageIndex);
        fz_matrix ctm; fz_irect bbox;
        ComputeTransformFromRect(d->linksBounds, sx, sy, rotation, &ctm, &bbox);
        fz_point p = fz_transform_point_xy(px, py, fz_invert_matrix(ctm));
        for (int i = 0; i < d->linkCount; i++)
            if (fz_is_point_inside_rect(p, d->links[i].rect)) { found = i; break; }
    }
    fz_catch(ctx) { SetError(fz_caught_message(ctx)); found = -2; }
    return found;
}

// =============================================================================
//  ZONE DE CONTENU (pour "Ajuster au contenu"), METADONNEES, COPIE PAR RECTANGLE, RECHERCHE
// =============================================================================
// Rectangle qui contient le contenu de la page (en points). Renvoie 0 si la page est vide.
API int GetContentBox(void* handle, int pageIndex, float* box)
{
    PdfDoc* d = (PdfDoc*)handle;
    if (!d || !box || pageIndex < 0 || pageIndex >= d->pageCount) return 0;

    fz_context* ctx = d->ctx;
    fz_page* page = NULL;
    fz_device* dev = NULL;
    fz_pixmap* pix = NULL;
    int ok = 0;
    fz_var(page); fz_var(dev); fz_var(pix); fz_var(ok);

    fz_try(ctx)
    {
        page = fz_load_page(ctx, d->doc, pageIndex);
        fz_rect bounds = fz_bound_page(ctx, page);
        float bw = bounds.x1 - bounds.x0, bh = bounds.y1 - bounds.y0;
        if (bw > 1.0f && bh > 1.0f)
        {
            // Petit rendu en niveaux de gris (256 pixels sur le grand cote).
            float s = 256.0f / (bw > bh ? bw : bh);
            fz_matrix ctm = fz_scale(s, s);
            ctm = fz_concat(fz_translate(-bounds.x0, -bounds.y0), ctm);
            int w = (int)(bw * s + 0.5f), h = (int)(bh * s + 0.5f);
            if (w < 1) w = 1;
            if (h < 1) h = 1;

            pix = fz_new_pixmap(ctx, fz_device_gray(ctx), w, h, NULL, 0);
            fz_clear_pixmap_with_value(ctx, pix, 0xff);
            dev = fz_new_draw_device(ctx, fz_identity, pix);
            fz_run_page(ctx, page, dev, ctm, NULL);
            fz_close_device(ctx, dev);

            int minx = w, miny = h, maxx = -1, maxy = -1;
            for (int y = 0; y < h; y++)
            {
                const unsigned char* row = pix->samples + (size_t)y * (size_t)pix->stride;
                for (int x = 0; x < w; x++)
                    if (row[x * pix->n] < 245)
                    {
                        if (x < minx) minx = x;
                        if (x > maxx) maxx = x;
                        if (y < miny) miny = y;
                        if (y > maxy) maxy = y;
                    }
            }
            if (maxx >= 0)
            {
                box[0] = bounds.x0 + (minx - 1) / s;
                box[1] = bounds.y0 + (miny - 1) / s;
                box[2] = bounds.x0 + (maxx + 2) / s;
                box[3] = bounds.y0 + (maxy + 2) / s;
                if (box[0] < bounds.x0) box[0] = bounds.x0;
                if (box[1] < bounds.y0) box[1] = bounds.y0;
                if (box[2] > bounds.x1) box[2] = bounds.x1;
                if (box[3] > bounds.y1) box[3] = bounds.y1;
                ok = 1;
            }
        }
    }
    fz_always(ctx)
    {
        fz_drop_device(ctx, dev);
        fz_drop_pixmap(ctx, pix);
        fz_drop_page(ctx, page);
    }
    fz_catch(ctx) { SetError(fz_caught_message(ctx)); ok = 0; }
    return ok;
}

// Metadonnee du document ("info:Title", "info:Author", "format", "encryption"...). -1 = absente.
API int GetMetadata(void* handle, const char* key, char* buf, int cap)
{
    PdfDoc* d = (PdfDoc*)handle;
    if (!d || !key || !buf || cap <= 0) return -1;
    fz_context* ctx = d->ctx;
    int len = -1;
    fz_var(len);
    buf[0] = 0;
    fz_try(ctx) { len = fz_lookup_metadata(ctx, d->doc, key, buf, (size_t)cap); }
    fz_catch(ctx) { SetError(fz_caught_message(ctx)); len = -1; }
    return len;
}

// Texte contenu dans un rectangle (pixels) : selection rectangulaire (Ctrl + glisser).
API int GetRectText(void* handle, int pageIndex, float sx, float sy, int rotation,
                    float x0, float y0, float x1, float y1, char* buf, int cap)
{
    PdfDoc* d = (PdfDoc*)handle;
    if (!CheckSelParams(d, pageIndex, sx, sy) || !buf || cap <= 0) return -1;

    fz_context* ctx = d->ctx;
    char* text = NULL;
    int len = -1;
    fz_var(text);
    fz_var(len);

    fz_try(ctx)
    {
        fz_stext_page* st = GetStext(d, pageIndex);
        fz_matrix ctm; fz_irect bbox;
        ComputeTransformFromRect(st->mediabox, sx, sy, rotation, &ctm, &bbox);
        fz_matrix inv = fz_invert_matrix(ctm);
        fz_point a = fz_transform_point_xy(x0, y0, inv);
        fz_point b = fz_transform_point_xy(x1, y1, inv);
        fz_rect r = fz_make_rect(a.x < b.x ? a.x : b.x, a.y < b.y ? a.y : b.y,
                                 a.x > b.x ? a.x : b.x, a.y > b.y ? a.y : b.y);

        text = fz_copy_rectangle(ctx, st, r, 1);
        size_t full = text ? strlen(text) : 0;
        size_t n = full < (size_t)cap - 1 ? full : (size_t)cap - 1;
        while (n > 0 && n < full && ((unsigned char)text[n] & 0xC0) == 0x80) n--;
        if (n) memcpy(buf, text, n);
        buf[n] = 0;
        len = (int)full;
    }
    fz_always(ctx) { fz_free(ctx, text); }
    fz_catch(ctx) { SetError(fz_caught_message(ctx)); len = -1; }
    return len;
}

// Recherche avec option "respecter la casse" (matchCase = 1). Memes conventions que SearchPage.
API int SearchPageEx(void* handle, int pageIndex, const char* needleUtf8,
                     float sx, float sy, int rotation, int* outRects, int maxHits, int matchCase)
{
    PdfDoc* d = (PdfDoc*)handle;
    if (!CheckSelParams(d, pageIndex, sx, sy) || !needleUtf8 || !*needleUtf8 || maxHits <= 0) return -1;

    fz_context* ctx = d->ctx;
    fz_quad* quads = (fz_quad*)malloc((size_t)maxHits * sizeof(fz_quad));
    int* marks = (int*)calloc((size_t)maxHits, sizeof(int));
    char* text = NULL;
    int count = -1;
    fz_var(text);
    fz_var(count);
    if (!quads || !marks) { free(quads); free(marks); SetError("Memoire insuffisante"); return -1; }

    fz_try(ctx)
    {
        fz_stext_page* st = GetStext(d, pageIndex);
        fz_matrix ctm; fz_irect bbox;
        ComputeTransformFromRect(st->mediabox, sx, sy, rotation, &ctm, &bbox);

        int n = fz_search_stext_page(ctx, st, needleUtf8, marks, quads, maxHits);

        int kept = 0;
        for (int i = 0; i < n; i++)
        {
            fz_rect r = fz_rect_from_quad(quads[i]);
            if (matchCase)
            {
                // fz_search_stext_page ignore la casse : on verifie le texte exact sous le resultat.
                text = fz_copy_rectangle(ctx, st, fz_expand_rect(r, 0.6f), 0);
                int match = 0;
                if (text)
                {
                    for (char* c = text; *c; c++) if (*c == '\n' || *c == '\r') *c = ' ';
                    match = strstr(text, needleUtf8) != NULL;
                }
                fz_free(ctx, text);
                text = NULL;
                if (!match) continue;
            }
            if (outRects)
            {
                fz_irect ir = fz_round_rect(fz_transform_rect(r, ctm));
                outRects[kept * 4 + 0] = ir.x0; outRects[kept * 4 + 1] = ir.y0;
                outRects[kept * 4 + 2] = ir.x1; outRects[kept * 4 + 3] = ir.y1;
            }
            kept++;
        }
        count = kept;
    }
    fz_always(ctx) { fz_free(ctx, text); }
    fz_catch(ctx) { SetError(fz_caught_message(ctx)); count = -1; }

    free(quads);
    free(marks);
    return count;
}

// -----------------------------------------------------------------------------
//  FreeBuffer : libere un buffer cree par RenderPage / RenderPageDib.
//  (Il faut liberer avec le MEME runtime C que celui qui a alloue : c'est
//  pourquoi la liberation passe par la DLL et non par le C#.)
// -----------------------------------------------------------------------------

// =============================================================================
//  ANNOTATIONS  (port de la logique de SumatraPDF : Annotation.cpp / EditAnnotations.cpp)
//
//  Les annotations d'une page sont numerotees dans l'ordre de MuPDF, en ignorant
//  les liens, les popups et les widgets (formulaires) : meme choix que SumatraPDF.
//  Toutes les coordonnees "page" sont dans l'espace MuPDF de la page (points,
//  origine en haut a gauche), celles "px" sont des pixels pour une echelle donnee.
// =============================================================================

#include <mupdf/pdf.h>

#pragma pack(push, 4)
struct AnnotData
{
    int   type;               // enum pdf_annot_type
    int   flags;
    float x0, y0, x1, y1;     // rectangle (espace page)
    int   hasColor;   float color[3];
    int   hasInterior; float interior[3];
    float opacity;
    float border;     int hasBorder;
    int   quadding;   int hasQuad;
    int   hasDA;      float textSize; float textColor[3];
    int   hasLineEnd; int lineStart; int lineEnd;
    int   hasIcon;    char icon[32];
    int   hasAuthor;  char author[128];
    int   hasLine;    float lx0, ly0, lx1, ly1;
    int   moveable;   int resizable;
    char  font[16];           // police du texte libre : Cour, Helv ou TiRo
    char  contents[32768];       // texte de la note (UTF-8) : assez grand pour ne pas couper une longue note
};
#pragma pack(pop)

// Bits du masque pour AnnotSet
enum
{
    AM_COLOR = 1, AM_INTERIOR = 2, AM_OPACITY = 4, AM_BORDER = 8, AM_CONTENTS = 16,
    AM_ICON = 32, AM_QUADDING = 64, AM_TEXT = 128, AM_LINEEND = 256
};

static bool AnnotListed(int t)
{
    return t != PDF_ANNOT_LINK && t != PDF_ANNOT_POPUP && t != PDF_ANNOT_WIDGET;
}

static bool AnnotMoveable(int t)
{
    switch (t)
    {
    case PDF_ANNOT_TEXT: case PDF_ANNOT_FREE_TEXT: case PDF_ANNOT_SQUARE: case PDF_ANNOT_CIRCLE:
    case PDF_ANNOT_REDACT: case PDF_ANNOT_STAMP: case PDF_ANNOT_CARET: case PDF_ANNOT_FILE_ATTACHMENT:
    case PDF_ANNOT_SOUND: case PDF_ANNOT_MOVIE: case PDF_ANNOT_LINE:
        return true;
    }
    return false;
}

static bool AnnotResizable(int t)
{
    return t != PDF_ANNOT_TEXT && AnnotMoveable(t);
}

static pdf_annot* NthAnnot(fz_context* ctx, pdf_page* pp, int n)
{
    int k = 0;
    for (pdf_annot* a = pdf_first_annot(ctx, pp); a; a = pdf_next_annot(ctx, a))
    {
        if (!AnnotListed((int)pdf_annot_type(ctx, a))) continue;
        if (k == n) return a;
        k++;
    }
    return NULL;
}

static void ColorToRgb(int n, const float* c, float* out)
{
    if (n == 1)      { out[0] = out[1] = out[2] = c[0]; }
    else if (n == 3) { out[0] = c[0]; out[1] = c[1]; out[2] = c[2]; }
    else if (n == 4) { out[0] = (1 - c[0]) * (1 - c[3]); out[1] = (1 - c[1]) * (1 - c[3]); out[2] = (1 - c[2]) * (1 - c[3]); }
    else             { out[0] = out[1] = out[2] = 0; }
}

static void DropStextAndLinks(PdfDoc* d)
{
    fz_drop_stext_page(d->ctx, d->stext);
    d->stext = NULL;
    d->stextIndex = -1;
}

// Ouvre la page en tant que page PDF. Renvoie NULL (avec message) si ce n'est pas un PDF.
static pdf_page* LoadPdfPage(PdfDoc* d, int pageIndex, fz_page** outPage)
{
    *outPage = NULL;
    if (!d || pageIndex < 0 || pageIndex >= d->pageCount) { SetError("Page invalide"); return NULL; }
    fz_context* ctx = d->ctx;
    if (!pdf_specifics(ctx, d->doc)) { SetError("Les annotations ne sont possibles que dans un PDF"); return NULL; }
    fz_page* fp = fz_load_page(ctx, d->doc, pageIndex);
    pdf_page* pp = pdf_page_from_fz_page(ctx, fp);
    if (!pp) { fz_drop_page(ctx, fp); SetError("Page non PDF"); return NULL; }
    *outPage = fp;
    return pp;
}

static void FillAnnotData(fz_context* ctx, pdf_annot* a, AnnotData* o)
{
    memset(o, 0, sizeof(*o));
    int t = (int)pdf_annot_type(ctx, a);
    o->type  = t;
    o->flags = pdf_annot_flags(ctx, a);
    fz_rect r = pdf_bound_annot(ctx, a);
    o->x0 = r.x0; o->y0 = r.y0; o->x1 = r.x1; o->y1 = r.y1;
    o->moveable  = AnnotMoveable(t)  ? 1 : 0;
    o->resizable = AnnotResizable(t) ? 1 : 0;

    float c[4] = {0, 0, 0, 0};
    int n = 0;
    pdf_annot_color(ctx, a, &n, c);
    if (n > 0) { o->hasColor = 1; ColorToRgb(n, c, o->color); }

    if (pdf_annot_has_interior_color(ctx, a))
    {
        n = 0; memset(c, 0, sizeof(c));
        pdf_annot_interior_color(ctx, a, &n, c);
        if (n > 0) { o->hasInterior = 1; ColorToRgb(n, c, o->interior); }
    }
    o->opacity = pdf_annot_opacity(ctx, a);
    if (pdf_annot_has_border(ctx, a)) { o->hasBorder = 1; o->border = pdf_annot_border_width(ctx, a); }
    if (pdf_annot_has_quadding(ctx, a)) { o->hasQuad = 1; o->quadding = pdf_annot_quadding(ctx, a); }
    if (t == PDF_ANNOT_FREE_TEXT && pdf_annot_has_default_appearance(ctx, a))
    {
        const char* font = NULL; float sz = 12; n = 0; memset(c, 0, sizeof(c));
        pdf_annot_default_appearance(ctx, a, &font, &sz, &n, c);
        o->hasDA = 1; o->textSize = sz; ColorToRgb(n, c, o->textColor);
        if (font) { strncpy(o->font, font, sizeof(o->font) - 1); o->font[sizeof(o->font) - 1] = 0; }
    }
    if (pdf_annot_has_line_ending_styles(ctx, a))
    {
        enum pdf_line_ending s = PDF_ANNOT_LE_NONE, e = PDF_ANNOT_LE_NONE;
        pdf_annot_line_ending_styles(ctx, a, &s, &e);
        o->hasLineEnd = 1; o->lineStart = (int)s; o->lineEnd = (int)e;
    }
    if (pdf_annot_has_icon_name(ctx, a))
    {
        const char* ic = pdf_annot_icon_name(ctx, a);
        o->hasIcon = 1;
        if (ic) { strncpy(o->icon, ic, sizeof(o->icon) - 1); o->icon[sizeof(o->icon) - 1] = 0; }
    }
    if (pdf_annot_has_author(ctx, a))
    {
        const char* au = pdf_annot_author(ctx, a);
        o->hasAuthor = 1;
        if (au) { strncpy(o->author, au, sizeof(o->author) - 1); o->author[sizeof(o->author) - 1] = 0; }
    }
    if (t == PDF_ANNOT_LINE && pdf_annot_has_line(ctx, a))
    {
        fz_point p, q; pdf_annot_line(ctx, a, &p, &q);
        o->hasLine = 1; o->lx0 = p.x; o->ly0 = p.y; o->lx1 = q.x; o->ly1 = q.y;
    }
    const char* tx = pdf_annot_contents(ctx, a);
    if (tx) { strncpy(o->contents, tx, sizeof(o->contents) - 1); o->contents[sizeof(o->contents) - 1] = 0; }
}

API int AnnotCount(void* handle, int pageIndex)
{
    PdfDoc* d = (PdfDoc*)handle;
    if (!d) return -1;
    fz_context* ctx = d->ctx;
    fz_page* fp = NULL; int n = -1;
    fz_var(fp); fz_var(n);
    fz_try(ctx)
    {
        pdf_page* pp = LoadPdfPage(d, pageIndex, &fp);
        if (pp) { n = 0; for (pdf_annot* a = pdf_first_annot(ctx, pp); a; a = pdf_next_annot(ctx, a)) if (AnnotListed((int)pdf_annot_type(ctx, a))) n++; }
    }
    fz_always(ctx) { fz_drop_page(ctx, fp); }
    fz_catch(ctx) { SetError(fz_caught_message(ctx)); n = -1; }
    return n;
}

API int AnnotGet(void* handle, int pageIndex, int index, AnnotData* out)
{
    PdfDoc* d = (PdfDoc*)handle;
    if (!d || !out) return 0;
    fz_context* ctx = d->ctx;
    fz_page* fp = NULL; int ok = 0;
    fz_var(fp); fz_var(ok);
    fz_try(ctx)
    {
        pdf_page* pp = LoadPdfPage(d, pageIndex, &fp);
        if (pp) { pdf_annot* a = NthAnnot(ctx, pp, index); if (a) { FillAnnotData(ctx, a, out); ok = 1; } }
    }
    fz_always(ctx) { fz_drop_page(ctx, fp); }
    fz_catch(ctx) { SetError(fz_caught_message(ctx)); ok = 0; }
    return ok;
}

// Rectangles en pixels de toutes les annotations de la page : 5 entiers par annotation
// (type, x0, y0, x1, y1). Renvoie le nombre d'annotations ecrites.
API int AnnotRects(void* handle, int pageIndex, float sx, float sy, int rotation, int* out, int maxN)
{
    PdfDoc* d = (PdfDoc*)handle;
    if (!d || !out || maxN <= 0 || !(sx > 0.0f) || !(sy > 0.0f)) return -1;
    fz_context* ctx = d->ctx;
    fz_page* fp = NULL; int n = -1;
    fz_var(fp); fz_var(n);
    fz_try(ctx)
    {
        pdf_page* pp = LoadPdfPage(d, pageIndex, &fp);
        if (pp)
        {
            fz_matrix ctm; fz_irect bbox;
            ComputeTransformFromRect(fz_bound_page(ctx, fp), sx, sy, rotation, &ctm, &bbox);
            n = 0;
            for (pdf_annot* a = pdf_first_annot(ctx, pp); a && n < maxN; a = pdf_next_annot(ctx, a))
            {
                int t = (int)pdf_annot_type(ctx, a);
                if (!AnnotListed(t)) continue;
                fz_irect ir = fz_round_rect(fz_transform_rect(pdf_bound_annot(ctx, a), ctm));
                out[n * 5 + 0] = t;
                out[n * 5 + 1] = ir.x0; out[n * 5 + 2] = ir.y0; out[n * 5 + 3] = ir.x1; out[n * 5 + 4] = ir.y1;
                n++;
            }
        }
    }
    fz_always(ctx) { fz_drop_page(ctx, fp); }
    fz_catch(ctx) { SetError(fz_caught_message(ctx)); n = -1; }
    return n;
}

static void ApplyAuthorAndDate(fz_context* ctx, pdf_annot* a, const char* author)
{
    pdf_set_annot_modification_date(ctx, a, (int64_t)time(NULL));
    if (author && *author && pdf_annot_has_author(ctx, a))
        pdf_set_annot_author(ctx, a, author);
}

// Cree une annotation "ponctuelle" ou une forme, a la position (x, y) en points page.
// Equivalent de EngineMupdfCreateAnnotation (SumatraPDF) ; les polygones, polylignes et
// traits libres recoivent en plus une geometrie par defaut pour etre visibles.
// Renvoie l'index de la nouvelle annotation (ou -1).
API int AnnotCreate(void* handle, int pageIndex, int type, float sx, float sy, int rotation, float px, float py,
                    const char* author, const char* contents, float textSize)
{
    PdfDoc* d = (PdfDoc*)handle;
    if (!d || !(sx > 0.0f) || !(sy > 0.0f)) return -1;
    fz_context* ctx = d->ctx;
    pdf_document* pdf = pdf_specifics(ctx, d->doc);
    fz_page* fp = NULL; int idx = -1;
    fz_var(fp); fz_var(idx);
    fz_try(ctx)
    {
        pdf_page* pp = LoadPdfPage(d, pageIndex, &fp);
        if (pp && pdf)
        {
            // Point demande (pixels) -> espace page, puis on le garde dans la page (la forme par defaut fait ~130 x 90 points).
            fz_rect pb = fz_bound_page(ctx, fp);
            fz_matrix ctm0; fz_irect bb0;
            ComputeTransformFromRect(pb, sx, sy, rotation, &ctm0, &bb0);
            fz_point pt = fz_transform_point_xy(px, py, fz_invert_matrix(ctm0));
            float x = pt.x, y = pt.y;
            if (x > pb.x1 - 130) x = pb.x1 - 130;
            if (y > pb.y1 - 90)  y = pb.y1 - 90;
            if (x < pb.x0) x = pb.x0;
            if (y < pb.y0) y = pb.y0;

            pdf_annot* a = pdf_create_annot(ctx, pp, (enum pdf_annot_type)type);
            ApplyAuthorAndDate(ctx, a, author);

            switch (type)
            {
            case PDF_ANNOT_TEXT: case PDF_ANNOT_STAMP: case PDF_ANNOT_CARET:
            case PDF_ANNOT_SQUARE: case PDF_ANNOT_CIRCLE: case PDF_ANNOT_FREE_TEXT:
            case PDF_ANNOT_FILE_ATTACHMENT: case PDF_ANNOT_REDACT:
            {
                fz_rect r = pdf_bound_annot(ctx, a);
                float w = r.x1 - r.x0, h = r.y1 - r.y0;
                if (type == PDF_ANNOT_SQUARE || type == PDF_ANNOT_CIRCLE || type == PDF_ANNOT_REDACT) { w = 120; h = 60; }
                else if (type == PDF_ANNOT_FREE_TEXT) { w = 200; h = 40; }
                else if (type == PDF_ANNOT_STAMP) { if (w < 20) w = 160; if (h < 20) h = 60; }
                else if (type == PDF_ANNOT_CARET) { if (w < 5) w = 20; if (h < 5) h = 20; }
                else { if (w < 5) w = 20; if (h < 5) h = 20; }
                fz_rect nr = { x, y, x + w, y + h };
                pdf_set_annot_rect(ctx, a, nr);
                break;
            }
            case PDF_ANNOT_LINE:
            {
                fz_point p = { x, y }, q = { x + 100, y + 50 };
                pdf_set_annot_line(ctx, a, p, q);
                break;
            }
            case PDF_ANNOT_POLYGON:
            {
                fz_point v[3] = { { x + 50, y }, { x + 100, y + 80 }, { x, y + 80 } };
                for (int i = 0; i < 3; i++) pdf_add_annot_vertex(ctx, a, v[i]);
                break;
            }
            case PDF_ANNOT_POLY_LINE:
            {
                fz_point v[4] = { { x, y + 60 }, { x + 40, y }, { x + 80, y + 60 }, { x + 120, y } };
                for (int i = 0; i < 4; i++) pdf_add_annot_vertex(ctx, a, v[i]);
                break;
            }
            case PDF_ANNOT_INK:
            {
                fz_point v[6] = { { x, y + 40 }, { x + 25, y }, { x + 50, y + 40 }, { x + 75, y }, { x + 100, y + 40 }, { x + 125, y } };
                pdf_add_annot_ink_list(ctx, a, 6, v);
                break;
            }
            default: break;
            }

            if (type == PDF_ANNOT_FREE_TEXT)
            {
                float sz = textSize > 0 ? textSize : 12.0f;
                float black[3] = { 0, 0, 0 };
                pdf_set_annot_default_appearance(ctx, a, "Helv", sz, 3, black);
                pdf_set_annot_contents(ctx, a, (contents && *contents) ? contents : "Texte");
            }
            else if (contents && *contents)
                pdf_set_annot_contents(ctx, a, contents);

            pdf_update_annot(ctx, a);

            // index = rang parmi les annotations listees
            int k = 0;
            for (pdf_annot* b = pdf_first_annot(ctx, pp); b; b = pdf_next_annot(ctx, b))
            {
                if (!AnnotListed((int)pdf_annot_type(ctx, b))) continue;
                if (b == a) { idx = k; break; }
                k++;
            }
            DropStextAndLinks(d);
        }
    }
    fz_always(ctx) { fz_drop_page(ctx, fp); }
    fz_catch(ctx) { SetError(fz_caught_message(ctx)); idx = -1; }
    return idx;
}

// Surlignage / soulignement / ondule / barre a partir d'une selection de texte
// (memes arguments que GetSelectionRects). Renvoie l'index ou -1 (-2 = rien de selectionne).
API int AnnotCreateMarkup(void* handle, int pageIndex, int type, float sx, float sy, int rotation,
                          float ax, float ay, float bx, float by, int mode, const char* author)
{
    PdfDoc* d = (PdfDoc*)handle;
    if (!d || !(sx > 0.0f) || !(sy > 0.0f)) return -1;
    if (type != PDF_ANNOT_HIGHLIGHT && type != PDF_ANNOT_UNDERLINE &&
        type != PDF_ANNOT_SQUIGGLY && type != PDF_ANNOT_STRIKE_OUT) { SetError("Type d'annotation invalide"); return -1; }
    fz_context* ctx = d->ctx;
    const int MAXQ = 512;
    fz_quad* quads = (fz_quad*)malloc(sizeof(fz_quad) * MAXQ);
    if (!quads) { SetError("Memoire insuffisante"); return -1; }
    fz_page* fp = NULL; int idx = -1;
    fz_var(fp); fz_var(idx);
    fz_try(ctx)
    {
        fz_stext_page* st = GetStext(d, pageIndex);
        fz_matrix ctm; fz_irect bbox;
        ComputeTransformFromRect(st->mediabox, sx, sy, rotation, &ctm, &bbox);
        fz_matrix inv = fz_invert_matrix(ctm);
        fz_point a0 = fz_transform_point_xy(ax, ay, inv);
        fz_point b0 = fz_transform_point_xy(bx, by, inv);
        if (mode == 1 || mode == 2)
            fz_snap_selection(ctx, st, &a0, &b0, mode == 1 ? FZ_SELECT_WORDS : FZ_SELECT_LINES);
        int n = fz_highlight_selection(ctx, st, a0, b0, quads, MAXQ);
        if (n <= 0) idx = -2;
        else
        {
            // Texte selectionne : devient le contenu (comme SumatraPDF)
            char* text = fz_copy_selection(ctx, st, a0, b0, 0);
            pdf_page* pp = LoadPdfPage(d, pageIndex, &fp);
            if (pp)
            {
                pdf_annot* a = pdf_create_annot(ctx, pp, (enum pdf_annot_type)type);
                ApplyAuthorAndDate(ctx, a, author);
                pdf_clear_annot_quad_points(ctx, a);
                pdf_set_annot_quad_points(ctx, a, n, quads);
                if (text && *text)
                {
                    fz_try(ctx) pdf_set_annot_contents(ctx, a, text);
                    fz_catch(ctx) { /* le texte n'est qu'un plus */ }
                }
                pdf_update_annot(ctx, a);
                int k = 0;
                for (pdf_annot* b = pdf_first_annot(ctx, pp); b; b = pdf_next_annot(ctx, b))
                {
                    if (!AnnotListed((int)pdf_annot_type(ctx, b))) continue;
                    if (b == a) { idx = k; break; }
                    k++;
                }
            }
            fz_free(ctx, text);
        }
    }
    fz_always(ctx) { fz_drop_page(ctx, fp); }
    fz_catch(ctx) { SetError(fz_caught_message(ctx)); idx = -1; }
    free(quads);
    return idx;
}

// Applique les champs de 'in' designes par 'mask'. Renvoie 1 si OK.
API int AnnotSet(void* handle, int pageIndex, int index, const AnnotData* in, int mask)
{
    PdfDoc* d = (PdfDoc*)handle;
    if (!d || !in) return 0;
    fz_context* ctx = d->ctx;
    fz_page* fp = NULL; int ok = 0;
    fz_var(fp); fz_var(ok);
    fz_try(ctx)
    {
        pdf_page* pp = LoadPdfPage(d, pageIndex, &fp);
        pdf_annot* a = pp ? NthAnnot(ctx, pp, index) : NULL;
        if (a)
        {
            int t = (int)pdf_annot_type(ctx, a);
            if (mask & AM_COLOR)
            {
                if (in->hasColor) pdf_set_annot_color(ctx, a, 3, in->color);
                else              pdf_set_annot_color(ctx, a, 0, in->color);
            }
            if ((mask & AM_INTERIOR) && pdf_annot_has_interior_color(ctx, a))
            {
                if (in->hasInterior) pdf_set_annot_interior_color(ctx, a, 3, in->interior);
                else                 pdf_set_annot_interior_color(ctx, a, 0, in->interior);
            }
            if (mask & AM_OPACITY)
            {
                float o = in->opacity; if (o < 0) o = 0; if (o > 1) o = 1;
                pdf_set_annot_opacity(ctx, a, o);
            }
            if ((mask & AM_BORDER) && pdf_annot_has_border(ctx, a))
                pdf_set_annot_border_width(ctx, a, in->border < 0 ? 0 : in->border);
            if (mask & AM_CONTENTS)
                pdf_set_annot_contents(ctx, a, in->contents);
            if ((mask & AM_ICON) && pdf_annot_has_icon_name(ctx, a) && in->icon[0])
                pdf_set_annot_icon_name(ctx, a, in->icon);
            if ((mask & AM_QUADDING) && pdf_annot_has_quadding(ctx, a))
                pdf_set_annot_quadding(ctx, a, in->quadding);
            if ((mask & AM_TEXT) && t == PDF_ANNOT_FREE_TEXT)
            {
                const char* font = NULL; float sz = 12; int n = 0; float c[4] = { 0, 0, 0, 0 };
                if (pdf_annot_has_default_appearance(ctx, a)) pdf_annot_default_appearance(ctx, a, &font, &sz, &n, c);
                if (in->font[0]) font = in->font;
                if (!font || !*font) font = "Helv";
                float sz2 = in->textSize > 0 ? in->textSize : sz;
                pdf_set_annot_default_appearance(ctx, a, font, sz2, 3, in->textColor);
            }
            if ((mask & AM_LINEEND) && pdf_annot_has_line_ending_styles(ctx, a))
                pdf_set_annot_line_ending_styles(ctx, a, (enum pdf_line_ending)in->lineStart, (enum pdf_line_ending)in->lineEnd);

            pdf_set_annot_modification_date(ctx, a, (int64_t)time(NULL));
            pdf_update_annot(ctx, a);
            ok = 1;
        }
        else SetError("Annotation introuvable");
    }
    fz_always(ctx) { fz_drop_page(ctx, fp); }
    fz_catch(ctx) { SetError(fz_caught_message(ctx)); ok = 0; }
    return ok;
}

// Deplace / redimensionne une annotation : nouveau rectangle en PIXELS.
// (Seuls les types deplacables le sont, comme dans SumatraPDF.)
API int AnnotSetRectPx(void* handle, int pageIndex, int index, float sx, float sy, int rotation,
                       float px0, float py0, float px1, float py1)
{
    PdfDoc* d = (PdfDoc*)handle;
    if (!d || !(sx > 0.0f) || !(sy > 0.0f)) return 0;
    fz_context* ctx = d->ctx;
    fz_page* fp = NULL; int ok = 0;
    fz_var(fp); fz_var(ok);
    fz_try(ctx)
    {
        pdf_page* pp = LoadPdfPage(d, pageIndex, &fp);
        pdf_annot* a = pp ? NthAnnot(ctx, pp, index) : NULL;
        if (a && AnnotMoveable((int)pdf_annot_type(ctx, a)))
        {
            fz_matrix ctm; fz_irect bbox;
            ComputeTransformFromRect(fz_bound_page(ctx, fp), sx, sy, rotation, &ctm, &bbox);
            fz_matrix inv = fz_invert_matrix(ctm);
            fz_rect pr = { px0, py0, px1, py1 };
            fz_rect nr = fz_transform_rect(pr, inv);
            if (nr.x1 - nr.x0 < 4) nr.x1 = nr.x0 + 4;
            if (nr.y1 - nr.y0 < 4) nr.y1 = nr.y0 + 4;

            int t = (int)pdf_annot_type(ctx, a);
            if (t == PDF_ANNOT_LINE && pdf_annot_has_line(ctx, a))
            {
                // On garde la direction du trait : les extremites sont reportees dans le nouveau rectangle.
                fz_rect old = pdf_bound_annot(ctx, a);
                fz_point p, q; pdf_annot_line(ctx, a, &p, &q);
                float ow = old.x1 - old.x0, oh = old.y1 - old.y0;
                if (ow < 1) ow = 1; if (oh < 1) oh = 1;
                float nw = nr.x1 - nr.x0, nh = nr.y1 - nr.y0;
                fz_point p2 = { nr.x0 + (p.x - old.x0) / ow * nw, nr.y0 + (p.y - old.y0) / oh * nh };
                fz_point q2 = { nr.x0 + (q.x - old.x0) / ow * nw, nr.y0 + (q.y - old.y0) / oh * nh };
                pdf_set_annot_line(ctx, a, p2, q2);
            }
            else
                pdf_set_annot_rect(ctx, a, nr);

            pdf_set_annot_modification_date(ctx, a, (int64_t)time(NULL));
            pdf_update_annot(ctx, a);
            ok = 1;
        }
        else SetError("Cette annotation ne peut pas etre deplacee");
    }
    fz_always(ctx) { fz_drop_page(ctx, fp); }
    fz_catch(ctx) { SetError(fz_caught_message(ctx)); ok = 0; }
    return ok;
}

API int AnnotDelete(void* handle, int pageIndex, int index)
{
    PdfDoc* d = (PdfDoc*)handle;
    if (!d) return 0;
    fz_context* ctx = d->ctx;
    fz_page* fp = NULL; int ok = 0;
    fz_var(fp); fz_var(ok);
    fz_try(ctx)
    {
        pdf_page* pp = LoadPdfPage(d, pageIndex, &fp);
        pdf_annot* a = pp ? NthAnnot(ctx, pp, index) : NULL;
        if (a) { pdf_delete_annot(ctx, pp, a); ok = 1; DropStextAndLinks(d); }
        else SetError("Annotation introuvable");
    }
    fz_always(ctx) { fz_drop_page(ctx, fp); }
    fz_catch(ctx) { SetError(fz_caught_message(ctx)); ok = 0; }
    return ok;
}

API void SetHideAnnots(void* handle, int hide)
{
    PdfDoc* d = (PdfDoc*)handle;
    if (d) d->hideAnnots = hide ? 1 : 0;
}

API int DocHasUnsavedChanges(void* handle)
{
    PdfDoc* d = (PdfDoc*)handle;
    if (!d) return 0;
    fz_context* ctx = d->ctx;
    int r = 0;
    fz_var(r);
    fz_try(ctx)
    {
        pdf_document* pdf = pdf_specifics(ctx, d->doc);
        r = pdf ? pdf_has_unsaved_changes(ctx, pdf) : 0;
    }
    fz_catch(ctx) { r = 0; }
    return r;
}

// Enregistre le document. incremental = 1 : ajoute les modifications a la fin du fichier
// (seulement si c'est le fichier d'origine et que MuPDF le permet). Sinon ecriture complete
// dans 'pathW' (qui doit etre un AUTRE fichier que celui ouvert).
// Renvoie 1 si OK. Si incremental est demande mais impossible : renvoie -2 (l'appelant fait "Enregistrer sous").
API int DocSave(void* handle, const wchar_t* pathW, int incremental)
{
    PdfDoc* d = (PdfDoc*)handle;
    if (!d || !pathW) return 0;
    fz_context* ctx = d->ctx;
    pdf_document* pdf = pdf_specifics(ctx, d->doc);
    if (!pdf) { SetError("Enregistrement possible uniquement pour un PDF"); return 0; }

    int len = WideCharToMultiByte(CP_UTF8, 0, pathW, -1, NULL, 0, NULL, NULL);
    if (len <= 0) { SetError("Chemin invalide"); return 0; }
    char* path = (char*)malloc((size_t)len);
    if (!path) { SetError("Memoire insuffisante"); return 0; }
    WideCharToMultiByte(CP_UTF8, 0, pathW, -1, path, len, NULL, NULL);

    int ok = 0;
    fz_var(ok);
    fz_try(ctx)
    {
        pdf_write_options opts = pdf_default_write_options;
        if (incremental)
        {
            if (!pdf_can_be_saved_incrementally(ctx, pdf)) ok = -2;
            else { opts.do_incremental = 1; pdf_save_document(ctx, pdf, path, &opts); ok = 1; }
        }
        else
        {
            opts.do_garbage = 1;
            opts.do_compress = 1;
            pdf_save_document(ctx, pdf, path, &opts);
            ok = 1;
        }
    }
    fz_catch(ctx) { SetError(fz_caught_message(ctx)); ok = 0; }
    free(path);
    return ok;
}

API void FreeBuffer(uint8_t* buffer)
{
    free(buffer);
}

// -----------------------------------------------------------------------------
//  TrimMemory : vide le cache MuPDF du document (images decodees, polices, glyphes) et rend le tas au systeme.
//  A appeler quand on ne lit plus (le cache se reconstruit tout seul au rendu suivant). L'appelant garantit qu'aucun autre appel n'est en cours.
// -----------------------------------------------------------------------------
API void TrimMemory(void* handle)
{
    PdfDoc* d = (PdfDoc*)handle;
    if (!d || !d->ctx) return;
    fz_try(d->ctx)
    {
        DropDisplayLists(d);
        fz_empty_store(d->ctx);
        fz_purge_glyph_cache(d->ctx);
    }
    fz_catch(d->ctx) {}
#ifdef _WIN32
    _heapmin();
#endif
}

// -----------------------------------------------------------------------------
//  CloseDoc : ferme le document, puis le contexte (dans cet ordre).
// -----------------------------------------------------------------------------
API void CloseDoc(void* handle)
{
    PdfDoc* d = (PdfDoc*)handle;
    if (!d) return;

    for (int i = 0; i < d->outlineCount; i++)
        free(d->outline[i].title);
    free(d->outline);

    for (int i = 0; i < d->linkCount; i++)
        free(d->links[i].uri);
    free(d->links);

    DropDisplayLists(d);
    for (int i = 0; i < BAND_CTX; i++) if (d->bandCtx[i]) fz_drop_context(d->bandCtx[i]);
    fz_drop_stext_page(d->ctx, d->stext);
    fz_drop_document(d->ctx, d->doc);
    fz_drop_context(d->ctx);
    free(d);
}
