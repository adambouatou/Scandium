// =============================================================================
//  Commands.cs - commandes et raccourcis clavier
//  Meme table de raccourcis que SumatraPDF 3.6.1 (Accelerators.cpp), sans les
//  fonctions d'annotation et de traduction. Les noms sont en francais.
//  Une seule liste alimente : les raccourcis clavier, la palette de commandes
//  (Ctrl+K) et la fenetre "Raccourcis clavier".
// =============================================================================
using System;
using System.Collections.Generic;
using System.Linq;

namespace Scandium;

[Flags]
internal enum Mod { None = 0, Ctrl = 1, Shift = 2, Alt = 4 }

internal enum Cmd
{
    // Fichier
    OpenFile, NewTab, CloseTab, CloseOthers, CloseToRight, CloseToLeft, NewWindow, ReopenLastClosed,
    OpenNextFileInFolder, OpenPrevFileInFolder, SaveAs, Print, Properties, Exit,
    ReloadDocument, ShowInFolder, CopyFilePath,
    // Defilement
    ScrollUp, ScrollDown, ScrollLeft, ScrollRight, ScrollUpHalfPage, ScrollDownHalfPage,
    ScrollLeftPage, ScrollRightPage, ScrollUpPage, ScrollDownPage,
    // Navigation
    GoToNextPage, GoToPrevPage, GoToFirstPage, GoToLastPage, GoToPage, NavigateBack, NavigateForward,
    // Zoom
    ZoomFitPage, ZoomFitWidthAndContinuous, ZoomFitPageAndSinglePage, ZoomActualSize, ZoomFitWidth, ZoomFitContent, ZoomIn, ZoomOut, ZoomCustom, ToggleZoom,
    // Affichage
    SinglePageView, FacingView, BookView, ToggleContinuousView, ToggleReadingDirection,
    RotateLeft, RotateRight, InvertColors, SepiaColors, NormalColors, TogglePageInfo, ToggleToolbar,
    ToggleSidebar, ShowToc, ShowThumbnails, ShowFavorites, ToggleFullscreen, TogglePresentation,
    ToggleLinks, ToggleScrollbars,
    // Recherche et selection
    FindFirst, FindNext, FindPrev, FindNextSel, FindPrevSel, SelectAll, CopySelection,
    // Onglets
    NextTab, PrevTab, MoveTabRight, MoveTabLeft, NextTabSmart, PrevTabSmart,
    // Favoris
    FavoriteToggle,
    // Annotations (memes commandes que SumatraPDF)
    CreateAnnotHighlight, CreateAnnotUnderline, CreateAnnotSquiggly, CreateAnnotStrikeOut,
    CreateAnnotText, CreateAnnotFreeText, CreateAnnotLine, CreateAnnotSquare, CreateAnnotCircle,
    CreateAnnotPolygon, CreateAnnotPolyLine, CreateAnnotInk, CreateAnnotStamp, CreateAnnotCaret,
    CreateAnnotRedact, CreateAnnotFileAttachment,
    HideAnnotations, EditAnnotation, DeleteAnnotation, SaveAnnotations, SaveAnnotationsNewFile,
    // Divers
    CommandPalette, Settings, ShortcutsHelp,
    PresentationWhiteBackground, PresentationBlackBackground
}

internal readonly record struct Shortcut(int Key, Mod Mods);

internal sealed record CommandDef(Cmd Id, string Name, string Group, params Shortcut[] Shortcuts);

internal static class Commands
{
    // Codes de touches Windows (VirtualKey)
    private const int Back = 8, Tab = 9, Enter = 13, Esc = 27, Space = 32, PgUp = 33, PgDn = 34, End = 35, Home = 36,
        Left = 37, Up = 38, Right = 39, Down = 40, Insert = 45, Del = 46,
        Num0 = 96, Num1 = 97, Num2 = 98, Num3 = 99, Num6 = 102, Num7 = 103, Num8 = 104,
        Add = 107, Subtract = 109, F1 = 112, F2 = 113, F3 = 114, F4 = 115, F5 = 116, F8 = 119, F11 = 122, F12 = 123,
        OemPlus = 187, OemMinus = 189, OemPeriod = 190, OemOpenBracket = 219, OemCloseBracket = 221;

    private static Shortcut K(int key, Mod m = Mod.None) => new(key, m);
    private static Shortcut Ch(char c, Mod m = Mod.None) => new(char.ToUpperInvariant(c), m);

    public static readonly IReadOnlyList<CommandDef> All = new List<CommandDef>
    {
        // ---- Fichier ----
        new(Cmd.OpenFile, L.T("Ouvrir un fichier…"), L.T("Fichier"), Ch('O', Mod.Ctrl)),
        new(Cmd.NewTab, L.T("Nouvel onglet (page d'accueil)"), L.T("Fichier"), Ch('T', Mod.Ctrl)),
        new(Cmd.CloseTab, L.T("Fermer l'onglet"), L.T("Fichier"), Ch('W', Mod.Ctrl), K(F4, Mod.Ctrl), Ch('Q')),
        new(Cmd.CloseOthers, L.T("Fermer les autres onglets"), L.T("Fichier")),
        new(Cmd.CloseToRight, L.T("Fermer les onglets à droite"), L.T("Fichier")),
        new(Cmd.CloseToLeft, L.T("Fermer les onglets à gauche"), L.T("Fichier")),
        new(Cmd.NewWindow, L.T("Nouvelle fenêtre"), L.T("Fichier"), Ch('N', Mod.Ctrl)),
        new(Cmd.ReopenLastClosed, L.T("Rouvrir le dernier fichier fermé"), L.T("Fichier"), Ch('T', Mod.Ctrl | Mod.Shift)),
        new(Cmd.OpenNextFileInFolder, L.T("Ouvrir le fichier suivant du dossier"), L.T("Fichier"), K(Right, Mod.Ctrl | Mod.Shift)),
        new(Cmd.OpenPrevFileInFolder, L.T("Ouvrir le fichier précédent du dossier"), L.T("Fichier"), K(Left, Mod.Ctrl | Mod.Shift)),
        new(Cmd.SaveAs, L.T("Enregistrer sous…"), L.T("Fichier"), Ch('S', Mod.Ctrl)),
        new(Cmd.Print, L.T("Imprimer…"), L.T("Fichier"), Ch('P', Mod.Ctrl)),
        new(Cmd.Properties, L.T("Propriétés du document"), L.T("Fichier"), Ch('D', Mod.Ctrl)),
        new(Cmd.ReloadDocument, L.T("Recharger le document"), L.T("Fichier"), Ch('R')),
        new(Cmd.ShowInFolder, L.T("Afficher dans l'Explorateur"), L.T("Fichier")),
        new(Cmd.CopyFilePath, L.T("Copier le chemin du fichier"), L.T("Fichier")),
        new(Cmd.Exit, L.T("Quitter"), L.T("Fichier"), Ch('Q', Mod.Ctrl)),

        // ---- Defilement ----
        new(Cmd.ScrollUp, L.T("Défiler vers le haut"), L.T("Défilement"), Ch('K'), K(Up)),
        new(Cmd.ScrollDown, L.T("Défiler vers le bas"), L.T("Défilement"), Ch('J'), K(Down)),
        new(Cmd.ScrollLeft, L.T("Défiler vers la gauche"), L.T("Défilement"), Ch('H'), K(Left)),
        new(Cmd.ScrollRight, L.T("Défiler vers la droite"), L.T("Défilement"), Ch('L'), K(Right)),
        new(Cmd.ScrollUpHalfPage, L.T("Défiler d'une demi-page vers le haut"), L.T("Défilement"), K(Up, Mod.Shift)),
        new(Cmd.ScrollDownHalfPage, L.T("Défiler d'une demi-page vers le bas"), L.T("Défilement"), K(Down, Mod.Shift)),
        new(Cmd.ScrollLeftPage, L.T("Défiler d'une page vers la gauche"), L.T("Défilement"), K(Left, Mod.Shift)),
        new(Cmd.ScrollRightPage, L.T("Défiler d'une page vers la droite"), L.T("Défilement"), K(Right, Mod.Shift)),
        new(Cmd.ScrollDownPage, L.T("Écran suivant"), L.T("Défilement"), K(PgDn), K(Space), K(Enter), K(Down, Mod.Ctrl)),
        new(Cmd.ScrollUpPage, L.T("Écran précédent"), L.T("Défilement"), K(PgUp), K(Space, Mod.Shift), K(Enter, Mod.Shift), K(Up, Mod.Ctrl)),

        // ---- Navigation ----
        new(Cmd.GoToNextPage, L.T("Page suivante"), L.T("Navigation"), Ch('N')),
        new(Cmd.GoToPrevPage, L.T("Page précédente"), L.T("Navigation"), Ch('P')),
        new(Cmd.GoToFirstPage, L.T("Première page"), L.T("Navigation"), K(Home), K(Home, Mod.Ctrl)),
        new(Cmd.GoToLastPage, L.T("Dernière page"), L.T("Navigation"), K(End), K(End, Mod.Ctrl)),
        new(Cmd.GoToPage, L.T("Aller à la page…"), L.T("Navigation"), Ch('G', Mod.Ctrl), Ch('G')),
        new(Cmd.NavigateBack, L.T("Retour (position précédente)"), L.T("Navigation"), K(Back), K(Left, Mod.Alt)),
        new(Cmd.NavigateForward, L.T("Avancer (position suivante)"), L.T("Navigation"), K(Back, Mod.Shift), K(Right, Mod.Alt)),

        // ---- Zoom ----
        new(Cmd.ZoomFitPage, L.T("Ajuster à la page"), L.T("Zoom"), K('0', Mod.Ctrl), K(Num0, Mod.Ctrl)),
        new(Cmd.ZoomFitWidthAndContinuous, L.T("Ajuster à la largeur, en continu"), L.T("Zoom")),
        new(Cmd.ZoomFitPageAndSinglePage, L.T("Ajuster à la page, page par page"), L.T("Zoom")),
        new(Cmd.ZoomActualSize, L.T("Taille réelle (100 %)"), L.T("Zoom"), K('1', Mod.Ctrl), K(Num1, Mod.Ctrl)),
        new(Cmd.ZoomFitWidth, L.T("Ajuster à la largeur"), L.T("Zoom"), K('2', Mod.Ctrl), K(Num2, Mod.Ctrl)),
        new(Cmd.ZoomFitContent, L.T("Ajuster au contenu"), L.T("Zoom"), K('3', Mod.Ctrl), K(Num3, Mod.Ctrl)),
        new(Cmd.ZoomIn, L.T("Zoom avant"), L.T("Zoom"), K(Add, Mod.Ctrl), K(OemPlus, Mod.Ctrl)),
        new(Cmd.ZoomOut, L.T("Zoom arrière"), L.T("Zoom"), K(Subtract, Mod.Ctrl), K(OemMinus, Mod.Ctrl)),
        new(Cmd.ZoomCustom, L.T("Zoom personnalisé…"), L.T("Zoom"), Ch('Y', Mod.Ctrl)),
        new(Cmd.ToggleZoom, L.T("Alterner ajuster la page / largeur / contenu"), L.T("Zoom"), Ch('Z')),

        // ---- Affichage ----
        new(Cmd.SinglePageView, L.T("Une page"), L.T("Affichage"), K('6', Mod.Ctrl), K(Num6, Mod.Ctrl)),
        new(Cmd.FacingView, L.T("Deux pages"), L.T("Affichage"), K('7', Mod.Ctrl), K(Num7, Mod.Ctrl)),
        new(Cmd.BookView, L.T("Livre (couverture seule)"), L.T("Affichage"), K('8', Mod.Ctrl), K(Num8, Mod.Ctrl)),
        new(Cmd.ToggleContinuousView, L.T("Défilement continu"), L.T("Affichage"), Ch('C')),
        new(Cmd.ToggleReadingDirection, L.T("Lecture de droite à gauche (manga)"), L.T("Affichage")),
        new(Cmd.RotateLeft, L.T("Pivoter à gauche"), L.T("Affichage"), K(Subtract, Mod.Ctrl | Mod.Shift), K(OemMinus, Mod.Ctrl | Mod.Shift), K(OemOpenBracket)),
        new(Cmd.RotateRight, L.T("Pivoter à droite"), L.T("Affichage"), K(Add, Mod.Ctrl | Mod.Shift), K(OemPlus, Mod.Ctrl | Mod.Shift), K(OemCloseBracket)),
        new(Cmd.InvertColors, L.T("Couleurs inversées (lecture de nuit)"), L.T("Affichage"), Ch('I', Mod.Shift)),
        new(Cmd.SepiaColors, L.T("Couleurs sépia"), L.T("Affichage")),
        new(Cmd.NormalColors, L.T("Couleurs normales"), L.T("Affichage")),
        new(Cmd.TogglePageInfo, L.T("Afficher les informations de page"), L.T("Affichage"), Ch('I')),
        new(Cmd.ToggleToolbar, L.T("Afficher / masquer la barre d'outils"), L.T("Affichage"), K(F8)),
        new(Cmd.ToggleSidebar, L.T("Afficher / masquer le panneau latéral"), L.T("Affichage"), K(F12), K(F12, Mod.Shift)),
        new(Cmd.ShowToc, L.T("Panneau : sommaire"), L.T("Affichage")),
        new(Cmd.ShowThumbnails, L.T("Panneau : miniatures"), L.T("Affichage")),
        new(Cmd.ShowFavorites, L.T("Afficher les favoris (page d'accueil)"), L.T("Affichage")),
        new(Cmd.ToggleFullscreen, L.T("Plein écran"), L.T("Affichage"), K(F11), Ch('F'), Ch('L', Mod.Ctrl | Mod.Shift)),
        new(Cmd.TogglePresentation, L.T("Mode présentation"), L.T("Affichage"), K(F5), Ch('L', Mod.Ctrl), K(F11, Mod.Shift)),
        new(Cmd.ToggleLinks, L.T("Afficher les liens"), L.T("Affichage")),
        new(Cmd.ToggleScrollbars, L.T("Afficher les barres de défilement"), L.T("Affichage")),

        // ---- Recherche / selection ----
        new(Cmd.FindFirst, L.T("Rechercher…"), L.T("Recherche"), Ch('F', Mod.Ctrl)),
        new(Cmd.FindNext, L.T("Résultat suivant"), L.T("Recherche"), K(F3)),
        new(Cmd.FindPrev, L.T("Résultat précédent"), L.T("Recherche"), K(F3, Mod.Shift)),
        new(Cmd.FindNextSel, L.T("Chercher la sélection (suivant)"), L.T("Recherche"), K(F3, Mod.Ctrl)),
        new(Cmd.FindPrevSel, L.T("Chercher la sélection (précédent)"), L.T("Recherche"), K(F3, Mod.Ctrl | Mod.Shift)),
        new(Cmd.SelectAll, L.T("Tout sélectionner"), L.T("Recherche"), Ch('A', Mod.Ctrl)),
        new(Cmd.CopySelection, L.T("Copier la sélection"), L.T("Recherche"), Ch('C', Mod.Ctrl), K(Insert, Mod.Ctrl)),

        // ---- Onglets ----
        new(Cmd.NextTab, L.T("Onglet suivant"), L.T("Onglets"), K(PgDn, Mod.Ctrl)),
        new(Cmd.PrevTab, L.T("Onglet précédent"), L.T("Onglets"), K(PgUp, Mod.Ctrl)),
        new(Cmd.MoveTabRight, L.T("Déplacer l'onglet à droite"), L.T("Onglets"), K(PgDn, Mod.Ctrl | Mod.Shift)),
        new(Cmd.MoveTabLeft, L.T("Déplacer l'onglet à gauche"), L.T("Onglets"), K(PgUp, Mod.Ctrl | Mod.Shift)),
        new(Cmd.NextTabSmart, L.T("Onglet suivant (Ctrl+Tab)"), L.T("Onglets"), K(Tab, Mod.Ctrl)),
        new(Cmd.PrevTabSmart, L.T("Onglet précédent (Ctrl+Maj+Tab)"), L.T("Onglets"), K(Tab, Mod.Ctrl | Mod.Shift)),

        // ---- Favoris et divers ----
        new(Cmd.FavoriteToggle, L.T("Ajouter / retirer des favoris"), L.T("Favoris"), Ch('B', Mod.Ctrl)),
        // ---- Annotations ----
        new(Cmd.CreateAnnotHighlight, L.T("Surligner le texte sélectionné"), L.T("Annotations"), Ch('A'), Ch('A', Mod.Shift)),
        new(Cmd.CreateAnnotUnderline, L.T("Souligner le texte sélectionné"), L.T("Annotations"), Ch('U'), Ch('U', Mod.Shift)),
        new(Cmd.CreateAnnotSquiggly, L.T("Souligner en ondulé le texte sélectionné"), L.T("Annotations")),
        new(Cmd.CreateAnnotStrikeOut, L.T("Barrer le texte sélectionné"), L.T("Annotations")),
        new(Cmd.CreateAnnotText, L.T("Ajouter une note"), L.T("Annotations")),
        new(Cmd.CreateAnnotFreeText, L.T("Ajouter un texte libre"), L.T("Annotations")),
        new(Cmd.CreateAnnotLine, L.T("Ajouter une ligne"), L.T("Annotations")),
        new(Cmd.CreateAnnotSquare, L.T("Ajouter un rectangle"), L.T("Annotations")),
        new(Cmd.CreateAnnotCircle, L.T("Ajouter un cercle"), L.T("Annotations")),
        new(Cmd.CreateAnnotPolygon, L.T("Ajouter un polygone"), L.T("Annotations")),
        new(Cmd.CreateAnnotPolyLine, L.T("Ajouter une polyligne"), L.T("Annotations")),
        new(Cmd.CreateAnnotInk, L.T("Ajouter un dessin libre"), L.T("Annotations")),
        new(Cmd.CreateAnnotStamp, L.T("Ajouter un tampon"), L.T("Annotations")),
        new(Cmd.CreateAnnotCaret, L.T("Ajouter une insertion de texte"), L.T("Annotations")),
        new(Cmd.CreateAnnotRedact, L.T("Ajouter une zone de rédaction"), L.T("Annotations")),
        new(Cmd.CreateAnnotFileAttachment, L.T("Ajouter une pièce jointe"), L.T("Annotations")),
        new(Cmd.HideAnnotations, L.T("Masquer / afficher les annotations"), L.T("Annotations")),
        new(Cmd.EditAnnotation, L.T("Propriétés de l'annotation sélectionnée…"), L.T("Annotations")),
        new(Cmd.DeleteAnnotation, L.T("Supprimer l'annotation sélectionnée"), L.T("Annotations"), K(Del, Mod.Ctrl), K(Del)),
        new(Cmd.SaveAnnotations, L.T("Enregistrer les annotations"), L.T("Annotations"), Ch('S', Mod.Ctrl | Mod.Shift)),
        new(Cmd.SaveAnnotationsNewFile, L.T("Enregistrer les annotations dans un nouveau fichier…"), L.T("Annotations")),
        new(Cmd.CommandPalette, L.T("Palette de commandes"), L.T("Outils"), Ch('K', Mod.Ctrl)),
        new(Cmd.Settings, L.T("Paramètres…"), L.T("Outils"), K(0xBC, Mod.Ctrl)),
        new(Cmd.ShortcutsHelp, L.T("Raccourcis clavier"), L.T("Aide"), K(F1)),
        new(Cmd.PresentationWhiteBackground, L.T("Écran blanc (présentation)"), L.T("Présentation"), Ch('W')),
        new(Cmd.PresentationBlackBackground, L.T("Écran noir (présentation)"), L.T("Présentation"), K(OemPeriod)),
    };

    private static readonly Dictionary<(int, Mod), Cmd> Map = BuildMap();
    private static readonly Dictionary<Cmd, CommandDef> ById = All.ToDictionary(c => c.Id);

    private static Dictionary<(int, Mod), Cmd> BuildMap()
    {
        var map = new Dictionary<(int, Mod), Cmd>();
        foreach (CommandDef def in All)
            foreach (Shortcut s in def.Shortcuts)
                map.TryAdd((s.Key, s.Mods), def.Id);
        return map;
    }

    public static CommandDef Get(Cmd id) => ById[id];

    public static bool TryFind(int key, Mod mods, out Cmd cmd) => Map.TryGetValue((key, mods), out cmd);

    /// <summary>Texte du premier raccourci d'une commande ("Ctrl+O"), ou chaine vide.</summary>
    public static string ShortcutText(Cmd id) =>
        ById[id].Shortcuts.Length == 0 ? "" : Describe(ById[id].Shortcuts[0]);

    public static string Describe(Shortcut s)
    {
        string key = s.Key switch
        {
            Back => L.T("Retour arrière"), Tab => "Tab", Enter => L.T("Entrée"), Space => L.T("Espace"), PgUp => L.T("Page préc."), PgDn => L.T("Page suiv."),
            End => L.T("Fin"), Home => L.T("Début"), Left => "←", Up => "↑", Right => "→", Down => "↓", Insert => L.T("Inser"),
            Add or OemPlus => "+", Subtract or OemMinus => "-", OemPeriod => ".", OemOpenBracket => "[", OemCloseBracket => "]",
            >= 112 and <= 123 => "F" + (s.Key - 111),
            >= 96 and <= 105 => L.T("Pavé ") + (s.Key - 96),
            _ => ((char)s.Key).ToString()
        };
        string prefix = (s.Mods.HasFlag(Mod.Ctrl) ? L.T("Ctrl+") : "") + (s.Mods.HasFlag(Mod.Alt) ? "Alt+" : "") +
                        (s.Mods.HasFlag(Mod.Shift) ? L.T("Maj+") : "");
        return prefix + key;
    }

    /// <summary>Touches qui peuvent etre prises meme quand une zone de saisie a le focus.</summary>
    public static bool WorksInTextBox(int key, Mod mods) =>
        mods.HasFlag(Mod.Ctrl) || mods.HasFlag(Mod.Alt) || (key >= 112 && key <= 123);
}
