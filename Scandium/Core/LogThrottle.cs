// =============================================================================
//  LogThrottle.cs  -  limite la frequence d'une meme ligne de journal
//  Une erreur qui se repete a chaque evenement de defilement remplirait le journal : on note la premiere, puis au plus une fois
//  par intervalle, en comptant les occurrences ignorees.
// =============================================================================
using System;
using System.Collections.Generic;

namespace Scandium;

public sealed class LogThrottle
{
    private readonly long _intervalMs;
    private readonly int _maxKeys;
    private readonly Dictionary<string, (long Last, int Skipped)> _state = new();
    private readonly object _gate = new();

    public LogThrottle(long intervalMs, int maxKeys = 256) { _intervalMs = intervalMs; _maxKeys = maxKeys; }

    /// <summary>Vrai si la ligne doit etre ecrite ; <paramref name="skipped"/> = nombre d'occurrences ignorees depuis la derniere ecriture.</summary>
    public bool Allow(string key, long nowMs, out int skipped)
    {
        lock (_gate)
        {
            skipped = 0;
            if (_state.TryGetValue(key, out var s))
            {
                if (nowMs - s.Last < _intervalMs) { _state[key] = (s.Last, s.Skipped + 1); return false; }
                skipped = s.Skipped;
            }
            else if (_state.Count >= _maxKeys) _state.Clear();      // borne la memoire si les cles sont trop variees
            _state[key] = (nowMs, 0);
            return true;
        }
    }
}
