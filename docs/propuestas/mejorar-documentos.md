# Propuesta: mejorar documentos que llegan en foto o captura

Estudio del 6 de diciembre de 2026, pedido por el dueño. La base es `main` en `8b58914f`; todavía no hay código en el POS. Sigue a
la herramienta [«Capturas»](recorte-de-capturas.md), que ya recorta las barras de las capturas de pantalla.

**Revisión (2026-12-06):** dirección aprobada. Este texto ya trae las correcciones C1 a C5 y las notas N1 a N4 del revisor, y lo que
piden las correcciones R1 y R3 de la entrega 1 (#364).

**El pedido:** «generalmente recortamos y giramos esas fotos o capturas que mandan; lo ideal sería poder centrarlas como lo hacen
las apps de escaneo, pero es poco práctico. No se busca la perfección, solo la mejora en general.» Y después: «no solo es el ajuste a
los marcos, es también la aclaración ante fotos oscuras o cámaras de mala calidad»; lo que importa es **acelerar el flujo de hoy, que
es tardado**.

---

## 1. Lo que se hace hoy a mano

Cuando un cliente manda la foto de una hoja (un acta, un recibo, una constancia), en Word se hace lo siguiente:
- se **gira** si llegó de lado o de cabeza;
- se **recorta** la mesa o la mano alrededor;
- a veces se deja **chueca**, porque enderezarla unos grados en Word cuesta;
- la **sombra** y el gris del papel salen así en la impresión y gastan tinta;
- las fotos **oscuras**, con **luz amarilla** o de **cámara mala** (borrosas, con grano) se aclaran a mano con brillo y contraste, y
  aun así la letra sale gris y con manchas.

Las apps de escaneo hacen todo eso y además corrigen la perspectiva: buscan las cuatro esquinas y «aplanan» la hoja. Lo último es
lo difícil y lo que más falla (esquinas tapadas por la mano, hojas dobladas). Como no se busca la perfección, se propone **lo que sale
casi siempre bien** y dejar la perspectiva para después (§6).

## 2. Lo que haría, en orden

**Corrección C1 de la revisión (2026-12-06): primero se decide, y con cuidado, si es la foto de una hoja.** Lo que llega por WhatsApp
casi nunca es foto (memoria del dueño): páginas digitales limpias, invitaciones, recibos, tablas. Esas **no se tocan y van con los
mismos bytes con que llegaron**, igual que hoy «lo que no parece captura no se toca». La mejora corre solo con evidencia de que es una
hoja fotografiada, por uno de dos caminos (se calcula en una copia de a lo más 1200 px):

- **A. Una hoja con mesa alrededor.** Hay una mancha clara grande, con lo que encierra rellenado, que:
  - ocupa entre el 15 % y el 92 % de la foto y llena al menos el 85 % de su rectángulo (es rectángulo);
  - no toca las orillas de la foto: hay mesa en los cuatro lados;
  - en una franja justo afuera de cada lado se ve **mesa**: el color de la orilla de la foto, distinto del papel. Si en algún lado lo
    de afuera es otra cosa (la franja de color del encabezado de un recibo, un sello, una foto pegada), la hoja sigue ahí y **no se
    sabe dónde termina: no se toma este camino** (corrección C3a). Puede seguir por el B.
- **B. Papel con tinta y un defecto medido.** Sin orillas de hoja, pero:
  - al menos la mitad de la imagen es «papel» (lo claro, de poco color) y entre el 2 % y el 30 % es «tinta» (lo oscuro);
  - la tinta forma renglones (el perfil por renglones marca rayas);
  - y se mide **al menos un defecto**: sombra (el papel cambia más de 25 de brillo de una zona a otra), oscuridad (el papel por
    debajo de 200), tono de la luz (los tres colores del papel separados más de 20) o grano. El grano se mide a tamaño completo,
    como el percentil 25 de cuánto cambia un píxel contra sus vecinos, y cuenta desde 1; con el percentil, un fondo de rayas finas
    no pasa por grano. Solo cuenta el papel del tono típico, así que un encabezado de color o el recuadro de una foto no cuentan.

Una página digital limpia (papel blanco y parejo), una invitación de fondo oscuro con letra clara, un dibujo sin texto, una tabla
derecha o un fondo de seguridad derecho y limpio no pasan por ningún camino: **van tal cual**.

**Y en los dos caminos, una señal que solo da una foto** (correcciones R1 y R3 de la revisión): la imagen está chueca (medio grado o
más) o el papel tiene luz dispareja (sombra). **Derecha y sin sombra, va tal cual.** Un color, un gris o una textura puestos a
propósito miden igual que «tono», «oscura» o «grano», así que esos tres solos nunca bastan. Así quedan sin tocar:
- un volante pastel, una invitación en kraft, una página sobre gris o un formulario rosa;
- un comprobante de transferencia (una tarjeta blanca sobre un fondo de color, con el nombre del banco arriba, que al recortar se
  perdía);
- una tarjeta gris o kraft sobre un fondo liso.

**Y luego, cada paso corre solo si hace falta, medido:**

1. **Enderezar.** El giro del rectángulo de la hoja (camino A) o el que deja los renglones más marcados, de −12° a 12° (camino B).
   **Menos de medio grado no se endereza:** girar vuelve a calcular todos los píxeles, y por un cuarto de grado no vale la pena.
2. **Ponerla al derecho (corrección C2).** Solo con margen de confianza; si no, se queda como llegó.
   - **De lado:** los renglones marcan rayas mucho más claras (al menos 1.3 veces) en una dirección que en la otra, con al menos 8
     renglones.
   - **De cabeza:** tienen que estar de acuerdo **dos señales**:
     - en texto alineado a la izquierda, los renglones *empiezan* parejo y *terminan* disparejo;
     - en letra latina hay más tinta *arriba* del renglón (mayúsculas, b, d, f, h, k, l, t) que *abajo* (g, j, p, q, y).
     Con texto alineado a la derecha, justificado o centrado, una tabla, un formulario o una credencial, las dos no coinciden y no se
     voltea.
   - **El giro se suma a la orientación del EXIF**, que `ImagenesJuntadas.Preparar` ya aplica al llegar: se mide sobre la foto ya
     derecha según su EXIF.
3. **Recortar a la hoja**, solo por el camino A (§4, «En Word»).
4. **Aclarar**, si se midió algún defecto. Las cuentas del papel y la tinta (brillo, grano, tono) **se miden solo dentro de la hoja**
   (corrección C3b). Fuera de la hoja no se aclara: el margen que va a Word sale enderezado, pero con sus colores. En cuatro pasos:
   - **Quitar el grano,** solo si se midió: aclarar también lo agranda.
   - **Quitar la sombra, la oscuridad y el tono de la luz.** Se estima el «papel» de cada zona, color por color (lo más claro
     alrededor, difuminado), y se divide entre él. Así el papel queda blanco parejo aunque la foto esté oscura, con sombra o con luz
     amarilla. Lo que tiene color propio (un sello, una foto) se conserva.
   - **Contraste.** La tinta a negro y el papel a blanco del todo, para que el grano del papel no se imprima.
   - **Nitidez suave,** para la letra borrosa de una cámara mala.
   Si el papel ya es blanco y parejo y no hay grano (una foto bien tomada, un escaneo), **no se aclara**.

**Se conserva la resolución** de la foto (memoria del dueño, «imágenes sin achicar»). Enderezar sí cambia los píxeles: es inevitable
al girar unos grados. El formato y el peso van en §4.

## 3. Resultado del prototipo

El prototipo está en Python: [`mejorar-documentos/mejorar.py`](mejorar-documentos/mejorar.py). Usa solo numpy y PIL; el de verdad
sería en C# con SkiaSharp, junto a `CapturasDePantalla`. Las fotos son **sintéticas**:
[`generar.py`](mejorar-documentos/generar.py) dibuja una hoja con renglones, la pone sobre una mesa con textura y sombra, le da un poco
de perspectiva y la guarda en JPEG. Ninguna es de la tienda.

**Cuidado con estos números (nota N1 de la revisión):** las once fotos salen del mismo generador con el que se ajustaron los umbrales,
y su «texto» son rectángulos. Las fotos dibujadas de las pruebas de la entrega 1 llevan letras de verdad, y además las seis que
**no** son fotos de una hoja que dibujó el revisor (§6).

| Foto | Giro real | Qué hizo | Error |
|---|---|---|---|
| 1. Chueca sobre la mesa | 7° | enderezó, recortó, quitó sombra | 0° |
| 2. De lado | 93° | enderezó, giró 270°, recortó | 0° |
| 3. De cabeza | 182° | enderezó, giró 180°, recortó | 0° |
| 4. Sombra fuerte y un sello azul | −4° | enderezó, recortó; el azul se conserva | 0° |
| 5. Ya derecha y llena (como escaneada) | 0° | nada más quitó la sombra | 0° |
| 6. Muy de cerca, sin orillas | 5° | enderezó por el texto | 0° |
| 7. Sobre una mesa clara | −6° | enderezó por el texto; **no recortó** | 0° |
| 8. Texto centrado (una portada) | 3° | enderezó; **no la puso de cabeza** | 0° |
| 9. Oscura (35 % de la luz) y con grano | 7° | enderezó, recortó, aclaró | 0° |
| 10. Con luz amarilla, sombra y sello | −4° | enderezó, recortó, aclaró; el papel blanco, el sello azul | 0° |
| 11. Cámara mala: borrosa, con grano, oscura, de la mitad de resolución y de cabeza | 182° | enderezó, giró 180°, recortó, aclaró | 0° |

**Qué tan legible queda.** Brillo de 0 (negro) a 255 (blanco), medido en la hoja: tinta y papel se separan solos. Lo que más cuenta
es la diferencia entre papel y tinta; con más de 200 se lee como impresa.

| Foto | Papel antes → después | Tinta antes → después | Diferencia antes → después |
|---|---|---|---|
| 1. Chueca, con sombra | 174 → 251 | 39 → 16 | 135 → 235 |
| 5. Ya derecha | 246 → 253 | 46 → 8 | 199 → 245 |
| 9. Oscura | 60 → 250 | 13 → 24 | **47 → 226** |
| 10. Luz amarilla | 108 → 251 | 25 → 25 | **83 → 226** |
| 11. Cámara mala | 101 → 248 | 43 → 56 | **58 → 192** |

![Antes y después de las once fotos sintéticas](mejorar-documentos/antes-y-despues.jpg)

**Dónde se queda corto:**
- Una hoja sobre una mesa clara no se recorta (foto 7). Se queda con la mesa alrededor, que sale casi blanca tras quitar la sombra.
- Con perspectiva, la hoja queda un poco trapezoide (todas traen un 4 %): si es fuerte, puede quedar una esquina de mesa.
- Con la cámara mala la letra queda legible pero gruesa y algo gris (tinta en 56): no se inventa lo que la foto no trae.
- Un ticket largo fotografiado (un lado al menos 1.85 veces el otro) toma el camino de las capturas y no se mejora (nota N3).
- **Un diseño con fondo que va de claro a oscuro pasa por «sombra»** (límite conocido de la revisión, sin resolver por ahora). Por
  ejemplo, una página que va de blanco a gris sale con el fondo blanco parejo. Un degradado que cambia de tono pero no de brillo (de
  rosa a durazno) no pasa. `M` lo deshace.
- Una hoja del tono de la mesa (papel kraft sobre madera) o gris con sombra no se separa de la mesa. Es el mismo caso que la mesa
  clara: no se recorta, y si además está derecha y sin sombra, no se toca (el lado seguro).
- Este prototipo **no tiene los frenos de §2** (C1 y C2): mejora todo lo que no parece captura. La revisión le pasó seis imágenes que
  no son fotos de una hoja y cambió cinco: una página digital limpia, un dibujo (lo giró 270°), una invitación de fondo oscuro (la
  aclaró), un recibo derecho con encabezado de color (lo volteó y le cortó el encabezado) y un fondo de seguridad (lo dejó casi
  blanco). Por eso los frenos son lo primero de la entrega 1.

**El tiempo.** Entre 0.5 y 1.3 s por foto, en Python y en la PC de desarrollo. Casi todo ese tiempo se va en un recorrido píxel por
píxel que en C# es mucho más rápido. Todo se calcula sobre una copia de 700 px, y solo el giro, el recorte y la sombra se hacen en
la original (aclarar incluido). Se espera menos de medio segundo en la caja 2, y se hace en segundo plano al copiar, como el recorte de capturas.
**Hay que medirlo.**

## 4. Cómo se usaría: en la herramienta «Capturas»

Quien manda capturas o fotos de documentos manda casi siempre puro eso, así que no hace falta otra herramienta. **«Capturas» pasa a
ser «Capturas y fotos de documentos»**, con la misma letra C en el panel:
- **Lo que parece captura** (un lado al menos 1.85 veces el otro): se recorta como hoy. No se endereza ni se le quita la sombra,
  porque una captura ya sale derecha y limpia.
- **Lo demás (una foto):** se mejora como en §2.

En el panel, si lo copiado es una foto de una hoja, la miniatura enseña ya la mejorada. En la ventanita, cada imagen mejorada dice
**«mejorada»** con letra (nota N4: un emoji puede no verse en la letra de la ventanita en el Windows de la tienda), y además:

| Tecla | Hace |
|---|---|
| `M` | Quita o pone la mejora de una imagen (como `X` con el recorte y `F` con el fondo). Sin mejora va la foto tal como llegó, con los mismos bytes. |
| `R` | Gira 90°, como hoy, por si se equivocó al ponerla al derecho. Se suma al giro automático. |
| `Espacio` | La enseña grande; `M` ahí mismo compara antes y después. |

Todo sigue con teclado.

### En Word (corrección C3b)

- **Qué va.** La foto enderezada, con la hoja aclarada, **recortada de verdad a la hoja más un margen** del 6 % del lado largo de la
  foto. Ese margen va escondido con `\piccrop*`, como en las capturas: si el recorte quitó de más, en Word se arrastra la orilla o se
  usa Restablecer imagen y aparece el margen. Lo demás de la mesa no va: no ayuda a corregir nada y pesa (abajo).
- **El margen no se aclara:** sale enderezado, con los colores de la foto.
- **Las esquinas** que deja enderezar (la foto girada ya no llena el rectángulo) van **blancas**.
- **El rectángulo del recorte** se da en píxeles de la imagen ya enderezada y recortada con su margen. Con `R` pasa por
  `RectanguloPx.Girado`, como el de las capturas, y al armar el RTF pasa por `DocumentoParaWord.DentroDelTope` (el tope de 22
  pulgadas de Word).
- **Lo que no se deshace en Word** es enderezar y aclarar: para eso está `M` antes de copiar.

### Formato, peso y memoria (corrección C4)

Hoy lo que se vuelve a dibujar (girar con `R`, gris) sale en **PNG sin pérdida** (`ImagenesJuntadas.Dibujar`), y en el RTF cada byte va
en dos letras (hexadecimal): el portapapeles lleva el doble. Medido con el prototipo (`peso2.py`, fotos sintéticas con grano de cámara,
lo que va a Word con su margen):

| Foto | Llegó (JPEG) | Va en PNG | Va en JPEG 92 | En el portapapeles (RTF), PNG → JPEG |
|---|---|---|---|---|
| De WhatsApp (1200×1600), chueca con sombra | 0.36 MB | 0.72 MB | 0.26 MB | 1.4 → 0.5 MB |
| De WhatsApp, oscura | 0.29 MB | 0.88 MB | 0.30 MB | 1.8 → 0.6 MB |
| De 12 MP mandada «como documento», chueca | 1.49 MB | 3.82 MB | 0.88 MB | 7.6 → 1.8 MB |
| De 12 MP, oscura | 1.31 MB | 4.49 MB | 1.15 MB | 9.0 → 2.3 MB |

Con toda la mesa (sin el recorte de verdad) la de 12 MP pesaría 18 MB en PNG, 36 MB en el portapapeles. **Decidido:**
- **La foto que llegó en JPEG y se mejora sale en JPEG de calidad 92**; la que llegó en PNG sale en PNG.
- **Una sola compresión con pérdida:** se lee el JPEG que llegó una vez, y el giro automático, el de `R`, el gris y la mejora se
  dibujan juntos y se comprimen una vez. Nunca de JPEG a JPEG dos veces. Con `M` apagada va el original, con sus bytes.
- **La memoria:** el cálculo guarda la foto leída completa (4 bytes por píxel) y la de salida (otros 4). El papel de cada zona se
  estima en una copia de 1/8 y se aplica renglón por renglón, sin más copias completas. Son unos 100 MB para una de 12 MP y 480 MB para
  una de 60 MP (`PixelesMaximos`). **Decidido: se mejora hasta 25 MP** (unos 200 MB); una más grande va como llegó, sin achicar. La
  entrega 1 mide en C# el tiempo y la memoria de una de WhatsApp y una de 12 MP, y los pone en su PR.

## 5. Cuidados

- **Nada sale de la caja.** Como juntar, quitar fondo y Capturas, todo se calcula en la PC. En el registro diario solo queda «foto de
  1200×1600: enderezada −7°, recortada, sin sombra», sin la imagen.
- **Lo dudoso se deja como llegó** (§2): sin evidencia de hoja fotografiada no se mejora y van los mismos bytes; sin margen de
  confianza no se gira; sin mesa en los cuatro lados no se recorta; sin defecto medido no se aclara.
- **Imágenes sin achicar:** misma resolución; el formato, como en §4.
- **En el registro diario,** además de lo que se hizo, se cuenta cuántas veces se quitó una mejora con `M` (solo la cuenta, sin la
  imagen): así se sabe qué tanto falla sin guardar fotos (corrección C5).

## 6. Entregas

En orden (corrección C5): **entrega 1 → entrega 2 → instalador cuando lo pida el dueño → la prueba del fin de semana (§7) → un PR con
los umbrales ajustados.**

1. **El cálculo**, sin pantalla:
   - En Nucleo (`MejoraDeDocumento`): los frenos de §2 (caminos A y B), el giro, al derecho con margen, la hoja y qué defectos hay.
   - En Impresion: dibujarlo a tamaño completo (giro, `R`, gris y mejora en una sola pasada) y el formato de §4.
   - **Pruebas con fotos dibujadas con letras de verdad:**
     - Las que sí se mejoran: chueca, de lado, de cabeza, oscura, con luz amarilla, de cámara mala.
     - **Las que no**, con los mismos bytes: una página digital limpia en PNG, un dibujo sin texto, una invitación de fondo oscuro con
       letra clara, un recibo derecho con encabezado de color y una foto, una tabla, un fondo de seguridad, y las capturas de prueba
       que ya hay.
     - **Las que no se voltean** (C2): texto alineado a la derecha y justificado, una tabla, un formulario, una credencial, una hoja con
       encabezado de color.
     - **El recorte** (C3): una hoja con encabezado de color que toca la mesa no se recorta, y el rectángulo cuadra después de
       enderezar, de `R` y del tope de Word.
     - El tiempo y la memoria de §4.
2. **En «Capturas»:** las fotos se mejoran al llegar; `M` en la ventanita y en la vista grande, «mejorada» en la miniatura; la
   miniatura mejorada en el panel; el margen con `\piccrop*`; la cuenta de `M` en el registro.
3. **Si hace falta, después:**
   - **Perspectiva** (las cuatro esquinas): aplanar la hoja como las apps de escaneo. Con la hoja ya encontrada en el camino A se
     pueden buscar sus esquinas; si no se encuentran claras, se queda como en la entrega 2.
   - **Mesa clara:** buscar la hoja por sus orillas y no solo por lo claro.
   - **Blanco y negro** («como fotocopia»): para ahorrar tinta de color en documentos sin color.

## 7. Por comprobar en la tienda (sábado o domingo)

**No se corre el prototipo de Python en la caja** (corrección C5): habría que instalar Python en una PC de la tienda, y nada se instala
sin el OK del dueño. Se prueba con el POS mismo, ya con las entregas 1 y 2 instaladas cuando el dueño lo pida.

1. Mejorar unas 20 fotos reales de documentos de clientes con la herramienta, **en la caja y sin sacarlas de ella**, y anotar solo
   cuáles salieron bien y qué falló (no la tocó cuando debía, la tocó sin deber, giro, al derecho, recorte, aclarado). Con eso va el PR de
   los umbrales.
2. Medir el tiempo en la caja 2.
3. Ver con quien atiende si lo aclarado se ve bien impreso, o si deja el papel demasiado blanco o la letra demasiado gruesa.
   **Y preguntar** (nota N2): un fondo de seguridad (el de un acta) que se aclara casi a blanco ahorra tinta, pero ¿se quiere así en
   una copia de un acta, o debe verse?
4. Ver cuántos diseños con fondo de claro a oscuro llegan y salen blancos sin deber (el límite conocido de §3). Si son muchos, en el
   PR de los umbrales se pide algo más que la sombra.
5. Fotografiar una hoja gris o de papel kraft sobre una mesa de color parecido, y ver si se encuentra (en las pruebas, no).

## 8. Decidido sin el dueño, por revisar

- **Va dentro de «Capturas»**, no en una herramienta aparte ni en juntar. Juntar imágenes se queda sin mejora, como se quedó sin
  recorte.
- **`M` es la letra** («mejorar»). Sola está libre en la ventanita; `Alt+M` sigue minimizándola.
- **De fábrica, mejorar prendido** para las fotos. Se apaga por imagen con `M`. La revisión lo acepta solo con los frenos de §2
  (C1 y C2), porque la miniatura enseña el resultado y `M` lo deshace.
- **Se mejora hasta 25 MP**; arriba de eso va como llegó (§4).
- **El margen que va a Word es del 6 %** del lado largo de la foto (§4).
- **La perspectiva se deja para después**, por lo que pidió el dueño: la mejora en general, no la perfección.
- **Para la entrega 2: `M` sobre una imagen que no se tocó aplica el aclarado de todos modos** (propuesta de la revisión). Así el
  cuidado de fábrica cuesta una sola tecla cuando la foto salió derecha y pareja.
- **Un JPEG con giro en su EXIF**, la foto de celular de siempre mandada «como documento», sale mejorado en JPEG, no en PNG
  (corrección R2). Lo que no se mejora sigue como hoy.
