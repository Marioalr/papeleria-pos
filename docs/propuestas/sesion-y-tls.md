# La sesión de quien entra y TLS (grupo 2G, diseño)

> **Propuesta, sin programar** (2026-12-04). Es el diseño del grupo 2G de la corrección de la auditoría 2
> ([informe](../auditorias/auditoria-2-informe.md)), escrito contra `main` `221ed90a` y la app en `e2be18e` (0.5.10). Lo
> marcado **«decidido, por revisar»** es recomendación mía que el dueño todavía no contesta; lo marcado **«decidido (dueño)»**
> lo contestó el dueño el 2026-12-04 ([para el dueño](#para-el-dueño)). Lo revisa la sesión que fusiona y
> lo aprueba el dueño antes de programar. El código lo hace el agente de 2A cuando 2A se fusione, y se fusiona el último de la
> ola 2. Aquí no se cambia nada del programa.
>
> **Segunda vuelta** (el mismo día): con la revisión de la sesión que fusiona (sus puntos A a G). Lo nuevo de fondo: lo que ya
> viajó en claro se cambia ([decisión 2](#2-lo-que-ya-viajó-en-claro)), la transición se cierra por llave y con plazo
> ([decisión 6](#6-la-transición)), el PIN de quien administra deja de ir en la copia de la caja 2
> ([decisión 4](#4-la-sesión-de-las-cajas-la-app-y-los-guiones)), el alta confirma una huella larga antes del PIN, y el filtro
> queda cerrado por omisión.
>
> **Tercera vuelta** (el mismo día): con la segunda revisión (R1 a R8). El alta y `POST /api/sesion` ya no se aceptan por el
> HTTP de la red; quien administra pone su PIN nuevo en la principal antes de cualquier otra cosa; el tipo de equipo lo dice el
> alta y lo decide una sola función; y la lista de archivos se completa, con lo que 3G también espera a 2G.
>
> **Cuarta vuelta** (el mismo día): con la tercera revisión (T1 a T5). La caja principal estrena su llave por `localhost` y el
> cierre nunca la deja sin entrar; después de restaurar un respaldo de antes de 2G, la tienda se levanta desde la propia
> principal, sin técnico; el PIN nuevo tiene que ser distinto; y la marca del PIN va donde una caja vieja la puede leer.

## Qué resuelve

Cinco hallazgos de la auditoría 2, con las decisiones D1 y D2 del dueño (2026-12-03):

| Hallazgo | Qué pasa hoy | Qué hace este diseño |
|---|---|---|
| **A6-10** (alto), la sesión completa | El servicio sabe qué caja llama por su llave, pero quién es la persona lo dice la petición (`usuarioId`) | Al entrar con PIN, una sesión con vencimiento, atada a la llave del equipo. El `usuarioId` de la petición deja de contar |
| **A6-12** (alto) | Todo viaja en claro por la red de la tienda: la llave de cada caja, los PIN, la copia | TLS con el certificado propio del servicio, fijado en las cajas y en la app; y lo que ya viajó en claro se cambia |
| **A6-17** (bajo; alto en modo servidor) | «Esta PC» se decide solo por la dirección 127.0.0.1 | Desde la misma PC, sin sesión solo se entra con PIN y se leen estados que no dicen nada privado |
| **A6-13** (medio) | Cualquier cuenta de Windows de la PC abre la llave de la caja | La llave y la carpeta de la caja, de la cuenta que la usa (decidido por el dueño, [pregunta 2](#para-el-dueño)) |
| **A9-06** (medio) | Sin conexión, la caja 2 decide con una copia que cualquier cuenta puede cambiar | La copia firmada por el servicio, sin el PIN de quien administra; la carpeta, como A6-13 |

- **D1:** «la recomendada»: lo mínimo ya (2A) y **la sesión completa antes del central** (aquí).
- **D2:** los clientes no usan el Wi-Fi, pero los empleados sí, y el dueño no acepta confiar en que nadie mal intencionado
  se conecte. **El HTTP en claro no se acepta.**
- **Requisito nuevo** (de la sesión que fusiona, para el panel del central, #338): que la sesión y el TLS **sirvan
  también a un navegador**: una cookie, un formulario de entrada y un certificado propio que se instala una vez por
  aparato.

## En una página

- **TLS, no peticiones firmadas.** Firmar evita que alguien cambie o repita una petición, pero no esconde nada: los PIN, la
  llave de la caja y la copia seguirían en claro, y D2 no lo acepta. Un navegador, además, no puede firmar.
- **El certificado de la tienda sale de una llave que ya existe.** El servicio ya tiene su llave propia (`pos.llave`) y cada
  caja y cada celular guardan su parte pública desde el alta. El certificado se hace con esa llave al arrancar, y las cajas y
  la app comprueban que sea esa. No hay nada que repartir, ni depende de internet ni de la hora de la PC.
- **Lo que ya viajó en claro se cambia.** TLS no cambia ninguna llave ni ningún PIN. Por eso cada equipo estrena llave en su
  primera conexión TLS (en dos pasos que aguantan un corte), y la llave vieja muere ahí. Quien administra pone PIN nuevo en la
  propia caja principal antes de poder hacer otra cosa, y por el HTTP de la red ya no entra.
- **La transición se cierra por llave y con plazo.** Mientras un equipo no se actualice, su llave vieja sigue sirviendo por
  HTTP como hoy, para los cajeros, pero nunca da una sesión, y el alta ya no se acepta por ahí. Una llave nueva solo sirve por
  TLS. A los 7 días el HTTP de la red se cierra aunque falte alguien.
- **La sesión:** al entrar con su ficha y su PIN, la caja recibe una sesión que vale solo con la llave de esa caja, vence
  sola y se cierra al salir o al entrar otra persona en esa caja. Viaja en una cabecera, nunca en la dirección.
- **El PIN queda como lo único entre una persona y su cuenta.** Por eso la copia de la caja 2 ya no lleva el PIN de quien
  administra (decidido por el dueño, [pregunta 3](#para-el-dueño)), y 2A pone el freno por cuenta y un PIN más largo para
  esas cuentas.
- **Un solo punto para el `usuarioId`, cerrado por omisión.** Todos los grupos de rutas pasan por `ConErrores()`. Ahí se
  registra un filtro que decide al armar cada ruta qué argumentos son de una persona y los compara con quien entró. De las
  245 rutas que reciben un id de persona, 232 lo usan para quien hace la acción, con nombres de una lista cerrada. Lo que no
  sigue la regla va en una sola tabla, y una prueba recorre todas las rutas. **Por esto, los archivos de las rutas no
  cambian.**
- **El alta** confirma una huella larga del certificado antes de pedir el PIN, y nunca baja a HTTP.
- **El celular no cambia para el cajero.** Hoy no manda quién es (cobra a nombre del cajero del turno, decisión vigente
  A5-D1). Con TLS, su llave viaja cifrada; y si alguna vez manda un id de persona, se rechaza.
- **El navegador:** cookie del propio ASP.NET, formularios con su ficha, y **una raíz de un solo uso** que se instala una
  vez en cada aparato: firma el certificado del central y su llave se borra en ese momento.
- **La primera conexión TLS de cada programa** tarda segundos en Windows (7.7 s en el CI; luego 0.07 a 0.5 s). Cada
  programa la hace al abrir, con plazo amplio, antes de que alguien la necesite. Después, los plazos de hoy.
- **R4:** de la ola 3, **3E** (la app y `Transporte.cs`) espera a 2G. **3G** arranca; solo su cambio de `ApiCajas.cs`
  (`/api/estado`, A6-19) espera a que 2G se fusione. Los demás arrancan.

## Lo que encontré en el código y cambia el diseño

1. **El servicio ya tiene una llave propia y las cajas ya la conocen.** `LlaveDelServicio` es una llave ECDSA P-256 que se
   hace sola la primera vez, se guarda junto a la base en `pos.llave` (fuera de la base y de sus respaldos) y firma la
   prueba de identidad (`/api/identidad`). La caja guarda su parte pública en `caja.json` (`LlaveDelServicio`) y la app en su
   alta (`Alta.llaveDelServicio`). La mudanza ya la reescribe (`CajaJson.cs`, `IdentidadDeLaPrincipal.cs`). **Es justo lo
   que un certificado fijado necesita.**
2. **Todos los grupos de rutas pasan por `ConErrores()`** (`ApiControl.cs`), y casi todos también por `SoloSuCaja()`
   (`SeguridadCajas.cs`), incluida la API de impresiones. `SoloSuCaja` compara el `CajaId` del cuerpo y el `cajaId` y el
   `turnoId` de la ruta contra la caja de la llave (2G le agrega la consulta). No lo llevan los
   grupos de `ApiCajas.cs` (el alta, quitar un equipo), `ApiRed.cs` (la identidad) ni `ApiPrueba.cs` (solo el modo de prueba).
   Un filtro registrado en `ConErrores` llega a todas las rutas de la tienda.
3. **La app no manda quién es.** `SolicitudCobrar.cajeroId`, `SolicitudImprimir.cajeroId`, `SolicitudMandarConteo.usuarioId` y
   `SolicitudFoto.usuarioId` existen en sus contratos, pero la app nunca los llena. Lo que cobra va a nombre del cajero del
   turno (A5-D1). El paquete que le manda el servicio sí trae los usuarios con su `PinHash` (`GET /api/cajas/{cajaId}/paquete`);
   la app los descarta, y quitarlos es de 2A (A6-11).
4. **«Un celular» no es un dato guardado:** el servicio lo reconoce como una caja que nunca ha abierto un turno
   (`ApiCobroDelCelular.ElCelularAsync`).
5. **Ya hay una página para el navegador en la red de la tienda:** `/conteo` (`ConteoCelular.razor`, `EntradaCelular.razor`),
   el conteo desde el celular por `http://<ip>:5080/conteo`, con usuario y PIN, y una llave en memoria
   (`SesionesCelular`, 8 horas). La caja de prueba abre además el 5180 a la red para el suyo (`prueba.iss`). Con D2 no puede
   seguir en claro: el dueño decidió quitarlo de la red ([pregunta 1](#para-el-dueño)).
6. **La IP de la caja principal cambia** (DHCP; la caja y la app ya la vuelven a buscar: `ReencuentroDeLaPrincipal.cs`,
   `Descubrimiento.kt`). Un certificado fijado por su llave no depende de la dirección. Uno para un navegador sí.
7. **La caja espera muy poco.** Leer tiene 800 ms y escribir 2.5 s (`Transporte.PlazoLectura`, `PlazoEscritura`); conectar,
   2 s y 3 s (`RedCaja.Crear`). Una conexión se cierra a los 30 s sin usarse y vive 2 minutos (`RedCaja`). Si la primera
   conexión TLS cae dentro de esos plazos, la caja se pasa a vender sin conexión. Y `RedCaja.Manejador` no apaga las
   redirecciones (solo el proxy); la de prueba sí (`RedDeLaCaja.cs`).
8. **Kestrel en Windows no acepta cualquier llave.** Con una llave «efímera» (la que da `CreateSelfSigned` sin más),
   Schannel falla el saludo con «No credentials are available in the security package» (página de Microsoft sobre
   `SslStream`). La prueba de Windows tiene que cubrirlo.
9. **La carpeta de la caja deja escribir a todas las cuentas** (`instalar-caja.ps1:71`, `instalar-servicio.ps1:115`, grupo
   Usuarios con modificar) y la llave va con DPAPI de la máquina (`MainWindow.xaml.cs`, `ConfiguracionCaja.Llave`). En
   cambio, la carpeta del servicio ya es solo del sistema y de Administradores (`instalar-servicio.ps1:88`): `pos.llave` no
   la lee una cuenta común.
10. **El PIN es corto, y la copia de la caja 2 lleva el de todos, guardado con su hash** (`CopiaDeLaCaja.cs`, en el
    servicio). Un freno de intentos en el servicio no cubre una copia que está fuera del servicio.
11. **Las llaves de las cajas** se guardan en la base como su huella (`Cajas.LlaveHuella`, SHA-256 en hexadecimal, 64
    caracteres), y `LlavesDeCajas` las recuerda 2 minutos para no leer la base en cada petición.
12. **La conexión de la caja (`ConexionCaja`) es una sola por proceso** (`ModuloCaja.cs`). En la ventana de Windows es una
    sola caja, pero en el servicio la comparten todos los navegadores (la caja en el navegador y los celulares de `/conteo`), y
    la llave de la página es una por proceso. `ClienteCaja`, en cambio, es uno por circuito.
13. **El aviso por UDP del descubrimiento dice el puerto de la primera dirección de Kestrel**, sin mirar si es HTTP o TLS
    (`TareasDeFondo.cs`, de 2F).
14. **Otros que preguntan por el 5080 de otra PC:** la búsqueda del instalador (`BusquedaDeLaPrincipal.cs`), la revisión de la
    mudanza (`BaseVivaEnOtraPc.cs`, `RevisionDeLaMudanza.cs`, que comprueban que una base no quede viva en dos PC), la caja al
    buscar la principal (`Descubrimiento.cs` arma `http://`), y las ayudas del CI (`.github/instalacion/ayudas.ps1`,
    `mudanza.ps1`).
15. **Las dos excepciones «desde esta PC»** (`SeguridadCajas.SinLlaveDesdeEstaPc`) son el modo de prueba y lo que usan los
    guiones y las guías en Edge: entrar con PIN (`POST /api/sesion`), los respaldos de `juntar-datos-piloto.ps1` y cuatro
    lecturas de estado.

## Las decisiones

### 1. TLS con el certificado propio del servicio, fijado

*Decidido, por revisar.*

**Por qué TLS y no peticiones firmadas:**

| | TLS con certificado fijado | Peticiones firmadas con algo que no se repite |
|---|---|---|
| Esconde los PIN, la llave, la copia y los datos de clientes | Sí | **No**: viajan en claro (D2 no lo acepta) |
| Evita que alguien en medio cambie o repita | Sí | Sí, si cada ruta firma todo lo que importa |
| Sirve a un navegador | Sí, con el certificado instalado | **No**: una página no puede guardar el secreto para firmar |
| Lo que hay que escribir | Lo da .NET y Android; falta fijar la llave | Un protocolo propio, en tres clientes, con sus relojes |

**En el servicio de la tienda:**

- Kestrel atiende **TLS en un puerto nuevo**, por ejemplo `https://<ip>:5082`, además del 5080 de hoy
  ([transición](#6-la-transición)). El firewall abre ese puerto solo a la subred local, como el 5080, en los dos lugares
  donde hoy se abre el 5080: `instalar-servicio.ps1` y la actualización (`instalar-pc.ps1`).
- **El 5080 sigue siendo la primera dirección de Kestrel**, para que el aviso por UDP (hallazgo 13) no cambie. Las cajas
  nuevas no usan ese puerto para hablar: buscan el TLS en la misma IP.
- **Por TLS solo se sirve `/api`.** Las páginas (`/conteo`, `/_blazor`, los archivos) no salen por ese puerto.
- **El certificado se hace al arrancar** con la llave de `pos.llave`: firmado por sí mismo, con un nombre neutro
  («Papelería POS») y vigente de un día antes a diez años después. No se guarda en ningún archivo: cada arranque hace uno
  nuevo con la misma llave, y para las cajas es el mismo. En Windows se carga de forma que Schannel lo acepte (hallazgo 8).
  Si para eso Windows guarda una copia de la llave en su almacén, que sea una sola, del sistema, y que una cuenta común no la
  pueda leer, igual que `pos.llave`: la prueba de Windows lo revisa.
- TLS 1.2 y 1.3, lo que traigan Windows y Android. Nada más viejo.
- **La ventana de la caja principal** sigue hablando con su servicio por `http://localhost:5080`: no sale de la PC, y así no
  paga el primer saludo. **Supuesto:** en la misma PC, `localhost` no prueba quién contesta; quien pudiera poner otro programa
  en ese puerto ya puede leer lo que la caja lee (A6-13).

**En las cajas, el instalador y la app:**

- Se conectan a `https://<ip>:<puerto>` y **aceptan el certificado solo si su llave pública es la guardada**, comparada en
  tiempo constante. El nombre, las fechas y la cadena no cuentan: la dirección cambia, la PC puede no tener la hora bien y no
  hay autoridad de por medio.
- En .NET es la función que valida el certificado del cliente HTTP (`RemoteCertificateValidationCallback`). En la app, un
  administrador de confianza propio de OkHttp que acepta esa llave y nada más, y su propia revisión del nombre
  (`hostnameVerifier`), las dos **solo en el cliente de la caja principal**: el de GitHub sigue con la validación normal. La
  regla de la auditoría para el central sigue: **nada que «acepte cualquier certificado»**.
- **Sin proxy y sin redirecciones.** El proxy ya va apagado; las redirecciones hay que apagarlas en `RedCaja` (hallazgo 7).
- **Al guardar o cambiar la llave del servicio**, la caja tira las conexiones abiertas: la llave se revisa al abrir una
  conexión, y una conexión vive hasta 2 minutos.

**Una firma, un uso.** Cada cosa que firma la llave del servicio lleva su propio prefijo y su versión: la identidad 1 y 2, la
copia, el cambio de llave del servicio. TLS firma con su propio contexto. Así una firma de un uso no sirve para otro.

**La identidad versión 2, atada al certificado.** Hoy la prueba de identidad (`ApiRed.cs`, `/api/identidad`) es un HMAC con la
huella de la llave de la caja sobre la versión, la caja, el reto y la dirección, más una firma con la llave del servicio. En la
versión 2:

- **el HMAC cubre también la llave pública del certificado** de la conexión. El servicio pone la suya; la caja calcula lo
  esperado con la que vio. Si alguien se mete en medio con otro certificado, lo que el servicio de verdad contesta ya no
  cuadra, y ese alguien no puede calcularlo sin la huella de la llave de la caja;
- dice el puerto TLS, firmado;
- **la clave del HMAC** es, como hoy, la huella guardada de la llave de la caja (`ApiRed.cs`): en la versión 2, la de la forma
  nueva ([decisión 2](#2-lo-que-ya-viajó-en-claro)), sin la marca del tipo de equipo. El servicio, la caja y la app la
  calculan con **la misma función**: `LlaveCaja.Huella` en el Núcleo, que usan el servicio y `Descubrimiento.cs`, y su copia en
  `Identidad.kt`, con los mismos casos de prueba en los dos repositorios. La versión 1, mientras dura la transición, sigue con
  la forma vieja (SHA-256 en hexadecimal): solo se firma para una llave de esa forma.

La versión 2 contesta con un contrato nuevo, en un archivo nuevo: `IdentidadServicioDto` (`Contratos.cs`) no cambia.

**Un equipo que todavía no guarda la llave del servicio** (dado de alta antes de que existiera `pos.llave` y que nunca la
aprendió) no tiene contra qué fijar. **Ese camino se quita:** en la visita del cambio, la pantalla de la caja y la de la app
dicen si la tienen guardada, y el que no, se da de alta otra vez. Desde aquí no se sabe cuántos son: la caja principal no lo
sabe, solo cada equipo.

**Bajar a HTTP.** Un equipo que ya guarda la llave del servicio solo habla por HTTP si la caja principal le prueba, con su
firma, que es una versión sin TLS: una prueba de identidad versión 1 válida con la llave guardada. La caja principal nueva
**solo firma la versión 1 para una caja que todavía no ha entrado por TLS** (su llave es de la forma vieja,
[decisión 2](#2-lo-que-ya-viajó-en-claro)). Sin esa firma, el equipo no baja: dice que no encuentra la principal.
**En cuanto la ve una vez por TLS, ya no baja nunca** con esa principal.

**El alta de una caja o un celular nuevo.** Todavía no hay llave guardada, así que en ese momento se confía en la primera. Para
cerrar ese hueco, en este orden, *decidido, por revisar*:

1. El equipo nuevo se conecta por TLS (un alta nunca baja a HTTP) y calcula la **huella larga** de la llave del certificado
   de esa conexión: 20 caracteres en grupos de 4, del alfabeto base32 sin letras que se confundan (100 bits). La de hoy son 8
   caracteres (`Descubrimiento.HuellaDeLaLlave`): sirve para la bitácora, no para esto.
2. La caja principal enseña la misma huella en Configuración › Cajas. El celular, además, puede leerla con la cámara de un
   código QR que enseña esa pantalla, con la llave completa.
3. Quien da de alta (el dueño) las compara y confirma. **Hasta entonces el campo del PIN no se habilita.**
4. El usuario y el PIN van por **esa misma conexión** fijada (hoy salen en el primer paso, `POST /api/alta/opciones`).
5. La llave del servicio que llega en la respuesta del alta tiene que ser la del certificado; si no, no se guarda nada.

El alta es rara (una caja nueva, un celular nuevo) y ya la hace el dueño en persona.

**Del lado del servicio**, desde su primer arranque:

- **el alta (`/api/alta/opciones` y `/api/alta`) solo se acepta por TLS o desde la misma PC.** Por el HTTP de la red se
  rechaza con el código `actualiza-este-equipo` y el mensaje «Actualiza este equipo para darlo de alta: la caja principal ya
  solo da de alta cifrado». La caja y la app viejas enseñan tal cual el mensaje del servicio;
- **quien da de alta tiene que haber puesto ya su PIN nuevo** ([decisión 2](#2-lo-que-ya-viajó-en-claro), b), salvo la caja
  principal desde su misma PC, que lo pide ahí mismo («El arranque en la misma PC»);
- **el alta dice el tipo de equipo**, caja o celular. Lo mandan en la dirección del alta (`?tipo=caja` o `?tipo=celular`)
  los tres que dan de alta: la caja (`ConfigurarCaja.razor`), la app y el simulador (`SimuladorCajas.cs`); no hay otro en el
  instalador ni en los guiones. **Sin `?tipo=`, el alta se rechaza:** nunca toma un valor por omisión. El tipo queda en la
  forma de la huella de su llave. Va en la dirección y no en `SolicitudAltaCaja` para no tocar `Contratos.cs`, que comparten
  muchos grupos. `ApiCajas.cs` lo lee y lo pasa a `Caja.DarDeAlta`; la tienda nueva (`RegistroTiendaNueva.cs`) da de alta a
  la principal como caja.

**Si `pos.llave` se filtrara**, alguien podría hacerse pasar por la caja principal sin dejar rastro. Lo que la protege:

- la carpeta del servicio es solo del sistema y de Administradores (hallazgo 9), así que **la cuenta con que se trabaja a
  diario en la caja principal no debe ser administradora**. La parte B (1.3) lo revisa;
- **un cambio de llave firmado por la anterior:** el servicio hace una llave nueva y manda a cada equipo la nueva firmada con
  la vieja; el equipo la cambia en su `caja.json` o en su alta. Sirve para un cambio planeado. Si se sabe que la vieja se
  filtró, esa firma ya no prueba nada: todos los equipos se dan de alta otra vez.

**Lo que no cambia:** la subida al central sigue por `http://` dentro de NetBird, como está aprobado: NetBird ya cifra ese
tramo desde la misma caja principal, y el Wi-Fi solo ve el túnel. Con `https://` hacia un central expuesto por internet sigue
la validación normal del certificado (decisión del 2026-12-03).

### 2. Lo que ya viajó en claro

*Decidido, por revisar.* Hasta hoy la llave de cada caja y de cada celular, los PIN y la copia de la caja 2 viajaron en claro
por el Wi-Fi (A6-12). TLS y la sesión no cambian ninguna llave ni ningún PIN: lo que alguien ya tenga lo sigue teniendo. Por
eso, tres cosas:

**a. Una llave nueva para cada equipo, en su primera conexión TLS.** La ventana de la caja principal, que habla con su
servicio por `localhost`, estrena la suya ahí, al primer arranque de la versión nueva, igual. En dos pasos que aguantan un
corte:

1. El equipo hace una llave nueva al azar y la guarda **junto** a la vieja, sin borrar nada. Por TLS, con la vieja, le pide
   al servicio que la acepte. El servicio la anota como pendiente, en memoria, sin borrar la vieja.
2. El equipo confirma **usando la nueva**. Solo entonces el servicio guarda su huella en lugar de la vieja, y la vieja muere.

Si algo se corta antes del paso 2, el equipo sigue con la vieja y vuelve a empezar. Si el servicio se reinicia entre los dos
pasos, olvida la pendiente y el equipo vuelve a empezar. Cada cambio de llave queda en la bitácora con el nombre del equipo,
y Configuración › Cajas dice cuándo estrenó llave cada uno.

**Si otro estrenó antes con la llave vieja,** el equipo de verdad encuentra que su llave ya no sirve y lo dice en su franja.

- **El remedio mata la llave del que se adelantó:** el dueño lo da de alta otra vez **sobre la misma caja**, porque el alta
  reemplaza la llave (`Caja.DarDeAlta`), o le quita el equipo primero. Darlo de alta como caja nueva dejaría viva la otra
  llave, y la pantalla del alta lo advierte.
- **La caja principal también lo ve:** el servicio recuerda cada huella reemplazada, en el archivo de la transición
  ([decisión 6](#6-la-transición)). Si una llave reemplazada vuelve a llegar, prende el «!» con el nombre del equipo.

**Sin migración: la forma de la huella dice si la llave es nueva.** La llave nueva se guarda en la misma columna
(`Cajas.LlaveHuella`), pero con otra forma: un prefijo y otra codificación de su SHA-256 con su propio contexto, que cabe en
los 64 caracteres. Una huella de la forma vieja es una llave de antes de 2G; una de la forma nueva, una que solo sirve por
TLS. Las altas nuevas ya nacen con la forma nueva. La forma nueva dice también **el tipo de equipo, caja o celular**
([decisión 4](#4-la-sesión-de-las-cajas-la-app-y-los-guiones)). La calcula una sola función, `LlaveCaja.Huella`
(`Turno.cs`, en el Núcleo), y la escriben `Caja.DarDeAlta` (el alta y la tienda nueva) y el cambio de llave. `SeguridadCajas.cs`
y `LlavesDeCajas.cs` solo la buscan, en sus dos formas.

**b. PIN nuevo para quien administra, antes de cualquier otra cosa.** Desde el primer arranque del servicio nuevo:

- **quien tiene permisos de administración no entra ni autoriza por el HTTP de la red.** Una caja sin actualizar queda solo
  para los cajeros, y dice «Actualiza esta caja para entrar como administrador»;
- **una cuenta con permisos de administración cuyo PIN es de antes de 2G** solo entra en la propia caja principal (desde la
  misma PC), y lo primero que hace ahí es poner su PIN nuevo. Hasta entonces no entra por TLS, no autoriza y no da de alta,
  salvo el arranque en la misma PC (abajo). Así un PIN que pudo verse en la red no abre nada desde otro equipo, ni en el rato
  entre actualizar y entrar;
- **el PIN nuevo tiene que ser distinto.** Al poner el PIN de una cuenta de administración cuyo hash es de antes de 2G, se
  revisa contra ese hash antes de guardarlo y, si coincide, se rechaza, lo ponga quien lo ponga: la propia persona, otro
  administrador o `pin-usuario`. Si 2A obliga a esas cuentas a uno más largo, casi siempre ya es distinto; la revisión queda
  igual;
- **sin migración, y con una marca que una caja vieja puede leer.** La marca va en el número de vueltas del hash, que
  `Pin.Verificar` ya lee del texto (`Pin.cs`): el de antes de 2G es uno solo, el de hoy, y cualquier otro es la marca. El
  prefijo y las cuatro partes no cambian. Así una caja todavía sin actualizar revisa sin conexión el PIN nuevo de un cajero,
  con su código de hoy. Si 2A cambia el formato por el PIN largo, se acuerda con él con la misma condición; el de quien
  administra ya no va en la copia;
- **todo PIN que pone el código nuevo lleva la marca:** por la caja, por otro administrador y por `pin-usuario`, que es la
  salida de un PIN olvidado.

**El arranque en la misma PC.** Desde la misma PC, con la misma revisión que ya hace `SinLlaveDesdeEstaPc` (la petición sale
de esta PC y llega con el nombre `localhost`), y solo ahí, una cuenta con permisos de administración y PIN de antes puede dar
de alta **la caja principal de esa PC** cuando se quedó sin equipo. El alta le pide su PIN nuevo ahí mismo, antes de terminar.
Así la tienda se levanta sola, sin técnico, por ejemplo después de restaurar un respaldo de antes de 2G: el dueño da de alta
la principal con su PIN de antes, pone el nuevo y, desde ahí, da de alta a las demás. Desde cualquier otro equipo, ese PIN
sigue sin abrir nada.

A los cajeros, en la misma visita, el dueño les dice que su PIN pudo verse en la red y que conviene cambiarlo. La caja se lo
ofrece, sin obligar, y Configuración dice quién no lo ha cambiado.

**c. En la visita, comparar la huella del servicio en cada equipo.** Cada caja y la app enseñan la huella larga de la llave
del servicio que guardan; tiene que ser la misma que enseña la caja principal. Si alguna no coincide, ese equipo se da de
alta otra vez.

### 3. El navegador

#### 3a. La sesión por cookie

*Decidido, por revisar.* Se confirma la propuesta del panel (#338, «La sesión», segunda vuelta):

- la autenticación por cookie del propio ASP.NET, sin escribir una propia;
- la cookie va con `Secure`, `HttpOnly` y `SameSite=Strict`, con el prefijo `__Host-` (solo por `https://`, para todo el
  sitio, sin dominio);
- **un renglón por sesión** guardado en el servidor (en el central, en `central.db`). En cada página se revisa que el renglón
  siga ahí y que la cuenta siga activa; lo que diga la petición sobre quién es no cuenta;
- vence a los 30 minutos sin uso y a las 12 horas aunque se use;
- se cierra desde el servidor (en el central, con `central-cuenta`);
- la entrada, poner la contraseña y salir van por POST con la ficha contra peticiones de otra página (la del propio
  ASP.NET, `UseAntiforgery`, que el servicio ya usa);
- las llaves con que ASP.NET cifra la cookie se guardan en la carpeta de datos, solo para el usuario del servicio. Si se
  pierden, todos vuelven a entrar.

**La cookie y la cabecera no se mezclan.** Las rutas `/api` de las cajas y la app aceptan la sesión solo en su cabecera
([decisión 4](#4-la-sesión-de-las-cajas-la-app-y-los-guiones)); las páginas del navegador, solo en la cookie. Una página de otro
sitio no puede hacer que el navegador mande una cabecera, y la cabecera no sirve para entrar a las páginas.

**El código de la cookie es del panel** (su paso P1b), con este diseño. 2G no programa nada del central.

#### 3b. Un certificado que se instala una vez por aparato

*Decidido, por revisar.* El panel ya escogió el certificado propio sobre un dominio (#338, pregunta 2 para el dueño). Cómo:

- **Una raíz de un solo uso.** Al preparar el central, un verbo de su consola (por ejemplo `central-certificado`) hace dos
  certificados:
  1. una **raíz** («Papelería POS · central»), que es lo que se instala en cada aparato;
  2. el **certificado del central**, firmado por esa raíz: no es de autoridad, solo sirve para un servidor, y lleva la IP de
     NetBird del central como dirección (y su nombre de NetBird, si se usa).
- **La llave de la raíz se borra al terminar de firmar.** Nunca se guarda en disco. Así la raíz instalada solo puede
  responder por el certificado del central, aunque alguien entrara después a la máquina del central: no hay con qué firmar
  otro. Por eso instalarla en un celular personal no le da poder sobre ninguna otra página.
- **Además, la raíz lleva restricción de nombres:** permite solo la IP del central y, para los nombres, solo el del central
  (o, si no se usa nombre, uno que no existe). Una restricción solo de IP no limita los nombres (RFC 5280). Es una segunda
  capa: no encontré que los navegadores la apliquen siempre a raíces instaladas a mano, así que la seguridad no depende de
  ella.
- **Diez años.** El límite de 398 días de Chrome se aplica a lo que cuelga de su lista de raíces, no a una raíz instalada a
  mano (preguntas frecuentes de la Chrome Root Store). Apple sí pide 825 días o menos a todo certificado de servidor (su página
  de requisitos de iOS 13 y macOS 10.15): si algún día se abre el panel desde un iPhone o una Mac, el plan B es un certificado
  de dos años y reinstalar la raíz cada dos años.
- **La huella completa.** El verbo imprime la huella completa de la raíz: SHA-1, que es la que enseña Windows («Huella
  digital»), y SHA-256, que enseña Android. Quien instala compara la completa, no un pedazo.
- **NetBird también cierra la puerta:** una política de NetBird deja llegar al puerto del panel solo a los aparatos de quien
  administra.
- **Si el central se reconstruye o cambia de dirección de NetBird,** se hace otra raíz, **se quita la vieja** de cada aparato
  y se instala la nueva (son pocos). La llave del certificado del central no se respalda: no es un secreto que haga falta para
  restaurar.

**Instalarlo en Windows (Edge o Chrome), sin técnico.** No pide ser administrador: va al almacén de la cuenta.

1. Abrir el archivo de la raíz (`papeleria-central.cer`) que mandó el dueño, con doble clic.
2. Comprobar que la huella completa coincide con la que dice el dueño (pestaña «Detalles», «Huella digital»).
3. «Instalar certificado…» › «Usuario actual» › «Colocar todos los certificados en el siguiente almacén» › «Entidades de
   certificación raíz de confianza» › «Finalizar».
4. Windows avisa que va a instalar una raíz y enseña su huella: «Sí».
5. Cerrar y abrir el navegador, y entrar a la dirección del central: el candado sale sin advertencia.

Edge y Chrome en Windows toman las raíces que la cuenta agrega a ese almacén (preguntas frecuentes de la Chrome Root Store).
**Para quitarla:** «Administrar certificados de usuario» › «Entidades de certificación raíz de confianza» › «Certificados» ›
borrar «Papelería POS · central». La hoja para quien administra trae las capturas (paso P6 del panel).

**Instalarlo en Android (Chrome), sin técnico.** El celular necesita un bloqueo de pantalla (PIN, patrón o huella): Android
no deja instalar una raíz sin él.

1. Guardar el archivo de la raíz en el celular (llega por WhatsApp o por cable).
2. Ajustes › Seguridad y privacidad › Más ajustes de seguridad › Encriptación y credenciales › Instalar un certificado ›
   «Certificado de CA». (El camino cambia un poco por marca; en Samsung está en Datos biométricos y seguridad › Otros ajustes
   de seguridad.)
3. Android advierte que quien tenga esa raíz podría ver lo que se manda: «Instalar de todos modos», y poner el bloqueo.
4. Elegir el archivo, y comprobar la huella completa en «Credenciales de confianza» › «Usuario» › la raíz.
5. Abrir Chrome y entrar a la dirección del central.

**Para quitarla en Android:** Encriptación y credenciales › Credenciales de confianza › «Usuario» › tocar «Papelería POS ·
central» › «Quitar».

Lo que no encontré dicho por Google es que Chrome en Android confíe en una raíz instalada así; se sabe que lo hace, pero
**se comprueba con el primer celular antes de programar P1b**. Si no confiara, la salida es la misma que con un dominio: la
pregunta 2 del panel con la otra respuesta. Las apps no la toman: desde Android 7 cada app decide, y la nuestra no la toma
(la app no usa el panel).

#### 3c. El navegador en la tienda

Hoy el navegador entra al servicio de la tienda por la red en `/conteo` (hallazgo 5). Con D2 hay dos caminos:

| | Quitar `/conteo` de la red | Seguir con `/conteo` por TLS |
|---|---|---|
| Lo que cambia para la tienda | El conteo y las fotos se hacen con la app, que ya lo hace | Nada en pantalla |
| Lo que pide | Nada | Otra raíz de un solo uso para la caja principal, instalada en cada celular que cuente; cookie y sesión por circuito |
| Lo malo | Un celular sin la app no cuenta | **La IP de la caja principal cambia** (hallazgo 6): el certificado tendría que seguirla, o la tienda fijar la IP en el módem |

*Decidido (dueño):* se quita de la red ([pregunta 1](#para-el-dueño)). Desde la misma PC, `/conteo` y la caja en el navegador
siguen por `http://localhost:5080`, que no sale de la PC. La caja de prueba (el 5180 de `prueba.iss`) sigue la misma respuesta.

### 4. La sesión de las cajas, la app y los guiones

*Decidido, por revisar.*

**Quién entra y cómo:**

| Quién | Cómo entra | Qué recibe |
|---|---|---|
| Una caja (también la ventana de la caja principal y la caja en el navegador de la misma PC) | Su ficha y su PIN, como hoy (`POST /api/cajas/{cajaId}/sesion`) | Lo de hoy (`SesionDto`, sin cambios) y, en la cabecera `X-Sesion` de la respuesta, **la sesión**: un texto al azar de 32 bytes |
| `/conteo`, en la misma PC | Usuario y PIN, como hoy (`POST /api/sesion`) | Lo mismo |
| Los guiones (`juntar-datos-piloto.ps1`) | Usuario y PIN (`POST /api/sesion`); el PIN se pide en pantalla, nunca por parámetro ni archivo | Lo mismo, con vida corta |
| El celular | No entra como persona, como hoy (A5-D1) | Nada. Su llave abre solo lo del celular (2A) |

**Cómo viaja y cómo se revisa:**

- En la cabecera `X-Sesion`, junto a `X-Caja-Llave`. **Nunca en la dirección** (las direcciones van a registros).
- **Atada a la llave con que se entró:** la de la caja o, en `/conteo` y la caja en el navegador de la misma PC, la de la
  página. Robar una sin la otra no sirve.
- **Del lado de la caja, la sesión vive en `ClienteCaja`, que es uno por circuito,** no en `ConexionCaja` (hallazgo 12). Así
  cada navegador de la misma PC lleva la suya, aunque compartan la llave de la página, y entrar en uno no saca a otro.
- **Solo la piden las rutas que reciben un id de persona** ([abajo](#5-cada-ruta-que-hoy-recibe-usuarioid-r4)). El latido, el
  catálogo, la copia y lo demás que la caja hace sola siguen con la llave de la caja.
- **Nunca se entrega una sesión por el HTTP de la red.** Por ahí entra solo una caja vieja durante la transición, y le basta
  lo de hoy ([decisión 6](#6-la-transición)).
- **`POST /api/sesion`** (usuario y PIN, sin ficha) **solo se acepta desde la misma PC.** Por la red, con o sin llave, se
  rechaza: las cajas entran con su ficha, y así esa ruta no sirve para probar un PIN desde otro equipo.
- El servicio guarda solo la huella (SHA-256) de cada sesión, con la persona, la llave, cuándo se abrió y cuándo vence. La
  compara en tiempo constante. Ni la sesión ni el PIN van a ningún registro.
- **Con la llave de una caja, una sesión:** entrar otra persona en esa caja, o salir, cierra la anterior. **Con la llave de la
  página** (la caja en el navegador y `/conteo`, en la misma PC), **una por circuito:** el servicio no ve los circuitos, así
  que es `ClienteCaja` quien cierra la suya al salir o al entrar otra persona. Las demás siguen hasta que salgan o venzan.
- **Vence sola:** a las 16 horas en una caja (más que un turno, para no cortar a nadie a media venta), a las 8 horas en
  `/conteo` (como hoy `SesionesCelular`, que esto reemplaza) y a los 15 minutos para un guion. Sin vencimiento por no usarse
  en la caja: el cajero no debe volver a poner el PIN porque no hubo clientes.
- **Se cierra sola** al quitar el equipo (su llave deja de servir), al dar de baja a la persona y **al cambiarle el PIN**.
  Si el cambio es por la caja, al momento. Si es con `pin-usuario`, que corre en otro proceso, el servicio lo nota a lo más
  en 2 minutos: cada sesión recuerda el hash del PIN de esa persona tal como está guardado (nunca algo sacado del PIN
  tecleado), y se vuelve a leer de la base cada 2 minutos, como las llaves (`LlavesDeCajas`).
- **Vive en memoria.** Si el servicio se reinicia, cada caja vuelve a pedir el PIN de la misma persona (con su ficha ya
  elegida), sin perder lo que llevaba en la venta. Guardarlas en la base pediría una migración, y eso detendría a todos los
  grupos de la ola 3 que tocan la base (R4). Si en el ensayo pedir el PIN después de un apagón estorba, se guardan después,
  en un PR aparte.

**Lo que contesta el servicio:**

- Sin sesión, en una ruta que la pide: 401 `sesion-requerida`. Vencida o cerrada: 401 `sesion-vencida`. Con la sesión de
  otra persona: 403 `otra-persona`.
- La caja, al ver un 401 de algo que hizo la persona, pide el PIN de quien estaba. Mientras, si está sin la principal, sigue
  vendiendo sin conexión como hoy. Una lectura de fondo (el «!» y el recordatorio del corte cada tanto, lo que cuentan los demás
  en un conteo, cómo va el central) no lo pide: lo pide lo siguiente que haga la persona, así no sale a media captura.
- Mientras el PIN está a la vista, ninguna tecla llega a lo de abajo (la venta, su página o su ventana), ni Esc: para salir a las
  fichas está «Salir», y el ticket en curso queda en espera. Lo que teclea el lector de teclado en el PIN no se manda como PIN
  (no cuenta para el freno de la cuenta): el campo vuelve a lo que tenía y se dice arriba. El lector por puerto, mientras, no
  escribe en ningún lado ni mueve el cursor, y lo dice igual. El cursor no sale del recuadro: si lo de abajo lo pide (el cobro
  que no se hizo lo pone en «Pagó con»), ahí regresa al quitarse. Lo que se hacía dice «No se hizo: primero va tu PIN. Ya con
  él, hazlo otra vez.», que sigue valiendo ya puesto el PIN.
- **Quien entró sin conexión** (la caja 2 revisó el PIN con su copia) no tiene sesión. Mientras la principal no está, vende sin
  conexión como hoy. Al volver, lo que hizo sin conexión sube sin sesión (la bandeja no la pide) y la caja vuelve a estar en
  línea: lo siguiente que haga la persona con la principal (cobrar, por ejemplo) saca «Pon tu PIN para seguir» encima del
  ticket, que se queda, hasta que ponga el PIN o salga con «Salir». Con el PIN, el cobro se hace una vez. No hay franja que lo
  avise antes. Al principio el diseño decía otra cosa: una franja «Pon tu PIN para volver a la caja principal» y seguir
  vendiendo sin conexión hasta ponerlo; el código es más estricto, y así se aceptó por revisar (revisión N4 del #365).
- **Quedarse sin conexión a propósito** sería trabajar el turno entero por la bandeja, sin sesión. Si una caja manda por la
  bandeja más de **15 minutos** de un turno mientras la caja latía con la red buena y la principal a la vista, sin vaciar su
  bandeja, el servicio lo marca en ese turno y lo avisa en el corte del día. La marca misma queda «por revisar»; qué se hace con ella es de 2B (A9-01). Cómo quedó, en
  [el segundo PR](#lo-que-hace-el-segundo-pr).

**Lo que no cambia:**

- **Las autorizaciones** con el usuario y el PIN de otra persona en la misma petición (`POST /api/autorizaciones`, un
  supervisor que autoriza) siguen igual: ese PIN se revisa en esa petición, y el freno por cuenta de 2A (A6-18) también la
  cubre.
- **La bandeja** (`/api/bandeja`): lo que la caja hizo sin conexión llega después, sin sesión de nadie. Entra con la llave de
  la caja, y lo que no cuadre lo marca 2B «por revisar» (A9-01, D3).
- **Las fichas** siguen dando el id de cada persona sin PIN (`ApiCaja.cs`): con la sesión, saber un id ya no sirve de nada.

**El celular.**

- **Qué lo define:** el tipo de equipo, fijado una vez. En un alta nueva lo dice la app al darse de alta. En uno que ya está
  dado de alta, se fija al estrenar llave ([decisión 2](#2-lo-que-ya-viajó-en-claro)) con la regla de hoy: una caja que nunca
  abrió un turno. Se guarda en la forma de la huella de su llave, sin migración, y 2A usa el mismo dato para «la llave del
  celular, sin administración».
- **Una sola función decide el tipo**, en un archivo nuevo del servicio. La usan el cobro del celular
  (`ApiCobroDelCelular.ElCelularAsync`), las fotos (`ApiFotos.cs`) y lo que vigila la red de la tienda (`ApiRed.cs`), que
  hoy lo deciden cada uno por su cuenta. Con una llave de la forma vieja, la función sigue la regla de hoy.
- **Una caja de PC que nunca abrió un turno** (una nueva, una de repuesto) quedaría como celular al estrenar llave: no
  abriría turno ni hablaría por nadie. Se ve en dos lugares: Configuración › Cajas enseña el tipo de cada equipo, y la propia
  caja, que sabe que es una PC, lo dice en pantalla: «Esta caja quedó como celular: pide al dueño que la dé de alta otra
  vez». Se deshace con el alta otra vez desde esa PC, que dice «caja».
- Si su petición trae un id de persona (`cajeroId`, `usuarioId`), se rechaza (403): la llave del celular no habla por nadie.
- La bandeja no abre turnos con la llave de un celular (lo pide 2B, A9-01).
- Lo que cobra sigue a nombre del cajero del turno (A5-D1, que se queda como hoy salvo que el dueño diga otra cosa).

**Desde la misma PC** (A6-17), solo quedan sin llave:

- entrar con PIN (`POST /api/sesion`), que no da nada sin el PIN;
- las cuatro lecturas de estado de las guías en Edge (`/api/cajas`, `/api/eleventa`, `/api/eleventa/envios`,
  `/api/controlprint`). 3G (A6-19) decide si dicen demasiado;
- el modo de prueba, cuya base es de prueba.

Los respaldos de `juntar-datos-piloto.ps1` ya no confían en el `usuarioId`: el guion entra con el PIN y manda la sesión. Con
eso, un túnel o un proxy en la misma PC ya no abre nada que no abra el PIN.

**El PIN es lo único entre una persona y su cuenta** (hallazgo 10). Con la sesión, saber el PIN de quien administra es ser
quien administra, y la copia de la caja 2 lleva el hash de todos. Ligar la caja a la cuenta de Windows no lo cubre: el cajero
usa esa misma cuenta. Por eso, *decidido (dueño)*:

- **la copia de la caja 2 ya no lleva el hash de quien tiene permisos de administración**, con el mismo criterio que 2A usa
  para la copia del celular (A6-11). Lo que cambia: esa persona no entra ni autoriza sin conexión en la caja 2; espera a la
  principal. El dueño dijo que no entra ([pregunta 3](#para-el-dueño)). Solo toca a las cajas que no son la principal: la
  principal no trabaja sin conexión;
- **2A** pone el freno por cuenta y un PIN más largo para quien administra (A6-18);
- el hash de los cajeros sigue en la copia, porque sin él la caja 2 no vende sin conexión. Saber el PIN de otro cajero da lo
  que ese cajero puede: queda en los riesgos.

**La copia firmada (A9-06).**

- **Qué cubre la firma:** la caja a la que va, la base de la que sale (su identidad de instalación), la versión de usuarios y
  de permisos, la fecha en que se hizo y un prefijo propio. La firma es de la llave del servicio.
- La caja la revisa con la llave guardada **antes de decidir algo sin conexión**; si no cuadra, no la usa y lo dice en la
  franja.
- **Cuánto puede envejecer:** 7 días sin conexión. Después, la caja sigue vendiendo pero no deja entrar a nadie nuevo sin
  conexión, y lo dice.
- **Cada cosa hecha sin conexión anota con qué versión de la copia se decidió.** Lo que se decidió con una copia vieja queda
  «por revisar» ([el segundo PR](#lo-que-hace-el-segundo-pr)).

**De quién es la caja en Windows (A6-13).** Hoy cualquier cuenta de la PC lee la llave de la caja y cambia su copia, y la
instalación dice que la caja sirve igual para cualquier cuenta (`docs/plan.md`, «Instalación y usuarios de Windows»).
*Decidido (dueño):* sí, la caja queda ligada a su cuenta ([pregunta 2](#para-el-dueño)). Así:

- **Quién se queda con la caja:** la primera cuenta **no administradora** que la abra después de actualizar. Esa pasa la
  llave y la copia de la carpeta común a su perfil, con DPAPI de esa cuenta, y borra la de la carpeta común. El instalador
  corre como administrador y no la pasa. Si la abre una cuenta administradora, sigue funcionando como hoy y le dice que la
  abra desde la cuenta de la venta para terminar.
- **La mudanza** (`CajaJson.cs`): el instalador ya no escribe en el perfil de la cuenta. Deja lo nuevo (la dirección y la llave
  del servicio, nunca la llave de la caja) como pendiente en la carpeta común, y la caja lo toma la siguiente vez que la abra
  su cuenta.
- **Lo que no se puede cerrar en la PC del cajero:** la cuenta de Windows con que corre la caja puede todo lo que la caja
  puede, también cambiar `caja.json`. Por eso lo que llega sin conexión se revisa otra vez en el servicio (2B). La firma
  sube la barrera; no la vuelve imposible. Si la cuenta del cajero es administradora (parte B, 1.3), pesa más.

### 5. Cada ruta que hoy recibe `usuarioId` (R4)

*Decidido, por revisar.* **En un solo punto: un filtro, cerrado por omisión. Por esto, los archivos de las rutas no cambian.**

**El inventario** (cada ruta leída en `main` `221ed90a`, con su manejador): de 377 rutas, **245** reciben un id de persona, o
un usuario con su PIN.

| Qué es el id | Rutas | Qué hace el filtro |
|---|---|---|
| **Quien hace la acción**, con su permiso revisado con ese id | 199 | Lo compara con quien entró |
| Quien hace la acción, solo guardado o para leer, sin permiso | 13 | Lo compara |
| Quien hace la acción, solo para ver o no el costo | 7 | Lo compara |
| Quien hace la acción, opcional o con un valor de respaldo (el celular, las fotos, el papel, cotizar) | 7 | Va por el tipo de llave: con la del celular, tiene que venir vacío; con la de una caja, es obligatorio y se compara, como en las demás (salvo cotizar, que solo consulta: si viene, se compara) |
| Quien hace la acción, con su usuario y su PIN en la misma petición (el alta, Telegram) | 6 | Nada: el PIN ya lo prueba |
| Lo hecho sin conexión (`/api/bandeja/*`) | 6 | Nada: es de 2B |
| Entrar con PIN (`/api/sesion`, `/api/cajas/{cajaId}/sesion`) | 2 | Nada: crean la sesión |
| La tienda nueva (`/api/alta/tienda-nueva`, solo desde la misma PC y con la base vacía) | 1 | Nada: crea al dueño y su sesión |
| Otros (quién atendió una impresión que sube por la bandeja, el «atiende» de un ticket del celular, dos campos que llegan y no se usan) | 4 | Los dos sin uso llevan un nombre de la lista: se comparan como los demás. Los otros dos, nada |

De las 232 en que el id es **quien hace la acción**, el PIN de esa persona solo se revisa en la misma petición en el corte Z,
restaurar un respaldo y enlazar el central (además del alta y de Telegram). **En las demás manda lo que diga la petición.**

**Cómo funciona el filtro:**

- **Se registra una vez, en `ConErrores()`** (`ApiControl.cs`, un renglón). Todos los grupos de rutas de la tienda pasan por
  ahí, también los que no llevan `SoloSuCaja` (hallazgo 2). El filtro vive en un archivo nuevo.
- **Decide al armar las rutas, no en cada petición.** Es una fábrica de filtros: al registrarse cada ruta mira los parámetros
  de su manejador y sus tipos, a cualquier profundidad (objetos y listas dentro del cuerpo), y anota qué argumentos llevan a
  una persona. En la petición solo lee esos argumentos **ya enlazados**; nunca vuelve a leer la petición. Así no lo engañan
  mayúsculas, nombres repetidos ni formularios.
- **Lista cerrada, por tipo y por nombre.** Quien hace la acción llega como un `Guid` con uno de estos nombres: `usuarioId`
  (parámetro de la consulta o de la ruta), y `UsuarioId`, `CajeroId` o `SolicitanteId` en el cuerpo. `AtendioId` cuenta solo
  en `POST /api/impresiones/copias`, por la tabla de abajo.
- **Cuando el id es de otra persona, ya tiene otro nombre:** a quien se le cambian los permisos o el PIN es `{id}` en la ruta
  (`ApiUsuarios.cs`); de quién se copian es `DeUsuarioId`; los filtros de los reportes son `cajero` y `quienId`; quien autorizó
  sin conexión es `AutorizoId`; quien hizo un corte sin conexión es `RealizadoPorId`; quien atendió es `atiende` o
  `AtendioId`. El filtro no los compara.
- **Cerrado por omisión.** En una ruta con un id de quien hace la acción: sin sesión, 401; con otra persona, 403; vacío
  (`Guid.Empty`) o ausente, 403. En las siete rutas donde hoy es opcional (las del celular, las fotos, el papel y cotizar), la
  regla va por el tipo de llave: con la de un celular, vacío; con la de una caja, obligatorio, salvo cotizar. Así el filtro no
  depende de lo que haga cada manejador.
- **Compara y rechaza; no reescribe.** Los manejadores siguen igual, y los permisos se siguen revisando con el mismo id, que
  ahora es el de quien entró.
- **De paso, `SoloSuCaja` también compara el `cajaId` cuando llega en la consulta**, igual que el de la ruta. Es el mismo
  archivo (`SeguridadCajas.cs`) y el mismo cambio: entra en 2G.

**La tabla de excepciones**, en el mismo archivo nuevo, una sola lista:

| Ruta | Por qué |
|---|---|
| `POST /api/sesion`, `POST /api/cajas/{cajaId}/sesion`, `POST /api/alta/tienda-nueva` | Crean la sesión |
| `/api/alta/opciones`, `/api/alta` y las cuatro de Telegram | Usuario y PIN en la misma petición |
| `/api/bandeja/*` (6 rutas) y `POST /api/impresiones` | Lo hecho sin conexión, que sube después de salir o de un reinicio |
| `POST /api/impresiones/copias` | Quien hace la acción llega como `AtendioId`: se compara |
| Las rutas del celular (`cotizar`, `cobrar`, `imprimir`, `mandar-conteo`, las fotos) y el papel | Con la llave del celular, el id va vacío; con la de una caja, es obligatorio y se compara (salvo cotizar, que solo consulta) |
| `POST …/impresiones/servicio/{servicioId}/quitar` y `POST /api/autorizaciones/remotas/{id}/cancelar` | No traen persona pero cambian algo: piden sesión ([abajo](#las-rutas-que-cambian-algo-sin-persona)) |

**Lo que queda atado a quien entró, de paso:**

- **El cobro** (`POST /api/ventas`) revisa los permisos de precio, descuento y crédito con su `CajeroId`: con el filtro, ese
  `CajeroId` es quien entró.
- **Abrir un turno** (`POST /api/turnos`): el cajero del turno es quien entró.
- **`GET /api/usuarios/{usuarioId}/permisos`**: solo los propios.
- **Las autorizaciones ya dadas** (`AutorizacionId`): al gastarla (`ServicioControl.RequerirAsync`) se revisa además que sea de
  quien entró y, si dice caja, de esa caja. La entidad ya guarda `SolicitanteId` y, cuando la hay, `CajaId`: **sin
  migración**.
- **Un reintento** del corte Z o de abrir un turno (mismo `Id`, contesta lo ya hecho) lleva la sesión de quien lo hizo. Si
  venció, la caja pide el PIN de esa persona y reintenta.

#### Las rutas que cambian algo sin persona

De las rutas que no son de lectura, 20 no reciben a nadie. Cuatro son del modo de prueba (`/api/prueba/*`). Las otras 16:

| Ruta | Qué hace | Por qué basta la llave, o qué se le pide |
|---|---|---|
| `POST /api/busquedas`, `POST /api/cajas/{cajaId}/creditos`, `POST /api/descuentos/bajo-costo`, `POST /api/impresiones/copias/precio` | Consultan (van por POST por el cuerpo) | No cambian nada |
| `POST /api/catalogo/codigo-interno` | Da el siguiente código interno | Solo avanza un contador; el producto se da de alta con persona |
| `POST /api/cajas/{cajaId}/folio-usado` | La caja anota un folio que usó sin conexión | Es de su caja (`SoloSuCaja`); es parte de la bandeja (2B) |
| `POST /api/cajas/{cajaId}/por-imprimir` | La caja dice si salió el ticket de un cobro del celular | Es de su caja |
| `POST /api/cajas/{cajaId}/mandar`, `POST /api/cajas/{cajaId}/recibidos` | El celular manda un ticket a una caja; la caja dice cuáles ya guardó | Es lo del celular (A5-D1) y de su caja; nadie cobra ahí |
| `POST /api/consultas` | Cuenta una consulta del verificador | Solo estadística |
| `POST …/impresoras/{numero}/leer`, `POST …/impresora/leer` | Leen la impresora ahora | Solo adelantan una lectura que ya se hace sola |
| `POST /api/eleventa/leer`, `POST /api/eleventa/enviar` | Leen eleventa o le mandan lo pendiente ahora | Solo adelantan lo que el puente ya hace solo |
| `POST …/impresiones/servicio/{servicioId}/quitar` | Quita un servicio: sus impresiones vuelven a su precio | **Pide sesión.** Que quede en la bitácora quién lo quitó va con 3D, que ya toca ese archivo |
| `POST /api/autorizaciones/remotas/{id}/cancelar` | Cancela una autorización pedida por Telegram | **Pide sesión.** Telegram está en pausa; que solo la cancele quien la pidió queda anotado para cuando vuelva |

**Que ninguna ruta se escape:** una prueba recorre todas las rutas del servicio y de impresiones (`EndpointDataSource`) y mira,
**por tipo**, cada `Guid` de sus parámetros y de sus cuerpos, a cualquier profundidad (objetos anidados y listas). Cada uno
tiene que estar en una de tres listas cerradas: de quien hace la acción, de otra persona, o de algo que no es una persona
(`cajaId`, `turnoId`, `ventaId`, `sucursalId`…). Uno que no esté en ninguna, aunque se llame parecido, hace fallar la prueba:
quien escribe una ruta nueva lo clasifica. También falla si una ruta de la tienda recibe el cuerpo sin tipo (`HttpRequest`,
`JsonElement`, un flujo), porque ahí el filtro no ve nada: hoy ninguna de `/api` de la tienda lo hace (`ApiCentral.cs` es del
central).

**En los clientes**, el id se sigue mandando como hoy. Lo único nuevo es la cabecera, en los dos lugares de `Transporte.cs`
donde ya se pone `X-Caja-Llave`. `ClienteCaja`, `ClientePuente` y `Contingencia` pasan por ahí, así que **las más de 70
pantallas que mandan `Sesion.UsuarioId` no cambian**.

**Los archivos que toca 2G** (código y pruebas aparte):

| Dónde | Archivos |
|---|---|
| El servicio | `SeguridadCajas.cs` (además, el alta y `POST /api/sesion` por la red), `LlavesDeCajas.cs` (buscar la llave en sus dos formas), `ApiControl.cs` (el renglón de `ConErrores`), `ApiCaja.cs` (las dos entradas devuelven la sesión), `ApiCajas.cs` (el alta: el tipo de equipo, y el PIN nuevo de quien da de alta), `ApiRed.cs` (la identidad versión 2 y la función del tipo), `ApiCobroDelCelular.cs` y `ApiFotos.cs` (solo la función del tipo), `Program.cs`, `LlaveDelServicio.cs`, `CopiaDeLaCaja.cs` (la copia firmada, sin el hash de quien administra), `SesionesCelular.cs` (se reemplaza), `Componentes/EntradaCelular.razor` y `ConteoCelular.razor` (salen de la red), `appsettings.json`. Nuevos: el filtro con su tabla, las sesiones, el tipo de equipo, el cambio de llave, el certificado, el calentamiento, la transición y los contratos nuevos (el cambio de llave, la identidad versión 2) |
| El Núcleo y los datos | `Turno.cs` (`LlaveCaja.Huella` en su forma nueva, `Caja.DarDeAlta` con el tipo, el cambio de llave), `Pin.cs` (la marca del PIN puesto después de 2G); de `PapeleriaPos.Datos`, `ServicioControl.cs` (las autorizaciones) y `RegistroTiendaNueva.cs` (la otra llamada a `DarDeAlta`). **`Contratos.cs` no cambia:** la sesión vuelve en una cabecera, el tipo va en la dirección del alta y lo nuevo va en un archivo nuevo |
| La caja | `Transporte.cs`, `ClienteCaja.cs` (la sesión por circuito), `RedCaja.cs`, `RedDeLaCaja.cs`, `Contingencia.cs` (la copia firmada; entrar sin conexión), `ReencuentroDeLaPrincipal.cs` y `Descubrimiento.cs` (TLS, la identidad versión 2, la huella larga), `Componentes/PantallaCaja.razor`, `ConfigurarCaja.razor`, `AdministrarCajas.razor`, `FranjaContingencia.razor`, `Configuracion.razor`, y `PapeleriaPos.Caja/MainWindow.xaml.cs` |
| La instalación | `PapeleriaPos.Instalacion/IdentidadDeLaPrincipal.cs`, `CajaJson.cs`, `BusquedaDeLaPrincipal.cs`, `BaseVivaEnOtraPc.cs`, `RevisionDeLaMudanza.cs`, `instalacion/instalar-servicio.ps1`, `instalar-pc.ps1` (la regla del firewall de la actualización), `instalar-caja.ps1` (A6-13), `prueba.iss` (el 5180 sale de la red), `juntar-datos-piloto.ps1` |
| Pruebas y CI | `.github/workflows/prueba.yml` e `instalacion.yml` (entran con `/api/sesion` y mandan `usuarioId`), `.github/instalacion/ayudas.ps1` y `mudanza.ps1`, el simulador (`PapeleriaPos.Herramientas/Simulador/CajaSimulada.cs`, `SimuladorCajas.cs`), las pruebas de la API, y la prueba de `JuntarDatosDelPiloto.cs`, con una huella y un PIN de la forma nueva (el código no cambia: vacía las huellas y revisa que no queden, sean de la forma que sean) |
| La app | `caja/ClienteCaja.kt`, `Identidad.kt`, `RedLocal.kt`, `AlmacenAlta.kt`, `Conexion.kt`, `ConexionViewModel.kt` y `PantallaConexion.kt` (el alta con la huella), `Descubrimiento.kt`, `res/xml/red_segura.xml`, y las pruebas |

**Por el `usuarioId`, los archivos de las rutas no cambian** (los 32 del inventario: `ApiCatalogo.cs`, `ApiCompras.cs`,
`ApiUsuarios.cs`, `ApiImpresiones.cs` y los demás). Cambian por otras razones solo tres: `ApiCajas.cs` (el alta), y
`ApiCobroDelCelular.cs` y `ApiFotos.cs`, en la función que decide «celular». `ApiContingencia.cs` y `TareasDeFondo.cs` no
cambian.

**Con la ola 3 (R4):**

| Grupo de la ola 3 | ¿Comparte con 2G? | Qué hace |
|---|---|---|
| 3A (venta, cobro y F2) | No: 2G toca `PantallaCaja.razor`, no `PantallaVenta.razor` ni `EstadoCaja.razor` | Arranca |
| 3B (inventario y listas) | No | Arranca |
| 3C (compras, facturas, promociones) | No | Arranca |
| 3D (impresiones) | No: la tabla de excepciones vive en el servicio, no en `src/Impresiones/**`. La bitácora de «quitar servicio» la pone 3D | Arranca |
| **3E (celular, lo demás)** | **Sí:** la app y `Transporte.cs` | **Espera a 2G** |
| 3F (permisos y bitácora) | No: las autorizaciones se revisan en `ServicioControl.cs`, no en `Bitacora.cs` | Arranca |
| **3G (privacidad, estabilidad)** | **Sí: `ApiCajas.cs`.** 2G cambia el alta y 3G, `/api/estado` (A6-19). Es chico, pero es el mismo archivo. También el simulador, si «las herramientas» de 3G lo incluye. `JuntarDatosDelPiloto.cs`, no: 2G solo agrega casos a su prueba | **Arranca.** Solo su cambio de `/api/estado` espera a que 2G se fusione; 2G no se rebasa sobre 3G (itinerario, nota de R4 de la ola 3) |

`Turno.cs`, `Pin.cs`, `RegistroTiendaNueva.cs`, `ApiFotos.cs` y `ApiCobroDelCelular.cs` no son de ningún grupo de la ola 3
(comprobado contra la revisión 4 del itinerario y el informe). `ApiCobroDelCelular.cs` fue de 1A, ya fusionado; lo del
celular de 3E (A5-04) vive en `ApiConteosDelCelular.cs` y `ApiTicketsDelCelular.cs`.

En la ola 2, 2G entra rebasado sobre `ApiControl.cs` (2D), `ServicioControl.cs`, `ApiCaja.cs`, `ClienteCaja.cs` y
`Contingencia.cs` (2B), `CopiaDeLaCaja.cs` (2A), y `Program.cs` e `instalar-servicio.ps1` (2F), como dice el itinerario; y
sobre `Pin.cs` si 2A lo cambia por el PIN largo.

### 6. La transición

**Lo que hay en las tiendas hoy:** la matriz con la caja 1.0.157, la sucursal 2 con la 1.0.63, y la app 0.5.9 (ya salió la
0.5.10). Ninguno habla TLS, y la caja nueva tiene que convivir con ellos mientras se actualizan.

**Cómo atiende el servicio nuevo:**

| Por dónde llega | Qué exige |
|---|---|
| TLS (el puerto nuevo) | La llave del equipo (de cualquier forma, y la vieja solo para estrenar la nueva; el alta, sin llave, con su huella confirmada) y, en las rutas de una persona, la sesión |
| HTTP desde la misma PC (`localhost`) | Lo mismo que TLS, salvo lo de [«desde la misma PC»](#4-la-sesión-de-las-cajas-la-app-y-los-guiones) |
| HTTP desde la red (el 5080 de hoy) | **Con llave: solo una de la forma vieja**, como hoy, mientras dure la transición. **Nunca da una sesión**, y quien administra no entra ni autoriza por aquí ([decisión 2](#2-lo-que-ya-viajó-en-claro), b). Una llave nueva no sirve. **Sin llave, solo dos cosas:** `/api/identidad` (la versión 1, para una caja con llave de la forma vieja) y `/api/estado` (con él una caja vieja encuentra la principal y late; lo que dice lo decide 3G, A6-19). **Se rechazan desde el primer arranque:** el alta (`/api/alta*`, con `actualiza-este-equipo`) y `POST /api/sesion` |

**Se cierra por llave.** Un equipo que estrena llave en su primera conexión TLS ([decisión 2](#2-lo-que-ya-viajó-en-claro)), o la
ventana de la principal por `localhost`, ya no puede usar el HTTP de la red: su llave vieja murió y la nueva no sirve por ahí.
Cuando ya no queda ninguna llave de la forma vieja en un equipo activo, el HTTP de la red ya no sirve para nada.

**Y se cierra con plazo.** A los **7 días** de arrancar la versión nueva, el HTTP de la red se cierra aunque falte alguien:

- desde el **día 3**, aviso en el «!» de la caja principal con el nombre de cada equipo que falta, cajas y celulares: «El
  celular de la caja 2 todavía habla sin cifrar», con «Quitar el equipo» al lado;
- el dueño lo puede cerrar antes en Configuración, con su PIN («Cerrar el HTTP de la red»);
- cerrado, las llaves de la forma vieja **ya no sirven para nada**, tampoco por TLS: ese equipo se da de alta otra vez. Así
  una llave vieja que pudo verse en la red no sirve para estrenar una nueva después;
- al cerrar, **a las cajas que todavía tienen una llave de la forma vieja se les quita el equipo en la base**, como con
  «Quitar el equipo». Así, aunque se perdiera el archivo de abajo, no vuelve a empezar una transición de siete días;
- **salvo la caja principal de esa instalación.** El cierre, el del día 7 y el que oprime el dueño, nunca le quita el equipo
  a la principal sin que haya estrenado llave: si todavía no lo hizo, su llave vieja le sigue sirviendo solo desde la misma
  PC, y la estrena en cuanto la ventana abre;
- al arrancar con la transición ya cerrada, si un respaldo viejo trae llaves de la forma vieja, se les quita el equipo a
  todas, también a la principal, que no la reconocería (su `caja.json` ya tiene la nueva). La principal se da de alta otra
  vez desde su misma PC, con el arranque en la misma PC ([decisión 2](#2-lo-que-ya-viajó-en-claro), b);
- al siguiente arranque, el 5080 escucha solo en la misma PC. «La única caja», que hoy deja el 5080 abierto para los
  celulares, queda igual: ellos ya van por TLS.

**Dónde se guarda que está cerrado.** En un archivo junto a `pos.llave`, fuera de la base y de sus respaldos (como
`central.enlace`): la fecha en que empezó la transición, si ya se cerró, y las huellas reemplazadas al estrenar llave
([decisión 2](#2-lo-que-ya-viajó-en-claro), a).

- **Restaurar un respaldo viejo no lo reabre:** el archivo no está en el respaldo. Las llaves de la forma vieja que traiga esa
  base no sirven, y los equipos que ya estrenaron llave después de ese respaldo se dan de alta otra vez (pasa solo con un
  respaldo de antes del cambio).
- **Solo hay transición cuando se actualiza en la misma PC:** el servicio la empieza si al arrancar encuentra su `pos.llave` de
  antes y llaves de la forma vieja en la base. En una PC nueva (`pos.llave` nueva) no hay transición: todos los equipos se dan
  de alta otra vez de todos modos, porque la llave del servicio cambió. Por eso la mudanza no tiene que llevar el archivo.

**Una caja o un celular nuevos frente a una principal vieja:** intentan TLS. Si no contesta, solo hablan por HTTP si la
principal les prueba con su firma que es una versión sin TLS ([decisión 1](#1-tls-con-el-certificado-propio-del-servicio-fijado),
«Bajar a HTTP»), y la franja dice «Sin cifrar: actualiza la caja principal». En cuanto la ven una vez por TLS, ya no bajan.
Si la principal ya es nueva y escucha cifrado, pero no se puede entrar por su puerto (su firewall, casi siempre), su estado lo dice
(`puertoCifrado`) y la franja cambia de frase: «Sin cifrar: no se pudo entrar por el puerto cifrado (5082) de la caja principal. Avisa
al dueño: hay que volver a correr ahí la actualización.» Ese campo solo escoge la frase: no cambia por dónde va la caja, ni el estreno
de su llave, ni su llave. Sin él (una principal de antes) o con la ruta del estreno que no existe (404), la frase de siempre.

**Los que preguntan por el 5080 de otra PC** (hallazgo 14):

- **la caja y la búsqueda del instalador** buscan el puerto TLS en la IP que encontraron, con la huella larga del alta;
- **la revisión de la mudanza** (`BaseVivaEnOtraPc`, que impide dos bases vivas de la misma tienda) pregunta por TLS a la PC
  nueva, fijando la llave que la PC nueva deja en el paquete (`traida.txt` ya lleva sus direcciones). A otra PC que conteste
  por UDP y no se pueda preguntar por TLS, la respuesta es «error», no «no», como dice hoy su regla: «no» solo si se pudo
  preguntar;
- **las ayudas del CI** hacen lo mismo que el instalador.

**El orden en la tienda,** en la misma visita de fin de semana:

1. La caja principal (el servicio y su ventana). La actualización agrega la regla del firewall del puerto nuevo. **En cuanto
   arranca, el dueño entra en la caja principal y pone su PIN nuevo, y lo mismo cada cuenta con permisos de administración.
   Esto no se deja para otro día:** hasta entonces esas cuentas no entran desde otro equipo.
2. Las otras cajas, con el instalador o con Configuración › Actualización.
3. Los celulares: la app se actualiza sola desde GitHub con sus datos móviles; sin datos, el APK por cable, como hoy.
4. En cada equipo, comparar la huella del servicio ([decisión 2](#2-lo-que-ya-viajó-en-claro), c); el que no la tenga guardada
   o no coincida, se da de alta otra vez.
5. En Configuración de la principal, ver que ya no queda nadie sin cifrar, y cerrar el HTTP de la red.
6. A los cajeros, ofrecerles PIN nuevo.

**En una tienda sin internet fijo, nada de esto pide internet:**

- el certificado lo hace el servicio con su llave, al arrancar;
- las cajas y los celulares ya tienen la llave guardada desde su alta;
- no hay una autoridad de fuera ni un dominio que renovar;
- la hora de la PC no importa: lo fijado es la llave, no las fechas. Solo el plazo de 7 días cuenta con el reloj de la
  principal.

El instalador llega en USB como hoy, y la app se actualiza con los datos del celular o por cable.

**La sucursal 2** salta de la 1.0.63 a la versión nueva: es el mismo caso (lo cubre el ensayo de actualización de la compuerta
del central).

**El central y el panel:** la raíz se instala en la misma sentada en que se instala NetBird en cada laptop y celular de quien
administra (#338). No toca a las tiendas.

### 7. El costo de la primera conexión TLS

**Lo medido.** En el CI de Windows del #325 (lo cuenta el cuerpo del #330), la primera conexión TLS del proceso tardó
**7.7 s**, con la compilación de la solución corriendo a la par; las cuarenta y tantas siguientes, de **0.07 a 0.5 s**. Es el
arranque de Kestrel con TLS, el contexto del certificado, Schannel y la compilación al vuelo de todo eso, no el saludo. En
Linux no se nota. Las PC de la tienda son más lentas que el CI y tienen antivirus.

**La regla:** cada programa hace su primera conexión TLS **al abrir**, con plazo amplio y antes de que un cajero la necesite.
Las siguientes usan los plazos de hoy.

| Quién | Primera conexión del programa | Las siguientes | Cuándo calienta |
|---|---|---|---|
| **El servicio** (Kestrel en la principal) | Él mismo se conecta a su puerto TLS al arrancar, con **60 s**. El plazo de saludo de Kestrel para las cajas: **15 s** | El saludo de Kestrel de siempre | Después de preparar la base, como `CalentarElCobro` |
| **Las otras cajas** (Windows; la ventana de la principal va por `localhost`) | Conectar (TCP), **2 s** como hoy; **el saludo, hasta 15 s**. Mientras, la ventana dice «Conectando con la caja principal…» y todavía no enseña las fichas | Conectar 2 s (3 s lo de fondo) y **el saludo, hasta 3 s**. Los plazos de cada operación (800 ms y 2.5 s) no cambian | Al abrir la ventana, antes de las fichas, con el cliente interactivo |
| **El celular** | Conectar **3 s** como hoy; **el saludo, hasta 15 s** | Conectar 3 s y leer 5 s, como hoy | Al volver al frente, con el primer latido |
| **El instalador** (el alta, la mudanza) | **30 s** | — | No hace falta: son pocas conexiones |
| **El navegador** (el panel) | No lo fijamos nosotros: los navegadores esperan mucho más. El central calienta su propio saludo al arrancar | — | El central, al arrancar |

- **Conectar y saludar van aparte.** En la caja, la conexión TCP tiene su propio plazo dentro de `RedCaja.ConectarAsync`, y el
  plazo total de conectar del manejador es la suma con el del saludo. Así una principal apagada se detecta en 2 s como hoy, y
  un saludo lento no se confunde con «sin conexión». No encontré documentado si el plazo de conectar de .NET cubre el saludo:
  la prueba de Windows lo comprueba con un servidor que tarda en saludar.
- **Las conexiones siguen abiertas como hoy** (30 s sin usarse, 2 minutos de vida). Con el programa ya caliente, una conexión
  nueva es una conexión TCP más un saludo en la red de la tienda. Si al medir pasa de 100 ms, se alarga la vida de las
  conexiones en vez de los plazos.
- **Si la primera conexión no llega en su plazo,** la caja sigue como hoy: vende sin conexión y lo vuelve a intentar con el
  mismo plazo amplio hasta lograr una. Nunca con el plazo corto.
- **Los números se fijan con lo medido en la tienda.** La caja y la app anotan en su registro cuánto tardó su primera conexión
  TLS y la segunda. Se mide en el ensayo de fin de semana, en la principal, la caja 2 y un celular, y los plazos se ajustan.

### 8. Lo que queda para el código

Lo hace el agente de 2A, en el orden de abajo, cuando 2A esté fusionado. Entra rebasado sobre lo de los demás grupos de la
ola 2 (la lista está al final de la [decisión 5](#5-cada-ruta-que-hoy-recibe-usuarioid-r4)), y `SeguridadCajas.cs`, que 2A toca
por A6-10. Se fusiona el último de la ola 2 (R4).

**Los commits, en este orden.** Son dos PR del POS y uno de la app (2026-12-06, por revisar): el primero lleva los puntos 1 a 9,
menos dos cosas del punto 4 (de la [decisión 4](#4-la-sesión-de-las-cajas-la-app-y-los-guiones)) que van en el segundo, después
del #354 (2D), porque la primera sale en el corte del día:

- la marca de 15 minutos por la bandeja, en el turno y en el corte del día;
- con qué versión de la copia se decidió cada cosa hecha sin conexión, y lo decidido con una copia vieja «por revisar».

2G queda terminado con los dos PR del POS, y el instalador que lo lleve lleva los dos. El de la app va después del primero.


1. **El certificado y el puerto.** Kestrel con TLS en el puerto nuevo (el 5080 sigue primero), solo `/api` por TLS, el
   certificado hecho con `pos.llave`, el plazo de saludo y el calentamiento. La regla del firewall en `instalar-servicio.ps1` e
   `instalar-pc.ps1`. El HTTP de hoy sigue igual.
2. **La identidad versión 2.** `/api/identidad` con el HMAC que cubre la llave del certificado y el puerto TLS firmado; la
   versión 1 solo para una caja con llave de la forma vieja. Los prefijos por cada uso de la firma.
3. **El cambio de llave de los equipos y la forma nueva de la huella.** `LlaveCaja.Huella` y `Caja.DarDeAlta` con el tipo
   (también la tienda nueva; sin `?tipo=`, rechazo), los dos pasos (la ventana de la principal, por `localhost`), la función
   única del tipo de equipo, la bitácora, las huellas reemplazadas con su «!», y lo que enseña Configuración › Cajas.
4. **La sesión en el servicio.** Las sesiones en memoria; las dos entradas con PIN la devuelven (nunca por el HTTP de la red);
   la cabecera `X-Sesion`; el filtro en `ConErrores` con su tabla y la prueba que recorre las rutas; `SoloSuCaja` leyendo la
   consulta; las autorizaciones ligadas a quien las pidió; el celular sin id de persona; cerrar las sesiones al cambiar un PIN;
   lo de «desde la misma PC»; la marca de 15 minutos por la bandeja (en el segundo PR); la marca del PIN puesto después de 2G (`Pin.cs`, en el
   número de vueltas), que el nuevo sea distinto, lo de quien administra con un PIN de antes, y el arranque en la misma PC.
5. **Los clientes de .NET.** `RedCaja` (TLS, la llave fijada, sin redirecciones, conectar y saludar aparte, el calentamiento,
   tirar las conexiones al cambiar la llave), `RedDeLaCaja.cs` y `Descubrimiento.cs` (TLS al buscar), `ClienteCaja` (la sesión por
   circuito; los 401), `Transporte.cs` (la cabecera, junto a `X-Caja-Llave`), `PantallaCaja.razor` (pedir el PIN de la misma
   persona; el PIN nuevo de quien administra), `ConfigurarCaja.razor` y `AdministrarCajas.razor` (la huella larga del alta y su
   orden), `FranjaContingencia.razor` (los avisos nuevos), la ventana de la caja (el puerto, «ya habló TLS»), el instalador
   (`IdentidadDeLaPrincipal.cs`, `CajaJson.cs`, `BusquedaDeLaPrincipal.cs`, `BaseVivaEnOtraPc.cs`, `RevisionDeLaMudanza.cs`), las
   ayudas del CI y `juntar-datos-piloto.ps1` (el PIN en pantalla).
6. **La transición.** El HTTP de la red solo para llaves viejas; por ahí, ni el alta, ni `POST /api/sesion`, ni quien
   administra. El plazo de 7 días con su aviso desde el día 3 y «Quitar el equipo», «Cerrar el HTTP de la red», quitar el
   equipo a las llaves viejas al cerrar (nunca a la principal sin haber estrenado), el archivo junto a `pos.llave`, y escuchar
   solo en la misma PC al siguiente arranque.
7. **La copia firmada** (A9-06), sin el hash de quien administra y con su vejez máxima; y **la caja de una cuenta de
   Windows** (A6-13), con el paso de la llave y la mudanza.
8. **El cambio de llave del servicio firmado por la anterior.**
9. **`/conteo` fuera de la red** (y el 5180 de la caja de prueba). En la misma PC sigue.
10. **La app (otro PR, en su repositorio):** TLS con la llave fijada y su propia revisión del nombre, la identidad versión 2,
    el cambio de llave, el alta con la huella larga y el QR, TLS primero y bajar solo con la firma, el plazo de la primera
    conexión, y no mandar nunca un id de persona. `red_segura.xml` sigue dejando HTTP mientras haya cajas viejas; quitarlo del
    todo va con el acuerdo de versiones (A5-05 con A12-07, grupo 3E).

**Las pruebas.**

- **En Linux** (las suites de siempre):
  - el saludo con la llave guardada pasa; con otra llave, aunque el nombre y las fechas estén bien, no;
  - el nombre y las fechas no cuentan si la llave es la buena; una redirección no se sigue;
  - **uno en medio que vuelve a firmar:** con su propio certificado y pasando la pregunta de identidad al servicio de verdad,
    la caja no lo acepta (versión 2);
  - la versión 1 solo se firma para una llave de la forma vieja;
  - una caja con la llave del servicio guardada no baja a HTTP sin la firma de la versión 1; una que ya vio TLS no baja nunca;
  - el alta: sin confirmar la huella no se manda el PIN; una llave en la respuesta distinta de la del certificado no se guarda;
    el alta nunca baja a HTTP;
  - el cambio de llave: cortado antes del paso 2, la vieja sigue; con el servicio reiniciado entre los dos pasos, vuelve a
    empezar; después del paso 2, la vieja no sirve ni por TLS ni por HTTP;
  - por el HTTP de la red: una llave nueva, 401; una entrada con PIN no da sesión; **el alta, rechazada** con
    `actualiza-este-equipo`; `POST /api/sesion`, rechazado con o sin llave; quien administra no entra ni autoriza;
  - quien administra con un PIN de antes de 2G: por TLS no entra, no autoriza ni da de alta; en la misma PC entra y lo primero
    es poner su PIN nuevo; con el PIN nuevo, entra por TLS;
  - el alta dice el tipo; una caja de PC que nunca abrió turno queda como celular al estrenar llave, lo dice en pantalla, y el
    alta otra vez desde esa PC la deja como caja;
  - el alta sobre la misma caja deja sin servir la llave del que se adelantó; una huella reemplazada que vuelve a llegar
    prende el «!»;
  - al cerrar, las cajas con llave de la forma vieja quedan sin equipo; también al arrancar cerrado con un respaldo viejo;
  - el plazo de 7 días (con el reloj fijo): aviso desde el día 3, cierre el día 7, y cerrado, una llave vieja no sirve por TLS;
  - un respaldo viejo restaurado no reabre el HTTP de la red;
  - por TLS, una ruta de persona sin sesión da 401 `sesion-requerida`; con la sesión de otra persona, 403; con la de otra
    llave, 401; con el id vacío, 403; en las siete opcionales, con la llave de una caja el id vacío también da 403 (salvo
    cotizar), y con la de un celular un id da 403;
  - las rutas con el id de otra persona (a quien se le cambia el PIN) y los filtros de un reporte siguen sirviendo;
  - cobrar o abrir un turno con el `CajeroId` de otra persona: 403; pedir los permisos de otra persona: 403;
  - una autorización pedida por otra persona, o en otra caja, no se gasta;
  - una autorización con PIN de otra persona sigue igual;
  - la bandeja entra sin sesión; con la llave de un celular no abre turno; más de 15 minutos por la bandeja con la principal
    a la vista deja la marca, y dos tropiezos cortos de red en el mismo turno no;
  - el celular con un id de persona: 403;
  - la sesión vence a sus horas (con el reloj fijo), entrar otra persona en una caja cierra la anterior, quitar el equipo la
    cierra, cambiar el PIN la cierra (por la caja al momento; con `pin-usuario`, a lo más en 2 minutos);
  - dos navegadores con la misma llave de la página llevan cada uno su sesión, y salir en uno no cierra la del otro;
  - después de reiniciar el servicio, 401 `sesion-vencida`, y la caja pide el PIN sin perder la venta;
  - **la prueba que recorre todas las rutas** del servicio y de impresiones, por tipo, a cualquier profundidad y con las tres
    listas cerradas; y que ninguna ruta de la tienda reciba el cuerpo sin tipo;
  - `SoloSuCaja` compara también el `cajaId` de la consulta;
  - desde la misma PC, sin sesión solo pasan las excepciones de la lista;
  - por TLS no salen `/conteo`, `/_blazor` ni los archivos;
  - la copia firmada: alterada, o de otra caja, o más vieja que 7 días, no se usa; sin el hash de quien administra;
  - la revisión de la mudanza pregunta por TLS con la llave del paquete, y lo que no puede preguntar es «error»;
  - ni la sesión ni el PIN salen en ningún registro, tampoco en las cabeceras de la respuesta (hoy el servicio no registra
    peticiones; si algún día lo hace, filtra `X-Sesion` de ida y de vuelta);
  - la ventana de la principal estrena su llave por `localhost`; al cerrar (el del día 7 y el manual), la principal sigue
    entrando, también si todavía no la había estrenado;
  - respaldo de antes de 2G restaurado con la transición cerrada: todas sin equipo, también la principal; en la principal, el
    dueño da de alta su caja con el PIN de antes, pone el nuevo y da de alta a las demás; desde otro equipo, ese PIN no abre
    nada;
  - el PIN nuevo de una cuenta de administración igual al de antes se rechaza, lo ponga quien lo ponga (también
    `pin-usuario`);
  - todo PIN puesto por el código nuevo lleva la marca; el código de `Pin.Verificar` de hoy revisa bien un PIN con la marca;
  - el alta sin `?tipo=` se rechaza;
- **En Windows** (el trabajo `windows` del CI, y una rama desechable para sondear antes, #315):
  - Kestrel con Schannel saluda con el certificado hecho con `pos.llave` (el error de la llave efímera no sale);
  - diez arranques seguidos no dejan copias de la llave en el almacén de llaves de Windows, ni legibles para Usuarios;
  - el tiempo de la primera conexión TLS y de la segunda, en el `.trx`, para la caja y el servicio;
  - el plazo de saludo aparte del de conectar, con un servidor que tarda en saludar;
  - las reglas del firewall de `instalar-servicio.ps1` e `instalar-pc.ps1`, con el pwsh portátil;
  - A6-13: DPAPI de la cuenta, que otra cuenta no la abre, que una administradora no la pasa, y los
    permisos de la carpeta (`icacls`).
- **En la app:** las pruebas de la JVM del administrador de confianza y de la revisión del nombre (la llave buena pasa, otra
  no, GitHub sigue con la validación normal), del cambio de llave cortado a la mitad, y, en el emulador, TLS contra un servicio
  de prueba con su llave, sin regreso a HTTP.
- **A mano, en un fin de semana:** la primera conexión y la segunda en la principal, la caja 2 y un celular; una caja 1.0.157
  y la app 0.5.10 contra el servicio nuevo; el cambio de llave de cada equipo; que el HTTP se cierre. En el central (con el
  panel): la raíz en una laptop con Windows y en un celular con Android, y quitarla.
- **El ensayo de actualización de la compuerta** ya incluye 2G.

#### Lo que hace el segundo PR

*2026-12-07, por revisar.* Sin migración: la versión de la copia viaja en lo que sube, el latido vive en memoria y la marca es un
renglón de la bitácora.

- **Con qué copia se decidió.** La caja anota en cada cosa que va a la bandeja (abrir el turno, la venta, el abono, la entrada o
  salida, lo que anota en la bitácora y el corte) la versión de la copia con que la decidió, tomada al decidirla y no al subirla.
  Al llegar, si quien lo hizo o lo autorizó tuvo después de esa versión un cambio en su usuario o en sus permisos, queda un
  renglón «Por revisar», uno por turno y persona, con un texto que no dice qué cambió. Solo decide la versión, no la hora de la
  última escritura: un PIN mal tecleado en línea no es un cambio.
- **Lo que no deja nada:** lo que llega sin versión (de una caja de antes, o lo que ya estaba en su bandeja al actualizarla) y lo
  que trae una versión más nueva que la de la base (de otra base, o de antes de restaurar un respaldo). Solo se cuenta, por caja,
  en el registro del servicio.
- **Un permiso que se quitó** no lo cuenta esta regla: la revisión de 2B compara lo que llega con los permisos de hoy y ya lo deja
  «Por revisar».
- **El latido con historia.** El servicio recuerda los tramos en que cada caja trabajó por la bandeja con la principal a la
  vista: latía con la red buena y con algo por subir en la bandeja. Van con el reloj de la caja; los latidos a menos de 30
  segundos van en un tramo; se recuerda un día y a lo más 1000 tramos por caja. Un latido que no cuenta corta el tramo: el de
  red lenta (ahí la bandeja se usa con razón), el de la bandeja vacía (lo que hace va en línea; lo que no pudo subir se queda
  aparte y no la saca de en línea) y el de un reloj a más de un día del de la principal (dejaría un tramo en el futuro y lo
  de hoy se olvidaría). Así, dos tropiezos cortos de red, horas aparte en el mismo turno, no se juntan en un tramo. Solo
  cuenta el latido de una caja de ahora, de sí misma (con su llave, o desde la misma PC) y que no llega por el HTTP de la red;
  uno que no dice su reloj no cuenta.
- **La marca de 15 minutos.** Cada vez que llega algo de un turno hecho sin conexión, el servicio vuelve a contar con lo que ya
  está guardado de ese turno, así que da lo mismo en qué orden suba. De lo que cae en cada tramo, con un minuto de holgura a
  cada lado, cuenta del primero al último, y suma los tramos. De la bitácora, todo lo «Por revisar» se deja fuera, también lo
  que anotó la caja y quedó así al llegar, aunque conserve su hora: falla hacia no marcar. Con más de 15 minutos deja la marca
  en ese turno, una vez, a nombre del cajero y sin monto. El corte del día la dice en sus avisos, y sale en «Para revisar hoy»
  y en el «!». Una caja sin alterar solo llega a la marca si su bandeja se queda más de 15 minutos sin vaciarse con la red
  buena; por eso, quien lea una marca primero busca si a esa caja se le atoró algo al subir (lo que tenía por subir o con
  error ese día) antes de pensar que se quedó sin conexión a propósito.
- **En la bitácora se ve como «Hacer el corte del turno de otro», «Por revisar».** Usa esa acción porque ya va con el turno y no
  pide un permiso nuevo. Su texto empieza «Marca de la bandeja (no es un corte)» y no lleva minutos ni cuentas. No es un corte:
  Telegram no la avisa como diferencia, y el corte del día y el historial de cortes no cambian con ella.

**Lo que no cubre:**

- El reloj de la caja, si su red está lenta y lo que tiene por subir los dice la caja. Una caja alterada puede decirlos mal
  (decir que su bandeja está vacía, por ejemplo) y no quedar marcada, como la que deja de latir ([los riesgos](#los-riesgos)).
- El latido vive en memoria: al reiniciar el servicio se pierde lo que se sabía de antes, y eso falla hacia no marcar.
- Una caja de antes, por el HTTP de la red, no tiene sesión que esquivar: su latido no cuenta.
- El aviso del corte del día sale donde salen los demás avisos de ese corte: en «Cerrar el día» de hoy, mientras no se ha
  cerrado y fuera del piloto con eleventa. La marca está además en «Para revisar» del día en que se marcó y, ese día, en el «!».

## Los riesgos

- **Lo que ya se vio en la red antes de 2G.** El cambio de llaves lo cierra para cada equipo que lo haga. El PIN de quien
  administra deja de servir desde otro equipo desde el primer arranque, hasta que lo cambia en la principal. Un PIN de cajero
  que no se cambie sigue siendo el mismo, y por el HTTP de la red sigue entrando hasta el cierre.
- **El PIN es lo único entre una persona y su cuenta.** Sin el hash de quien administra en la copia, lo que se puede sacar de
  la copia de la caja 2 es el PIN de un cajero, y da lo que ese cajero puede.
- **Un equipo sin actualizar** tiene hasta 7 días por HTTP, como hoy, con su nombre a la vista desde el día 3.
- **Quien tuviera una llave vieja** podría estrenar una nueva antes que el equipo de verdad. El equipo lo dice, la bitácora
  lo anota, la principal lo ve en su «!», y el dueño lo da de alta otra vez sobre la misma caja; después del cierre, una llave
  vieja ya no sirve.
- **El alta confía en la primera llave** hasta que se compara la huella larga; sin compararla, queda como hoy.
- **Perder `pos.llave`** (una PC nueva sin mudanza) deja a todas las cajas y celulares sin conectar hasta darlos de alta otra
  vez. Ya pasa hoy con la identidad; con TLS se nota en cada conexión, y la franja lo dice igual que hoy.
- **Filtrarse `pos.llave`** deja hacerse pasar por la principal sin rastro. Lo cuida que la cuenta de diario no sea
  administradora; si pasa, todos los equipos se dan de alta otra vez.
- **Restaurar un respaldo de antes del cambio de llaves** pide dar de alta otra vez los equipos que ya la cambiaron. Si es
  de antes de 2G y la transición ya se cerró, se quedan sin equipo todos, también la principal, y vuelven los PIN de antes.
  La tienda se levanta desde la propia principal, sin técnico (el arranque en la misma PC). Los PIN de cajero de ese respaldo
  son los que pudieron verse en la red: conviene volver a ofrecer cambiarlos.
- **Un cajero que cambió su PIN y una caja todavía sin actualizar:** la marca va donde el código de hoy la lee, así que esa
  caja lo revisa sin conexión. Si el formato del PIN largo de 2A no lo permitiera, ese cajero no entraría sin conexión en esa
  caja mientras dure la transición: falla hacia el lado seguro.
- **Reiniciar el servicio pide el PIN otra vez.** Es el precio de no tocar la base; se mide en el ensayo.
- **Una caja que trabaja por la bandeja a propósito** queda marcada a los 15 minutos, pero solo si sigue latiendo. La que
  también corta el latido, o dice que su red está lenta o que su bandeja está vacía, no queda marcada: lo que hizo llega por la
  bandeja, y lo cuidan 2B y la vejez de la copia. Decidir qué hacer con las dos es de 2B.
- **La raíz del panel en un celular personal** solo responde por el central, porque su llave ya no existe.
- **Chrome en Android y la raíz instalada a mano:** se comprueba con el primer celular antes de P1b.
- **Windows y su almacén de llaves:** si cargar el certificado deja copias legibles, la prueba de Windows lo detiene antes de
  la tienda.

## Para el dueño

Busqué primero en los documentos y en las respuestas del 30 de noviembre y del 3 y 4 de diciembre. Ya están contestados D1,
D2, el `https://` del central, que el PIN no sube y que la venta del celular va a nombre del cajero del turno (A5-D1).
La pregunta del panel sobre instalar un certificado una vez por aparato es la pregunta 2 del #338; aquí no se repite. Quedaban
tres, y **el dueño las contestó el 2026-12-04, las tres como se recomendaba**:

1. **¿Se quita `/conteo` de la red de la tienda?** Es el conteo desde el navegador del celular (`http://<ip>:5080/conteo`).
   Hoy va en claro y D2 no lo acepta. **Recomiendo quitarlo:** la app ya cuenta y toma las fotos, y seguir con él pediría
   instalar una raíz en cada celular que cuente, y que siguiera a la IP de la caja principal, que cambia. En la misma PC
   sigue. Si sí se usa, se queda con TLS y esa raíz.
   **Contestada (dueño, 2026-12-04): quitarlo.** Sale de la red de la tienda y sigue solo en la misma PC.
2. **¿La caja queda ligada a la cuenta de Windows que la usa?** (A6-13, A9-06.) Hoy cualquier cuenta de la PC puede leer la
   llave de la caja y cambiar su copia. **Recomiendo que sí:** la llave y la copia en el perfil de esa cuenta, y nadie más
   las lee. Lo que cambia: si alguien abre la caja con **otra** cuenta de Windows de la misma PC, la caja pide el alta otra
   vez, con el PIN del dueño. Con una sola cuenta común en cada PC, como dice el plan, no se nota.
   **Contestada (dueño, 2026-12-04): sí, ligarla.**
3. **¿Quien administra puede entrar o autorizar sin conexión en la caja 2?** Hoy sí, porque la copia de la caja 2 lleva su
   PIN guardado, y un PIN guardado en una copia fuera del servicio no tiene freno de intentos; con la sesión, saber ese PIN es
   poder administrar todo. **Recomiendo que no:** la copia deja de llevar el PIN de quien tiene permisos de administración. Lo que
   cambia: si se cae la caja principal, el dueño o el encargado no entran ni autorizan en la caja 2 hasta que vuelva; los
   cajeros siguen vendiendo sin conexión como hoy. La otra forma es que esas cuentas usen una clave mucho más larga que un PIN
   de 6 dígitos, todos los días.
   **Contestada (dueño, 2026-12-04): no.** La copia de la caja 2 ya no lleva el hash de quien administra. Solo toca a las
   cajas que no son la principal: la principal no trabaja sin conexión.

## Fuentes consultadas (2026-12-04)

- Microsoft, solución de problemas de `SslStream` (el error con llaves efímeras en Windows):
  <https://learn.microsoft.com/en-us/dotnet/core/extensions/sslstream-troubleshooting>
- Preguntas frecuentes de la Chrome Root Store (en Windows toma las raíces que la cuenta agrega; el límite de 398 días es
  para lo que cuelga de sus raíces): <https://chromium.googlesource.com/chromium/src/+/main/net/data/ssl/chrome_root_store/faq.md>
- Apple, requisitos de los certificados de confianza en iOS 13 y macOS 10.15 (825 días o menos):
  <https://support.apple.com/103769>
- Android, cambios a los certificados de confianza (desde Android 7 las apps no toman las raíces del usuario si no lo piden):
  <https://android-developers.googleblog.com/2016/07/changes-to-trusted-certificate.html>
- Ayuda de Google para Pixel, dónde se administran las credenciales: <https://support.google.com/pixelphone/answer/2844832?hl=en>
- Microsoft, el plazo de conectar de `SocketsHttpHandler` (no dice si cubre el saludo):
  <https://learn.microsoft.com/en-us/dotnet/api/system.net.http.socketshttphandler.connecttimeout>
- RFC 5280, la restricción de nombres va por cada forma de nombre (IP, DNS): <https://www.rfc-editor.org/rfc/rfc5280>
- Lo medido de la primera conexión TLS: el cuerpo del #330.
