# Cambiar el precio de una impresión

> **Propuesta del 2026-11-29, aprobada por el dueño el mismo día («me agrada») y hecha en el mismo PR.** Sus decisiones están en
> [lo decidido](#lo-decidido-por-el-dueño-2026-11-29); donde la propuesta decía otra cosa, ya dice lo que quedó.
>
> Qué se pidió: revisar cómo Control Print dejaba cambiar el precio de una impresión y proponer algo parecido para el POS, con los
> permisos de ahora.

## En corto

- **Dónde:** en F2, sobre la tarjeta (o sobre las elegidas). **Ctrl+E**, la misma tecla que cambia el precio de un renglón en la venta.
  Abre un cuadro chico: «¿En cuánto queda?», con el precio de ahora ya escrito. Enter guarda, Esc regresa.
- **Con qué permiso:** el que ya existe, **«Cambiar un precio en la venta»**, con el nivel que ya tiene cada quien. En «Puede», se
  cambia sin motivo. En «Con autorización», se escribe el motivo y lo autoriza quien puede, como un renglón de la venta. En «No», no se
  cambia. No hay permiso nuevo.
- **Nunca debajo del costo**, ni con autorización.
- **Lo que queda:** en la impresión, el precio de antes, quién lo cambió, cuándo y la nota. En la bitácora, un renglón como el de Ctrl+E.
- **Se ve:** en la tarjeta de F2, el chip «Precio cambiado» y «era $11 · Ana» bajo el precio. En el ticket no cambia nada: la línea
  «Impresiones» suma el precio nuevo.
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
3. **Enter** guarda, y el cursor vuelve a la misma tarjeta, que queda elegida para agregarla al ticket con Enter (revisión del PR #257: así
   lo hace F2). **Esc** regresa sin cambiar nada.
4. Con el precio ya cambiado, el cuadro trae **«Volver al de antes»**. Se llega con Tab y Enter.

**Varias a la vez (el lote):** con varias elegidas (Espacio), Ctrl+E pregunta **«¿En cuánto quedan las N?»**, el total. Se reparte
entre ellas en proporción a su precio, y la suma da siempre lo escrito, con el mismo reparto que usa el servicio del #242. Control
Print no lo tenía, pero en el mostrador se cobra el lote junto («todo en $50»), y así no hay que sacar la cuenta.

**En el ticket:** antes, Ctrl+E sobre la línea «Impresiones» abría el descuento a todo el ticket, sin contar las impresiones
(`Descuento.razor`). Ahora abre F2 con el cursor en la primera impresión de esa línea y el aviso «El precio de una impresión se cambia
aquí». Así quien quiere cambiar el precio desde el ticket llega a F2 sin buscar. Ctrl+D sigue abriendo el descuento. Si la impresión ya
estaba en el ticket, al guardar su precio el ticket se pone al día solo y F2 se cierra.

**Lo que no se cambia:**

- **Las tarjetas de Control Print:** el POS solo las lee, Control Print se quita pronto y su precio puesto ya llega solo. Si hace falta,
  se cambia en Control Print mientras siga ahí.
- **La tarjeta «Copias o celular»** mientras la impresora sigue contando, por la misma razón que en el #242: se parte antes.
- **Las copias registradas a mano** llevan «Se cobra» al registrarlas, y eso sigue igual (el dueño: «es una función específica para las
  copias que también evolucionará»). Ya registradas, Ctrl+E les cambia el precio como a cualquier impresión.
- **Las ya cobradas:** eso es una devolución, como con cualquier renglón.
- **$0 no:** para regalarla está «No vendida» con su motivo, que deja el costo como pérdida y no la mezcla con lo vendido.

### Con qué permiso

**«Cambiar un precio en la venta», con el nivel que ya tiene cada quien** (el dueño: «los permisos ya están configurados»).

- **En «Puede»**, se cambia el precio, más alto o más bajo, sin motivo y sin autorización. La nota es opcional.
- **En «Con autorización»** (el cajero, como llega hoy), el campo dice «Motivo (lo lee quien autoriza)». Sin motivo no sigue. Con él,
  sale el mismo cuadro de autorización que en la venta, y quien puede autorizar escribe su PIN. Es el mismo paso de siempre de ese
  permiso; no es uno nuevo.
- **En «No»**, F2 dice «No tienes permiso para «Cambiar un precio en la venta»: que entre quien puede (Ctrl+U)», y el cuadro no se abre.
- El servicio revisa el permiso y el motivo al guardar, no solo la pantalla.
- **Más bajo no es descuento:** en eleventa no va como descuento ni cuenta en el límite del 10 %.
- **Nunca debajo del costo** (el dueño: «se revisa y nunca se permite»), ni con autorización ni para el dueño. El aviso no dice el
  costo («Ese precio queda debajo de lo que cuesta imprimirla»). En un lote, ninguna puede quedar debajo de su costo una vez repartido.

### Qué queda registrado

**En la impresión** (`TrabajoImpresion`, migración nueva):

| Campo | Qué es |
|---|---|
| `PrecioAntesDelCambioCentavos` | El precio que tenía (el calculado, el cotizado o el de solo lo que salió). Vuelve con «Volver al de antes» |
| `PrecioCambiadoPorId` | Quién lo cambió (el usuario de la sesión); su nombre se lee de los usuarios |
| `PrecioCambiadoUtc` | Cuándo |
| `NotaDelPrecio` | La nota o el motivo, si se escribió (hasta 80 letras) |

Migración `PrecioCambiadoDeImpresiones`: cuatro columnas en `TrabajosImpresion`, sin tocar nada más.

`PrecioCentavos` sigue siendo lo que se cobra, como hoy: el ticket, el celular y el cobro no cambian.

**En la bitácora:** un renglón «Cambiar un precio en la venta», con «Precio de «Tesis.pdf»: $145.00 → $85.00» y, si lo hay, «Motivo:
…». Con autorización, queda como «Autorizado» con quien autorizó. Con varias, «Precio de 3 impresiones («Tesis.pdf» y 2 más)». Es el mismo
texto que deja un renglón de la venta, así la consulta de la bitácora y el conteo de cambios de precio (`AlertasTelegram`) lo cuentan
sin tocarlos. Se anota al cambiarlo, en F2, que puede ser antes de que haya venta.

**Cómo se ve:**

- **La tarjeta de F2** lleva el chip «Precio cambiado» (al pasar encima: quién, cuándo, lo de antes y la nota) y, bajo el precio,
  «era $145 · Ana». La vista grande es la misma tarjeta.
- **El celular** ya recibe el precio nuevo, porque lee la misma tarjeta. Enseñar el chip allá queda para después, como el servicio del
  #242.
- **El ticket impreso no cambia:** «Impresiones $85». Es una sola línea y no dice el precio de cada una.

### Con lo demás de la impresión

- **Lo cotizado y solo lo que salió:** el cambio va encima del precio que tenga la impresión. «Volver al de antes» regresa a ese
  precio, no al calculado de cero. Mientras tenga el precio cambiado, no se elige entre lo cotizado y lo impreso ni se cobra solo lo que
  salió (el botón no sale, y el servicio lo rechaza): primero se vuelve al de antes.
- **El servicio (#242, sin fusionar todavía):** marcar un servicio es para juntar datos y va a cambiar después del piloto; este cambio de
  precio se queda (el dueño). Al juntar las dos ramas: con un servicio marcado, Ctrl+E abre el cuadro del servicio (S), y marcar un
  servicio sobre una impresión con precio cambiado usa como precio de la impresión (`PrecioSinServicio`) el de antes del cambio.

### eleventa, el corte y las mediciones

- **eleventa (piloto):** nada nuevo. La línea «Impresiones» va como IMP, con la cantidad = el monto entre el precio de IMP, y el monto ya
  trae el precio nuevo. **No va como descuento** (`PORCENTAJE_DESCUENTO` en cero), porque eleventa no sabe de cada impresión.
- **El corte:** nada nuevo. El corte del día suma las impresiones con el importe de su línea (`RegistroCorteDelDia`), que ya trae el
  precio nuevo. Lo cambiado se ve en la bitácora y en el Excel de impresiones.
- **«Impresiones por período» (Excel de Reportes):** una hoja «Precios cambiados». Arriba, cuántos cambió cada quien y cuánto de más y
  de menos. Abajo, cada impresión con su precio de antes, el de ahora, la diferencia, quién y cuándo, la nota y su cobro. Es lo que
  tenía Control Print «por tipo de precio».
- **La medición de servicios (#242):** el precio de la impresión de un servicio es el de antes del cambio, así «lo cobrado de más» sigue
  midiendo el servicio y no el ajuste. Las impresiones con precio cambiado y sin servicio se cuentan aparte en «Precios cambiados»: si
  muchas son servicios sin marcar (más caras que lo calculado y de pocas hojas), se verá ahí cuando se analice en unos meses.

### Solo con el teclado

| Dónde | Tecla | Qué hace |
|---|---|---|
| F2, sobre una tarjeta | Ctrl+E | Abre «¿En cuánto queda?» con su precio |
| F2, con varias elegidas | Ctrl+E | «¿En cuánto quedan las N?», el total |
| El cuadro | Enter / Esc | Guarda / regresa; el cursor vuelve a la tarjeta |
| El cuadro, con precio cambiado | Tab, Enter | «Volver al de antes» |
| Con autorización | Enter, el PIN, Enter | Pide el motivo; luego el cuadro de autorización de siempre |
| El ticket, sobre «Impresiones» | Ctrl+E | Abre F2 en la primera de esa línea, con el aviso |

- El campo del precio lleva `data-numero`, como «Cuánto» del descuento: si el lector de códigos teclea ahí, se quita y su Enter no
  guarda.
- Con F2 abierto, `caja.js` manda Ctrl+E a la pantalla de venta (como siempre) y esta se la pasa a F2, que la usa en la tarjeta del
  cursor.
- Cada paso se prueba con el teclado en las pruebas de la pantalla (`PrecioDeImpresionesEnF2Tests`).

## Lo decidido por el dueño (2026-11-29)

| # | Qué | Decidido |
|---|---|---|
| 1 | **El permiso** | «Cambiar un precio en la venta», el que ya existe |
| 2 | **¿El cajero puede?** | «Los permisos ya están configurados»: cada quien con su nivel. El cajero, como llega hoy, «Con autorización» |
| 3 | **El motivo** | «Para quien puede nunca es obligatorio; con autorización sí es obligatorio» |
| 4 | **Por lote** | Sí: el total de las elegidas, repartido |
| 5 | **El precio especial con regla** | Vuelve cuando se configuren bien los clientes, que el piloto no contempla. Queda en [Recomendaciones](../plan.md#recomendaciones) |
| 6 | **Debajo del costo** | «Se revisa y nunca se permite» |
| 7 | **Las tarjetas de Control Print** | No se modifican: ~~hoy solo sigue instalado como prueba, ni el POS ni ninguna caja lo usa, y pronto se va~~ se desinstaló el 2026-11-30, y ni el POS ni ninguna caja lo usó |
| 8 | **«Se cobra» de las copias y el servicio (S)** | Se quedan como están. Marcar como servicio es para juntar datos y cambiará al terminar el piloto o su evaluación; este cambio de precio se queda, para ajustar a mano. «Se cobra» es propio de las copias y también evolucionará. **Para «S», lo cambió el dueño el 2026-12-03** (D5 de la auditoría 2, «recomendado»): lleva el mismo piso «nunca debajo del costo» que Ctrl+E, con su renglón en la bitácora, sin permiso nuevo ([plan](../plan.md#2026-12-03-lo-que-decidió-el-dueño-sobre-la-auditoría-2); por hacer) |

## Lo que se hizo

1. **El módulo:** los campos y la migración; cambiar, volver al de antes y el reparto del lote (`PrecioDeImpresiones`); lo cotizado y solo
   lo que salió no se cambian con el precio cambiado. Pruebas: `PrecioCambiadoTests`.
2. **El servicio:** `POST /api/sucursales/{id}/impresiones/precio` y `…/precio/volver` (`ApiPrecioDeImpresiones`), con el permiso, el
   motivo, la autorización, el costo y la bitácora. F2 y el celular leen el precio cambiado de la misma lista. Pruebas:
   `PrecioDeImpresionesApiTests`.
3. **La caja:** Ctrl+E en F2, el cuadro, el chip, y Ctrl+E en la línea del ticket. Pruebas: `PrecioDeImpresionesEnF2Tests`.
4. **El Excel:** la hoja «Precios cambiados».

**Para después:** que el celular enseñe el chip (hoy ya cobra el precio nuevo), y verlo en la caja de Windows (con `caja.js` de verdad).
