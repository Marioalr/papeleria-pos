# Caja y control

El centro del proyecto: que la sucursal funcione bien y con control aunque el dueño no esté.

## Venta

- Captura con el lector (código de barras o QR) o por búsqueda: nombre, código o marca, sin importar acentos.
- Todo con teclado (teclas F para cobrar, buscar, cantidad, quitar línea…).
- Varias ventas en espera (el cliente que regresa por algo más).
- Meta: un producto escaneado aparece en pantalla en menos de 100 ms.
- **Cobro mixto:**
  - efectivo
  - tarjeta (terminal externa; se registra la referencia)
  - transferencia (queda **por verificar**, ver abajo)
  - crédito (solo clientes registrados)
  - anticipos de pedidos, cuando existan los pedidos (fase 4); hoy no hay
    ([las formas de pago](../src/PapeleriaPos.Nucleo/Ventas/Cobro.cs): efectivo, tarjeta, transferencia y crédito)
- **Mayoreo por escalas** (fase 3): el precio baja solo al llegar a la cantidad (o al escanear el paquete); el
  renglón y el ticket dicen desde cuánto y cuánto se ahorró. F11 ya no cambia el precio: muestra las escalas del
  producto, o con las piezas escritas antes (como en eleventa) pone esa cantidad.
- **El efectivo, exacto** (corrección del dueño, 2026-12-05): la mercancía se cobra al centavo, como en eleventa (una
  venta de $37.50 se cobra $37.50), y lo que se regresa en efectivo, los abonos y el saldo a favor también. Lo único que
  se redondea son las impresiones, con el «Redondear el precio a» de su impresora. Del 2026-10-07 al 2026-12-05 el
  efectivo se redondeó al peso (fase 3): esas ventas guardan su redondeo, que sale aparte en su ticket («Total a
  pagar») y en el corte; al cancelarlas se regresa lo cobrado y sus devoluciones no regresan más de lo que entró
  ([fase 3](fase-3-precios-clientes.md#1-mayoreo-y-redondeo)).
- **Clientes registrados** (fase 3): los de confianza, dados de alta a mano en el módulo «Clientes» por el dueño o el
  encargado (nombre, teléfono y notas, sin RFC). Con CTRL+L se elige el del ticket por nombre o teléfono, y queda
  aunque no lleve descuento; el ticket dice su nombre y sus privilegios. Privilegios por cliente:
  - **descuento fijo:** todo el ticket lo lleva (también lo que se agregue después) y no pide autorización; si deja algo
    debajo del costo, eso sí se pide (al elegirlo o al oprimir F12). Un descuento a mano lo reemplaza en ese renglón, y al
    quitar los descuentos a mano vuelve el del cliente;
  - **mayoreo siempre:** paga desde la primera pieza el precio de la primera escala de mayoreo; las escalas más altas
    siguen al llegar a ellas. El renglón dice «Mayoreo de cliente». Si también tiene descuento, el descuento va sobre el
    precio de mayoreo;
  - **pedido sin anticipo** y **apartar sin pagar**, que se usarán con los pedidos (fase 4): se guardan, pero la ficha no
    los ofrece hasta que existan.

  El ticket dice los privilegios que llevó la venta (también al reimprimirlo). Su ficha dice cuánto compra al mes (el
  promedio de los últimos tres meses completos, sin lo cancelado ni lo devuelto). Lo que el encargado cambia de los
  privilegios le llega al dueño por Telegram, y también cuando un cliente con privilegios cambia de nombre o de teléfono o
  vuelve a estar activo. Si se edita al cliente de un ticket abierto, el ticket se pone al día; si se cambia desde otra
  caja, al cobrar se pide volver a elegirlo. Los que eran «clientes especiales» pasaron con su descuento, marcados «Por
  revisar». Sin conexión se eligen de la copia de la caja. Una caja que todavía no se actualiza solo ve a los que tienen
  descuento y cobra sin el mayoreo del cliente.
- **Crédito** (fase 3): solo para clientes registrados a los que el dueño les da un límite (cero: sin crédito) y un
  plazo (30 días al empezar). Sin recargos.
  - **Fiar:** en F12, «A crédito» con una parte o todo («El resto a crédito», «Todo a crédito»). Lo fiado va exacto y el
    efectivo que falte se redondea como siempre. Pasar el límite lo autoriza el encargado (o el dueño). Lo vencido no
    impide fiar: al elegir al cliente, la franja de arriba dice cuánto debe y cuánto está vencido. Un cliente sin crédito
    puede usar lo que tenga a favor.
  - **El ticket** trae «SU CUENTA»: lo fiado, cuánto debe con eso y hasta cuándo paga esta compra (lo de antes vence
    cuando decía su ticket). Si lo cubrió su saldo a favor, dice cuánto le queda a favor.
  - Si se pierde la respuesta al fiar, el ticket no se cobra de otra forma: espera la conexión y se manda otra vez (si ya
    había quedado, sale el mismo ticket, sin fiar dos veces).
  - **Abonos (CTRL+B)** en cualquier caja con su turno: exactos, en efectivo también (desde el 2026-12-05; antes, en
    efectivo en pesos o «liquidar» al peso); la transferencia queda por verificar. Lo pagado se aplica a lo más viejo. Sale un
    comprobante con lo que debía, lo que abonó y lo que queda. Si la cuenta cambió mientras se cobraba (otra caja le fió
    o le abonó), no se guarda y se muestra el saldo nuevo. Un abono se cancela en su mismo turno, con motivo y según la
    regla; desde «Abonos de hoy» también se reimprime (sin abrir el cajón).
  - **Devolver lo fiado** baja su cuenta: solo sale en efectivo lo que se pagó. Si ya lo había pagado, le queda a favor.
  - **Su cuenta** está en su ficha del módulo «Clientes»: lo que debe, lo vencido y sus movimientos, cada uno con el
    saldo que dejó. Ahí el dueño cambia sus condiciones y ajusta el saldo (por ejemplo, para pasar lo que ya debía en la
    libreta, con la fecha de entonces). La lista dice cuánto debe cada quien. No se deja inactivo a quien debe.
  - **Qué tan puntual paga** (su evaluación, en la ficha y en la columna «Paga a tiempo» de la lista): de sus compras a
    crédito de los últimos seis meses (y las más viejas que todavía debe), cuántas liquidó a más tardar el día que
    vencían, en cuántos días en promedio y cuántas ya vencieron sin pagarse. Sale de aplicar lo pagado a lo más viejo; no
    cuentan los ajustes ni lo que se devolvió completo.
  - **Estado de cuenta** (en su cuenta): desde la compra más vieja que sigue sin pagarse (y al menos los últimos 30 días;
    la fecha se cambia), lo que debía al empezar, cada compra a crédito y cada abono con el saldo que dejó, lo que debe y
    lo que falta pagar de cada compra con su vencimiento. Se imprime en la impresora de tickets o se copia como texto
    para mandarlo por WhatsApp. Solo con la caja principal.
  - **Devolver saldo a favor** (en su cuenta, con un turno abierto): se le entrega en efectivo lo que tiene a favor, todo
    (y la cuenta queda en cero) o una parte, exacto (desde el 2026-12-05; antes, al peso o en pesos). No se devuelve lo que viene de transferencias por
    verificar. El cajero necesita la autorización del encargado (regla «Devolver en efectivo el saldo a favor»), sale un
    comprobante que firma el cliente, se le avisa al dueño y en el corte resta de lo esperado. Solo en línea (y no si esa
    caja todavía tiene algo del cliente sin subir), y no se cancela: si fue un error, el efectivo regresa como entrada
    (F7) y el dueño ajusta su saldo. Si se pierde la respuesta, la caja ya no cuenta con ese saldo a favor y no se entrega
    el efectivo hasta saber si quedó. Otra caja que esté sin conexión todavía conoce el saldo de antes: si le fía contra
    él, al volver queda a deber y por revisar.
  - **Sin conexión** se fía y se abona con el saldo que conoce la caja; el ticket y el comprobante dicen «(saldo según
    esta caja)». Lo que no cuadró al volver (pasó el límite más de lo autorizado, ya no tenía crédito, o un abono lo
    dejó a favor) queda en «Clientes → Por revisar», para el encargado y el dueño, y le llega al dueño. Sin conexión no
    se cancelan abonos ni se cambian condiciones o saldos.
- **Ticket sin QR por ahora,** como el de eleventa (dueño, 2026-10-16: «primero igualar a eleventa»): para devolver se
  escribe el folio impreso (`DisenoTicket.cs`; [plan](plan.md#decisiones-vigentes), fila «Ticket»). El QR del folio, para
  devolver escaneando y encontrar pedidos, queda para después.

## Turnos y cortes

- Apertura con fondo de caja.
- Retiros de efectivo y gastos de caja, siempre con motivo.
- **Corte ciego, cada quien el suyo** (dueño, 2026-11-20): cada cajero cierra su propio turno; cuenta el efectivo, escribe
  el total sin ver cuánto debería haber (sin contar por denominación, desde el 2026-10-14; quien tiene «Ver y cerrar el corte
  del día» sí ve ahí «Debería haber…», porque ya ve lo esperado de cada turno: el dueño, 2026-11-16) y lo concreta con **su PIN**
  (provisional: se revisa en el piloto). El turno de otro lo cierra quien tiene «Hacer el corte del turno de otro». La
  diferencia queda a nombre del cajero del turno (`RegistroCaja.cs`, `CorteCaja.razor`;
  [corte y «Salir»](propuestas/corte-y-salir.md)). Si pasa del umbral, el aviso sale solo por Telegram
  (`AlertasTelegram.cs`), que está en pausa y no le llega a nadie ([abajo](#alertas-al-dueño-telegram)). La diferencia de cada
  turno sí está a la vista, en el historial de cortes y en los turnos del corte del día.
- Corte X informativo (sin el efectivo) y corte del turno (Z); el dueño, además, el corte del día.
- Los abonos de los clientes van aparte, por forma de pago; los de efectivo suman a lo esperado. Lo fiado también sale
  aparte, solo para saberlo: no entró dinero. El saldo a favor que se les devolvió a los clientes resta de lo esperado.

## Autorizaciones configurables

**Sin roles** (dueño, 2026-10-10): cada usuario tiene sus **permisos**, y cada permiso una de tres opciones:

- **Puede**
- **Con autorización**
- **No**

Se cambian en Configuración › Usuarios y permisos (`Permisos.cs`); al instalar se ponen los de fábrica y la primera cuenta tiene
todos. Casi no se pide autorización: quien no puede le pide a quien sí que entre a la caja (Ctrl+U). **En Administración**
(la configuración, «Usuarios y permisos», las cajas y la bitácora) **solo hay «Puede» o «No»** (dueño, 2026-10-15), y también
en «Agregar inventario», «Cobrar sin imprimir el ticket», los traspasos y recibir con factura. Algunos llevan un límite (el
descuento, por ejemplo). El diseño de antes, una tabla de acción × rol × sucursal con roles base, ya no aplica
([plan](plan.md#decisiones-vigentes), fila «Roles»). Ejemplos (los de fábrica pueden ser otros):

| Acción | Ejemplo de regla |
|---|---|
| Quitar un producto ya escaneado | Permitido, queda en bitácora |
| Cancelar ticket | Requiere encargado |
| Descuento | Hasta 10 % permitido (sin motivo, 2026-11-21); más, requiere encargado y motivo |
| Cambiar un precio en la venta | Requiere dueño |
| Vender bajo costo | Requiere encargado |
| Devolución | Arriba de $200 requiere encargado |
| Ajuste de inventario | Requiere encargado |
| Preparar un pedido grande sin anticipo (cliente no registrado), cuando existan los pedidos | Requiere encargado |
| Reimprimir un documento ya impreso | Permitido con motivo |
| Cobrar sin imprimir el ticket (F2 en el cobro desde el 2026-11-22; antes Alt+S, que sigue igual que F2) | Solo «Puede» o «No»: el dueño sí, los demás no; queda en la bitácora y la primera impresión no pide motivo |
| Verificar una transferencia | Solo encargado o dueño |
| Dar de alta y editar clientes registrados | Encargado o dueño (los privilegios que da el encargado se le avisan al dueño) |
| Devolver en efectivo el saldo a favor de un cliente | Requiere encargado (se le avisa al dueño) |

**Abrir el cajón sin venta** no sale en «Usuarios y permisos» y nada lo usa: no hay cajón ni en la matriz ni en la sucursal 2
(el dueño, 2026-10-09; en la sucursal 2 se vio el 2026-11-22). El permiso sigue en el código (`AccionControlada.AbrirCajonSinVenta`,
`Permisos.cs`), fuera de la pantalla.

**Cómo se autoriza:** con el PIN de quien sí puede, en la misma caja. **A distancia, por Telegram:** está programado (la
solicitud con botones para aprobar o rechazar) y la ventana sigue ofreciendo «Pedir por Telegram», pero Telegram está en pausa
([plan](plan.md#decisiones-vigentes), «Alertas y autorización remota»; en evaluación desde el 2026-11-26) y la tienda no tiene
bot: sin Telegram configurado en la caja principal, o sin un chat vinculado, el servicio no lo acepta. Ajustar ese botón
está pospuesto en el plan («Con Telegram en pausa, la pantalla sigue ofreciendo «Pedir por Telegram»»). Lo nuevo avisa por el
«!» de la caja.

Cada autorización guarda quién, cuándo y desde dónde.

En la caja se entra tocando su ficha (o su letra) y tecleando su PIN de 4 cifras, para cambiar de cajero rápido (Ctrl+U),
con bloqueo por intentos fallidos. Desde el 2026-10-14 ya no se escribe el usuario (entrega 6 del
[rediseño](propuesta-interfaz.md)).

## Bitácora

Queda registrado, con quién y cuándo:

- quitar productos ya escaneados
- cancelaciones y devoluciones
- cambios de precio y descuentos
- aperturas del cajón sin venta, si algún día hay cajón (hoy no hay)
- ajustes de inventario
- acciones a distancia (bloqueos, cortes X sorpresa, conteos pedidos) y lo que decida el piloto automático, cuando
  existan
- ventas bajo costo
- reimpresiones
- autorizaciones dadas y negadas
- cambios de configuración

## Alertas al dueño (Telegram)

> **En evaluación (2026-11-26):** el bot de Telegram está en etapa de evaluación y comparativa
> ([evaluación](evaluacion-telegram.md)) y **no entra en la primera fase del modo servidor**; la ausencia del dueño se
> gestiona con permisos locales (un encargado con suficiente poder de decisión). La videovigilancia quedó fuera del
> servidor. La lista siguiente refleja lo ya programado para Telegram en una sola sucursal. **Mientras siga en pausa
> estos avisos no le llegan a nadie** (la tienda no tiene bot): lo nuevo avisa por el «!» de la caja.

- Diferencia en el corte mayor a lo configurado
- Cancelaciones, descuentos y precios fuera de regla
- Caja principal apagada o sin internet en horario: el bot del POS vive en ella y no puede avisar de su propia caja;
  lo avisa la vigilancia de Healthchecks.io, a la que la caja principal se reporta cada pocos minutos
  ([plan](plan.md#para-el-piloto-con-dos-cajas))
- Con las cámaras y el contador (pospuesto): personas en la tienda después del corte Z, y mucha gente con pocos
  tickets
- Caja abierta fuera de horario
- Existencia negativa y diferencias en conteos y recepciones
- Transferencias sin verificar al cierre
- Crédito: pasar el límite, ajustes del saldo, saldo a favor devuelto en efectivo y lo del crédito sin conexión que quedó
  por revisar
- Crédito vencido: lo fiado (o lo que debía de la libreta) que pasó su plazo sin pagarse, una vez por compra y en el
  horario de la sucursal (lo que vence en la noche se avisa al abrir); solo lo que venció en la última semana
- Lo hecho sin conexión que llegó después del corte Z de su turno (ventas, abonos, entradas y salidas)
- **Resumen diario** al cierre: ventas, utilidad, corte y alertas del día; con crédito, lo fiado, los abonos por forma de
  pago, el saldo a favor devuelto y lo que hay por cobrar con lo vencido (las transferencias por verificar incluyen las
  de los abonos)

## Transferencias

Los comprobantes falsos de transferencia son de las estafas más comunes en mostrador. Toda transferencia queda **por
verificar** hasta que alguien con permiso confirma que el dinero llegó a la cuenta.
