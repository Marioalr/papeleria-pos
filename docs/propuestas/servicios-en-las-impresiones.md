# Marcar impresiones como servicio

> **Propuesta del 2026-11-28, para revisar con el dueño.** Él pidió que el POS reconozca la CURP, el acta y el recibo y **sugiera**
> marcarlas como servicio (sin marcarlas en automático). También pidió un botón para marcar como servicio cualquier impresión,
> preguntando cuánto se cobró. Antes de eso hay que decidir **cómo se manejan los servicios**: un producto «Servicio» causa roces (el
> cliente pregunta qué es), uno por servicio no alcanza para los variados, y un contador de tiempo es conflictivo.
>
> **Ya hecho en este PR** (no cambia el cobro): el reconocedor, y en F2 la sugerencia en la tarjeta («¿CURP?»). Lo demás espera a las
> decisiones del final.

## En corto

- **Recomiendo «la impresión con su servicio»:** el servicio no es un producto aparte. Se marca sobre la tarjeta de F2, con lo que se
  cobró en total, y el POS separa por dentro cuánto fue impresión y cuánto servicio.
- **En el ticket, lo que el cliente entiende.** Los servicios que el cliente pidió por su nombre (CURP, recibo de CFE, acta) salen con
  su nombre. Los variados (una cita, una actualización, una transcripción) salen dentro de «Impresiones», como hoy. Nadie pregunta
  «¿qué es el servicio?», y aun así los reportes lo saben.
- **Sin contador de tiempo.** El POS ya sabe, sin que nadie oprima nada, cuánto pasó entre la primera y la última hoja del trabajo. Eso
  se guarda como dato informativo, no para cobrar.
- **La lista de servicios sale del catálogo:** los productos de tipo servicio del departamento «Impresión y servicio» (ya están CURP,
  RECIBO, ACTA, CITA D, SCAN y SERVICIOS). Agregar uno es dar de alta un producto, sin código.

## Lo que dicen los datos

Con los datos de Control Print (3,438 trabajos del 26 de septiembre al 20 de noviembre) y la venta del año de eleventa (la hoja de
departamentos del 24 de octubre):

| | Control Print (55 días) | eleventa (un año) |
|---|---|---|
| CURP | **404** impresiones; precio de la impresión: mediana **$3** | 133 vendidas con el producto CURP ($10): **$1,330** |
| Recibo de CFE | 108 | 175 con RECIBO ($15): $2,625 |
| Acta de nacimiento | 5 | 161 con ACTA ($150; su costo, $100, es lo que cuesta sacarla): $24,150 |
| Constancia del SAT | 18 | — (sin producto) |
| Cita (verificación y otras) | 17 | «CITA D» |
| Vigencia del IMSS | 10 | — |
| «Servicios» (el genérico) | — | $453 |
| Impresiones (IMP) | 3,438 en total | **$237,521** |

- **Los servicios se cobran como impresiones:** en 55 días salieron 404 CURP, pero en todo el año solo se vendieron 133 con su
  producto. Es lo que dijo el dueño: «hoy casi todos los servicios solo se venden como impresiones». En el cruce del 2026-11-20 IMP
  cobró más que el precio de Control Print, y el dueño confirmó que IMP lleva varios servicios con su costo extra. Así que no se trata
  de cobrar más: se trata de **saber** cuánto deja cada servicio.
- **Por el nombre se reconocen 562 de 3,438 (16 %)**, sin ninguno equivocado entre los revisados: 404 CURP, 108 recibos, 18
  constancias, 17 citas, 10 vigencias y 5 actas. Lo que se parece pero no es («acta constitutiva», «acta de no verificativo», un CFDI
  con la CURP en el nombre) queda fuera.
- **«Pocas hojas y menos de $20» no sirve sola:** se cumple en casi todos los servicios reconocidos (el 99.8 %), pero también en el
  83 % de lo demás (el 93 % son 5 caras o menos y el 85 % cuesta menos de $20). Se usa como freno: con más de 5 caras no se sugiere,
  aunque se llame «curp».
- **Los documentos hechos en la tienda** (lo más lucrativo, con márgenes cercanos al 99 %) no se reconocen por el nombre. Hay 1,679
  «Microsoft Word - Documento1» (Word sin guardar), pero el 86 % son a color y con mucha tinta: casi siempre son imágenes pegadas, no
  documentos escritos aquí. Los 235 en blanco y negro con poca tinta podrían ser transcripciones, pero no alcanza para sugerirlo.
  Primero se miden con el botón (abajo); con eso se verá si vale una regla.

## Las opciones que planteó el dueño

| | Cómo sería | El problema |
|---|---|---|
| Un producto «Servicio» | Una línea más en el ticket | El cliente pregunta qué es; con dos servicios en un ticket no se sabe cuál es cuál. Y separa el servicio de lo que imprimió |
| Un producto por servicio (CURP, RECIBO…) | Como hoy en eleventa | Sirve para los conocidos; para los variados («registro de citas», «una transcripción») habría que dar de alta cada uno, y vuelve la fricción de siempre |
| Un contador del tiempo del empleado | Se cobra por minuto | Hay que acordarse de iniciarlo y pararlo; con dos clientes a la vez no cuadra; y el cliente no paga por minutos |
| **La impresión con su servicio (la recomendada)** | Se marca sobre la tarjeta de F2, con lo que se cobró | Nada nuevo que dar de alta para los variados. El ticket dice lo que el cliente entiende |

## Cómo funcionaría (lo recomendado)

### En F2

1. La tarjeta que parece servicio sale con su sugerencia: **«¿CURP?»**, «¿Recibo de CFE?»… (ya hecho). No se marca sola.
2. Con el cursor en una tarjeta, **S** (o el botón «Servicio») abre un cuadro chico, como el del motivo de «No vendida»:
   - **¿Qué servicio?** Una lista con los servicios del catálogo. Si había sugerencia, ya viene elegida. Al final va **«Otro servicio»**,
     con una nota corta opcional («registro de cita», «transcripción»), que se puede dejar vacía.
   - **¿Cuánto se cobró?** En total, con la impresión incluida. Viene con el precio del producto (CURP $10, recibo $15); en «Otro»
     viene vacío y se escribe.
   - Enter guarda y la deja elegida; Esc cancela. Todo con el teclado.
3. La tarjeta queda con **«CURP · $10»** en lugar del precio de la impresión, y se cobra como siempre (Enter en F2 y F12).
4. **Varias impresiones, un servicio** (la CURP y su acta para el mismo trámite, o un documento de tres archivos): se eligen juntas y
   se marcan una vez; el precio es del grupo.

### En el ticket

| Servicio | Sale como | Por qué |
|---|---|---|
| Los que el cliente pidió por su nombre y tienen producto (CURP, RECIBO, ACTA) | «CURP · 1 hoja» $10 | El cliente lo pidió así; no hay pregunta |
| «Otro servicio» y los que no tienen producto | Dentro de «Impresiones», sumado | Como hoy: el cliente pidió «que le imprimieran» y eso dice el ticket |

Por dentro, cada impresión guarda su servicio, lo que se cobró y su precio de impresión. Así:

- **Los reportes** de impresiones separan «impresión» y «servicio» por día y por tipo: cuántas CURP, cuánto dejó «Otro servicio» por
  encima de la tinta y el papel, con su margen. Se ve el margen cercano al 99 % de los documentos.
- **La utilidad no cambia de lugar:** el costo sigue siendo el de la impresión (tinta, papel, luz), y lo demás es servicio.

### Con eleventa (el piloto)

- **CURP, RECIBO, ACTA:** van con su producto, a su precio (una pieza por servicio). Si se cobró otro precio, va como hoy van las
  impresiones: la cantidad es el monto entre el precio (a granel).
- **Los demás:** dentro de IMP, como hoy.

### El tiempo, sin contador

- El POS ya sabe cuándo se mandó la primera hoja del grupo y cuándo salió la última; el panel de los trámites mide su duración («1
  min 12 s»). Se guarda con el servicio como **minutos aproximados**, solo informativos, en el reporte de servicios.
- Nadie inicia ni para nada. Si en unos meses se ve que «Otro servicio» se lleva 20 minutos y se cobra $15, el dueño decide el precio.

### Lo que no cambia

- Se cobra con F2 como siempre; sin marcarla, la impresión se cobra a su precio, como hoy.
- **Ninguna se marca sola**, ni siquiera con la sugerencia.
- La CURP del panel de los trámites (`/curp`) sigue igual: ya se cobra con su producto y su copia incluida no sale en F2.

## Decisiones para el dueño (con lo que recomiendo)

1. **¿La impresión con su servicio, sin producto «Servicio» en el ticket?** Recomiendo que sí.
2. **¿Qué sale en el ticket?** Recomiendo: con su nombre los que tienen producto (CURP, RECIBO, ACTA); los demás, dentro de
   «Impresiones». Otra opción: siempre con su nombre («Servicio: transcripción»).
3. **«¿Cuánto se cobró?»:** recomiendo el total, con la impresión incluida (lo que dice el empleado al cliente). La otra opción es
   escribir solo lo de más.
4. **¿Y si se cobró menos que la impresión?** Recomiendo dejarlo (es un servicio, el empleado decide) y que el reporte lo enseñe. No
   lleva autorización.
5. **La lista de servicios:** recomiendo los productos de tipo servicio del departamento «Impresión y servicio», más «Otro servicio».
6. **La tecla:** recomiendo **S** en la tarjeta. Falta revisar que la vista grande no mande esa letra a la barra para buscar.
7. **Las sugerencias que faltan:** la constancia del SAT, la vigencia del IMSS y las citas se reconocen, pero no tienen producto
   («CITA D» no se sabe si es esta cita). Recomiendo sugerirlas igual; al marcarlas, el precio queda vacío hasta que tengan producto.

8. **La miniatura de una CURP o un acta reconocida:** hoy se guarda como la de cualquier impresión, con los datos del cliente
   ([impresión](../impresion.md#lo-que-control-print-nunca-tuvo-y-cómo-entraría) pedía no guardarlos). Recomiendo que, al marcarla
   como servicio (o al cobrarla con la sugerencia), se borre su miniatura, como ya pasa con las del panel de los trámites.

## Lo que ya está (2026-11-28)

- `ServiciosReconocidos` (en el módulo): reconoce por el nombre del documento la CURP, el recibo de CFE, el acta de nacimiento, la
  constancia del SAT, la vigencia del IMSS y las citas. No reconoce nada con más de 5 caras ni lo de un trámite del POS («T-0042 ·
  CURP»).
- **F2:** la tarjeta lleva el chip «¿CURP?» (morado claro) y se encuentra buscando «curp» o «recibo de cfe» en la vista grande. No la
  elige ni cambia su precio.
- **Lo que falta, después de las decisiones:** el cuadro de «Servicio» en F2, guardar el servicio en la impresión (migración),
  el ticket, eleventa, el reporte y el celular (la misma sugerencia en `ImpresionPorCobrarDto`, cuando la app la pida).
