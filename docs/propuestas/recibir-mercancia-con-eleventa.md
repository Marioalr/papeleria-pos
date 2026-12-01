# Recibir mercancía en el POS con eleventa activo

> **Propuesta, sin programar** (2026-11-30). Lo pidió el dueño como prioridad: recibir la mercancía (F4) **solo en el POS**
> mientras eleventa sigue activo, y que la existencia y el costo bajen a eleventa por el puente. Será de lo primero que se
> adopte por completo, al menos con el mayor proveedor. Lo marcado **por revisar** lo decidí yo.

Los ejemplos son inventados. Aquí no va ningún nombre, folio, monto ni cantidad de la base de la tienda.

## La respuesta corta

Hoy no se puede: en el piloto las tres formas de recibir del POS están cerradas por el candado del inventario
(`TrastiendaEnElPiloto.RevisarInventario`):

| Dónde | Qué hace hoy con la lectura prendida |
|---|---|
| Inventario › «Agregar inventario» (`RegistroAgregarInventario`) | No se ofrece y el servicio lo rechaza |
| Inventario › «Recibir mercancía» a ciegas (`RegistroCompras.AbrirAsync`, `ContarAsync`, `CerrarAsync`) | No se abre, no se cuenta, no se cierra |
| Inventario › «Recibir con factura» (`RegistroFacturas`) | Queda solo el documento: no mueve existencias; lo que llegó se captura en eleventa |

La propuesta: **un interruptor por sucursal, «Recibir mercancía en el POS»,** que abre esas tres formas en el piloto. Al
cerrar una compra (o agregar inventario) la existencia del POS sube ya, y **un envío nuevo de la bandeja** escribe en
eleventa lo mismo que su F4: un recibo por producto, su kardex, su existencia y el costo. Todo o nada, sin repetirse.
Los ajustes, las mermas y los conteos siguen cerrados: es un candado aparte (decisión 5 de
[catálogo único](central-catalogo-unico.md)).

## Lo que hace eleventa en F4

Lo **visto** es de la observación del dueño en la matriz (2026-11-30, un producto de prueba, ya en
[migracion-eleventa.md](../migracion-eleventa.md#cómo-da-de-alta-edita-y-elimina-eleventa-un-producto-el-catálogo-único)).
Lo **deducido** sale de la copia de la matriz del 2026-10-24, de solo lectura (unos 3,700 recibos «Recepción de
inventario»).

| Tabla | Qué queda | De dónde |
|---|---|---|
| `INVENTARIO_RECIBOS` | `ID` de `GEN_INVENTARIO_RECIBOS_ID`; `FOLIO` = `ID`; `RECIBIDO_EN` al segundo; `CAJA_ID`, `USUARIO_ID`; `ALMACEN_ID` 1; sin `ORDEN_DE_COMPRA_ID` | Visto |
| `INVENTARIO_RECIBOS_DETALLE` | **Un solo renglón**: `SECUENCIA` 1, `PRODUCTO_ID`, `CANTIDAD_RECIBIDA` (positiva), `COSTO_UNITARIO` = el costo capturado | Visto; en la copia todos los recibos de F4 tienen un renglón (solo el «Inventario inicial #1» tiene muchos). Llave única (`INVENTARIO_RECIBO_ID`, `PRODUCTO_ID`) |
| `INVENTARIO_HISTORIAL` (kardex) | `RECIBO_INVENTARIO_ID`; `DESCRIPCION` «Recepción de inventario #folio»; `CANTIDAD_ANTERIOR` = lo que había; `CANTIDAD` = lo recibido, en positivo, **y suma**; `COSTO_UNITARIO` = el capturado; `COSTO_DESPUES` = **el costo nuevo del producto** (abajo); `VENTA_POR_KIT` `f`; `ALMACEN_ID` 1; misma caja y usuario | Visto; la cantidad y el costo del detalle cuadran con el kardex en todos los de la copia |
| `INVENTARIO_BALANCES` | `CANTIDAD_ACTUAL` = lo que había **más** lo recibido | Visto |
| `PRODUCTOS` | `PCOSTO` = el costo nuevo; si se cambiaron, `PVENTA`=`PFINAL` y `MAYOREO`=`PMAYOREOFINAL` con su `PVENTA_ANTERIOR` y `PMAYOREO_ANTERIOR`; `PORCENTAJE_GANANCIA` recalculado | Visto |

Tres cosas que no estaban escritas y cambian el diseño:

1. **El costo nuevo es el costo promedio, no el de la nota.** En la copia, cuando ya había existencia, `COSTO_DESPUES` es
   `(lo que había × costo de antes + lo recibido × costo capturado) / (lo que había + lo recibido)`; con cero (o nada)
   antes, es el capturado. Y `PRODUCTOS.PCOSTO` queda en ese promedio: en los 24 productos cuya última recepción movió el
   promedio, `PCOSTO` es el promedio en los 24. Ejemplo inventado: había 2 a $10.00, llegan 3 a $11.00 → `PCOSTO` $10.60.
   Es una opción de eleventa: `CONFIGURACION` tiene `inventarios.metodo_costo` = «Costo Promedio» (en la matriz y en la
   sucursal 2). La historia muestra que estuvo en «último costo» de agosto de 2025 a julio de 2026 (`COSTO_DESPUES` =
   el capturado) y en promedio antes y desde el 22 de agosto de 2026.
2. **F4 no toca `PCOSTO_ANTERIOR`.** En lo visto el 30 el costo bajó y `PCOSTO_ANTERIOR` se quedó como estaba; en la copia,
   de 61 productos cuya última recepción cambió el costo, 52 tienen `PCOSTO_ANTERIOR` en 0 y solo 3 lo tienen en el costo
   de antes. Cambiar el costo en la ventana del producto sí lo llena (visto el 30). El precio y el mayoreo sí llevan su
   `*_ANTERIOR`.
3. **`PORCENTAJE_GANANCIA` = (`PVENTA` − `PCOSTO`) / `PCOSTO` × 100 con el promedio,** a tres decimales. El promedio se
   guarda en `PCOSTO` a cuatro decimales y en `COSTO_DESPUES` a tres (deducido de 24 casos, todos cuadran).

Otros detalles de la copia: en unos 90 recibos el kardex quedó un segundo después de `RECIBIDO_EN` (eleventa tardó en
guardar); no hay recepciones sobre existencia negativa (solo un producto la tiene en negativo); dos recepciones en fracción;
y unos 86 casos del mismo producto recibido dos veces el mismo día.

## Qué se abre en el POS

**El interruptor** (por revisar): `ConfiguracionesSucursal.RecibirEnElPos`, como «Mandar los conteos a eleventa»: en
Configuración › Inventario, solo en el piloto, con «Configuración de la tienda», con el teclado y a la bitácora. **Apagado
de fábrica.** Con la lectura prendida, recibir se abre solo si están las tres cosas: `Eleventa:Activo`, `Eleventa:Escribir`
y el interruptor. Si falta una, todo sigue como hoy. Se revisa otra vez al mandar cada recepción: apagado con algo en la
bandeja, eso espera.

**Con el interruptor prendido:**

| Forma | Qué pasa |
|---|---|
| «Agregar inventario» | Se ofrece como fuera del piloto. Cada entrada es una recepción |
| «Recibir mercancía» a ciegas | Se abre, se cuenta y se cierra como fuera del piloto. Al cerrar, una recepción con lo contado |
| «Recibir con factura» | Al recibirla mueve existencias (`moverExistencias: true`). Una recepción con lo que llegó |
| «¿Cuántas hay?» al dar de alta | Solo con el POS mandando en el catálogo (el producto tiene que existir en eleventa): va después de su alta |
| Ajustes, mermas, abrir un paquete, conteo del día, conteo completo | **Siguen cerrados.** Los conteos del celular siguen con su propio interruptor |

En el POS todo queda como hoy fuera del piloto: el kardex de tipo compra con el costo de la nota, el costo promedio de
aquí, el último costo con el proveedor, las diferencias para reclamar, la bitácora y el aviso de margen bajo.

**Los productos que eleventa no tiene** (dados de alta solo en el POS, sin `PRODUCTOS.ID`): su renglón entra solo al
POS. Su existencia ya vive solo aquí (la lectura no la toca), así que no queda nada a medias; el comentario de
`TrastiendaEnElPiloto` que dice lo contrario se corrige. Con el POS mandando en el catálogo, un producto cuya alta en
eleventa todavía está en la bandeja hace esperar a la recepción hasta que entre (por revisar).

**No impide el F4 de eleventa.** Para la existencia no hay choque: lo que se reciba allá llega con la lectura como hoy. El
único riesgo es capturar **la misma** entrega en los dos lados (se duplica). Por eso el aviso al prenderlo dice «lo que
recibas aquí no lo captures en eleventa», y se puede empezar con un proveedor por costumbre, sin otro interruptor.

## Qué escribe el puente

`EnvioEleventa.RecibirAsync` (archivo nuevo `EnvioEleventa.Recepciones.cs`), con el modelo de `AjustarInventarioAsync`.
Recibe **la recepción completa**: la marca (hora local al segundo), y por cada producto de eleventa la cantidad recibida
en su unidad (la de la variante; las presentaciones ya vienen convertidas, como en el kardex) y el costo unitario de la
nota. Si dos renglones son del mismo producto, se juntan antes (la cantidad se suma y el costo se pondera).

**Una sola transacción para toda la recepción** (todo o nada), de las mismas de las ventas (foto fija, sin esperar
candados), en este orden:

1. **La huella:** si eleventa se restauró, no escribe. El contador `GEN_INVENTARIO_RECIBOS_ID` ya entra a la huella con
   A3 (#275).
2. **La marca, para no repetir:** si ya hay un recibo con `RECIBIDO_EN` = la marca y un renglón de ese producto con esa
   cantidad, para el primer producto de la recepción, ya entró: se buscan los demás, se regresan sus `ID` y no se escribe
   nada. Si aparecen unos sí y otros no, es un error que se queda por revisar (no puede pasar: van en una transacción).
   Quien manda fija la marca una vez y nunca pone dos recepciones del POS con el mismo producto en el mismo segundo.
3. **El método de costo:** se lee `inventarios.metodo_costo`. «Costo Promedio» → el promedio de arriba. Otro valor → no
   escribe y queda por revisar con su texto, hasta observarlo (por revisar: el comportamiento de «último costo» se deduce
   de la copia, pero no se sabe qué texto guarda).
4. **Cada producto:** que exista y no esté borrado (`ELIMINADO_EN` vacío). Si uno falla, no se escribe ninguno y la
   recepción queda por revisar con el nombre del producto (`ChoqueConEleventa`).
5. **Escribe, producto por producto,** con lo leído en la misma transacción: el recibo (su `ID` del contador antes, porque
   la descripción lleva el folio), su detalle, el kardex («Recepción de inventario #folio», `CANTIDAD_ANTERIOR` = lo que
   había, `COSTO_DESPUES` = el promedio a tres decimales), la existencia = lo que había más lo recibido (o el renglón nuevo
   si no tenía), y en `PRODUCTOS` solo `PCOSTO` (a cuatro decimales) y `PORCENTAJE_GANANCIA` con el `PVENTA` que tenga
   eleventa. **No toca** `PCOSTO_ANTERIOR`, `PVENTA`, `MAYOREO` ni sus `*_ANTERIOR` (el precio: abajo).

A nombre de la caja y del cajero de eleventa de la configuración de la caja (`Eleventa:Caja`, `Eleventa:Cajero`), como los
ajustes: en eleventa no queda quién recibió (por revisar, igual que en los conteos). Regresa el `ID` de cada recibo (su
folio), si ya estaba, lo que había y lo que quedó.

- **Si eleventa vende mientras tanto,** Firebird rechaza la escritura y se reintenta hasta cinco veces con la existencia
  nueva, como con las ventas y los ajustes. Si sigue chocando, sale el error y no queda nada escrito.
- **Las fracciones y el `FLOAT`:** las cuentas con el número como se ve, igual que los ajustes.
- **El tamaño:** una factura grande son unas 30 piezas; la transacción escribe unos 120 renglones. Los ajustes tardaron
  unos 25 ms cada uno en la copia; se mide.

`probar-envio-eleventa --recepcion <producto>:<cantidad>:<costo>` (se puede repetir; `--hora` fija la marca) lo escribe en
una copia y enseña qué cambió. `observar-eleventa` aprende a revisar cada recibo nuevo contra lo que escribiría el POS.

## El costo y el precio

- **El costo en eleventa lo calcula el puente con los números de eleventa,** en la misma transacción: su existencia y su
  `PCOSTO` de ese momento. No se manda el costo promedio del POS: la existencia de los dos puede diferir unos minutos, y
  así eleventa queda como si su F4 lo hubiera hecho. En el POS el costo es el suyo, como hoy.
- **El precio no cambia al recibir** (por revisar). El POS ya lo hace así: sugiere precio si el margen queda bajo y avisa.
  Mientras eleventa mande en el catálogo, el precio se sigue cambiando en la ventana de productos de eleventa (no en su F4),
  y la lectura lo trae. Con el POS mandando en el catálogo, se cambia en F3 y lo baja A3. Cambiar precio y mayoreo en la
  misma pantalla de recibir, como el F4 de eleventa, va en una entrega aparte y solo con el POS mandando en el catálogo:
  así la lectura nunca regresa un precio recién puesto.
- **`PORCENTAJE_GANANCIA`** se escribe porque F4 lo escribe. No se usa en el POS.

## La existencia del POS y la lectura

Igual que los conteos del celular. Al cerrar la compra, la existencia del POS sube ya, con su kardex de compra:

| Momento | Eleventa | POS | Qué hace la lectura |
|---|---|---|---|
| Al cerrar (había 5, llegan 12) | 5 | 17 | Nada todavía |
| La recepción sigue pendiente | 5 | 17 | La cuenta como «lo que esta caja movió y allá no está» (+12): 5 + 12 = 17, sin diferencia |
| Va en camino y no se sabe si entró | 5 o 17 | 17 | No ajusta ese producto esa vez («en camino») |
| Ya entró | 17 | 17 | Sin diferencia: ningún movimiento |
| Eleventa vendió 2 mientras tanto | 15 | 17 → 15 | Su ajuste de siempre (−2) |
| Quedó por revisar | 5 | 17 → 5 en la siguiente lectura | Deja de contarla; la existencia vuelve a seguir a eleventa. Se captura en eleventa a mano o se reintenta |

- **El kardex del conteo** (`KardexDeEleventa`): hoy toma todo renglón con `RECIBO_INVENTARIO_ID` como algo que eleventa
  sumó. Los recibos que escribió el POS (por su `ID`) dejan de contar, como ya pasa con sus ajustes.
- **Eleventa restaurada:** la recepción que se perdió queda por revisar («Eleventa ya no tiene esta recepción…»), como los
  ajustes (`RestauracionDeEleventa`).

## En la bandeja

`TipoEnvioEleventa.Recepcion`, con el `CompraId` o el `Id` de la entrada de «Agregar inventario». Va con lo demás: el mismo
candado, el respaldo del día, los reintentos y la huella. Como los ajustes, **no espera detrás de las ventas ni las
detiene** (no lleva turno ni ticket). «Dejar por revisar» busca antes en eleventa por la marca; «Ya lo anoté en eleventa»
la deja capturada. En la base del POS: la columna del interruptor, la del envío, y en la recepción su marca y el `ID` de
eleventa de cada renglón (para la marca, el kardex del conteo y la restauración).

## Coordinación con el catálogo (A3 #275 y A4 #278)

No toco `CatalogoParaEleventa.cs`, `EnvioEleventa.Catalogo.cs`, `SincronizacionEleventa.cs` ni el interruptor del
catálogo hasta que se fusionen. Lo que esta propuesta necesita de ahí:

1. **`SincronizacionEleventa.cs`:** sumar las recepciones pendientes a «lo que esta caja movió» y a «en camino» (como
   `AjustesDeConteosAsync`). Es poco y va en mi segundo PR, después de #275 y #278.
2. **El esquema de prueba y la huella:** #275 ya agrega `INVENTARIO_RECIBOS`, su detalle y el contador. Mis PR salen de
   `main` después de que entre #275.
3. **Una pregunta para A3 (por revisar con esa sesión):** el envío de un producto escribe `PCOSTO` con el último costo
   del POS (`UltimosCostos`) y llena `PCOSTO_ANTERIOR`. Con eleventa en «Costo Promedio», eso pisa el promedio que dejó la
   recepción cada vez que el producto cambie por otra cosa (un nombre, un precio). Propongo que A3 escriba el costo solo
   en el alta y cuando se capture un costo a mano (`CostosCapturados`), no en cada envío del producto.

## Lo que falta observar (sábado o domingo, contra una copia o con el producto de prueba)

En la matriz, con `observar-eleventa`, unos 15 minutos y con un producto de prueba:

1. **F4 con existencia y otro costo,** después de cambiar el costo a mano en la ventana del producto: confirma el
   promedio y si parte de `PCOSTO` (lo más probable) o del último `COSTO_DESPUES` del kardex. Si no se cambia el costo a
   mano antes, los dos son iguales y no se distingue.
2. **F4 sin cambiar precio ni mayoreo:** si toca `PVENTA_ANTERIOR`, `PMAYOREO_ANTERIOR` o `CHECADO_EN` de todos modos.
3. **F4 de un producto con existencia negativa** (con el producto de prueba: vender sin existencia y luego recibir): si
   promedia o toma el costo capturado.
4. **F4 de dos productos seguidos:** confirmar que son dos recibos (la copia dice que sí).
5. **La primera recepción del puente** contra `PDVDATA-ENSAYO.FDB` con el eleventa de ensayo abierto: cómo la enseña su
   kardex y su reporte de movimientos, y si la otra caja ve la existencia y el costo nuevos sin reiniciar.
6. **Solo leer** (sin cambiarla) la opción del método de costo en la configuración de eleventa: cómo se llama y qué otras
   opciones ofrece, para saber qué texto guarda la otra.

Nada de esto detiene la entrega R1: el puente se programa con lo deducido y las pruebas lo fijan; la observación lo
confirma antes de prender el interruptor en la tienda.

## Pruebas

**Con el Firebird de prueba** (`RecepcionEnEleventaTests`):

- Campo por campo contra lo visto el 30: el recibo, su detalle, el kardex, el balance y `PRODUCTOS`; solo cambian esas
  tablas y los contadores `GEN_INVENTARIO_RECIBOS_ID` y `GEN_INVENTARIO_HISTORIAL_ID`.
- El costo: promedio con existencia, con cero y sin balance; los redondeos de `PCOSTO`, `COSTO_DESPUES` y
  `PORCENTAJE_GANANCIA` con casos sacados de la forma de la copia; `PCOSTO_ANTERIOR`, el precio y el mayoreo sin tocar;
  otro método de costo no escribe.
- Todo o nada: una recepción de varios productos con un producto borrado en medio y un fallo justo antes de confirmar
  no dejan nada; repetirla con la misma marca no duplica y regresa los mismos `ID`; dos productos iguales se juntan.
- Eleventa vende a media escritura (con el intermediario de red) y la recepción parte de la existencia nueva; eleventa
  restaurada no escribe.

**Del servicio, de punta a punta** (`RecepcionMandadaAEleventaTests`): cerrar una compra a ciegas, recibir una factura y
agregar inventario con el interruptor prendido, y ver en eleventa cada recibo; la lectura siguiente no la deshace ni la
duplica (pendiente, en camino, ya entró, eleventa vende en medio); por revisar regresa la existencia; un producto solo del
POS entra solo aquí; el kardex del conteo no cuenta los recibos del POS; el interruptor apagado, apagado con algo en la
bandeja y el puente sin escribir no escriben nada; los ajustes y las mermas siguen cerrados.

**La pantalla, solo con el teclado:** el interruptor en Configuración, y las tres formas de recibir en el piloto.

**Contra una copia de la base real,** en la PC de desarrollo, con el servicio completo: una factura de unos 30 productos,
`observar-eleventa` en ✓ y el tiempo de la transacción. Las dos suites con carga como el CI (`taskset -c 0-3`) y las de
Firebird en local.

## Las entregas, en orden

- **R1. El puente aprende a recibir.** `EnvioEleventa.Recepciones.cs`, `probar-envio-eleventa --recepcion`, lo de
  `observar-eleventa` y sus pruebas. Sale de `main` después de #275. No abre nada en el POS.
- **R2. El POS recibe con eleventa activo.** El interruptor, el candado abierto para las tres formas, el tipo de envío,
  `RecepcionesParaEleventa`, la lectura (después de #275 y #278), el kardex del conteo, la restauración, la pantalla de la
  bandeja y la documentación en `migracion-eleventa.md`.
- **R3. Ensayo** contra la copia en la PC de desarrollo, y la observación de arriba un sábado o domingo.
- **Después (va a «Recomendaciones» del plan):** cambiar precio y mayoreo al recibir, con el POS mandando en el catálogo.

## Preguntas para el dueño

1. **¿Un solo interruptor por sucursal para las tres formas de recibir** (agregar inventario, a ciegas y con factura),
   apagado de fábrica y que lo prende usted? *Recomiendo que sí.* Empezar con el mayor proveedor es costumbre, no otro
   interruptor: lo que se reciba en eleventa sigue llegando con la lectura.
2. **El método de costo de eleventa está en «Costo Promedio»** (desde agosto de 2026; antes estuvo un año en «último
   costo»). ¿Se queda así? *Recomiendo que sí:* el POS también usa costo promedio, y el puente escribe lo mismo que haría
   el F4 de eleventa.
3. **El precio al recibir:** mientras eleventa mande en el catálogo, ¿está bien cambiarlo en la ventana de productos de
   eleventa (no en su F4) y que la recepción del POS solo mande existencia y costo? *Recomiendo que sí;* cambiarlo en la
   misma pantalla de recibir llega con «el POS manda en el catálogo».
4. **Un fin de semana, unos 15 minutos** para la observación de arriba con el producto de prueba. *Recomiendo el próximo,*
   antes de prender el interruptor.
