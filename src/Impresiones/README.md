# Módulo de impresión

El núcleo de [Control Print](https://github.com/Marioalr/control-print) dentro del POS: cada impresión de una PC se
mide, se le pone costo y precio y se cobra en el mismo ticket. Vive aparte del resto del POS para trabajarlo sin tocar
la venta ni la interfaz (decisión del dueño, 2026-10-14). Qué hace y qué falta: [módulo de
impresión](../../docs/impresion.md) y [entrega 5](../../docs/fase-1-impresion.md).

**Si vas a trabajar en el módulo, empieza aquí.** La regla: la lógica cambia dentro de `src/Impresiones` y
`tests/Impresiones`; del resto del POS solo se tocan los archivos de [la lista de abajo](#lo-que-se-toca-fuera-del-módulo),
y solo cuando hace falta.

## Qué es y qué no es

Es:

- **El agente** de cada PC que imprime: vigila la cola de Windows, mide la tinta de cada trabajo y lo manda al servicio. Lo que ya
  había salido cuando lo vio por primera vez (con «Conservar documentos impresos», lo que se imprimió con la caja cerrada) va con la hora
  en que entró a la cola, y lo de más de un día no se sube: se quita de la cola igual y deja una línea en el registro de la caja, sin el
  nombre del documento (`TrabajoDeLaCola.Decidir`, 2026-11-09; sus pruebas, `TrabajoDeLaColaTests`).
- **El costo y el precio** de cada impresión, de una cotización (un PDF que se mide antes de imprimir) y de las copias
  hechas en el panel de la impresora.
- **Lo que falta cobrar** (F2 en la caja), las no vendidas con su motivo y el desglose del día.
- **Las impresoras vistas por la red** desde la caja principal, cada una por su cuenta: niveles, contador, las hojas que de
  verdad salieron (atascos y cancelaciones), el contador contra lo cobrado, la calibración y sus avisos.
- **Control Print mientras siga en la caja principal, solo leyendo:** su cola «por cobrar» como tarjetas en F2 de la caja 2
  (con lo que la caja recuerda que cobró) y sus costos para lo que imprime la caja 2
  ([abajo](#la-cola-de-control-print-en-la-caja-2)).

**Lo que imprime un trámite** (la CURP en «Servicios», 2026-10-31; [trámites](../../docs/tramites.md#la-curp-en-la-caja-2026-10-31)):
la caja lo manda con el folio en el nombre del trabajo («T-0042 · CURP»; las copias de más, «T-0042 · CURP · copias extra») y lo
anota en `TrabajosDeTramites` (un día; la caja de Windows lo guarda en su base local). Su agente (el de la misma caja, en el mismo
proceso) reconoce sus trabajos por ese nombre exacto y porque entraron a la cola poco después (5 minutos), aunque salgan de la
impresora horas después o tras reiniciar la caja, y los manda ya marcados (`TrabajoMedidoDto.Tramite`). **El servicio no
lo adivina por el nombre** (revisión de servicios/curp): con la marca, `RegistroImpresiones` deja la copia incluida
`EstadoCobroImpresion.EnTramite` (no sale en F2, sin precio y con su costo: se cobra con el producto del trámite en el ticket) y las
copias de más por cobrar como cualquier impresión; **de ninguna se guarda la miniatura**, y el agente tampoco la manda (sería la
CURP de un cliente en la base). Sin la marca, todo es una impresión como cualquiera, con su precio y su miniatura: un archivo de un
cliente que se llame «T-0042.pdf» se cobra en F2. Uno sin marca que se llame exactamente como uno de un trámite («T-0042 · CURP»,
`TrabajoDeTramite.SeLlamaComoUnTramite`) también se cobra en F2, pero sin miniatura: la marca se pudo perder. Lo de los pedidos
(«P-…») y las miniaturas de Control Print siguen pendientes ([decisión 12 del estudio](../../docs/tramites.md#decisiones-para-el-dueño)).

Una sucursal tiene varias impresoras desde el 2026-11-03 (la matriz: dos WF-6590 y una L5590): cada una con su número, su modelo, su
dirección, sus lecturas, su contador, su calibración y lo que salió de ella, y el agente de una caja vigila varias colas. La de antes
es la número 1 ([abajo](#varias-impresoras-por-sucursal)).

No es:

- **La impresión de tickets, etiquetas y hojas de códigos.** Eso es `src/PapeleriaPos.Impresion` (en singular), y
  no tiene que ver con este módulo.
- **La interfaz.** Las pantallas (F2, cotizar, la pestaña Impresora) viven en `src/PapeleriaPos.Interfaz` y las
  trabajan otras sesiones. El módulo les da sus contratos y su API.
- **La venta.** El ticket, el cobro, las cancelaciones y las devoluciones son del POS. El módulo solo deja sus trabajos
  cobrados o por cobrar, por [la fachada](#la-fachada-para-la-venta).
- **Una base aparte.** Sus tablas viven en la base del POS y sus migraciones en `src/PapeleriaPos.Datos` (un solo
  contexto: el cobro marca las impresiones cobradas en la misma transacción que la venta).

## Los proyectos

| Proyecto | Qué tiene | Depende de |
|---|---|---|
| `PapeleriaPos.Impresiones` | El dominio (`TrabajoImpresion`, `ConfiguracionImpresion`, `Impresora` con sus modelos en `PerfilesImpresora` y lo propio de sus costos en `CostosDeImpresora`, `LecturaImpresora`, `TrabajoControlPrintCobrado`), el costo, la cotización, la calibración y la impresora por la red (`Medicion/`, traído de Control Print con sus nombres en inglés), los costos en la Configuración (`CostosEnLaConfiguracion`: lo principal de `CostSettings` en español), los contratos que viajan entre la caja y el servicio (`Contratos.cs`), los lotes de F2 (`LotesDeImpresiones`), las hojas en las charolas (`PapelEnLaImpresora`: las charolas de cada modelo, los llenados y su cálculo), el puerto (`IPosParaImpresiones.cs`) y Control Print, que solo se lee (`ControlPrint/`: el cliente, su cola `ColaControlPrint` y sus tarjetas `TarjetaControlPrint`) | `PapeleriaPos.Nucleo` |
| `PapeleriaPos.Impresiones.Datos` | El mapeo de sus tablas (`ModeloImpresiones`), los trabajos con su precio (`RegistroImpresiones`), cotizar y lo cotizado (`RegistroCotizaciones`), las impresoras de cada sucursal (`ServicioImpresora`), el papel de sus charolas y su aviso (`PapelDeLasImpresoras`), la fachada para la venta (`ImpresionesEnLaVenta`), la importación de la configuración de Control Print y `recopilar-control-print` (`RecopilacionControlPrint`) | `PapeleriaPos.Impresiones` y EF Core (SQLite). **No** depende de `PapeleriaPos.Datos` |
| `PapeleriaPos.Impresiones.Servicio` | La API (`ApiImpresiones`), la vigilancia de las impresoras (`VigilanciaImpresora`, con `ILectorImpresora`), la cola de Control Print en el servicio (`ControlPrintEnElServicio`, con la sección «ControlPrint») y `AgregarImpresiones` | `PapeleriaPos.Impresiones.Datos`, `PapeleriaPos.Datos` y ASP.NET Core |
| `PapeleriaPos.Impresiones.Windows` | El agente (`AgenteImpresion`, uno por cola): el spool, el PrintTicket, la tinta por página y medir un PDF (`MedidorPdfWindows`) | `PapeleriaPos.Impresiones`. Solo Windows |

Quién los usa:

- `PapeleriaPos.Datos` aplica el mapeo del módulo (con sus llaves foráneas hacia sucursales, cajas y ventas encima),
  implementa el puerto (`PosParaImpresiones`) y arma los servicios del módulo sobre la base del POS
  (`ImpresionesDelPos`).
- `PapeleriaPos.Servicio` llama a `AgregarImpresiones` y monta la API en su grupo «/api».
- `PapeleriaPos.Interfaz` usa los contratos y `IMedidorPdf`; `PapeleriaPos.Caja` arranca el agente y pone el medidor
  de PDF de Windows.

## El puerto: lo que el módulo le pide al POS

El módulo no conoce las tablas ni los servicios del POS. Lo que necesita se lo pide por `IPosParaImpresiones`, y nada
más:

- `Reloj`: la hora (las pruebas la fijan).
- `CajaAsync`: la caja de la PC que imprimió, con su sucursal y su nombre (las copias del panel llevan el nombre de la
  caja como PC).
- `CajaPrincipalAsync`: la caja principal de la sucursal (o la primera activa): las tarjetas «Copias o celular» no salieron de ninguna
  PC, pero cada trabajo es de una caja (2026-11-08).
- `Avisar(sucursal, tipo, texto, clave)`: un aviso al dueño. Los tipos son del módulo (`AvisoImpresiones`: `Impresora`
  para la tinta, la caja de mantenimiento y la impresora que no responde; `HojasFaltantes` para las hojas que no
  salieron). Cómo y por dónde le llega lo decide el POS: hoy, por sus alertas de siempre, que están en pausa; no hace
  falta trabajar en ellas. Con la misma clave, un aviso no sale dos veces. No guarda: el aviso se guarda con lo
  siguiente que guarde el módulo, en la misma transacción.
- `PonerAvisoAsync` y `QuitarAvisosAsync` (2026-11-28): los avisos del módulo en el «!» de arriba de las cajas, por su clave (el del papel:
  `papel:{impresora}:{charola}`), con su nivel, su texto y su acción. Es el registro genérico del POS (`IAvisos`, en
  `PapeleriaPos.Nucleo/Avisos`), que no es Telegram; como `Avisar`, no guarda ([las hojas en la
  charola](../../docs/impresion.md#las-hojas-en-la-charola)).
- `FueraDeHorario`: si la tienda está cerrada (de noche no se avisa que la impresora no responde).

Lo implementa `PosParaImpresiones` (`src/PapeleriaPos.Datos/ImpresionesDelPos.cs`) sobre la base del POS, y
`PosDePrueba` en las pruebas del módulo. Si el módulo necesita algo más del POS, se agrega al puerto con su porqué, y se
implementa en los dos.

Otros puntos que se cambian sin tocar el módulo: `ILectorImpresora` (leer la impresora por la red; las pruebas ponen
la suya) e `IMedidorPdf` (medir un PDF; en la caja de Windows es `MedidorPdfWindows`).

## La fachada para la venta

El cobro, las devoluciones y el resumen del día no tocan las tablas del módulo: usan `ImpresionesEnLaVenta` (con
`ImpresionesDelPos.EnLaVenta(db)`), y nada de ella guarda, porque va dentro de la transacción de la venta.

| Método | Quién lo usa | Qué hace |
|---|---|---|
| `ParaCobrarAsync(sucursal, ids)` | `ApiCaja` (`POST /api/ventas`) | Carga las impresiones que van en el ticket; todas tienen que seguir por cobrar |
| `Cobrar(trabajos, venta, ahora)` | `RegistroCaja` | Las deja cobradas con la venta |
| `CobrarControlPrint(sucursal, trabajos, venta, ahora)` | `RegistroCaja` | Recuerda los de Control Print que se cobraron con la venta (allá siguen por cobrar) |
| `CobradosAsync(sucursal, números)` | `ControlPrintEnElServicio` | De esos números de Control Print, los que esta caja cobró y siguen cobrados: sus tarjetas no salen |
| `LiberarAsync(venta)` | `RegistroDevoluciones` y la vuelta de eleventa (`DevolucionesConEleventa`) | Si se cancela la venta o se devuelve completa su línea «Impresiones» (`CalculoDevolucion.LiberaImpresiones`), vuelven a estar por cobrar; los de Control Print quedan liberados (con su historia) y sus tarjetas vuelven a salir |
| `ResumenDelDiaAsync(sucursal, fecha)` | El resumen del día del POS | Las no vendidas (cuántas y su costo) y el contador contra lo registrado |

La venta también lee de cada `TrabajoImpresion` su precio y su costo, para la línea «Impresiones». Si algo de esto
tiene que cambiar, se cambia aquí y en esos archivos a la vez.

## La API

`MapearApiImpresiones` monta las rutas sobre el grupo que le da el servicio:
`app.MapGroup("/api").ConErrores().SoloSuCaja().MapearApiImpresiones()` (en `src/PapeleriaPos.Servicio/Program.cs`). Los
errores para el cajero (400 con el mensaje, 403 cuando lo detiene un permiso) y que una caja solo opere la suya los pone
el servicio, como en el resto de la API. Lo que es del POS lo toma la API de su base: los permisos de cada usuario
(entrega 1: ya no hay roles) y los nombres de quien atendió. El costo de cada impresión (y la ganancia y el margen al
cotizar) solo va a quien tiene «Ver costos, utilidad y margen»; el desglose del día, a quien tiene «Consultar la
bitácora»; y cambiar cómo se lee una impresora (o agregarla, cambiarle el nombre o darla de baja) o aplicar su calibración lo hace quien entró a la caja con «Configurar la
impresora», sin volver a escribir su PIN (la Configuración nueva, entrega 7: lo que se cambia se guarda solo). Al migrar
de los roles quedaron igual que antes: el costo, solo el dueño; la impresora, el dueño; el desglose, el dueño y el
encargado (el encargado, mientras consulte la bitácora, como viene de inicio). La capa de datos del módulo no revisa
permisos: eso lo hace la API.

Los costos de la sucursal (2026-10-31, Configuración › Impresoras e impresiones): `GET /api/sucursales/{id}/impresiones/costos`
(`EstadoCostosImpresionDto`: lo principal de `CostSettings` en español, de dónde vienen, cuándo se leyeron de Control Print y lo que
falta) solo para quien tiene «Ver costos, utilidad y margen», y `PUT` (`SolicitudCostosImpresion`) para quien además tiene
«Configurar la impresora». El `PUT` cambia solo lo que trae (`CostosEnLaConfiguracion.Aplicar`: lo demás se queda), lo guarda con
su historial (`GuardarCostosAsync(…, origen: "Configuración")`) y deja en la bitácora qué cambió, sin los montos
(`CostosEnLaConfiguracion.Cambios` y `Lista`: la bitácora la lee también quien no ve los costos); con Control Print se rechaza (los
costos se cambian allá). La pantalla manda un renglón a la vez (un cartucho, un papel, un tramo), así que cada `PUT` deja un renglón
en el historial y uno en la bitácora.

**Las curvas del margen** (2026-11-08; qué son y por qué: [docs/impresion.md](../../docs/impresion.md#las-curvas-del-margen)): un modo más del
margen, `ScalingMode.ByCurves` (`MargenDeImpresiones.PorCurvas`), con `CostSettings.Curves` (`Medicion/MarginCurves.cs`: la curva por la
tinta de cada cara y la de las caras del trabajo, sus puntos y `MarginCurves.Evaluate`, recta sobre el logaritmo de x). Con ese modo,
`CostCalculator.Calculate` reparte el costo por cara y le pone a cada una su margen (`WithCurves`; la tinta de una cara,
`CostCalculator.SideCoverage`); `CostBreakdown` trae `PageMargins`, `CoveragePercent`, `SidesFactor` y en `MarginTier` el texto
«curva: …», que se guarda en el `DetalleJson` del trabajo (`"Margen"`) y viaja en `CostoImpresionDto.Margen`. `MarginPercent` es el
promedio que da el mismo precio con `PriceFor` (con él cobra «solo lo que salió»). Los costos sin `Curves` (los de antes, los de Control
Print) toman las sugeridas (`MarginCurves.DefaultByCoverage`/`DefaultBySides`) y no cambian de modo. Las curvas viajan en
`CostosImpresionDto.Curvas` (vacías al pedir: se quedan), se revisan en `CostosEnLaConfiguracion.Curvas` y se prueban sin guardar con
`POST …/impresiones/curvas/probar` (`SolicitudProbarCurvas` → `PruebaCurvasDto`) y `POST …/impresiones/curvas/comparar`
(`SolicitudCompararCurvas` → `ComparacionCurvasDto`: vuelve a poner precio a lo impreso desde su `DetalleJson`), las dos solo con «Ver
costos, utilidad y margen». Los márgenes propios de una impresora con sus propios consumibles (`CostosDeImpresora.Margenes`,
`MargenesDeImpresora`) van en `PUT …/impresoras/{numero}/margenes` (`SolicitudMargenesImpresora`; vacíos, vuelve a los de la sucursal) y
llegan en `ConsumiblesImpresoraDto.Margenes`. Las pruebas: `CurvasDelMargenTests` (las del módulo), `CurvasDelMargenApiTests` y
`CurvasDelMargenEnLaCajaTests` (las del POS).

Los contratos (`Contratos.cs`) son lo que entienden la interfaz y las cajas, y el agente manda `TrabajoMedidoDto` por la
bandeja de la caja (si no hay conexión, se queda guardado y se manda después, tal cual). Cambios sin riesgo: agregar un
campo al final con su valor por omisión. Quitar o renombrar uno rompe la interfaz y lo que una caja tenga en su bandeja:
eso se habla antes con quien trabaja la interfaz.

## Varias impresoras por sucursal

Lo que se ve y por qué: [docs/impresion.md](../../docs/impresion.md#varias-impresoras) (2026-11-03). Para trabajarlo:

- **`Impresora`** (tabla `Impresoras`): `Numero` (1, 2, 3…; único en la sucursal, no se reusa: es el de `caja.json`), `Nombre`,
  `Perfil` (`PerfilImpresora`: WF6590 o L5590), `Host`, `AvisoTintaPorcentaje`, `MinutosEntreLecturas`, `CostosJson` (lo propio en los
  costos), `Activa` (no se borran, se dan de baja) y `CreadaUtc`. La de antes es la número 1; lo que no dice de qué impresora es (una
  caja de antes, la API de siempre) es de **la primera**: la activa de número más bajo (`ServicioImpresora.PrimeraAsync`), que se da de
  alta sola cuando hace falta guardarle algo si la sucursal no tiene ninguna (leer no la crea: una tienda desde cero ve la lista vacía y
  `ConfiguracionImpresora.razor` enseña los campos de la 1, `ConLoDeSiempre`). Dos activas no comparten dirección
  (`RevisarDireccionAsync`, al agregar, al cambiarla y al darla de alta otra vez).
- **`TrabajosImpresion.ImpresoraId` y `LecturasImpresora.ImpresoraId`** dicen de qué impresora son (en las copias del panel, en cuál se
  hicieron). Sin llave foránea: agregarla en SQLite rehace la tabla de los trabajos con sus miniaturas, y las impresoras no se borran.
  Vacío solo en lo de antes que no se ligó, y cuenta como de la 1 (`ServicioImpresora.TrabajosDe`). `HistorialCostosImpresion.ImpresoraId`
  guarda lo propio de una impresora que se reemplazó (vacío: los costos de la sucursal, como siempre); es otra forma de JSON, así que
  `RegistroImpresiones.HistorialCostosAsync` solo devuelve los renglones de la sucursal.
- **Los costos de una impresora** (`ServicioImpresora.CostosAsync`) son los de la sucursal con `CostosDeImpresora` encima
  (`CostosDeImpresora.Aplicar`): sus `Consumibles` (tinta, caja de mantenimiento, watts y velocidad, depreciación; la L5590, por
  `PerfilesImpresora.CostosIniciales`), sus `Margenes` (2026-11-08: solo con sus consumibles, y valen junto con ellos) y su `Calibracion`. Sin nada propio, son los de la sucursal tal cual: la 1 cobra como antes y en
  la caja 2 los de Control Print siguen siendo suyos. Unos consumibles sin todos sus precios no se usan (`CostosDeImpresora.Completos`):
  la L5590 recién agregada cobra como una WF-6590 (con la calibración de la sucursal), nunca gratis, y no se calibra hasta tenerlos.
  Aplicar la calibración (`AplicarCalibracionAsync`) la guarda en los costos de la sucursal si es la 1 con los consumibles de la
  sucursal (`Impresora.CalibraEnLaSucursal`), y en lo suyo si no.
- **El agente, uno por cola:** `ColasDeLaCaja.Leer(ColaImpresion, ColasImpresion)` da las colas de la caja con el número de su
  impresora (de caja.json; `ColasImpresion` se lee aparte y sin tronar, como el lector: lo que no se entiende se ignora y va al registro
  de la caja). La caja arranca un `AgenteImpresion` por cola con su número (`impresora`), que va en cada trabajo. `ColaImpresion` sola
  es una cola sin número (la primera impresora): la caja 2 del piloto no cambia. Los trámites ofrecen primero todas las colas de los
  agentes (`IPanelDeTramites.ColasDelAgente`, `ImpresorasParaTramites.ElegirDeVarias`; `PanelDeTramitesDeWindows` las recibe de
  `MainWindow`), todas con `LaMideElAgente`: las copias de más de cualquiera salen en F2.
- **«Colas de esta PC» (2026-12-09):** desde Configuración › Impresoras, sin editar caja.json. Las colas vigiladas son una sola lista,
  `ColasDeEstaCaja`, que piden cada vez el cuadro del driver (`OpcionesDelDriverDeWindows`), el panel de los trámites y los agentes
  (`AgentesDeLasColas`: al guardar se detienen del todo los que salen o cambian de número y arrancan los nuevos, sin cerrar la caja). La
  sección (`ColasDeEstaPc.razor`) habla con `IColasDeEstaPc`, que en Windows es `ColasDeEstaPcDeWindows`: lee las colas como Get-Printer,
  guarda con `ConfiguracionCaja.GuardarColas` (la de los trámites en `ColaImpresion`; todas, con su número, en `ColasImpresion`) y cambia
  «Conservar documentos impresos». Si Windows no lo deja con los derechos de la caja, la caja se lanza elevada con `--conservar`
  (`ModoConservar`: la cola en Base64, atendido antes de todo en `App.OnStartup`; solo cambia ese atributo de una cola de esta PC). Los
  avisos de cada cola son los de `AvisosDeUnaCola`, los mismos del agente. Lo que se cambia va al registro de la caja y a la bitácora
  (`POST …/impresoras/colas-de-caja`), sin nombres de documentos.
- **Lo que llega del agente** trae el número de su impresora (`TrabajoMedidoDto.Impresora`); `RegistroImpresiones.RegistrarAsync` lo
  busca (`ServicioImpresora.ParaElTrabajoAsync`): sin número, la primera; con uno que no existe, la primera con una nota y un aviso por el
  puerto (`AvisoImpresiones.Impresora`, una vez por caja y número). Las copias
  (`SolicitudCopias.Impresora`), su precio y cotizar (`SolicitudCotizacion.Impresora`) también llevan el número; sin él, la primera.
- **La vigilancia** (`VigilanciaImpresora`) lleva el estado y el lote que se verifica (`PageAuditor`) de cada impresora por su Id: lee
  las activas con dirección (`ConImpresoraAsync`) y verifica lo que salió de cada una con su propio contador. El contador contra lo
  registrado es de cada impresora (`ComparacionAsync(impresora, …)`); el resumen del día suma el de todas, también las dadas de baja
  ese día (`ComparacionDeLaSucursalAsync`). `GuardarLecturaAsync` compara la serie con la última lectura que la dijo: si cambió, un aviso
  por el puerto, una vez por serie (`impresora:otra-serie:…`).
- **La API:** `GET /api/sucursales/{id}/impresoras` (todas, también las de baja, con su estado: `ImpresoraDto`), `POST` (una nueva,
  `SolicitudNuevaImpresora`), `PUT …/impresoras/{numero}` (cómo se lee, su nombre o darla de baja, `SolicitudCambioImpresora`),
  `POST …/{numero}/leer`, `GET` y `POST …/{numero}/calibracion` y `PUT …/{numero}/consumibles` (los de la L5590,
  `SolicitudConsumiblesImpresora`, con «Ver costos» y «Configurar la impresora»; también con Control Print). Cambiar pide «Configurar la
  impresora» con la sesión, como antes, y agregar, cambiar el nombre y dar de baja quedan en la bitácora. **La de antes,
  `/api/sucursales/{id}/impresora`** (y su `leer` y `calibracion`), sigue y es la primera: una caja de antes funciona igual.
- **Las tarjetas:** `ImpresionPorCobrarDto.Impresora` e `ImpresionDelDiaDto.Impresora` llevan su nombre solo si la sucursal tiene más de
  una (`ServicioImpresora.NombresAsync`); `TrabajoControlPrintDto.Impresora`, la cola de Control Print, solo si lo que se ve viene de más
  de una (`TarjetaControlPrint.DeVariasColas`). `EstadoCostosImpresionDto.Impresoras` trae los consumibles propios de cada una.
- **La migración `VariasImpresoras`** (20261103182306) crea la impresora 1 de cada sucursal con configuración, lecturas o impresiones
  (con la IP, el aviso y los minutos que tenía en `ConfiguracionesImpresion`), liga a ella sus lecturas y sus trabajos y quita esas tres
  columnas con `ALTER TABLE … DROP COLUMN`. Al regresarla, la primera de cada sucursal vuelve a `ConfiguracionesImpresion`. La prueba es
  `MigracionVariasImpresorasTests` (en las del POS).
- **Las pruebas:** `VariasImpresorasTests` (las del módulo: los costos de cada una, la L5590, el contador, los avisos, la calibración,
  agregar y dar de baja, la dirección repetida y la otra serie), `ColasDeLaCajaTests` (las colas de caja.json) y, en las del POS,
  `VariasImpresorasApiTests` (con `ImpresorasDePrueba`, que contesta lo suyo por cada dirección: cada impresora verifica sus hojas con su
  contador), `AdministrarImpresorasApiTests`, `ConsumiblesDeImpresoraApiTests`, `LaPrimeraImpresoraApiTests`, las de la Configuración y
  F2 (`VariasImpresorasEnLaCajaTests`, con `ImpresorasEnUnaTiendaNuevaTests`) y las de los trámites (`TramitesTests`, con varias colas).
- **`diagnosticar-impresoras`** (PapeleriaPos.Herramientas; la lógica, `Medicion/DiagnosticoImpresora`): para el fin de semana, lo que
  contesta cada impresora por la red, **solo leyendo** (GET de SNMP con los OID que lee el módulo y los que dicen el modelo y la serie,
  y la página de estado), y cómo la leería el módulo. Sus pruebas (`DiagnosticoImpresoraTests`) van con respuestas inventadas: nunca
  contra la tienda.

## Las tarjetas «Copias o celular»

Lo que ve el cajero y por qué: [docs/impresion.md](../../docs/impresion.md#celular-y-copias-sin-registrar-las-tarjetas-copias-o-celular)
(2026-11-08). Para trabajarlo:

- **`ConciliacionDelContador`** (núcleo, `ContadorSinRegistrar.cs`, sin base): con las lecturas del contador, lo registrado y las tarjetas de
  una impresora desde una hora, dice si sale una tarjeta (`Nueva`), cuáles se encogen (`Encoger`), lo que sobra y si conviene leerla
  pronto. Corta en otra serie, en un contador que baja y en un salto imposible (`CarasPorMinutoMaximas`). Con `Consumir` (unas copias que
  se acaban de registrar) solo encoge, sin esperar la pausa. Sus pruebas: `ConciliacionDelContadorTests`.
- **`AjustesDelContador`** (en `Impresora.ContadorJson`): `Activas`, `CoberturaBN`, `CoberturaColor`, `PausaSegundos` y `DesdeUtc` (desde
  cuándo cuenta: lo escribe la primera lectura, ponerlas, cambiar la IP o darla de alta otra vez). Vacío: lo de su modelo (puestas en la
  WF-6590). **`DetalleDelContador`** va en el `DetalleJson` de cada tarjeta: lo que se le cuenta (con su color), desde cuándo, con qué
  tinta se estimó y qué impresiones de las PC conocía.
- **Cada tarjeta es un `TrabajoImpresion` de tipo `TipoTrabajoImpresion.Contador`**: `CarasContadas` es lo que se le cuenta al contador y
  `Caras`, lo que se cobra (nunca más); `EnviadoUtc` y `ImpresoUtc`, la lectura de antes de la primera cara y la de la última. Va en la
  línea «Impresiones» (la venta separa solo las de tipo `Copia`). `CarasRegistradas` no la cuenta (no es registrado: es lo que faltaba).
- **`TarjetasDelContador`** (Datos): `RevisarAsync` (la vigilancia, con cada lectura; un candado por impresora para todo lo de sus
  tarjetas), `ConsumirAsync` (lo llama `RegistrarCopiasAsync`), `PartirAsync`, `CopiasParaLigarAsync`, `LigarAsync`, `Cambiar` (la
  Configuración) y `DeLaImpresoraAsync` (lo del día, en `ImpresoraDto.Contador`). El precio, con `CostCalculator` y los costos de la
  impresora, como unas copias del panel. Con Control Print no revisa las que comparte con él (`LaCompartenConControlPrint`: sin
  consumibles propios).
- **La vigilancia** (`VigilanciaImpresora`): después de cada lectura revisa las tarjetas; si hay caras que acomodar, la siguiente lectura es
  a los 10 s y de solo el contador (`ILectorImpresora.LeerContadorAsync`, `PrinterStatusReader.ReadCounterAsync`), que se guarda si el
  contador se movió, con los niveles de la última completa. Un trabajo que llega de una PC también la lee de cerca. La pausa se mide con
  la hora de la lectura (la de la vigilancia).
- **La API:** `POST /api/impresiones/{id}/contador/partir` (`SolicitudPartirTarjeta`), `GET …/contador/copias` (`CopiasParaLigarDto`),
  `POST …/contador/ligar` (`SolicitudLigarTarjeta`); `ImpresionPorCobrarDto.Contador` (`TarjetaDelContadorDto`);
  `SolicitudCambioImpresora.Contador` (`AjustesContadorDto`, a la bitácora) e `ImpresoraDto.Contador` (`ContadorDeImpresoraDto`).
- **La migración `TarjetasDelContador`** (20261108222936) agrega `Impresoras.ContadorJson`.
- **Las pruebas:** `ConciliacionDelContadorTests` y `TarjetasDelContadorTests` (las del módulo) y, en las del POS,
  `TarjetasDelContadorEnF2Tests` (con `ImpresorasDePrueba`: la tarjeta en F2, partirla con el teclado, las copias que se toman de ella,
  «Ya se cobró como copias» y la Configuración).

## Cotizar

Lo que se ve y por qué cotizar daba menos que imprimir: [docs/impresion.md](../../docs/impresion.md#cotizar-por-qué-daba-menos-que-imprimir)
(2026-11-08). Para trabajarlo:

- **El mismo cálculo que la impresión:** `RegistroCotizaciones.CotizarAsync` usa `QuoteCalculator.Calculate`, que arma un `JobAnalysis` y
  llama a `CostCalculator.Calculate` como el agente; con los costos de la impresora (`ServicioImpresora.CostosAsync`, con los de Control
  Print en la caja 2) y su corrección (`Impresora.FactorCotizacion`, que solo multiplica la cobertura). La página se ajusta a la hoja con
  su tamaño (`PageCoverage.WidthIn`/`HeightIn`, que pone `MedidorPdfWindows`; `QuoteCalculator.PrintedArea`). **Un cambio al cálculo del
  precio (márgenes, mínimo, redondeo) se hace en `CostCalculator`/`CostSettings` y llega solo a cotizar.**
- **Lo habitual:** `RegistroCotizaciones.HabitualesAsync` (lo más usado en los últimos trabajos de cada impresora y la impresora de la
  caja), en `GET /sucursales/{id}/impresiones/opciones?cajaId=` (`OpcionesImpresionDto.Habituales`).
- **Guardadas:** `CotizacionImpresion` (tabla `CotizacionesImpresion`): `POST /impresiones/cotizar` con `Id` y `Documento` la guarda (o la
  vuelve a guardar); con `Parcial` (lo medido mientras sigue) no. `GET /sucursales/{id}/impresiones/cotizaciones`, las de 15 días.
- **Ligar y cobrar:** `RegistroImpresiones.RegistrarAsync` llama a `RegistroCotizaciones.LigarAsync` antes de guardar el trabajo (no en
  los de un trámite); las reglas son puras, en `LoCotizado` (`Coincide`, `MismosAjustes`, `SeCobraSinPreguntar`, `Precision`). El trabajo
  guarda `CotizacionId`, `PrecioCotizadoCentavos`, `PrecioImpresoCentavos` y `CobraLoCotizado`; `PrecioCentavos` es lo que se cobra.
  `POST /impresiones/{id}/cotizado` cambia lo que se cobra.
- **La precisión:** `RegistroCotizaciones.PrecisionAsync` en `ImpresoraDto.PrecisionCotizar`; la corrección se cambia con
  `SolicitudCambioImpresora.FactorCotizacion` (con su renglón en la bitácora).
- **Las pruebas:** `CotizarTests` (Linux) y, en Windows, `MedidorPdfTests` (el avance con lo medido, el tamaño de la página y una A4
  ajustada a la carta).

## Control Print por la red

Control Print sigue en la caja principal mientras el POS no lo reemplace, y el módulo lo lee por su red como sus PC
«Conectadas» (protocolo 1): `ControlPrint/ClienteControlPrint.cs`. Qué hace y lo que se vio en la tienda:
[docs/impresion.md](../../docs/impresion.md#cómo-lee-el-pos-a-control-print). Lo importante para trabajarlo:

- **Solo lee, siempre** (el dueño, 2026-10-25): GET y la búsqueda de trabajos, y nada más. Fuera del saludo (un GET sin el
  código), todo sale por `EnviarAsync`, que rechaza lo demás antes de mandarlo (`EsSoloLectura`). No hay sesión, ni cobros,
  ni acciones: no se agregan.
- **Conectar:** `SaludarAsync` (sin el código: quién contesta y su certificado, que desde ahí queda fijado) y `UsarCodigo`
  (lo compara con la prueba del saludo, sin mandarlo), o `ConectarAsync` con las dos. El código va después en el encabezado de
  cada lectura y nunca en un mensaje; `LlevaElCodigo` dice si un texto lo lleva, escrito como sea, sin darlo (para no guardarlo).
  Un servidor que parece el código (`ProtocoloControlPrint.PareceCodigo`: puesto ahí por error) se rechaza sin buscarlo en la
  red ni repetirlo. Los errores son `ErrorControlPrint`, con su `Falla` y un mensaje para mostrar.
- **Los contratos** (`ContratosControlPrint.cs`) son los de Control Print 1.12 con nombres en español: cada campo dice con
  `[JsonPropertyName]` cómo se llama allá. Lo que mande un Control Print más nuevo que no se conozca queda en `Otros` (salvo en
  los usuarios, de los que solo se lee lo que los identifica), y un enum que no se conozca queda como `Desconocido`.
- **Los costos** (`CostosAsync`) llegan como `Medicion.CostSettings`, con una copia para cada quien, y se guardan en memoria
  hasta que Control Print avisa que cambiaron (lo que se vea en `CambiosAsync`), 5 minutos o `forzar`; sin conexión, los de
  antes, con `DeAntes`.
- **`recopilar-control-print`** (`RecopilacionControlPrint`, en Datos) lo usa para juntar todo en una carpeta con un SQLite
  (`ArchivoRecopilacion`); `PapeleriaPos.Herramientas` solo pone el teclado (el código sin que se vea) y Ctrl+C.
- **`analizar-control-print`** (`AnalisisControlPrint`, en Datos; 2026-11-03) lee ese SQLite de solo lectura y deja el informe para el
  dueño, sin documentos ni clientes; vuelve a calcular cada trabajo con su desglose y `CostCalculator`. Sus pruebas
  (`AnalisisControlPrintTests`) escriben una recopilación inventada con `ArchivoRecopilacion`.

### La cola de Control Print en la caja 2

Las tarjetas de su cola en F2 (el dueño, 2026-10-25; [cómo se ve y se
usa](../../docs/impresion.md#control-print-en-la-caja-2-sus-tarjetas-y-la-cola-de-la-caja-2)). Para trabajarlo:

- **`ColaControlPrint`** (núcleo, sin ASP.NET): con la sección «ControlPrint» y el código (solo de la variable de entorno
  `ControlPrint__Codigo`: `ServiciosImpresiones.CodigoDelEntorno` ignora uno en un archivo y lo avisa), saluda, fija el
  certificado (y guarda su huella junto a la base, `pos.controlprint`) y lee todos los por cobrar de los días que se ven
  (`Dias`, 2: hoy y ayer), de página en página (hasta `MaxPaginas`): el servicio quita lo cobrado aquí y ofrece hasta 200.
  Después espera los avisos de Control Print (`CambiosAsync`, 10 s) y vuelve a leer cuando cambia un trabajo y, aunque no
  avise nada, cada `ReleerCada` (20 s, en tiempo de la PC: Control Print 1.12 no avisa el «Cobrar» de una sola tarjeta); sin
  avisos, lee cada 10 s. Sin conexión lo dice (`Estado`) y lo vuelve a intentar. Con cada lectura le cuenta al servicio qué
  leyó (`AlLeer`, con una `LecturaControlPrint`) antes de publicarla, y cada `RevisarCobradosCada` (15 min, en la hora del
  servicio) también lo que sigue por cobrar de antes, hasta `DiasCobrados` (30). Guarda las miniaturas que se piden y da los
  costos (`CostosAsync`; los de fábrica de Control Print no, `AvisoCostos`), y antes de cobrar revisa los trabajos del ticket
  (`RevisarAsync`): todos a la vez, sin miniaturas (`LeerTrabajosAsync`: una búsqueda por la hora en que los vio, que allá
  está indexada) y con un tope; lo que contesta a tiempo cuenta y solo lo demás queda en `SinRespuesta` (`LecturaParcial`).
  Solo leyendo, como todo. Nunca el código: un texto que lo lleve (de un trabajo, de sus costos, el nombre del saludo) llega
  vacío (`LlevaElCodigo`, como en `recopilar-control-print`), y un `Servidor` que parezca el código (o no sea IP ni nombre de
  PC) no se busca ni se repite.
- **`TarjetaControlPrint`** arma cada tarjeta con los textos de Control Print (su resumen, «Revisar hojas», Especial…) y la
  versión de lo que se ve (con la misma, el servicio contesta 204 y la caja no vuelve a pintar). **`LotesDeImpresiones`**
  junta en lotes lo mandado a 2 minutos o menos, como Control Print.
- **`ControlPrintEnElServicio`** (Servicio) la corre como servicio de fondo y guarda sus costos como los de la sucursal
  cuando cambian (los de antes, en `HistorialCostosImpresion`). Al cobrar (`ParaCobrarAsync`, con `PresupuestoRevision`,
  medio segundo que `ApiCaja` le quita a la espera del folio de eleventa) arma los `TrabajoControlPrintParaCobrar` o lanza
  `ControlPrintCambio` (un 409 con `ControlPrintAlCobrarDto`: qué quitar y los precios de ahora); lo que Control Print no
  contestó se cobra con lo último que se leyó si es de `UltimaLecturaVale` (10 min) o menos y queda «sin revisar». Después
  de cada lectura (`RevisarLoCobradoAsync`) revisa lo cobrado aquí que dejó de estar por cobrar allá: si allá también se
  cobró, lo anota y lo avisa (`CobradasDosVeces`: F2, el chip de arriba, `IPosParaImpresiones.Avisar` con
  `AvisoImpresiones.CobradaDosVeces`, que el POS manda como `TipoAlerta.CobradaDosVeces`, y el registro); si no (no vendida,
  cancelada, borrada), queda revisado. Sin la sección no corre y todo dice «no configurado».
- **La API** (en `ApiImpresiones`): `GET /api/sucursales/{id}/impresiones/control-print` (la cola sin lo cobrado aquí; con
  `version`, 204 si no cambió), `GET …/impresiones/por-cobrar/cuantas` (cuántas hay de cada lado, sin las listas, para el
  chip de arriba y F2), `GET /api/impresiones/control-print/{número}/miniatura` (PNG o 204) y `GET /api/controlprint` (cómo
  lo ve el servicio; nunca el código). `POST /api/impresiones` pone el precio con los costos de Control Print si está
  configurado.
- **`TrabajosControlPrintCobrados`** (`TrabajoControlPrintCobrado`): lo que la caja recuerda que cobró (el número, cuándo lo
  vio Control Print, la venta, el precio, el costo, si eran copias del panel, si se cobró sin revisar y, si se soltó,
  cuándo), y lo que se vio después en Control Print (`RevisadoUtc`; si allá también se cobró, `CobradoEnControlPrintUtc` y
  quién). Un índice único sobre los que siguen cobrados impide que el mismo trabajo quede cobrado dos veces a la vez.
- **Las dos líneas** (2026-10-29): las impresiones y las copias del panel (`VentaLinea.EsCopias`) van aparte
  (`Venta.FijarImpresiones(…, copias)`); en el piloto, como IMP y COP (`Eleventa:ProductoImpresiones`,
  `Eleventa:ProductoCopias`). Devolver completa una suelta solo lo suyo (`ImpresionesEnLaVenta.LiberarAsync(venta,
  impresiones, copias)`).

## Las pruebas

```
dotnet test tests/Impresiones/PapeleriaPos.Impresiones.Pruebas
```

Corren en Linux y en Windows y solo dependen del módulo. Ahí están las traídas de Control Print (costo, cotización,
calibración, contador, verificación de hojas y la impresora por la red), la importación de su configuración y
`ModuloSinElPosTests`: el mapeo y los servicios sobre una base con solo las tablas del módulo (`BaseDelModulo`) y un POS
falso (`PosDePrueba`). Lo nuevo del módulo se prueba ahí.

Las del cliente de Control Print, de su cola, de sus tarjetas y de `recopilar-control-print` (`ControlPrint/`) van contra un
Control Print falso en la misma prueba (`ServidorControlPrintFalso`: Kestrel con HTTPS, un certificado de prueba y el
protocolo de su ServerHost escrito aparte del cliente, con datos inventados en `DatosDeControlPrint` y `PorCobrarDePrueba`).
Anota cada petición, y una que escriba (una acción, un cobro, la sesión, un PUT) hace fallar la prueba al terminar, aunque la
prueba no lo revise. Las del POS lo traen (los mismos archivos, enlazados) para las tarjetas en el servicio, en la pantalla y
en eleventa (`ControlPrintEnLaCajaTests`, `TarjetasControlPrintEnLaVentaTests`, `ImpresionesEnEleventaTests`). Nunca van
contra el Control Print de la tienda.

Las del agente (el spool, el PrintTicket y medir un PDF) solo corren en Windows, en el CI:

```
dotnet test tests/Impresiones/PapeleriaPos.Impresiones.Windows.Pruebas
```

Antes de proponer un cambio, también las del POS, que pasan por el servicio de verdad (la API de impresiones, la
impresora y sus avisos, el cobro, las devoluciones, el resumen del día y la base de la prueba):

```
dotnet test tests/PapeleriaPos.Pruebas
```

En Linux, compilar toda la solución pide `dotnet build -p:EnableWindowsTargeting=true` (el agente y la caja son de
Windows); probar solo el módulo o el POS, no.

## Cambiar el esquema

Las tablas del módulo (`TrabajosImpresion`, `ConfiguracionesImpresion`, `Impresoras`, `HistorialCostosImpresion`, `LecturasImpresora`,
`TrabajosControlPrintCobrados` y `CotizacionesImpresion`) viven en la base del POS, y sus migraciones en `src/PapeleriaPos.Datos/Migraciones`. Para cambiar una:

1. Cambia la clase (por ejemplo `TrabajoImpresion.cs`) y, si hace falta, su mapeo en `ModeloImpresiones.cs`: el nombre
   de la tabla, la llave, la precisión y los índices.
2. Si la tabla nueva o la columna nueva apunta a una tabla del POS (sucursal, caja, venta), su llave foránea va en
   `src/PapeleriaPos.Datos/Configuracion/ImpresionesConfiguracion.cs`, no en el módulo.
3. Crea la migración en `PapeleriaPos.Datos`:

   ```
   dotnet tool restore
   dotnet ef migrations add <Nombre> --context PosDbContext -p src/PapeleriaPos.Datos -s src/PapeleriaPos.Datos -o Migraciones
   ```

4. Revisa que la migración solo toque las tablas del módulo. La primera que se haga después de separarlo también
   reescribe la foto del modelo (`PosDbContextModelSnapshot.cs`) con los nombres nuevos de las clases (antes estaban en
   el núcleo del POS): eso es esperado y no cambia la base.

Si se te olvida, `MigracionesTests.El_modelo_no_tiene_cambios_sin_su_migracion` (en las pruebas del POS) falla. Si otra
rama también agregó una migración, al juntarlas hay que volver a crear la tuya encima de la suya: la foto del modelo es
una sola para toda la base.

## Lo que se toca fuera del módulo

| Archivo | Cuándo |
|---|---|
| `src/PapeleriaPos.Datos/Migraciones/` | Con cada cambio al esquema ([arriba](#cambiar-el-esquema)) |
| `src/PapeleriaPos.Datos/Configuracion/ImpresionesConfiguracion.cs` | Si una tabla del módulo apunta a una del POS |
| `src/PapeleriaPos.Servicio/ApiImpresionesDelCelular.cs`, `ApiCobroDelCelular.cs` y `ApiTicketsDelCelular.cs` (las impresiones en el celular, 2026-11-28: leerlas sin costos, llevarlas al cotizar, cobrar y mandar, y su estado); `PapeleriaPos.Interfaz/Componentes/PantallaVenta.razor` (`ImpresionesDelCelularAsync`: el ticket mandado con impresiones) | Si cambia lo que el celular ve o lleva de las impresiones (docs/celular-como-caja.md, paso 13). La marca «en el ticket de» vive en el módulo (`ImpresionesEnElCelular`) |
| `src/PapeleriaPos.Nucleo/Avisos/Aviso.cs`, `src/PapeleriaPos.Datos/RegistroAvisos.cs` (y `Configuracion/AvisosConfiguracion.cs`), `src/PapeleriaPos.Servicio/ApiAvisos.cs` | El registro de los avisos del «!» (2026-11-28): es del POS, para todos los módulos. Solo si cambia el registro |
| `src/PapeleriaPos.Interfaz/Componentes/AvisosArriba.razor` (el «!» y «Anotar el papel»), `PantallaVenta.razor` (donde va), `ModuloCaja.cs` y `wwwroot/caja.js` (Alt+A y las teclas del menú) | Si cambia el «!» o una acción de un aviso del módulo |
| `src/PapeleriaPos.Datos/ImpresionesDelPos.cs` | Si el puerto cambia (`PosParaImpresiones`), si un aviso nuevo necesita su propio tipo de alerta del POS (mientras, sale como aviso de la impresora), o si hay un servicio nuevo del módulo que arme el POS |
| `src/PapeleriaPos.Datos/RegistroCaja.cs`, `RegistroDevoluciones.cs` y el resumen del día, `src/PapeleriaPos.Servicio/ApiCaja.cs` | Solo si cambia [la fachada](#la-fachada-para-la-venta) (con Control Print: `ApiCaja` revisa sus trabajos antes de cobrar y, en el piloto, arma la línea como IMP) |
| `src/PapeleriaPos.Nucleo/Ventas/Venta.cs` (`FijarImpresiones`, `ImpresionesComoProducto`), `LineaDeImpresiones.cs` y `Devolucion.cs` (`LiberaImpresiones`, la línea se devuelve completa) | Si cambia cómo es la línea «Impresiones» |
| `src/PapeleriaPos.Eleventa` (`VentasParaEleventa`, `EnvioEleventa`: la línea de impresiones como IMP, con su nombre; `DevolucionesConEleventa`: la vuelta) | Si cambia cómo llega la línea de impresiones a eleventa en el piloto |
| `instalacion/poner-codigo-controlprint.ps1` (y su copia junto al servicio, en `PapeleriaPos.Servicio.csproj`) | Si cambia la sección «ControlPrint» o `GET /api/controlprint` |
| `src/PapeleriaPos.Servicio/Program.cs` | Ya llama a `AgregarImpresiones` y monta la API: solo si eso cambia |
| `src/PapeleriaPos.Interfaz` (`ClienteCaja.cs`, `Transporte.cs`, `TicketsEnEspera.cs`, `Componentes/ImpresionesPorCobrar.razor`, `TarjetaDelContador.razor`, `ConfiguracionImpresora.razor`, `ProbadorCurvas.razor` y `GraficaCurva.razor` (las curvas del margen), `Cotizar.razor`, `PantallaVenta.razor`, `EstadoCaja.razor`, `DevolverCancelar.razor`, `wwwroot/caja.css`) | Si cambian los contratos o la API que usa la interfaz: con quien la trabaja |
| `src/PapeleriaPos.Interfaz/TramiteEnCurso.cs` (arma el nombre del trabajo de un trámite con `TrabajoDeTramite` y lo anota en `TrabajosDeTramites` antes de mandarlo), `src/PapeleriaPos.Caja/MainWindow.xaml.cs` (le da el mismo `TrabajosDeTramites` al agente) y `ConfiguracionImpresora.razor` («Incluida en su trámite») | Si cambia cómo se nombra, se anota o se reconoce el trabajo de un trámite |
| `src/PapeleriaPos.Caja/MainWindow.xaml.cs` | Si cambia cómo se arrancan los agentes (uno por cola de `ColasDeEstaCaja`, con `AgentesDeLasColas`; sus avisos van al registro de la caja) o el medidor de PDF |
| `src/PapeleriaPos.Caja/ColasDeEstaPcDeWindows.cs`, `src/PapeleriaPos.Interfaz/Componentes/ColasDeEstaPc.razor` | Si cambia «Colas de esta PC»: cómo se leen las colas, cómo se guarda o cómo se pide «Conservar» como administrador |
| `src/PapeleriaPos.Herramientas` (`Program.cs`: `importar-control-print`, `recopilar-control-print`, que solo pone el teclado y Ctrl+C, `analizar-control-print` y `diagnosticar-impresoras`, que solo pone la red; `Prueba/PreparacionPrueba.cs`: las 4 impresiones por cobrar de la base de la prueba) | Si cambia lo que usan |
| `scripts/recopilar-control-print.cmd` y `.github/workflows/herramientas.yml` (las herramientas en un solo `.exe` para la caja 2) | Si cambian las opciones de `recopilar-control-print` |
| `tests/PapeleriaPos.Pruebas` (`Servicio/ImpresionesApiTests.cs`, `ImpresoraApiTests.cs`, `PruebaApiTests.cs`, `ControlPrintEnLaCajaTests.cs`, `ImpresionesEnEleventaTests.cs`, `CostosImpresionApiTests.cs`, `CurvasDelMargenApiTests.cs`, `Interfaz/TarjetasControlPrintEnLaVentaTests.cs`, `TiendaNuevaEnLaCajaTests.cs` (el editor de costos), `CurvasDelMargenEnLaCajaTests.cs`; y `PapeleriaPos.Pruebas.csproj`, que enlaza el Control Print falso) | Si cambia lo que la API responde |
| `PapeleriaPos.slnx` y `.github/workflows/pruebas.yml` | Con un proyecto nuevo o un proyecto de pruebas nuevo |
