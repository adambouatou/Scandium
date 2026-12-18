// NaturalComparer.cs  -  tri "naturel" des noms de fichiers : fichier2 avant fichier10, comme l'Explorateur et SumatraPDF.
using System;
using System.Collections.Generic;

namespace Scandium;

internal sealed class NaturalComparer : IComparer<string>
{
    public static readonly NaturalComparer Instance = new();

    private static bool IsAsciiDigit(char c) => c >= '0' && c <= '9';     // seuls 0-9 : avec d'autres chiffres (arabes...) l'ordre cesserait d'etre coherent

    public int Compare(string? a, string? b)
    {
        if (ReferenceEquals(a, b)) return 0;
        if (a == null) return -1;
        if (b == null) return 1;
        int i = 0, j = 0;
        while (i < a.Length && j < b.Length)
        {
            if (IsAsciiDigit(a[i]) && IsAsciiDigit(b[j]))
            {
                int si = i, sj = j;
                while (si < a.Length && a[si] == '0') si++;                // zeros de tete ignores pour la valeur
                while (sj < b.Length && b[sj] == '0') sj++;
                int ei = si, ej = sj;
                while (ei < a.Length && IsAsciiDigit(a[ei])) ei++;
                while (ej < b.Length && IsAsciiDigit(b[ej])) ej++;
                int la = ei - si, lb = ej - sj;
                if (la != lb) return la < lb ? -1 : 1;                      // plus de chiffres = plus grand
                int c = string.CompareOrdinal(a, si, b, sj, la);
                if (c != 0) return c < 0 ? -1 : 1;
                int za = si - i, zb = sj - j;                                // meme valeur : moins de zeros d'abord
                if (za != zb) return za < zb ? -1 : 1;
                i = ei; j = ej;
                continue;
            }
            char x = char.ToUpperInvariant(a[i]), y = char.ToUpperInvariant(b[j]);
            if (x != y) return x < y ? -1 : 1;
            i++; j++;
        }
        return (a.Length - i).CompareTo(b.Length - j);
    }
}
