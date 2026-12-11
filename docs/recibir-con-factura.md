# Recibir mercancía con la factura (XML del CFDI)

Pedido del dueño (2026-11-27): un modo de recibir mercancía a partir de la factura electrónica del proveedor, reutilizando la
vista de traspasos si se puede y, si no, una propia con las mismas características (el permiso y la funcionalidad). Está en
**Inventario (F4) › Recibir con factura**, junto a «Recibir mercancía».

## Cómo se usa

1. «Cargar el XML de la factura…» (al abrir la tarjeta el cursor ya está ahí: Enter) y se elige el `.xml` que mandó el
   proveedor (el PDF no sirve: no trae el folio fiscal ni las claves). Sale la lista: lo que dice la factura junto al producto
   de aquí. **Todavía no entra nada.**
2. Lo que el POS reconoció ya viene emparejado. Lo demás dice «sin emparejar»: el cursor está en su «Emparejar»; Enter, y se
   escanea el producto (o F10 para buscarlo por nombre). Si la factura cobra cajas, se escanea el código de la caja: así cada
   unidad de la factura es una caja de 12. Al elegirlo, el cursor pasa al siguiente sin emparejar. Si se parece a un producto de
   aquí, sale «¿Es «…»?» para emparejarlo de una vez.
   **Si no está en el catálogo** (2026-11-28, el dueño): «Nuevo producto» o «Variante de…» (se escanea o se busca el producto
   del que es otro color, otro tamaño…). Se abre ahí mismo la ficha de Productos, la de siempre, precargada con lo de la factura:
   el nombre (con mayúscula solo al inicio), el código si es de barras y lo que cuesta cada pieza (para quien ve los costos); sin
   «¿Cuántas hay?», porque lo que llegó entra al recibir la factura. Al guardarla (Ctrl+Enter) se vuelve a la factura **como se
   dejó** (lo escrito, lo emparejado, el cursor en el siguiente sin emparejar) y ese renglón queda emparejado con lo que se dio de
   alta. «Volver a la factura» (o Esc, si no se escribió nada) regresa sin dar de alta nada; con algo escrito, Esc lo dice y se
   queda. Es de quien tiene «Productos, precios y etiquetas».
3. Se escribe lo que **llegó** de cada renglón (ya viene lo que dice la factura; si no llegó, 0), con una nota si hace falta.
   Enter pasa al siguiente renglón. Lo que llegó y no venía se escanea o se busca, y entra como renglón «no venía». Lo que se
   escribe se guarda solo.
4. Para terminar:
   - Si llegó lo que dice la factura, «Recibir»: pregunta, y **entra la mercancía** con el costo de la factura.
   - Si algo cambió, quien tiene «Recibir con factura: modificar lo que llegó» la recibe así («Recibir con 3 cambios»). Quien no
     lo tiene la deja «marcada para revisión», y la abre y la recibe quien sí.
   - «Descartar la factura» la quita sin recibirla (se puede cargar otra vez).

La próxima factura de ese proveedor llega con lo emparejado aquí ya emparejado.

## ¿Por qué no es la misma pantalla que los traspasos?

Se reutilizó **la forma** (el mismo flujo, los mismos renglones «Dice / Llegó / Nota», «no venía», marcar para revisión, la pareja
de permisos «Puede/No», los mismos estilos), pero no el componente ni sus datos:

- Los traspasos por archivo son **provisionales**: su pantalla, su registro y su archivo se borran cuando llegue el servidor
  ([qué se quita](traspasos.md#para-quitarlo-o-cambiarlo-cuando-exista-el-servidor)). Recibir con factura se queda.
- Un traspaso no lleva costos ni proveedor; una factura sí: el costo, el último costo con el proveedor, el margen mínimo y lo que
  se reclama. Eso ya lo hacían las **compras** desde octubre (leer el CFDI, emparejar por la clave del proveedor y aprenderla,
  la misma factura no dos veces, cerrar al kardex): por dentro, una factura recibida es una compra (`Compra.ConFactura`) y se
  cierra con el mismo código que «Compras y notas».

## Qué entiende de la factura

Se probó con la factura de ejemplo del dueño (un mayorista de papelería, CFDI 4.0 con adenda del proveedor) y, en
las pruebas, con una ficticia de la misma forma (los datos reales no se copian al repositorio).

| De la factura | Qué hace el POS |
|---|---|
| Emisor (RFC y nombre) | El proveedor: por su RFC; si no está, uno sin RFC con el mismo nombre (se le guarda el RFC), y si tampoco, **se da de alta** con la razón social de la factura (se avisa; el teléfono y las notas, en Proveedores) |
| Serie y folio, folio fiscal (UUID del timbre) | El número de la factura y la llave para no cargarla ni recibirla dos veces |
| Cada concepto: `NoIdentificacion` | La clave del proveedor: con ella se empareja (la que ya se emparejó, el código de barras si lo es, o la guardada en el producto de ese proveedor) |
| `Cantidad`, `Unidad` | Lo que dice que llegó, en su unidad; «Pieza» que en realidad es una caja («CJA/12», «C/50», «/6») se empareja con la presentación de la caja |
| `Importe`, `Descuento`, traslados (IVA, IEPS) | El costo del renglón: importe − descuento + impuestos trasladados, como lo que se paga (igual que el costo de eleventa) |
| `ClaveUnidad` E48/ACT o `ClaveProdServ` de servicios (70 a 95) | **Servicio, no mercancía** (en la de ejemplo, un cargo con unidad «Unidad de servicio»): no se toma, y se avisa con lo que cobra. Salvo un cargo que se reparte ([abajo](#un-cargo-que-se-reparte-en-el-costo-2026-12-03)) |
| `Moneda` y `TipoCambio` | En dólares se pasa a pesos (ya estaba) |
| `TipoDeComprobante` E | Nota de crédito: no se toma (ya estaba) |
| Total contra la suma de los conceptos | Si no cuadra (retenciones, un descuento general), se avisa: «revisa los costos» |
| Lo que no usa | La clave del SAT de cada producto, el valor unitario (sale del importe), forma y método de pago, el receptor, la adenda del proveedor (con letra, almacén, correos). El XML se guarda tal cual con la compra |

Nada de la factura de ejemplo truena: la lee completa (todos los conceptos de mercancía y el servicio), con el BOM del principio y la
adenda, y la suma cuadra con el total.

## Lo que se decidió (2026-11-27; lo marcado «por revisar» se decidió sin el dueño)

| Pregunta | Qué quedó | Estado |
|---|---|---|
| ¿La vista de traspasos o una propia? | Una propia con la misma forma (arriba el porqué) | Por revisar |
| Dónde va | Inventario › «Recibir con factura», una tarjeta después de «Recibir mercancía», con la lista de las últimas 60 y su estado; las ya recibidas también salen en «Compras y notas» | Por revisar |
| El permiso | Dos nuevos, en «Usuarios y permisos» › Inventario, los dos «Puede» o «No», como los de traspasos. **«Recibir con la factura (XML)»**: cargar, escribir lo que llegó, emparejar, marcar para revisión, descartar y recibirla como dice. **«Recibir con factura: modificar lo que llegó»**: recibirla distinta. Al llegar, el primero lo tiene quien tiene «Agregar inventario» y el segundo quien tiene «Compras: la nota y los costos» (en «Puede»). «Recibir mercancía a ciegas» no se usó: es a ciegas (la factura aquí es la lista) y tiene «Con autorización» | Por revisar: a quién le llegan |
| Qué cuenta como cambio | Otra cantidad, algo que no venía, otro producto que el que reconoció el POS, y **emparejar a mano** (como en los traspasos: un emparejamiento equivocado mete el producto equivocado, y se recuerda para la siguiente factura) | Por revisar |
| Sin emparejar | Si llegó algo, no se recibe hasta emparejarlo; con 0 en lo que llegó, sí (no entra nada de ese renglón) | Hecho |
| Productos nuevos | **Desde aquí** (2026-11-28, el dueño): «Nuevo producto» o «Variante de…» abren la ficha de Productos sin dejar la factura, y al guardar se vuelve a ella con el renglón emparejado. Lo emparejado así cuenta como cambio (pide «modificar lo que llegó»), como cualquier emparejamiento a mano. Se empareja con la pieza: si la factura cobra cajas, se da de alta la caja en la ficha y se empareja con «Cambiar» escaneando su código | Hecho; con cajas: por revisar |
| Esc | Cierra lo de adentro sin dejar la tarea: la ficha (si no hay nada sin guardar), emparejar, la pregunta de recibir, la factura abierta (a la lista) | Hecho |
| Cuándo entra y a qué costo | **Al recibirla.** Lo que llegó, con el costo de la factura (con descuento e IVA); lo que faltó no entra ni se paga (queda en la bitácora y en el aviso de Telegram para reclamarlo); lo que no venía entra a su último costo | Hecho |
| El flete y otros servicios | No se toman ni se reparten en el costo de los productos; se avisan con lo que cobran. Un cargo configurado sí se reparte (2026-12-03, [abajo](#un-cargo-que-se-reparte-en-el-costo-2026-12-03)) | Por revisar |
| El precio de venta | No cambia solo: si con el costo nuevo queda debajo del margen mínimo, el aviso de Telegram sugiere el precio, como en las compras | Hecho |
| Quién ve los costos | Los importes y el total de la factura, solo quien tiene «Compras: la nota y los costos». Quien solo recibe ve qué y cuánto | Por revisar |
| Que no se aplique dos veces | Por el folio fiscal: la misma factura otra vez abre la que ya estaba (y lo dice); al recibirla se revisa otra vez que no haya entrado en otra compra. Una que ya se cargó en una compra a ciegas no se carga aquí | Hecho |
| **En el piloto con eleventa** | ~~Como los traspasos: **es solo el documento**.~~ Desde el 2026-12-02 (R2, #305), con «Recibir mercancía en el POS» prendido (desde el PR 3 del puente, el «Interruptor con eleventa») y el puente escribiendo, **mueve existencias aquí y manda la recepción a eleventa** como su F4 ([recibir mercancía con eleventa](propuestas/recibir-mercancia-con-eleventa.md)). Con el interruptor apagado, es solo el documento: se carga, se empareja y se recibe igual, quedan el último costo con el proveedor y lo emparejado, no mueve existencias (la lectura de eleventa las regresaría) y la pantalla lo dice. **Desde el PR 3 del puente** ([abajo](#con-la-terminación-del-puente-por-hacer)), apagado pregunta al «Recibir»: nunca queda solo el documento sin que alguien lo elija | Hecho hasta R2 y el interruptor (PR 3); la casilla y la conversión, por hacer (PR 5) |
| Sin la caja principal | No se hace, como «Agregar inventario» | Hecho |

Límites: hasta 500 renglones por factura y hasta 10 MB de XML.

## Con la terminación del puente (por hacer)

El dueño aprobó el 2026-12-04 [terminar el puente con eleventa](propuestas/puente-terminacion.md): un solo interruptor temporal,
el «Interruptor con eleventa», en lugar de «El POS manda en el catálogo» y «Recibir mercancía en el POS». Para esta pantalla
cambia esto; entra en los PR 3 y 5 del puente. **Con el PR 3 ya están** las dos primeras filas (apagado, y si se apaga a media
captura), y con el PR 2 la de «Nuevo producto» y «Variante de…». Lo demás (la casilla, la conversión y el «Nombre en eleventa»)
sigue por hacer, en el PR 5:

| Qué | Cómo |
|---|---|
| Con el interruptor apagado (respuesta del dueño: «Preguntar al recibir») | Se carga el XML, se escribe «Llegó», se empareja y se guarda; nada va a eleventa ni mueve existencias, y esos guardados no cuentan para el reloj del interruptor. Al oprimir «Recibir» pregunta, con dos opciones a la vista: **«Prenderlo y recibir aquí»** (Enter: lee eleventa, lo prende y recibe, aquí y allá) o **«Solo el documento: la mercancía se captura en eleventa con su F4»** (Alt+D, nunca Enter). Esc cancela. Esta pregunta reemplaza la confirmación de «Recibir»; con el interruptor prendido sigue la de siempre |
| Si se apaga a media captura | Lo dice al «Recibir» y ofrece prenderlo otra vez (Enter) o salir sin recibir (Esc). Lo capturado no se pierde |
| «Nuevo producto» y «Variante de…» | Como hoy: al guardar su ficha el producto ya existe, y su alta en eleventa va en camino aunque el interruptor esté apagado. Al «Recibir», ese producto ya está en los dos lados o va en camino |
| La casilla «Producto propio en eleventa» (Espacio) | Para que un paquete lleve su existencia aparte en eleventa. Con «Nuevo producto» o «Variante de…», la ficha precarga el paquete como su propia variante, en lugar de la pieza con su caja. Con un renglón emparejado con la caja de una pieza que ya existe, la caja se convierte al «Recibir»: la caja vieja se oculta con su historia, la variante nueva se lleva sus códigos, su liga con el proveedor y su precio (si no tenía, se pide en el renglón), y el POS pregunta «¿Cuántas cajas cerradas hay?» (respuesta del dueño: «Preguntar cuántas hay»). Con «Solo el documento» la caja no se convierte |
| Antes de ofrecer la casilla | Si eleventa ya tiene ese código, ofrece «Emparejar con …» en vez de dar de alta otro. Ahí no se pregunta por las cajas: vale la existencia de eleventa |
| «Nombre en eleventa» | En la ficha que se abre dentro de la factura, como en Productos. En la caja convertida, que no tiene ficha, es un campo en el renglón de abajo: se corrige hasta el «Recibir» |
| «Solo emparejar» (grupo 3C) | No ofrece la casilla |

## Un cargo que se reparte en el costo (2026-12-03)

Un proveedor agrega a sus facturas un cargo que es parte del costo de la mercancía. El dueño (2026-12-03): se reparte por igual entre
los productos, y en las promociones no se cobra; (2026-12-04) su nombre y su porcentaje van solo en la configuración de la tienda, nunca
en el repositorio, y el porcentaje puede cambiar en cualquier momento sin que nada falle. Hasta aquí se tomaba como un servicio más:
no entraba al costo, que quedaba abajo de lo que se paga.

**Cómo viene en el XML** (visto en una factura real de ese proveedor; sus datos no se copian aquí): es un **concepto aparte**, no un
cargo del comprobante ni algo metido en los precios. Trae cantidad 1, clave de unidad E48 («Unidad de servicio»), una clave de
producto del SAT de servicios, su descripción con el nombre del cargo, y su propio IVA trasladado (16 %). Su importe es un porcentaje
del subtotal de los demás conceptos. La adenda del proveedor no lo menciona.

**Qué hace el POS** (se reconoce en cada factura, en lugar de sumar siempre un porcentaje: en las promociones sumarlo inflaría el
costo). Los ejemplos usan un nombre y un porcentaje inventados:

| Qué | Cómo |
|---|---|
| Cómo se reconoce | Por la descripción completa del concepto (sin importar mayúsculas, acentos ni espacios), configurada en la PC que recibe: `servicio.json` (`C:\ProgramData\PapeleriaPos`), sección `Recibir:CargosQueSeReparten`, con el porcentaje de siempre. No va en el código ni en el repositorio: es de un proveedor. Ejemplo: `"Recibir": { "CargosQueSeReparten": [ { "Concepto": "NOMBRE DEL CARGO", "Porcentaje": 1.5 } ] }`; la plantilla (`instalacion/plantilla-servicio.json`) lo trae comentado |
| Cuánto se reparte | **Lo que cobra la factura** por el cargo, con la misma regla que el costo de los productos: importe − descuento + IVA. El porcentaje configurado no cambia lo que se reparte: solo sirve para avisar |
| Entre qué | Los renglones de mercancía, en proporción a lo que cobra cada uno **sin impuestos** (importe − descuento), que es sobre lo que el proveedor calcula el cargo. A cada producto con IVA le sube el mismo porcentaje; a uno sin IVA, ese porcentaje más el IVA de su parte del cargo (el cargo sí lo paga). Los demás servicios (el flete) siguen sin tomarse |
| El redondeo | Cada parte se redondea hacia abajo y lo que sobra (menos de un centavo por renglón) va al renglón que más cobra: la suma de lo repartido es lo que cobra el cargo, sin perder ni duplicar un centavo |
| Sin el cargo (promoción) | No se suma nada. Si viene en cero (con su descuento), tampoco, y la línea lo dice |
| En la pantalla | Una línea arriba de los renglones: ««NOMBRE DEL CARGO»: se repartieron $X entre N productos (1.5 % de su costo); ya está en el importe de cada renglón». Quien no ve los costos la ve sin el importe. Si el porcentaje, a una décima, no es el de siempre, un aviso que no detiene la recepción. El cargo no es un renglón: no se empareja con un producto ni entra al inventario |
| Si el porcentaje cambia | Nada falla, porque se reparte lo que cobra la factura. Si el proveedor lo cambia, el costo sale bien desde la primera factura con el nuevo, y solo aparece el aviso hasta que se corrija `servicio.json`. Lo ya cargado o recibido no se recalcula: cada factura guarda lo que se repartió y el porcentaje de siempre que había al cargarla. La siguiente factura que se carga usa el porcentaje que haya en ese momento. `servicio.json` se lee al arrancar el servicio: el porcentaje nuevo entra al reiniciarlo |
| Dónde más | Al cargar el XML en «Compras y notas», lo mismo (es el mismo código); la línea sale con los avisos del documento. La bitácora de la carga lo dice |
| Otros proveedores | Sin cambios: su flete y sus servicios se siguen avisando y no se toman |

Lo repartido se guarda con los avisos del documento de la compra (en un renglón propio), para no cambiar la base mientras la
corrección de la auditoría 2 tiene migraciones en curso. Una factura que se cargó antes de configurar el cargo se queda como se
cargó: para repartirlo, se descarta y se vuelve a cargar.

**Decidido sin el dueño, por revisar:**

| Pregunta | Qué quedó |
|---|---|
| ¿Sumar siempre el porcentaje o reconocer el cargo en la factura? | Reconocerlo: viene como concepto aparte, y en las promociones no viene |
| ¿Dónde se configura? | En `servicio.json` de la PC que recibe, no en la pantalla: guardarlo en la base pide una migración y cambiar lo que sube al central. Cuando haya lugar para una migración, puede pasar a Inventario › Proveedores |
| ¿Cambiar el porcentaje sin reiniciar el servicio? | No por ahora: `ConfiguracionDeLaPc` lee `servicio.json` al arrancar, para toda la configuración del servicio, y recargarlo solo para esto sería otra regla. Mientras no se reinicia, el costo ya sale bien: solo se ve el aviso |
| ¿Por proveedor o por concepto? | Solo el concepto (el ajuste mínimo): ningún otro proveedor trae un concepto con ese nombre. Si llegara a pasar, se le agrega el RFC |
| ¿Sobre qué se reparte? | Sobre lo que cobra cada renglón sin impuestos; el redondeo, al que más cobra. Así se cumple el «por igual» del dueño: a cada producto le sube el mismo porcentaje, no la misma cantidad de pesos |
| ¿Dos cargos configurados distintos en una factura? | No se espera: hoy hay uno. Si pasa, se reparten juntos; la línea los nombra a los dos y lo de siempre es la suma de sus porcentajes |
| ¿Qué tan lejos del porcentaje de siempre avisa? | Cuando, a una décima, no es el mismo |
| ¿Una promoción lo dice? | No: sin el cargo no sale la línea. Decir «esta factura no trae el cargo» pediría saber de qué proveedor es (el RFC) |
| ¿También en «Compras y notas»? | Sí: el mismo XML da el mismo costo por las dos entradas |

## Lo que no se pudo comprobar

- **La ventana de la caja de Windows.** Se probó con las pruebas automáticas, sin navegador, manejando la pantalla como con el
  teclado (el cursor en cada paso). «Abrir» de Windows con un `.xml` no se ha visto en una PC con Windows.
- **Con el lector de verdad:** el escaneo se probó tecleando el código y Enter.
- **Con el catálogo de la tienda:** cuántos conceptos de una factura real llegan emparejados la primera vez (las claves del
  mayorista son suyas, de 8 cifras: casi todo se empareja a mano la primera vez) y si el «¿Es…?» acierta.
