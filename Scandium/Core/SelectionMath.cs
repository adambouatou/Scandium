// SelectionMath.cs  -  calculs de selection sans WinUI (testables)
namespace Scandium;

internal static class SelectionMath
{
    /// <summary>
    /// Debut et fin d'une page dans l'ordre de lecture (coins haut-gauche et bas-droite de la page NON tournee),
    /// vus sur la page tournee de 0, 90, 180 ou 270 degres, en fractions (0..1) de la largeur et de la hauteur affichees.
    /// </summary>
    public static (double sx, double sy, double ex, double ey) PageStartEnd(int rotation) =>
        (((rotation % 360) + 360) % 360) switch
        {
            90 => (1, 0, 0, 1),
            180 => (1, 1, 0, 0),
            270 => (0, 1, 1, 0),
            _ => (0, 0, 1, 1),
        };

    /// <summary>Position, sur la page tournee, d'un point (u, v) de la page non tournee (fractions). Convention MuPDF : rotation horaire.</summary>
    public static (double x, double y) ToView(int rotation, double u, double v) =>
        (((rotation % 360) + 360) % 360) switch
        {
            90 => (1 - v, u),
            180 => (1 - u, 1 - v),
            270 => (v, 1 - u),
            _ => (u, v),
        };

    /// <summary>Debut et fin du texte d'une page (fractions de la page non tournee) vus sur la page tournee.</summary>
    public static (double sx, double sy, double ex, double ey) ExtentToView(int rotation, (double Sx, double Sy, double Ex, double Ey) e)
    {
        var (sx, sy) = ToView(rotation, e.Sx, e.Sy);
        var (ex, ey) = ToView(rotation, e.Ex, e.Ey);
        return (sx, sy, ex, ey);
    }
}
