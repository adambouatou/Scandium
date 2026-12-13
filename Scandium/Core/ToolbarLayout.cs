// =============================================================================
//  ToolbarLayout.cs - boutons de la barre d'outils que l'on peut masquer, et logique des separateurs
//  (pure : testable sans interface)
// =============================================================================
using System;
using System.Collections.Generic;

namespace Scandium;

/// <summary>Un bouton (ou groupe) de la barre d'outils : identifiant memorise dans les reglages, nom affiche, categorie.</summary>
internal sealed record ToolbarItemDef(string Id, string Name, string Group);

internal static class ToolbarLayout
{
    public static readonly IReadOnlyList<ToolbarItemDef> Items = new List<ToolbarItemDef>
    {
        new("sidebar", L.T("Panneau latéral"), L.T("Fichier et navigation")),
        new("open", L.T("Ouvrir un fichier"), L.T("Fichier et navigation")),
        new("first", L.T("Première page"), L.T("Fichier et navigation")),
        new("prev", L.T("Page précédente"), L.T("Fichier et navigation")),
        new("pagebox", L.T("Numéro de page"), L.T("Fichier et navigation")),
        new("next", L.T("Page suivante"), L.T("Fichier et navigation")),
        new("last", L.T("Dernière page"), L.T("Fichier et navigation")),
        new("search", L.T("Recherche dans le document"), L.T("Recherche et zoom")),
        new("zoomout", L.T("Zoom arrière"), L.T("Recherche et zoom")),
        new("zoom", L.T("Niveau de zoom"), L.T("Recherche et zoom")),
        new("zoomin", L.T("Zoom avant"), L.T("Recherche et zoom")),
        new("layout", L.T("Mode d'affichage"), L.T("Affichage du document")),
        new("fitwidth", L.T("Ajuster à la largeur"), L.T("Affichage du document")),
        new("fitpage", L.T("Ajuster à la page"), L.T("Affichage du document")),
        new("rotate", L.T("Pivoter"), L.T("Affichage du document")),
        new("colors", L.T("Couleurs du document"), L.T("Affichage du document")),
        new("fullscreen", L.T("Plein écran"), L.T("Affichage du document")),
        new("annot", L.T("Annotations"), L.T("Outils")),
        new("favorite", L.T("Favoris"), L.T("Outils")),
        new("print", L.T("Imprimer"), L.T("Outils")),
    };

    public static bool IsHidden(IEnumerable<string>? hidden, string id)
    {
        if (hidden == null) return false;
        foreach (string h in hidden) if (string.Equals(h, id, StringComparison.Ordinal)) return true;
        return false;
    }

    /// <summary>
    /// Pour une suite d'elements (separateur ou non, visible ou non) : quels separateurs afficher ?
    /// Un separateur n'apparait que s'il y a au moins un element visible avant ET apres lui (jusqu'au separateur suivant) :
    /// pas de separateur en tete, en queue, ni de separateurs doubles.
    /// </summary>
    public static bool[] DividerVisibility(IReadOnlyList<(bool IsDivider, bool Visible)> children)
    {
        int n = children.Count;
        var result = new bool[n];
        int pending = -1;            // dernier separateur rencontre depuis le dernier contenu visible
        bool contentBefore = false;  // du contenu visible a deja ete vu
        bool segmentHasContent = false;
        for (int i = 0; i < n; i++)
        {
            if (children[i].IsDivider)
            {
                if (segmentHasContent) { pending = i; segmentHasContent = false; }
                // sinon : separateur double ou en tete -> reste masque
            }
            else if (children[i].Visible)
            {
                if (pending >= 0 && contentBefore) { result[pending] = true; }
                pending = -1;
                segmentHasContent = true;
                contentBefore = true;
            }
        }
        return result;
    }
}
