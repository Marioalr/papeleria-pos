# Fase 1, entrega 3 — Varias cajas

> **Revisado.** Cómo pasa la caja de la entrega 1 a una sucursal con varias cajas en red, y qué hace
> una caja cuando no encuentra al servidor. Parte de la [arquitectura](arquitectura.md).

**Avance:** la entrega está completa.

- **Parte 1:**
  - El servicio corre como servicio de Windows (con su script de instalación), escucha en la red y contesta a
    "Buscar en la red".
  - Las cajas se dan de alta con el PIN del dueño y reciben su llave. Sin ella la API no contesta desde la red, y
    cada caja solo opera la suya.
  - El dueño quita una PC desde Configuración → Cajas.
  - Hay respaldo diario y con cada corte Z, con 30 días de historia.
- **Parte 2:**
  - La caja revisa cada 5 s si la caja principal contesta y guarda su copia en una SQLite propia (catálogo,
    usuarios con su PIN cifrado, reglas, ticket y último folio).
  - Sin conexión vende, hace entradas y salidas, autoriza con PIN y hace los cortes X y Z (el Z se imprime). Todo
    queda en la bandeja.
  - Al volver sube la bandeja en orden, sin duplicar nada, y hasta terminar sigue trabajando por su cuenta para que
    sus folios no choquen.
  - Si algo no se puede subir, queda marcado con su motivo en la franja y se reintenta solo.

## Qué incluye

- **El servicio como servicio de Windows** en la caja principal: arranca con la PC, aunque nadie haya iniciado
  sesión, y Windows lo reinicia si falla.
- **Las demás cajas por la red**, hablando con la caja principal. La caja principal también vende: es una caja más
  que además guarda la base.
- **Alta de cajas:** una caja nueva se da de alta una sola vez con el PIN del dueño. Sin alta, la API no le responde.
- **Contingencia:** si la caja principal no responde, cada caja sigue vendiendo con su copia del catálogo y guarda
  las ventas en una bandeja de salida. Al volver la conexión las sube solas.
- **Respaldo diario** de la base en la caja principal, con varios días de historia.

## Cómo queda la sucursal

```
 ┌──────────────────────────────────────────┐
 │ Caja principal (PC que siempre prende)   │
 │  Servicio de Windows: API + base SQLite  │◄──── LAN (IP fija en el router) ────┐
 │  Caja 1 (ventana de Windows)             │                                     │
 └──────────────────────────────────────────┘                          ┌──────────┴──────────┐
                                                                       │ Caja 2              │
                                                                       │ ventana de Windows  │
                                                                       │ copia del catálogo  │
                                                                       │ bandeja de salida   │
                                                                       └─────────────────────┘
```

- La caja encuentra al servicio por la **IP fija** reservada en el router. Hoy solo lo busca en la red al darla de alta:
  si después cambia la IP de la caja principal, hay que reconfigurarla (pendiente: que la vuelva a buscar sola).
- En la matriz hay **una sola impresora de tickets** en la red para las dos cajas (respuesta del dueño, 2026-10-08),
  y no hay cajón (2026-10-09, [notas](notas.md#impresoras)).
- Todas las cajas de una sucursal llevan la misma versión del programa (las actualizaciones las instala soporte a
  distancia; con el central, se reparten solas).

## Alta de una caja

1. Se instala el programa en la PC nueva y se abre.
2. Encuentra al servicio y pide el alta: el dueño escribe su usuario y PIN y elige el nombre y la letra para cuando cobre sin
   conexión (Caja 2, letra B; desde la B, la A era la de la caja principal antes de los folios sin letra). En línea sus tickets salen
   sin letra, como los de la principal. En la PC del servicio, sin caja principal todavía, «Caja nueva» es la principal y no pide letra.
3. El servicio le entrega una **llave** propia. La caja la guarda cifrada con la protección de Windows y la manda en
   cada llamada.
4. El dueño puede dar de baja una caja (la llave deja de servir) desde Configuración.

El celular de la app Android se da de alta igual, como una caja más, y baja la misma copia (2026-11-08,
[celular como caja](celular-como-caja.md)).

Así un celular o una laptop conectados al Wi-Fi de la tienda no pueden vender, cancelar ni leer nada aunque conozcan
la dirección. La API hoy está abierta; en esta entrega se cierra.

## Contingencia: caja sin servidor

La caja revisa al servicio cada pocos segundos (latido). Si deja de contestar, la pantalla lo avisa con una franja
de color y la caja pasa a contingencia.

**Qué sigue funcionando:**

- Escanear, buscar, varios tickets, cobro mixto, ticket impreso y cajón (si la impresora de tickets responde por la
  red; si se cayó la red local, la venta queda guardada para reimprimir y el cajón se abre con la llave).
- **Folios:** sin conexión, la caja usa su letra (B, C…) y su propio consecutivo, que lo de en línea (sin letra) no mueve, así que
  no choca con las demás. Al volver, el servicio acepta esos folios con su letra.
- **Precios y catálogo:** la última copia que recibió. La caja la actualiza en cuanto cambia algo (cada producto y
  precio lleva un número de versión, ya existe desde la fase 0).
- Entradas y salidas de efectivo, con su comprobante.
- El turno abierto sigue igual.
- **Crédito** (fase 3): fiar y recibir abonos de los clientes registrados con el saldo que conoce la caja: los últimos
  saldos que le mandó la caja principal (los pide en cuanto cambia algo del crédito, sin bajar el catálogo) más lo que
  ella fió o cobró y la caja principal todavía no le confirma. Pasar el límite lo autoriza el encargado con su PIN, como
  en línea. El ticket y el comprobante dicen «(saldo por confirmar)» (antes «saldo según esta caja; se confirma al volver», 2026-11-21). Una caja que todavía no conoce los saldos
  (recién dada de alta, o contra una caja principal sin actualizar) no fía ni recibe abonos hasta que vuelva la conexión.

**Qué espera a que vuelva la conexión:**

- Cancelar y devolver: necesitan la venta original y el inventario al día.
- Verificar transferencias y la configuración.
- Del crédito: cancelar abonos, ajustar saldos, cambiar límites y plazos, abonar a un cliente dado de alta después de la
  última copia y revisar lo que no cuadró.

**También en contingencia:**

- **Autorizaciones con PIN,** con una copia local de los PIN (cifrados, nunca en texto) para no frenar la venta.
  Quedan en la bitácora como "en contingencia".
- **Corte Z:** si la caja principal no prende al cierre, la caja cierra el turno con su propio corte e imprime el
  ticket del corte. Se cuadra al volver la conexión: el servicio recibe el turno con su conteo y lo marca como
  hecho en contingencia. Para eso la caja guarda en su copia local todo lo de su turno (también lo que ya subió),
  no solo lo pendiente.

**Al volver:** la caja sube la bandeja en orden. Cada venta lleva su ID, así que reenviarla no la duplica. El
inventario no choca porque son movimientos. Un producto dado de baja mientras tanto no la detiene: la venta entra con ese
producto, a lo que se cobró; si ya no se puede armar con él (se quitó su presentación, o fue una fracción de lo que ahora se
vende por pieza), como artículo común. Si otra cosa no se puede aplicar, queda marcada para que el encargado la revise (en el
piloto, en el chip «Eleventa», con qué es, cuándo, cuánto y por qué; quien tiene «Configuración de la tienda» marca ahí lo que ya
anotó a mano en eleventa, y queda en la bitácora); no se pierde.

Lo que ya se cobró nunca se rechaza por llegar tarde: si una venta, un abono o una entrada/salida de efectivo no subió
la primera vez y el corte Z de su turno sí, al reintentarla se guarda con su turno marcada «fuera de corte». El corte
cerrado no se cambia; al dueño le llega un aviso por Telegram con el efectivo que ese corte no tomó en cuenta, y el
resumen del día dice cuántas llegaron así.

Lo fiado y los abonos que suben con la bandeja también se aceptan siempre (la mercancía ya se entregó y el dinero ya se
recibió). Si no cuadró con lo que sabía la caja (otra caja le fió antes y pasó del límite más de lo autorizado, ya no
tenía crédito, o el abono lo dejó con saldo a favor), queda «por revisar» en Clientes (para el encargado y el dueño) y al
dueño le llega un aviso. Nada se cuenta dos veces: la caja principal le dice a la caja cuáles de los suyos ya están en
sus saldos, y solo entonces la caja los borra de su cuenta propia. Si se pierde la respuesta al fiar en línea, la caja
lo hace sin conexión con el mismo ID (el servicio guarda uno); si sin conexión no puede (no conoce los saldos o pasa el
límite sin autorización), el ticket no se cobra de otra forma hasta que vuelva la conexión.

**Límites:** en contingencia una caja no ve las ventas de las demás (ni lo que les fiaron o abonaron después de sus
últimos saldos), y las existencias pueden estar desfasadas. Cada
venta en contingencia queda marcada para que se vea en el corte y en la bitácora.

## Respaldos

- Copia diaria de la base en la caja principal (y otra al hacer el corte Z), con los últimos 30 días. Con el #329 (todavía no en
  `main`): de los últimos 7 días, todas; de antes, una por día; y un tope de espacio por carpeta
  ([instalación](instalacion.md#los-respaldos-de-la-base)).
- Se hace con la copia en línea de SQLite: no detiene la venta.
- La copia fuera de la tienda: **no existe todavía** (auditoría 2, A12-04, 2026-12-03). Era el plan: desde el piloto la caja
  principal la subiría a Backblaze B2, cifrada y con una llave que no puede borrar
  ([notas](notas.md#respaldo-fuera-de-la-tienda-y-aviso-de-apertura)), pero el piloto empezó sin ella. Hoy la copia diaria y
  la del corte quedan junto a la base, en el mismo disco (`respaldos`, en `TareasDeFondo.CarpetaRespaldos`; `Respaldos:Carpeta`
  la cambia, pero la instalación no la pone): si se daña el disco o se pierde la PC, se pierden juntas. Con el #329 (todavía no
  en `main`), `Respaldos:SegundaCarpeta` recibe una copia justo después de cada respaldo; el dueño eligió Google Drive (2026-12-03),
  pero nada sale de la tienda todavía.

## Cómo se arma

| Pieza | Qué cambia |
|---|---|
| `PapeleriaPos.Servicio` | Corre como servicio de Windows, escucha en la red, responde al descubrimiento, revisa la llave de cada caja, recibe la bandeja y hace los respaldos |
| `PapeleriaPos.Caja` | Configuración inicial (encontrar el servicio y pedir el alta); la base local va en `C:\ProgramData\PapeleriaPos\caja-local.db` |
| `PapeleriaPos.Interfaz` | `Contingencia` (latido, copia local, bandeja, diario del turno, saldos del crédito y la cuenta propia —lo fiado y abonado sin confirmar— en `AlmacenLocal`) y la franja; el cliente de la caja decide si va a la API o a la copia local |
| `instalacion/instalar-servicio.ps1` | Instalar y quitar el servicio de Windows (lo copia a `C:\Program Files\PapeleriaPos\Servicio` y lo registra desde ahí) y las reglas del firewall; pone `servicio.json` si no hay (va junto al servicio publicado) |
| `instalacion/instalar-caja.ps1` | Instalar y quitar la caja en `C:\Program Files\PapeleriaPos\Caja`, con su acceso para todos los usuarios (va junto a la caja publicada) |
| `instalacion/plantilla-servicio.json` | Cómo empieza la configuración de cada PC, `C:\ProgramData\PapeleriaPos\servicio.json`: sin ajustes, con lo que va ahí (el puente con eleventa) y lo que no (la clave). Va junto al servicio publicado |
| `instalacion/actualizar.ps1` | Actualizar el servicio y la caja de una PC con el paquete nuevo: respalda la base y los programas, cambia los programas y regresa sola si la versión nueva no arranca ([cómo](pruebas-en-tienda.md#actualizar-la-caja-2-del-piloto)) |
| `instalacion/armar-paquete.ps1` | Armar el paquete (`actualizar.ps1`, `servicio\` y `caja\`) con su versión; lo usan el «Instalador de prueba» y la prueba de los scripts (`.github/workflows/instalacion.yml`) |
| Datos nuevos | Caja: llave (solo su huella), equipo y alta. Venta, movimiento, corte, bitácora y abono: "en contingencia" (y "fuera de corte"); turno: "abierto en contingencia"; revisiones del crédito |

Se hace en dos partes: **parte 1,** servicio de Windows, cajas por la red, alta con llave y respaldos; **parte 2,**
contingencia (copia local, bandeja, latido, autorizaciones y corte sin servidor).

**Pruebas:** dos cajas en la misma PC (dos ventanas con su propia copia local) contra un servicio; se apaga el
servicio a media venta, se sigue vendiendo en las dos, se prende y se revisa que todo llegue una sola vez, con
folios, inventario y corte correctos.

## Decisiones de la revisión

| Pregunta | Respuesta | Efecto |
|---|---|---|
| Cajas | 3 cajas en la matriz (hoy son 2, la principal y la secundaria; se planea una 3.ª); la principal es otra PC (no la de desarrollo) | El servicio se instala en esa PC; las otras dos se dan de alta por la red |
| Autorizaciones sin servidor | Se permiten | Copia local de los PIN cifrados; marcadas "en contingencia" en la bitácora |
| Corte Z sin servidor | Se permite, con ticket | La caja cierra el turno e imprime el corte; se cuadra al volver |
| Respaldos | 30 días de historia | Copia diaria y al corte Z |
| Arranque de la PC | El cajero inicia sesión y abre el POS | Sin modo kiosco; el servicio sí arranca solo con la PC |
