# Central, 6.3: el panel mínimo de solo consulta (diseño)

> **Propuesta, sin programar** (2026-12-04). Es la primera parte de la entrega 6.3 de
> [servidor-remoto.md](../servidor-remoto.md), la que [central-subida-y-cuadre.md](central-subida-y-cuadre.md) dejó fuera de
> la 6.1. Va contra el código de `main` de hoy (`8066aa5e`). Lo marcado **«decidido, por revisar»** es recomendación mía que
> el dueño todavía no contesta. Aquí no se enciende nada: el panel no se enciende antes de la «Compuerta del central».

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
- **Se entra solo por NetBird y solo por `https://`,** con una cuenta propia del panel. No con el PIN de la tienda, que
  nunca sube.
- **Quién ve qué:** por cuenta y por sucursal, «Puede» o «No». Los costos y la ganancia, con su permiso aparte.
- **La sesión y el TLS son los que diseñe el grupo 2G.** Este documento solo dice qué les pide el panel.
- **Las pantallas de la caja no se reutilizan; sus cuentas sí.** Es lo que cambia del diseño aprobado
  ([abajo](#lo-que-cambia-respecto-a-lo-aprobado)).
- **Páginas de las de siempre:** se piden y llegan completas, sin una conexión viva con el servidor. Sirven igual en la
  laptop y en el celular.
- **Apagado de fábrica:** sin `Central:Panel` en la configuración del central, el panel no existe.
- **Depende de** el PR 2 del grupo 2E (las ventas de la sucursal 2), de la «Compuerta del central», del diseño de 2G y del
  paso 6b del cuadre ([abajo](#de-qué-depende)).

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
5. **Si la sucursal está en el piloto no se sabe desde la réplica.** Los reportes cambian con ese dato (en el piloto, sin el
   historial), y sale de la configuración de la PC de la tienda (`OpcionesEleventa`). La tienda ya lo dice en cada cuadre
   (`piloto`, en el contrato), pero el central no lo guarda.
6. **Una tienda sin movimiento no le habla al central.** `SubidaAlCentral` solo manda cuando hay algo que subir. «Lo último
   llegó hace dos horas» puede ser una tienda tranquila o una tienda sin internet: el central no puede distinguirlas.
7. **Entre un lote y el siguiente la réplica puede tener un ticket a medias:** sus renglones en un lote y la venta en el
   otro ([central-subida-y-cuadre.md](central-subida-y-cuadre.md), «Lo que aplica el central»). Dura segundos.
8. **Del historial de eleventa llega poco.** `VentasHistoricas` guarda el folio, la fecha, el total, si se canceló y los
   renglones. No guarda el cajero, la caja ni la forma de pago. Según lo planeado, ahí pondrá el PR 2 de 2E lo cobrado en
   eleventa.
9. **El central no tiene TLS propio y no acepta `Kestrel:Endpoints`** (`src/PapeleriaPos.Servicio/ModoCentral.cs`). Escucha
   donde diga `Central:Urls`, que admite varias direcciones.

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
  minutos, y eso sube al central. Las ventas no ([abajo](#de-qué-depende)).

**Cómo se maneja.** *Decidido, por revisar* (es la [pregunta 1](#preguntas-para-el-dueño)).

- Cada consulta es una dirección: la sucursal, la fecha y lo buscado van en ella. Se puede guardar en favoritos, y «atrás»
  regresa a donde se estaba.
- **En la laptop, todo con teclado:** se llega a todo con Tab y Enter, el cursor empieza en lo primero que se usa (la fecha
  o el buscador) y «/» lleva al buscador. Sin teclas de función: en un navegador son del navegador (F5 recarga).
- **En el celular, con el dedo:** una sola columna y renglones altos.
- Sin Excel y sin imprimir en esta versión.

### 2. De dónde salen los datos y qué tan al día están

**De la réplica de cada sucursal** (`sucursales/<id>/replica.db`), y de `central.db` para lo del propio central.

- **Solo lectura, y de verdad:** el panel abre la réplica en modo de solo lectura, por `ReplicasDelCentral`
  (`src/PapeleriaPos.Datos/Central/ReplicasDelCentral.cs`). Así una réplica dañada se dice en lugar de tronar, y las
  apartadas nunca se leen.
- **Una sola lectura por página,** para que todos sus números sean del mismo momento
  (`ReportesDeVentas.EnUnMismoMomentoAsync`, que ya usan los lotes y el cuadre). Leer no detiene al lote que llega a la vez.
- **«Hoy» es la hora del central** pasada a la hora de la tienda (`HoraMexico`). El central nunca usa el reloj de la tienda.
- **El mismo código de la tienda.** A cada reporte se le agrega una entrada sin usuario de la tienda: quien llama dice qué
  sucursal y si se enseñan costos (hallazgo 3). Lo que hoy usa la caja no cambia.
- **El piloto, como lo dijo la tienda.** El central guarda con cada cuadre si la tienda dijo «piloto», y el panel arma los
  reportes con el último (hallazgo 5). Sin ningún cuadre todavía, las consultas de esa sucursal no se abren: Inicio dice
  «todavía no ha terminado de subir».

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

Recomiendo la primera ([pregunta 2](#preguntas-para-el-dueño)): un certificado propio es una de las dos formas que 2G va a
estudiar, no depende de nadie de fuera y los aparatos son pocos. Ese certificado debe servir **solo** para la dirección del
central, para que instalarlo en un celular personal no le dé poder sobre ninguna otra página.

Descartado: el proxy de NetBird. Está en beta y está hecho para publicar un servicio hacia internet. Aun en su modo solo
para la red, la conexión cifrada termina en el proxy, no en el central (su documentación, consultada el 2026-12-04).

**La sesión: la que diseñe 2G.** Lo que el panel le pide:

- al entrar se abre una sesión que vence sola. Propuesta, por revisar con 2G: 12 horas, o 30 minutos sin usarla;
- en cada página el central revisa que la cuenta siga activa y qué puede ver. Lo que diga la petición sobre quién es no
  cuenta;
- en el navegador viaja en una cookie que solo va por `https://` y que la página no puede leer;
- se puede cerrar desde el central.

**Cuentas propias del panel, en `central.db`.** *Decidido, por revisar.*

- No se entra con el PIN de la tienda: el PIN nunca sube (decisión del dueño), y un PIN es poco para algo que se abre desde
  fuera de la tienda.
- Cada cuenta tiene un nombre y una contraseña de 10 caracteres o más. El central guarda solo su huella.
- Se crean en la máquina del central con `central-cuenta`, como `central-codigo`. Da una contraseña de un solo uso, y la
  persona pone la suya la primera vez que entra. Es lo único que se escribe desde el panel.
- Cinco intentos fallidos: 15 minutos de espera, por cuenta y por dirección, y un aviso en `central-avisos`.
- **Sin confianza local,** como el resto del central: también desde la misma máquina pide entrar.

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
entró alguien que no debía, y para saber si quien administra de verdad lo está usando, que es la meta.

### 4. Lo que no entra en la primera versión

- **Cambiar algo de la tienda:** precios, productos, departamentos, usuarios o permisos. Es la 6.2.
- **Sumar o comparar las dos sucursales.** Cada página es de una.
- **Los reportes de inventario:** bajos en inventario, lo que vale el inventario y los movimientos por periodo. Son los
  primeros candidatos para después ([pregunta 4](#preguntas-para-el-dueño)).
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

**No se programa nada hasta que el dueño apruebe este diseño.** Después, cada paso es un PR chico que deja `main`
funcionando y actualiza este documento. Ninguno enciende nada: `Central:Panel` viene apagado.

| Paso | Qué trae | Archivos | Espera a |
|---|---|---|---|
| P1 · La puerta | El panel apagado de fábrica, las cuentas, la entrada y su rastro | Nuevos: `Datos/Central/CuentasDelPanel.cs`, la carpeta `Servicio/Central/Panel/` (lo que registra el panel, `Entrada.razor`, la plantilla y su hoja de estilos), `Servicio/Central/CuentasEnLaConsola.cs`. Cambian: `CentralDbContext.cs` y una migración de `central.db`, `ModoCentral.cs`, `Program.cs` (el verbo), `ModoCentralTests.cs` | El diseño de 2G aprobado; el 6b en `main` |
| P2 · Inicio y qué tan al día | La lista de sucursales, la franja y la lectura de solo lectura con sus topes. Guardar el «piloto» de cada cuadre | Nuevos: `Datos/Central/LecturaDeReplicas.cs`, `Datos/Central/QueTanAlDia.cs`, `Panel/Inicio.razor`, `Panel/AlDia.razor`. Cambian: `ReplicasDelCentral.cs` (abrir solo para leer), `CuadreDelCentral.cs`, `CentralDbContext.cs` y su migración | P1 |
| P3 · Cortes | El corte del día y los turnos de un día | Nuevos: `Panel/CorteDelDia.razor`, `Panel/Cortes.razor`. Cambia: `HistorialDeCortes.cs` (una entrada más) | P2 |
| P4 · Ventas | Los periodos, de una fecha a otra y el ticket | Nuevos: `Panel/Ventas.razor`, `Panel/VentasPorPeriodo.razor`, `Panel/Ticket.razor`. Cambian: `ReportesDeVentas.cs`, `ReporteVentasPorPeriodo.cs`, `VentasDeOtrosDias.cs` (una entrada más en cada uno) | P2 |
| P5 · Producto | Buscar y la ficha con su existencia | Nuevos: `Panel/Productos.razor`, `Panel/Producto.razor`. No cambia nada | P2 |
| P6 · Para encender | El certificado y el puerto en el guion del central, la publicación `linux-arm64` con los archivos del panel, una hoja para quien administra y lo medido en la máquina de verdad | `instalacion/central/` (nace en el paso 8), `.github/workflows/prueba.yml`, este documento | El paso 8 de la 6.1 |

P3, P4 y P5 no comparten archivos: pueden ir a la par.

**Los archivos de paso:**

| Archivo | ¿Lo toca el panel? |
|---|---|
| `Program.cs` | Sí, en P1: un renglón para el verbo `central-cuenta`. Lo demás del panel se registra en `ModoCentral` |
| `Permisos.cs` | No. Los permisos del panel no son acciones de la tienda: viven en `central.db` |
| `ModoCentral.cs` | Sí, en P1: registrar y mapear el panel solo con `Central:Panel`, y exigir `https://`. El 6b también lo toca: va después |
| `ApiCentral.cs` | No. El panel no agrega rutas a la API de las tiendas, y el tope de intentos de entrada va en su propio archivo |
| `CentralDbContext.cs` | Sí, en P1 (cuentas, permisos por sucursal y entradas) y en P2 (el «piloto» de cada cuadre), cada uno con su migración |

Además, P3 y P4 tocan clases de los reportes de la tienda, y P2 toca `CuadreDelCentral.cs` y `ReplicasDelCentral.cs`. No
son de paso, pero la ola 2 tiene grupos en esa zona (2C, el reporte por cajero; 2D, el corte del día) y el cuadre sigue en
construcción (el 6f también cambia `ReplicasDelCentral.cs`): avisar antes a quien coordina. `RegistroCorteDelDia.cs` y
`RegistroCatalogo.cs` no se tocan. Si el paso 6d ya guarda el «piloto» cuando llegue P2, P2 no lo repite.

### 6. Las pruebas

Todas con datos inventados: la base ficticia del repositorio, subida completa a una réplica con `CentralDePrueba`
(`tests/PapeleriaPos.Pruebas/Datos/CentralDePrueba.cs`), y el reloj fijo.

- **P1, la puerta.**
  - Sin `Central:Panel` no hay ninguna ruta del panel.
  - Con el panel y sin `https://`, el central no arranca. Por el puerto de los lotes, el panel no existe.
  - Sin sesión, toda página manda a la entrada, también desde la misma máquina.
  - Cinco contraseñas malas: espera y aviso.
  - Una cuenta apagada deja de entrar en la siguiente página.
  - Ni la contraseña ni la sesión aparecen en ningún registro.
  - Ninguna página se guarda en el navegador.
  - `central.db` pasa de la migración anterior a la nueva sin perder nada.
  - `central-cuenta` en una tienda no hace nada, como los otros verbos del central.
- **P2, qué tan al día.**
  - Cada renglón de la tabla de la franja, uno por uno.
  - Una cuenta ve solo sus sucursales, y la dirección de otra contesta «no encontrado».
  - Leer no cambia la réplica: el archivo queda igual byte por byte.
  - Un lote que llega a media lectura no espera.
  - Una consulta lenta se corta en su tope.
  - Una réplica apartada nunca se lee.
- **P3, P4 y P5, cada consulta.**
  - El panel da los mismos números que la consulta de la tienda sobre la base original, para el mismo día y el mismo
    periodo.
  - La entrada nueva de cada reporte da lo mismo que la de siempre.
  - Sin «Ver costos y ganancia», ningún costo ni utilidad aparece en la página (la prueba busca el número).
  - Con piloto y sin piloto; un día sin ventas; la medianoche y el cambio de año.
  - Una sucursal que cobra en eleventa dice por qué sale vacía.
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
- Leer no detiene a los lotes ni al cuadre. Una lectura larga sí retrasa que la réplica vacíe su archivo de cambios
  pendientes (el WAL), y con él la copia de Litestream: por eso el tope de tiempo.
- **Meta:** cada página en menos de 2 segundos en la máquina de verdad, con el año ficticio. Se mide en P6, antes de
  encender. Si alguna no llega, el plan B son resúmenes guardados por día.

**Versiones distintas.** El central se actualiza primero y arma los reportes con su versión del programa. Si la tienda va
atrás, un número puede no ser el que ella ve en su pantalla. La franja lo dice («versiones distintas»).

**La sucursal 2 casi vacía.** Hasta que sus ventas existan en el POS, Ventas y Cortes de esa sucursal salen casi vacías.
La página dice por qué: «Esta sucursal cobra en eleventa: sus ventas todavía no llegan al POS». Si no lo dijera, parecería
que el panel no sirve.

**Dos entradas a la misma cuenta.** La entrada nueva de cada reporte no debe apartarse de la de siempre: una prueba las
compara.

**Si NetBird se cae,** no hay panel mientras tanto. La tienda no se entera.

**Sobre la auditoría 2.** El panel no agrega ninguna ruta que reciba un `usuarioId` (A6-10): quién es sale de la sesión.
No viaja nada nuevo por la red de la tienda (A6-12). Y no hay nada que se permita solo por venir de la misma máquina
(A6-17).

## De qué depende

1. **La sucursal 2 cobra en eleventa, así que sus ventas solo existen en el POS (y suben al central) con el PR 2 del grupo
   2E** del itinerario de corrección de la auditoría 2, que está fuera del repositorio. Sin ese PR, el panel no ve las
   ventas de la sucursal 2. Y con él llega lo que guarda el historial (hallazgo 8): folio, fecha, total y renglones. No
   llegan el cajero, la caja ni la forma de pago, ni los cortes de eleventa ([pregunta 3](#preguntas-para-el-dueño)).
2. **El panel no se enciende antes de la «Compuerta del central»** de ese itinerario. Programar sus pasos no enciende
   nada.
3. **El diseño de 2G, aprobado,** antes de P1: la sesión y el TLS son los suyos.
4. **El camino del central:** el 6b en `main` antes de P1 (comparten archivos, y la franja usa lo que guarda), el paso 8
   para medir y para P6, y el paso 9 para encender.
5. **En la sucursal 2,** un instalador nuevo: la versión que tiene es de antes del central.

## Lo que cambia respecto a lo aprobado

Para que no pase sin verse:

- [central-subida-y-cuadre.md](central-subida-y-cuadre.md) dice que «el panel de la 6.3 reutiliza las pantallas de hoy
  apuntando a otra base». No se puede (hallazgo 1). Se reutilizan las cuentas, con páginas nuevas y más sencillas.
- Ese documento dice que el código de enlace se generará desde el panel y que los avisos se verán en él. En esta primera
  versión siguen en la consola.
- [servidor-remoto.md](../servidor-remoto.md) pone en la 6.3 también la bitácora y los precios. Aquí no entran.

## Preguntas para el dueño

Busqué primero en los documentos y en las respuestas del 30 de noviembre, del 3 y del 4 de diciembre. Lo ya contestado no
se pregunta: que se entra solo por NetBird, que `https://` está bien, que el PIN y las miniaturas no suben, que los
permisos son «Puede» o «No» y se configuran cuando haga falta, y que no hay compras. Quedan cuatro.

1. **¿El panel se maneja solo con teclado, como el POS?** El POS es todo con teclado porque se usa en la caja. El panel se
   abriría en una laptop o en un celular. **Recomiendo las dos cosas:** en la laptop, todo con teclado; en el celular, con
   el dedo. Y sin teclas de función, que en un navegador ya tienen dueño.
2. **¿Se puede instalar un certificado, una sola vez, en cada laptop y cada celular que abra el panel?** Es lo que hace que
   el navegador confíe en el central sin depender de un dominio ni de un servicio de fuera. **Recomiendo que sí.** La otra
   forma es conseguir un nombre de dominio y que su certificado se renueve solo varias veces al año.
3. **Mientras la sucursal 2 cobre en eleventa, sus cortes no llegarán al panel; sus ventas sí. ¿Basta con eso?** Lo
   planeado trae las ventas de eleventa, sin cajero ni forma de pago. Los cortes de eleventa no vienen. **Recomiendo que
   baste al principio.** Si hacen falta, es un paso más del puente con eleventa, no del panel.
4. **¿Qué abre hoy en eleventa quien administra la sucursal 2?** Propongo empezar con ventas, cortes y producto con su
   existencia. **Recomiendo** enseñarle esas tres en el ensayo y agregar después lo que eche de menos. Lo siguiente sería
   «Bajos en inventario», porque los reportes de inventario de eleventa sí se usan.

## Para enlazar este documento

Este PR no toca otros documentos. Cuando el dueño apruebe el diseño, hay que agregar esta liga donde se menciona el panel:
en «Fuera de la 6.1» de [central-subida-y-cuadre.md](central-subida-y-cuadre.md) y en la entrega 6.3 de
[servidor-remoto.md](../servidor-remoto.md).

```markdown
El diseño del panel mínimo de solo consulta está en [central-panel.md](propuestas/central-panel.md).
```

En `central-subida-y-cuadre.md` la liga va sin la carpeta: `[central-panel.md](central-panel.md)`.
