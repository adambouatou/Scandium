#!/usr/bin/env python3
# Genere les icones Scandium (application + fichiers) selon les regles officielles Microsoft / Fluent :
#  - une seule metaphore : la page que l'on tourne (le coin se replie et laisse voir la page suivante)
#  - pas de typographie, peu de calques, vue de face, ombres portees entre calques
#  - degrades discrets (angle 120 deg, lumiere en haut a gauche), une teinte en 3 valeurs, contraste >= 3:1 sur au moins la moitie
#  - grille 48x48 (dessin en 256 = 48 x 5,333), simplification sous 48 px
# Usage (Python 3 + Pillow + rsvg-convert) :  python Generate-Icons.py
import math, os, struct, subprocess, sys, io
from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
OUT = HERE                            # ce dossier gfx
MSIX = os.path.join(HERE, '..', 'msix', 'Assets')
SIZES = [16, 20, 24, 32, 40, 48, 64, 96, 128, 256]
U = 256 / 48                          # une unite de la grille 48x48


def level(N):
    """niveau de detail : 0 = 16-24 px, 1 = 32-40 px, 2 = 48 px et plus"""
    return 0 if N <= 24 else 1 if N <= 40 else 2


def defs(N):
    lv = level(N)
    sd, dy = (1.6, 2.5) if lv == 0 else (3.2, 4.5) if lv == 1 else (5.5, 7)
    s2, d2 = (1.0, 1.5) if lv == 0 else (2.2, 3) if lv == 1 else (3.2, 4)
    return f"""<defs>
<linearGradient id="front" gradientUnits="userSpaceOnUse" x1="48" y1="22" x2="208" y2="234" gradientTransform="rotate(0)"><stop offset="0" stop-color="#16b3c4"/><stop offset=".55" stop-color="#1a7fdc"/><stop offset="1" stop-color="#2a4fc2"/></linearGradient>
<linearGradient id="back" gradientUnits="userSpaceOnUse" x1="58" y1="12" x2="218" y2="234"><stop offset="0" stop-color="#9ff0e4"/><stop offset="1" stop-color="#5fc3f0"/></linearGradient>
<linearGradient id="flap" gradientUnits="userSpaceOnUse" x1="144" y1="170" x2="208" y2="234"><stop offset="0" stop-color="#e9fffb"/><stop offset="1" stop-color="#8fdcf2"/></linearGradient>
<linearGradient id="fpage" gradientUnits="userSpaceOnUse" x1="48" y1="22" x2="208" y2="234"><stop offset="0" stop-color="#ffffff"/><stop offset="1" stop-color="#e1ebf7"/></linearGradient>
<linearGradient id="ink" gradientUnits="userSpaceOnUse" x1="70" y1="0" x2="190" y2="0"><stop offset="0" stop-color="#16a7c4"/><stop offset="1" stop-color="#2a57c8"/></linearGradient>
<filter id="sh" x="-25%" y="-20%" width="150%" height="150%"><feGaussianBlur in="SourceAlpha" stdDeviation="{sd}" result="a"/><feOffset in="a" dy="{dy}" result="b"/><feFlood flood-color="#06193a" flood-opacity=".30" result="c"/><feComposite in="c" in2="b" operator="in" result="d"/><feMerge><feMergeNode in="d"/><feMergeNode in="SourceGraphic"/></feMerge></filter>
<filter id="sh2" x="-30%" y="-30%" width="170%" height="170%"><feGaussianBlur in="SourceAlpha" stdDeviation="{s2}" result="a"/><feOffset in="a" dx="{-d2 * .5}" dy="{d2}" result="b"/><feFlood flood-color="#06193a" flood-opacity=".32" result="c"/><feComposite in="c" in2="b" operator="in" result="d"/><feMerge><feMergeNode in="d"/><feMergeNode in="SourceGraphic"/></feMerge></filter>
</defs>"""


def rrect(x0, y0, x1, y1, r):
    return (f'M{x0 + r} {y0} H{x1 - r} A{r} {r} 0 0 1 {x1} {y0 + r} V{y1 - r} A{r} {r} 0 0 1 {x1 - r} {y1} '
            f'H{x0 + r} A{r} {r} 0 0 1 {x0} {y1 - r} V{y0 + r} A{r} {r} 0 0 1 {x0 + r} {y0} Z')


def cut_page(x0, y0, x1, y1, r, c):
    """page dont le coin inferieur droit est replie : diagonale entre (x1-c, y1) et (x1, y1-c)"""
    return (f'M{x0 + r} {y0} H{x1 - r} A{r} {r} 0 0 1 {x1} {y0 + r} V{y1 - c} L{x1 - c} {y1} '
            f'H{x0 + r} A{r} {r} 0 0 1 {x0} {y1 - r} V{y0 + r} A{r} {r} 0 0 1 {x0 + r} {y0} Z')


# Geometrie commune (unites 256 ; page 30 x 40 de la grille 48)
X0, Y0, X1, Y1 = 48, 22, 208, 234
R = 2 * U                              # coin exterieur : 2 px a 48x48
C = 62                                 # taille du pli
FR = 1 * U                             # coin interieur : 1 px a 48x48


def flap():
    """coin replie : triangle symetrique de la coupe (le dos de la page), pose sur la page"""
    a, b, c = (X1 - C, Y1), (X1, Y1 - C), (X1 - C, Y1 - C)
    d = f'M{a[0]} {a[1]} L{b[0]} {b[1]} L{c[0]} {c[1]} Z'
    return (f'<g filter="url(#sh2)"><path d="{d}" fill="url(#flap)" stroke="url(#flap)" stroke-width="{FR * 1.6:.1f}" stroke-linejoin="round"/></g>')


def lines(lv, fill, op=1.0):
    """lignes de texte : detail litteral uniquement sur le calque principal"""
    if lv == 0:
        spec = [(72, 74, 92), (72, 110, 92)]
        h = 22
    else:
        spec = [(72, 76, 96), (72, 106, 96), (72, 136, 60)]
        h = 15 if lv == 1 else 14
    out = ''
    for x, y, w in spec:
        out += f'<rect x="{x}" y="{y}" width="{w}" height="{h}" rx="{h / 2}" fill="{fill}" fill-opacity="{op}"/>'
    return out


def wrap(N, body, box):
    """box = emprise reelle du dessin (ombre comprise) ; recadre pour remplir le carre (marge ~6 %)."""
    x0, y0, x1, y1 = box
    k = 240 / max(x1 - x0, y1 - y0)
    tx, ty = 128 - k * (x0 + x1) / 2, 128 - k * (y0 + y1) / 2
    return (f'<svg xmlns="http://www.w3.org/2000/svg" width="{N}" height="{N}" viewBox="0 0 256 256">'
            f'{defs(N)}<g transform="translate({tx:.2f} {ty:.2f}) scale({k:.4f})">{body}</g></svg>')


APP_BOX = (34, 2, 228, 252)
FILE_BOX = (34, 6, 224, 252)


def app_svg(N):
    lv = level(N)
    # calque 2 : page suivante (teinte claire), un peu decalee vers le haut et la droite
    back = f'<g filter="url(#sh)"><path d="{rrect(X0 + 10, Y0 - 10, X1 + 10, Y1, R)}" fill="url(#back)"/></g>'
    # calque 1 : page courante (teinte principale), coin replie
    front = f'<g filter="url(#sh2)"><path d="{cut_page(X0, Y0, X1, Y1, R, C)}" fill="url(#front)"/></g>'
    body = back + front + lines(lv, '#ffffff', .95) + flap()
    return wrap(N, body, APP_BOX)


def file_svg(N):
    lv = level(N)
    page = f'<path d="{cut_page(X0, Y0, X1, Y1, R, C)}" fill="url(#fpage)"/>'
    edge = f'<path d="{cut_page(X0, Y0, X1, Y1, R, C)}" fill="none" stroke="#8fa6c6" stroke-width="{3 if lv else 9}" stroke-linejoin="round"/>'
    back = f'<path d="{rrect(X0 + 10, Y0 - 10, X1 + 10, Y1, R)}" fill="url(#back)"/>'
    body = f'<g filter="url(#sh)">{back}{page}{edge}</g>' + lines(lv, 'url(#ink)') + flap()
    return wrap(N, body, FILE_BOX)


# ------------------------------------------------------------------ rendu
def render(svgtxt, N, path):
    """Dessin d'origine, rendu vectoriel. Petites tailles : rendu x4 puis reduction Lanczos + leger renforcement (nettete)."""
    from PIL import ImageFilter
    tmp = path + '.svg'
    open(tmp, 'w', encoding='utf-8').write(svgtxt)
    if N <= 64:
        big = path + '.big.png'
        subprocess.run(['rsvg-convert', '-w', str(N * 4), '-h', str(N * 4), tmp, '-o', big], check=True)
        im = Image.open(big).convert('RGBA')
        # on travaille en alpha premultiplie pour ne pas salir les bords transparents
        im = im.resize((N, N), Image.LANCZOS)
        rgb = im.convert('RGB').filter(ImageFilter.UnsharpMask(radius=0.7, percent=70, threshold=0))
        rgb.putalpha(im.getchannel('A'))
        rgb.save(path)
        os.remove(big)
    else:
        subprocess.run(['rsvg-convert', '-w', str(N), '-h', str(N), tmp, '-o', path], check=True)
    os.remove(tmp)


def ico(images, path):
    """images: liste de (taille, chemin png). BMP 32 bits <= 48 px, PNG au-dela (comme SumatraPDF)."""
    entries, blobs = [], []
    for N, p in images:
        im = Image.open(p).convert('RGBA')
        assert im.size == (N, N)
        if N <= 48:
            px = im.load()
            rows = b''
            for y in range(N - 1, -1, -1):
                for x in range(N):
                    r, g, b, a = px[x, y]
                    rows += bytes((b, g, r, a))
            mask = b'\x00' * (((N + 31) // 32 * 4) * N)
            hdr = struct.pack('<IiiHHIIiiII', 40, N, 2 * N, 1, 32, 0, len(rows) + len(mask), 0, 0, 0, 0)
            blob = hdr + rows + mask
        else:
            blob = open(p, 'rb').read()
        entries.append((N, blob))
    out = struct.pack('<HHH', 0, 1, len(entries))
    off = 6 + 16 * len(entries)
    for N, blob in entries:
        out += struct.pack('<BBBBHHII', N % 256, N % 256, 0, 0, 1, 32, len(blob), off)
        off += len(blob)
    open(path, 'wb').write(out + b''.join(x[1] for x in entries))


def tiles(outdir):
    """Logos du paquet MSIX : l'icone est redessinee a chaque taille (jamais agrandie ni reduite apres coup).
    Pour que Windows n'agrandisse jamais une image trop petite (icone floue), on fournit TOUTES les variantes :
    scale-100/125/150/200/400 pour les tuiles, et targetsize-N (barre des taches, Demarrer, Alt+Tab...) + FileLogo (icone des fichiers)."""
    os.makedirs(outdir, exist_ok=True)
    def put(name, w, h, icon, fn=None):
        fn = fn or app_svg
        im = Image.new('RGBA', (w, h), (0, 0, 0, 0))
        tmp = os.path.join(outdir, '_t.png')
        render(fn(icon), icon, tmp)
        ic = Image.open(tmp).convert('RGBA'); os.remove(tmp)
        im.paste(ic, ((w - icon) // 2, (h - icon) // 2), ic)
        im.save(os.path.join(outdir, name))

    SCALES = (100, 125, 150, 200, 400)
    TARGETS = (16, 20, 24, 30, 32, 36, 40, 44, 48, 60, 64, 72, 80, 96, 256)

    # Icone de l'application (liste Demarrer, barre des taches, Alt+Tab, Explorateur)
    put('Square44x44Logo.png', 44, 44, 44)
    for sc in SCALES:
        n = round(44 * sc / 100); put(f'Square44x44Logo.scale-{sc}.png', n, n, n)
    for n in TARGETS:
        put(f'Square44x44Logo.targetsize-{n}.png', n, n, n)
        put(f'Square44x44Logo.targetsize-{n}_altform-unplated.png', n, n, n)
        put(f'Square44x44Logo.targetsize-{n}_altform-lightunplated.png', n, n, n)

    # Tuiles : memes dimensions que SumatraPDF (src/gfx/appx : 44, 150, 310x150, 310x310) ; l'icone occupe ~88 % de la tuile
    # (SumatraPDF : 132 px sur 150), au lieu de 75 % auparavant (icone qui paraissait petite).
    put('Square71x71Logo.png', 71, 71, 62)
    put('Square150x150Logo.png', 150, 150, 132)
    put('Wide310x150Logo.png', 310, 150, 132)
    put('Square310x310Logo.png', 310, 310, 200)
    put('StoreLogo.png', 50, 50, 50)
    for sc in SCALES:
        k = sc / 100
        w71, w150, ww, hh, w310, st = round(71 * k), round(150 * k), round(310 * k), round(150 * k), round(310 * k), round(50 * k)
        put(f'Square71x71Logo.scale-{sc}.png', w71, w71, round(62 * k))
        put(f'Square150x150Logo.scale-{sc}.png', w150, w150, round(132 * k))
        put(f'Wide310x150Logo.scale-{sc}.png', ww, hh, round(132 * k))
        put(f'Square310x310Logo.scale-{sc}.png', w310, w310, round(200 * k))
        put(f'StoreLogo.scale-{sc}.png', st, st, st)

    # Icone des fichiers associes (PDF, XPS, EPUB...) : dessin « document » de Scandium
    put('FileLogo.png', 44, 44, 44, file_svg)
    for sc in SCALES:
        n = round(44 * sc / 100); put(f'FileLogo.scale-{sc}.png', n, n, n, file_svg)
    for n in TARGETS:
        put(f'FileLogo.targetsize-{n}.png', n, n, n, file_svg)


if __name__ == '__main__':
    os.makedirs(os.path.join(OUT, 'png'), exist_ok=True)
    os.makedirs(os.path.join(OUT, 'svg', 'by-size'), exist_ok=True)
    for name, fn in (('Scandium', app_svg), ('ScandiumDoc', file_svg)):
        imgs = []
        for N in SIZES:
            svgtxt = fn(N)
            open(os.path.join(OUT, 'svg', 'by-size', f'{name}-{N}.svg'), 'w', encoding='utf-8').write(svgtxt)
            p = os.path.join(OUT, 'png', f'{name}-{N}x{N}x32.png')
            render(svgtxt, N, p)
            imgs.append((N, p))
        ico(imgs, os.path.join(OUT, f'{name}.ico'))
    for name, fn in (('Scandium-icon', app_svg), ('Scandium-file', file_svg)):
        open(os.path.join(OUT, 'svg', name + '.svg'), 'w', encoding='utf-8').write(fn(256))
    tiles(MSIX)
    print('ok : icones et logos MSIX regeneres')
