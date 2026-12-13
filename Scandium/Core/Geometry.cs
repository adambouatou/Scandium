// =============================================================================
//  Geometry.cs - petites structures geometriques (sans dependance WinUI : testables)
// =============================================================================
using System;

namespace Scandium;

internal readonly record struct PointD(double X, double Y);

internal readonly record struct SizeD(double W, double H)
{
    public bool IsEmpty => W <= 0 || H <= 0;
}

internal readonly record struct ThicknessD(double Top, double Right, double Bottom, double Left);

internal readonly record struct RectD(double X, double Y, double W, double H)
{
    public double Right => X + W;
    public double Bottom => Y + H;
    public bool IsEmpty => W <= 0 || H <= 0;

    public bool Contains(PointD p) => p.X >= X && p.X < Right && p.Y >= Y && p.Y < Bottom;

    public RectD Intersect(RectD o)
    {
        double x0 = Math.Max(X, o.X), y0 = Math.Max(Y, o.Y);
        double x1 = Math.Min(Right, o.Right), y1 = Math.Min(Bottom, o.Bottom);
        return x1 <= x0 || y1 <= y0 ? new RectD(0, 0, 0, 0) : new RectD(x0, y0, x1 - x0, y1 - y0);
    }

    public RectD Union(RectD o)
    {
        if (IsEmpty) return o;
        if (o.IsEmpty) return this;
        double x0 = Math.Min(X, o.X), y0 = Math.Min(Y, o.Y);
        double x1 = Math.Max(Right, o.Right), y1 = Math.Max(Bottom, o.Bottom);
        return new RectD(x0, y0, x1 - x0, y1 - y0);
    }

    public RectD Offset(double dx, double dy) => new(X + dx, Y + dy, W, H);
}
