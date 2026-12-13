# Features

Scandium reproduces the reading logic of **SumatraPDF 3.6.1** on top of **MuPDF 1.28.7**, with a Windows 11 (Fluent) interface.

## Display
- Single page, two pages, book (cover alone), each continuous or not; right-to-left reading (manga, comics).
- Zoom from 8.33 % to 6400 %; fit page, fit width, fit content (white margins trimmed); same zoom steps as SumatraPDF (Ctrl +/-).
- Ctrl + wheel: continuous zoom around the cursor. Rotation in 90° steps.
- Colors: normal, inverted (night reading), sepia.
- Presentation mode (F5) with white (W) / black (.) screen; full screen (F11).
- Region rendering: only the visible part of a page is drawn (low memory use).

## Navigation
- Next / previous / first / last page, go to page (Ctrl+G), back / forward between positions (Alt+Left / Alt+Right).
- Keyboard scrolling (J K H L, arrows, half page, screen); in non-continuous mode the wheel turns the page at the edge, like SumatraPDF.
- Internal and web links (http, https, mailto only); show links; copy a link address.

## Selection, search, copy
- Text selection across several pages (double click = word, triple click = line); Ctrl + drag selects a rectangle (copies text and image).
- Search (Ctrl+F, F3 / Shift+F3) with case sensitivity; results highlighted on all pages.

## Documents
- Tabs (reorder, reopen closed tab, next / previous file in the folder), home page with recent files and favorites.
- Side panel (F12): outline, thumbnails, favorites. Favorites per page (Ctrl+B).
- Resume reading: page, position, zoom, layout and rotation are remembered for each file; open tabs are restored at startup.
- Automatic reload when the file changes; password prompt for protected PDFs; document properties (Ctrl+D).
- Annotations: highlight, underline, strike-out, notes, stamps and more; save with Ctrl+S.
- Printing (Ctrl+P) through Windows GDI: printer and driver preferences, paper size, page ranges, even / odd pages, copies, duplex, several pages per sheet.
- Command line: `Scandium file.pdf -page 12 -zoom fitwidth -view book -presentation -fullscreen -invert-colors`.

## Interface
- Windows 11 Fluent look, Mica backdrop, light / dark theme (follows Windows), command palette (Ctrl+K).
- Interface in French, English, Spanish and German.
