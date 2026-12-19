import pymupdf, random, sys
random.seed(7)
doc = pymupdf.open()
txt = "Scandium lecteur PDF rapide. " * 40
for i in range(30):
    p = doc.new_page(width=595, height=842)
    for y in range(60, 800, 14):
        p.insert_text((40, y), txt[:95], fontsize=9)
    for k in range(250):
        x, y = random.uniform(30, 500), random.uniform(30, 780)
        p.draw_circle((x, y), random.uniform(2, 30), color=(random.random(), random.random(), random.random()), fill=(random.random(), random.random(), 1), fill_opacity=0.3)
    pix = pymupdf.Pixmap(pymupdf.csRGB, pymupdf.IRect(0, 0, 400, 300), False)
    pix.set_rect(pix.irect, (random.randrange(256), random.randrange(256), random.randrange(256)))
    p.insert_image(pymupdf.Rect(100, 300, 400, 500), pixmap=pix)
doc.save(sys.argv[1])
