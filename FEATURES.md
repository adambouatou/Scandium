# Features

Scandium reproduces the reading logic of **SumatraPDF 3.6.1** on top of **MuPDF 1.28.7**, with a Windows 11 (Fluent) interface.

## Display
- Single page, two pages, book (cover alone), each continuous or not; right-to-left reading (manga, comics).
- Zoom from 8.33 % to 6400 %; fit page, fit width, fit content (white margins trimmed); same zoom steps as SumatraPDF (Ctrl +/-).
- Ctrl + wheel: continuous zoom around the cursor. Rotation in 90° steps.
- Colors: normal, inverted (night reading), sepia.
- Presentation mode (F5) with white (W) / black (.) screen; full screen (F11).
- Tiled rendering like SumatraPDF: pages are drawn in screen-sized tiles, and the images of pages that are neither visible nor adjacent are released at once. The process memory is never forced out (no working-set trimming).

## Navigation
- Next / previous / first / last page, go to page (Ctrl+G), back / forward between positions (Alt+Left / Alt+Right).
- Keyboard scrolling (J K H L, arrows, half page, screen); in non-continuous mode the wheel turns the page at the edge, like SumatraPDF.
- Internal and web links (http, https, mailto only); show links; copy a link address.

## Selection, search, copy
- Text selection across several pages (double click = word, triple click = line); Ctrl + drag selects a rectangle (copies text and image).
- Search (Ctrl+F, F3 / Shift+F3) with case sensitivity; results highlighted on all pages.

## Documents
- Tabs (reorder, reopen closed tab, next / previous file in the folder), home page with recent files and favorites.
- Setting "Open in a new tab": on, a file opens in a new tab (a file launched from File Explorer joins the open window); off, in a new window. Several files opened at once from File Explorer end up as tabs of a single window.
- Side panel (F12): outline and thumbnails. The outline follows the current page (SumatraPDF logic), keeps its expanded / collapsed state per document, wraps long titles and goes to the position of each entry on its page. Favorites (Ctrl+B) are on the home page.
- Resume reading: page, position, zoom, layout and rotation are remembered for each file; open tabs are restored at startup.
- Automatic reload when the file changes; password prompt for protected PDFs; document properties (Ctrl+D).
- Annotations: highlight, underline, strike-out, notes, stamps and more; save with Ctrl+S.
- Printing (Ctrl+P) through Windows GDI: printer and driver preferences, paper size, page ranges, even / odd pages, copies, duplex, several pages per sheet.
- Command line: `Scandium file.pdf -page 12 -zoom fitwidth -view book -presentation -fullscreen -invert-colors`.

## Interface
- Windows 11 Fluent look, Mica backdrop, light / dark theme (follows Windows), command palette (Ctrl+K).
- Interface in 13 languages (fr, en, es, de, pt, it, nl, ru, tr, ar with right-to-left layout, zh, ja, ko); untranslated sentences fall back to English.
- Text search is case-insensitive for accented, Cyrillic and Greek letters too (case variants are searched on top of MuPDF, which only folds ASCII); selection and copy use MuPDF Unicode text (Arabic, CJK, Cyrillic). Mixed-script documents: Arabic is searched in its shaped (presentation) forms and merged into one hit per word, Hebrew likewise, Greek final sigma, Turkish dotted/dotless I, decomposed accents and fi/fl ligatures are tried too; copied Arabic presentation forms are turned back into normal letters. Select all and multi-page selections cover the whole text of each page (two columns, unequal columns, rotated pages): MuPDF's corner-to-corner selection can skip a column or return nothing, so Scandium finds the real start/end of each page's text.
- Known engine limits (MuPDF, not rebuilt here): double-click on Arabic/Hebrew words, and text mixing left-to-right and right-to-left on one line, can select the neighbouring word.
