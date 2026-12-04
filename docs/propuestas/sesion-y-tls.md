# La sesión de quien entra y TLS (grupo 2G, diseño)

> **Propuesta, sin programar** (2026-12-04). Es el diseño del grupo 2G de la corrección de la auditoría 2
> ([informe](../auditorias/auditoria-2-informe.md)), escrito contra `main` `221ed90a` y la app en `a7a3e80`. Lo marcado
> **«decidido, por revisar»** es recomendación mía que el dueño todavía no contesta. Lo revisa la sesión que fusiona y lo
> aprueba el dueño antes de programar. El código lo hace el agente de 2A cuando 2A se fusione, y se fusiona el último de la
> ola 2. Aquí no se cambia nada del programa.

## Qué resuelve

Cinco hallazgos de la auditoría 2, con las decisiones D1 y D2 del dueño (2026-12-03):

| Hallazgo | Qué pasa hoy | Qué hace este diseño |
|---|---|---|
| **A6-10** (alto), la sesión completa | El servicio sabe qué caja llama por su llave, pero quién es la persona lo dice la petición (`usuarioId`) | Al entrar con PIN, una sesión con vencimiento, atada a la caja. El `usuarioId` de la petición deja de contar |
| **A6-12** (alto) | Todo viaja en claro por la red de la tienda: la llave de cada caja, los PIN, la copia | TLS con el certificado propio del servicio, fijado en las cajas y en la app |
| **A6-17** (bajo; alto en modo servidor) | «Esta PC» se decide solo por la dirección 127.0.0.1 | Desde la misma PC, sin sesión solo se entra con PIN y se leen estados que no dicen nada privado |
| **A6-13** (medio) | Cualquier cuenta de Windows de la PC abre la llave de la caja | La llave y la carpeta de la caja, de la cuenta que la usa ([para el dueño](#para-el-dueño)) |
| **A9-06** (medio) | Sin conexión, la caja 2 decide con una copia que cualquier cuenta puede cambiar | La copia de permisos y PIN, firmada por el servicio; la carpeta, como A6-13 |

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
  caja y cada celular guardan su parte pública desde el alta. El certificado se hace con esa llave al
  arrancar, y las cajas y la app comprueban que sea esa. **No hay nada que repartir** en las cajas ni en los celulares que
  ya están dados de alta, y no depende de internet ni de la hora de la PC.
- **La sesión:** al entrar con su ficha y su PIN, la caja recibe una sesión que vale solo con la llave de esa caja, vence
  sola y se cierra al salir o al entrar otra persona en esa caja. Viaja en una cabecera, nunca en la dirección.
- **Un solo punto para el `usuarioId`.** Todos los grupos de rutas pasan por `ConErrores()`. Ahí se registra un filtro que
  compara quién dice la petición con quién entró. De las 245 rutas que reciben un id de persona, 232 lo usan para quien hace
  la acción, y siempre con uno de cuatro nombres; cuando es *otra* persona (a quien se le cambia el PIN, el cajero de un
  filtro) ya lleva otro nombre. Lo que no sigue la regla va en una sola tabla, y una prueba recorre todas las rutas para que
  ninguna nueva se escape. **Los archivos de las rutas no cambian.**
- **El celular no cambia para el cajero.** Hoy no manda quién es (cobra a nombre del cajero del turno, decisión vigente
  A5-D1). Con TLS, su llave viaja cifrada; y si alguna vez manda un id de persona, se rechaza.
- **El navegador:** cookie del propio ASP.NET, formularios con su ficha, y **una raíz de un solo uso** que se instala una
  vez en cada aparato: firma el certificado del central y su llave se borra en ese momento. Instalarla en un celular
  personal no le da poder sobre ninguna otra página.
- **La transición:** el servicio nuevo atiende por TLS y, mientras quede una caja o un celular sin actualizar, también por
  HTTP como hoy. Se cierra solo cuando todos ya entraron por TLS; el dueño puede cerrarlo antes. Una caja nueva nunca
  regresa a HTTP después de ver TLS.
- **La primera conexión TLS de cada programa** tarda segundos en Windows (7.7 s en el CI del #330; luego 0.07 a 0.5 s).
  Cada programa la hace al abrir, con plazo amplio, antes de que alguien la necesite. Después, los plazos de hoy.
- **R4:** el cambio del `usuarioId` toca un renglón de `ApiControl.cs`, `SeguridadCajas.cs` y archivos nuevos, no los archivos
  de las rutas. De la ola 3, solo **3E** comparte archivos con 2G (la app y `Transporte.cs`); 3G, solo si toca el simulador.

## Lo que encontré en el código y cambia el diseño

1. **El servicio ya tiene una llave propia y las cajas ya la conocen.** `LlaveDelServicio` es una llave ECDSA P-256 que se
   hace sola la primera vez, se guarda junto a la base en `pos.llave` (fuera de la base y de sus respaldos) y firma la
   prueba de identidad (`/api/identidad`). La caja guarda su parte pública en `caja.json` (`LlaveDelServicio`) y la app en su
   alta (`Alta.llaveDelServicio`). La mudanza ya la reescribe (`CajaJson.cs`, `IdentidadDeLaPrincipal.cs`). **Es justo lo
   que un certificado fijado necesita.**
2. **Todos los grupos de rutas pasan por `ConErrores()`** (`ApiControl.cs`), y casi todos también por `SoloSuCaja()`
   (`SeguridadCajas.cs`), incluida la API de impresiones (`Program.cs`,
   `MapGroup("/api").ConErrores().SoloSuCaja().MapearApiImpresiones()`). `SoloSuCaja` ya compara el `CajaId` de lo que llega
   contra la caja de la llave. Solo el grupo de `ApiCajas.cs` (el alta, quitar un equipo) no lo lleva. Un filtro registrado en
   `ConErrores` llega a todas.
3. **La app no manda quién es.** `SolicitudCobrar.cajeroId`, `SolicitudMandarConteo.usuarioId` y `SolicitudFoto.usuarioId`
   existen en sus contratos, pero la app nunca los llena. Lo que cobra va a nombre del cajero del turno (A5-D1). Y su copia
   no trae usuarios ni hashes de PIN (`copia/Copia.kt`).
4. **Ya hay una página para el navegador en la red de la tienda:** `/conteo` (`ConteoCelular.razor`, `EntradaCelular.razor`),
   el conteo desde el celular por `http://<ip>:5080/conteo`, con usuario y PIN, y una llave en memoria
   (`SesionesCelular`, 8 horas). Con D2 no puede seguir en claro ([para el dueño](#para-el-dueño)).
5. **La IP de la caja principal cambia** (DHCP; la caja y la app ya la vuelven a buscar: `ReencuentroDeLaPrincipal.cs`,
   `Descubrimiento.kt`). Un certificado fijado por su llave no depende de la dirección. Uno para un navegador sí.
6. **La caja espera muy poco.** Leer tiene 800 ms y escribir 2.5 s (`Transporte.PlazoLectura`, `PlazoEscritura`); conectar,
   2 s y 3 s (`RedCaja.Crear`). Una conexión se cierra a los 30 s sin usarse y vive 2 minutos (`RedCaja`). Si la primera
   conexión TLS cae dentro de esos plazos, la caja se pasa a vender sin conexión.
7. **Kestrel en Windows no acepta cualquier llave.** Con una llave «efímera» (la que da `CreateSelfSigned` sin más),
   Schannel falla el saludo con «No credentials are available in the security package» (página de Microsoft sobre
   `SslStream`). La prueba de Windows tiene que cubrirlo.
8. **La carpeta de la caja deja escribir a todas las cuentas** (`instalar-caja.ps1:71`, `instalar-servicio.ps1:115`, grupo
   Usuarios con modificar) y la llave va con DPAPI de la máquina (`MainWindow.xaml.cs`, `ConfiguracionCaja.Llave`). En
   cambio, la carpeta del servicio ya es solo del sistema y de Administradores (`instalar-servicio.ps1:88`): `pos.llave` no
   la lee una cuenta común.
9. **Las dos excepciones «desde esta PC»** (`SeguridadCajas.SinLlaveDesdeEstaPc`) son el modo de prueba y lo que usan los
   guiones y las guías en Edge: entrar con PIN (`POST /api/sesion`), los respaldos de `juntar-datos-piloto.ps1` (que hoy confían
   en el `usuarioId`) y cuatro lecturas de estado.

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
  ([transición](#5-la-transición)). El firewall abre ese puerto solo a la subred local, como el 5080.
- **El certificado se hace al arrancar** con la llave de `pos.llave`: firmado por sí mismo, con un nombre neutro
  («Papelería POS») y vigente de un día antes a diez años después. No se guarda en ningún archivo: cada arranque hace uno
  nuevo con la misma llave, y para las cajas es el mismo. En Windows se carga de forma que Schannel lo acepte (hallazgo 7).
  Si para eso Windows guarda una copia de la llave en su almacén, que sea una sola, del sistema, y que una cuenta común no la
  pueda leer, igual que `pos.llave`: la prueba de Windows lo revisa.
- TLS 1.2 y 1.3, lo que traigan Windows y Android. Nada más viejo.
- **La ventana de la caja principal** sigue hablando con su servicio por `http://localhost:5080`: no sale de la PC, y así no
  paga el primer saludo. Por ahí también se pide la sesión ([decisión 3](#3-la-sesión-de-las-cajas-la-app-y-los-guiones)).
- `pos.llave` sigue donde está: solo el sistema y Administradores la leen (hallazgo 8).

**En las cajas, el instalador y la app:**

- Se conectan a `https://<ip>:<puerto>` y **aceptan el certificado solo si su llave pública es la guardada en el alta**,
  comparada en tiempo constante. El nombre, las fechas y la cadena no cuentan: la dirección cambia, la PC puede no tener la
  hora bien y no hay autoridad de por medio.
- En .NET es la función que valida el certificado del cliente HTTP (`RemoteCertificateValidationCallback`). En la app, un
  administrador de confianza propio de OkHttp que acepta esa llave y nada más, sin tocar el de GitHub (que sigue con la
  validación normal). La regla de la auditoría para el central sigue: **nada que «acepte cualquier certificado»**.
- **Sin proxy y sin redirecciones**, como hoy (`RedCaja.Manejador`, `followRedirects(false)`).

**Las cajas y celulares dados de alta antes de que existiera `pos.llave`** (sin llave del servicio guardada) la aprenden en su
primera conexión TLS, con la prueba de identidad de siempre **atada al certificado**: la firma de la prueba se revisa con la
llave del certificado de esa misma conexión, y la prueba con la huella de la llave de la caja demuestra que es el servicio
que la dio de alta. Quien se meta en medio con otro certificado no puede firmar con la llave del servicio. Así se guarda la
llave buena sin que nadie haga nada.

**El alta de una caja o un celular nuevo** pasa por TLS desde el principio, pero todavía no hay llave guardada: en ese momento
se confía en la primera. Para cerrar ese hueco, *decidido, por revisar*:

- la pantalla del alta enseña la **huella corta** de la llave del servicio (8 caracteres, por ejemplo `K7M2-Q9XD`);
- la caja principal la enseña en Configuración › Cajas;
- quien da de alta (el dueño, con su PIN) las compara una vez. Si no coinciden, no sigue.

El alta es rara (una caja nueva, un celular nuevo) y ya la hace el dueño en persona.

**Lo que no cambia:** la subida al central sigue por `http://` dentro de NetBird, como está aprobado: NetBird ya cifra ese
tramo desde la misma caja principal, y el Wi-Fi solo ve el túnel. Con `https://` hacia un central expuesto por internet sigue
la validación normal del certificado (decisión del 2026-12-03).

### 2. El navegador

#### 2a. La sesión por cookie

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
([decisión 3](#3-la-sesión-de-las-cajas-la-app-y-los-guiones)); las páginas del navegador, solo en la cookie. Una página de otro
sitio no puede hacer que el navegador mande una cabecera, y la cabecera no sirve para entrar a las páginas.

**El código de la cookie es del panel** (su paso P1b), con este diseño. 2G no programa nada del central.

#### 2b. Un certificado que se instala una vez por aparato

*Decidido, por revisar.* El panel ya escogió el certificado propio sobre un dominio (#338, pregunta 2 para el dueño). Cómo:

- **Una raíz de un solo uso.** Al preparar el central, un verbo de su consola (por ejemplo `central-certificado`) hace dos
  certificados:
  1. una **raíz** («Papelería POS · central»), que es lo que se instala en cada aparato;
  2. el **certificado del central**, firmado por esa raíz, para la dirección de NetBird del central (su IP y, si se usa, su
     nombre de NetBird), y solo para servir páginas.
- **La llave de la raíz se borra al terminar de firmar.** Nunca se guarda en disco. Así la raíz instalada solo puede
  responder por el certificado del central, aunque alguien entrara después a la máquina del central: no hay con qué firmar
  otro. Por eso instalarla en un celular personal no le da poder sobre ninguna otra página.
- **Además**, la raíz lleva restricción de nombres a la dirección del central. Es una segunda capa: no encontré que los
  navegadores la apliquen siempre a raíces instaladas a mano, así que la seguridad no depende de ella.
- **Diez años.** El límite de 398 días de Chrome se aplica a lo que cuelga de su lista de raíces, no a una raíz instalada a
  mano (preguntas frecuentes de la Chrome Root Store). Si algún navegador lo rechazara en la prueba, el plan B es un
  certificado de un año y reinstalar cada año.
- **La huella** de la raíz (8 caracteres) la imprime el verbo en la consola. Quien instala la compara en el aparato.
- **Si el central se reconstruye o cambia de dirección de NetBird,** se hace otra raíz y se reinstala en cada aparato (son
  pocos). La llave del certificado del central no se respalda: no es un secreto que haga falta para restaurar.

**Instalarlo en Windows (Edge o Chrome), sin técnico.** No pide ser administrador: va al almacén de la cuenta.

1. Abrir el archivo de la raíz (`papeleria-central.cer`) que mandó el dueño, con doble clic.
2. Comprobar que la huella que dice el dueño coincide (pestaña «Detalles», «Huella digital»; el verbo da también la forma
   larga).
3. «Instalar certificado…» › «Usuario actual» › «Colocar todos los certificados en el siguiente almacén» › «Entidades de
   certificación raíz de confianza» › «Finalizar».
4. Windows avisa que va a instalar una raíz y enseña su huella: «Sí».
5. Cerrar y abrir el navegador, y entrar a la dirección del central: el candado sale sin advertencia.

Edge y Chrome en Windows toman las raíces que la cuenta agrega a ese almacén (preguntas frecuentes de la Chrome Root Store).
Para quitarla: «Administrar certificados de usuario» › la misma carpeta › borrar «Papelería POS · central». La hoja para quien
administra trae las capturas (paso P6 del panel).

**Instalarlo en Android (Chrome), sin técnico.** El celular necesita un bloqueo de pantalla (PIN, patrón o huella): Android
no deja instalar una raíz sin él.

1. Guardar el archivo de la raíz en el celular (llega por WhatsApp o por cable).
2. Ajustes › Seguridad y privacidad › Más ajustes de seguridad › Encriptación y credenciales › Instalar un certificado ›
   «Certificado de CA». (El camino cambia un poco por marca; en Samsung está en Datos biométricos y seguridad › Otros ajustes
   de seguridad.)
3. Android advierte que quien tenga esa raíz podría ver lo que se manda: «Instalar de todos modos», y poner el bloqueo.
4. Elegir el archivo, comprobar la huella en «Credenciales de confianza» › «Usuario».
5. Abrir Chrome y entrar a la dirección del central.

Lo que no encontré dicho por Google es que Chrome en Android confíe en una raíz instalada así; se sabe que lo hace, pero
**se comprueba con el primer celular antes de programar P1b**. Si no confiara, la salida es la misma que con un dominio: la
pregunta 2 del panel con la otra respuesta. Las apps no la toman: desde Android 7 cada app decide, y la nuestra no la toma
(la app no usa el panel).

#### 2c. El navegador en la tienda

Hoy el único navegador que entra al servicio de la tienda por la red es `/conteo` (hallazgo 4). Con D2 hay dos caminos:

| | Quitar `/conteo` de la red | Seguir con `/conteo` por TLS |
|---|---|---|
| Lo que cambia para la tienda | El conteo y las fotos se hacen con la app, que ya lo hace | Nada en pantalla |
| Lo que pide | Nada | Otra raíz de un solo uso para la caja principal, instalada en cada celular que cuente |
| Lo malo | Un celular sin la app no cuenta | **La IP de la caja principal cambia** (hallazgo 5): el certificado tendría que seguirla, o la tienda fijar la IP en el módem |

Recomiendo quitarlo de la red ([para el dueño](#para-el-dueño)). Desde la misma PC, `/conteo` y la caja en el navegador siguen
por `http://localhost:5080`, que no sale de la PC.

### 3. La sesión de las cajas, la app y los guiones

*Decidido, por revisar.*

**Quién entra y cómo:**

| Quién | Cómo entra | Qué recibe |
|---|---|---|
| Una caja (también la ventana de la caja principal y la caja en el navegador de la misma PC) | Su ficha y su PIN, como hoy (`POST /api/cajas/{cajaId}/sesion`) | Además de lo de hoy (`SesionDto`), **la sesión**: un texto al azar de 32 bytes |
| `/conteo` | Usuario y PIN, como hoy (`POST /api/sesion`) | Lo mismo |
| Los guiones (`juntar-datos-piloto.ps1`) | Usuario y PIN (`POST /api/sesion`) | Lo mismo, con vida corta |
| El celular | No entra como persona, como hoy (A5-D1) | Nada. Su llave abre solo lo del celular (2A) |

**Cómo viaja y cómo se revisa:**

- En la cabecera `X-Sesion`, junto a `X-Caja-Llave`. **Nunca en la dirección** (las direcciones van a registros).
- **Atada a la caja:** una sesión solo vale con la llave con que se entró: la de la caja o, en `/conteo` y la caja en el
  navegador de la misma PC, la de la página. Robar una sin la otra no sirve.
- **Solo la piden las rutas que reciben un id de persona** ([decisión 4](#4-cada-ruta-que-hoy-recibe-usuarioid-r4)). El
  latido, el catálogo, la copia y lo demás que la caja hace sola siguen con la llave de la caja.
- El servicio guarda solo la huella (SHA-256) de cada sesión, con la persona, la caja, cuándo se abrió y cuándo vence. La
  compara en tiempo constante. Ni la sesión ni el PIN van a ningún registro.
- **Una sesión por caja:** entrar otra persona en esa caja, o salir, cierra la anterior.
- **Vence sola:** a las 16 horas en una caja (más que un turno, para no cortar a nadie a media venta), a las 8 horas en
  `/conteo` (como hoy `SesionesCelular`, que esto reemplaza) y a los 15 minutos para un guion. Sin vencimiento por no usarse
  en la caja: el cajero no debe volver a poner el PIN porque no hubo clientes.
- **Quitar un equipo o dar de baja a una persona** cierra sus sesiones al momento.
- **Vive en memoria**, como hoy las llaves de las cajas (`LlavesDeCajas`) y las de `/conteo`. Si el servicio se reinicia, cada
  caja vuelve a pedir el PIN de la misma persona (con su ficha ya elegida), sin perder lo que llevaba en la venta. Guardarlas
  en la base pediría una migración, y eso detendría a todos los grupos de la ola 3 que tocan la base (R4). Si en el ensayo
  pedir el PIN después de un apagón estorba, se guardan después, en un PR aparte.

**Lo que contesta el servicio:**

- Sin sesión, en una ruta que la pide: 401 `sesion-requerida`. Vencida o cerrada: 401 `sesion-vencida`.
- La caja, al ver cualquiera de los dos, pide el PIN de quien estaba. Mientras, si está sin la principal, sigue vendiendo sin
  conexión como hoy.
- **Quien entró sin conexión** (la caja 2 revisó el PIN con su copia) no tiene sesión. Al volver la principal, la franja dice
  «Pon tu PIN para volver a la caja principal» y la caja sigue vendiendo sin conexión hasta que lo ponga. No bloquea la venta.

**Lo que no cambia:**

- **Las autorizaciones** con el PIN de otra persona en la misma petición (un supervisor que autoriza) siguen igual: ese PIN
  se revisa en esa petición.
- **La bandeja** (`/api/bandeja`): lo que la caja hizo sin conexión llega después, sin sesión de nadie. Entra con la llave de
  la caja, y lo que no cuadre lo marca 2B «por revisar» (A9-01, D3). 2G no la toca.
- **Las fichas** siguen dando el id de cada persona sin PIN (`ApiCaja.cs`): con la sesión, saber un id ya no sirve de nada.

**El celular.** Hoy no manda quién es. Con este diseño:

- si su petición trae un id de persona (`cajeroId`, `usuarioId`), se rechaza (403): la llave del celular no habla por nadie;
- lo que cobra sigue a nombre del cajero del turno (A5-D1, que se queda como hoy salvo que el dueño diga otra cosa).

**Desde la misma PC** (A6-17), solo quedan sin llave:

- entrar con PIN (`POST /api/sesion`), que no da nada sin el PIN;
- las cuatro lecturas de estado de las guías en Edge (`/api/cajas`, `/api/eleventa`, `/api/eleventa/envios`,
  `/api/controlprint`). 3G (A6-19) decide si dicen demasiado;
- el modo de prueba, cuya base es de prueba.

Los respaldos de `juntar-datos-piloto.ps1` ya no confían en el `usuarioId`: el guion entra con el PIN y manda la sesión. Con
eso, un túnel o un proxy en la misma PC ya no abre nada que no abra el PIN.

**La llave de la caja y su copia (A6-13, A9-06).**

- **La copia de permisos y de PIN que la caja 2 usa sin conexión va firmada** con la llave del servicio. La caja la revisa
  con la llave guardada antes de decidir algo sin conexión; si no cuadra, no la usa y lo dice en la franja.
- **De quién es la caja en Windows** es pregunta para el dueño ([abajo](#para-el-dueño)): hoy cualquier cuenta de la PC lee
  la llave de la caja y cambia su copia, y la instalación dice que la caja sirve igual para cualquier cuenta
  (`docs/plan.md`, «Instalación y usuarios de Windows»).
- **Lo que no se puede cerrar en la PC del cajero:** la cuenta de Windows con que corre la caja puede todo lo que la caja
  puede, también cambiar `caja.json`. Por eso lo que llega sin conexión se revisa otra vez en el servicio (2B). La firma
  sube la barrera; no la vuelve imposible. Si la cuenta del cajero es administradora (parte B, 1.3), pesa más.

### 4. Cada ruta que hoy recibe `usuarioId` (R4)

*Decidido, por revisar.* **En un solo punto: un filtro, sin tocar los archivos de las rutas.**

**El inventario** (cada ruta leída en `main` `221ed90a`, con su manejador): **245 rutas** del servicio y de impresiones
reciben un id de persona, o un usuario con su PIN.

| Qué es el id | Rutas | Qué hace el filtro |
|---|---|---|
| **Quien hace la acción**, con su permiso revisado con ese id | 199 | Lo compara con quien entró |
| Quien hace la acción, solo guardado o para leer, sin permiso | 13 | Lo compara |
| Quien hace la acción, solo para ver o no el costo | 7 | Lo compara |
| Quien hace la acción, opcional o con un valor de respaldo (el celular, las fotos, el papel, cotizar) | 7 | Lo compara si viene; con la llave del celular, tiene que venir vacío |
| Quien hace la acción, con su usuario y su PIN en la misma petición (el alta, Telegram) | 6 | Nada: el PIN ya lo prueba |
| Lo hecho sin conexión (`/api/bandeja/*`) | 6 | Nada: es de 2B ([decisión 3](#3-la-sesión-de-las-cajas-la-app-y-los-guiones)) |
| Entrar con PIN (`/api/sesion`, `/api/cajas/{cajaId}/sesion`) | 2 | Nada: crean la sesión |
| La tienda nueva (`/api/alta/tienda-nueva`, solo desde la misma PC y con la base vacía) | 1 | Nada: crea al dueño y su sesión |
| Otros (quién atendió una impresión que sube por la bandeja, el «atiende» de un ticket del celular, dos campos que llegan y no se usan) | 4 | Los dos sin uso llevan uno de los cuatro nombres: se comparan como los demás. Los otros dos, nada |

De las 232 en que el id es **quien hace la acción**, el PIN de esa persona solo se revisa en la misma petición en el corte Z,
restaurar un respaldo y enlazar el central (además del alta y de Telegram). **En las demás manda lo que diga la petición.**

**Por qué basta un filtro:**

- **Todos los grupos de rutas pasan por `ConErrores()`** (`ApiControl.cs`), también el de `ApiCajas.cs`, que no lleva
  `SoloSuCaja` (y tiene `quitar-equipo`, con usuario). El filtro se registra ahí con **un renglón**, y vive en un archivo nuevo.
- **Quien hace la acción llega siempre con uno de cuatro nombres:** `usuarioId` en la dirección (consulta o ruta), y
  `UsuarioId`, `CajeroId` o `SolicitanteId` en el cuerpo. El filtro los lee como `SoloSuCaja` ya lee el `CajaId`.
- **Cuando el id es de otra persona, ya tiene otro nombre:** a quien se le cambian los permisos o el PIN es `{id}` en la ruta
  (`ApiUsuarios.cs`); de quién se copian es `DeUsuarioId`; los filtros de los reportes son `cajero` y `quienId`; quien autorizó
  sin conexión es `AutorizoId`; quien atendió es `atiende` o `AtendioId`. El filtro no los mira.
- **Compara y rechaza; no reescribe.** Si no coincide, 403 `otra-persona`. Los manejadores siguen igual, y los permisos se
  siguen revisando con el mismo id, que ahora es el de quien entró.

**La tabla de excepciones**, en el mismo archivo nuevo, una sola lista:

| Ruta | Por qué |
|---|---|
| `POST /api/sesion`, `POST /api/cajas/{cajaId}/sesion`, `POST /api/alta/tienda-nueva` | Crean la sesión |
| `/api/bandeja/*` (6 rutas) y `POST /api/impresiones` | Lo hecho sin conexión, que sube después de salir o de un reinicio |
| `POST /api/impresiones/copias` | Quien hace la acción llega como `AtendioId`: se compara |
| Las rutas del celular (`cotizar`, `cobrar`, `imprimir`, `mandar-conteo`, las fotos) | Con la llave del celular, el id va vacío; con la de una caja (las fotos), se compara |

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

**Que ninguna ruta se escape:** una prueba recorre todas las rutas del servicio y de impresiones (`EndpointDataSource`), busca en
sus parámetros y cuerpos cualquier id de persona, y falla si alguno no está en los cuatro nombres, ni entre los «de otra
persona», ni en la tabla de excepciones. Una ruta nueva con un nombre nuevo la tiene que clasificar quien la escriba.

**En los clientes**, el id se sigue mandando como hoy. Lo único nuevo es la cabecera, en los dos lugares de `Transporte.cs`
donde ya se pone `X-Caja-Llave`. `ClienteCaja`, `ClientePuente` y `Contingencia` pasan por ahí, así que **las 77 pantallas que
mandan `Sesion.UsuarioId` no cambian**.

**Los archivos que toca 2G** (código y pruebas aparte):

| Dónde | Archivos |
|---|---|
| El servicio | `SeguridadCajas.cs`, `ApiControl.cs` (el renglón de `ConErrores`), `ApiCaja.cs` (las dos entradas devuelven la sesión), `ApiRed.cs` (la identidad versión 2), `Program.cs`, `LlaveDelServicio.cs`, `SesionesCelular.cs` (se reemplaza), `Componentes/EntradaCelular.razor` y `ConteoCelular.razor` (según el dueño), `appsettings.json`; de `PapeleriaPos.Datos`, `ServicioControl.cs` (las autorizaciones) y `CopiaDeLaCaja.cs` (la copia firmada). Nuevos: el filtro con su tabla, las sesiones, el certificado, el calentamiento y la ruta de la transición |
| La caja | `Transporte.cs`, `ClienteCaja.cs` (`ConexionCaja` guarda la sesión), `RedCaja.cs`, `Contingencia.cs` (la copia firmada; entrar sin conexión), `ReencuentroDeLaPrincipal.cs` y `Descubrimiento.cs` (TLS primero, la identidad versión 2), `Componentes/PantallaCaja.razor`, `ConfigurarCaja.razor`, `AdministrarCajas.razor`, `FranjaContingencia.razor`, `Configuracion.razor`, y `PapeleriaPos.Caja/MainWindow.xaml.cs` |
| La instalación | `PapeleriaPos.Instalacion/IdentidadDeLaPrincipal.cs`, `CajaJson.cs`, `instalacion/instalar-servicio.ps1`, `instalar-caja.ps1` (si el dueño dice que sí a A6-13), `papeleria-pos.iss`, `juntar-datos-piloto.ps1` |
| Pruebas y CI | `.github/workflows/prueba.yml` e `instalacion.yml` (entran con `/api/sesion` y mandan `usuarioId`), el simulador (`PapeleriaPos.Herramientas/Simulador/CajaSimulada.cs`, `SimuladorCajas.cs`) y las pruebas de la API |
| La app | `caja/ClienteCaja.kt`, `Identidad.kt`, `RedLocal.kt`, `AlmacenAlta.kt`, `Conexion.kt`, `Descubrimiento.kt`, `res/xml/red_segura.xml`, y las pruebas |

**Los archivos de las rutas no cambian** (`ApiCatalogo.cs`, `ApiCompras.cs`, `ApiUsuarios.cs`, `ApiImpresiones.cs` y los demás
de la lista de 30), ni `ApiCajas.cs`, `ApiContingencia.cs` ni `TareasDeFondo.cs`.

**Con la ola 3 (R4):**

| Grupo de la ola 3 | ¿Comparte con 2G? | Qué hace |
|---|---|---|
| 3A (venta, cobro y F2) | No: 2G toca `PantallaCaja.razor`, no `PantallaVenta.razor` ni `EstadoCaja.razor` | Arranca |
| 3B (inventario y listas) | No | Arranca |
| 3C (compras, facturas, promociones) | No | Arranca |
| 3D (impresiones) | No: la tabla de excepciones vive en el servicio, no en `src/Impresiones/**` | Arranca |
| **3E (celular, lo demás)** | **Sí:** la app y `Transporte.cs` | **Espera a 2G** |
| 3F (permisos y bitácora) | No: las autorizaciones se revisan en `ServicioControl.cs`, no en `Bitacora.cs` | Arranca |
| 3G (privacidad, estabilidad) | No, salvo que «las herramientas» de 3G incluya el simulador (`PapeleriaPos.Herramientas/Simulador/`); 2G no toca `ApiCajas.cs` (`/api/estado`, A6-19) | Arranca; si toca el simulador, ese archivo espera |

En la ola 2, 2G entra rebasado sobre `ApiControl.cs` (2D), `ServicioControl.cs`, `ApiCaja.cs` y `ClienteCaja.cs` (2B),
`CopiaDeLaCaja.cs` (2A), `Program.cs` e `instalar-servicio.ps1` (2F) y `Contingencia.cs` (2B), como dice el itinerario.

### 5. La transición

**Lo que hay en las tiendas hoy:** la matriz con la caja 1.0.157, la sucursal 2 con la 1.0.63, y la app 0.5.9. Ninguno habla
TLS, y la caja nueva tiene que convivir con ellos mientras se actualizan.

**El servicio nuevo atiende de dos formas mientras dura:**

| Por dónde llega | Qué exige |
|---|---|
| TLS (el puerto nuevo) | La llave de la caja y, en las rutas de una persona, la sesión |
| HTTP desde la misma PC (`localhost`) | Lo mismo que TLS, salvo lo de [«desde la misma PC»](#3-la-sesión-de-las-cajas-la-app-y-los-guiones) |
| HTTP desde la red (el 5080 de hoy) | **Lo de hoy, solo mientras dure la transición:** las cajas 1.0.157 y la app 0.5.9 siguen trabajando |

- **El HTTP de la red se cierra solo** cuando cada caja activa y cada celular dado de alta ya entró por TLS al menos una vez.
  El servicio lo sabe por la llave de cada uno: lo anota el mismo paso que ya reconoce la llave (`SeguridadCajas`), sin que
  las cajas digan su versión.
- **A los 7 días** con alguno sin actualizar, aviso en el «!» de la caja principal, con su nombre: «La caja 2 todavía habla
  sin cifrar: actualízala».
- **El dueño lo puede cerrar antes** en Configuración, con su PIN («Cerrar el HTTP de la red»). Lo que no esté actualizado se
  queda sin la principal: la caja vende sin conexión y el celular dice que no la encuentra.
- **Cerrado no se vuelve a abrir** desde la red. Al siguiente arranque, el 5080 escucha solo en la misma PC.
- Mientras dure, quien está en el Wi-Fi puede ver lo que mandan las cajas y celulares viejos, igual que hoy. Por eso el
  orden de abajo lo deja en minutos.

**Una caja o un celular nuevos frente a una principal vieja:**

- Intentan primero TLS. Si la principal **nunca** les contestó por TLS y el puerto no contesta, siguen por HTTP como hoy y
  la franja dice «Sin cifrar: actualiza la caja principal».
- **En cuanto la ven una vez por TLS, ya no regresan a HTTP** con esa principal. Lo guardan junto a su llave. Así nadie en
  medio puede bajarlas a HTTP bloqueando el puerto.

**El orden en la tienda,** en la misma visita de fin de semana:

1. La caja principal (el servicio y su ventana): el instalador agrega la regla del firewall del puerto nuevo.
2. Las otras cajas, con el instalador o con Configuración › Actualización.
3. Los celulares: la app se actualiza sola desde GitHub con sus datos móviles; sin datos, el APK por cable, como hoy.
4. En Configuración de la principal, ver que ya no queda nadie sin cifrar.

**En una tienda sin internet fijo, nada de esto pide internet:**

- el certificado lo hace el servicio con su llave, al arrancar;
- las cajas y los celulares ya tienen la llave guardada desde su alta;
- no hay una autoridad de fuera ni un dominio que renovar;
- la hora de la PC no importa: lo fijado es la llave, no las fechas.

El instalador llega en USB como hoy, y la app se actualiza con los datos del celular o por cable.

**La sucursal 2** salta de la 1.0.63 a la versión nueva: es el mismo caso (lo cubre el ensayo de actualización de la compuerta
del central). **Una mudanza de la base a otra PC** ya reescribe la llave del servicio en `caja.json`
(`CajaJson.cs`); el instalador hace esa prueba de identidad por TLS, atada al certificado como arriba.

**El central y el panel:** la raíz se instala en la misma sentada en que se instala NetBird en cada laptop y celular de quien
administra (#338). No toca a las tiendas.

### 6. El costo de la primera conexión TLS

**Lo medido.** En el CI de Windows del #330, la primera conexión TLS del proceso tardó **7.7 s** (con la compilación de la
solución corriendo a la par); las cuarenta y tantas siguientes, de **0.07 a 0.5 s**. Es el arranque de Kestrel con TLS, el
contexto del certificado, Schannel y la compilación al vuelo de todo eso, no el saludo. En Linux no se nota. Las PC de la
tienda son más lentas que el CI y tienen antivirus.

**La regla:** cada programa hace su primera conexión TLS **al abrir**, con plazo amplio y antes de que un cajero la necesite.
Las siguientes usan los plazos de hoy.

| Quién | Primera conexión del programa | Las siguientes | Cuándo calienta |
|---|---|---|---|
| **El servicio** (Kestrel en la principal) | Él mismo se conecta a su puerto TLS al arrancar, con **60 s**. El plazo de saludo de Kestrel para las cajas: **15 s** | El saludo de Kestrel de siempre | Después de preparar la base, como `CalentarElCobro` |
| **Las otras cajas** (Windows; la ventana de la principal va por `localhost`) | Conectar (TCP), **2 s** como hoy; **el saludo, hasta 15 s**. Mientras, la ventana dice «Conectando con la caja principal…» y todavía no enseña las fichas | Conectar 2 s (3 s lo de fondo) y **el saludo, hasta 3 s**. Los plazos de cada operación (800 ms y 2.5 s) no cambian | Al abrir la ventana, antes de las fichas, con el cliente interactivo |
| **El celular** | Conectar **3 s** como hoy; **el saludo, hasta 15 s** | Conectar 3 s y leer 5 s, como hoy | Al volver al frente, con el primer latido |
| **El instalador** (la prueba de identidad de una mudanza) | **30 s** | — | No hace falta: es una sola conexión |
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

### 7. Lo que queda para el código

Lo hace el agente de 2A, en el orden de abajo, cuando 2A esté fusionado. Entra rebasado sobre lo de los demás grupos de la
ola 2 (la lista está al final de la [decisión 4](#4-cada-ruta-que-hoy-recibe-usuarioid-r4)), y `SeguridadCajas.cs`, que 2A toca
por A6-10. Se fusiona el último de la ola 2 (R4).

**Los commits, en este orden** (un PR del POS y uno de la app; el de la app después):

1. **El certificado y el puerto.** Kestrel con TLS en el puerto nuevo, el certificado hecho con `pos.llave`, el plazo de
   saludo y el calentamiento. La regla del firewall en `instalar-servicio.ps1` y en el instalador (`papeleria-pos.iss`). El
   HTTP de hoy sigue igual.
2. **La identidad atada al certificado.** `/api/identidad` (`ApiRed.cs`) firma también la llave del certificado y dice el
   puerto TLS (versión 2 del mensaje); sigue contestando la versión 1 a las cajas viejas. El aviso por UDP del
   descubrimiento no cambia (vive en `TareasDeFondo.cs`, de 2F): la caja busca el puerto TLS por omisión (5082) en la IP que
   encontró, y la versión 2 firmada le confirma el de verdad.
3. **La sesión en el servicio.** Las sesiones en memoria; las dos entradas con PIN la devuelven; la cabecera `X-Sesion`; el
   filtro registrado en `ConErrores` con su tabla de excepciones y la prueba que recorre las rutas; las autorizaciones ligadas a
   quien las pidió y a su caja; el celular sin id de persona; lo de «desde la misma PC». Exigida por TLS y por `localhost`; por
   el HTTP de la red, como hoy.
4. **Los clientes de .NET.** `RedCaja` (TLS, la llave fijada, conectar y saludar aparte, el calentamiento), `ClienteCaja`
   (`ConexionCaja` guarda la sesión que le dio la entrada; los dos 401), `Transporte.cs` (la cabecera, junto a `X-Caja-Llave`;
   así las pantallas que mandan `Sesion.UsuarioId` no cambian), `PantallaCaja.razor` (pedir el PIN de la misma persona), `ConfigurarCaja.razor` y `AdministrarCajas.razor` (la
   huella del alta), `FranjaContingencia.razor` (los avisos nuevos), la ventana de la caja (el puerto, «ya habló TLS»), el
   instalador (`IdentidadDeLaPrincipal.cs`, `CajaJson.cs`) y `juntar-datos-piloto.ps1`.
5. **La transición.** El HTTP de la red que se cierra solo, el aviso de los 7 días, «Cerrar el HTTP de la red» en
   Configuración, y escuchar solo en la misma PC al siguiente arranque.
6. **La copia firmada** (A9-06) y, si el dueño dice que sí, **la caja de una cuenta de Windows** (A6-13): su carpeta en el
   perfil de esa cuenta, la llave con DPAPI de esa cuenta, y pasar la de hoy una sola vez.
7. **`/conteo`**, según conteste el dueño: quitarlo de la red, o su raíz y su cookie.
8. **La app (otro PR, en su repositorio):** TLS con la llave fijada, la identidad versión 2, TLS primero y nunca de regreso a
   HTTP, el plazo de la primera conexión, y no mandar nunca un id de persona. `red_segura.xml` sigue dejando HTTP mientras haya
   cajas viejas; quitarlo del todo va con el acuerdo de versiones (A5-05 con A12-07, grupo 3E).

**Las pruebas.**

- **En Linux** (las suites de siempre):
  - el saludo con la llave guardada pasa; con otra llave, aunque el nombre y las fechas estén bien, no;
  - el nombre y las fechas no cuentan si la llave es la buena;
  - la identidad versión 2 con otra llave en medio que pasa la pregunta al servicio de verdad: no se acepta;
  - una caja que ya vio TLS no regresa a HTTP aunque el puerto no conteste;
  - por TLS, una ruta de persona sin sesión da 401 `sesion-requerida`; con la sesión de otra persona, 403; con la de otra caja,
    401;
  - las rutas con el id de otra persona (a quien se le cambia el PIN) y los filtros de un reporte siguen sirviendo;
  - cobrar o abrir un turno con el `CajeroId` de otra persona: 403; pedir los permisos de otra persona: 403;
  - una autorización pedida por otra persona, o en otra caja, no se gasta;
  - una autorización con PIN de otra persona sigue igual;
  - la bandeja entra sin sesión;
  - el celular con un id de persona: 403;
  - la sesión vence a sus horas (con el reloj fijo), entrar otra persona cierra la anterior, quitar el equipo la cierra;
  - después de reiniciar el servicio, 401 `sesion-vencida`, y la caja pide el PIN sin perder la venta;
  - **la prueba que recorre todas las rutas** del servicio y de impresiones: cada propiedad o parámetro con un id de persona
    está revisado por el filtro o marcado con su papel. Una ruta nueva sin marcar la hace fallar;
  - desde la misma PC, sin sesión solo pasan las excepciones de la lista;
  - el HTTP de la red: como hoy mientras dura, se cierra al ver a todos por TLS, avisa a los 7 días, y cerrado contesta que se
    use TLS;
  - ni la sesión ni el PIN salen en ningún registro.
- **En Windows** (el trabajo `windows` del CI, y una rama desechable para sondear antes, #315):
  - Kestrel con Schannel saluda con el certificado hecho con `pos.llave` (el error de la llave efímera no sale);
  - diez arranques seguidos no dejan copias de la llave en el almacén de llaves de Windows, ni legibles para Usuarios;
  - el tiempo de la primera conexión TLS y de la segunda, en el `.trx`, para la caja y el servicio;
  - el plazo de saludo aparte del de conectar, con un servidor que tarda en saludar;
  - si el dueño dice que sí a A6-13: DPAPI de la cuenta, y que otra cuenta no la abre; los permisos de la carpeta
    (`icacls`);
  - el instalador compila con la regla nueva del firewall.
- **En la app:** las pruebas de la JVM del administrador de confianza (la llave buena pasa, otra no, GitHub sigue con la
  validación normal) y, en el emulador, TLS contra un servicio de prueba con su llave, sin regreso a HTTP.
- **A mano, en un fin de semana:** la primera conexión y la segunda en la principal, la caja 2 y un celular; una caja 1.0.157
  y la app 0.5.9 contra el servicio nuevo; que el HTTP se cierre solo. En el central (con el panel): la raíz en una laptop
  con Windows y en un celular con Android.
- **El ensayo de actualización de la compuerta** ya incluye 2G.

## Los riesgos

- **Una caja o un celular sin actualizar deja abierto el HTTP de la red.** El aviso de los 7 días lo pone a la vista y el
  dueño lo puede cerrar.
- **El alta confía en la primera llave.** La huella corta lo cierra si se compara; si no se compara, queda como hoy.
- **Perder `pos.llave`** (una PC nueva sin mudanza) deja a todas las cajas y celulares sin conectar hasta darlos de alta otra
  vez. Ya pasa hoy con la identidad; con TLS se nota en cada conexión, y la franja lo dice igual que hoy.
- **Reiniciar el servicio pide el PIN otra vez.** Es el precio de no tocar la base; se mide en el ensayo.
- **La raíz del panel en un celular personal** solo responde por el central, porque su llave ya no existe.
- **Chrome en Android y la raíz instalada a mano:** se comprueba con el primer celular antes de P1b.
- **Windows y su almacén de llaves:** si cargar el certificado deja copias, la prueba de Windows lo detiene antes de la tienda.

## Para el dueño

Busqué primero en los documentos y en las respuestas del 30 de noviembre y del 3 y 4 de diciembre. Ya están contestados D1,
D2, el `https://` del central, que el PIN no sube y que la venta del celular va a nombre del cajero del turno (A5-D1).
La pregunta del panel sobre instalar un certificado una vez por aparato es la pregunta 2 del #338; aquí no se repite. Quedan
dos:

1. **¿Se quita `/conteo` de la red de la tienda?** Es el conteo desde el navegador del celular (`http://<ip>:5080/conteo`).
   Hoy va en claro y D2 no lo acepta. **Recomiendo quitarlo:** la app ya cuenta y toma las fotos, y seguir con él pediría
   instalar una raíz en cada celular que cuente, y que siguiera a la IP de la caja principal, que cambia. En la misma PC
   sigue. Si sí se usa, se queda con TLS y esa raíz.
2. **¿La caja queda ligada a la cuenta de Windows que la usa?** (A6-13, A9-06.) Hoy cualquier cuenta de la PC puede leer la
   llave de la caja y cambiar su copia. **Recomiendo que sí:** la llave y la copia en el perfil de esa cuenta, y nadie más
   las lee. Lo que cambia: si alguien abre la caja con **otra** cuenta de Windows de la misma PC, la caja pide el alta otra
   vez, con el PIN del dueño. Con una sola cuenta común en cada PC, como dice el plan, no se nota.

## Fuentes consultadas (2026-12-04)

- Microsoft, solución de problemas de `SslStream` (el error con llaves efímeras en Windows):
  <https://learn.microsoft.com/en-us/dotnet/core/extensions/sslstream-troubleshooting>
- Preguntas frecuentes de la Chrome Root Store (en Windows toma las raíces que la cuenta agrega; el límite de 398 días es
  para lo que cuelga de sus raíces): <https://chromium.googlesource.com/chromium/src/+/main/net/data/ssl/chrome_root_store/faq.md>
- Android, cambios a los certificados de confianza (desde Android 7 las apps no toman las raíces del usuario si no lo piden):
  <https://android-developers.googleblog.com/2016/07/changes-to-trusted-certificate.html>
- Ayuda de Google para Pixel, dónde se administran las credenciales: <https://support.google.com/pixelphone/answer/2844832?hl=en>
- Microsoft, el plazo de conectar de `SocketsHttpHandler` (no dice si cubre el saludo):
  <https://learn.microsoft.com/en-us/dotnet/api/system.net.http.socketshttphandler.connecttimeout>
- Lo medido de la primera conexión TLS: el cuerpo del #330.
