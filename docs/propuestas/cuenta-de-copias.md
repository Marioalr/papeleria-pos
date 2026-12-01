# La bitácora de copias y de lo impreso sin PC

> **Propuesta del 2026-12-01, para revisar antes de construir.** Sale de lo que el dueño contó al revisar el #283 (el mínimo de páginas):
> en hora pico la impresora no se detiene ni un segundo; mientras salen las copias de un cliente ya se escanean las del siguiente; llega
> alguien por una sola copia, se le saca en medio y se sigue; y no hay un orden de qué impresora usar. Así, las tarjetas «Copias del panel»
> (una por racha, cuando la impresora hace una pausa de 60 s) juntan clientes y no sirven para cobrar.
>
> **Segunda versión, el mismo día.** El dueño: «me preocupa la creación de demasiadas reglas particulares, este producto descuenta esto
> y hace eso pero el otro producto no… quizá solo debería ir en el informe o bitácora». Y hay actas que se venden sin imprimirse, al mismo
> precio del servicio: descontar caras por cada ACTA vendida sería otra regla con su excepción. Esta versión quita las reglas por
> producto: el POS junta los números y el dueño los lee.

## En corto

- **Una bitácora, no reglas:** por día y por hora, lo que contaron las impresoras al lado de lo que se cobró. El POS no descuenta nada por
  su cuenta de los cobros ni marca productos con casillas.
- **La lee el dueño:** en Reportes › Impresiones por período (y su Excel), y una línea en el corte del día.
- **Cobrar es lo de hoy:** un número y Alt+1 son esas copias; IMP sigue como está (#242).
- **Se quitan las tarjetas «Copias del panel» y «Celular o sin registrar»**, en un paso aparte y solo después de que el dueño vea la bitácora
  unos días contra la realidad.
- **El papel y el costo de lo que no está en un trabajo** salen del contador cuando se quiten las tarjetas, para que no se pierda el
  costeo. Antes, la bitácora solo muestra.
- **Los escalones de copias** son el mayoreo que el dueño pone en el producto, como en eleventa.

## El hueco de control (decisión del dueño)

**Hoy, una copia sin cobrar es una tarjeta en F2 que alguien ve. Después, será un número en un reporte que solo mira el dueño.** El
cajero ya no tiene enfrente lo que salió sin cobrarse. Es justo lo que se gana (nada que atender en hora pico) y lo que se pierde (el
aviso en el momento). Para que no quede escondido:

- **El corte del día trae una línea:** «En toda la tienda hoy, hasta ahora: caras copiadas N · copias cobradas M · impreso sin PC K
  caras», aunque el cajero no vea la bitácora durante el día. Son los números de toda la tienda (la impresora no sabe de cajas), no los
  de la caja del corte, y el renglón lo dice.
- Lo que quede sin cobrar al cierre sale en ese corte y en el reporte de ese día (si el corte es al otro día, en el del día anterior).

Es decisión del dueño aceptar este cambio; la propuesta no lo da por hecho.

## La bitácora

Una tabla por día, con una fila por hora (y el total del día), para toda la tienda (la suma de las impresoras):

| Columna | De dónde sale |
|---|---|
| Caras copiadas (B/N, color) | La tabla por función de la WF-6590, la que ya separa las copias de lo impreso (#243). Son **caras**: una copia a doble cara cuenta 2 |
| Copias cobradas (B/N, color) | La cantidad de las líneas de copias de las ventas **del POS** (el rápido de copias, otro producto de copias, las registradas en F2). Son **piezas**: una copia a doble cara se cobra 1 |
| Impreso contado | El total de la impresora menos las caras copiadas |
| Impreso desde las PC | Lo que mandaron los agentes de las PC |
| Impreso sin PC | Impreso contado menos lo de las PC |
| Servicios vendidos | Cuántos de cada servicio (ACTA, CURP, RECIBO…), como ya salen en las ventas |
| IMP a mano | El monto de la línea «Impresiones» que no vino de F2 (lo que se escribió a mano) |

- **Sin cuentas automáticas sobre los cobros:** la bitácora no decide qué acta se imprimió ni qué parte de IMP a mano fueron copias. Pone
  los números juntos y el dueño los lee («a las 11, tantas caras copiadas, tantas copias cobradas y tanto de IMP a mano»).
- **Caras contra piezas:** las dos columnas no tienen que dar igual. Con copias a doble cara, las caras son el doble de las piezas. Los
  encabezados lo dicen así, sin convertir una en otra.
- **Solo las ventas del POS:** las copias cobradas en una caja de eleventa (en el piloto, la caja 2) no entran. El POS no lee las ventas
  de eleventa durante el día, y aunque las leyera, COP va a granel por el monto: no dice cuántas copias fueron. La bitácora lo dice en una
  nota: «Las copias cobradas en eleventa no se cuentan aquí».
- **Otra impresora:** si una impresora no separa copias de lo impreso (su tabla por función no existe o no cuadra; hoy pasa con
  cualquiera que no sea la WF-6590, y la L5590 no está verificada), sus columnas de copias e impreso dicen **«sin dato»**, no 0. Su total
  contado sí se ve.
- **Qué tanto se usa el producto de copias:** sale de dos columnas (copias cobradas contra caras copiadas). Mientras los cajeros sigan
  cobrando copias como IMP a mano, saldrá bajo; cuando suba, la bitácora ya cuadra casi sola.
- **Por cajero, solo lo cobrado:** el Excel desglosa por cajero las copias cobradas y el IMP a mano. Lo contado no tiene cajero (la
  impresora no sabe quién la usó): no se reparte.
- **Por día:** lo de cada día va a su fila; lo que quedó sin cobrar ayer se queda en ayer.
- **Lo que infla «Impreso sin PC»:** una caja sin red sube sus trabajos después (los guarda y los manda al volver); como la bitácora se
  calcula al verla, esa hora se corrige sola cuando llegan. Lo que la impresora imprime sola (la hoja de prueba de inyectores, un reporte)
  sí queda como impreso sin PC: el dueño lo lee así. El POS no sabe cuándo el agente de una PC dejó de medir (no hay latido por agente;
  solo el de la caja), así que no lo puede marcar.
- **Horas sin lectura:** si el POS estuvo apagado o la impresora fuera de alcance, lo que contó en ese tiempo cae en la hora de la
  siguiente lectura. Esa fila lo dice: «incluye lo de las 9:10 a las 11:40, sin lectura».
- **Nunca negativo sin explicación:** de cada trabajo de una PC se usa lo que contó la impresora cuando existe (un atasco cuenta menos de lo
  que se mandó), y si no, sus caras. Aun así, «Impreso sin PC» puede dar negativo (un trabajo cuyas caras la impresora contó en otra hora,
  o una lectura perdida). Entonces se muestra 0 con la nota «la impresora contó N menos de lo que mandaron las PC en esta hora», y el total
  del día lo absorbe.
- **Nunca inventa:** las mismas reglas de hoy para el contador (otra serie, contador que baja, saltos imposibles); esa hora dice que no
  se pudo contar.

## El papel y el costo (para no perder el costeo)

Hoy cada tarjeta lleva su costo (las caras que contó la impresora, como carta, con la tinta estimada de la impresora) y, al cobrarse,
descuenta su papel del inventario (carta, una hoja por cara). Sin tarjetas, eso tiene que salir de otro lado.

- **En el paso 1, la bitácora solo muestra.** Mientras haya tarjetas, ellas siguen llevando el costo y descontando la carta, como hoy. La
  bitácora no toca el inventario ni agrega costos: así no hay doble descuento. El costo y el papel por el contador empiezan en el paso 2,
  junto con quitar las tarjetas.
- **Lo «sin trabajo» (desde el paso 2):** las caras que contó la impresora y no están en ningún trabajo registrado (impresiones de las PC,
  copias registradas en F2, trabajos del POS). Son las copias cobradas con el rápido, lo impreso sin PC y lo que nadie cobró.
- **Su costo:** caras sin trabajo × el costo de una cara como hoy lo estima la tarjeta (carta, la tinta por cara de la impresora, B/N y
  color aparte). En «Impresiones por período» sale como una fila propia, «Por el contador (sin trabajo)», con costo y sin precio: lo
  cobrado de esas copias está en la venta de su producto.
- **Su papel:** una sola salida del inventario por día y por impresora, «Papel del contador», como carta y una hoja por cara (lo mismo que
  hacen hoy las tarjetas; la impresora no dice si fue a doble cara). El estimado del papel en la charola también lo resta, para que no
  avise tarde.
- **Cuándo se hace, y lo que llega después:** el día es el día del calendario de la tienda, no el corte (el corte puede ser al otro día o
  no hacerse). La salida de un día se pone con la primera lectura del día siguiente y se recalcula cada vez que llega un trabajo de ese
  día (una caja sin red sube después los suyos, que traen su propio papel): se ajusta por la diferencia, en la misma salida, y nunca hay
  dos salidas del mismo día e impresora.
- **Vender el producto de copias no descuenta carta por sí mismo:** ni por su inventario ni como kit con carta. Si lo hiciera, la carta
  saldría dos veces (por la venta y por el contador). El producto de copias tiene que ser un servicio o una mercancía sin inventario; el
  paso 2 lo revisa en el catálogo y la Configuración avisa si uno de copias descuenta carta.
- **Decisión, con su efecto:** es una regla general (lo que la impresora contó y nadie registró gasta carta), no una por producto. Si el
  dueño prefiere no descontar papel por el contador, el inventario de carta queda más alto que el real por todas las copias, y el aviso
  de la charola, tarde. Se recomienda descontarlo.

## Cobrar

- **No cambia:** un número y Alt+1, o Alt+1 varias veces. IMP sigue para las impresiones y los servicios, como se decidió en el #242.
- **Copia color:** si el dueño quiere un rápido, es un producto más con su precio; no lleva nada especial.
- **Las actas:** se venden como hoy. Las que no se imprimen no cambian nada: la bitácora solo las cuenta.

## Los escalones de copias

- **El mayoreo que el dueño pone en el producto** de copias, como cualquier producto con mayoreo del catálogo y como en eleventa.
- **Pregunta al dueño (el «parejo»).** Con números inventados (no son los de la tienda): si el producto costara $5 por pieza y $4 desde 11,
  10 copias costarían $50 y 11 copias $44. El dueño había elegido «parejo» (que se quede en $50 hasta que $4 × copias lo pase, a las 13),
  pero eso es una
  regla propia. Opciones:
  1. **El mayoreo de siempre** (sin regla nueva): como cualquier producto del catálogo con mayoreo, y como lo hace eleventa con ese mismo
     producto.
  2. **«Parejo» para todo el mayoreo de la tienda:** una sola regla, igual para todos los productos. Cambia el precio de otros productos
     con mayoreo, y deja de dar lo mismo que eleventa en esos casos.
  3. **«Parejo» solo en las copias:** es justo la clase de regla particular que se quiere evitar.

  Se recomienda la 1: sin reglas nuevas, y el salto lo ve el cajero en el renglón.

## Quitar las tarjetas (paso 2, aparte)

**No sale hasta que el dueño vea la bitácora unos días contra la realidad y lo confirme.** Es otro PR, después del paso 1.

- Dejan de salir en F2 las tarjetas «Copias del panel» y «Celular o sin registrar». Lo que contaban está en la bitácora.
- El botón «Copias del panel» de F2 (registrar copias a mano, con su papel y doble cara) se queda: es un trabajo de copias como hoy.
- Las que estén por cobrar al actualizar se quedan hasta que se cobren o se marquen. No salen nuevas.
- Con esto, la pregunta del #283 (el mínimo de páginas en las tarjetas) deja de importar; se quita de docs/impresion.md en un PR desde
  main, después del #283.

### Lo que cambia en los reportes y avisos al quitarlas

| Dónde | Hoy | Después |
|---|---|---|
| Impresiones por período, «Por tipo» (pantalla y Excel) | «Copias o celular (por el contador)», y en «Copias del panel» las detectadas junto con las registradas | Sin la de contador para los días nuevos; «Copias del panel» solo las registradas en F2; más la fila «Por el contador (sin trabajo)», con su costo |
| Impresiones por período, «Por PC» | «celular o copias» y «panel de la impresora» | Ya no salen en los días nuevos |
| Impresiones por período, «No vendidas» | Incluye tarjetas marcadas | Solo trabajos |
| Excel, hoja «Impresiones» | Las tarjetas, con «Contó la impresora» | Sin tarjetas nuevas; la columna sigue para los trabajos de las PC |
| Excel, «Hojas que faltaron» | Solo impresiones de las PC (atascos) | Igual: no toma tarjetas |
| Configuración, «lo del día» de cada impresora | «Contó N caras; registradas M (… en copias cobradas)» y «"Copias o celular" hoy: N caras en tarjetas…» | Lo contado contra lo registrado se queda (es la bitácora de esa impresora); la línea de tarjetas se va. Ojo: hoy «copias cobradas» cuenta también las no cobradas; se corrige el texto a «copias registradas» |
| Configuración, poner o quitar las tarjetas y su pausa | Por impresora | Se va |
| Resumen diario de Telegram | «Contó N caras, registradas M · sin registrar …» | Igual (ya es lo de la bitácora) |
| «La impresora contó X de N caras» de un trabajo (atasco, cancelación, póster) | En F2, el aviso y «solo lo que salió» | Igual: es por trabajo, no usa tarjetas |
| Póster | No hay una conciliación aparte: sus caras entran a la cuenta como las de cualquier impresión | Igual |

## Cómo encaja con «servicios, medir» (#242)

- **No cambia nada del #242:** los servicios se siguen cobrando como «Impresiones»; marcar un servicio sigue siendo solo para medir.
- **La bitácora suma datos para el mismo análisis de unos meses:** caras copiadas y copias cobradas, lo impreso sin PC y los servicios
  vendidos, hora por hora.

## Lo que falta saber del dueño

1. **El hueco de control:** si acepta que lo sin cobrar sea un número en el reporte y en el corte, no una tarjeta en F2.
2. **Los escalones:** la opción 1, 2 o 3 de arriba, y el escalón de más de 100 copias.
3. **El papel por el contador:** descontarlo (recomendado) o no.
4. Si Copia color lleva su rápido.

## Para leerla (el dueño, 2026-12-01)

El dueño quiere distinguir tres casos el día que la abra, sin reglas nuevas en la venta. Van en el paso 1:

1. **«Cómo leer esta tabla»**, en el reporte y en una hoja del Excel:
   - **Copias que se sacaron y no se registraron** (se olvidaron, o se cobraron y no se anotaron): aquí, más caras copiadas que copias cobradas.
   - **Dinero que no llegó al cajón:** no aquí, en el corte de caja.
   - **Un descuido o algo a propósito:** en cómo se repite con los días. Un descuido es poco, suelto y se va; algo a propósito se repite, en el
     mismo turno y en cantidades parecidas.
   - Los cuidados, una línea cada uno:
     - caras contra piezas (doble cara);
     - IMP a mano sin cantidad;
     - la caja de eleventa no cuenta;
     - lo que la impresora imprime sola en «impreso sin PC»;
     - horas sin lectura;
     - por hora es aproximado.
2. **«Posible sin cobrar (aprox.)», por hora y por día:**
   - Son las caras copiadas menos las caras de lo cobrado. Las copias de F2 llevan sus caras, a doble cara o no; las de un producto cuentan
     una cara por pieza.
   - Si no se puede estimar, lo dice en vez de inventar: «Sin dato» si una impresora no separa las copias, o «No se estima: hay $X cobrados
     por monto» si hay IMP o COP a mano.
   - Al lado, **quién cobraba** en esa hora: los turnos abiertos y quien vendió.
3. **Lo normal:**
   - De los 28 días de antes de la misma sucursal: del 10 % más bajo al 10 % más alto de «posible sin cobrar», por hora y por día.
   - Hacen falta 7 días con copias; antes dice «todavía sin historial».
   - Lo que pasa de ahí se dice con texto: «Fuera de lo normal: 9 caras posibles sin cobrar, y lo usual en una hora es de 0 a 3».
   - Dónde se mide primero: la bitácora compara con lo cobrado **en el POS**. En la sucursal 2 el POS solo lee y todo se cobra en eleventa,
     así que ahí hace falta que el POS cobre (la primera escritura real, decisión del dueño); si no, se empieza en la matriz cuando el POS
     cobre ahí. Un día sin ventas del POS, la bitácora dice «Esta sucursal no cobró en el POS ese día: no hay copias cobradas que comparar»
     en vez de enseñar todo como «posible sin cobrar».

## Qué se construye, en orden (se aprueba por pasos)

1. **La bitácora** (solo para el dueño, en el reporte y el corte). Solo muestra: no quita nada, no toca el inventario ni los costos (las
   tarjetas los siguen llevando). Se puede comparar unos días la bitácora contra ellas y contra la realidad. Un PR.
2. **Quitar las tarjetas, con el costo y el papel por el contador,** cuando el dueño lo confirme después de ver el paso 1. Otro PR.
3. **Los precios de mayoreo de las copias,** según la respuesta (con la opción 1, solo los pone el dueño en el producto: no hay código).

Cada paso con sus pruebas, y su sección en docs/pruebas-en-tienda.md.
