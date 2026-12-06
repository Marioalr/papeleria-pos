# Propuesta: mejorar documentos que llegan en foto o captura

Estudio del 6 de diciembre de 2026, pedido por el dueño. La base es `main` en `8b58914f`; todavía no hay código en el POS. Sigue a
la herramienta [«Capturas»](recorte-de-capturas.md), que ya recorta las barras de las capturas de pantalla.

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

1. **Encontrar la hoja.** La mancha clara más grande de la foto, con lo que encierra (las letras) rellenado. Si ocupa entre el 15 % y
   el 92 % de la foto y parece rectángulo, es la hoja.
2. **Enderezarla.** El giro del rectángulo más chico que encierra la hoja. Si no se ven las orillas (la foto se tomó muy de cerca, o
   la mesa es clara), se usa el texto: el giro que deja los renglones más marcados, de −12° a 12°.
3. **Ponerla al derecho.**
   - **De lado o no:** los renglones de texto hacen rayas; se ve si van a lo ancho o a lo alto.
   - **De cabeza o no:** casi todo texto va alineado a la izquierda, así que los renglones *empiezan* parejo y *terminan* disparejo.
     Si es al revés, está de cabeza.
   - **Si no se puede saber** (texto centrado, una credencial, puro dibujo), no se gira de más: se queda como llegó, solo enderezada.
4. **Recortar a la hoja**, un poquito hacia adentro para no dejar orilla de mesa.
5. **Aclarar** (lo que pidió el dueño después: fotos oscuras y cámaras malas). Va en cuatro pasos:
   - **Quitar el grano.** Se mide el ruido (cuánto cambia cada píxel contra sus vecinos) y, si hay, se suaviza antes de aclarar,
     porque aclarar también agranda el grano.
   - **Quitar la sombra, la oscuridad y el tono de la luz.** Se estima el «papel» de cada zona, color por color (lo más claro
     alrededor, difuminado), y se divide entre él. Así el papel queda blanco parejo aunque la foto esté oscura, con sombra o con luz
     amarilla. Lo que tiene color propio (un sello, una foto) se conserva.
   - **Contraste.** La tinta a negro y el papel a blanco del todo, para que el grano del papel no se imprima.
   - **Nitidez suave,** para la letra borrosa de una cámara mala.

**Se conserva la resolución** de la foto (memoria del dueño, «imágenes sin achicar»). Enderezar sí cambia los píxeles: es inevitable
al girar unos grados. Se guarda en el mismo formato que llegó (JPEG de buena calidad o PNG).

## 3. Resultado del prototipo

El prototipo está en Python: [`mejorar-documentos/mejorar.py`](mejorar-documentos/mejorar.py). Usa solo numpy y PIL; el de verdad
sería en C# con SkiaSharp, junto a `CapturasDePantalla`. Las fotos son **sintéticas**:
[`generar.py`](mejorar-documentos/generar.py) dibuja una hoja con renglones, la pone sobre una mesa con textura y sombra, le da un poco
de perspectiva y la guarda en JPEG. Ninguna es de la tienda.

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

En el panel, si lo copiado es una foto de una hoja, la miniatura enseña ya la mejorada. En la ventanita, cada imagen mejorada lleva
una marca (✨ o «mejorada»), y además:

| Tecla | Hace |
|---|---|
| `M` | Quita o pone la mejora de una imagen (como `X` con el recorte y `F` con el fondo). Sin mejora va la foto tal como llegó. |
| `R` | Gira 90°, como hoy, por si se equivocó al ponerla al derecho. Se suma al giro automático. |
| `Espacio` | La enseña grande; `M` ahí mismo compara antes y después. |

Todo sigue con teclado.

**En Word:** la foto va enderezada y sin sombra, y el recorte a la hoja va con `\piccrop*`, como con las capturas. Si recortó de más,
se arrastra la orilla en Word o se usa Restablecer imagen. Lo que no se deshace en Word es enderezar y quitar la sombra: para eso
está `M` antes de copiar.

## 5. Cuidados

- **Nada sale de la caja.** Como juntar, quitar fondo y Capturas, todo se calcula en la PC. En el registro diario solo queda «foto de
  1200×1600: enderezada −7°, recortada, sin sombra», sin la imagen.
- **Lo dudoso se deja como llegó.** Si no se encuentra la hoja, no se recorta. Si no se sabe hacia dónde va el texto, no se gira. Lo
  que no parece documento (una foto de una persona, un paisaje) no tiene renglones ni hoja: solo se le quitaría la «sombra», y eso
  sí la cambia. Por eso hace falta un freno: **si no se encontró ni hoja ni renglones, no se mejora**.
- **Imágenes sin achicar:** misma resolución y mismo formato.

## 6. Entregas

1. **El cálculo en Nucleo** (`MejoraDeDocumento`): hoja, giro, al derecho, recorte y aclarar (grano, sombra, oscuridad, tono de
   la luz, contraste y nitidez), con pruebas de fotos dibujadas como las
   del prototipo. Una vuelta de umbrales con fotos reales en la caja (§7) antes de cerrarla.
2. **En «Capturas»:** las fotos se mejoran al llegar; `M` en la ventanita y en la vista grande; la miniatura mejorada en el panel; el
   recorte a la hoja con `\piccrop*`.
3. **Si hace falta, después:**
   - **Perspectiva** (las cuatro esquinas): aplanar la hoja como las apps de escaneo. Con la hoja ya encontrada en el paso 1 se
     pueden buscar sus esquinas; si no se encuentran claras, se queda como en la entrega 2.
   - **Mesa clara:** buscar la hoja por sus orillas y no solo por lo claro.
   - **Blanco y negro** («como fotocopia»): para ahorrar tinta de color en documentos sin color.

## 7. Por comprobar en la tienda (sábado o domingo)

1. Correr el prototipo con unas 20 fotos reales de documentos de clientes, **en la caja y sin subirlas a ningún lado**, y anotar solo
   cuáles salieron bien y qué falló (giro, al derecho, recorte, sombra). Con eso se ajustan los umbrales.
2. Medir el tiempo en la caja 2.
3. Ver con quien atiende si la sombra quitada se ve bien impresa, o si deja el papel demasiado blanco o la letra demasiado gruesa.

## 8. Decidido sin el dueño, por revisar

- **Va dentro de «Capturas»**, no en una herramienta aparte ni en juntar. Juntar imágenes se queda sin mejora, como se quedó sin
  recorte.
- **`M` es la letra** («mejorar»). Sola está libre en la ventanita; `Alt+M` sigue minimizándola.
- **De fábrica, mejorar prendido** para las fotos. Se apaga por imagen con `M`.
- **La perspectiva se deja para después**, por lo que pidió el dueño: la mejora en general, no la perfección.
