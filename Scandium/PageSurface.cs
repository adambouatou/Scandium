// =============================================================================
//  PageSurface.cs
//  Le canevas qui contient toutes les pages. En plus d'un Canvas ordinaire, il
//  permet de changer le curseur de la souris (WinUI 3 ne l'autorise que depuis
//  la classe de l'element).
// =============================================================================
using System.Collections.Generic;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml.Controls;

namespace Scandium;

public sealed class PageSurface : Canvas
{
    private static readonly Dictionary<InputSystemCursorShape, InputCursor> Cursors = new();
    private InputSystemCursorShape? _current;

    public void SetCursorShape(InputSystemCursorShape shape)
    {
        if (_current == shape) return;
        _current = shape;

        if (!Cursors.TryGetValue(shape, out InputCursor? cursor))
        {
            cursor = InputSystemCursor.Create(shape);
            Cursors[shape] = cursor;
        }
        ProtectedCursor = cursor;
    }
}
