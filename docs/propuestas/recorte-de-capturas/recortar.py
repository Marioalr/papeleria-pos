# Prototipo del recorte automático de capturas de celular (para el estudio; el de verdad sería C# con SkiaSharp).
# Tres pasos: ¿es captura? → quitar las barras de arriba y abajo → quedarse con lo que no es fondo.
import json, time
import numpy as np
from PIL import Image, ImageDraw

def recortar(im):
    w, h = im.size
    if max(w, h) / min(w, h) < 1.85:
        return None, ["no parece captura (proporción de foto)"]
    a = np.asarray(im.convert("RGB"), dtype=np.float32)
    quitado = []
    # Por renglón: su color promedio y cuánto «dibujo» tiene (texto, íconos).
    color = a.mean(axis=1)                                   # h × 3
    # Qué tanto del renglón tiene orillas fuertes (letras, íconos): la fracción de píxeles con un salto de color grande.
    dibujo = (np.abs(np.diff(a, axis=1)).sum(axis=2) > 60).mean(axis=1) * 100  # % del renglón
    cambio = np.r_[0, np.abs(np.diff(color, axis=0)).sum(axis=1)]  # cambio de color de un renglón al siguiente

    k, g = max(6, int(h * 0.006)), 4
    def frontera(desde, hasta, ultima):
        # El borde entre dos franjas parejas de distinto color (una barra y lo que sigue): arriba y abajo de él, k renglones sin dibujo
        # y casi del mismo color; entre las dos, otro color. Un renglón de texto no cuenta: tiene dibujo.
        ys = []
        for y in range(max(desde, k + g), min(hasta, h - k - g)):
            sobre, bajo = slice(y - g - k, y - g), slice(y + g, y + g + k)  # g: lo que la compresión emborrona
            if dibujo[sobre].max() > 0.05 or dibujo[bajo].max() > 0.05:
                continue
            if np.ptp(color[sobre], axis=0).max() > 12 or np.ptp(color[bajo], axis=0).max() > 12:
                continue
            if np.abs(color[sobre].mean(axis=0) - color[bajo].mean(axis=0)).sum() > 20:
                ys.append(y)
        if not ys:
            return None
        return ys[-1] if ultima else ys[0]

    # Arriba: la barra de estado y la de la app (encabezado de WhatsApp, del visor, del navegador) terminan con un cambio de color
    # en el primer 15 %. Si no hay cambio (todo blanco), solo la barra de estado: la primera franja con dibujo, hasta el 6 %.
    arriba = frontera(int(h*0.02), int(h*0.15), ultima=True)
    if arriba is not None:
        quitado.append("barras de arriba")
    else:
        activos = np.where(dibujo[:int(h*0.06)] > 0.2)[0]
        if len(activos) and activos[0] < h*0.04:
            fin = activos[0]
            while fin + 1 < int(h*0.06) and (dibujo[fin+1] > 0.2 or dibujo[fin+2:fin+6].max(initial=0) > 0.2):
                fin += 1
            arriba = fin + int(h*0.004)
            quitado.append("barra de estado")
        else:
            arriba = 0
    # Abajo: igual, con la barra de botones o la píldora y la caja de escribir del chat.
    abajo = frontera(int(h*0.85), int(h*0.985), ultima=False)
    if abajo is not None:
        quitado.append("barras de abajo")
    else:
        zona = np.arange(int(h*0.93), h)
        activos = zona[dibujo[zona] > 0.2]
        if len(activos):
            abajo = activos[0] - int(h*0.004)
            quitado.append("barra de navegación")
        else:
            abajo = h
    # Lo que no es fondo: el fondo es el color más común en la orilla de lo que quedó.
    r = a[arriba:abajo]
    orilla = np.concatenate([r[0], r[-1], r[:, 0], r[:, -1]])
    fondo = np.median(orilla, axis=0)
    distinto = np.abs(r - fondo).sum(axis=2) > 40
    filas = np.where(distinto.mean(axis=1) > 0.01)[0]
    cols = np.where(distinto.mean(axis=0) > 0.01)[0]
    x0, x1, y0, y1 = 0, w, arriba, abajo
    if len(filas) and len(cols):
        cx0, cx1, cy0, cy1 = cols[0], cols[-1] + 1, arriba + filas[0], arriba + filas[-1] + 1
        if (cx1 - cx0) * (cy1 - cy0) < 0.9 * w * (abajo - arriba):
            m = int(min(w, h) * 0.01)  # un poco de aire
            x0, x1, y0, y1 = max(0, cx0 - m), min(w, cx1 + m), max(arriba, cy0 - m), min(abajo, cy1 + m)
            quitado.append("fondo alrededor")
    return (x0, y0, x1, y1), quitado

def iou(p, q):
    ix = max(0, min(p[2], q[2]) - max(p[0], q[0])); iy = max(0, min(p[3], q[3]) - max(p[1], q[1]))
    i = ix * iy
    return i / ((p[2]-p[0])*(p[3]-p[1]) + (q[2]-q[0])*(q[3]-q[1]) - i)

if __name__ == "__main__":
    esperado = json.load(open("esperado.json"))
    for nombre, caja in esperado.items():
        im = Image.open(f"{nombre}.jpg")
        t = time.perf_counter()
        recorte, que = recortar(im)
        ms = (time.perf_counter() - t) * 1000
        caja = [int(v) for v in caja]
        if recorte is None:
            print(f"{nombre:14} sin recorte · {que[0]} · {ms:.0f} ms")
            continue
        print(f"{nombre:14} {recorte} esperado {caja} · IoU {iou(recorte, caja):.2f} · {', '.join(que)} · {ms:.0f} ms")
        vista = im.convert("RGB").copy()
        ImageDraw.Draw(vista).rectangle(recorte, outline=(255, 0, 0), width=8)
        vista.thumbnail((400, 800)); vista.save(f"vista-{nombre}.png")
