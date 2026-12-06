# Catálogo e inventario

## Catálogo

- **Producto y variantes:** un producto (modelo) agrupa variantes por color, tamaño o marca. Cada variante tiene su
  código, existencia y precio.
- **Departamentos** para agrupar y reportar.
- **Presentaciones:** pieza, paquete, caja, con su factor de conversión. El inventario se lleva en la unidad base.
  "Abrir paquete" es un movimiento que convierte un paquete en piezas sin perder el rastro.
- **Por metro y a granel:** se venden con fracciones (1.5 m, 0.250 kg). Lo que ya viene pesado se maneja como pieza.
- **Marca** como catálogo propio: distingue productos parecidos y sirve para buscar.
- **Caducidad:** opcional por producto (son pocos), con aviso de próximos a caducar. Sin control de lotes por ahora.
- **Campos fiscales** (clave SAT, unidad, impuestos) desde el inicio, aunque no se facture todavía.
- Tamaño estimado: 3,000 a 8,000 SKUs contando variantes (el dato real sale de eleventa). Diseño para más de 50,000.

## Códigos

- Los códigos de fábrica (EAN/UPC) se usan tal cual. Un producto puede tener varios.
- **Códigos internos** para lo que no trae: Code 128 corto, impreso en hojas adhesivas carta en la WF-6590.
- **Hoja de códigos** enmicada en el mostrador para lo diminuto (gomas, clips sueltos).
- QR donde aporta: pedidos y etiquetas de charola. **El ticket va sin QR por ahora,** como el de eleventa (dueño,
  2026-10-16): para devolver se escribe el folio impreso ([plan](plan.md#decisiones-vigentes), fila «Ticket»).

## Kardex

| Movimiento | Origen |
|---|---|
| Venta / devolución | Caja |
| Compra | Recepción de mercancía |
| Ajuste | Con motivo obligatorio y, según configuración, autorización |
| Merma | Producto dañado, impresión no vendida, pedido no recogido |
| Traspaso (salida / entrada) | Entre sucursales: por ahora, [con un archivo](traspasos.md) |
| Consumo de servicio | Receta de un servicio (micas, espirales, hojas…) |
| Apertura de paquete | Paquete → piezas |
| Conteo | Diferencia encontrada al contar |

- La existencia es la suma de movimientos. El **costo promedio** se actualiza con cada compra.
- **Nunca se bloquea una venta por falta de existencia:** se vende y se genera una alerta para revisar. Si el
  sistema dice que queda una y las dos cajas la escanean a la vez, el producto existe y la base es la que está mal; las
  dos ventas pasan y la diferencia sale en el conteo. Tampoco hay opción para bloquearla.
- **Apartados y pedidos:** la mercancía separada se descuenta del disponible, no de la existencia.
- **Se consulta** en Inventario (2026-10-17, como en eleventa): los movimientos de toda la tienda por días, tipo,
  producto, departamento y quién (el movimiento no guarda quién: lo dice su documento, la venta, la compra, el ajuste o
  el conteo), y lo que vale el inventario, la suma de los costos del kardex de lo que tiene existencia, por
  departamento.

## Compras

- Orden de compra (opcional) → **recepción ciega**: quien recibe cuenta lo que llegó sin ver lo pedido, y las
  diferencias se marcan.
- Proveedores con su último costo por producto.
- Hoy las compras llegan a la matriz. Con varias sucursales
  ([pospuesto](servidor-remoto.md#cómo-se-cumple-cada-respuesta)), dónde llega la mercancía y cómo se reparte está por
  definir, y el POS debe resistir cualquier forma: cualquier sucursal compra y recibe; la orden lleva el destino de cada
  línea, así que un proveedor puede entregar directo en cada sucursal; una compra repartida queda «de paso» en quien la
  recibe y sale como traspaso al mismo costo; el traspaso tiene estados (borrador → enviado → recibido a ciegas →
  cerrado) y un QR; un almacén futuro es una sucursal sin cajas.
- **Sugerido de compra:** mínimos y máximos calculados con el historial de ventas (incluido el de eleventa) y la
  temporada (regreso a clases).
- **Mínimo y máximo propios** (2026-10-17, como en eleventa): cada variante puede llevar los suyos en su ficha. Con su
  mínimo o menos sale en «Bajos en inventario» (Productos; antes «Poca existencia») y en «Bajos en inventario» (Inventario), con cuánto pedir para
  llegar a su máximo, contando lo que ya viene en órdenes; sin mínimo propio cuenta 3 o menos, y sin máximo, lo que pide
  el sugerido, pero al menos lo que falta para llegar a su mínimo. Los de eleventa (la tienda los usa, iguales al
  máximo) llegan con la importación. ~~En el piloto, con la lectura, que los pone cada vez: ahí no se cambian en el POS
  (2026-10-24).~~ **Desde el 2026-11-07 (dueño) la base del POS manda** en el mínimo y el máximo, también en el piloto: se
  cambian en F3 y con «Productos en Excel», y la lectura ya no los pisa; solo un producto nuevo de eleventa llega con los
  suyos, una vez (`TrastiendaEnElPiloto.cs`; [plan](plan.md#2026-11-07-en-el-piloto-la-base-de-aquí-manda-en-los-mínimos-los-departamentos-y-la-unidad)).
- **Administrar mínimos** (dueño, 2026-11-16: «el POS sugiere qué comprar según cómo se ha ido comprando y vendiendo»;
  decidido, por revisar): un interruptor en Configuración › Inventario, apagado por omisión, para quien tiene «Pedir
  compra»; cambiarlo queda en la bitácora. Apagado, todo como arriba. Prendido:
  - El sugerido cubre, por producto, **cada cuánto se surte**: la mediana de los días entre sus entradas del último año
    (compras cerradas y «Agregar inventario»; varias el mismo día son una), con al menos 3 entradas y acotada a 7–60
    días; con menos, la cobertura general. Mínimo = venta diaria × colchón; máximo = venta diaria × (cada cuánto se
    surte + colchón); el mínimo y el máximo propios mandan como siempre. La pantalla del sugerido dice «Se surte cada»
    (N días, o «—»).
  - «Bajos en inventario» (y su cuenta en la tarjeta) usa ese mínimo calculado para lo que no tiene mínimo propio y se
    vende; lo que no se vende sigue con 3 o menos. «Bajos en inventario» de Productos no cambia.

## Recibir con la factura

Desde el 2026-11-27 (dueño): Inventario › Recibir con factura. Se carga el XML de la factura del proveedor (el CFDI), que dice lo
que debe llegar; se empareja lo que el POS no reconoce (una vez: la siguiente factura de ese proveedor ya llega emparejada), se
escribe lo que llegó y se recibe: entra con el costo de la factura (con descuento e IVA), como al cerrar una compra. Recibirla
distinta de lo que dice es de quien tiene «Recibir con factura: modificar lo que llegó»; quien no, la deja marcada para revisión,
como en los traspasos. En el piloto con eleventa es solo el documento. Cómo se usa y lo decidido (por revisar):
[recibir con factura](recibir-con-factura.md).

## Traspasos (provisional)

Mientras no exista el servidor entre sucursales (dueño, 2026-11-26): Inventario › Traspasos. La sucursal que lo tramita arma
la lista (escaneando o buscando) y la exporta a un archivo, y ahí sale su mercancía; la que recibe lo importa, escribe lo que
llegó y lo recibe, y ahí entra. Recibirlo distinto de lo que dice el archivo es de quien tiene «Traspasos: modificar lo que
llegó»; quien no, lo deja marcado para revisión. En el piloto con eleventa es solo el documento. Cómo se usa, lo decidido
(por revisar) y qué se quita al llegar el servidor: [traspasos](traspasos.md).

## Conteos

- **Cíclicos ciegos diarios:** el sistema elige de 10 a 20 productos al día, priorizando los de más valor y rotación.
  El empleado cuenta sin ver la existencia y las diferencias generan alerta.
- **Conteo completo** (anual, o de un departamento cuando haga falta): por departamento, con varias personas contando desde
  el celular. Ya no «al arrancar»: sin día D (dueño, 2026-11-28), las existencias no se reemplazan de un jalón al dejar
  eleventa; se cuentan por partes ([catálogo único](propuestas/central-catalogo-unico.md#5-las-existencias-no-necesitan-día-d)).

## Precios

- Precio base y **precio por sucursal**: el modelo ya lo permite; la pantalla queda pospuesta con la multisucursal (la
  propuesta: un interruptor por producto, «igual en todas» o «distinto»,
  [central](servidor-remoto.md#cómo-se-cumple-cada-respuesta)).
- **Mayoreo:** por escalas de cantidad y por cliente registrado.
- **Promociones:** 3×2, porcentaje por producto o departamento, con vigencia por fechas y sucursal.
- **Kits:** precio propio; descuentan del inventario cada producto que los forma. **Pospuestos** (2026-10-22, decidido,
  por revisar): la tienda no los usa en eleventa; el tipo existe, sin uso ([plan](plan.md#pendientes), fase 3).
- Redondeo configurable.

## Listas escolares

- **Básico (fase 4):** una lista es un [pedido](pedidos.md) con productos.
- **Avanzado (fase 9):**
  - plantillas por escuela y grado
  - sustitutos (otra marca o variante)
  - existencia reservada
  - armado por cualquier empleado
  - foto de la lista convertida en pedido
