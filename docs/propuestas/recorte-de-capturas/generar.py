# Capturas sintéticas de celular (nada de la tienda) para probar el recorte automático.
# Cada una sabe dónde está "lo que importa" (la caja esperada) para medir el acierto.
import json, random, sys
from PIL import Image, ImageDraw, ImageFont

F = "/usr/share/fonts/noto/NotoSans-Regular.ttf"
def fuente(t): return ImageFont.truetype(F, t)
random.seed(7)

def barra_estado(d, w, alto, fondo, tinta):
    d.rectangle([0, 0, w, alto], fill=fondo)
    d.text((int(w*0.05), alto*0.2), "12:47", font=fuente(int(alto*0.5)), fill=tinta)
    for i in range(3):
        x = w - int(w*0.06) - i*int(w*0.05)
        d.rectangle([x, alto*0.3, x+int(w*0.03), alto*0.7], fill=tinta)

def barra_nav(d, w, h, alto, fondo, tinta, tipo):
    d.rectangle([0, h-alto, w, h], fill=fondo)
    if tipo == "pildora":
        d.rounded_rectangle([w*0.37, h-alto*0.45, w*0.63, h-alto*0.35], radius=6, fill=tinta)
    else:
        y = h - alto/2
        for cx in (0.25, 0.5, 0.75):
            d.ellipse([w*cx-alto*0.18, y-alto*0.18, w*cx+alto*0.18, y+alto*0.18], outline=tinta, width=4)

PALABRAS = "clave unica de registro de poblacion nombre fecha nacimiento estado folio comprobante domicilio pago total importe vigencia".split()
def texto(d, x0, y0, x1, y1, tinta, alto=30):
    f = fuente(int(alto * 0.7))
    y = y0
    while y + alto < y1:
        x = x0
        while True:
            p = random.choice(PALABRAS).upper() if random.random() < 0.2 else random.choice(PALABRAS)
            ancho = d.textlength(p + " ", font=f)
            if x + ancho > x1 or random.random() < 0.04:
                break
            d.text((x, y), p, font=f, fill=tinta)
            x += ancho
        y += alto

def caso(nombre, w, h, dibujar):
    im = Image.new("RGB", (w, h), "white")
    d = ImageDraw.Draw(im)
    esperado = dibujar(im, d, w, h)
    im.save(f"{nombre}.jpg", quality=75)  # como las manda WhatsApp
    return nombre, esperado

casos = []
# A. Visor de PDF: barra oscura, fondo gris, hoja blanca; abajo tres botones.
def visor_pdf(im, d, w, h):
    sb, nb = 66, 126
    barra_estado(d, w, sb, (32, 33, 36), (230, 230, 230))
    d.rectangle([0, sb, w, sb+150], fill=(32, 33, 36))
    d.text((40, sb+45), "comprobante.pdf", font=fuente(48), fill="white")
    d.rectangle([0, sb+150, w, h-nb], fill=(90, 90, 90))
    hoja = [40, 520, w-40, 520 + int((w-80)*1.29)]
    d.rectangle(hoja, fill="white")
    texto(d, hoja[0]+60, hoja[1]+80, hoja[2]-60, hoja[3]-80, (40, 40, 40))
    barra_nav(d, w, h, nb, (0, 0, 0), (200, 200, 200), "botones")
    return hoja
casos.append(caso("a-visor-pdf", 1080, 2400, visor_pdf))

# B. Página web blanca (un trámite): todo blanco, barra de estado blanca, píldora abajo.
def pagina(im, d, w, h):
    sb, nb = 63, 48
    barra_estado(d, w, sb, "white", (20, 20, 20))
    d.rectangle([0, sb, w, sb+140], fill=(241, 243, 244))
    d.rounded_rectangle([30, sb+25, w-30, sb+115], radius=40, fill="white")
    d.text((80, sb+45), "gob.mx/curp", font=fuente(40), fill=(60, 60, 60))
    texto(d, 60, sb+220, w-60, h-nb-260, (30, 30, 30), alto=44)
    d.rectangle([w*0.3, h-nb-230, w*0.7, h-nb-120], fill=(98, 17, 50))
    barra_nav(d, w, h, nb, "white", (30, 30, 30), "pildora")
    return [0, sb+140, w, h-nb]
casos.append(caso("b-pagina-web", 1080, 2340, pagina))

# C. Visor de fotos: todo negro y la foto de un documento al centro.
def visor_foto(im, d, w, h):
    sb, nb = 120, 100
    d.rectangle([0, 0, w, h], fill="black")
    barra_estado(d, w, sb, "black", (220, 220, 220))
    foto = [0, 760, w, 760 + int(w*0.75)]
    d.rectangle(foto, fill=(214, 200, 170))
    texto(d, foto[0]+80, foto[1]+60, foto[2]-80, foto[3]-60, (70, 60, 50), alto=50)
    barra_nav(d, w, h, nb, "black", (200, 200, 200), "pildora")
    return foto
casos.append(caso("c-visor-foto", 1170, 2532, visor_foto))

# D. Chat de WhatsApp con una imagen en un globo.
def chat(im, d, w, h):
    sb, nb = 63, 48
    barra_estado(d, w, sb, (7, 94, 84), "white")
    d.rectangle([0, sb, w, sb+160], fill=(7, 94, 84))
    d.text((180, sb+50), "Cliente", font=fuente(50), fill="white")
    d.rectangle([0, sb+160, w, h-nb-150], fill=(236, 229, 221))
    globo = [w*0.25, 700, w-40, 700+900]
    d.rounded_rectangle(globo, radius=20, fill=(220, 248, 198))
    img = [globo[0]+12, globo[1]+12, globo[2]-12, globo[3]-70]
    d.rectangle(img, fill=(250, 250, 250))
    texto(d, img[0]+30, img[1]+30, img[2]-30, img[3]-30, (30, 30, 30), alto=36)
    d.rectangle([0, h-nb-150, w, h-nb], fill=(240, 240, 240))
    barra_nav(d, w, h, nb, (240, 240, 240), (30, 30, 30), "pildora")
    return globo  # en un chat se imprime el mensaje, no el chat
casos.append(caso("d-chat", 1080, 2400, chat))

# E. Foto de cámara (4:3): no es captura, no se toca.
def camara(im, d, w, h):
    d.rectangle([0, 0, w, h], fill=(120, 130, 110))
    d.rectangle([300, 200, w-300, h-200], fill=(230, 225, 210))
    texto(d, 360, 260, w-360, h-260, (50, 50, 50), alto=60)
    return [0, 0, w, h]
casos.append(caso("e-camara", 4000, 3000, camara))

json.dump(dict(casos), open("esperado.json", "w"), indent=1)
print("listo", len(casos))
