# Fotos y capturas de documentos SINTÉTICAS (nada de clientes) para probar «mejorar documentos»:
# una hoja con texto alineado a la izquierda, fotografiada chueca, de lado o de cabeza, sobre una mesa, con sombra.
import json, math, random
import numpy as np
from PIL import Image, ImageDraw, ImageFilter

random.seed(11)
np.random.seed(11)

def hoja(w=1700, h=2200, color=False):
    im = Image.new("RGB", (w, h), (250, 249, 245))
    d = ImageDraw.Draw(im)
    x0 = 150
    d.rectangle([x0, 140, x0 + 900, 210], fill=(30, 30, 30))            # título
    if color:
        d.rectangle([w - 450, 120, w - 150, 420], fill=(40, 90, 170))    # un sello o foto a color
    y = 330
    while y < h - 300:
        if random.random() < 0.12:
            y += 60  # párrafo
            continue
        x = x0
        fin = x0 + (w - 2 * x0) * random.uniform(0.55, 1.0)
        while x < fin:  # palabras de letras (manchitas) alineadas a la izquierda
            for _ in range(random.randint(2, 8)):
                a = random.randint(10, 22)
                alto = random.choice([26, 26, 26, 34])  # algunas «altas»
                d.rectangle([x, y + 34 - alto, x + a, y + 34], fill=(35, 35, 35))
                x += a + 5
            x += 22
        y += 56
    d.rectangle([x0, h - 260, w - x0, h - 140], outline=(35, 35, 35), width=5)  # un recuadro
    return im

def mesa(w, h):
    base = np.random.normal(0, 1, (h // 8, w // 8))
    im = Image.fromarray(np.uint8(np.clip(120 + 25 * base, 0, 255))).resize((w, h), Image.BICUBIC)
    a = np.asarray(im, dtype=np.float32)
    return Image.fromarray(np.uint8(np.stack([a * 1.0, a * 0.8, a * 0.6], -1)))

def foto(nombre, giro, sombra=0.55, color=False, tamano=(1200, 1600), escala=0.62, perspectiva=0.04):
    W, H = 3000, 4000
    lienzo = mesa(W, H)
    p = hoja(color=color)
    # Pequeña perspectiva: la orilla de arriba más angosta.
    pw, ph = p.size
    dx = pw * perspectiva
    quad = (dx, 0, 0, ph, pw, ph, pw - dx, 0)
    p = p.transform((pw, ph), Image.QUAD, quad, Image.BICUBIC, fillcolor=(0, 0, 0))
    mascara = p.convert("L").point(lambda v: 255 if v > 5 else 0)
    p = p.resize((int(pw * escala * 1.6), int(ph * escala * 1.6)))
    mascara = mascara.resize(p.size)
    p = p.rotate(giro, expand=True, resample=Image.BICUBIC)
    mascara = mascara.rotate(giro, expand=True)
    x, y = (W - p.width) // 2, (H - p.height) // 2
    lienzo.paste(p, (x, y), mascara)
    # Sombra: más oscuro de un lado.
    g = np.linspace(sombra, 1.0, W)[None, :, None] * np.linspace(0.85, 1.0, H)[:, None, None]
    a = np.asarray(lienzo, dtype=np.float32) * g
    im = Image.fromarray(np.uint8(np.clip(a, 0, 255)))
    im = im.resize(tamano if im.width < im.height else (tamano[1], tamano[0]), Image.LANCZOS)
    im = im.filter(ImageFilter.GaussianBlur(0.6))
    im.save(f"{nombre}.jpg", quality=78)
    return giro

casos = {
    "1-chueca": foto("1-chueca", 7),
    "2-de-lado": foto("2-de-lado", 93),
    "3-de-cabeza": foto("3-de-cabeza", 182),
    "4-sombra-y-color": foto("4-sombra-y-color", -4, sombra=0.4, color=True),
    "5-derecha-llena": None,
}
# 5: la hoja ocupa casi toda la foto, derecha (escaneada o foto bien tomada): no se debe romper.
h = hoja()
h = h.resize((1200, 1553)).filter(ImageFilter.GaussianBlur(0.5))
h.save("5-derecha-llena.jpg", quality=80)
casos["5-derecha-llena"] = 0
json.dump(casos, open("giros.json", "w"))
print("listo")

# 6: foto muy de cerca y chueca: no se ven las orillas de la hoja (solo el texto sirve para enderezar).
h = hoja().rotate(5, resample=Image.BICUBIC, expand=True, fillcolor=(250, 249, 245))
h = h.crop((250, 250, h.width - 250, h.height - 250)).resize((1200, 1560)).filter(ImageFilter.GaussianBlur(0.6))
h.save("6-de-cerca.jpg", quality=78)
casos["6-de-cerca"] = 5
# 7: hoja sobre una mesa clara (poco contraste con la hoja).
def foto_mesa_clara():
    W, H = 3000, 4000
    lienzo = Image.new("RGB", (W, H), (225, 222, 215))
    p = hoja().rotate(-6, expand=True, resample=Image.BICUBIC)
    m = Image.new("L", hoja().size, 255).rotate(-6, expand=True)
    lienzo.paste(p, ((W - p.width) // 2, (H - p.height) // 2), m)
    lienzo.resize((1200, 1600)).filter(ImageFilter.GaussianBlur(0.6)).save("7-mesa-clara.jpg", quality=78)
foto_mesa_clara()
casos["7-mesa-clara"] = -6
# 8: texto centrado (un diploma, una portada): no hay orilla izquierda pareja; no debe ponerse de cabeza.
def centrada():
    im = Image.new("RGB", (1700, 2200), (250, 249, 245))
    d = ImageDraw.Draw(im)
    y = 300
    while y < 1900:
        largo = random.randint(400, 1300)
        x = (1700 - largo) // 2
        while x < (1700 + largo) // 2:
            a = random.randint(10, 22); d.rectangle([x, y, x + a, y + 30], fill=(35, 35, 35)); x += a + 6
        y += 80
    im = im.rotate(3, expand=True, fillcolor=(90, 80, 70), resample=Image.BICUBIC)
    im.resize((1200, 1560)).save("8-centrada.jpg", quality=78)
centrada()
casos["8-centrada"] = 3
json.dump(casos, open("giros.json", "w"))

# Fotos oscuras y de cámaras malas (lo que más tarda hoy en Word: aclarar).
def empeorar(nombre_base, nombre, luz=1.0, tinte=(1, 1, 1), ruido=0.0, borroso=0.0, chica=None, calidad=78):
    a = np.asarray(Image.open(f"{nombre_base}.jpg").convert("RGB"), np.float32)
    a = a * luz * np.array(tinte, np.float32)
    if ruido:
        a = a + np.random.normal(0, ruido, a.shape)
    im = Image.fromarray(np.uint8(np.clip(a, 0, 255)))
    if borroso:
        im = im.filter(ImageFilter.GaussianBlur(borroso))
    if chica:
        tam = im.size
        im = im.resize((int(tam[0] * chica), int(tam[1] * chica)), Image.BILINEAR)
    im.save(f"{nombre}.jpg", quality=calidad)

empeorar("1-chueca", "9-oscura", luz=0.35, ruido=6)
casos["9-oscura"] = casos["1-chueca"]
empeorar("4-sombra-y-color", "10-luz-amarilla", luz=0.8, tinte=(1.0, 0.85, 0.55), ruido=3)
casos["10-luz-amarilla"] = casos["4-sombra-y-color"]
empeorar("3-de-cabeza", "11-camara-mala", luz=0.6, ruido=10, borroso=1.6, chica=0.5, calidad=45)
casos["11-camara-mala"] = casos["3-de-cabeza"]
json.dump(casos, open("giros.json", "w"))
