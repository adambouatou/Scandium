// =============================================================================
//  UiIcons.cs  -  GENERE par gfx/Generate-UiIcons.py : ne pas modifier a la main.
//  Icones de l'interface : Fluent UI System Icons (Microsoft), licence MIT (voir gfx/ui-icons/LICENSE.txt).
//  Un seul jeu, un seul style (contour 1 px sur grille 20) : PathIcon suit la couleur du bouton (survol, actif, desactive, clair / sombre).
// =============================================================================
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;

namespace Scandium;

internal static class UiIcons
{
    /// <summary>panel_left_20_regular (grille 20)</summary>
    public const string PanelLeft = "F1 M15 4a3 3 0 0 1 3 3v6a3 3 0 0 1 -3 3H5a3 3 0 0 1 -3 -3V7a3 3 0 0 1 3 -3ZM8.5 15H15a2 2 0 0 0 2 -2V7a2 2 0 0 0 -2 -2H8.5ZM5 5a2 2 0 0 0 -2 2v6c0 1.1 0.9 2 2 2h2.5V5Z";
    /// <summary>folder_open_20_regular (grille 20)</summary>
    public const string FolderOpen = "F1 M3 5.5v6.6l1.5 -2.6A3 3 0 0 1 7.1 8H15v-0.5c0 -0.83 -0.67 -1.5 -1.5 -1.5h-4a0.5 0.5 0 0 1 -0.35 -0.15l-1.71 -1.7A0.5 0.5 0 0 0 7.09 4H4.5C3.67 4 3 4.67 3 5.5m1.28 10.48l0.22 0.02h9.4a2 2 0 0 0 1.73 -1l2.17 -3.75A1.5 1.5 0 0 0 16.5 9H7.1a2 2 0 0 0 -1.73 1L3.2 13.75a1.5 1.5 0 0 0 1.08 2.23M2 14.46V5.5A2.5 2.5 0 0 1 4.5 3h2.59c0.4 0 0.78 0.16 1.06 0.44L9.7 5h3.79A2.5 2.5 0 0 1 16 7.5V8h0.5a2.5 2.5 0 0 1 2.16 3.75L16.5 15.5a3 3 0 0 1 -2.6 1.5H4.5a2.5 2.5 0 0 1 -1.62 -0.6A2.5 2.5 0 0 1 2 14.46";
    /// <summary>previous_20_regular (grille 20)</summary>
    public const string First = "F1 M3 3.5a0.5 0.5 0 0 1 1 0v13a0.5 0.5 0 0 1 -1 0Zm14 0.75c0 -1 -1.12 -1.6 -1.95 -1.04l-8.5 5.71c-0.73 0.5 -0.73 1.57 0 2.07l8.5 5.8c0.83 0.56 1.95 -0.03 1.95 -1.04Zm-1.39 -0.2c0.17 -0.12 0.39 0 0.39 0.2v11.5c0 0.2 -0.22 0.32 -0.4 0.2l-8.49 -5.78a0.25 0.25 0 0 1 0 -0.42Z";
    /// <summary>next_20_regular (grille 20)</summary>
    public const string Last = "F1 M17 3.5a0.5 0.5 0 0 0 -1 0v13a0.5 0.5 0 1 0 1 0ZM3 4.25c0 -1 1.12 -1.6 1.95 -1.04l8.5 5.71c0.73 0.5 0.73 1.57 0 2.07l-8.5 5.8A1.25 1.25 0 0 1 3 15.75Zm1.39 -0.2a0.25 0.25 0 0 0 -0.39 0.2v11.5c0 0.2 0.23 0.32 0.4 0.2l8.49 -5.78a0.25 0.25 0 0 0 0 -0.42Z";
    /// <summary>chevron_left_20_regular (grille 20)</summary>
    public const string ChevronLeft = "F1 M12.35 15.85a0.5 0.5 0 0 1 -0.7 0L6.16 10.4a0.55 0.55 0 0 1 0 -0.78l5.49 -5.46a0.5 0.5 0 1 1 0.7 0.7L7.2 10l5.16 5.15c0.2 0.2 0.2 0.5 0 0.7";
    /// <summary>chevron_right_20_regular (grille 20)</summary>
    public const string ChevronRight = "F1 M7.65 4.15c0.2 -0.2 0.5 -0.2 0.7 0l5.49 5.46c0.21 0.22 0.21 0.57 0 0.78l-5.49 5.47a0.5 0.5 0 0 1 -0.7 -0.71L12.8 10L7.65 4.85a0.5 0.5 0 0 1 0 -0.7";
    /// <summary>chevron_up_20_regular (grille 20)</summary>
    public const string ChevronUp = "F1 M4.15 12.35a0.5 0.5 0 0 1 0 -0.7L9.6 6.16a0.55 0.55 0 0 1 0.78 0l5.47 5.49a0.5 0.5 0 0 1 -0.71 0.7L10 7.2l-5.15 5.16a0.5 0.5 0 0 1 -0.7 0";
    /// <summary>chevron_down_20_regular (grille 20)</summary>
    public const string ChevronDown = "F1 M15.85 7.65c0.2 0.2 0.2 0.5 0 0.7l-5.46 5.49a0.55 0.55 0 0 1 -0.78 0L4.15 8.35a0.5 0.5 0 1 1 0.7 -0.7L10 12.8l5.15 -5.16c0.2 -0.2 0.5 -0.2 0.7 0";
    /// <summary>chevron_left_12_regular (grille 12)</summary>
    public const string ChevronLeftSmall = "F1 M7.35 2.15c0.2 0.2 0.2 0.5 0 0.7L4.21 6l3.14 3.15a0.5 0.5 0 1 1 -0.7 0.7l-3.5 -3.5a0.5 0.5 0 0 1 0 -0.7l3.5 -3.5c0.2 -0.2 0.5 -0.2 0.7 0";
    /// <summary>chevron_right_12_regular (grille 12)</summary>
    public const string ChevronRightSmall = "F1 M4.65 2.15a0.5 0.5 0 0 0 0 0.7L7.79 6L4.65 9.15a0.5 0.5 0 1 0 0.7 0.7l3.5 -3.5a0.5 0.5 0 0 0 0 -0.7l-3.5 -3.5a0.5 0.5 0 0 0 -0.7 0";
    /// <summary>chevron_down_12_regular (grille 12)</summary>
    public const string ChevronDownSmall = "F1 M2.15 4.65c0.2 -0.2 0.5 -0.2 0.7 0L6 7.79l3.15 -3.14a0.5 0.5 0 1 1 0.7 0.7l-3.5 3.5a0.5 0.5 0 0 1 -0.7 0l-3.5 -3.5a0.5 0.5 0 0 1 0 -0.7";
    /// <summary>zoom_in_20_regular (grille 20)</summary>
    public const string ZoomIn = "F1 M8.5 5.5c0.28 0 0.5 0.22 0.5 0.5v2h2a0.5 0.5 0 0 1 0 1H9v2a0.5 0.5 0 0 1 -1 0V9H6a0.5 0.5 0 0 1 0 -1h2V6c0 -0.28 0.22 -0.5 0.5 -0.5m0 -3.5a6.5 6.5 0 0 1 4.94 10.73l3.41 3.42a0.5 0.5 0 0 1 -0.63 0.76l-0.07 -0.06l-3.42 -3.41A6.5 6.5 0 1 1 8.5 2m0 1a5.5 5.5 0 1 0 0 11a5.5 5.5 0 0 0 0 -11";
    /// <summary>zoom_out_20_regular (grille 20)</summary>
    public const string ZoomOut = "F1 M11 8a0.5 0.5 0 0 1 0 1H6a0.5 0.5 0 0 1 0 -1ZM8.5 2a6.5 6.5 0 0 1 4.94 10.73l3.41 3.42a0.5 0.5 0 0 1 -0.63 0.76l-0.07 -0.06l-3.42 -3.41A6.5 6.5 0 1 1 8.5 2m0 1a5.5 5.5 0 1 0 0 11a5.5 5.5 0 0 0 0 -11";
    /// <summary>book_open_20_regular (grille 20)</summary>
    public const string BookOpen = "F1 M10 16c-0.46 0.6 -1.18 1 -2 1H3.5A1.5 1.5 0 0 1 2 15.5v-11C2 3.67 2.67 3 3.5 3H8c0.82 0 1.54 0.4 2 1c0.46 -0.6 1.18 -1 2 -1h4.5c0.83 0 1.5 0.67 1.5 1.5v11c0 0.83 -0.67 1.5 -1.5 1.5H12a2.5 2.5 0 0 1 -2 -1M3 4.5v11c0 0.28 0.22 0.5 0.5 0.5H8c0.83 0 1.5 -0.67 1.5 -1.5v-9C9.5 4.67 8.83 4 8 4H3.5a0.5 0.5 0 0 0 -0.5 0.5m7.5 10c0 0.83 0.67 1.5 1.5 1.5h4.5a0.5 0.5 0 0 0 0.5 -0.5v-11a0.5 0.5 0 0 0 -0.5 -0.5H12c-0.83 0 -1.5 0.67 -1.5 1.5Z";
    /// <summary>arrow_autofit_width_20_regular (grille 20)</summary>
    public const string FitWidth = "F1 M16.37 15l-1.18 1.14a0.5 0.5 0 1 0 0.7 0.72l1.88 -1.82c0.3 -0.3 0.3 -0.78 0 -1.08l-1.88 -1.82a0.5 0.5 0 1 0 -0.7 0.72L16.38 14H12.5a0.5 0.5 0 1 0 0 1ZM15 3a2 2 0 0 1 2 2v4.5a0.5 0.5 0 0 1 -1 0V5a1 1 0 0 0 -1 -1H5a1 1 0 0 0 -1 1v4.5a0.5 0.5 0 0 1 -1 0V5c0 -1.1 0.9 -2 2 -2ZM4.81 16.14L3.63 15H7.5a0.5 0.5 0 1 0 0 -1H3.63l1.18 -1.14a0.5 0.5 0 0 0 -0.7 -0.72l-1.88 1.82c-0.3 0.3 -0.3 0.79 0 1.08l1.89 1.82a0.5 0.5 0 1 0 0.69 -0.72";
    /// <summary>page_fit_20_regular (grille 20)</summary>
    public const string FitPage = "F1 M5.5 6C4.67 6 4 6.67 4 7.5v1a0.5 0.5 0 0 0 1 0v-1c0 -0.28 0.22 -0.5 0.5 -0.5h1a0.5 0.5 0 0 0 0 -1Zm8 0a0.5 0.5 0 0 0 0 1h1c0.28 0 0.5 0.22 0.5 0.5v1a0.5 0.5 0 0 0 1 0v-1c0 -0.83 -0.67 -1.5 -1.5 -1.5ZM5 11.5a0.5 0.5 0 0 0 -1 0v1c0 0.83 0.67 1.5 1.5 1.5h1a0.5 0.5 0 0 0 0 -1h-1a0.5 0.5 0 0 1 -0.5 -0.5Zm11 0a0.5 0.5 0 0 0 -1 0v1a0.5 0.5 0 0 1 -0.5 0.5h-1a0.5 0.5 0 0 0 0 1h1c0.83 0 1.5 -0.67 1.5 -1.5ZM2 6c0 -1.1 0.9 -2 2 -2h12a2 2 0 0 1 2 2v8a2 2 0 0 1 -2 2H4a2 2 0 0 1 -2 -2Zm1 0v8a1 1 0 0 0 1 1h12a1 1 0 0 0 1 -1V6a1 1 0 0 0 -1 -1H4a1 1 0 0 0 -1 1m2.5 0C4.67 6 4 6.67 4 7.5v1a0.5 0.5 0 0 0 1 0v-1c0 -0.28 0.22 -0.5 0.5 -0.5h1a0.5 0.5 0 0 0 0 -1ZM5 11.5a0.5 0.5 0 0 0 -1 0v1c0 0.83 0.67 1.5 1.5 1.5h1a0.5 0.5 0 0 0 0 -1h-1a0.5 0.5 0 0 1 -0.5 -0.5Z";
    /// <summary>arrow_rotate_clockwise_20_regular (grille 20)</summary>
    public const string Rotate = "F1 M10 3a7 7 0 0 1 3.6 13H16a0.5 0.5 0 0 1 0 1h-3.5a0.5 0.5 0 0 1 -0.5 -0.5V13a0.5 0.5 0 0 1 1 0v2.2A6 6 0 1 0 4 10a0.5 0.5 0 0 1 -1 0a7 7 0 0 1 7 -7m0 5a2 2 0 1 1 0 4a2 2 0 0 1 0 -4m0 1a1 1 0 1 0 0 2a1 1 0 0 0 0 -2";
    /// <summary>dark_theme_20_regular (grille 20)</summary>
    public const string Colors = "F1 M10 3a7 7 0 1 1 0 14Zm0 -1a8 8 0 1 0 0 16a8 8 0 0 0 0 -16";
    /// <summary>edit_20_regular (grille 20)</summary>
    public const string Annotate = "F1 M17.18 2.93a2.97 2.97 0 0 0 -4.26 -0.06l-9.37 9.38q-0.5 0.5 -0.66 1.2l-0.88 3.94a0.5 0.5 0 0 0 0.6 0.6l3.93 -0.87c0.46 -0.1 0.9 -0.34 1.23 -0.68l9.36 -9.36a2.97 2.97 0 0 0 0.05 -4.15m-3.55 0.65a1.97 1.97 0 1 1 2.8 2.8l-0.68 0.66l-2.8 -2.79Zm-1.38 1.38l2.8 2.8l-7.99 7.97q-0.31 0.31 -0.74 0.41l-3.16 0.7l0.7 -3.18q0.1 -0.41 0.4 -0.7Z";
    /// <summary>full_screen_maximize_20_regular (grille 20)</summary>
    public const string FullScreen = "F1 M3 5c0 -1.1 0.9 -2 2 -2h2a0.5 0.5 0 0 1 0 1H5a1 1 0 0 0 -1 1v2a0.5 0.5 0 0 1 -1 0Zm9.5 -1.5c0 -0.28 0.22 -0.5 0.5 -0.5h2a2 2 0 0 1 2 2v2a0.5 0.5 0 0 1 -1 0V5a1 1 0 0 0 -1 -1h-2a0.5 0.5 0 0 1 -0.5 -0.5m-9 9c0.28 0 0.5 0.22 0.5 0.5v2a1 1 0 0 0 1 1h2a0.5 0.5 0 0 1 0 1H5a2 2 0 0 1 -2 -2v-2c0 -0.28 0.22 -0.5 0.5 -0.5m13 0c0.28 0 0.5 0.22 0.5 0.5v2a2 2 0 0 1 -2 2h-2a0.5 0.5 0 0 1 0 -1h2a1 1 0 0 0 1 -1v-2c0 -0.28 0.22 -0.5 0.5 -0.5";
    /// <summary>bookmark_20_regular (grille 20)</summary>
    public const string Bookmark = "F1 M4 4.5A2.5 2.5 0 0 1 6.5 2h7A2.5 2.5 0 0 1 16 4.5v13a0.5 0.5 0 0 1 -0.8 0.4L10 14.12L4.8 17.9a0.5 0.5 0 0 1 -0.8 -0.4ZM6.5 3C5.67 3 5 3.67 5 4.5v12.02l4.7 -3.42a0.5 0.5 0 0 1 0.6 0l4.7 3.42V4.5c0 -0.83 -0.67 -1.5 -1.5 -1.5Z";
    /// <summary>bookmark_20_filled (grille 20)</summary>
    public const string BookmarkFilled = "F1 M4 4.5A2.5 2.5 0 0 1 6.5 2h7A2.5 2.5 0 0 1 16 4.5v13a0.5 0.5 0 0 1 -0.8 0.4L10 14.12L4.8 17.9a0.5 0.5 0 0 1 -0.8 -0.4Z";
    /// <summary>print_20_regular (grille 20)</summary>
    public const string Print = "F1 M5 4.5C5 3.67 5.67 3 6.5 3h7c0.83 0 1.5 0.67 1.5 1.5V5h0.5A2.5 2.5 0 0 1 18 7.5v5c0 0.83 -0.67 1.5 -1.5 1.5H15v1.5c0 0.83 -0.67 1.5 -1.5 1.5h-7A1.5 1.5 0 0 1 5 15.5V14H3.5A1.5 1.5 0 0 1 2 12.5v-5A2.5 2.5 0 0 1 4.5 5H5ZM6 5h8v-0.5a0.5 0.5 0 0 0 -0.5 -0.5h-7a0.5 0.5 0 0 0 -0.5 0.5Zm-1 8v-1.5c0 -0.83 0.67 -1.5 1.5 -1.5h7c0.83 0 1.5 0.67 1.5 1.5V13h1.5a0.5 0.5 0 0 0 0.5 -0.5v-5c0 -0.83 -0.67 -1.5 -1.5 -1.5h-11C3.67 6 3 6.67 3 7.5v5c0 0.28 0.22 0.5 0.5 0.5Zm1.5 -2a0.5 0.5 0 0 0 -0.5 0.5v4c0 0.28 0.22 0.5 0.5 0.5h7a0.5 0.5 0 0 0 0.5 -0.5v-4a0.5 0.5 0 0 0 -0.5 -0.5Z";
    /// <summary>more_horizontal_20_regular (grille 20)</summary>
    public const string More = "F1 M6.25 10a1.25 1.25 0 1 1 -2.5 0a1.25 1.25 0 0 1 2.5 0m5 0a1.25 1.25 0 1 1 -2.5 0a1.25 1.25 0 0 1 2.5 0M15 11.25a1.25 1.25 0 1 0 0 -2.5a1.25 1.25 0 0 0 0 2.5";
    /// <summary>line_horizontal_3_20_regular (grille 20)</summary>
    public const string Menu = "F1 M2 4.5c0 -0.28 0.22 -0.5 0.5 -0.5h15a0.5 0.5 0 0 1 0 1h-15a0.5 0.5 0 0 1 -0.5 -0.5m0 5c0 -0.28 0.22 -0.5 0.5 -0.5h15a0.5 0.5 0 0 1 0 1h-15a0.5 0.5 0 0 1 -0.5 -0.5m0.5 4.5a0.5 0.5 0 0 0 0 1h15a0.5 0.5 0 0 0 0 -1Z";
    /// <summary>home_20_regular (grille 20)</summary>
    public const string Home = "F1 M9 2.39a1.5 1.5 0 0 1 2 0l5.5 4.94c0.32 0.28 0.5 0.69 0.5 1.12v7.05c0 0.83 -0.67 1.5 -1.5 1.5H13a1.5 1.5 0 0 1 -1.5 -1.5V12a0.5 0.5 0 0 0 -0.5 -0.5H9a0.5 0.5 0 0 0 -0.5 0.5v3.5c0 0.83 -0.67 1.5 -1.5 1.5H4.5A1.5 1.5 0 0 1 3 15.5V8.45c0 -0.43 0.18 -0.84 0.5 -1.12Zm1.33 0.74a0.5 0.5 0 0 0 -0.66 0l-5.5 4.94a0.5 0.5 0 0 0 -0.17 0.38v7.05c0 0.28 0.22 0.5 0.5 0.5H7a0.5 0.5 0 0 0 0.5 -0.5V12c0 -0.83 0.67 -1.5 1.5 -1.5h2c0.83 0 1.5 0.67 1.5 1.5v3.5c0 0.28 0.22 0.5 0.5 0.5h2.5a0.5 0.5 0 0 0 0.5 -0.5V8.45a0.5 0.5 0 0 0 -0.17 -0.38Z";
    /// <summary>document_20_regular (grille 20)</summary>
    public const string Document = "F1 M6 2a2 2 0 0 0 -2 2v12c0 1.1 0.9 2 2 2h8a2 2 0 0 0 2 -2V7.41c0 -0.4 -0.16 -0.78 -0.44 -1.06l-3.91 -3.91A1.5 1.5 0 0 0 10.59 2ZM5 4a1 1 0 0 1 1 -1h4v3.5c0 0.83 0.67 1.5 1.5 1.5H15v8a1 1 0 0 1 -1 1H6a1 1 0 0 1 -1 -1Zm9.8 3h-3.3a0.5 0.5 0 0 1 -0.5 -0.5V3.2Z";
    /// <summary>document_pdf_20_regular (grille 20)</summary>
    public const string DocumentPdf = "F1 M3 12a2 2 0 1 1 0 4H2v1.5a0.5 0.5 0 0 1 -1 0v-5c0 -0.28 0.22 -0.5 0.5 -0.5Zm-1 3h1a1 1 0 1 0 0 -2H2Zm6 -3a2 2 0 0 1 2 2v2a2 2 0 0 1 -2 2H6.5a0.5 0.5 0 0 1 -0.5 -0.5v-5c0 -0.28 0.22 -0.5 0.5 -0.5Zm-1 5h1a1 1 0 0 0 1 -1v-2a1 1 0 0 0 -1 -1H7Zm7.1 -4.99a0.5 0.5 0 0 1 0 0.98L14 13h-2v1.5h1.5a0.5 0.5 0 0 1 0 1H12v2a0.5 0.5 0 0 1 -1 0v-5c0 -0.28 0.22 -0.5 0.5 -0.5H14ZM10.6 2c0.4 0 0.78 0.16 1.06 0.44l3.91 3.91c0.28 0.28 0.44 0.67 0.44 1.06V16a2 2 0 0 1 -2 2h-1.09q0.09 -0.23 0.09 -0.5V17h1a1 1 0 0 0 1 -1v-2.39a1.5 1.5 0 0 0 0 -2.23V8h-3.5A1.5 1.5 0 0 1 10 6.5V3H6a1 1 0 0 0 -1 1v7.63a3 3 0 0 0 -1 -0.52V4c0 -1.1 0.9 -2 2 -2ZM11 6.5c0 0.28 0.22 0.5 0.5 0.5h3.3L11 3.2Z";
    /// <summary>pin_20_regular (grille 20)</summary>
    public const string Pin = "F1 M10.12 3.14a2 2 0 0 1 3.2 -0.52l4.06 4.05a2 2 0 0 1 -0.52 3.2l-3.46 1.74a1.5 1.5 0 0 0 -0.72 0.78L11.25 16a1 1 0 0 1 -1.64 0.33L7 13.7L3.7 17H3v-0.7L6.3 13l-2.62 -2.61a1 1 0 0 1 0.34 -1.64L7.6 7.32q0.52 -0.23 0.78 -0.72Zm2.5 0.18a1 1 0 0 0 -1.6 0.26L9.29 7.04a2.5 2.5 0 0 1 -1.31 1.2L4.39 9.69l5.93 5.93l1.43 -3.59a2.5 2.5 0 0 1 1.2 -1.3l3.47 -1.74a1 1 0 0 0 0.25 -1.6Z";
    /// <summary>pin_off_20_regular (grille 20)</summary>
    public const string PinOff = "F1 M2.85 2.15a0.5 0.5 0 1 0 -0.7 0.7L6.9 7.6L4.02 8.75a1 1 0 0 0 -0.34 1.64L6.3 13L3 16.3v0.7h0.7L7 13.7l2.61 2.62a1 1 0 0 0 1.64 -0.34l1.15 -2.88l4.75 4.75a0.5 0.5 0 0 0 0.7 -0.7Zm8.78 10.18l-1.31 3.28l-5.93 -5.93l3.28 -1.3Zm1.33 -1.62l-0.08 0.04l0.74 0.75l3.24 -1.62a2 2 0 0 0 0.52 -3.2l-4.05 -4.06a2 2 0 0 0 -3.2 0.52L8.5 6.38l0.75 0.74l0.04 -0.08l1.73 -3.45a1 1 0 0 1 1.6 -0.26l4.05 4.05a1 1 0 0 1 -0.26 1.6Z";
    /// <summary>pin_12_filled (grille 12)</summary>
    public const string PinBadge = "F1 M8.05 1.44a1.5 1.5 0 0 0 -2.38 0.34L4.14 4.61l-2.33 0.93a0.5 0.5 0 0 0 -0.16 0.81L3.29 8l-2.14 2.15L1 11l0.85 -0.15L4 8.71l1.65 1.64a0.5 0.5 0 0 0 0.81 -0.16l0.94 -2.34l2.82 -1.52a1.5 1.5 0 0 0 0.34 -2.38Z";
    /// <summary>delete_20_regular (grille 20)</summary>
    public const string Delete = "F1 M8.5 4h3a1.5 1.5 0 0 0 -3 0m-1 0a2.5 2.5 0 0 1 5 0h5a0.5 0.5 0 0 1 0 1h-1.05l-1.2 10.34A3 3 0 0 1 12.27 18H7.73a3 3 0 0 1 -2.98 -2.66L3.55 5H2.5a0.5 0.5 0 0 1 0 -1ZM5.74 15.23A2 2 0 0 0 7.73 17h4.54a2 2 0 0 0 1.99 -1.77L15.44 5H4.56ZM8.5 7.5c0.28 0 0.5 0.22 0.5 0.5v6a0.5 0.5 0 0 1 -1 0V8c0 -0.28 0.22 -0.5 0.5 -0.5M12 8a0.5 0.5 0 0 0 -1 0v6a0.5 0.5 0 0 0 1 0Z";
    /// <summary>settings_20_regular (grille 20)</summary>
    public const string Settings = "F1 M1.91 7.38A8.5 8.5 0 0 1 3.7 4.3a0.5 0.5 0 0 1 0.54 -0.13l1.92 0.68a1 1 0 0 0 1.32 -0.76l0.36 -2a0.5 0.5 0 0 1 0.4 -0.4a9 9 0 0 1 3.55 0q0.32 0.08 0.38 0.4l0.37 2a1 1 0 0 0 1.32 0.76l1.92 -0.68a0.5 0.5 0 0 1 0.54 0.13a8.5 8.5 0 0 1 1.78 3.08q0.08 0.31 -0.15 0.54l-1.56 1.32a1 1 0 0 0 0 1.52l1.56 1.32a0.5 0.5 0 0 1 0.15 0.54a8.5 8.5 0 0 1 -1.78 3.08a0.5 0.5 0 0 1 -0.54 0.13l-1.92 -0.68a1 1 0 0 0 -1.32 0.76l-0.37 2a0.5 0.5 0 0 1 -0.38 0.4a8.5 8.5 0 0 1 -3.56 0a0.5 0.5 0 0 1 -0.39 -0.4l-0.36 -2a1 1 0 0 0 -1.32 -0.76l-1.92 0.68a0.5 0.5 0 0 1 -0.54 -0.13a8.5 8.5 0 0 1 -1.78 -3.08a0.5 0.5 0 0 1 0.15 -0.54l1.56 -1.32a1 1 0 0 0 0 -1.52L2.06 7.92a0.5 0.5 0 0 1 -0.15 -0.54m1.06 0l1.3 1.1a2 2 0 0 1 0 3.04l-1.3 1.1q0.45 1.19 1.25 2.16l1.6 -0.58a2 2 0 0 1 2.63 1.53l0.3 1.67a8 8 0 0 0 2.5 0l0.3 -1.67a2 2 0 0 1 2.64 -1.53l1.6 0.58a8 8 0 0 0 1.24 -2.16l-1.3 -1.1a2 2 0 0 1 0 -3.04l1.3 -1.1a8 8 0 0 0 -1.25 -2.16l-1.6 0.58a2 2 0 0 1 -2.63 -1.53l-0.3 -1.67a8 8 0 0 0 -2.5 0l-0.3 1.67A2 2 0 0 1 5.81 5.8l-1.6 -0.58a8 8 0 0 0 -1.24 2.16M7.5 10a2.5 2.5 0 1 1 5 0a2.5 2.5 0 0 1 -5 0m1 0a1.5 1.5 0 1 0 3 0a1.5 1.5 0 0 0 -3 0";
    /// <summary>arrow_left_20_regular (grille 20)</summary>
    public const string Back = "F1 M9.16 16.87a0.5 0.5 0 1 0 0.67 -0.74L3.67 10.5H17.5a0.5 0.5 0 0 0 0 -1H3.67l6.16 -5.63a0.5 0.5 0 0 0 -0.67 -0.74L2.24 9.44a0.75 0.75 0 0 0 0 1.11Z";
    /// <summary>globe_20_regular (grille 20)</summary>
    public const string Globe = "F1 M10 18a8 8 0 1 0 0 -16a8 8 0 0 0 0 16m0 -15c0.66 0 1.4 0.59 2.02 1.9q0.33 0.71 0.56 1.6H7.42q0.23 -0.89 0.56 -1.6C8.59 3.6 9.34 3 10 3M7.07 4.49q-0.4 0.9 -0.68 2.01H3.94A7 7 0 0 1 7.7 3.38q-0.36 0.5 -0.64 1.1M6.2 7.5a16 16 0 0 0 0 5H3.46a7 7 0 0 1 0 -5Zm0.2 6q0.26 1.12 0.68 2.01q0.28 0.61 0.64 1.1a7 7 0 0 1 -3.77 -3.11Zm1.03 0h5.16a9 9 0 0 1 -0.56 1.6C11.41 16.4 10.66 17 10 17s-1.4 -0.59 -2.02 -1.9q-0.33 -0.71 -0.56 -1.6m5.37 -1H7.21a15 15 0 0 1 0 -5h5.58a15 15 0 0 1 0 5m0.82 1h2.45a7 7 0 0 1 -3.77 3.12q0.36 -0.5 0.64 -1.1q0.4 -0.9 0.68 -2.02m2.93 -1h-2.73a16 16 0 0 0 0 -5h2.73a7 7 0 0 1 0 5m-4.25 -9.12a7 7 0 0 1 3.77 3.12h-2.45a11 11 0 0 0 -0.68 -2.01q-0.28 -0.61 -0.64 -1.1";
    /// <summary>toolbox_20_regular (grille 20)</summary>
    public const string Toolbox = "F1 M6 4.5V6H4a2 2 0 0 0 -2 2v7c0 1.1 0.9 2 2 2h12a2 2 0 0 0 2 -2V8a2 2 0 0 0 -2 -2h-2V4.5c0 -0.83 -0.67 -1.5 -1.5 -1.5h-5C6.67 3 6 3.67 6 4.5M7.5 4h5c0.28 0 0.5 0.22 0.5 0.5V6H7V4.5c0 -0.28 0.22 -0.5 0.5 -0.5M4 7h12a1 1 0 0 1 1 1v2h-3v-0.5a0.5 0.5 0 0 0 -1 0v0.5H7v-0.5a0.5 0.5 0 0 0 -1 0v0.5H3V8a1 1 0 0 1 1 -1m9 4v0.5a0.5 0.5 0 0 0 1 0V11h3v4a1 1 0 0 1 -1 1H4a1 1 0 0 1 -1 -1v-4h3v0.5a0.5 0.5 0 0 0 1 0V11Z";
    /// <summary>open_20_regular (grille 20)</summary>
    public const string Open = "F1 M6 4a2 2 0 0 0 -2 2v8c0 1.1 0.9 2 2 2h8a2 2 0 0 0 2 -2v-2.5a0.5 0.5 0 0 1 1 0V14a3 3 0 0 1 -3 3H6a3 3 0 0 1 -3 -3V6a3 3 0 0 1 3 -3h2.5a0.5 0.5 0 0 1 0 1Zm5 -0.5c0 -0.28 0.22 -0.5 0.5 -0.5h5c0.28 0 0.5 0.22 0.5 0.5v5a0.5 0.5 0 0 1 -1 0V4.7l-4.15 4.15a0.5 0.5 0 0 1 -0.7 -0.7L15.29 4H11.5a0.5 0.5 0 0 1 -0.5 -0.5";
    /// <summary>history_20_regular (grille 20)</summary>
    public const string History = "F1 M10 4a6 6 0 1 1 -5.98 5.54a0.5 0.5 0 1 0 -1 -0.08L3 10a7 7 0 1 0 2 -4.9V3.5a0.5 0.5 0 0 0 -1 0v3c0 0.28 0.22 0.5 0.5 0.5h3a0.5 0.5 0 0 0 0 -1H5.53c1.1 -1.23 2.7 -2 4.47 -2m0 2.5a0.5 0.5 0 0 0 -1 0v4c0 0.28 0.22 0.5 0.5 0.5h3a0.5 0.5 0 0 0 0 -1H10Z";
    /// <summary>star_20_regular (grille 20)</summary>
    public const string Star = "F1 M9.1 2.9a1 1 0 0 1 1.8 0l1.93 3.91l4.31 0.63a1 1 0 0 1 0.56 1.7l-3.12 3.05l0.73 4.3a1 1 0 0 1 -1.45 1.05L10 15.51l-3.86 2.03a1 1 0 0 1 -1.45 -1.05l0.74 -4.3L2.3 9.14a1 1 0 0 1 0.56 -1.7l4.31 -0.63Zm0.9 0.44L8.07 7.25a1 1 0 0 1 -0.75 0.55L3 8.43l3.12 3.04a1 1 0 0 1 0.3 0.89l-0.75 4.3l3.87 -2.03a1 1 0 0 1 0.93 0l3.86 2.03l-0.74 -4.3a1 1 0 0 1 0.29 -0.89L17 8.43l-4.32 -0.63a1 1 0 0 1 -0.75 -0.55Z";
    /// <summary>play_20_regular (grille 20)</summary>
    public const string Play = "F1 M17.22 8.69a1.5 1.5 0 0 1 0 2.62l-10 5.5A1.5 1.5 0 0 1 5 15.5v-11A1.5 1.5 0 0 1 7.22 3.2Zm-0.48 1.75a0.5 0.5 0 0 0 0 -0.88l-10 -5.5A0.5 0.5 0 0 0 6 4.5v11c0 0.38 0.4 0.62 0.74 0.44Z";
    /// <summary>keyboard_20_regular (grille 20)</summary>
    public const string Keyboard = "F1 M5 12.5c0 -0.28 0.22 -0.5 0.5 -0.5h9a0.5 0.5 0 0 1 0 1h-9a0.5 0.5 0 0 1 -0.5 -0.5M11.5 8a0.75 0.75 0 1 0 0 -1.5a0.75 0.75 0 0 0 0 1.5m3.75 -0.75a0.75 0.75 0 1 1 -1.5 0a0.75 0.75 0 0 1 1.5 0M5.5 8a0.75 0.75 0 1 0 0 -1.5a0.75 0.75 0 0 0 0 1.5m2.25 1.75a0.75 0.75 0 1 1 -1.5 0a0.75 0.75 0 0 1 1.5 0m2.25 0.75A0.75 0.75 0 1 0 10 9a0.75 0.75 0 0 0 0 1.5m3.76 -0.75a0.75 0.75 0 1 1 -1.5 0a0.75 0.75 0 0 1 1.5 0M8.5 8a0.75 0.75 0 1 0 0 -1.5a0.75 0.75 0 0 0 0 1.5M2 5.5C2 4.67 2.67 4 3.5 4h13c0.83 0 1.5 0.67 1.5 1.5v8c0 0.83 -0.67 1.5 -1.5 1.5h-13A1.5 1.5 0 0 1 2 13.5ZM3.5 5a0.5 0.5 0 0 0 -0.5 0.5v8c0 0.28 0.22 0.5 0.5 0.5h13a0.5 0.5 0 0 0 0.5 -0.5v-8a0.5 0.5 0 0 0 -0.5 -0.5Z";

    /// <summary>Geometrie WinUI d'un trace (syntaxe « F1 M... »).</summary>
    public static Geometry Geo(string data) => (Geometry)XamlBindingHelper.ConvertValue(typeof(Geometry), data);

    /// <summary>Une icone prete a etre posee dans un bouton ou un menu : elle prend la couleur du texte du controle qui la contient.</summary>
    public static PathIcon Make(string data, double size = 18, Brush? foreground = null)
    {
        var icon = new PathIcon { Data = Geo(data), Width = size, Height = size };
        if (foreground != null) icon.Foreground = foreground;
        return icon;
    }

    /// <summary>Source d'icone pour un onglet (TabViewItem.IconSource).</summary>
    public static PathIconSource Source(string data, Brush? foreground = null)
    {
        var source = new PathIconSource { Data = Geo(data) };
        if (foreground != null) source.Foreground = foreground;
        return source;
    }
}
