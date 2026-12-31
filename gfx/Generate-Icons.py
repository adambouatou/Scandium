#!/usr/bin/env python3
# Genere les icones Scandium (application + fichiers) a partir des dessins fournis, UN DESSIN PAR TAILLE :
# gfx/svg/by-size/<N>x<N>/Scandium-icon.svg et Scandium-file.svg (16, 22, 24, 32, 48, 64, 128).
# Chaque taille cible utilise le dessin de la taille la plus proche ; il est rendu directement (sans reechantillonnage)
# quand la taille correspond exactement, pour garder des aretes nettes.
# Usage (Python 3 + Pillow + rsvg-convert) :  python Generate-Icons.py
import math, os, re, struct, subprocess, sys, io
from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
SRC = os.path.join(HERE, 'svg', 'by-size')
OUT = HERE                            # ce dossier gfx
MSIX = os.path.join(HERE, '..', 'msix', 'Assets')
SIZES = [16, 20, 24, 32, 40, 48, 64, 96, 128, 256]
DESIGNS = [16, 22, 24, 32, 48, 64, 128]
# taille cible -> dessin utilise (a egalite on prend le plus simple en dessous de 48, le plus detaille a partir de 48)
PICK = {16: 16, 20: 22, 24: 24, 30: 32, 32: 32, 36: 32, 40: 32, 44: 48, 48: 48, 60: 64, 64: 64,
        72: 64, 80: 64, 96: 128, 128: 128, 256: 128}


def _pick(N):
    if N in PICK:
        return PICK[N]
    return min(DESIGNS, key=lambda d: (abs(d - N), d if N < 48 else -d))


def _load(kind, N):
    d = _pick(N)
    s = open(os.path.join(SRC, f'{d}x{d}', f'Scandium-{kind}.svg'), encoding='utf-8').read()
    s = re.sub(r'<metadata>.*?</metadata>', '', s, flags=re.S)         # manifeste C2PA : inutile au rendu
    return re.sub(r'(<svg[^>]*?)\swidth="\d+"\s+height="\d+"', rf'\1 width="{N}" height="{N}"', s, count=1)


def app_svg(N):
    return _load('icon', N)


def file_svg(N):
    return _load('file', N)


# ------------------------------------------------------------------ rendu
def render(svgtxt, N, path):
    """Dessin d'origine, rendu vectoriel. Petites tailles : rendu x4 puis reduction Lanczos + leger renforcement (nettete)."""
    from PIL import ImageFilter
    tmp = path + '.svg'
    open(tmp, 'w', encoding='utf-8').write(svgtxt)
    if N <= 64 and N not in DESIGNS:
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
    for name, fn in (('Scandium', app_svg), ('ScandiumDoc', file_svg)):
        imgs = []
        for N in SIZES:
            svgtxt = fn(N)
            p = os.path.join(OUT, 'png', f'{name}-{N}x{N}x32.png')
            render(svgtxt, N, p)
            imgs.append((N, p))
        ico(imgs, os.path.join(OUT, f'{name}.ico'))
    tiles(MSIX)
    print('ok : icones et logos MSIX regeneres')
