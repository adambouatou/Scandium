#!/usr/bin/env python3
"""
Generate-UiIcons.py  -  jeu d'icones de l'INTERFACE (barre d'outils, menus, onglets, parametres)

Source : Fluent UI System Icons (Microsoft), licence MIT  https://github.com/microsoft/fluentui-system-icons
         (paquet npm @fluentui/svg-icons, un SVG par icone et par taille).
Sortie : - gfx/ui-icons/<nom>.svg       copies des SVG utilises (source de verite, auditables)
         - Scandium/UiIcons.cs          les memes trace, en syntaxe de geometrie WinUI, pour PathIcon

Les trace SVG utilisent une ecriture compacte (".5.5", "a2 2 0 011 1") que le lecteur de geometrie de WinUI
n'accepte pas forcement : chaque trace est relu puis reecrit avec des commandes explicites et des separateurs,
et le resultat est VERIFIE pixel pour pixel contre le SVG d'origine (rsvg-convert).

Usage : python3 gfx/Generate-UiIcons.py <dossier "icons" du paquet @fluentui/svg-icons>
"""
import os, re, subprocess, sys, shutil, hashlib

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
OUT_SVG = os.path.join(ROOT, "gfx", "ui-icons")
OUT_CS = os.path.join(ROOT, "Scandium", "UiIcons.cs")

# nom C#  ->  fichier Fluent (sans .svg)
ICONS = {
    "PanelLeft": "panel_left_20_regular",
    "FolderOpen": "folder_open_20_regular",
    "First": "previous_20_regular",
    "Last": "next_20_regular",
    "ChevronLeft": "chevron_left_20_regular",
    "ChevronRight": "chevron_right_20_regular",
    "ChevronUp": "chevron_up_20_regular",
    "ChevronDown": "chevron_down_20_regular",
    "ChevronLeftSmall": "chevron_left_12_regular",
    "ChevronRightSmall": "chevron_right_12_regular",
    "ChevronDownSmall": "chevron_down_12_regular",
    "ZoomIn": "zoom_in_20_regular",
    "ZoomOut": "zoom_out_20_regular",
    "BookOpen": "book_open_20_regular",
    "FitWidth": "arrow_autofit_width_20_regular",
    "FitPage": "page_fit_20_regular",
    "Rotate": "arrow_rotate_clockwise_20_regular",
    "Colors": "dark_theme_20_regular",
    "Annotate": "edit_20_regular",
    "FullScreen": "full_screen_maximize_20_regular",
    "Bookmark": "bookmark_20_regular",
    "BookmarkFilled": "bookmark_20_filled",
    "Print": "print_20_regular",
    "More": "more_horizontal_20_regular",
    "Menu": "line_horizontal_3_20_regular",
    "Home": "home_20_regular",
    "Document": "document_20_regular",
    "DocumentPdf": "document_pdf_20_regular",
    "Pin": "pin_20_regular",
    "PinOff": "pin_off_20_regular",
    "PinBadge": "pin_12_filled",
    "Delete": "delete_20_regular",
    "Settings": "settings_20_regular",
    "Back": "arrow_left_20_regular",
    "Globe": "globe_20_regular",
    "Toolbox": "toolbox_20_regular",
    "Open": "open_20_regular",
    "History": "history_20_regular",
    "Star": "star_20_regular",
    "Play": "play_20_regular",
    "Keyboard": "keyboard_20_regular",
}

NUM = r"[-+]?(?:\d+\.?\d*|\.\d+)(?:[eE][-+]?\d+)?"
ARITY = {"M": 2, "L": 2, "H": 1, "V": 1, "C": 6, "S": 4, "Q": 4, "T": 2, "A": 7, "Z": 0}


def fmt(tok):
    v = float(tok)
    s = ("%.4f" % v).rstrip("0").rstrip(".")
    return "0" if s in ("", "-0") else s


def tokenize(d):
    """Liste de (commande, [nombres]) ; gere "a2 2 0 011 1" (indicateurs colles) et les nombres colles (".5.5", "1-2")."""
    i, n = 0, len(d)
    cmds = []
    cur = None
    args = []

    def flush():
        nonlocal args
        if cur is not None:
            cmds.append((cur, args))
        args = []

    while i < n:
        c = d[i]
        if c in " ,\t\r\n":
            i += 1
        elif c.isalpha():
            flush()
            cur = c
            args = []
            i += 1
        else:
            up = cur.upper() if cur else ""
            if up == "A" and len(args) % 7 in (3, 4):           # indicateurs d'arc : un seul chiffre 0/1
                args.append(d[i])
                i += 1
                continue
            m = re.compile(NUM).match(d, i)
            if not m:
                raise ValueError("trace illisible pres de %r" % d[i:i + 12])
            args.append(m.group(0))
            i = m.end()
    flush()
    return cmds


def normalize(d, first):
    """Reecrit le trace avec une commande explicite par groupe d'arguments ; le premier M est absolu (regle SVG)."""
    out = []
    for idx, (cmd, args) in enumerate(tokenize(d)):
        up = cmd.upper()
        if up == "Z":
            out.append("Z")
            continue
        k = ARITY[up]
        if k == 0 or len(args) % k:
            raise ValueError("arguments incoherents pour %s : %d" % (cmd, len(args)))
        c = "M" if (idx == 0 and first) else cmd       # le premier « m » d'un trace est toujours absolu (regle SVG)
        for g in range(0, len(args), k):
            chunk = args[g:g + k]
            if up == "A":
                vals = [fmt(chunk[0]), fmt(chunk[1]), fmt(chunk[2]), chunk[3], chunk[4], fmt(chunk[5]), fmt(chunk[6])]
            else:
                vals = [fmt(x) for x in chunk]
            out.append(c + " ".join(vals))
            if up == "M":                                           # paires suivantes d'un M = segments, relatifs si le M d'origine l'etait
                c = "l" if cmd.islower() else "L"
    return "".join(out)


def svg_paths(svg_text):
    if re.search(r"<(circle|rect|ellipse|line|polygon|polyline|g)\b", svg_text):
        raise ValueError("forme non prevue (seuls les <path> sont geres)")
    ds = re.findall(r'<path\b[^>]*?\sd="([^"]+)"', svg_text)
    if not ds:
        raise ValueError("aucun <path>")
    return ds


def raster(svg, px=96):
    return subprocess.run(["rsvg-convert", "-w", str(px), "-h", str(px), "-f", "png"], input=svg.encode(), capture_output=True, check=True).stdout


def main():
    if len(sys.argv) != 2:
        print(__doc__)
        return 2
    src = sys.argv[1]
    os.makedirs(OUT_SVG, exist_ok=True)
    lines = []
    for name, base in ICONS.items():
        path = os.path.join(src, base + ".svg")
        text = open(path, encoding="utf-8").read()
        m = re.search(r'viewBox="0 0 (\d+) (\d+)"', text)
        size = int(m.group(1))
        ds = svg_paths(text)
        data = "F1 " + " ".join(normalize(d, True) for d in ds)
        # verification : le trace reecrit doit donner EXACTEMENT la meme image que le SVG d'origine
        mine = ('<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 %d %d"><path fill="#000" d="%s"/></svg>' % (size, size, " ".join(normalize(d, True) for d in ds)))
        orig = text.replace("<path ", '<path fill="#000" ', 1) if "fill=" not in text else text
        # (plusieurs <path> : on ajoute le fill partout)
        orig = re.sub(r"<path\b", '<path fill="#000"', text)
        if raster(mine) != raster(orig):
            raise SystemExit("ECART de rendu pour %s (%s)" % (name, base))
        shutil.copyfile(path, os.path.join(OUT_SVG, base + ".svg"))
        lines.append((name, base, size, data))
    with open(os.path.join(OUT_SVG, "LICENSE.txt"), "w", encoding="utf-8") as f:
        f.write("Fluent UI System Icons\nhttps://github.com/microsoft/fluentui-system-icons\n\n"
                "MIT License\n\nCopyright (c) Microsoft Corporation\n\n"
                "Permission is hereby granted, free of charge, to any person obtaining a copy of this software and associated documentation files\n"
                "(the \"Software\"), to deal in the Software without restriction, including without limitation the rights to use, copy, modify, merge,\n"
                "publish, distribute, sublicense, and/or sell copies of the Software, and to permit persons to whom the Software is furnished to do so,\n"
                "subject to the following conditions:\n\n"
                "The above copyright notice and this permission notice shall be included in all copies or substantial portions of the Software.\n\n"
                "THE SOFTWARE IS PROVIDED \"AS IS\", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF\n"
                "MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE\n"
                "FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION\n"
                "WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.\n")
    with open(OUT_CS, "w", encoding="utf-8-sig", newline="\n") as f:
        f.write("// =============================================================================\n"
                "//  UiIcons.cs  -  GENERE par gfx/Generate-UiIcons.py : ne pas modifier a la main.\n"
                "//  Icones de l'interface : Fluent UI System Icons (Microsoft), licence MIT (voir gfx/ui-icons/LICENSE.txt).\n"
                "//  Un seul jeu, un seul style (contour 1 px sur grille 20) : PathIcon suit la couleur du bouton (survol, actif, desactive, clair / sombre).\n"
                "// =============================================================================\n"
                "using Microsoft.UI.Xaml.Controls;\nusing Microsoft.UI.Xaml.Markup;\nusing Microsoft.UI.Xaml.Media;\n\nnamespace Scandium;\n\n"
                "internal static class UiIcons\n{\n")
        for name, base, size, data in lines:
            f.write('    /// <summary>%s (grille %d)</summary>\n    public const string %s = "%s";\n' % (base, size, name, data))
        f.write('''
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
''')
    print("%d icones ecrites" % len(lines))
    return 0


if __name__ == "__main__":
    sys.exit(main())
