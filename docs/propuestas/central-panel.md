# Central, 6.3: el panel mínimo de solo consulta (diseño)

> **Estado en `main` (`4ef59b99`):** todos los pasos de código y guiones del panel —**P1a** (#421), **P1b** (`016755b6`), **P2** (#430), **P3** (#433), **P4** (#432), **P5** (#431) y **P6** (#439 `4ef59b99`: `instalacion/central/*` + `InstalacionCentralTests.cs`)— ya están fusionados en `main`, junto con el simulador del central (#425). Solo resta el despliegue y la medición física en la VM ARM64 real de Oracle Cloud + NetBird + TLS y el encendido del paso 9 (`Central:Panel` sigue apagado de fábrica).
>
> **Documento original del diseño (2026-12-04).** Es la primera parte de la entrega 6.3 de
> [servidor-remoto.md](../servidor-remoto.md), la que [central-subida-y-cuadre.md](central-subida-y-cuadre.md) dejó fuera de
> la 6.1. Va contra el código de `main` de ese día (`8066aa5e`). **El dueño aprobó el diseño el mismo día**
> ([al final](#aprobado-por-el-dueño-2026-12-04)). Lo marcado **«decidido, por revisar»** es recomendación mía: aprobó el
> diseño completo, no cada punto por separado. Aquí no se enciende nada: el panel no se enciende antes de la «Compuerta del
> central».

## Qué entrega

Quien administra una sucursal abre una página desde fuera de la tienda, en su laptop o en su celular, y consulta lo que hoy
consulta en eleventa: lo vendido, los cortes y un producto con su existencia.

Es **solo consulta**: desde el panel no se cambia nada de ninguna tienda.

Por qué ahora. El dueño decidió el orden el 2026-12-04: primero el central, «para que se acostumbre a este» quien administra
la sucursal 2, y después el cambio en esa sucursal. La 6.1 encendida no le da a esa persona nada que abrir: recibe y cuadra.
Y el dueño ya había dicho que el central le hace falta por no tener acceso remoto a los registros de la sucursal 2.

Nada de esto toca la venta. El panel lee la copia que ya está en el central: si el central o el internet fallan, la tienda
ni se entera. Solo no hay panel mientras tanto.

## En una página

- **Tres consultas por sucursal:** Ventas, Cortes y Producto. Antes, un Inicio con las sucursales que esa persona puede ver.
- **Los datos salen de la réplica de cada sucursal,** abierta solo para leer. El panel nunca le pide nada a la tienda.
- **Las cuentas son las de la tienda:** el mismo código que arma los reportes del POS, corrido sobre la réplica. No se
  escribe una segunda cuenta.
- **Cada página dice qué tan al día está:** cuándo llegó lo último, hasta qué cambio y cómo salió el último cuadre.
- **Mientras una tienda cobre en eleventa,** Ventas enseña solo lo cobrado en el POS, y lo dice. Lo de eleventa entra
  cuando el puente lo traiga (el PR 2 del grupo 2E), sin contar nada dos veces
  ([abajo](#2-de-dónde-salen-los-datos-y-qué-tan-al-día-están)).
- **Se entra solo por NetBird y solo por `https://`,** con una cuenta propia del panel. No con el PIN de la tienda, que
  nunca sube.
- **Quién ve qué:** por cuenta y por sucursal, «Puede» o «No». Los costos y la ganancia, con su permiso aparte.
- **La sesión y el TLS los decide el grupo 2G.** Este documento le deja una propuesta concreta de sesión y le dice qué
  pide el panel del TLS.
- **Las pantallas de la caja no se reutilizan; sus cuentas sí.** Es lo que cambia del diseño aprobado
  ([abajo](#lo-que-cambia-respecto-a-lo-aprobado)).
- **Páginas de las de siempre:** se piden y llegan completas, sin una conexión viva con el servidor. Sirven igual en la
  laptop y en el celular.
- **Apagado de fábrica:** sin `Central:Panel` en la configuración del central, el panel no existe.
- **Depende de** el PR 2 del grupo 2E (lo cobrado en eleventa), de la «Compuerta del central», del diseño de 2G y del
  cuadre ([abajo](#de-qué-depende)).

## Lo que encontré en el código y cambia el diseño

1. **Las pantallas de hoy no se pueden apuntar a otra base.** Ninguna lee la base. Todas le piden los datos al servicio de
   la tienda por HTTP (`ClienteCaja`, `src/PapeleriaPos.Interfaz/ClienteCaja.cs`), con la llave de una caja y el
   `usuarioId` de quien entró con su PIN. Varias además imprimen (`IImpresora`). El central no tiene esas rutas, ni llaves
   de caja, ni PIN. Y se diseñaron solo para la ventana de la caja ([arquitectura.md](../arquitectura.md)), no para un
   celular.
2. **Lo que sí sirve tal cual son las cuentas.** Las clases que arman cada reporte solo piden un `PosDbContext`:
   `ReportesDeVentas`, `ReporteVentasPorPeriodo`, `VentasDeOtrosDias`, `HistorialDeCortes`, `RegistroCorteDelDia` y
   `RegistroCatalogo` (todas en `src/PapeleriaPos.Datos`). Ya hay un precedente: el cuadre corrió el corte del día sobre una
   réplica y salió igual que en la tienda, byte por byte ([central-cuadre.md](central-cuadre.md)).
3. **Casi todas piden un usuario de la tienda** y revisan su permiso por dentro (`ExigirParaVerAsync`). Las cuentas del
   panel no son usuarios de la tienda. El corte del día y la ficha del producto no lo piden: quien llama les dice si se
   enseñan costos. Las demás necesitan una entrada así.
4. **El buscador de la caja no sirve en el central.** `CatalogoEnMemoria` es un índice en memoria, uno por programa, atado a
   la base de la tienda, y aprende de `Busquedas`, que no sube. `RegistroCatalogo.BuscarAsync` busca directo en la base: ese
   sí sirve.
5. **Dos datos de la tienda no están en la réplica,** y los reportes cambian con ellos. Salen de la configuración de la PC
   de la tienda (`OpcionesEleventa`, en `src/PapeleriaPos.Servicio/LecturaEleventa.cs`):
   - **si corta en eleventa** (`CorteEnEleventa`): cambia el corte del día y los turnos. La tienda ya lo dice en cada
     cuadre (`piloto`, en el contrato), pero el central no lo guarda;
   - **si cobra en eleventa** (`Piloto`: con la lectura o el envío a eleventa prendidos): cambia los reportes de ventas.
     Ese no viaja.
6. **Una tienda sin movimiento no le habla al central.** `SubidaAlCentral` solo manda cuando hay algo que subir. «Lo último
   llegó hace dos horas» puede ser una tienda tranquila o una tienda sin internet: el central no puede distinguirlas.
7. **Entre un lote y el siguiente la réplica puede tener un ticket a medias:** sus renglones en un lote y la venta en el
   otro ([central-subida-y-cuadre.md](central-subida-y-cuadre.md), «Lo que aplica el central»). Dura segundos.
8. **Del historial de eleventa llega poco, y hoy los reportes no lo cuentan.** `VentasHistoricas` guarda el folio, la
   fecha, el total, si se canceló y los renglones. No guarda el cajero, la caja ni la forma de pago. Y cuando la tienda
   cobra en eleventa, los reportes de ventas lo dejan fuera y no comparan contra el año anterior (`ReportesDeVentas.cs`,
   `ReporteVentasPorPeriodo.cs`; decidido el 2026-10-22, por revisar): el historial es de toda la tienda y lo demás, solo
   de lo cobrado en el POS. Según lo planeado, en ese historial pondrá el PR 2 de 2E lo cobrado en eleventa.
9. **El central no tiene TLS propio y no acepta `Kestrel:Endpoints`** (`src/PapeleriaPos.Servicio/ModoCentral.cs`). Escucha
   donde diga `Central:Urls`, que admite varias direcciones.
10. **El historial nunca trae lo que cobró el POS.** La importación que lo trae a una base donde ya se vende
    (`ImportacionFinal`, en `src/PapeleriaPos.Herramientas/Eleventa`) reconoce los tickets que el POS mandó a eleventa
    (`LoQueMandoElPuente`) y no los trae. Se puede correr las veces que haga falta, y lo que ya estaba y resultó ser del
    POS, lo quita. Tiene sus pruebas (`ImportacionFinalTests`). Es la que el PR 2 de 2E reutilizaría
    ([auditoría 2](../auditorias/auditoria-2-informe.md), sección 8.3).

## Las decisiones

### 1. Lo que ve quien administra

*Decidido, por revisar.* Cuatro pantallas. Las tres de consulta son siempre de **una** sucursal.

| Pantalla | Qué enseña | Con qué se arma (ya existe) |
|---|---|---|
| **Inicio** | Las sucursales que esa cuenta puede ver, cada una con qué tan al día está. Con una sola, pasa directo a sus ventas de hoy | `central.db` y lo que guarda el cuadre |
| **Ventas** | Hoy, la semana, el mes y el año a la fecha, contra el año anterior; por forma de pago, por cajero y por departamento. Y de una fecha a otra: los tickets con folio, hora, caja, cajero y total, y cada ticket con sus renglones | `ReportesDeVentas`, `ReporteVentasPorPeriodo`, `VentasDeOtrosDias` |
| **Cortes** | El corte del día, de hoy o de otra fecha: ventas, cobros por forma de pago, entradas, salidas, devoluciones y cada turno. Y los turnos de un día con lo esperado, lo contado y la diferencia | `RegistroCorteDelDia`, `HistorialDeCortes` |
| **Producto** | Buscar por nombre o por código. De cada uno: su precio, su existencia en esa sucursal y sus últimos movimientos | `RegistroCatalogo` |

La ganancia, los costos y el margen solo salen con el permiso «Ver costos y ganancia» ([abajo](#3-el-acceso)).

**Por qué esas.**

- El reporte de ventas y el corte del día de toda la tienda son lo que hoy obliga a abrir eleventa
  ([auditoría 2](../auditorias/auditoria-2-informe.md), sección 8.2). Con la existencia, son lo que el dueño pidió del
  panel desde el principio: ventas, cortes y existencias ([servidor-remoto.md](../servidor-remoto.md)).
- Las tres ya tienen su cuenta hecha y probada en el POS. El corte del día es además la que el cuadre comprobará cada día
  contra la tienda.
- **Producto sirve en la sucursal 2 desde el primer día:** el puente lee de eleventa el catálogo y las existencias cada 5
  minutos, y eso sube al central. Sus ventas no: se cobran en eleventa
  ([abajo](#2-de-dónde-salen-los-datos-y-qué-tan-al-día-están)).
- **No hace falta preguntar qué más abrir:** el informe de la auditoría ya dice qué se usa de eleventa (sección 8.2). En
  el ensayo se enseñan estas tres consultas a quien administra y se anota lo que eche de menos. Lo siguiente sería «Bajos
  en inventario», porque los reportes de inventario de eleventa sí se usan.

**Cómo se maneja.** *Decidido:* la regla del dueño es que toda la interfaz se maneja sin mouse, y el panel la cumple.

- Cada consulta es una dirección: la sucursal, la fecha y lo buscado van en ella. Se puede guardar en favoritos, y «atrás»
  regresa a donde se estaba.
- **En la laptop, todo con teclado:** se llega a todo con Tab y Enter, el cursor empieza en lo primero que se usa (la fecha
  o el buscador) y «/» lleva al buscador. Sin teclas de función: en un navegador son del navegador (F5 recarga).
- **En el celular, con el dedo:** no tiene teclado. Una sola columna y renglones altos.
- Sin Excel y sin imprimir en esta versión.

### 2. De dónde salen los datos y qué tan al día están

**De la réplica de cada sucursal** (`sucursales/<id>/replica.db`), y de `central.db` para lo del propio central.

- **Solo lectura, y de verdad:** el panel abre la réplica en modo de solo lectura, por `ReplicasDelCentral`
  (`src/PapeleriaPos.Datos/Central/ReplicasDelCentral.cs`). Así una réplica dañada se dice en lugar de tronar, y las
  apartadas nunca se leen.
- **Una sola lectura por página,** para que todos sus números sean del mismo momento
  (`ReportesDeVentas.EnUnMismoMomentoAsync`, que ya usan los lotes y el cuadre). Leer no detiene al lote que llega a la vez.
- **«Hoy» es la hora del central** pasada a la hora de la tienda (`HoraMexico`). El central nunca usa el reloj de la tienda.
- **El mismo código de la tienda, por una entrada que la tienda no alcanza.** A cada reporte se le agrega una entrada sin
  usuario de la tienda: quien llama dice qué sucursal y si se enseñan costos (hallazgo 3). Esa entrada se salta
  `ExigirParaVerAsync`, así que ninguna ruta de la tienda debe poder usarla por descuido:
  - es `internal` de `PapeleriaPos.Datos`, y el servicio no ve lo `internal` de ese proyecto;
  - las únicas clases públicas que la llaman son las del panel, en `Datos/Central`, y piden un **pase** que solo se arma
    con una cuenta del panel y su permiso sobre esa sucursal, leídos de `central.db`. Una tienda no tiene `central.db`;
  - lo que hoy usa la caja no cambia, y una prueba revisa que cada ruta de la tienda siga pidiendo su permiso
    ([pruebas](#6-las-pruebas)).
- **Ventas de otros días tiene dos modos en la tienda** (`VentasDeOtrosDias`): con «Ver reportes de ventas», las de todos;
  sin él, solo las que cobró quien pregunta. El panel usa siempre el de todos: «Ver la sucursal» es ver sus ventas
  completas, y una cuenta del panel no es un cajero con ventas propias.
- **Lo que la réplica no dice, lo dice la tienda** (hallazgo 5). Con cada cuadre la tienda ya manda si corta en eleventa,
  y el central lo guardará (P2). Este diseño pide un dato más en ese resumen: si cobra en eleventa. Es opcional, para que
  una tienda con una versión anterior siga cuadrando; si no viene, el panel cuenta como si cobrara en eleventa. Sin ningún
  cuadre todavía, las consultas de esa sucursal no se abren: Inicio dice «todavía no ha terminado de subir».

**Qué tan al día está.** *Decidido, por revisar.* Una franja arriba de cada página, con tres datos:

| Dato | De dónde sale |
|---|---|
| Cuándo llegó lo último, y hace cuánto | `__Recibido.RecibidoUtc` de la réplica, con la hora del central |
| Hasta qué cambio (el número, en letra chica) | `__Recibido.Hasta` y la época |
| El último cuadre: cuándo y cómo salió | Lo que guarda el paso 6b (`CuadreDelCentral.EstadoAsync`, todavía sin fusionar) |

Lo que dice, con ejemplos inventados:

| Cómo va | Lo que dice la franja |
|---|---|
| Al día y cuadrada | «Sucursal 2 · Lo último llegó hoy 10:39 (hace 3 min) · Cuadre: hoy 10:02, igual a la tienda» |
| Lleva rato sin recibir | «Lo último llegó hoy 08:15 (hace 2 h 24 min). Si la tienda está abierta, puede estar sin internet. Lo que ves llega hasta esa hora» |
| Copia nueva, sin cuadre | «La tienda está subiendo todo otra vez desde hoy 09:50. Los números pueden estar incompletos» |
| El cuadre no coincide | «Cuadre: hoy 10:02, no coincide en Ventas y Cobros. Los totales pueden no ser los de la tienda» |
| Versiones distintas | «Cuadre en espera: la tienda y el central tienen versiones distintas. El último igual: ayer 19:40» |
| Falta actualizar el central | «La tienda mandó algo que este central todavía no entiende. Lo que ves llega hasta ayer 19:40» |
| Enlazada, sin subir nada | «Todavía no ha subido nada» |
| Primera subida, sin ningún cuadre | «Todavía no ha terminado de subir». Sus consultas no se abren |
| Réplica dañada | «No se puede leer la copia de esta sucursal. Avísale al dueño» |

Junto al total de hoy va además la hora: «Vendido hoy, hasta las 10:39».

**Lo que la franja no puede saber.** Si una tienda no manda nada, no se sabe si es porque no hay movimiento o porque no
tiene internet (hallazgo 6). Por eso la franja dice hasta cuándo llega lo que se ve y no dice «al día» sin más. Quien avisa
de una tienda que no sube en horario es el latido (paso 8 de la 6.1), no el panel.

**Lo cobrado en eleventa.** *Decidido, por revisar.* Hoy las dos tiendas cobran en eleventa. En la matriz, el POS cobra en
su caja del piloto y manda cada venta a eleventa; lo demás se cobra en eleventa. En la sucursal 2 se cobra todo en
eleventa. Lo que el POS no cobró no está en su base, y entonces tampoco en el central.

Son tres reglas, cada una con su dueño:

| Regla | A quién le toca | Su prueba |
|---|---|---|
| **Nada se cuenta dos veces:** el historial nunca trae un ticket que cobró el POS | A 2E, en su PR 2. La regla ya existe en la importación que reutilizaría (hallazgo 10) | Las de `ImportacionFinalTests` (lo del POS no se trae; repetirla no duplica nada), que deben seguir pasando con la lectura poco a poco. Y la de P4 ([pruebas](#6-las-pruebas)) |
| **Desde cuándo y hasta cuándo llega lo de eleventa:** una marca, en una tabla que suba, con las dos orillas: el día desde el que el historial está completo y la hora hasta la que llega, sin huecos en medio | A 2E, en su PR 2. Este diseño se la pide | Con el puente apagado o fallando, la segunda orilla no avanza. La primera es el día más viejo que se trajo completo |
| **Contar el historial o no:** el panel no lo decide con el «piloto» de la tienda. Lo decide con dos datos: si la tienda cobra en eleventa y si hay marca | A P4, aquí | La de P4 |

Cómo cuenta el panel:

| La tienda | Qué cuenta Ventas | Qué dice la página |
|---|---|---|
| No cobra en eleventa | Lo del POS más el historial, como la tienda | Nada |
| Cobra en eleventa y el puente trae sus ventas (hay marca) | Lo del POS más el historial. Compara contra el año anterior solo si ese periodo cae entero dentro de la marca | «Lo cobrado en eleventa llega hasta hoy 10:35. De eso no se sabe quién cobró ni cómo se pagó». Y si no compara: «Sin comparar: lo de eleventa de hace un año no está completo» |
| Cobra en eleventa y el puente no las trae (sin marca) | Solo lo del POS, sin el historial y sin comparar contra el año anterior, como el reporte de la tienda hoy | «Solo lo cobrado en el POS. Lo cobrado en eleventa todavía no llega» |

En el segundo caso el panel enseña más que la pantalla de la tienda, que sigue siendo solo de lo cobrado en el POS
mientras 2E no decida otra cosa. Es la misma cuenta, con el historial contado.

**Comparar contra el año anterior pide las dos orillas** (nota de la revisión). Saber hasta cuándo llega el historial no
basta: si empieza a mitad del año pasado, un mes anterior a ese inicio se compararía contra casi nada y parecería que la
tienda vendió mucho más. Por eso la marca dice también desde cuándo está completo. Si el periodo de hace un año empieza
antes de esa primera orilla, P4 no compara y la página lo dice. Si la marca llega sin la primera orilla, P4 no compara
nada.

Lo que se ve en cada tienda:

| Pantalla | El primer día | Con el PR 2 de 2E |
|---|---|---|
| **Ventas, matriz** | Solo lo que cobró el POS, con su cajero y su forma de pago | Toda la tienda. Lo de eleventa suma en el total, por hora, por departamento y en lo más vendido. No sale por cajero ni por forma de pago, y sus tickets no se listan: se dice cuántos son y cuánto suman |
| **Ventas, sucursal 2** | Vacía | Lo cobrado en eleventa, con ese mismo detalle |
| **Cortes, matriz** | El corte del día con lo del POS. Si la tienda corta en eleventa, sus turnos dicen «Corte en eleventa»: lo contado y la diferencia están allá | Lo mismo, más lo que ese PR le agregue al corte del día de la tienda (A9-56): el panel usa esa misma cuenta |
| **Cortes, sucursal 2** | Vacío | Lo que ese PR le agregue al corte del día. Los cortes de eleventa no vienen |
| **Producto, las dos** | Completo: el catálogo, los precios y las existencias, que el POS lee de eleventa cada 5 minutos | Igual |

Cuando una tienda deje eleventa, lo nuevo sale completo: cajero, forma de pago y cortes. De aquí sale la
[pregunta para el dueño](#pregunta-para-el-dueño).

### 3. El acceso

**Solo por NetBird.** Ya es así: el central escucha solo en su dirección de NetBird y no abre ningún puerto a internet
(`ModoCentral.RevisarUrls`). Quien abra el panel necesita NetBird en su laptop o su celular, y que el dueño lo agregue a la
red. El plan gratis de NetBird admite hasta 5 usuarios y 100 equipos, a 0 euros (su página de precios y su documentación,
consultadas el 2026-12-04; ninguna de las dos dice nada, ni a favor ni en contra, sobre usarlo en un negocio). Con el dueño
y quien administra la sucursal 2 van dos usuarios.

**Sin HTTP en claro.** *Decidido, por revisar con el diseño de 2G.*

- El panel contesta solo por `https://`, en un puerto propio (por ejemplo `https://100.64.0.10:5443`).
- Por el puerto de los lotes, que va por `http://` dentro de NetBird y ya está aprobado, el panel no existe: contesta «no
  encontrado».
- Con el panel encendido y sin una dirección `https://`, el central no arranca y dice por qué.

**El TLS: el que diseñe 2G.** Este documento no lo diseña. Le pide una cosa que 2G no tenía en su lista: **el navegador**.
Un certificado propio «fijado» sirve para la caja y la app, que son programas nuestros y saben cuál esperar. Un navegador
no se fija: o confía en el certificado o enseña una advertencia, y nadie debe acostumbrarse a pasar advertencias. Hay dos
formas de que confíe:

| Forma | Qué pide | Lo malo |
|---|---|---|
| Un certificado propio del central, instalado una vez en cada aparato | Un paso en cada laptop y cada celular que abra el panel | Con un aparato nuevo, el paso otra vez |
| Un certificado público para un nombre que apunte a la dirección de NetBird | Un nombre (un dominio) y que se renueve solo, varias veces al año, contra un servicio de fuera | Si la renovación falla, el panel sale con advertencia hasta que alguien técnico lo arregle. El nombre queda en listas públicas |

*Decidido, por revisar con 2G:* la primera.

- La segunda pide un dominio: comprarlo, y el dueño no quiere compras, o depender de uno prestado por un servicio de
  fuera.
- Cada aparato ya necesita que alguien le instale NetBird: el certificado se instala en esa misma sentada.
- Un certificado propio es además una de las dos formas que 2G va a estudiar, y no depende de nadie de fuera.

Ese certificado debe servir **solo** para la dirección del central, para que instalarlo en un celular personal no le dé
poder sobre ninguna otra página.

Descartado: el proxy de NetBird. Está en beta y está hecho para publicar un servicio hacia internet. Aun en su modo solo
para la red, la conexión cifrada termina en el proxy, no en el central (su documentación, consultada el 2026-12-04).

**La sesión.** *Propuesta concreta; 2G la confirma o la cambia.* La autenticación por cookie del propio ASP.NET, sin
escribir una propia:

- la cookie solo viaja por `https://`, la página no la puede leer y no sale en peticiones que nacen en otra página
  (`Secure`, `HttpOnly`, `SameSite=Strict`);
- vence a los 30 minutos sin uso y, aunque se use, a las 12 horas;
- cada sesión es un renglón en `central.db`. En cada página el central revisa que ese renglón siga ahí, que la cuenta siga
  activa y qué puede ver. Lo que diga la petición sobre quién es no cuenta;
- se cierra desde el central, con `central-cuenta`;
- las llaves con que ASP.NET cifra la cookie se guardan en la carpeta del central, solo para su usuario. Si se pierden,
  todos vuelven a entrar y no pasa nada más.

**Los formularios.** *Decidido, por revisar.* El panel tiene tres envíos: entrar, poner o cambiar la contraseña y salir.

- Los tres van por POST y llevan la ficha contra peticiones de otra página, la del propio ASP.NET. Salir también: una
  liga no le cierra la sesión a nadie.
- Las consultas solo leen (GET) y no cambian nada.
- Toda respuesta del panel lleva sus cabeceras: `Content-Security-Policy` solo con lo propio y sin marcos
  (`default-src 'self'; frame-ancestors 'none'`), `Referrer-Policy: no-referrer`, `X-Content-Type-Options: nosniff` y
  `Cache-Control: no-store`.
- Por eso las páginas no llevan programas ni estilos escritos dentro: van en archivos del propio panel.

**Cuentas propias del panel, en `central.db`.** *Decidido, por revisar.*

- No se entra con el PIN de la tienda: el PIN nunca sube (decisión del dueño), y un PIN es poco para algo que se abre desde
  fuera de la tienda.
- Cada cuenta tiene un nombre y una contraseña de 10 caracteres o más.
- Se crean en la máquina del central con `central-cuenta`, como `central-codigo`. Da una contraseña de un solo uso, y la
  persona pone la suya la primera vez que entra. Es lo único que se escribe desde el panel.
- Cinco intentos fallidos: 15 minutos de espera, por cuenta y por dirección, y un aviso en `central-avisos`. El aviso no
  repite lo tecleado: ni la contraseña ni el nombre de una cuenta que no existe (ahí a veces se teclea la contraseña).
  Dice cuántos fueron, desde qué dirección y, si la cuenta existe, cuál.
- **Sin confianza local,** como el resto del central: también desde la misma máquina pide entrar.

**La contraseña.** *Decidido, por revisar.*

- **Cómo se guarda:** como el PIN de la tienda (`src/PapeleriaPos.Nucleo/Usuarios/Pin.cs`), con PBKDF2-HMAC-SHA256 y una
  sal por cuenta, pero con 600,000 vueltas en lugar de 100,000. Es lo que pide OWASP para ese algoritmo (su guía para
  guardar contraseñas, consultada el 2026-12-04; antes que él prefiere Argon2id). Se queda PBKDF2 porque ya viene en .NET
  y es el del PIN: no agrega ninguna dependencia.
- **Cómo se compara:** en tiempo constante, como el PIN. Y con la misma respuesta y el mismo trabajo exista o no la
  cuenta: «Nombre o contraseña incorrectos», y para una cuenta que no existe se hace la misma cuenta contra una huella de
  relleno.
- **La de un solo uso** se enseña una sola vez, en la consola. Vence a las 72 horas y solo sirve para poner la propia.
- **Cambiarla** cierra las demás sesiones de esa cuenta.
- **Olvidarla** se arregla con `central-cuenta` otra vez, que da otra de un solo uso. Eso pide entrar a la máquina del
  central: lo hace el dueño o quien lo ayude, no quien administra. No hay «olvidé mi contraseña» por correo
  ([riesgos](#7-los-riesgos)).

**Quién ve qué: «Puede» o «No».** Por cuenta y por sucursal, dos permisos, como el grupo «Reportes» de la tienda:

| Permiso | Con «Puede» | De fábrica |
|---|---|---|
| Ver la sucursal | Sus ventas, sus cortes y sus productos | No |
| Ver costos y ganancia | Además, el costo, la utilidad y el margen | No |

- No hay «con autorización»: o puede o no puede.
- Se cambian con `central-cuenta`. El dueño dijo que los permisos del encargado se configuran cuando haga falta: por eso
  son un ajuste y no una pregunta.
- Una sucursal que la cuenta no puede ver no existe para ella: no sale en Inicio y su dirección contesta «no encontrado».
- **Los permisos no salen de los usuarios que sube la tienda.** Así ninguna tienda decide quién ve qué en el central, que
  no confía en lo que le mandan.

**Queda rastro de cada entrada** en `central.db`: qué cuenta, cuándo y desde qué dirección de NetBird. Sirve para saber si
entró alguien que no debía, y para saber si quien administra de verdad lo está usando, que es la meta. Se guarda 90 días,
como los cuadres: el central quita lo más viejo cada vez que anota una entrada.

### 4. Lo que no entra en la primera versión

- **Cambiar algo de la tienda:** precios, productos, departamentos, usuarios o permisos. Es la 6.2.
- **Sumar o comparar las dos sucursales.** Cada página es de una.
- **Los reportes de inventario:** bajos en inventario, lo que vale el inventario y los movimientos por periodo. Son los
  primeros candidatos para después.
- **Los tickets de eleventa, uno por uno.** Del historial se dice cuántos son y cuánto suman.
- «Olvidé mi contraseña» desde el panel: se repone en la consola del central.
- La bitácora, los clientes y su crédito, las impresiones, las compras y los conteos.
- Excel, imprimir y las fotos de los productos.
- **Lo que ya se hace en la consola del central se queda ahí:** los avisos (`central-avisos`), las réplicas apartadas
  (`central-apartadas`), el código de enlace (`central-codigo`) y las cuentas del panel. De los avisos, el panel solo dice
  cómo salió el último cuadre.
- Entrar sin NetBird: el dominio y la llave de acceso (*passkey*) quedan para después, como ya estaba decidido.
- Avisos al celular o por correo. Telegram sigue en pausa.
- **Que la tienda dé señal aunque no venda.** Cerraría la duda del hallazgo 6. El contrato ya lo permite (un lote sin
  filas), pero toca el trabajador de la tienda. Si en el ensayo la duda estorba, es un paso chico aparte.
- Resúmenes guardados por día. Son el plan B si las consultas salen lentas ([riesgos](#7-los-riesgos)).
- La app Android no cambia.

### 5. Los pasos

**El dueño ya aprobó este diseño** (2026-12-04). Cada paso es un PR chico que deja `main` funcionando y actualiza este
documento, con las esperas de la tabla. Ninguno enciende nada: `Central:Panel` viene apagado.

| Paso | Qué trae | Archivos | Espera a |
|---|---|---|---|
| P1a · Las cuentas | El interruptor `Central:Panel`, apagado de fábrica; las cuentas con su contraseña, los permisos por sucursal, el pase, la tabla del rastro y `central-cuenta` | Nuevos: `Datos/Central/CuentasDelPanel.cs`, `Servicio/Central/CuentasEnLaConsola.cs`. Cambian: `CentralDbContext.cs` y una migración de `central.db`, `ModoCentral.cs` (el interruptor), `Program.cs` (el verbo), `ModoCentralTests.cs` | El 6b en `main`. **No espera a 2G** |
| P1b · La entrada | Entrar, poner la contraseña y salir; la sesión, exigir `https://`, la ficha de los formularios y las cabeceras | Nuevos: la carpeta `Servicio/Central/Panel/` (lo que registra el panel, `Entrada.razor`, `Contrasena.razor`, la plantilla y su hoja de estilos). Cambian: `CuentasDelPanel.cs`, `CentralDbContext.cs` y su migración (las sesiones), `ModoCentral.cs`, `ModoCentralTests.cs` | P1a; el diseño de 2G aprobado |
| P2 · Inicio y qué tan al día | La lista de sucursales, la franja y la lectura de solo lectura con sus topes. Guardar lo que la tienda dice de sí en cada cuadre: si corta y si cobra en eleventa | Nuevos: `Datos/Central/LecturaDeReplicas.cs`, `Datos/Central/QueTanAlDia.cs`, `Panel/Inicio.razor`, `Panel/AlDia.razor`. Cambian: `ReplicasDelCentral.cs` (abrir solo para leer), `CuadreDelCentral.cs`, `CentralDbContext.cs` y su migración | P1b |
| P3 · Cortes | El corte del día y los turnos de un día | Nuevos: `Datos/Central/CortesDelPanel.cs`, `Panel/CorteDelDia.razor`, `Panel/Cortes.razor`. Cambia: `HistorialDeCortes.cs` (una entrada `internal` más) | P2 |
| P4 · Ventas | Los periodos, de una fecha a otra y el ticket. Contar el historial o no, con su letrero | Nuevos: `Datos/Central/VentasDelPanel.cs`, `Panel/Ventas.razor`, `Panel/VentasPorPeriodo.razor`, `Panel/Ticket.razor`. Cambian: `ReportesDeVentas.cs`, `ReporteVentasPorPeriodo.cs`, `VentasDeOtrosDias.cs` (una entrada `internal` más en cada uno) | P2 |
| P5 · Producto | Buscar y la ficha con su existencia | Nuevos: `Datos/Central/ProductosDelPanel.cs`, `Panel/Productos.razor`, `Panel/Producto.razor`. No cambia nada | P2 |
| P6 · Para encender | El certificado y el puerto en el guion del central, la publicación `linux-arm64` con los archivos del panel, hojas para administración y contraseña, y lo medido en la máquina de verdad | **Fusionado en #439 (`4ef59b99`):** `instalacion/central/` (`instalar-central.sh`, `papeleria-central-ctl`, `actualizar-central.sh`, `restaurar-central.sh`, `vigilar-central.sh`, `papeleria-central.service`, `central.env.plantilla`, `litestream.yml.plantilla`, `hoja-administracion.md`, `reponer-contrasena.md`, `README.md`) + `InstalacionCentralTests.cs` | Listo en `main`; falta despliegue y medición en VM real (paso 9) |

P3, P4 y P5 no comparten archivos: pueden ir a la par.

**Para no esperar a 2G más de lo necesario.** Solo P1b depende de su diseño. Lo que P2 a P5 traen en `Datos` (la lectura,
la franja y las entradas de los reportes, con sus pruebas) tampoco lo espera: si ese diseño se tarda, esos pasos se parten
igual que P1 y solo sus páginas esperan.

**Los archivos de paso:**

| Archivo | ¿Lo toca el panel? |
|---|---|
| `Program.cs` | Sí, en P1a: un renglón para el verbo `central-cuenta`. Lo demás del panel se registra en `ModoCentral` |
| `Permisos.cs` | No. Los permisos del panel no son acciones de la tienda: viven en `central.db` |
| `ModoCentral.cs` | Sí, en P1a (el interruptor) y en P1b (registrar y mapear el panel solo con `Central:Panel`, y exigir `https://`). El 6b también lo toca: P1a va después |
| `ApiCentral.cs` | No. El panel no agrega rutas a la API de las tiendas, y el tope de intentos de entrada va en su propio archivo |
| `CentralDbContext.cs` | Sí, en P1a (cuentas, permisos por sucursal y rastro), en P1b (sesiones) y en P2 (lo que la tienda dice en cada cuadre), cada uno con su migración |

Además, P3 y P4 tocan clases de los reportes de la tienda, y P2 toca `CuadreDelCentral.cs` y `ReplicasDelCentral.cs`. No
son de paso, pero la ola 2 tiene grupos en esa zona (2C, el reporte por cajero; 2D, el corte del día) y el cuadre sigue en
construcción (el 6f también cambia `ReplicasDelCentral.cs`): avisar antes a quien coordina. `RegistroCorteDelDia.cs` y
`RegistroCatalogo.cs` no se tocan.

El dato «cobra en eleventa» se le pide al paso 6c del cuadre, que es el que arma el resumen en la tienda y todavía no se
programa. Si el 6c ya salió cuando llegue P2, P2 lo agrega: un campo opcional en `ContratoDelCuadre.cs` y un renglón en
`SubidaAlCentral.cs`, que el diseño del cuadre trata como de paso. Si para entonces el cuadre ya guarda lo que la tienda
dice, P2 no lo repite.

### 6. Las pruebas

Todas con datos inventados: la base ficticia del repositorio, subida completa a una réplica con `CentralDePrueba`
(`tests/PapeleriaPos.Pruebas/Datos/CentralDePrueba.cs`), y el reloj fijo.

- **P1a, las cuentas.**
  - `central.db` pasa de la migración anterior a la nueva sin perder nada.
  - `central-cuenta` en una tienda no hace nada, como los otros verbos del central.
  - La huella guardada lleva su sal y sus vueltas: dos cuentas con la misma contraseña no guardan lo mismo.
  - Revisar una contraseña hace el mismo trabajo con una cuenta que existe y con una que no (la prueba cuenta el
    trabajo, no el reloj).
  - La contraseña de un solo uso se enseña una vez, vence a las 72 horas y solo sirve para poner la propia.
  - Los permisos vienen en «No». Sin «Ver la sucursal» no se arma el pase de esa sucursal.
  - El rastro se recorta a los 90 días.
  - Ni la contraseña ni su huella aparecen en ningún registro. En la consola, solo la de un solo uso y una vez.
- **P1b, la entrada.**
  - Sin `Central:Panel` no hay ninguna ruta del panel.
  - Con el panel y sin `https://`, el central no arranca. Por el puerto de los lotes, el panel no existe.
  - Sin sesión, toda página manda a la entrada, también desde la misma máquina.
  - Una cuenta que no existe y una contraseña mala reciben la misma respuesta.
  - Cinco contraseñas malas: espera y aviso. El aviso no trae lo tecleado.
  - La sesión vence a los 30 minutos sin uso y a las 12 horas, con el reloj fijo.
  - Una cuenta apagada deja de entrar en la siguiente página. Una sesión cerrada desde el central, también.
  - Cambiar la contraseña cierra las otras sesiones de esa cuenta.
  - Un envío sin su ficha se rechaza: entrar, cambiar la contraseña y salir. Pedir la salida con una liga no cierra nada.
  - La cookie sale con `Secure`, `HttpOnly` y `SameSite=Strict`.
  - Toda respuesta del panel lleva sus cabeceras: la prueba recorre todas sus rutas.
  - Ni la contraseña ni la sesión aparecen en ningún registro.
  - Ninguna página se guarda en el navegador.
- **P2, qué tan al día.**
  - Cada renglón de la tabla de la franja, uno por uno.
  - Una cuenta ve solo sus sucursales, y la dirección de otra contesta «no encontrado».
  - Leer no cambia la réplica: el archivo queda igual byte por byte.
  - Un lote que llega a media lectura no espera.
  - Una consulta lenta se corta en su tope.
  - Una réplica apartada nunca se lee.
  - El central guarda lo que la tienda dice en cada cuadre. Una tienda que no manda si cobra en eleventa cuadra igual.
- **P3, P4 y P5, cada consulta.**
  - El panel da los mismos números que la consulta de la tienda sobre la base original, para el mismo día y el mismo
    periodo.
  - La entrada nueva de cada reporte da lo mismo que la de siempre.
  - **La entrada nueva no se alcanza desde la tienda:** no es pública (la prueba lo mira en el ensamblado) y sin un pase
    no hay consulta.
  - **Cada ruta de la tienda sigue pidiendo su permiso:** una prueba recorre las de `ApiReportes.cs` y `ApiOtrosDias.cs`
    con un cajero sin «Ver reportes de ventas». Los reportes le contestan «sin permiso» y las ventas de otros días le
    enseñan solo las suyas, como hoy.
  - Sin «Ver costos y ganancia», ningún costo ni utilidad aparece en la página (la prueba busca el número).
  - Con «corta en eleventa» y sin él; un día sin ventas; la medianoche y el cambio de año.
  - **Lo cobrado en eleventa (P4).** Una tienda que cobra en el POS y en eleventa, con el historial puesto por la misma
    importación que usaría el PR 2 de 2E, subida a una réplica:
    - el total del día es la suma de todos los tickets de ese día, y cada folio cuenta una sola vez;
    - sin la marca de lectura, el historial no se suma y la página dice «Solo lo cobrado en el POS»;
    - con el historial empezando a medio año: un periodo cuyo año anterior empieza antes de la primera orilla de la marca
      no se compara y la página lo dice; uno que cae entero dentro de la marca sí se compara;
    - con la marca sin su primera orilla, no se compara ninguno;
    - si el dato «cobra en eleventa» no viene, igual;
    - una tienda que no cobra en eleventa suma el historial, sin letrero.
  - Un ticket de otra sucursal contesta «no encontrado».
  - Buscar por nombre y por código, con un tope de resultados; lo buscado no va al registro.
  - El canario del documento (`CanarioDelDocumentoTests`) no aparece en ninguna página.
- **El teclado.** En cada página, el orden de Tab y dónde empieza el cursor. En el PR, capturas en ancho de laptop y de
  celular.
- **Carga.** Cada página con el año ficticio dentro de la suite, con un tope holgado. La medida que cuenta es la de P6, en
  la máquina de verdad.

### 7. Los riesgos

**Privacidad de lo que se enseña.**

- **Es una puerta nueva a todo lo vendido de las dos tiendas.** La cierran cuatro cosas: solo NetBird, solo `https://`, una
  cuenta con contraseña y que viene apagada. Y no tiene ninguna ruta que cambie datos de una tienda.
- **Lo que no puede enseñar porque no está en el central:** los PIN, las llaves de las cajas, las miniaturas y el nombre de
  los documentos de las impresiones.
- **Lo que sí está y esta versión no enseña:** los clientes y su crédito, y el nombre de la PC y el usuario de Windows de
  cada impresión. El ticket no dice de qué cliente es.
- **Lo que sí enseña:** importes, productos y el nombre de cada cajero, con sus faltantes y sobrantes. Los costos y la
  ganancia, solo con su permiso.
- **Un celular perdido o prestado.** La sesión vence sola, las páginas no se guardan en el navegador, y el dueño apaga la
  cuenta y quita el aparato de NetBird.
- **Lo que queda escrito.** El registro del central no lleva importes, ni lo que se buscó, ni la contraseña.
- **Nada sale a terceros:** el panel no carga nada de fuera (ni letras ni programas de otras páginas).
- El repositorio es público: los ejemplos y los datos de las pruebas son inventados.

**Leer como de ahora algo viejo.** Es el riesgo propio de un panel a distancia. La franja va en todas las páginas y el
total de hoy lleva su hora ([arriba](#2-de-dónde-salen-los-datos-y-qué-tan-al-día-están)). Lo que no puede saber, lo dice.

**La carga en un servidor chico ARM.** Del panel **no se ha medido nada**: ni las consultas de ventas sobre una réplica ni
la máquina de verdad.

- Lo único medido es el corte del día, en la PC de desarrollo y con datos ficticios: sobre una réplica, 0.9 s los 8 días
  con 20,580 tickets en un solo día, que es el peor caso; sobre una base de tienda chica, 0.2 s los 8 días con 118 tickets
  ([central-cuadre.md](central-cuadre.md), «Lo medido»).
- El servidor será más lento que esa PC. Por eso hay topes desde el principio, *decididos, por revisar con lo medido:* dos
  consultas del panel a la vez (las demás esperan), 15 segundos por consulta, y listas de 50 en 50.
- Las páginas no guardan nada por persona en la memoria del servidor: no hay conexión viva.
- Entrar cuesta 600,000 vueltas a propósito. Cuánto tarda eso en el servidor chico se mide en P6. El tope de intentos
  evita que alguien lo use para cargarlo.
- Leer no detiene a los lotes ni al cuadre. Una lectura larga sí retrasa que la réplica vacíe su archivo de cambios
  pendientes (el WAL), y con él la copia de Litestream: por eso el tope de tiempo.
- **Meta:** cada página en menos de 2 segundos en la máquina de verdad, con el año ficticio. Se mide en P6, antes de
  encender. Si alguna no llega, el plan B son resúmenes guardados por día.

**Versiones distintas.** El central se actualiza primero y arma los reportes con su versión del programa. Si la tienda va
atrás, un número puede no ser el que ella ve en su pantalla. La franja lo dice («versiones distintas»).

**Las dos tiendas, incompletas mientras cobren en eleventa.** No solo la sucursal 2:

- **En la matriz,** el primer día Ventas enseña solo lo cobrado en el POS. Leído sin su letrero, parecería lo de toda la
  tienda, y es menos.
- **En la sucursal 2,** Ventas y Cortes salen vacías. Sin su letrero, parecería que el panel no sirve.
- Por eso el letrero va en la página y no en una nota aparte, y por eso recomiendo no enseñarle el panel a quien
  administra hasta que lo de eleventa llegue ([pregunta](#pregunta-para-el-dueño)).

**Contar dos veces.** Si el historial trajera un ticket que el POS también cobró, el panel lo sumaría dos veces y nada en
el central lo avisaría. La defensa está en la tienda, en la importación (hallazgo 10), y en la prueba de P4.

**Dos entradas a la misma cuenta.** La entrada nueva de cada reporte no debe apartarse de la de siempre: una prueba las
compara.

**Si NetBird se cae,** no hay panel mientras tanto. La tienda no se entera.

**Una contraseña olvidada pide a alguien técnico.** Reponerla es entrar a la máquina del central y correr
`central-cuenta`. Quien administra no puede hacerlo por su cuenta, y eso es de lo que la compuerta revisa: que las cosas se
recuperen sin personal calificado. Lo que lo baja: la hoja de P6 con los pasos exactos para el dueño. Y mientras tanto la
tienda no pierde nada: solo no hay panel para esa cuenta.

**Sobre la auditoría 2.** El panel no agrega ninguna ruta que reciba un `usuarioId` (A6-10): quién es sale de la sesión.
No viaja nada nuevo por la red de la tienda (A6-12). Y no hay nada que se permita solo por venir de la misma máquina
(A6-17).

## De qué depende

1. **La sucursal 2 cobra en eleventa, así que sus ventas solo existen en el POS (y suben al central) con el PR 2 del grupo
   2E** del itinerario de corrección de la auditoría 2, que está fuera del repositorio. Sin ese PR, el panel no ve las
   ventas de la sucursal 2, y de la matriz ve solo lo cobrado en el POS. De ese PR el panel necesita dos cosas: que
   reutilice la importación que no trae lo del POS (hallazgo 10) y que deje la marca de desde cuándo y hasta cuándo está
   completo lo leído ([arriba](#2-de-dónde-salen-los-datos-y-qué-tan-al-día-están)). Con él llega lo que guarda el historial
   (hallazgo 8): folio, fecha, total y renglones. No llegan el cajero, la caja ni la forma de pago, ni los cortes de
   eleventa.
2. **El panel no se enciende antes de la «Compuerta del central»** de ese itinerario. Programar sus pasos no enciende
   nada.
3. **El diseño de 2G, aprobado,** antes de P1b: la sesión y el TLS los decide ese grupo. P1a no lo espera. Ese diseño se
   aprobó y entró a `main` el mismo 2026-12-04 ([sesion-y-tls.md](sesion-y-tls.md), «El navegador»): confirma la sesión
   propuesta aquí y dice cómo se hace el certificado. Donde este documento dice «lo que diseñe 2G», es ese.
4. **El camino del central:** el 6b en `main` antes de P1a (comparten archivos, y la franja usa lo que guarda), el 6c para
   el dato «cobra en eleventa», el paso 8 para medir y para P6, y el paso 9 para encender.
5. **En la sucursal 2,** un instalador nuevo: la versión que tiene es de antes del central.

## Lo que cambia respecto a lo aprobado

Para que no pase sin verse:

- [central-subida-y-cuadre.md](central-subida-y-cuadre.md) decía que «el panel de la 6.3 reutiliza las pantallas de hoy
  apuntando a otra base». No se puede (hallazgo 1). Se reutilizan las cuentas, con páginas nuevas y más sencillas.
- Ese documento dice que el código de enlace se generará desde el panel y que los avisos se verán en él. En esta primera
  versión siguen en la consola.
- [servidor-remoto.md](../servidor-remoto.md) pone en la 6.3 también la bitácora y los precios. Aquí no entran.
- El resumen del cuadre llevaría un dato más, opcional: si la tienda cobra en eleventa.

La frase de `central-subida-y-cuadre.md` ya se corrigió en este mismo PR, al aprobarse, junto con las ligas
([abajo](#para-enlazar-este-documento)). Los otros tres puntos no cambian esos documentos: quedan dichos aquí.

## Pregunta para el dueño

Busqué primero en los documentos y en las respuestas del 30 de noviembre, del 3 y del 4 de diciembre. Lo ya contestado no
se pregunta:

- que se entra solo por NetBird, que `https://` está bien, que el PIN y las miniaturas no suben, y que los permisos son
  «Puede» o «No» y se configuran cuando haga falta;
- que toda la interfaz se maneja sin mouse: por eso el panel va con teclado en la laptop;
- que no hay compras: por eso el certificado propio y no un dominio;
- qué se usa de eleventa: lo dice la sección 8.2 del informe de la auditoría.

Queda una. El dueño aprobó el diseño completo sin contestarla aparte: queda lo recomendado, **decidido, por revisar**.

**Mientras una tienda cobre en eleventa, de lo cobrado allá el panel enseñará cuánto se vendió, pero no quién cobró, cómo
se pagó ni sus cortes. ¿Basta con eso?**

- Con el PR 2 de 2E llega cada ticket de eleventa con su total y sus renglones. Alcanza para lo vendido por día, por hora
  y por departamento, y para lo más vendido.
- No llegan el cajero, la forma de pago ni los cortes de eleventa (lo contado y la diferencia). Sus tickets no se abren
  uno por uno.
- Antes de ese PR, Ventas de la sucursal 2 sale vacía y la de la matriz trae solo lo cobrado en el POS.

**Recomiendo que baste,** y no enseñarle el panel a quien administra la sucursal 2 hasta que ese PR esté en su tienda: un
panel vacío no acostumbra a nadie. Lo que falta llega solo cuando la sucursal deje eleventa. Adelantarlo sería más trabajo
del puente con eleventa, no del panel.

## Para enlazar este documento

Hecho al aprobarse, en este mismo PR:

- en [central-subida-y-cuadre.md](central-subida-y-cuadre.md) se corrigió la frase de que el panel «reutiliza las
  pantallas de hoy apuntando a otra base», con su nota, y se agregó la liga en «Fuera de la 6.1»;
- en [servidor-remoto.md](../servidor-remoto.md) se agregó la liga en la entrega 6.3.

No se cambió nada más de esos dos documentos.

## Aprobado por el dueño (2026-12-04)

- **El diseño completo:** las cuatro pantallas, los datos de la réplica, el acceso y los pasos, como quedó con las ocho
  correcciones de la revisión. La nota de las dos orillas de la marca (paso de Ventas) es de esa misma revisión y se
  agregó al aprobarse.
- **La pregunta** no la contestó aparte. Queda lo recomendado, decidido, por revisar: basta con lo que llega de lo cobrado
  en eleventa, y el panel no se le enseña a quien administra la sucursal 2 hasta que el PR 2 de 2E esté en su tienda.
- **Aprobar no enciende nada.** Los pasos se programan en su orden y el panel sigue apagado hasta la «Compuerta del
  central».
