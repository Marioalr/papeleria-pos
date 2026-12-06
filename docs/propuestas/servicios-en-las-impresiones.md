# Marcar impresiones como servicio

> **Propuesta del 2026-11-28, para revisar con el dueño.** Él pidió que el POS reconozca la CURP, el acta y el recibo y **sugiera**
> marcarlas como servicio (sin marcarlas en automático). También pidió un botón para marcar como servicio cualquier impresión,
> preguntando cuánto se cobró. Antes de eso hay que decidir **cómo se manejan los servicios**: un producto «Servicio» causa roces (el
> cliente pregunta qué es), uno por servicio no alcanza para los variados, y un contador de tiempo es conflictivo.
>
> **Corregido por el dueño (2026-12-02):** «fue un malentendido, pedí que los servicios registrados siguieran dándose de baja igual que
> ahora […] pero el resto de servicios que se daban con imp se mantiene igual». Los **servicios registrados** (CURP, recibo, acta: los
> que tienen producto) van en **su propia línea, con su producto**, como se cobraban antes en eleventa; lo demás sigue en «Impresiones».
> Ver [Los servicios registrados, con su producto](#los-servicios-registrados-con-su-producto-2026-12-02). Lo de abajo (todo en
> «Impresiones») queda para los que no tienen producto.
>
> **Decidido por el dueño (2026-11-28), aclarado el 2026-12-02:** «vamos a dejar todo exactamente como ahora». El 2026-12-02 aclaró
> que «como ahora» incluía que los servicios registrados (CURP, recibo, acta) se siguieran cobrando con su producto; lo que sigue vale para
> los demás: el ticket dice «Impresiones», los cortes
> reportan impresiones y el inventario (y eleventa) mueve impresiones. Lo que se agrega es **marcar una impresión como servicio** (lo de
> esta propuesta), solo para medir. En unos meses se analizan los datos: cuántos servicios ajenos a los trámites del Estado se hicieron,
> cuánto se cobraron y cómo eran sus documentos; y, junto, el concentrado de lo que ya tenía Control Print, ahora cargado en el POS. Con
> eso se decide si conviene un producto o un servicio, cuándo, y cómo descontar cartuchos y consumibles. **Hecho en este PR:**
> [lo que ya está](#lo-que-ya-está-2026-11-28).

## En corto

- **La impresión con su servicio:** el servicio no es un producto aparte. Se marca sobre la tarjeta de F2, con lo que se cobró en
  total, y se guarda cuánto costaba imprimirla.
- **Todo sigue como ahora** (el dueño): el ticket, el corte y eleventa dicen «Impresiones», con lo que se cobró. El servicio solo queda
  anotado, para el Excel de Reportes › Impresiones por período. **Salvo los servicios registrados** (CURP, recibo y acta), que desde
  el 2026-12-02 van con su producto, en su propia línea ([abajo](#los-servicios-registrados-con-su-producto-2026-12-02)).
- **Sin tiempo por ahora** (el dueño, 2026-11-28: «descarta el temporizador por ahora»): ni contador ni minutos medidos.
- **La lista de servicios:** los que se reconocen por el nombre (con el precio de su producto si lo tiene: CURP, RECIBO, ACTA) y
  «Otro servicio», con una nota.

## Lo que dicen los datos

Con los datos de Control Print (3,438 trabajos del 26 de septiembre al 20 de noviembre) y la venta del año de eleventa (la hoja de
departamentos del 24 de octubre):

| | Control Print (55 días) | eleventa (un año) |
|---|---|---|
| CURP | **404** impresiones; precio de la impresión: mediana **$3** | 133 vendidas con el producto CURP ($10) |
| Recibo de CFE | 108 | 175 con RECIBO ($15) |
| Acta de nacimiento | 5 | 161 con ACTA ($150; lleva el costo de sacarla) |
| Constancia del SAT | 18 | — (sin producto) |
| Cita (verificación y otras) | 17 | «CITA D» |
| Vigencia del IMSS | 10 | — |
| «Servicios» (el genérico) | — | casi nada |
| Impresiones (IMP) | 3,438 en total | el producto que más vende de la tienda, por mucho |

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

## Cómo funciona

### En F2

1. La tarjeta que parece servicio sale con su sugerencia: **«¿CURP?»**, «¿Recibo de CFE?»… (ya hecho). No se marca sola.
2. Con el cursor en una tarjeta, **S** (o el botón «Servicio») abre un cuadro chico, como el del motivo de «No vendida»:
   - **¿Qué servicio?** Los que se reconocen por el nombre. Si había sugerencia, ya viene elegida. Al final va **«Otro servicio»**,
     con una nota corta opcional («registro de cita», «transcripción»), que se puede dejar vacía.
   - **¿Cuánto se cobró?** En total, con la impresión incluida. Viene con el precio del producto (CURP $10, recibo $15); en «Otro»
     viene vacío y se escribe.
   - Enter guarda y la deja elegida; Esc cancela. Todo con el teclado.
3. La tarjeta queda con su servicio («CURP») y lo que se cobró en lugar del precio de la impresión, y se cobra como siempre (Enter en
   F2 y F12), en «Impresiones».
4. **Varias impresiones, un servicio** (la CURP y su acta para el mismo trámite, o un documento de tres archivos): se eligen juntas y
   se marcan una vez; el precio es del grupo.

### En el ticket, el corte y eleventa: como ahora

El dueño (2026-11-28) decidió no cambiar nada de eso: todo va en «Impresiones», con lo que se cobró por el servicio (repartido entre sus
impresiones, en proporción a su precio de impresión). A eleventa va como IMP, como hoy. Así no hay roces con el método de ahora ni
preguntas del cliente.

Por dentro, cada servicio guarda qué fue, su nota, lo que se cobró, lo que costaba imprimirlo, lo que sugería F2 y quién lo marcó; y cada
impresión, su servicio y su precio de impresión. Con eso, en unos meses, el Excel de Impresiones por período dice:

- **«Servicios»:** cada servicio marcado, con sus páginas, caras, color, lo que se cobró, lo que costaba imprimirlo, lo que se cobró de
  más («Por el servicio»), el costo (con el permiso), los documentos, la PC, quién atendió y si ya se cobró.
- **«Servicios por tipo»:** cuántos de cada uno y cuánto sumaron.
- **«Servicios reconocidos»:** lo que se reconoce por el nombre (marcado o no), del POS y del historial de Control Print, cada uno aparte.

### El historial de Control Print, en el POS

`importar-historial-control-print --base pos.db [--carpeta <recopilación>]` trae a la base del POS los trabajos de una recopilación de
Control Print (`recopilar-control-print`; la del 2026-11-20 tiene 3,475, del 26 de septiembre al 20 de noviembre). Van a una tabla aparte
(`HistorialControlPrint`): nunca salen en F2 ni se cobran, y Control Print no se toca. Se puede correr otra vez con una recopilación más
nueva: lo que ya estaba se pone al día. En los días en que el POS y Control Print miraban la misma cola, una impresión puede estar en los
dos: por eso el Excel los da aparte.

### El tiempo: descartado por ahora

El dueño (2026-11-28): «descarta el temporizador por ahora». Ni contador ni minutos medidos solos. Si vuelve, la idea era tomar los
minutos sin que nadie oprima nada (de la primera hoja a la última, y la duración del panel de los trámites), solo como dato.

### Lo que no cambia

- Se cobra con F2 como siempre; sin marcarla, la impresión se cobra a su precio, como hoy.
- **Ninguna se marca sola**, ni siquiera con la sugerencia.
- La CURP del panel de los trámites (`/curp`) sigue igual: ya se cobra con su producto y su copia incluida no sale en F2.

## Los servicios registrados, con su producto (2026-12-02)

El dueño marcó un recibo como servicio junto con unas impresiones y esperaba ver en eleventa «solo el recibo y los .6 de imp»: un
renglón RECIBO y otro IMP. Así queda:

**Qué es un servicio registrado.** Uno reconocido cuyo `ServicioReconocido.CodigoProducto` (CURP, RECIBO, ACTA) es un producto activo
del catálogo de la sucursal; en el piloto (`Eleventa:Escribir`), además ligado a su producto de eleventa (el mapeo de la importación, o
el que le dio el alta del POS). La constancia del SAT, la vigencia, la cita y «Otro servicio» no tienen producto: siguen en
«Impresiones»/IMP, como cada impresión sin servicio. Ninguna regla nueva por producto: solo el código que ya trae cada reconocido.

1. **Dónde se arma.** En los mismos lugares que la línea de impresiones, con la misma función de reparto:
   - `ApiCaja.FijarImpresionesAsync` (el cobro de la caja, el del celular —cotizar y cobrar— y el ticket que el celular manda a una
     caja): las impresiones con un servicio registrado salen de la suma de «Impresiones» y van a una línea por producto.
   - `ImpresionesDelTicket.Fijar` (`TicketsEnEspera.cs`, lo que se ve en el ticket al elegir en F2 y al regresar un ticket en espera):
     lo mismo, con el producto de la foto del catálogo. El servicio decide al cobrar; el total no cambia nunca (los trabajos ya llevan
     su parte de lo cobrado), solo cómo se reparte en líneas.
   - Los trabajos del servicio se cobran y se ligan a la venta como hoy (`VentaId`), y el papel sale igual.
2. **Precio.** La línea vale lo que se cobró: cantidad = cuántos servicios de ese producto (dos CURP, 2), precio = el de lista del
   producto, importe = la suma de lo cobrado. El mayoreo, las promociones, los precios por cantidad y el descuento del cliente no le
   aplican. Con más que la lista, va al precio usado (importe entre cantidad); con menos, sin pedir el permiso de dar descuento ni
   contar en el reporte de descuentos del cajero (el cobro se decidió al marcar, como hoy). El puente ya escribe los dos casos y
   ninguno queda por revisar (una prueba con Firebird lo confirma, con el corte de eleventa cuadrado).
3. **Inventario y costo.** Como cualquier venta de su producto: si lleva inventario aquí (o en eleventa), se descuenta como siempre; si
   no, nada. El papel sale aparte, por los trabajos, y es otro producto: no hay doble descuento. El costo de la línea es el de su
   producto (el del kardex, como en su venta normal; cero si no tiene) **más** lo que costaba imprimir sus hojas. El reporte de
   impresiones por período suma el costo de los trabajos, no el de las líneas; el corte y los reportes de ventas suman las líneas. Cada
   uno lo cuenta una vez.
4. **Sin el producto** (no está, está apagado, o en el piloto no está ligado a eleventa): el servicio va en «Impresiones»/IMP, como hoy,
   sin detener la venta. F2 lo dice en el cuadro del servicio («RECIBO no está en el catálogo: se cobrará en Impresiones») y en la
   tarjeta ya marcada (el producto pudo apagarse después). Se decide al cobrar, con el catálogo de ese momento: un ticket en espera
   cuyo producto se apagó se cobra en «Impresiones».
5. **Lo demás:**
   - **Devolución:** la línea del servicio se devuelve completa (como «Impresiones»), regresa por cobrar solo sus trabajos y, aquí y
     en eleventa, se devuelve como su producto (su inventario regresa si lo lleva);
     devolver «Impresiones» regresa solo los que iban ahí. **Cancelar** regresa todos.
   - **Ticket en espera, quitar el servicio antes de cobrar, Supr en la línea:** se vuelve a armar desde los trabajos; Supr en la
     línea del servicio quita del ticket sus trabajos.
   - **«No vendida»:** sin cambio (con servicio, primero se quita).
   - **Corte y reportes:** la línea cuenta como venta de su producto (en su departamento), como en eleventa; el total de impresiones
     del corte ya no la incluye, así que no se cuenta dos veces. El reporte de impresiones por período y su Excel siguen con los
     trabajos y los servicios marcados, sin cambio.
6. **Teclado:** nada nuevo que oprimir; la línea, como la de «Impresiones», no cambia de cantidad ni de precio en el ticket (se elige
   con F2) y Ctrl+E en ella abre F2.
7. **Pruebas:** recibo e impresiones sueltas → dos líneas aquí y dos renglones en eleventa (RECIBO 1 con el nombre de eleventa, IMP con
   su cantidad); «Otro servicio» → todo en IMP; sin el producto → IMP; dos CURP → cantidad 2 sin mayoreo; cobrado de menos y de más;
   devolver cada línea; un ticket en espera con el producto apagado.

**Revisión del PR #310 (2026-12-02):**

- **Se cobra completo.** Un servicio con su producto marcado en varias impresiones (un recibo por los dos lados) va entero en un
  ticket: en F2, elegir o quitar una de sus impresiones elige o quita todas, y su chip lo dice («· las 2 juntas»). El servicio no
  cobra ni cotiza un ticket que traiga solo parte de ellas (una caja vieja, el celular): «Recibo de CFE se cobra completo: falta
  «…» en el ticket. Elígelo en F2 con las demás.» A medias se vendían dos RECIBO por uno. Sin su producto, va en «Impresiones» como
  cualquiera y no se pide completo.
- **En el ticket, lo que se cobró por pieza.** La línea guarda su precio de lista (eleventa lo necesita para el descuento), pero la
  pantalla, el ticket impreso, el de la devolución y el celular enseñan lo cobrado entre las piezas: «1 Recibo de luz $20.00 $20.00».
- **El papel de una devolución parcial** (la línea del servicio, o «Impresiones» con servicios en su línea) regresa al producto en que
  quedó el papel, también si se juntó con otro; si el papel de la Configuración cambió desde la venta, regresa la parte de esas
  impresiones por sus hojas.
- **Al actualizar:** con la caja ya nueva y el servicio todavía sin actualizar, F2 dice «Se cobra en «Impresiones»» aunque la caja
  enseñe la línea aparte; el cobro lo hace el servicio, con su versión. Se corrige solo al actualizar el servicio (el instalador
  actualiza los dos juntos).
- **Lo que se devuelve en eleventa.** Si la venta trae el mismo producto escaneado y con su servicio (un recibo suelto y otro con
  sus impresiones), lo que eleventa devuelve toma primero lo escaneado: la línea del servicio va al final y sus impresiones no vuelven
  por cobrar por devolver la pieza suelta. Cuando eleventa devuelve una línea de impresiones o la de un servicio, su papel regresa al
  inventario como en una devolución de aquí (antes solo se liberaban los trabajos y, al cobrarlos otra vez, el papel salía dos veces).

**Decidido sin el dueño, por revisar:** en el piloto, «ligado a eleventa» se pide para no mandar un artículo común; el redondeo del
efectivo no toca la línea del servicio (como «Impresiones»).

## Lo que se decidió

- **El dueño (2026-12-02):** aclaró que «todo como ahora» incluía que los servicios registrados (con producto) se siguieran cobrando
  con su producto, en su propia línea; los demás, en «Impresiones».
- **El dueño (2026-11-28):** todo como ahora (ticket, corte, inventario y eleventa en «Impresiones»); marcar como servicio para medir;
  el concentrado con lo de Control Print; el temporizador, descartado por ahora.
- **El dueño (2026-11-29), sobre lo que se cobra al marcarlo:** «se queda como está, para no cambiar cómo se trabaja hasta ahora, pero
  también se mide para el futuro». Al marcar un servicio, su impresión se cobra con lo que se escribió en «¿Cuánto se cobró?» (en la línea
  «Impresiones», como siempre), y además se guarda para medir.
- **Decidido sin el dueño, por revisar** (lo recomendado):
  1. «¿Cuánto se cobró?» es el total, con la impresión incluida (lo que el empleado le dice al cliente).
  2. Se puede cobrar menos que la impresión (es un servicio, el empleado decide); el Excel lo enseña. No lleva autorización: cualquier
     cajero marca, como «no vendida».
  3. La lista: los reconocidos y «Otro servicio». Que salga de los productos del catálogo queda para cuando se decida si son productos.
  4. La tecla: **S** en la tarjeta (o el botón «Servicio» para las elegidas). Falta verlo en la caja de Windows, también en la vista grande.
  5. Se sugieren también la constancia del SAT, la vigencia del IMSS y las citas, sin precio (no tienen producto).
  6. Varias impresiones en un servicio: S con varias elegidas las junta. Marcar una que ya estaba en otro servicio quita ese otro
     completo. Ya cobrado, no se cambia.
  7. Lo que no se marca: las de Control Print (solo se leen) y las «Copias o celular» del contador (cambian mientras cuenta).
  8. Marcada, «no vendida», «solo lo que salió» y «lo cotizado» piden quitar antes el servicio.

**Pospuesto (el dueño, 2026-11-28):** borrar la miniatura de una CURP o un acta reconocida. Va en una sección propia sobre los
datos de los clientes, de alcance más grande.

## Lo que ya está (2026-11-28)

- `ServiciosReconocidos` (en el módulo): reconoce por el nombre del documento la CURP, el recibo de CFE, el acta de nacimiento, la
  constancia del SAT, la vigencia del IMSS y las citas. No reconoce nada con más de 5 caras ni lo de un trámite del POS («T-0042 ·
  CURP»).
- **F2:** la sugerencia («¿CURP?», morado claro) y, marcada, el nombre del servicio (morado). Con el cursor en una tarjeta, **S** abre el
  cuadro: qué servicio (ya viene el sugerido), «¿Cuánto se cobró?» (con el precio del producto, si hay) y una nota. Enter guarda, Esc
  regresa; «Quitar el servicio» si ya tenía. Si alguna ya estaba en el ticket, el ticket se pone al día.
- **El servicio:** `ServiciosDeImpresion` (migración `ServiciosDeImpresion`), `POST …/impresiones/servicio`,
  `POST …/impresiones/servicio/{id}/quitar` y `GET …/impresiones/servicios` (las opciones).
- **El concentrado:** el historial de Control Print (`importar-historial-control-print`) y las tres hojas del Excel.
- **Lo que falta:** que el celular (PR #241) lea el servicio de cada impresión, la sección de los datos de los clientes (las miniaturas)
  y, en unos meses, el análisis.
