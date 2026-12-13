#!/usr/bin/env python3
# Genere les icones Scandium taille par taille (comme gfx/ de SumatraPDF) a partir des deux SVG d'origine.
# Usage (Python 3 + Pillow + rsvg-convert) :  python Generate-Icons.py
import math, os, re, struct, subprocess, sys, io
from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
SRC = os.path.join(HERE, 'svg')      # Scandium-icon.svg et Scandium-file.svg (vos dessins d'origine)
OUT = HERE                            # ce dossier gfx
MSIX = os.path.join(HERE, '..', 'msix', 'Assets')
SIZES = [16, 20, 24, 32, 40, 48, 64, 96, 128, 256]

app_src = open(os.path.join(SRC, 'Scandium-icon.svg'), encoding='utf-8').read()
file_src = open(os.path.join(SRC, 'Scandium-file.svg'), encoding='utf-8').read()

# glyphe "Sc" (chemins de l'icone d'origine : evite de dependre d'une police)
GLYPH = re.findall(r'<path d="(M 28\.0 33\.6[^"]*)"', app_src) + re.findall(r'<path d="(M 34\.5 31\.1[^"]*)"', app_src)
assert len(GLYPH) == 2
GW, GCX, GCY = 8.3, 32.15, 32.35        # largeur et centre du glyphe d'origine


def glyph(cx, cy, width, fill='#fff', opacity=0.98, extra=''):
    s = width / GW
    paths = ''.join(f'<path d="{d}"/>' for d in GLYPH)
    return (f'<g fill="{fill}" fill-opacity="{opacity}" {extra} transform="translate({cx:.3f} {cy:.3f}) scale({s:.4f}) translate({-GCX} {-GCY})">{paths}</g>')


DEFS = '''<defs>
<linearGradient id="face" x1="12%" y1="5%" x2="88%" y2="95%"><stop offset="0" stop-color="#fff"/><stop offset=".4" stop-color="#f1f5f9"/><stop offset=".8" stop-color="#e2e8f0"/><stop offset="1" stop-color="#cbd5e1"/></linearGradient>
<linearGradient id="bevel" x1="0" y1="0" x2="1" y2="1"><stop offset="0" stop-color="#fff"/><stop offset=".5" stop-color="#cbd5e1"/><stop offset="1" stop-color="#64748b"/></linearGradient>
<radialGradient id="ruby" cx="30%" cy="24%" r="72%"><stop offset="0" stop-color="#ffb3c1"/><stop offset=".22" stop-color="#ff4d6d"/><stop offset=".58" stop-color="#e11d48"/><stop offset=".88" stop-color="#881337"/><stop offset="1" stop-color="#4c0519"/></radialGradient>
<radialGradient id="elec" cx="30%" cy="25%" r="72%"><stop offset="0" stop-color="#e2e8f0"/><stop offset=".35" stop-color="#78868e"/><stop offset=".8" stop-color="#475569"/><stop offset="1" stop-color="#1e293b"/></radialGradient>
<linearGradient id="docBg" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#fff"/><stop offset="1" stop-color="#f3f6fa"/></linearGradient>
<filter id="sh" x="-25%" y="-25%" width="150%" height="150%"><feDropShadow dx="0" dy="{DY}" stdDeviation="{SD}" flood-color="#0f172a" flood-opacity=".28"/></filter>
</defs>'''


def defs(dy=1, sd=1):
    return DEFS.replace('{DY}', str(dy)).replace('{SD}', str(sd))


def svg(N, body, extra_defs=''):
    return f'<svg xmlns="http://www.w3.org/2000/svg" width="{N}" height="{N}" viewBox="0 0 {N} {N}">{defs()}{body}</svg>'


def ruby_ball(cx, cy, r, hl=True):
    s = f'<circle cx="{cx:.2f}" cy="{cy:.2f}" r="{r:.2f}" fill="url(#ruby)"/>'
    if hl and r >= 2.5:
        s += (f'<ellipse cx="{cx - .30 * r:.2f}" cy="{cy - .38 * r:.2f}" rx="{.52 * r:.2f}" ry="{.30 * r:.2f}" transform="rotate(-26 {cx - .30 * r:.2f} {cy - .38 * r:.2f})" fill="#fff" fill-opacity=".55"/>')
    return s


def dots(cx, cy, R, k, dr, fill):
    out = ''
    for i in range(k):
        a = -math.pi / 2 + 2 * math.pi * i / k
        out += f'<circle cx="{cx + R * math.cos(a):.2f}" cy="{cy + R * math.sin(a):.2f}" r="{dr}" fill="{fill}"/>'
    return out


# ------------------------------------------------------------------ icone de l'application
# (marge, rayon coin %, noyau %, anneaux [(rayon %, electrons)], trait, rayon electron, glyphe)
APP = {
    16: (1, .27, .37, [], 1.0, 0, False),
    20: (1, .27, .37, [], 1.0, 0, False),
    24: (1, .27, .36, [], 1.0, 0, False),
    32: (1, .26, .27, [(.37, 2)], 1.0, 1.2, False),
    40: (2, .25, .25, [(.34, 2), (.42, 0)], 1.0, 1.2, True),
    48: (2, .25, .23, [(.32, 2), (.40, 6)], 1.0, 1.3, True),
    64: (3, .25, .21, [(.30, 2), (.37, 8), (.44, 0)], 1.1, 1.4, True),
}


def app_svg(N):
    if True:                                   # dessin d'origine, recadre sur la tuile (moins de marge)
        s = app_src.replace('viewBox="0 0 64 64" width="64" height="64"', f'viewBox="9.2 9.2 45.6 45.6" width="{N}" height="{N}"')
        assert f'width="{N}"' in s
        return s
    m, rc_, core, rings, sw, dr, gl = APP[max(k for k in APP if k <= N)]
    t = N - 2 * m
    c = N / 2
    r = max(3, round(rc_ * t))
    b = f'<rect x="{m}" y="{m}" width="{t}" height="{t}" rx="{r}" fill="url(#face)"/>'
    if N >= 48:
        b += f'<rect x="{m + .5}" y="{m + .5}" width="{t - 1}" height="{t - 1}" rx="{r - .5}" fill="none" stroke="url(#bevel)" stroke-width="1"/>'
        b += f'<rect x="{m + 1.5}" y="{m + 1.5}" width="{t - 3}" height="{t - 3}" rx="{r - 1.5}" fill="none" stroke="#fff" stroke-opacity=".8" stroke-width="1"/>'
    else:
        b += f'<rect x="{m + .5}" y="{m + .5}" width="{t - 1}" height="{t - 1}" rx="{r - .5}" fill="none" stroke="#8494aa" stroke-width="1"/>'
        if N >= 32:
            b += f'<rect x="{m + 1.5}" y="{m + 1.5}" width="{t - 3}" height="{t - 3}" rx="{r - 1.5}" fill="none" stroke="#fff" stroke-opacity=".85" stroke-width="1"/>'
    ring_col = '#8696ad'
    for rr, k in rings:
        R = rr * t
        b += f'<circle cx="{c}" cy="{c}" r="{R:.2f}" fill="none" stroke="{ring_col}" stroke-width="{sw}"/>'
        if k:
            b += dots(c, c, R, k, dr, 'url(#elec)' if N >= 48 else '#334155')
    rc = core * t
    b += ruby_ball(c, c, rc)
    if gl:
        b += glyph(c + .1, c + .35 * 0, 1.28 * rc, extra='')
    sh = ''
    if N >= 64:
        b = f'<g filter="url(#sh)">{b}</g>'
    return f'<svg xmlns="http://www.w3.org/2000/svg" width="{N}" height="{N}" viewBox="0 0 {N} {N}">{defs(1, 1.2)}{b}</svg>'


# ------------------------------------------------------------------ icone des fichiers
def file_svg(N):
    if True:
        s = file_src.replace('viewBox="0 0 128 128" width="128" height="128"', f'viewBox="2.5 8 114 114" width="{N}" height="{N}"')
        assert f'width="{N}"' in s
        # le texte "Sc" (police Arial) devient un trace vectoriel : rendu identique sur tous les systemes
        g = glyph(0, 0.1, 8.0)
        s, n = re.subn(r'<text[^>]*>Sc</text>', g, s)
        assert n == 1
        return s
    m = 1 if N <= 48 else 2
    H = N - 2 * m
    s = H / 106.0
    ox = round((N - 93 * s) / 2)
    X = lambda v: round(ox + (v - 13) * s)
    Y = lambda v: round(m + (v - 12) * s)
    w = 1 if N <= 48 else 2                      # epaisseur du contour de la page
    x0, x1, y0, y1 = X(38), X(106), m, N - m
    fc = max(3, round(20 * s))
    def poly(a, b, c_, d_, cut):
        return f'{a},{b} {c_ - cut},{b} {c_},{b + cut} {c_},{d_} {a},{d_}'
    body = f'<polygon points="{poly(x0, y0, x1, y1, fc)}" fill="#707880"/>'
    body += f'<polygon points="{poly(x0 + w, y0 + w, x1 - w, y1 - w, max(1, fc - w))}" fill="url(#docBg)"/>'
    body += f'<polygon points="{x1 - fc},{y0} {x1 - fc},{y0 + fc} {x1},{y0 + fc}" fill="#707880"/>'
    body += f'<polygon points="{x1 - fc + w},{y0 + w} {x1 - fc + w},{y0 + fc - w} {x1 - w},{y0 + fc - w}" fill="#e2e6ea"/>' if N >= 32 else ''
    # barres rouges
    cols = ['#ee5a62', '#dc1e28', '#b3121a', '#7a070d']
    nb = 3 if N <= 24 else 4
    pitch = max(2, round(12 * s)) if N > 24 else 2
    hb = 1 if N <= 24 else max(2, round(5.5 * s))
    bx0 = X(66); bx1 = min(X(100), x1 - w - 1)
    by = Y(48) if N > 24 else Y(46)
    cc = cols if nb == 4 else ['#dc1e28', '#b3121a', '#7a070d']
    for i in range(nb):
        body += f'<rect x="{bx0}" y="{by + i * pitch}" width="{bx1 - bx0}" height="{hb}" fill="{cc[i]}" shape-rendering="crispEdges"/>'
    # pastille Scandium
    if N <= 24:                                    # tres petit : simple bille rubis cerclee de blanc, sans pastille
        bs = round(N * .44)
        cx, cy = ox + bs / 2 + 1, round(Y(63))
        badge = f'<circle cx="{cx}" cy="{cy}" r="{bs / 2 + 1}" fill="#fff"/>' + ruby_ball(cx, cy, bs / 2)
        return f'<svg xmlns="http://www.w3.org/2000/svg" width="{N}" height="{N}" viewBox="0 0 {N} {N}">{defs(1, 1.2)}{body}{badge}</svg>'
    bs = max(7, round(48 * s * 1.12))
    bx, by_ = ox, round((Y(63)) - bs / 2)
    bc = bs / 2
    badge = f'<rect x="{bx}" y="{by_}" width="{bs}" height="{bs}" rx="{max(2, round(.25 * bs))}" fill="#fff"/>'
    badge += f'<rect x="{bx + .5}" y="{by_ + .5}" width="{bs - 1}" height="{bs - 1}" rx="{max(1.5, round(.25 * bs) - .5)}" fill="none" stroke="#9aa8bb" stroke-width="1"/>'
    cx, cy = bx + bc, by_ + bc
    if bs >= 20:
        badge += f'<circle cx="{cx}" cy="{cy}" r="{.40 * bs:.2f}" fill="none" stroke="#8696ad" stroke-width="1"/>'
        badge += dots(cx, cy, .40 * bs, 2, 1.1, '#334155')
    rc = .30 * bs if bs < 20 else .27 * bs
    badge += ruby_ball(cx, cy, rc)
    if bs >= 30:
        badge += glyph(cx, cy, 1.28 * rc)
    if N >= 48:
        badge = f'<g filter="url(#sh)">{badge}</g>'
    return f'<svg xmlns="http://www.w3.org/2000/svg" width="{N}" height="{N}" viewBox="0 0 {N} {N}">{defs(1, 1.2)}{body}{badge}</svg>'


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
    tiles(MSIX)
    print('ok : icones et logos MSIX regeneres')
