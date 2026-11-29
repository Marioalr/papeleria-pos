# Propuesta: recorte automático de capturas de pantalla

Estudio del 29 de noviembre de 2026, pedido por el dueño. La base es `main` en `56cc4e4f`; todavía no hay código en el POS. Va con
el [panel de herramientas](quitar-fondo-interfaz.md) y con [juntar imágenes](juntar-imagenes.md).

**El pedido:** cuando los clientes mandan capturas de pantalla, que el recorte salga solo. Y si sale mal, que se corrija sin
estorbar el flujo de siempre: copiar en WhatsApp, pegar en Word.

---

## 1. El problema

Una captura de celular trae lo que el cliente quiere imprimir (una hoja, una página, un comprobante) y además cosas que no:
- la **barra de estado** (hora, batería, señal);
- la **barra de la app** (el nombre del PDF, la dirección de la página, el contacto de WhatsApp);
- la **barra de abajo** (los tres botones o la rayita);
- el **fondo alrededor** (gris en el visor de PDF, negro en el de fotos, el tapiz del chat).

Hoy se recorta a mano en Word, una por una, con la herramienta Recortar. Con varias capturas son minutos de mostrador.

---

## 2. La idea clave: recortar sin tirar nada

Word guarda el recorte de una imagen **sin borrar lo recortado**. En el RTF que el POS ya pega (`ImagenesParaWord.cs`) eso se
dice con `\piccropt`, `\piccropb`, `\piccropl` y `\piccropr`, en twips. Un valor positivo recorta hacia el centro
([especificación de RTF, «Pictures»](https://techshelps.github.io/MSDN/SPECS/newrtf/pictures.htm)).

Así, **corregir no necesita al POS**:

| Si el recorte… | En Word |
|---|---|
| quitó de más | Clic en la imagen › **Recortar** › se arrastra la orilla hacia afuera: lo quitado sigue ahí |
| quitó de menos | Lo mismo, hacia adentro (como hoy) |
| no servía para nada | Clic derecho › **Restablecer imagen**: vuelve la captura completa |

**Lo que todavía no está probado.** El orden en que Word aplica el recorte junto con `\picwgoal` y `\pichgoal`
(el tamaño). La especificación dice que el recorte se mide sobre el tamaño original, pero falta verlo en el Word de la caja.
Para eso va [`recorte-de-capturas/prueba-en-word.rtf`](recorte-de-capturas/prueba-en-word.rtf): una captura **sintética**,
recortada a la hoja y de 12 cm, con los tres pasos para probarla. Es la primera prueba del sábado.

**Para otros programas** (Paint, WhatsApp), el PNG que también va en el portapapeles sale recortado de verdad: ahí no hay cómo
deshacerlo.

---

## 3. Cómo se detecta

Se hizo un prototipo en Python: [`recorte-de-capturas/recortar.py`](recorte-de-capturas/recortar.py). El de verdad sería en C#
con SkiaSharp, junto a `RecorteDeDocumento`. Tiene tres pasos.

1. **¿Es captura de celular?** Sí, si un lado es al menos 1.85 veces el otro. Una pantalla de celular es de 19.5:9 o 20:9
   (2.17 a 2.22); una foto de cámara es de 4:3 o 16:9 (1.33 o 1.78). **Lo que no parece captura no se toca.**
2. **Las barras de arriba y de abajo.** Se buscan en el 15 % de arriba y de abajo:
   - **Con orilla:** el borde entre dos franjas parejas de distinto color, sin letras ni íconos a los lados. Es donde termina el
     encabezado verde de WhatsApp o la barra oscura del visor.
   - **Sin orilla** (todo blanco): la primera franja con dibujo arriba es la barra de estado, y la última abajo es la de los
     botones.
   - La compresión de WhatsApp emborrona unos 4 renglones en cada orilla; el prototipo los salta.
3. **El fondo alrededor.** Fondo es el color más común en la orilla de lo que quedó. Se deja el rectángulo de lo que no es fondo,
   con un 1 % de aire, solo si quita más del 10 %.

**Resultado con capturas sintéticas.** Las dibuja [`generar.py`](recorte-de-capturas/generar.py); ninguna es de la tienda.
Se guardaron en JPEG de calidad 75, como las manda WhatsApp.

| Captura | Qué quitó | Coincide con lo esperado |
|---|---|---|
| Visor de PDF (barra oscura, fondo gris, tres botones) | barras y fondo: queda la hoja | 96 % |
| Página web toda blanca (trámite) | barra de estado, dirección, rayita y el margen blanco | 81 %: solo se quitó blanco de más, el texto completo |
| Visor de fotos (todo negro) | barras y el negro: queda la foto | 97 % |
| Chat de WhatsApp con una imagen | encabezado, caja de escribir y tapiz: queda el mensaje | 95 % |
| Foto de cámara (4:3) | nada: no parece captura | sí |

![Las cuatro capturas sintéticas con el recorte en rojo](recorte-de-capturas/prototipo-sinteticas.jpg)

**El tiempo.** Unos 100 a 130 ms por captura a tamaño completo, en Python y en la PC de desarrollo. En C# se calcularía sobre una
copia de a lo más 720 px de lado y se llevaría a la original: debe quedar en decenas de milisegundos, aun en la caja 2. Hay que
medirlo.

**Lo que falta probar con capturas reales.** Las sintéticas son limpias y las de verdad no. En la tienda:
- modo oscuro;
- iPhone, con la isla y otras alturas de barra;
- capturas con scroll largo;
- una página con un botón de color abajo, que puede parecer barra;
- apps con degradados;
- un chat con varios mensajes.

Por eso conviene que el recorte se pueda deshacer (§2) y que sea fácil apagarlo (§4).

---

## 4. Cómo se usaría: una herramienta «Capturas»

**El cambio que pidió el dueño (2026-11-29):** una herramienta propia para capturas, no el recorte dentro de juntar. Quien
manda capturas casi siempre manda **solo capturas**. Juntar imágenes se queda como está, sin recorte.

«Capturas» es **juntar, con el recorte puesto**: el mismo ir copiando en WhatsApp, el mismo contador y la misma ventanita con
tamaños, hojas y Word, más lo propio de las capturas. Por dentro reusa `JuntaDeImagenes` y la ventanita de juntar, así que lo
nuevo es poco.

### El flujo

```
 En WhatsApp: clic derecho › Copiar (la primera captura)      Ctrl+Alt+H
 ┌ Herramientas ───────────────────────────────────── Esc ┐
 │  EN EL PORTAPAPELES  [miniatura con el recorte en      │
 │                       línea punteada]  Captura 1080×2400│
 │                                                         │
 │  ▸ C  Capturas de pantalla     junta y recorta solas    │
 │    J  Juntar imágenes para Word                         │
 │    F  Quitar fondo                                      │
 └─────────────────────────────────────────────────────────┘
 C  →  empieza con la que estaba copiada                     contador: «Capturas · 1»
 Copiar, copiar, copiar…                                     contador: «Capturas · 7» con la última ya recortada
 Ctrl+Alt+H, Enter  →  la ventanita de capturas  →  Enter copia  →  Ctrl+V en Word
```

- **En el panel:**
  - Si lo copiado parece captura, **C sale elegida** y la miniatura enseña el recorte punteado. Así se ve qué tan bien
    va a salir antes de empezar.
  - **La captura que ya estaba copiada entra como la primera.** No hay que volver a copiarla.
  - Mientras se juntan capturas, el panel ofrece lo mismo que con juntar: Enter termina y Supr cancela.
- **Al copiar cada una:** se recorta en segundo plano, como hoy se hacen las miniaturas. El contador enseña la miniatura ya
  recortada, para ver de reojo si va bien.
- **Si se copia algo que no parece captura** (una foto de cámara): entra sin recortar y la ventanita lo dice. No se pierde.

### La ventanita de capturas

La de juntar (tamaño, hoja, márgenes con nombre, Por hoja, Word), con el título «Capturas» y además:
- cada miniatura ya va recortada, con una tijerita ✂;
- **`X`** en una miniatura le quita o le pone el recorte, igual que `F` con el fondo;
- **`Espacio`** (verla grande) enseña la captura completa con el recorte punteado.

Las capturas son altas y angostas, así que lo de fábrica es **Por hoja**, con 3 por hoja una al lado de la otra. Es por revisar
con el dueño. Los ajustes se recuerdan aparte de los de juntar (`capturas.json`), para que cada herramienta abra como la dejaron.

### Una sola captura

Con la herramienta, son `Ctrl+Alt+H`, `C`, `Ctrl+Alt+H`, `Enter`, `Enter` y `Ctrl+V` en Word. Si en la tienda resulta que una
sola llega seguido, se agrega en el panel **«Recortar solo esta» (`Mayús+C`)**: la copia recortada para Word sin ventanita.
Queda para después, por si hace falta.

### Corregir

- **En la ventanita, antes de copiar:** `X` por cada captura.
- **En Word, ya pegada:** Recortar o Restablecer imagen, porque la imagen completa va dentro (§2).

## 5. Cuidados

- **Lo recortado sigue dentro del documento de Word.** Para imprimir no importa. Si se manda el .docx, puede ir la captura
  completa: el nombre del contacto, la hora. Word lo borra con «Comprimir imágenes», que trae marcada «Eliminar áreas
  recortadas de las imágenes». No es seguro que lo haga solo al guardar: hay que comprobarlo en la caja (§7).
- **Nada sale de la caja.** El recorte se calcula en la PC, como juntar y quitar fondo. En el registro diario solo queda
  «captura de 1080×2400: barras y fondo», sin la imagen.
- **Imágenes sin achicar.** Se recorta, pero no se cambia la resolución ni el formato (memoria del dueño). Dentro del RTF va
  la imagen tal como llegó.
- **Solo teclado.** C, X, Espacio; nada pide el mouse. En Word, «Recortar» y «Restablecer imagen» sí se usan con el
  mouse, como hoy.

---

## 6. Entregas

1. **El detector y el recorte en el RTF.**
   - `RecorteDeCaptura` en Nucleo: el cálculo, con pruebas de capturas sintéticas como las del prototipo.
   - `\piccrop*` en `DocumentoParaWord`.
   - Antes de empezar, confirmar en la tienda la prueba de Word (§2).
2. **La herramienta «Capturas»:**
   - C en el panel, con el recorte dibujado en la miniatura;
   - juntar con recorte y la primera ya copiada;
   - la ventanita con ✂, `X` y `Espacio`;
   - sus propios ajustes.
3. **Si hace falta, después:**
   - «Recortar solo esta» (`Mayús+C`);
   - mover una orilla con el teclado en la vista grande, si corregir en Word estorba.

## 7. Por comprobar en la tienda (sábado o domingo)

1. Abrir [`prueba-en-word.rtf`](recorte-de-capturas/prueba-en-word.rtf) en el Word de la caja y seguir sus tres pasos. Si Word
   no respeta el recorte del RTF, el plan B es recortar de verdad y corregir con `X` en juntar: se pierde corregir en Word.
2. Guardar esa prueba como .docx, cerrarla y abrirla otra vez: ver si lo recortado sigue ahí.
3. Correr el prototipo con unas 20 capturas reales de clientes, **en la caja y sin subirlas a ningún lado**, y anotar solo
   cuáles salieron bien. Con eso se ajustan los umbrales antes de la entrega 1.

## 8. Decidido sin el dueño, por revisar

- **En un chat se deja el mensaje, no la conversación.** Si casi siempre se quiere el chat completo, se apaga el paso 3 cuando
  hay encabezado de WhatsApp.
- **C es la letra** («capturas»). Está libre en el panel; R ya gira dentro de las ventanitas.
- **De fábrica, 3 por hoja.** En carta con márgenes normales caben 3 capturas de pie, de unos 5 cm de ancho cada una.
