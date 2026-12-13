// =============================================================================
//  NavHistory.cs - historique "Precedent / Suivant" (Alt+Gauche / Alt+Droite)
//  Meme logique que DisplayModel::AddNavPoint / Navigate de SumatraPDF :
//  on enregistre la position avant chaque saut (lien, sommaire, aller a la page,
//  recherche) ; 50 positions au maximum.
// =============================================================================
using System.Collections.Generic;

namespace Scandium;

/// <summary>
/// Position de lecture : page (1-based) et position du coin haut-gauche de la vue sur la page,
/// en fraction de la taille de la page. -1 = "marge visible" (on ne se souvient de rien).
/// </summary>
internal readonly record struct ScrollState(int Page, double X, double Y);

internal sealed class NavHistory
{
    private const int MaxLength = 50;
    private readonly List<ScrollState> _points = new();
    private int _index;    // position courante dans la liste

    public bool CanNavigate(int dir) => dir < 0 ? _index >= -dir : _index + dir < _points.Count;

    /// <summary>Memorise la position courante avant un saut. Supprime l'historique "Suivant".</summary>
    public void Add(ScrollState current)
    {
        if (_index < _points.Count)
            _points.RemoveRange(_index, _points.Count - _index);

        if (_index > 0 && _points[_index - 1] == current)
            return;     // pas deux fois la meme position

        if (_index >= MaxLength)
        {
            _points.RemoveRange(0, _index - MaxLength + 1);
            _index = MaxLength - 1;
        }
        _points.Add(current);
        _index++;
    }

    /// <summary>Se deplace de dir entrees (-1 = precedent, +1 = suivant). Renvoie la position a afficher.</summary>
    public ScrollState? Navigate(int dir, ScrollState current)
    {
        if (!CanNavigate(dir)) return null;

        // On met a jour l'entree courante pour pouvoir revenir ici.
        if (_index < _points.Count) _points[_index] = current;
        else _points.Add(current);

        _index += dir;
        return _points[_index];
    }

    public void Clear()
    {
        _points.Clear();
        _index = 0;
    }
}
