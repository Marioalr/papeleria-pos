# Recibir mercancía en el POS con eleventa activo

> **Aprobada por el dueño** (2026-11-30, PR #280: «Las recomendaciones me parecen bien»). **R1 hecha** (el puente:
> [cómo quedó](../migracion-eleventa.md#recibir-mercancía-cómo-lo-escribe-el-puente-r1)) y **R2 hecha** (el POS:
> [cómo quedó](../migracion-eleventa.md#recibir-mercancía-en-el-pos-r2)); faltan R3 y R4. Lo pidió el
> dueño como prioridad: recibir la mercancía (F4) **solo en el POS** mientras eleventa sigue activo, y que la existencia y
> el costo bajen a eleventa por el puente. Será de lo primero que se adopte por completo, al menos con el mayor proveedor.
> Lo marcado **por revisar** lo decidí yo; lo que contestó el dueño está [al final](#respuestas-del-dueño-2026-11-30).

Los ejemplos son inventados. Aquí no va ningún nombre, folio, monto ni cantidad de la base de la tienda.

## Con la terminación del puente (2026-12-04)

El dueño aprobó [terminar el puente con eleventa](puente-terminacion.md) el 2026-12-04 («Aprobada»). Para recibir cambia lo
siguiente. Entra con los PR 2, 3 y 5 del puente. **Con el PR 3 ya entraron el interruptor y lo del PR 2:** lo de abajo que dice
«el interruptor» es el «Interruptor con eleventa». Lo del PR 5 (el alta con existencia) sigue por hacer.

- **Un solo interruptor, temporal.** «Recibir mercancía en el POS» y «El POS manda en el catálogo» se reemplazan por el
  «Interruptor con eleventa», uno por sucursal.
  - Se prende con Alt+E arriba de cada pantalla donde se usa: «Agregar inventario», «Recibir mercancía», «Compras y notas» y
    «Recibir con factura». Lo prende quien tiene el permiso de esa pantalla (respuesta del dueño: «El de la pantalla»).
  - Se apaga solo: 5 minutos después de que nadie está en esas pantallas, o tras 15 minutos sin guardar nada (*por revisar*).
  - El aviso al prenderlo dice qué no se hace en eleventa mientras tanto, entre otras cosas recibir con F4.
  - Lo de abajo que nombra los dos interruptores pasó a ese con el PR 3. Prenderlo pide, además del puente escribiendo, la
    opción de la PC del catálogo desde el POS (`Eleventa:CatalogoDesdeElPos`), también para recibir.
- **«Compras y notas» va bajo el interruptor** junto con «Recibir mercancía» (respuesta del dueño: «Las dos»): lo contado a
  ciegas entra al cerrar la compra ahí. Capturar la nota no lo pide; «Cerrar» sí.
- **«Recibir con factura» apagado pregunta al «Recibir»** (respuesta del dueño: «Preguntar al recibir»): «Prenderlo y recibir
  aquí» o «Solo el documento» ([recibir con factura](../recibir-con-factura.md#con-la-terminación-del-puente-por-hacer)). Nunca
  queda solo el documento sin que alguien lo elija.
- **Lo que está en la bandeja se manda siempre,** con el interruptor en cualquier estado y después de un reinicio (PR 2).
  - Apagarlo ya no detiene ni descarta nada.
  - La lectura no pisa la existencia de una variante con una recepción pendiente o por revisar, en los dos modos.
- **Lo que solo está en el POS se da de alta en eleventa** cuando se reciba o se edite, aunque el interruptor esté apagado
  (PR 5). Su recepción espera a que entre el alta, como hoy.
- **La existencia del alta** cambia: abajo, «El alta con existencia».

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
[catálogo único](central-catalogo-unico.md)). Desde el 2026-12-04 el interruptor es el temporal de
[la terminación del puente](#con-la-terminación-del-puente-2026-12-04).

## Lo que hace eleventa en F4

Lo **visto** es de la observación del dueño en la matriz (2026-11-30, un producto de prueba, ya en
[migracion-eleventa.md](../migracion-eleventa.md#cómo-da-de-alta-edita-y-elimina-eleventa-un-producto-el-catálogo-único)).
Lo **deducido** sale de la copia de la matriz del 2026-10-24, de solo lectura (todos sus recibos «Recepción de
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
   antes, es el capturado. Y `PRODUCTOS.PCOSTO` queda en ese promedio: en todos los productos de la copia cuya última
   recepción movió el promedio, `PCOSTO` es el promedio. Ejemplo inventado: había 2 a $10.00, llegan 3 a $11.00 →
   `PCOSTO` $10.60. Es una opción de eleventa: `CONFIGURACION` tiene `inventarios.metodo_costo` = «Costo Promedio» (en la
   matriz y en la sucursal 2). La historia muestra que el método cambió alguna vez: hay temporadas en que `COSTO_DESPUES`
   es siempre el capturado («último costo»).
2. **F4 no toca `PCOSTO_ANTERIOR`.** Visto el 30: el costo bajó y `PCOSTO_ANTERIOR` se quedó como estaba. En la copia lo
   confirma la mayoría de los productos cuya última recepción cambió el costo: tienen `PCOSTO_ANTERIOR` en 0, no en el
   costo de antes. Cambiar el costo en la ventana del producto sí lo llena (visto el 30). El precio y el mayoreo sí llevan
   su `*_ANTERIOR`.
3. **`PORCENTAJE_GANANCIA` = (`PVENTA` − `PCOSTO`) / `PCOSTO` × 100 con el promedio,** a tres decimales. El promedio se
   guarda en `PCOSTO` a cuatro decimales y en `COSTO_DESPUES` a tres (deducido: cuadra en todos los casos de la copia).

Otros detalles de la copia: a veces el kardex quedó un segundo después de `RECIBIDO_EN` (eleventa tardó en guardar); no
hay recepciones sobre existencia negativa; hay pocas en fracción; y es común recibir el mismo producto dos veces el mismo
día.

## Qué se abre en el POS

**El interruptor** (decidido por el dueño): `ConfiguracionesSucursal.RecibirEnElPos`, como «Mandar los conteos a eleventa»: en
Configuración › Inventario, solo en el piloto, con «Configuración de la tienda», con el teclado y a la bitácora. **Apagado
de fábrica.** Con la lectura prendida, recibir se abre solo si están las tres cosas: `Eleventa:Activo`, `Eleventa:Escribir`
y el interruptor. Si falta una, todo sigue como hoy. Lo que ya está en la bandeja se manda aunque después se apague
(terminar el puente, PR 2, G2 a): el interruptor solo decide si se recibe aquí. Antes se revisaba otra vez al mandar cada
recepción, y apagado con algo en la bandeja, eso esperaba. **La sucursal es la de esta instalación**
(`IdentidadDeLaInstalacion`): el interruptor se guarda y se lee en la fila de esa sucursal, y quien lo consulte (la pantalla,
los registros, la bandeja) nunca toma «alguna» o «la primera» sucursal. Sin identidad, no se abre (el error de `SinSucursal`).
**Desde el PR 3 de terminar el puente** lo reemplaza el «Interruptor con eleventa», temporal, que vive en la memoria del
servicio y deja cada cambio de estado en la bitácora ([arriba](#con-la-terminación-del-puente-2026-12-04)). `RecibirEnElPos` se
queda en falso y ya no se lee.

**Con el interruptor prendido:**

| Forma | Qué pasa |
|---|---|
| «Agregar inventario» | Se ofrece como fuera del piloto. Cada entrada es una recepción |
| «Recibir mercancía» a ciegas | Se abre, se cuenta y se cierra como fuera del piloto. Al cerrar, una recepción con lo contado |
| «Recibir con factura» | Al recibirla mueve existencias (`moverExistencias: true`). Una recepción con lo que llegó |
| «¿Cuántas hay?» al dar de alta | Solo con el POS mandando en el catálogo (el producto tiene que existir en eleventa). Ver abajo, «El alta con existencia». Con la terminación del puente (PR 5), sale también con el interruptor apagado y va como existencia inicial |
| Ajustes, mermas, abrir un paquete, conteo del día, conteo completo | **Siguen cerrados.** Los conteos del celular siguen con su propio interruptor |

En el POS todo queda como hoy fuera del piloto: el kardex de tipo compra con el costo de la nota, el costo promedio de
aquí, el último costo con el proveedor, las diferencias para reclamar, la bitácora y el aviso de margen bajo.

**Los productos que eleventa no tiene** (dados de alta solo en el POS, sin `PRODUCTOS.ID`): su renglón entra solo al
POS. Su existencia ya vive solo aquí (la lectura no la toca), así que no queda nada a medias; el comentario de
`TrastiendaEnElPiloto` que dice lo contrario se corrige. Con el POS mandando en el catálogo, un producto cuya alta en
eleventa todavía está en la bandeja hace esperar a la recepción hasta que entre (por revisar). **Con la terminación del
puente** (PR 5), lo que solo está aquí se da de alta en eleventa al recibirlo o editarlo, aunque el interruptor esté apagado,
y su recepción espera a que entre el alta.

**El alta con existencia.** Hoy el alta de A3 (#275) escribe en eleventa el balance en 0 y el recibo «Alta inicial» en
cero. Lo que se escriba en «¿Cuántas hay?» va **solo** como una recepción aparte, que espera a que el alta entre (necesita
el `PRODUCTOS.ID`); el alta sigue en 0. Así nunca entra dos veces (la existencia inicial en el alta y además el recibo).

**El hueco** (estudio de la terminación del puente, 2026-12-04): **la existencia de lo que solo estaba en el POS se pierde al
darlo de alta.** Desde la lectura siguiente, la variante ya cuenta entre las de eleventa, y su existencia se pone en la de
eleventa (0) más lo que todavía no llega. Ejemplo inventado: había 8 solo en el POS y llegan 5 con factura. Eleventa queda
con 5 y el POS baja de 13 a 5.

**Con la terminación del puente** (PR 5; la recomendó la sesión que fusiona, G1, M1 y M2 de su revisión):
- **El alta sigue en 0.** En la misma transacción del POS en que se guarda el emparejado, se encola un envío de **«existencia
  inicial»**: un ajuste relativo, con su marca y sus reintentos, que no escribe en eleventa nada que no se haya observado.
- **Cuánto lleva:** la existencia del POS menos lo que todavía no llega a eleventa de esa variante, con su signo: ventas,
  devoluciones, recepciones y conteos. Se calcula con la misma función que usa la lectura, así que la lectura siguiente no
  mueve nada.
  - Ejemplo inventado: había 8 solo en el POS, se vendió 1 y llegan 5 con factura, así que el POS tiene 12. Todavía no llegan
    la recepción (+5) ni la venta (−1), +4 en total. La existencia inicial es 12 − 4 = 8, y eleventa queda con
    0 + 8 + 5 − 1 = 12.
- **Si da 0 o menos,** no se manda nada y el alta se queda en 0: la lectura siguiente sí mueve el POS a lo de eleventa.
- **Solo vale si el alta insertó de verdad:** en ese intento, o en un reintento que encuentra su propio recibo «Alta inicial».
  Si el producto ya estaba allá y solo se emparejó, vale la existencia de eleventa.
- **Mientras esté pendiente,** la lectura la cuenta como cualquier envío que todavía no llega.
- **«¿Cuántas hay?»** en «Nuevo producto» es la existencia del POS y sale como existencia inicial, también con el interruptor
  apagado. Deja de crear su recepción aparte.
- **Para los conteos del celular,** el ajuste se guarda como «del POS», así que un conteo de antes del alta no lo toma por
  «llegó mercancía a eleventa». El recibo «Alta inicial» sigue en 0.

**No impide el F4 de eleventa.** Para la existencia no hay choque: lo que se reciba allá llega con la lectura como hoy. El
único riesgo es capturar **la misma** entrega en los dos lados (se duplica). Por eso el aviso al prenderlo dice «lo que
recibas aquí no lo captures en eleventa», y se puede empezar con un proveedor por costumbre, sin otro interruptor. Con el
interruptor temporal del puente, el aviso es el suyo: «No modifiques nada en eleventa mientras esté prendido», con recibir
mercancía (F4) entre lo que no se hace allá.

## Qué escribe el puente

`EnvioEleventa.RecibirAsync` (archivo nuevo `EnvioEleventa.Recepciones.cs`), con el modelo de `AjustarInventarioAsync`.
Recibe **la recepción completa**: la marca (hora local al segundo), y por cada producto de eleventa la cantidad recibida
en su unidad (la de la variante; las presentaciones ya vienen convertidas, como en el kardex) y el costo unitario de la
nota. Si dos renglones son del mismo producto, se juntan antes (la cantidad se suma y el costo se pondera).

**Una sola transacción para toda la recepción** (todo o nada), de las mismas de las ventas (foto fija, sin esperar
candados), en este orden:

1. **La huella:** si eleventa se restauró, no escribe. R1 (#288) agrega el contador `GEN_INVENTARIO_RECIBOS_ID` a la
   huella. Que la huella vigile las recepciones del POS (su `Mayor` y el caso de un recibo que ya no está) va en R2.
2. **La marca, para no repetir:** si ya hay un recibo con `RECIBIDO_EN` = la marca y un renglón de ese producto con esa
   cantidad, para el primer producto de la recepción, ya entró: se buscan los demás, se regresan sus `ID` y no se escribe
   nada. Si aparecen unos sí y otros no, es un error que se queda por revisar (no puede pasar: van en una transacción).
   Quien manda fija la marca una vez y nunca pone dos recepciones del POS con el mismo producto en el mismo segundo.
   - **La marca solo se usa después de un corte.** Al confirmar, el POS guarda los `ID` de eleventa de cada renglón; desde
     ahí la recepción está enviada y no se vuelve a buscar por la marca. La marca solo decide cuando el intento anterior no
     regresó respuesta (se cortó la red al confirmar, se reinició el servicio, se restauró un respaldo del POS).
   - **El hueco:** si en eleventa alguien recibe con F4 **el mismo producto, la misma cantidad y en el mismo segundo** que
     el intento que se cortó, el reintento lo toma por suyo y no escribe: en eleventa queda una entrega en lugar de dos. Es
     el mismo hueco que los ajustes de los conteos, y solo puede pasar en la ventana de un corte. No se cierra; lo
     reduce que la marca de toda la recepción la busque por **todos** sus productos (con varios productos no puede
     coincidir por casualidad) y que el aviso al prender el interruptor diga que lo recibido aquí no se captura allá.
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

**Los casos raros del costo** (por revisar; lo que no se sabe va a la lista de observar):

| Caso | Qué hace el puente |
|---|---|
| Existencia negativa en eleventa antes de recibir (se vendió antes de que llegara) | **Se recibe** (revisión de #305; por revisar hasta observar F4 así, punto 3): queda lo que había más lo recibido, y el costo es el de la nota, como sin existencia. Con lo que había en 0 o menos, el promedio de antes se pierde; si la nota va a $0, `PCOSTO` queda en 0. Sin costo capturado, `PCOSTO` no se toca |
| `PCOSTO` en 0 antes de recibir, con existencia | El promedio sale con lo que había a costo 0, como lo calcularía eleventa (se observa, punto 7). `COSTO_DESPUES` y `PCOSTO` = ese promedio |
| Costo capturado en 0 (regalo, muestra) | Se escribe 0 en el detalle y se promedia con 0, como haría F4 (se observa, punto 7). En R2 se revisa si el POS deja cerrar una nota con un renglón en 0 y se fija con una prueba |
| `PCOSTO` nuevo en 0 (lo que queda tras los dos de arriba) | `PORCENTAJE_GANANCIA` no se puede dividir: se deja como estaba hasta observar qué escribe eleventa (punto 7) |
| `PVENTA` en 0 | La fórmula da −100: se escribe así si lo observado lo confirma; mientras, se deja como estaba |

A nombre de la caja y del cajero de eleventa de la configuración de la caja (`Eleventa:Caja`, `Eleventa:Cajero`), como los
ajustes: en eleventa no queda quién recibió (por revisar, igual que en los conteos). Regresa el `ID` de cada recibo (su
folio), si ya estaba, lo que había y lo que quedó.

- **Si eleventa vende mientras tanto,** Firebird rechaza la escritura y se reintenta hasta cinco veces con la existencia
  nueva, como con las ventas y los ajustes. Si sigue chocando, sale el error y no queda nada escrito.
- **El riesgo de la transacción grande:** una factura de unos 30 productos choca si eleventa vende **cualquiera** de ellos
  mientras se escribe, y un choque repite todo. A la hora de más venta cinco intentos pueden no alcanzar. Se mide en el
  ensayo (R3): la transacción completa contra la copia con ventas de eleventa simuladas cada pocos segundos sobre productos
  de la factura. Si no alcanza, se parte **por producto**: una transacción corta por producto, y el «todo o nada» se
  sostiene con la marca: la recepción queda enviada solo cuando todos sus productos tienen su `ID`; si se corta a media,
  el reintento salta los que ya están (por su marca) y escribe los que faltan; y la lectura trata como «en camino» a toda
  la recepción mientras no esté completa. Lo decido con la medición y lo anoto aquí.
- **Las fracciones y el `FLOAT`:** las cuentas con el número como se ve, igual que los ajustes.
- **El tamaño:** una factura grande son unas 30 piezas; la transacción escribe unos 120 renglones. Los ajustes tardaron
  unos 25 ms cada uno en la copia; se mide.

`probar-envio-eleventa --recepcion <producto>:<cantidad>:<costo>` (se puede repetir; `--hora` fija la marca) lo escribe en
una copia y enseña qué cambió. `observar-eleventa` aprende a revisar cada recibo nuevo contra lo que escribiría el POS.

## El costo y el precio

- **El costo en eleventa lo calcula el puente con los números de eleventa,** en la misma transacción: su existencia y su
  `PCOSTO` de ese momento. No se manda el costo promedio del POS: la existencia de los dos puede diferir unos minutos, y
  así eleventa queda como si su F4 lo hubiera hecho. En el POS el costo es el suyo, como hoy.
- **El precio no cambia al recibir** hasta R4. El POS ya lo hace así: sugiere precio si el margen queda bajo y avisa.
  El dueño prende «el POS manda en el catálogo» junto con recibir en el POS (decidido), así que el precio se cambia en F3
  y lo baja A3; si en algún momento estuviera prendido solo recibir, el precio se cambia en la ventana de productos de
  eleventa (no en su F4) y la lectura lo trae. Con el interruptor temporal del puente es uno solo: prendido, el precio se
  cambia en F3 y baja a eleventa. Cambiar precio y mayoreo en la
  misma pantalla de recibir, como el F4 de eleventa, es la entrega R4, inmediata después de R2, y solo con el POS mandando
  en el catálogo: así la lectura nunca regresa un precio recién puesto.
- **`PORCENTAJE_GANANCIA`** se escribe porque F4 lo escribe. No se usa en el POS.
- **Los dos costos se separan y no se comparan.** El POS sigue con su costo promedio de su kardex y eleventa con el suyo;
  pueden diferir unos centavos (existencias de minutos distintos, redondeos de eleventa). Cada sistema usa el suyo: en el
  POS, la utilidad de las ventas, el margen bajo de la compra, lo que vale el inventario y los reportes usan el costo del
  POS; en eleventa, sus reportes usan `PCOSTO`. La lectura sigue trayendo `PCOSTO` como el último costo del proveedor
  «eleventa» (como hoy), que solo se usa donde ya se usaba. Nada compara los dos ni avisa si difieren: no es un error.

## La existencia del POS y la lectura

Igual que los conteos del celular. Al cerrar la compra, la existencia del POS sube ya, con su kardex de compra:

| Momento | Eleventa | POS | Qué hace la lectura |
|---|---|---|---|
| Al cerrar (había 5, llegan 12) | 5 | 17 | Nada todavía |
| La recepción sigue pendiente | 5 | 17 | La cuenta como «lo que esta caja movió y allá no está» (+12): 5 + 12 = 17, sin diferencia |
| Va en camino y no se sabe si entró | 5 o 17 | 17 | No ajusta ese producto esa vez («en camino») |
| Ya entró | 17 | 17 | Sin diferencia: ningún movimiento |
| Eleventa vendió 2 mientras tanto | 15 | 17 → 15 | Su ajuste de siempre (−2) |
| Quedó por revisar | 5 | 17 | **La sigue contando** como «sin llegar» (+12): la mercancía ya está en el anaquel. Deja de contarla solo cuando alguien decide (abajo) |

**Una recepción por revisar** (por revisar; distinto de los conteos, donde la existencia del POS regresa). Si el POS
bajara a lo de eleventa (17 → 5) con la mercancía ya acomodada, la caja vendería «sin existencia» o alguien la volvería a
capturar y se duplicaría. Por eso:

- **La existencia del POS se queda** con lo recibido mientras siga por revisar, y el kardex de la compra no se toca: la
  compra está cerrada y su movimiento de compra es el documento. Eleventa queda corto hasta que se resuelva.
- **Un aviso que no se va solo:** en Inventario (F4), arriba de las tarjetas, y en la bandeja: «La compra C-0042 de
  «Proveedor» no entró a eleventa: Lápiz HB, Cuaderno… (eleventa ya no tiene «Lápiz HB»)». Dice qué recepción, qué
  productos y por qué. Sigue ahí hasta resolverla, también tras reiniciar.
- **Tres salidas, cada una con una tecla:** **Reintentar** (vuelve a la bandeja con la misma marca; lo normal tras un
  choque o un producto que ya se arregló en eleventa); **«Ya la capturé en eleventa»** (deja de contarla: la existencia
  sigue a eleventa, que ya la tiene); y **«No va a eleventa»** (deja de contarla y el POS baja a lo de eleventa en la
  siguiente lectura; pide confirmar y lo anota en la bitácora). Las dos últimas, con el permiso «Recibir con factura:
  modificar lo que llegó» (`ModificarRecepcionConFactura`, Puede/No; por revisar): no hay uno exacto, y es el de
  inventario más cercano, porque decide qué pasa con lo que llegó. No el de capturar costos: no tiene que ver con el costo.
- **Un producto que eleventa borró** no se arregla reintentando: el aviso lo dice, y la salida es quitarlo de la
  recepción (ese renglón queda solo en el POS) y reintentar lo demás. Quitarlo queda en la bitácora (qué producto, de qué
  recepción, quién y por qué), con el mismo permiso.

- **El kardex del conteo** (`KardexDeEleventa`): hoy toma todo renglón con `RECIBO_INVENTARIO_ID` como algo que eleventa
  sumó. Los recibos que escribió el POS (por su `ID`) dejan de contar, como ya pasa con sus ajustes.
- **Eleventa restaurada:** la recepción que se perdió queda por revisar («Eleventa ya no tiene esta recepción…»), como los
  ajustes (`RestauracionDeEleventa`).

## En la bandeja

`TipoEnvioEleventa.Recepcion`, con el `CompraId` o el `Id` de la entrada de «Agregar inventario». Va con lo demás: el mismo
candado, el respaldo del día, los reintentos y la huella. Como los ajustes, **no espera detrás de las ventas ni las
detiene** (no lleva turno ni ticket). «Dejar por revisar» busca antes en eleventa por la marca; «Ya lo anoté en eleventa»
la deja capturada. En la base del POS: la columna del interruptor, la del envío, y una tabla con la marca y el `ID` de
eleventa de cada renglón (para la marca, el kardex del conteo y la restauración; abajo, «El servidor central»).

**No detiene el cierre del turno propio.** Hoy `TurnoPropioEnEleventa.SeCierraAsync` solo deja fuera de «lo que falta por
mandar» a `AjusteDeConteo`: una recepción pendiente haría esperar al corte Z para cerrar el turno del puente, aunque no
lleva turno. Se agrega `Recepcion` a esa excepción (mejor: una lista de los tipos sin turno, para no olvidar el
siguiente). Prueba: una recepción pendiente (sin red con eleventa) y el corte Z del último turno cierra el turno de
eleventa.

## El servidor central

Una columna nueva en una tabla que viaja sube sola (revisión de #269): en `LoQueSubeAlCentral` se clasifica la tabla
(`Viajan` o `NoViajan`) y de las que viajan solo se quitan columnas por seguridad o privacidad (`NoSuben`). `Compra`,
`CompraRenglon`, `EntradaInventario` y `ConfiguracionSucursal` viajan; `EnvioAEleventa` no. Por eso lo del puente **no va
en columnas de las compras**:

| Qué | Dónde | Sube |
|---|---|---|
| El interruptor `RecibirEnElPos` | `ConfiguracionesSucursal` | Sí, con su fila, como `MandarConteosAEleventa`: es configuración de la sucursal y el panel la enseña. **Con la terminación del puente** el interruptor temporal vive en la memoria del servicio; lo que sube es la bitácora de cada cambio de estado, y el panel lo saca de ahí. Desde el PR 3 la columna se queda en falso y ya no se lee; se quita con la entrega 6.2 del central |
| A qué compra o entrada pertenece el envío | `EnviosAEleventa` (columnas nuevas) | No: la tabla ya está en `NoViajan` |
| La marca y el `ID` de eleventa de cada renglón | **Una tabla propia** (`RecepcionesEnEleventa`: el envío, la variante, el producto de eleventa, la marca, el recibo), en `NoViajan` | No: es la cola del puente y el emparejado con el eleventa de esa sucursal, que no viaja (catálogo único, decisión 6) |

La prueba de #269 (toda entidad clasificada) obliga a ponerla en la lista en el mismo PR (R2). Si #269 cambia antes de
fusionarse, se sigue lo que diga su lista.

## Coordinación con el catálogo (A3 #275 y A4 #278)

No toco `CatalogoParaEleventa.cs`, `EnvioEleventa.Catalogo.cs`, `SincronizacionEleventa.cs` ni el interruptor del
catálogo hasta que se fusionen. Lo que esta propuesta necesita de ahí:

1. **`SincronizacionEleventa.cs`:** sumar las recepciones pendientes a «lo que esta caja movió» y a «en camino» (como
   `AjustesDeConteosAsync`). Es poco y va en mi segundo PR, después de #275 y #278.
2. **El esquema de prueba y la huella:** #275 ya agrega `INVENTARIO_RECIBOS`, su detalle y el contador. Mis PR salen de
   `main` después de que entre #275.
3. **Lo que se le pidió a A3 (confirmado por la revisión el 2026-11-30):** el envío de un producto escribe `PCOSTO` con el último costo
   del POS (`UltimosCostos`) y llena `PCOSTO_ANTERIOR`. Con eleventa en «Costo Promedio», eso pisa el promedio que dejó la
   recepción cada vez que el producto cambie por otra cosa (un nombre, un precio). Propongo que A3 escriba el costo solo
   en el alta y cuando se capture un costo a mano (`CostosCapturados`), no en cada envío del producto.

## Lo que falta observar (sábado o domingo, contra una copia o con el producto de prueba)

En la matriz, con `observar-eleventa`, unos 25 minutos y con un producto de prueba (el dueño, con el paso a paso de la sesión de revisión):

1. **F4 con existencia y otro costo,** después de cambiar el costo a mano en la ventana del producto: confirma el
   promedio y si parte de `PCOSTO` (lo más probable) o del último `COSTO_DESPUES` del kardex. Si no se cambia el costo a
   mano antes, los dos son iguales y no se distingue.
2. **F4 sin cambiar precio ni mayoreo:** si toca `PVENTA_ANTERIOR`, `PMAYOREO_ANTERIOR` o `CHECADO_EN` de todos modos.
3. **F4 de un producto con existencia negativa** (desde la revisión de #305 se recibe: lo que había más lo recibido, con el costo de la
   nota; esto lo confirma) (con el producto de prueba: vender sin existencia y luego recibir): si
   promedia o toma el costo capturado.
4. **F4 de dos productos seguidos:** confirmar que son dos recibos (la copia dice que sí).
5. **La primera recepción del puente** contra `PDVDATA-ENSAYO.FDB` con el eleventa de ensayo abierto: cómo la enseña su
   kardex y su reporte de movimientos, y si la otra caja ve la existencia y el costo nuevos sin reiniciar.
6. **Solo leer** (sin cambiarla) la opción del método de costo en la configuración de eleventa: cómo se llama y qué otras
   opciones ofrece, para saber qué texto guarda la otra.
7. **Los costos en cero,** con el producto de prueba: F4 con costo capturado 0; F4 de un producto con costo 0 y
   existencia; y F4 de un producto con precio 0. Qué queda en `PCOSTO`, `COSTO_DESPUES` y `PORCENTAJE_GANANCIA`.
8. **El redondeo de `COSTO_DESPUES`** (por revisar hasta verlo): R1 lo redondea a tres decimales desde el promedio sin
   redondear, no desde `PCOSTO` ya a cuatro (cambia solo cuando el cuarto decimal es 5, como 2.45945… → 2.459 o 2.460). Un F4
   cuyo promedio caiga así lo dice. También el de `PCOSTO` (cuatro decimales) y de dónde parte el promedio: si F4 usa el
   `PCOSTO` guardado o el `COSTO_DESPUES` del último movimiento.
9. **La ganancia con `PVENTA` o con `PFINAL`:** con un producto cuyo precio con impuesto sea distinto del precio sin
   impuesto, cuál de los dos usa F4 para `PORCENTAJE_GANANCIA` (R1 usa `PVENTA`).
10. **F4 de un producto que no usa inventario y de un kit** (`USA_INVENTARIO` y `ES_KIT`): si eleventa los deja recibir y
    qué escribe. Hasta verlo, R2 los rechaza (por revisar).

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
- Los casos raros del costo de su tabla: con existencia negativa se recibe con el costo de la nota (por revisar hasta observarlo); costo 0,
  `PCOSTO` 0 y `PVENTA` 0 como diga lo observado; sin costo capturado, `PCOSTO` no se toca.
- La marca después de un corte: el intento confirma pero la respuesta se pierde, y el reintento regresa los mismos `ID`
  sin escribir; con los `ID` ya guardados no se busca por la marca.

**Del servicio, de punta a punta** (`RecepcionMandadaAEleventaTests`): cerrar una compra a ciegas, recibir una factura y
agregar inventario con el interruptor prendido, y ver en eleventa cada recibo; la lectura siguiente no la deshace ni la
duplica (pendiente, en camino, ya entró, eleventa vende en medio); **por revisar conserva la existencia del POS** a lo
largo de varias lecturas, con el aviso, y cada salida (reintentar, «ya la capturé», «no va a eleventa») hace lo suyo; un
producto solo del POS entra solo aquí; el kardex del conteo no cuenta los recibos del POS; **una recepción pendiente no
detiene el cierre del turno propio** con el corte Z; el alta con «¿Cuántas hay?» deja en eleventa la existencia una sola
vez; el interruptor se lee de la sucursal de la instalación (con dos sucursales en la base, la otra no lo prende); el
interruptor apagado y el puente sin escribir no escriben nada, y apagado con algo en la bandeja, eso llega igual (desde el PR 2 de la
terminación del puente); los ajustes y las mermas
siguen cerrados; la tabla nueva está en `NoViajan`.

**La pantalla, solo con el teclado:** el interruptor en Configuración, y las tres formas de recibir en el piloto.

**Contra una copia de la base real,** en la PC de desarrollo, con el servicio completo: una factura de unos 30 productos,
`observar-eleventa` en ✓ y el tiempo de la transacción; y la misma factura con ventas de eleventa simuladas sobre sus
productos, para decidir si la transacción se parte por producto (arriba). Las dos suites con carga como el CI (`taskset -c 0-3`) y las de
Firebird en local.

## Las entregas, en orden

- **R1. El puente aprende a recibir. Hecha** (2026-11-30): `EnvioEleventa.Recepciones.cs`, `probar-envio-eleventa
  --recepcion` y sus pruebas. No necesitó #275 (sus pruebas completan el esquema de prueba si le falta algo). No abre nada en
  el POS. Pasa a R3: que `observar-eleventa` revise cada recibo contra lo que escribiría el POS, y probarla contra una copia.
- **R2. El POS recibe con eleventa activo. Hecha** (2026-12-02): el interruptor, el candado abierto para las tres formas, el
  tipo de envío, `RecepcionesParaEleventa`, la lectura, el kardex del conteo, la restauración, la pantalla de la bandeja y la
  documentación en `migracion-eleventa.md`, con lo que pidió la revisión de R1 (abajo). El «Falta recibir mercancía en el POS (paso R2)» de
  `CatalogoParaEleventa.FaltaParaEncender` se quitó en un PR aparte, después de la corrección del catálogo (N1–N3, #302), como
  pidió la revisión de #278. Pasan a R3: la compra a ciegas y la factura de punta a
  punta contra la copia, que las «Alta inicial» de #275 guarden su recibo para que cuenten en la huella, y lo que la revisión de
  #305 dejó para después (abajo).

### Lo que la revisión de #305 dejó para R3

- **El costo de «Agregar inventario»:** hoy va lo que vale entre cuántos son (a granel puede diferir del capturado al centavo), y
  quien no ve los costos manda el promedio del POS como si lo hubiera capturado, que mueve `PCOSTO` allá. Pide que el puente acepte
  «sin costo» (que use el de eleventa); toca el registro del renglón y el puente.
- **Fijar los renglones en el primer intento:** hoy se vuelven a armar en cada intento; si cambia quién manda en el catálogo después de
  intentarla, queda por revisar (ya no a medias), pero sin fijarlos.
- **El aviso arriba de las tarjetas de Inventario:** hoy sale en el «!» de la caja (los avisos), como lo demás; la propuesta decía arriba
  de las tarjetas. «¿Cuántas hay?» va a eleventa con el interruptor, aunque el POS no mande en el catálogo, si el producto es de
  eleventa (lo nuevo solo aquí se queda aquí). Con la terminación del puente, lo nuevo también va: se da de alta y su existencia
  sale como existencia inicial ([arriba](#con-la-terminación-del-puente-2026-12-04)).
- **Confirmar contra la copia** que `USA_INVENTARIO` y `ES_KIT` solo son «t»/«f».
- **R3. Ensayo** contra la copia en la PC de desarrollo, y la observación de arriba un sábado o domingo.
- **R4. Cambiar precio y mayoreo al recibir,** como el F4 de eleventa, en las tres formas de recibir. Va justo después de
  R2 y de A4 (#278), no a «Recomendaciones»: F4 pasa solo al POS y no debe hacer falta abrir eleventa para cambiar un
  precio al recibir. Funciona con el POS mandando en el catálogo (el precio nuevo es un cambio de catálogo y lo baja A3).

### Lo que pidió la revisión de R1 (#288) para R2

Hecho en R2, salvo lo marcado: las «Alta inicial» no guardan su recibo (es código del catálogo), así que todavía no cuentan en la
huella; el método de costo en `CAJA_ID` −1 se confirma en R3.

- **La huella vigila las recepciones:** `HuellaAsync` llena `Mayores["GEN_INVENTARIO_RECIBOS_ID"]` con el recibo más alto
  que conoce el POS (los suyos y las «Alta inicial» de #275, que usan el mismo contador), y `PerdidosAsync` sabe de
  recepciones: un recibo del POS que ya no está (como el caso `SigueAhi` de las ventas).
- **La marca es única:** hoy un recibo se reconoce por `RECIBIDO_EN` + producto + cantidad, sin caja ni usuario. Dos
  recepciones del POS en el mismo segundo (A = {X: 5, Y: 3} y B = {X: 5}) harían que B se tomara por A y se perdiera sin
  aviso. `RecepcionesParaEleventa` lleva un índice único sobre la marca, o la segunda se corre un segundo. Con prueba.
- **La hora local:** `RecibirAsync` revisa el `Kind` de `MarcaLocal` y la convierte con `HoraMexico.ALocal`. Con prueba.
- **Los errores que la bandeja distingue:** `ArgumentException` (cantidad ≤ 0, costo < 0, lista vacía) es un error del
  POS, no de eleventa; una `FbException` después de los cinco intentos se reintenta más tarde, no queda por revisar; y la
  violación del UNIQUE (`PRODUCTO_ID`) de `INVENTARIO_BALANCES` cuando dos transacciones crean el mismo renglón de
  existencia entra a los choques.
- **`USA_INVENTARIO` y `ES_KIT`:** se rechazan (por revisar) hasta observar qué hace F4 (punto 10).
- **`BuscarRecepcionAsync`** regresa (producto, recibo), no solo los recibos. El aviso de un producto que falta lleva su
  nombre si se conoce y no dice «se borró allá» de uno que nunca existió.
- **Los folios no se queman en cada reintento:** hoy el `GEN_ID` va dentro del ciclo y un reintento gasta folios. Primero
  todos los `UPDATE` y al final los recibos.
- **La herramienta** (`probar-envio-eleventa --recepcion`) atrapa también los demás errores y no regresa 0 si no escribió.
- **Pruebas que faltan:** `COSTO_DESPUES` y `PCOSTO` como quedan guardados (con sus decimales, no solo lo que regresa el
  puente); la marca con un producto juntado, repetida; dos recepciones en el mismo segundo; un reintento cuando cambió
  `PCOSTO`; la cancelación; una recepción de unos 30 productos; y la herramienta.
- **En R3:** confirmar contra la copia que `inventarios.metodo_costo` vive en `CAJA_ID` −1.

## Respuestas del dueño (2026-11-30)

Contestó las cuatro en el PR #280: «Las recomendaciones me parecen bien».

1. **Un solo interruptor por sucursal** para las tres formas de recibir (agregar inventario, a ciegas y con factura),
   apagado de fábrica, que lo prende el dueño y que advierte al prenderlo que lo recibido en el POS no se captura en
   eleventa. Empezar con el mayor proveedor es costumbre, no otro interruptor. **Reemplazado el 2026-12-04** por el
   interruptor temporal de la terminación del puente, que lo prende quien tiene el permiso de la pantalla
   ([arriba](#con-la-terminación-del-puente-2026-12-04)).
2. **Eleventa se queda en «Costo Promedio».** El puente escribe lo mismo que haría su F4 y no escribe con otro método.
3. **«El POS manda en el catálogo» se prende junto con recibir en el POS,** cuando #275 tenga sus correcciones. El precio
   al recibir llega en R4, justo después de R2 y de A4. Con la terminación del puente los dos son uno solo.
4. **La observación la hace el dueño en la tienda,** con el paso a paso que le dio la sesión de revisión (unos 25
   minutos). Hasta entonces, lo que depende de ella sigue por revisar: el redondeo de `COSTO_DESPUES`, la existencia
   negativa y los costos en cero.
