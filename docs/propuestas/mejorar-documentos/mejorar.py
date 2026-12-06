# Prototipo de «mejorar documentos» (solo numpy y PIL): enderezar, girar al derecho, recortar la hoja y quitar sombra.
# Uso: python3 -I mejorar.py foto.jpg [...]   → foto.mejorada.jpg y una línea con lo que hizo.
import sys, time
from collections import deque
import numpy as np
from PIL import Image, ImageFilter

LADO = 700  # se calcula sobre una copia chica


def otsu(v):
    h = np.bincount(v.ravel(), minlength=256).astype(float)
    p = h / h.sum()
    w = np.cumsum(p)
    m = np.cumsum(p * np.arange(256))
    mt = m[-1]
    with np.errstate(divide="ignore", invalid="ignore"):
        s = (mt * w - m) ** 2 / (w * (1 - w))
    return int(np.nanargmax(s))


def mayor_componente(mask):
    """La mancha clara más grande (4 vecinos), como máscara."""
    h, w = mask.shape
    etiqueta = np.zeros((h, w), np.int32)
    mejor, mejor_n, n = 0, 0, 0
    for y0, x0 in zip(*np.nonzero(mask[:: 4, :: 4])):
        y0, x0 = y0 * 4, x0 * 4
        if etiqueta[y0, x0] or not mask[y0, x0]:
            continue
        n += 1
        cola, cuenta = deque([(y0, x0)]), 0
        etiqueta[y0, x0] = n
        while cola:
            y, x = cola.popleft()
            cuenta += 1
            for yy, xx in ((y + 1, x), (y - 1, x), (y, x + 1), (y, x - 1)):
                if 0 <= yy < h and 0 <= xx < w and mask[yy, xx] and not etiqueta[yy, xx]:
                    etiqueta[yy, xx] = n
                    cola.append((yy, xx))
        if cuenta > mejor_n:
            mejor, mejor_n = n, cuenta
    return etiqueta == mejor


def sin_hoyos(mask):
    """Rellena lo que la mancha encierra (las letras dentro de la hoja)."""
    h, w = mask.shape
    fuera = np.zeros_like(mask)
    cola = deque()
    for y in range(h):
        for x in (0, w - 1):
            if not mask[y, x] and not fuera[y, x]:
                fuera[y, x] = True; cola.append((y, x))
    for x in range(w):
        for y in (0, h - 1):
            if not mask[y, x] and not fuera[y, x]:
                fuera[y, x] = True; cola.append((y, x))
    while cola:
        y, x = cola.popleft()
        for yy, xx in ((y + 1, x), (y - 1, x), (y, x + 1), (y, x - 1)):
            if 0 <= yy < h and 0 <= xx < w and not mask[yy, xx] and not fuera[yy, xx]:
                fuera[yy, xx] = True
                cola.append((yy, xx))
    return ~fuera


def angulo_de_la_hoja(mask):
    """El giro (−45..45) del rectángulo de menor área que encierra la hoja."""
    ys, xs = np.nonzero(mask)
    pts = np.stack([xs, ys], 1).astype(float)
    pts -= pts.mean(0)
    mejor = None
    for a in np.arange(-45, 45, 0.25):
        r = np.radians(a)
        x = pts[:, 0] * np.cos(r) + pts[:, 1] * np.sin(r)
        y = -pts[:, 0] * np.sin(r) + pts[:, 1] * np.cos(r)
        area = (np.ptp(x)) * (np.ptp(y))
        if mejor is None or area < mejor[0]:
            mejor = (area, a)
    llenado = mask.sum() / mejor[0]
    return mejor[1], llenado


def angulo_del_texto(tinta):
    """Sin orillas de hoja: el giro (−12..12) que deja los renglones más marcados (varianza del perfil por renglón)."""
    ys, xs = np.nonzero(tinta)
    if len(ys) < 200:
        return 0.0
    mejor = None
    for a in np.arange(-12, 12.01, 0.25):
        r = np.radians(a)
        y = (-xs * np.sin(r) + ys * np.cos(r)).astype(int)
        perfil = np.bincount(y - y.min())
        v = perfil.var()
        if mejor is None or v > mejor[0]:
            mejor = (v, a)
    return mejor[1]


def de_lado(tinta):
    """¿Los renglones van de arriba abajo? Compara qué tan marcado es el perfil por renglones y por columnas."""
    def marcado(p):
        p = p.astype(float)
        return p.std() / (p.mean() + 1e-9)
    return marcado(tinta.sum(0)) > marcado(tinta.sum(1)) * 1.15


def de_cabeza(tinta):
    """Texto alineado a la izquierda: los renglones empiezan parejo y terminan disparejo. Si es al revés, está de cabeza."""
    h, w = tinta.shape
    filas = tinta.sum(1) > max(2, w * 0.01)
    inicios, finales = [], []
    y = 0
    while y < h:
        if filas[y]:
            y1 = y
            while y1 < h and filas[y1]:
                y1 += 1
            cols = np.nonzero(tinta[y:y1].any(0))[0]
            if len(cols):
                inicios.append(cols[0])
                finales.append(cols[-1])
            y = y1
        y += 1
    if len(inicios) < 5:
        return False
    return np.std(inicios) > np.std(finales) * 1.3


def girar(im, a, relleno=None):
    if relleno is None:
        relleno = (255, 255, 255) if im.mode == "RGB" else 255
    return im.rotate(a, resample=Image.BICUBIC, expand=True, fillcolor=relleno)


def mejorar(ruta, aclarar=True, recortar=True):
    t0 = time.perf_counter()
    original = Image.open(ruta).convert("RGB")
    f = LADO / max(original.size)
    chica = original.resize((round(original.width * f), round(original.height * f)), Image.BILINEAR)
    gris = np.asarray(chica.convert("L"))
    hecho = []

    # 1. La hoja: lo claro más grande.
    umbral = otsu(gris)
    hoja = sin_hoyos(mayor_componente(gris > umbral))
    fraccion = hoja.mean()
    giro = 0.0
    hay_hoja = 0.15 < fraccion < 0.92
    if hay_hoja:
        giro, llenado = angulo_de_la_hoja(hoja)
        hay_hoja = llenado > 0.8  # parece rectángulo
    if not hay_hoja:
        tinta = gris < min(umbral, 128)
        giro = angulo_del_texto(tinta)

    # 2. Enderezar la copia chica y ver hacia dónde va el texto.
    g = np.asarray(girar(Image.fromarray(gris), giro))
    m = np.asarray(girar(Image.fromarray((hoja * 255).astype(np.uint8)), giro, 0)) > 128 if hay_hoja else None
    if hay_hoja:
        ys, xs = np.nonzero(m)
        caja = (xs.min(), ys.min(), xs.max() + 1, ys.max() + 1)
    else:
        caja = (0, 0, g.shape[1], g.shape[0])
    dentro = g[caja[1]:caja[3], caja[0]:caja[2]]
    # Tinta: lo bastante más oscuro que lo de alrededor (con sombra no sirve un umbral fijo).
    fondo = np.asarray(Image.fromarray(dentro).filter(ImageFilter.MaxFilter(9)).filter(ImageFilter.BoxBlur(8)), float)
    tinta = dentro < fondo * 0.7
    borde = 6
    tinta[:borde] = tinta[-borde:] = False
    tinta[:, :borde] = tinta[:, -borde:] = False
    extra = 0
    if de_lado(tinta):
        tinta = np.rot90(tinta, 1)  # 90° a la izquierda (como PIL.rotate(90))
        extra = 90
    if de_cabeza(tinta):
        extra += 180
    total = giro + extra
    if abs(giro) >= 0.3:
        hecho.append(f"enderezada {giro:+.1f}°")
    if extra:
        hecho.append(f"girada {extra}°")

    # 3. En la original: girar, recortar la hoja (un poquito hacia adentro) y quitar la sombra.
    im = girar(original, giro)
    if hay_hoja and recortar:
        k = 1 / f
        x0, y0, x1, y1 = [round(v * k) for v in caja]
        adentro = round(0.006 * max(im.size))
        im = im.crop((x0 + adentro, y0 + adentro, x1 - adentro, y1 - adentro))
        hecho.append("recortada a la hoja")
    if extra:
        im = im.rotate(extra, expand=True)
    if not aclarar:
        return im, total % 360, hecho, (time.perf_counter() - t0) * 1000
    # Ruido de cámara mala o de poca luz: se mide en lo parejo (la foto menos su mediana) y, si hay, se suaviza antes de aclarar,
    # porque aclarar también agranda el ruido.
    ruido = float(np.median(np.abs(np.asarray(im.convert("L"), float) - np.asarray(im.convert("L").filter(ImageFilter.MedianFilter(3)), float))))
    if ruido >= 2:
        im = im.filter(ImageFilter.MedianFilter(3))
        hecho.append("sin ruido")
    a = np.asarray(im, float)
    # El «papel» de cada zona, color por color: dividir entre él quita la sombra, aclara lo oscuro y quita el tono de la luz
    # (amarilla, azulosa). Lo que tiene color propio (un sello) lo conserva.
    chico = (max(1, im.width // 8), max(1, im.height // 8))
    fondo = np.stack([
        np.asarray(Image.fromarray(np.uint8(a[..., c])).resize(chico, Image.BILINEAR)
                   .filter(ImageFilter.MaxFilter(7)).filter(ImageFilter.GaussianBlur(4)).resize(im.size, Image.BILINEAR), float)
        for c in range(3)], -1)
    oscura = float(np.median(fondo.mean(2))) < 140
    a = a / np.maximum(fondo, 12) * 255
    # Contraste: la tinta a negro y el papel a blanco del todo (el grano del papel desaparece).
    l = a.mean(2)
    bajo = np.percentile(l, 1.5)
    blanco = np.median(l) * 0.93
    a = (a - bajo) / max(blanco - bajo, 1) * 255
    im = Image.fromarray(np.uint8(np.clip(a, 0, 255)))
    # Nitidez suave, para la letra de una cámara borrosa.
    im = im.filter(ImageFilter.UnsharpMask(radius=2, percent=70, threshold=3))
    hecho.append("aclarada" if oscura else "sin sombra")
    ms = (time.perf_counter() - t0) * 1000
    return im, total % 360, hecho, ms


def legibilidad(im):
    """Papel (brillo y grano) y tinta: lo que se ve al imprimir. Tinta y papel se separan con Otsu."""
    l = np.asarray(im.convert("L"))
    h, w = l.shape
    l = l[h // 10: -h // 10, w // 10: -w // 10]
    u = otsu(l)
    papel, tinta = l[l > u].astype(float), l[l <= u].astype(float)
    return f"papel {papel.mean():.0f} ± {papel.std():.0f}, tinta {tinta.mean():.0f}, diferencia {papel.mean() - tinta.mean():.0f}"


if __name__ == "__main__":
    for ruta in sys.argv[1:]:
        im, total, hecho, ms = mejorar(ruta)
        im.save(ruta.rsplit(".", 1)[0] + ".mejorada.jpg", quality=90)
        solo, *_ = mejorar(ruta, aclarar=False)
        print(f"   legible antes: {legibilidad(solo)}; después: {legibilidad(im)}")
        print(f"{ruta}: giro total {total:.1f}°; {', '.join(hecho)}; {ms:.0f} ms")
