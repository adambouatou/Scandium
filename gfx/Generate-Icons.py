#!/usr/bin/env python3
# Genere les icones Scandium (style Windows 11 / Fluent) taille par taille : application + fichiers.
# Le dessin est ecrit ici en SVG (vue 256x256) avec 3 niveaux de detail pour rester net aux petites tailles.
# Usage (Python 3 + Pillow + rsvg-convert) :  python Generate-Icons.py
import math, os, struct, subprocess, sys, io
from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
OUT = HERE                            # ce dossier gfx
MSIX = os.path.join(HERE, '..', 'msix', 'Assets')
SIZES = [16, 20, 24, 32, 40, 48, 64, 96, 128, 256]

# glyphe "Sc" (trace vectoriel : aucune police necessaire). Boite d'origine : largeur 8.3, centre (32.15, 32.35)
GLYPH = ['M 28.0 33.6 H 29.1 C 29.2 34.0 29.5 34.2 30.0 34.2 C 30.5 34.2 30.8 34.0 30.8 33.5 C 30.8 33.1 30.5 32.8 29.8 32.6 L 29.5 32.5 C 28.7 32.2 28.3 31.8 28.3 31.1 C 28.3 30.3 29.0 29.8 30.0 29.8 C 31.0 29.8 31.7 30.3 31.8 31.1 H 30.7 C 30.6 30.7 30.3 30.6 30.0 30.6 C 29.6 30.6 29.3 30.8 29.3 31.1 C 29.3 31.4 29.6 31.6 30.2 31.8 L 30.6 31.9 C 31.4 32.2 31.9 32.7 31.9 33.4 C 31.9 34.3 31.1 34.9 30.0 34.9 C 28.9 34.9 28.2 34.4 28.0 33.6 Z',
         'M 34.5 31.1 C 35.4 31.1 36.1 31.6 36.3 32.4 H 35.2 C 35.1 32.1 34.8 31.9 34.5 31.9 C 33.9 31.9 33.6 32.3 33.6 33.0 C 33.6 33.6 33.9 34.1 34.5 34.1 C 34.8 34.1 35.1 33.9 35.2 33.6 H 36.3 C 36.1 34.4 35.4 34.9 34.5 34.9 C 33.3 34.9 32.5 34.1 32.5 33.0 C 32.5 31.9 33.3 31.1 34.5 31.1 Z']
GW, GCX, GCY = 8.3, 32.15, 32.35


def glyph(cx, cy, width, fill='#fff', opacity=1.0):
    s = width / GW
    paths = ''.join(f'<path d="{d}"/>' for d in GLYPH)
    return (f'<g fill="{fill}" fill-opacity="{opacity}" transform="translate({cx:.2f} {cy:.2f}) scale({s:.3f}) translate({-GCX} {-GCY})">{paths}</g>')


def level(N):
    """niveau de detail : 0 = 16-24 px, 1 = 32-40 px, 2 = 48-64 px, 3 = 96 px et plus"""
    return 0 if N <= 24 else 1 if N <= 40 else 2 if N <= 64 else 3


# ------------------------------------------------------------------ elements communs (palette Fluent)
def defs(N):
    lv = level(N)
    sd, dy, op = (2.2, 3, .30) if lv == 0 else (4, 5, .30) if lv == 1 else (7, 9, .30)
    return f"""<defs>
<linearGradient id="page" x1="0" y1="0" x2=".75" y2="1"><stop offset="0" stop-color="#ffffff"/><stop offset=".5" stop-color="#f1f6fd"/><stop offset="1" stop-color="#cddcf1"/></linearGradient>
<linearGradient id="pageShade" x1="0" y1="0" x2="0" y2="1"><stop offset=".55" stop-color="#7f9cc9" stop-opacity="0"/><stop offset="1" stop-color="#7f9cc9" stop-opacity=".30"/></linearGradient>
<linearGradient id="edge" x1="0" y1="0" x2="1" y2="1"><stop offset="0" stop-color="#fff" stop-opacity="1"/><stop offset=".45" stop-color="#fff" stop-opacity="0"/><stop offset="1" stop-color="#6f8fc4" stop-opacity=".55"/></linearGradient>
<linearGradient id="fold" x1="0" y1="0" x2="1" y2="1"><stop offset="0" stop-color="#ffffff"/><stop offset="1" stop-color="#b9cdea"/></linearGradient>
<linearGradient id="rubySheet" x1="0" y1="0" x2="1" y2="1"><stop offset="0" stop-color="#ff7a93"/><stop offset=".5" stop-color="#e8174a"/><stop offset="1" stop-color="#9b0d33"/></linearGradient>
<linearGradient id="rubySheet2" x1="0" y1="0" x2="1" y2="1"><stop offset="0" stop-color="#ffb4c3"/><stop offset="1" stop-color="#f0577a"/></linearGradient>
<radialGradient id="ruby" cx=".34" cy=".26" r=".82"><stop offset="0" stop-color="#ffc2cf"/><stop offset=".2" stop-color="#ff5577"/><stop offset=".55" stop-color="#e3103f"/><stop offset=".88" stop-color="#8f0a2c"/><stop offset="1" stop-color="#5e0620"/></radialGradient>
<radialGradient id="rubyRim" cx=".7" cy="1.02" r=".7"><stop offset="0" stop-color="#ff9db2" stop-opacity=".75"/><stop offset="1" stop-color="#ff9db2" stop-opacity="0"/></radialGradient>
<linearGradient id="orbit" x1="0" y1="0" x2="1" y2="1"><stop offset="0" stop-color="#2f7bf2"/><stop offset="1" stop-color="#7a5cf0"/></linearGradient>
<radialGradient id="elec" cx=".34" cy=".28" r=".8"><stop offset="0" stop-color="#cfe2ff"/><stop offset=".4" stop-color="#3b82f6"/><stop offset="1" stop-color="#1f3fae"/></radialGradient>
<linearGradient id="line" x1="0" y1="0" x2="1" y2="0"><stop offset="0" stop-color="#8fb0e8"/><stop offset="1" stop-color="#b9cdef"/></linearGradient>
<filter id="sh" x="-25%" y="-20%" width="150%" height="150%"><feGaussianBlur in="SourceAlpha" stdDeviation="{sd}" result="a"/><feOffset in="a" dy="{dy}" result="b"/><feFlood flood-color="#0a1a3d" flood-opacity="{op}" result="c"/><feComposite in="c" in2="b" operator="in" result="d"/><feMerge><feMergeNode in="d"/><feMergeNode in="SourceGraphic"/></feMerge></filter>
<filter id="soft" x="-30%" y="-30%" width="160%" height="160%"><feGaussianBlur stdDeviation="3"/></filter>
<filter id="tiny" x="-30%" y="-30%" width="160%" height="160%"><feGaussianBlur stdDeviation="1.6"/></filter>
</defs>"""


def page_path(x0, y0, x1, y1, r, f):
    """feuille a coins arrondis avec coin superieur droit plie"""
    return (f'M{x0 + r} {y0} H{x1 - f} L{x1} {y0 + f} V{y1 - r} A{r} {r} 0 0 1 {x1 - r} {y1} '
            f'H{x0 + r} A{r} {r} 0 0 1 {x0} {y1 - r} V{y0 + r} A{r} {r} 0 0 1 {x0 + r} {y0} Z')


def page(x0, y0, x1, y1, r, f, lv, uid=''):
    """feuille Fluent : degrade froid, liseré de lumiere, ombre interne basse, pli en relief"""
    d = page_path(x0, y0, x1, y1, r, f)
    s = ''
    if lv == 0:                                  # 16-24 px : contour fin pour que la feuille reste visible sur fond clair
        s += f'<path d="{d}" fill="#8aa2cc" stroke="#8aa2cc" stroke-width="12" stroke-linejoin="round"/>'
    s += f'<path d="{d}" fill="url(#page)"/>'
    s += f'<path d="{d}" fill="url(#pageShade)"/>'
    if lv >= 1:
        s += f'<path d="{d}" fill="none" stroke="url(#edge)" stroke-width="{2.4 if lv < 3 else 3}" stroke-linejoin="round" opacity=".95"/>'
    # pli
    fx0, fy1 = x1 - f, y0 + f
    jr = 4 if lv >= 1 else 3
    if lv >= 1:
        s += f'<path d="M{fx0 + 3} {y0 + 5} L{x1 - 4} {fy1 - 3} L{fx0 + 8} {fy1 + 9} Z" fill="#274a8a" opacity=".22" filter="url(#tiny)"/>'
    s += (f'<path d="M{fx0} {y0} L{fx0} {fy1 - jr} Q{fx0} {fy1} {fx0 + jr} {fy1} L{x1} {fy1} Z" fill="url(#fold)" '
          f'stroke="url(#fold)" stroke-width="{jr}" stroke-linejoin="round"/>')
    if lv >= 2:
        s += f'<path d="M{fx0 + 2} {y0 + 4} L{fx0 + 2} {fy1 - 2} L{x1 - 4} {fy1 - 2}" fill="none" stroke="#fff" stroke-opacity=".9" stroke-width="2.2" stroke-linejoin="round" stroke-linecap="round"/>'
    return s


def ruby_ball(cx, cy, r, lv, with_glyph=True):
    s = f'<circle cx="{cx:.2f}" cy="{cy:.2f}" r="{r:.2f}" fill="url(#ruby)"/>'
    if lv >= 1:
        s += f'<circle cx="{cx:.2f}" cy="{cy:.2f}" r="{r:.2f}" fill="url(#rubyRim)"/>'
    # reflet principal
    s += (f'<ellipse cx="{cx - .30 * r:.2f}" cy="{cy - .46 * r:.2f}" rx="{.50 * r:.2f}" ry="{.27 * r:.2f}" '
          f'transform="rotate(-28 {cx - .30 * r:.2f} {cy - .46 * r:.2f})" fill="#fff" fill-opacity="{.62 if lv else .5}"/>')
    if with_glyph and lv >= 2:
        s += glyph(cx + .01 * r, cy + .06 * r, 1.30 * r, opacity=.97)
    return s


def orbit(cx, cy, rx, ry, ang, sw, lv, electrons=()):
    """anneau d'orbite : moitie arriere dessinee avant la bille, moitie avant apres. Retourne (arriere, avant, electrons)."""
    a = math.radians(ang)
    def pt(t):
        x, y = rx * math.cos(t), ry * math.sin(t)
        return cx + x * math.cos(a) - y * math.sin(a), cy + x * math.sin(a) + y * math.cos(a)
    el = f'<ellipse rx="{rx}" ry="{ry}" fill="none" stroke="url(#orbit)" stroke-width="{sw}" stroke-linecap="round"'
    back = f'<g transform="translate({cx} {cy}) rotate({ang})"><clipPath id="cb{ang}{rx}"><rect x="{-rx - 20}" y="{-ry - 20}" width="{2 * rx + 40}" height="{ry + 20}"/></clipPath>{el} clip-path="url(#cb{ang}{rx})"/></g>'
    front = f'<g transform="translate({cx} {cy}) rotate({ang})"><clipPath id="cf{ang}{rx}"><rect x="{-rx - 20}" y="0" width="{2 * rx + 40}" height="{ry + 20}"/></clipPath>{el} clip-path="url(#cf{ang}{rx})"/></g>'
    es = ''
    for t, er in electrons:                       # t en degres sur l'ellipse (0 = droite, 90 = bas = devant)
        x, y = pt(math.radians(t))
        es += (f'<circle cx="{x:.2f}" cy="{y:.2f}" r="{er}" fill="url(#elec)"/>'
               f'<circle cx="{x - .3 * er:.2f}" cy="{y - .36 * er:.2f}" r="{.32 * er:.2f}" fill="#fff" fill-opacity=".75"/>')
    return back, front, es


def wrap(N, body, lv, box):
    """box = emprise reelle du dessin (ombre comprise) ; le dessin est recadre pour remplir le carre (marge 6 %)."""
    x0, y0, x1, y1 = box
    k = 240 / max(x1 - x0, y1 - y0)
    tx, ty = 128 - k * (x0 + x1) / 2, 128 - k * (y0 + y1) / 2
    return (f'<svg xmlns="http://www.w3.org/2000/svg" width="{N}" height="{N}" viewBox="0 0 256 256">'
            f'{defs(N)}<g transform="translate({tx:.2f} {ty:.2f}) scale({k:.4f})"><g filter="url(#sh)">{body}</g></g></svg>')


APP_BOX = (30, 34, 219, 266)
FILE_BOX = (20, 22, 216, 251)


# ------------------------------------------------------------------ icone de l'application
def app_svg(N):
    lv = level(N)
    x0, y0, x1, y1, r, f = 40, 36, 180, 228, 22, 48
    # feuille arriere : rubis, inclinee, depasse a droite (effet de pile)
    body = f'<g transform="rotate(10 {x0} {y1})"><path d="{page_path(x0, y0, x1, y1, r, 0)}" fill="url(#rubySheet)"/>'
    if lv >= 1:
        body += f'<path d="{page_path(x0, y0, x1, y1, r, 0)}" fill="none" stroke="#ffd0da" stroke-opacity=".55" stroke-width="2.4"/>'
    body += '</g>'
    body += page(x0, y0, x1, y1, r, f, lv)
    cx, cy = 110, 152
    if lv == 0:
        body += ruby_ball(cx + 2, cy + 8, 50, lv, False)
        return wrap(N, body, lv, APP_BOX)
    if lv == 1:
        b1, f1, e1 = orbit(cx, cy, 70, 26, -30, 8, lv, ((200, 8),))
        body += b1 + ruby_ball(cx, cy, 40, lv, False) + f1 + e1
        return wrap(N, body, lv, APP_BOX)
    # lignes de texte stylisees (haut de la feuille)
    body += (f'<rect x="64" y="66" width="60" height="11" rx="5.5" fill="url(#line)"/>'
             f'<rect x="64" y="86" width="40" height="11" rx="5.5" fill="url(#line)" opacity=".8"/>')
    b1, f1, e1 = orbit(cx, cy, 68, 25, -30, 4.2 if lv == 2 else 4.6, lv, ((205, 8.5), (320, 7)))
    if lv == 2:                                  # 48-64 px : une seule orbite (lisibilite)
        b1, f1, e1 = orbit(cx, cy, 70, 26, -30, 5.4, lv, ((205, 9.5),))
        b2 = f2 = e2 = ''
    else:
        b2, f2, e2 = orbit(cx, cy, 68, 25, 30, 4.6, lv, ((40, 8.5), (160, 7)))
    # ombre portee de la bille sur la feuille
    body += f'<ellipse cx="{cx + 4}" cy="{cy + 44}" rx="34" ry="8" fill="#16336e" opacity=".28" filter="url(#soft)"/>'
    body += b1 + b2 + ruby_ball(cx, cy, 38, lv) + f1 + f2 + e1 + e2
    return wrap(N, body, lv, APP_BOX)


# ------------------------------------------------------------------ icone des fichiers (PDF, XPS, EPUB...)
def file_svg(N):
    lv = level(N)
    x0, y0, x1, y1, r, f = 52, 24, 206, 232, 22, 52
    body = page(x0, y0, x1, y1, r, f, lv)
    if lv == 0:
        body += (f'<rect x="78" y="62" width="82" height="16" rx="8" fill="url(#rubySheet)"/>'
                 f'<rect x="78" y="94" width="96" height="16" rx="8" fill="url(#line)"/>')
        body += ruby_ball(88, 190, 46, lv, False)
        return wrap(N, body, lv, FILE_BOX)
    # lignes de texte
    lines = [(78, 72, 64, True), (78, 98, 100, False), (78, 122, 100, False)]
    if lv == 1:
        lines = [(78, 66, 66, True), (78, 94, 100, False), (78, 122, 100, False)]
    for x, y, w, hot in lines:
        h = 13 if lv == 1 else 11
        body += f'<rect x="{x}" y="{y}" width="{w}" height="{h}" rx="{h / 2}" fill="url(#{"rubySheet" if hot else "line"})"/>'
    cx, cy, R = 88, 190, 36
    if lv == 1:
        b1, f1, e1 = orbit(cx, cy, 56, 21, -28, 7, lv, ())
        body += b1 + ruby_ball(cx, cy, 34, lv, False) + f1
        return wrap(N, body, lv, FILE_BOX)
    b1, f1, e1 = orbit(cx, cy, 60, 22, -28, 4.4, lv, ((200, 7.5),))
    body += f'<ellipse cx="{cx + 3}" cy="{cy + 37}" rx="28" ry="7" fill="#16336e" opacity=".30" filter="url(#soft)"/>'
    body += b1 + ruby_ball(cx, cy, R, lv) + f1 + e1
    return wrap(N, body, lv, FILE_BOX)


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
