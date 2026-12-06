# Como iría a Word: enderezada, la hoja aclarada, alrededor un margen del 6 % de la foto sin aclarar, y una sola compresión.
import io, time, numpy as np
from PIL import Image, ImageFilter
import mejorar as M
np.random.seed(3)
for nombre, tam in [("whatsapp", (1200, 1600)), ("12mp", (3000, 4000))]:
    for base in ["1-chueca", "9-oscura", "11-camara-mala"]:
        im = Image.open(base + ".jpg").convert("RGB").resize(tam, Image.BICUBIC)
        a = np.asarray(im, np.float32) + np.random.normal(0, 3, (tam[1], tam[0], 3))
        Image.fromarray(np.uint8(np.clip(a, 0, 255))).save("t.jpg", quality=85)
        orig = len(open("t.jpg", "rb").read())
        sin, *_ = M.mejorar("t.jpg", aclarar=False, recortar=False)      # enderezada completa
        hoja, *_ = M.mejorar("t.jpg", aclarar=True, recortar=True)       # la hoja aclarada
        sola, *_ = M.mejorar("t.jpg", aclarar=False, recortar=True)
        margen = round(0.06 * max(tam))
        W, H = hoja.width + 2 * margen, hoja.height + 2 * margen
        # El margen sale de la enderezada sin aclarar, centrada en la hoja (aprox.: la hoja está al centro en estas fotos).
        cx, cy = sin.width // 2, sin.height // 2
        lienzo = sin.crop((cx - W // 2, cy - H // 2, cx - W // 2 + W, cy - H // 2 + H))
        lienzo.paste(hoja, (margen, margen))
        r = {}
        for fmt, kw in [("PNG", {}), ("JPEG", {"quality": 92})]:
            b = io.BytesIO(); t = time.perf_counter(); lienzo.save(b, fmt, **kw); r[fmt] = (len(b.getvalue()), (time.perf_counter() - t) * 1000)
        print(f"{nombre} {base}: llegó {orig/1e6:.2f} MB; va {lienzo.size}; PNG {r['PNG'][0]/1e6:.2f} MB; JPEG92 {r['JPEG'][0]/1e6:.2f} MB; en el RTF ×2")
