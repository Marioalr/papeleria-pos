# Cambiar el precio de una impresión

> **Propuesta del 2026-11-29, para revisar con el dueño. No está hecha:** se implementa cuando la apruebe.
>
> Qué se pidió: revisar cómo Control Print dejaba cambiar el precio de una impresión y proponer algo parecido para el POS, con los
> permisos de ahora (o puede o no puede; nada de autorizaciones nuevas).

## En corto

- **Dónde:** en F2, sobre la tarjeta (o sobre las elegidas). **Ctrl+E**, la misma tecla que cambia el precio de un renglón en la venta.
  Abre un cuadro chico: «¿En cuánto queda?», con el precio de ahora ya escrito. Enter guarda, Esc regresa.
- **Con qué permiso:** el que ya existe, **«Cambiar un precio en la venta»**. Para las impresiones vale como **Puede/No**: quien no
  puede ve «que entre quien puede (Ctrl+U)». No hay permiso ni autorización nuevos.
- **Lo que queda:** en la impresión, el precio de antes, quién lo cambió y cuándo. En la bitácora, un renglón como el de Ctrl+E. El
  motivo es opcional, como en el descuento de quien tiene el permiso.
- **Se ve:** en la tarjeta de F2, «Precio cambiado: $8 (era $11) · Ana». En el ticket no cambia nada: la línea «Impresiones» suma el
  precio nuevo.
- **eleventa, el corte y la medición de servicios:** no cambian. eleventa recibe IMP con la cantidad del monto nuevo, el corte suma lo
  cobrado y el Excel de impresiones dice cuáles llevan precio cambiado.

## Cómo lo hacía Control Print (1.12.0)

Leído en el código de `Marioalr/control-print` v1.12.0 (`JobActions`, `JobPermissions`, `JobRecord`, `QueueView.xaml`). En la tabla
`jobs`, `price` es el precio calculado, y `price_override` el que se puso, con su tipo (`price_kind`), quién lo puso (`price_set_by`),
cuándo (`price_set_utc`) y, en el especial, el nombre del cliente (`special_name`).

| | Precio a mano | Precio especial |
|---|---|---|
| **Quién** | Solo el administrador | Administrador y empleado. El invitado, si Ajustes se lo deja |
| **Cuándo** | Cualquier trabajo que se cobra (por cobrar o ya cobrado) | Empleado: solo mientras está por cobrar y sin precio a mano. Administrador: siempre, salvo las no vendidas |
| **Dónde** | El detalle de la cola, a la derecha: «Precio manual (opcional)». Se guarda al salir del campo; vacío vuelve al calculado | El botón «Aplicar precio especial» del detalle (**Ctrl+E**), y luego «Aplicar» o «Cancelar» |
| **Qué precio** | El que se escriba (cualquiera, más alto o más bajo, sin negativos) | Una regla: el margen especial (50 %) sobre el costo, con o sin el cobro mínimo, y nunca más que el calculado. No se escribe el precio |
| **Motivo** | No | El nombre del cliente, obligatorio (hasta 25 letras) |
| **Queda** | Quién y cuándo | Quién, cuándo y el cliente |
| **Se ve** | Grande el precio nuevo. Abajo, «Precio manual · Ana · calculado $20» | Igual, «Precio especial para Escuela Juárez · Ana · calculado $20». En la cola, el chip «Especial» y el filtro «Especiales» |
| **Recalcular** | Se respeta | Se vuelve a calcular con la regla de ese momento |

- **Los otros precios puestos** usan los mismos campos, cada uno con su tipo: «solo lo que salió» (atasco), «cotizado» y «copias en
  la impresora». Un trabajo tiene uno solo a la vez.
- **El lote:** la cola junta en un lote lo que se mandó casi al mismo tiempo. El encabezado suma el precio puesto de cada trabajo, y
  «cobrar el lote» los marca cobrados. **No hay cambio de precio por lote:** se cambia uno por uno.
- **Al cobrar** cuenta el precio puesto si hay, y si no, el calculado (`COALESCE(price_override, price)`). Lo mismo pasa en el resumen
  del día y en los reportes, que tienen una tabla «por tipo de precio».
- **El teclado:** Ctrl+E abre el especial. El precio a mano no tiene atajo, solo Tab hasta el campo.

### Cuánto se usó en la tienda

Con la recopilación del 2026-11-20 (`recopilar-control-print`: 3,475 trabajos del 26 de septiembre al 20 de noviembre; los datos no
salen de la PC):

| Cómo | Veces en 8 semanas | Contra el calculado |
|---|---:|---|
| Precio especial | 2 | uno igual y otro más barato |
| Precio a mano | 1 | más barato, en un trabajo de 12 caras |
| Todos los demás | 3,472 | el calculado |

Pero esto no dice cuánto se cambia el precio. **En Control Print casi no se cobraba** (el 99.5 % seguía «por cobrar»). Se veía el
precio ahí y se cobraba en eleventa con IMP, escribiendo la cantidad a mano. En eleventa se cobró un 23 % más que lo que calculó Control
Print (26 de septiembre a 23 de octubre). Parte es lo que no pasó por Control Print, y parte, según el dueño (2026-11-20), los servicios
que llevan un costo extra y el ajuste a mano del precio final. **Ese ajuste en eleventa es el que va a necesitar el POS**: desde la
segunda fase del piloto las impresiones se cobran en el ticket del POS, y ahí la línea «Impresiones» no se puede cambiar.

## Lo que hay hoy en el POS

- **La impresión llega al ticket desde F2.** ↑ ↓ pasan de una tarjeta a otra, Espacio elige y Enter agrega. Todas las elegidas entran
  en una sola línea, «Impresiones», y las copias del panel en «Copias» (`Venta.FijarImpresiones`). La línea suma el `PrecioCentavos` de
  cada trabajo, **sin redondear**. Al cobrar, el servicio marca las impresiones cobradas en la misma transacción
  (`ImpresionesEnLaVenta`).
- **El precio vive en la impresión, no en la línea.** El celular (`GET …/impresiones`, cotizar, cobrar y mandar) lee el mismo precio que
  F2. Si cambia, cobrar contesta 409 y el ticket se vuelve a armar. Por eso el cambio va en la impresión, no en la línea: así lo ven igual
  la caja, el celular, el ticket en espera y la otra caja.
- **La impresión ya tiene precios puestos**, pero cada uno por su lado:
  - «Solo lo que salió» (`CobrarSoloLoQueSalio`) guarda el precio completo en `PrecioCompletoCentavos`.
  - «Lo cotizado» guarda el impreso en `PrecioImpresoCentavos`.
  - El servicio del PR #242, sin fusionar todavía, guarda el de la impresión en `PrecioSinServicioCentavos` y pone «lo que se cobró».
  - En las copias registradas a mano se escribe «¿Cuánto se cobró?».
  - Las tarjetas de Control Print traen su precio puesto (`PrecioPuesto ?? Precio`) y el chip del especial. El POS no lo cambia.
- **Un renglón normal** cambia de precio con Ctrl+E o Ctrl+D, que abren la misma ventana («Precio y descuento»):
  - si el «Precio final» queda más alto, es «Cambiar un precio en la venta»: su permiso, su autorización y su renglón en la bitácora;
  - si queda más bajo, es descuento: el cajero da hasta 10 % solo, y más pide autorización con motivo;
  - el renglón guarda el precio original (`PrecioOriginalCentavos`) y el servicio vuelve a revisar el permiso al cobrar.
  - **La línea «Impresiones» no lleva descuento ni cambio de precio** (`Descuento.razor`).
- **El permiso:** «Cambiar un precio en la venta» (`AccionControlada.CambiarPrecio`) está en el grupo Venta. Al cajero le llega como
  «Con autorización» y al dueño como «Puede». No es de los Puede/No (`Permisos.SoloPuedeONo`).

## La propuesta

### Dónde y con qué tecla

**En F2, sobre la tarjeta, con Ctrl+E.** Es la misma tecla que en la venta, y F2 es donde ya se elige, se marca no vendida, se marca
servicio (S, del #242) y se ve el vistazo (Ctrl+Espacio).

1. F2, ↑ ↓ hasta la tarjeta, **Ctrl+E**.
2. Sale el cuadro:
   - «Tesis.pdf · 12 caras · calculado $145»;
   - **«¿En cuánto queda?»**, con el precio de ahora escrito y seleccionado: se escribe encima;
   - «Nota (opcional)».
3. **Enter** guarda, y el cursor vuelve a la misma tarjeta, sin elegirla. **Esc** regresa sin cambiar nada.
4. Con el precio ya cambiado, el cuadro trae **«Volver al calculado»**. Se llega con Tab y Enter.

**Varias a la vez (el lote):** con varias elegidas (Espacio), Ctrl+E pregunta **«¿En cuánto quedan las N?»**, el total. Se reparte
entre ellas en proporción a su precio, y la suma da siempre lo escrito, con el mismo reparto que usa el servicio del #242. Control
Print no lo tenía, pero en el mostrador se cobra el lote junto («todo en $50»), y así no hay que sacar la cuenta.

**En el ticket:** hoy, Ctrl+E sobre la línea «Impresiones» abre el descuento a todo el ticket, sin contar las impresiones
(`Descuento.razor`). Con la propuesta, abriría F2 con el cursor en la primera impresión de esa línea y el aviso «El precio de una
impresión se cambia aquí, con Ctrl+E». Así quien quiere cambiar el precio desde el ticket llega a F2 sin buscar.

**Lo que no se cambia:**

- **Las tarjetas de Control Print:** el POS solo las lee, Control Print se quita pronto y su precio puesto ya llega solo. Si hace falta,
  se cambia en Control Print mientras siga ahí.
- **La tarjeta «Copias o celular»** mientras la impresora sigue contando, por la misma razón que en el #242: se parte antes.
- **Las copias registradas a mano:** ya llevan «¿Cuánto se cobró?». Ctrl+E solo abre ese mismo campo.
- **Las ya cobradas:** eso es una devolución, como con cualquier renglón.
- **$0 no:** para regalarla está «No vendida» con su motivo, que deja el costo como pérdida y no la mezcla con lo vendido.

### Con qué permiso

**«Cambiar un precio en la venta», como Puede/No en las impresiones.**

- Quien lo tiene en «Puede» cambia el precio, más alto o más bajo, sin motivo y sin autorización.
- Quien lo tiene en «No» **o en «Con autorización»** ve «No tienes permiso para «Cambiar un precio en la venta»: que entre quien puede
  (Ctrl+U)». En F2 no se pide autorización: es la regla del dueño (o puede o no puede), y no se agrega un paso de PIN nuevo.
- Con la configuración de ahora (el cajero en «Con autorización»), el cajero no cambia el precio de una impresión y el dueño sí. Es lo
  mismo que en Control Print: el empleado no escribía precios. Si el dueño quiere que el cajero pueda, le pone «Puede» en Usuarios y
  permisos, sabiendo que también le sirve para los renglones de la venta (ver [lo que falta decidir](#lo-que-falta-decidir)).
- El servicio revisa el permiso al guardar, no solo la pantalla, igual que el renglón al cobrar.
- **Más bajo no es descuento:** en eleventa no va como descuento, ni cuenta en el límite del 10 %. Separarlo en dos permisos, como el
  renglón, en una impresión de $3 daría límites de centavos que no sirven.

### Qué queda registrado

**En la impresión** (`TrabajoImpresion`, migración nueva):

| Campo | Qué es |
|---|---|
| `PrecioAntesDelCambioCentavos` | El precio que tenía (el calculado, el cotizado o el de solo lo que salió). Vuelve con «Volver al calculado» |
| `PrecioCambiadoPorId` y `PrecioCambiadoPor` | Quién lo cambió (el usuario de la sesión), y su nombre como estaba ese día |
| `PrecioCambiadoUtc` | Cuándo |
| `NotaDelPrecio` | La nota, si se escribió (hasta 80 letras) |

`PrecioCentavos` sigue siendo lo que se cobra, como hoy: el ticket, el celular y el cobro no cambian.

**En la bitácora:** un renglón «Cambiar un precio en la venta», con «Precio de «Tesis.pdf»: $145.00 → $85.00» y la nota. Es el mismo
texto que deja un renglón de la venta, así la consulta de la bitácora y el conteo de cambios de precio (`AlertasTelegram`) lo cuentan
sin tocarlos. Se anota al cambiarlo, en F2, que puede ser antes de que haya venta.

**Cómo se ve:**

- **La tarjeta de F2** lleva el chip «Precio cambiado» y abajo «$85 · era $145 · Ana». El vistazo (Ctrl+Espacio) y la vista grande dicen
  lo mismo.
- **El celular** ya recibe el precio nuevo, porque lee la misma tarjeta. Enseñar el chip allá queda para después, como el servicio del
  #242.
- **El ticket impreso no cambia:** «Impresiones $85». Es una sola línea y no dice el precio de cada una.

### Con lo demás de la impresión

- **Lo cotizado y solo lo que salió:** el cambio va encima del precio que tenga la impresión. «Volver al calculado» regresa a ese
  precio, no al calculado de cero. Quitar lo cotizado o cobrar solo lo que salió sobre una impresión con precio cambiado pide volver
  antes al calculado, como hace el #242 con el servicio.
- **El servicio (#242):** su «¿Cuánto se cobró?» ya es poner el precio. Con un servicio marcado, Ctrl+E abre el cuadro del servicio
  (S). Marcar un servicio sobre una impresión con precio cambiado deja ese cambio, y el precio de la impresión (`PrecioSinServicio`)
  es el de antes del cambio: lo que costaba imprimirla.
- **Recalcular** (cuando cambian los costos) no toca una impresión con precio cambiado, como el precio a mano de Control Print.

### eleventa, el corte y las mediciones

- **eleventa (piloto):** nada nuevo. La línea «Impresiones» va como IMP, con la cantidad = el monto entre el precio de IMP, y el monto ya
  trae el precio nuevo. **No va como descuento** (`PORCENTAJE_DESCUENTO` en cero), porque eleventa no sabe de cada impresión.
- **El corte:** nada nuevo. El corte del día suma las impresiones con el importe de su línea (`RegistroCorteDelDia`), que ya trae el
  precio nuevo. Lo cambiado se ve en la bitácora y en el Excel de impresiones.
- **«Impresiones por período» (Excel de Reportes):** una columna «Precio de antes», con quién lo cambió, y una hoja «Precios
  cambiados» con cuántos, cuánto de más y cuánto de menos, por quien atendió. Es lo que tenía Control Print «por tipo de precio».
- **La medición de servicios (#242):** el precio de la impresión de un servicio es el de antes del cambio, así «lo cobrado de más» sigue
  midiendo el servicio y no el ajuste. Las impresiones con precio cambiado y sin servicio se cuentan aparte en «Precios cambiados»: si
  muchas son servicios sin marcar (más caras que lo calculado y de pocas hojas), se verá ahí cuando se analice en unos meses.

### Solo con el teclado

| Dónde | Tecla | Qué hace |
|---|---|---|
| F2, sobre una tarjeta | Ctrl+E | Abre «¿En cuánto queda?» con su precio |
| F2, con varias elegidas | Ctrl+E | «¿En cuánto quedan las N?», el total |
| El cuadro | Enter / Esc | Guarda / regresa; el cursor vuelve a la tarjeta |
| El cuadro, con precio cambiado | Tab, Enter | «Volver al calculado» |
| El ticket, sobre «Impresiones» | Ctrl+E | Abre F2 en la primera de esa línea, con el aviso |

- El campo del precio lleva `data-numero`, como «Cuánto» del descuento: si el lector de códigos teclea ahí, se quita y su Enter no
  guarda.
- Cada paso se prueba con el teclado en las pruebas de la pantalla, como S del #242.

## Lo que falta decidir

| # | Qué | Recomiendo | La otra opción |
|---|---|---|---|
| 1 | **El permiso** | Reusar «Cambiar un precio en la venta» como Puede/No en las impresiones. «Con autorización» cuenta como «No» | Un permiso nuevo, «Cambiar el precio de una impresión», Puede/No. Así el cajero puede en las impresiones sin poder subir el precio de los productos. Si se quiere eso, recomiendo este |
| 2 | **¿El cajero puede?** | Como llega hoy, no (está en «Con autorización»): como en Control Print, el precio lo cambia el dueño o el encargado | Darle «Puede». Con el #1 tal como está, también podría subir precios de productos sin autorización |
| 2b | **Los otros precios que ya escribe cualquiera:** «Se cobra» de las copias registradas y «¿Cuánto se cobró?» del servicio (S, #242) no piden permiso. Un cajero sin «Cambiar un precio» podría bajar una impresión marcándola como servicio | Dejarlos así, porque son otra cosa (lo que de verdad se cobró) y quedan registrados con quién. Se ve en el Excel si se abusa | Pedirles el mismo permiso que a Ctrl+E |
| 3 | **El motivo** | Opcional, como el descuento de quien puede | Obligatorio, como el nombre del cliente en el especial de Control Print |
| 4 | **Por lote** | Sí: el total de las elegidas, repartido | Una por una, como Control Print |
| 5 | **El precio especial con regla** (el margen especial y el nombre del cliente de Control Print) | No ahora: se usó 2 veces en 8 semanas. El cálculo ya está en el módulo (`CostCalculator.SpecialPrice`, el margen especial de 50 %), pero solo lo usa cotizar y no tiene pantalla. Si vuelve, mejor con los clientes registrados del POS que con un nombre escrito, como ya se recomendó en [impresion.md](../impresion.md#decisiones-para-el-dueño-control-print) | Traerlo igual que en Control Print |
| 6 | **Debajo del costo** | No se revisa en las impresiones (el costo solo lo ve quien tiene el permiso y el cálculo ya trae el mínimo) | Pedir también «Vender debajo del costo», que hoy Ctrl+E tampoco revisa ([Recomendaciones](../plan.md#recomendaciones)) |
| 7 | **Las tarjetas de Control Print** | No se cambian en el POS (se quita pronto) | Guardar en el POS un precio distinto al de Control Print, solo para el ticket |

Si el dueño aprueba, el orden sería:

1. El módulo: los campos, cambiar y volver, el reparto del lote, el permiso en el servicio y la bitácora, con sus pruebas.
2. F2: Ctrl+E, el cuadro, el chip, y Ctrl+E en la línea del ticket.
3. El Excel.

Lo que el dueño deje para después va a «Recomendaciones» del plan.
