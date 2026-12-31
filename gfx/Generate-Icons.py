#!/usr/bin/env python3
# Icones Scandium (application + fichiers) au style Windows 11 / Fluent : formes simples, 2-3 aplats d'une meme teinte (bleu),
# silhouette franche, un seul accent (rubis). Metaphore : un document vu a la loupe = un lecteur.
# Usage (Python 3 + Pillow + rsvg-convert) :  python Generate-Icons.py
import math, os, struct, subprocess, sys, io
from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
OUT = HERE                            # ce dossier gfx
MSIX = os.path.join(HERE, '..', 'msix', 'Assets')
SIZES = [16, 20, 24, 32, 40, 48, 64, 96, 128, 256]


def level(N):
    return 0 if N <= 24 else 1 if N <= 40 else 2


def defs(N):
    lv = level(N)
    sd, dy = (1.6, 2.5) if lv == 0 else (3, 4.5) if lv == 1 else (5, 8)
    return f"""<defs>
<linearGradient id="pg" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#5fdcff"/><stop offset="1" stop-color="#1d8cf0"/></linearGradient>
<linearGradient id="pgBack" x1="0" y1="0" x2="1" y2="1"><stop offset="0" stop-color="#2468c8"/><stop offset="1" stop-color="#1a3f9a"/></linearGradient>
<linearGradient id="fold" x1="0" y1="0" x2="1" y2="1"><stop offset="0" stop-color="#ffffff"/><stop offset="1" stop-color="#b9e6ff"/></linearGradient>
<linearGradient id="white" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#ffffff"/><stop offset="1" stop-color="#e6f1fc"/></linearGradient>
<linearGradient id="glass" x1="0" y1="0" x2="1" y2="1"><stop offset="0" stop-color="#0b4fc4" stop-opacity=".55"/><stop offset="1" stop-color="#0a2f8e" stop-opacity=".75"/></linearGradient>
<linearGradient id="ruby" x1="0" y1="0" x2="1" y2="1"><stop offset="0" stop-color="#ff6f86"/><stop offset="1" stop-color="#d9153f"/></linearGradient>
<linearGradient id="inkb" x1="0" y1="0" x2="1" y2="0"><stop offset="0" stop-color="#3aa9f5"/><stop offset="1" stop-color="#1f6fe0"/></linearGradient>
<filter id="sh" x="-25%" y="-20%" width="150%" height="150%"><feGaussianBlur in="SourceAlpha" stdDeviation="{sd}" result="a"/><feOffset in="a" dy="{dy}" result="b"/><feFlood flood-color="#06183a" flood-opacity=".34" result="c"/><feComposite in="c" in2="b" operator="in" result="d"/><feMerge><feMergeNode in="d"/><feMergeNode in="SourceGraphic"/></feMerge></filter>
</defs>"""


def page_path(x0, y0, x1, y1, r, f):
    return (f'M{x0 + r} {y0} H{x1 - f} L{x1} {y0 + f} V{y1 - r} A{r} {r} 0 0 1 {x1 - r} {y1} H{x0 + r} '
            f'A{r} {r} 0 0 1 {x0} {y1 - r} V{y0 + r} A{r} {r} 0 0 1 {x0 + r} {y0} Z')


def dogear(x1, y0, f, r=7):
    return (f'<path d="M{x1 - f} {y0} V{y0 + f - r} Q{x1 - f} {y0 + f} {x1 - f + r} {y0 + f} H{x1} Z" fill="url(#fold)" '
            f'stroke="url(#fold)" stroke-width="6" stroke-linejoin="round"/>')


def lens(cx, cy, r, lv):
    """loupe : verre bleu fonce, anneau blanc, poignee rubis (l'accent Scandium)"""
    ang = math.radians(45)
    hx0, hy0 = cx + (r + 3) * math.cos(ang), cy + (r + 3) * math.sin(ang)
    L = r * 1.0
    hx1, hy1 = cx + (r + L) * math.cos(ang), cy + (r + L) * math.sin(ang)
    sw = max(10, r * .32)
    s = f'<g filter="url(#sh)"><line x1="{hx0:.1f}" y1="{hy0:.1f}" x2="{hx1:.1f}" y2="{hy1:.1f}" stroke="url(#ruby)" stroke-width="{r * .46:.1f}" stroke-linecap="round"/>'
    s += f'<circle cx="{cx}" cy="{cy}" r="{r}" fill="url(#glass)"/>'
    s += f'<circle cx="{cx}" cy="{cy}" r="{r - sw / 2 + 1:.1f}" fill="none" stroke="#ffffff" stroke-width="{sw:.1f}"/></g>'
    if lv >= 1:     # un seul reflet net sur le verre
        s += f'<path d="M{cx - r * .52:.1f} {cy - r * .08:.1f} A{r * .56:.1f} {r * .56:.1f} 0 0 1 {cx + r * .02:.1f} {cy - r * .54:.1f}" fill="none" stroke="#fff" stroke-opacity=".75" stroke-width="{r * .12:.1f}" stroke-linecap="round"/>'
    return s


def bars(x, ys, ws, h, fill, op=1):
    return ''.join(f'<rect x="{x}" y="{y}" width="{w}" height="{h}" rx="{h / 2}" fill="{fill}" fill-opacity="{op}"/>' for y, w in zip(ys, ws))


def wrap(N, body, box):
    x0, y0, x1, y1 = box
    k = 240 / max(x1 - x0, y1 - y0)
    tx, ty = 128 - k * (x0 + x1) / 2, 128 - k * (y0 + y1) / 2
    return (f'<svg xmlns="http://www.w3.org/2000/svg" width="{N}" height="{N}" viewBox="0 0 256 256">'
            f'{defs(N)}<g transform="translate({tx:.2f} {ty:.2f}) scale({k:.4f})">{body}</g></svg>')


APP_BOX = (30, 10, 250, 276)
FILE_BOX = (38, 12, 228, 262)


def app_svg(N):
    lv = level(N)
    body = f'<g filter="url(#sh)"><path d="{page_path(46, 20, 186, 208, 18, 0)}" fill="url(#pgBack)"/></g>'
    front = page_path(70, 40, 212, 232, 18, 54)
    body += f'<g filter="url(#sh)"><path d="{front}" fill="url(#pg)"/></g>' + dogear(212, 40, 54)
    if lv == 0:
        body += bars(94, (80, 112), (70, 70), 20, '#ffffff', .95)
        body += lens(168, 184, 46, lv)
    else:
        body += bars(94, (86, 114, 142), (92, 92, 40), 14 if lv == 2 else 16, '#ffffff', .95)
        body += lens(170, 186, 44, lv)
    return wrap(N, body, APP_BOX)


def file_svg(N):
    lv = level(N)
    d = page_path(52, 20, 206, 236, 16, 56)
    body = f'<g filter="url(#sh)"><path d="{d}" fill="url(#white)"/><path d="{d}" fill="none" stroke="#9db6d6" stroke-width="{3 if lv else 8}" stroke-linejoin="round"/></g>'
    body += dogear(206, 20, 56)
    if lv == 0:
        body += bars(78, (74, 108), (84, 84), 20, 'url(#inkb)')
        body += lens(150, 178, 40, lv)
    else:
        body += bars(78, (82, 110, 138), (100, 100, 50), 14 if lv == 2 else 16, 'url(#inkb)')
        body += lens(150, 184, 40, lv)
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
