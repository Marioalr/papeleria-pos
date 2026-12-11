# Trámites dentro del POS

> **Investigación del 2026-10-30.** El dueño pidió ver si conviene hacer los trámites desde el POS, cuáles y cómo, sobre
> todo con el poco volumen que hay. La CURP es lo más pedido, con picos de hasta 100 al día una o dos veces al año. Su
> idea: capturar los datos, procesar, que el cajero dé clic o resuelva el captcha, atrapar el documento y mostrarlo con
> Imprimir y Compartir. «No busco saltarme el procedimiento estándar.»
>
> **Cómo se investigó:** el 2026-10-30 se leyeron las páginas públicas de cada sitio oficial (su HTML, sus scripts, sus
> avisos de privacidad y sus términos de uso). **No se envió ningún formulario ni se escribió ningún dato** en ellos, y
> no se tocó ningún captcha. Lo que solo se sabe con un envío real quedó en [lo que se verifica en la
> tienda](#lo-que-solo-se-puede-verificar-en-la-tienda). Era una propuesta, sin código.
>
> **Hecho el 2026-10-31:** el dueño pidió «el apartado de servicios, y de momento solo la CURP», abierto desde el buscador con
> `/servicios` o `/curp`. Las 12 decisiones del final se tomaron con su recomendación, **por revisar**. Qué quedó: [la CURP en la
> caja](#la-curp-en-la-caja-2026-10-31).
>
> **El recibo de CFE se revisó otra vez el 2026-10-31,** a pedido del dueño: [recibo de CFE](recibo-cfe.md).

## En corto

- **Sí conviene dentro del POS:** la **CURP** y la **cita para la verificación**. Las dos dan el documento al momento,
  sin cuenta y sin correo.
- **Con límites:** los del **IMSS** (vigencia de derechos, no derechohabiencia, NSS, semanas cotizadas). Piden un correo
  que **queda asociado a la CURP del cliente**, y el documento llega a ese correo. Tiene que ser el correo del cliente,
  nunca el de la tienda.
- **El recibo de CFE, en el celular del cliente** ([revisado el 2026-10-31](recibo-cfe.md)): en la app CFE Contigo el
  cliente entra con su cuenta de Google, sin contraseña nueva, agrega su servicio con el número y manda el PDF. Con una
  cuenta de la tienda, no: la app bloquea cuentas con muchos servicios y CFE pide uso personal.
- **No conviene:** el **acta de nacimiento** (cuenta Llave MX y pago en línea), la **constancia del SAT** (contraseña o
  e.firma) e **INFONAVIT** (cuenta). La tienda no debe teclear ni guardar contraseñas de clientes. Si el cliente trae
  el PDF, se imprime como cualquier archivo.
- **ISSSTEP:** no encontré un trámite en línea de no derechohabiencia; es en sus oficinas. El **ISSSTE** federal sí
  tiene uno, con solo la CURP: va en [otros trámites](#otros-trámites-para-revisar).
- **La idea del dueño funciona casi tal cual,** con dos ajustes: el cajero escribe (o pega) en la página oficial en
  lugar de que el POS la llene solo, y en la CURP **no hay captcha que resolver**: es invisible y, si Google duda, la
  búsqueda falla y se vuelve a intentar.
- **No hay una API para la tienda** (una conexión directa con RENAPO): el servicio web de la CURP es solo para
  dependencias de gobierno con convenio, y esos convenios lo suspenden si se usa con fines de lucro. Con CFE tampoco
  hay una.
- **Lo que gana la tienda** frente al navegador de siempre: el trámite se cobra solo, la impresión no se cobra dos
  veces, no quedan CURP ni PDF de clientes en Descargas, en el historial ni en el autollenado del navegador, y en el
  pico hay una cola.
- **Con poco volumen, lo que paga la base es la CURP** (diaria y con picos) y no dejar datos de clientes regados en la
  PC. Una vez hecha la base, cada trámite más es chico; el recibo de CFE (13 en tres meses) no la pagaría solo.
- **No es urgente:** eleventa no tiene trámites, así que va después de alcanzarla. Mientras tanto hay [prácticas que no
  piden código](#mientras-tanto-sin-programar-nada).

## La CURP en la caja (2026-10-31)

El dueño: «Como función extra solo vas a agregar el apartado de servicios, y de momento solo la CURP. Me gustaría poder ejecutar
servicios directamente desde el buscador, algo como /servicios, o incluso /curp». Se hizo con el [diseño
recomendado](#el-diseño-recomendado); lo que se decidió para hacerlo está en el [plan](plan.md#decidido-mientras-el-dueño-no-estaba-2026-10-17),
por revisar.

### Cómo se usa

- **Abrirla:** `/curp` y Enter en el cuadro de captura, Alt+2 (el rápido «CURP»), «Servicios» (`/servicios`, la lista con su
  precio) o un clic en «Trámite: CURP en gob.mx/curp», que sale arriba al buscar «curp». `/` enseña todas las acciones, con su
  comando (las de los trámites, al final: «/el» y «/tra» siguen eligiendo lo de antes). **Lo que manda el lector es un código, no
  un comando:** lo del puerto, y la ráfaga del lector de teclado (4 caracteres o más, como en el cobro), aunque empiece con «/»; con
  la lista de «/» abierta entra al ticket. Un código del lector de teclado de menos de 4 caracteres no se distingue de alguien que
  teclea rápido: después de un «/» a mano se toma como lo escrito. «curp» y Enter sigue agregando el producto CURP, como antes.
  **Escanear la CURP impresa** (su código de barras o su QR) **o teclearla** en el cuadro y Enter también abre el trámite, con la
  CURP ya revisada y copiada: se pega con Ctrl+V en la página oficial ([La CURP, escaneada o tecleada en la
  caja](#la-curp-escaneada-o-tecleada-en-la-caja)).
- **En la caja de Windows,** la página oficial (gob.mx/curp) se abre en el lugar del ticket y a la derecha queda la barra del POS:
  la CURP con su folio («CURP · T-0042»), **la dirección oficial en grande**, cómo va y los botones.
  1. El cajero escribe (o pega) la CURP en la página oficial y da «Buscar»; si el cliente no la sabe, «Datos personales». El POS
     no escribe ni da clic por él, y no toca el captcha.
  2. Revisa con el cliente el nombre y la fecha y da «Descargar pdf»: la caja lo atrapa y lo enseña (o «Ya salió», si la página
     solo lo enseña).
  3. **Imprimir** (Enter) y las copias que se pidan. Primero salen las impresoras que mide el agente (`ColaImpresion`, y las de
     `ColasImpresion` si la caja vigila [varias](impresion.md#varias-impresoras)): ahí las copias de más salen en F2. Se puede elegir
     otra impresora de la caja (de esta PC, por USB o por la red directo a la impresora), y
     entonces la caja dice que las de más no se cuentan solas y se cobran a mano. Nunca se ofrece lo que imprime en otra PC (la
     compartida `\\PC\…`, por su nombre o por su puerto; las del escritorio remoto, AnyDesk o TeamViewer), lo que no se sabe a dónde
     imprime (un puerto WSD o de otra clase, salvo que la vigile el agente), las virtuales («Microsoft Print to PDF», XPS, OneNote, fax)
     ni la de tickets. Con el cursor en la lista de impresoras, lo que se teclea (o escanea) no la cambia: se elige con las flechas
     o con el ratón. Un documento de más de 50 páginas imprime las primeras 50, y lo dice.
     **Compartir:** «Guardar en USB» lo guarda como `CURP.pdf` en la memoria USB, sin preguntar dónde (si ya tiene uno,
     `CURP (2).pdf`), y dice en cuál («Guardado en la memoria USB «KINGSTON (E:)»…»); sin memoria dice «Conecta la memoria USB del
     cliente…» y no abre nada. «Copiar para WhatsApp» (se pega con Ctrl+V en el chat del cliente).
  4. Con la primera entrega, la CURP entra al ticket una vez. Si no entra (no hay producto, o la caja principal no contesta), lo
     dice y «Agregar la CURP al ticket» la vuelve a intentar sin imprimir otra vez. **F12** termina el trámite y va al cobro, ya
     con la CURP en el ticket; **F1** lo termina y deja la venta a la vista, con la CURP en el ticket sin cobrar (para la siguiente
     CURP, o cobrar varias juntas con F12; el dueño, 2026-12-08); **Esc** lo termina (si no se cobró, sin cobrar nada). Antes de
     entregarla, F1 no lo termina: dice qué falta, como las demás teclas. F12 y F1 sirven igual con el cursor en la página
     oficial; Esc ahí es primero de la página (cierra sus listas) y la caja dice «Esc otra vez para terminar el trámite»: la segunda,
     antes de 2 segundos, lo termina. Antes de entregar, las demás teclas no lo cierran: se perdería lo escrito en la página.
     Mientras se imprime, o con la CURP entregada sin cobrar, nada que abra otra ventana (las pestañas, Ctrl+U, otro trámite) lo
     cierra: lo dice. Si una copia termina de imprimirse después de cerrarlo (Esc, o la caja se volvió a cargar), no se cobra y la
     venta lo dice hasta «Entendido», también al abrirla otra vez.
- **«Solo cobrar»,** en el mismo panel, cuando el cliente trae su archivo: vende lo del rápido (10 impresiones), como antes. «2» y
  Alt+2 cobran dos así, sin abrir el trámite.
- **Si la página no carga,** el panel lo dice, con «Reintentar» (el cursor queda ahí: Enter) y «Abrir en el navegador» (Edge
  InPrivate). En Edge se descarga el PDF y en la caja, «Elegir el PDF descargado»: la caja lo copia y sigue como siempre, con su
  folio: imprimir con la primera copia incluida, o compartir, y la CURP al ticket una vez. **El original se borra de Descargas al
  entregarlo** (imprimirlo o compartirlo), no antes: al elegirlo, la caja dice cuál va a borrar («…la caja borra de Descargas
  «CURP_….pdf»») y, al borrarlo, lo dice («Se borró de Descargas: «CURP_….pdf»»; si no puede, que se borre a mano). Sin la Papelera:
  ahí se quedaría la CURP. Solo de Descargas: uno elegido de otra carpeta nunca se borra, y la caja lo dice. Si se eligió el de otro
  cliente por error, Esc antes de entregarlo lo deja donde estaba. Lo que no abre como PDF no se cobra ni se borra.
  La ventana de Edge no es de la caja y sigue con los datos del cliente: al abrirla y al entregar, el aviso pide cerrarla.
- **En la caja del navegador** no hay panel: «Abrir gob.mx/curp en otra pestaña», el trámite ahí, y «Cobrar CURP» (una vez). El
  PDF cae en Descargas y hay que borrarlo a mano. Esa caja no ve la otra pestaña: no promete que no quede nada del cliente.

### Qué hace por dentro

- **El folio** (`TramiteEnCurso`): T-0001, T-0002… por caja, guardado en su base. Va en el archivo y en el trabajo de impresión,
  nunca el nombre ni la CURP de la persona.
- **El panel** (`PanelDeTramitesDeWindows`, lo único de Windows): un WebView2 aparte, con **su propio navegador** (su carpeta,
  `%LocalAppData%\PapeleriaPos\tramites-navegador`; ver [abajo](#el-panel-tiene-su-propio-navegador-medido-2026-12-08)) y **su
  perfil «Tramites», InPrivate**, sin autollenado ni contraseñas, sin herramientas ni atajos del navegador (Ctrl+P o Ctrl+S sacarían la página con los
  datos del cliente fuera del trámite), con el clic derecho solo para cortar, copiar y pegar. F12 en la página va a la caja; Esc,
  la segunda seguida (la primera sigue a la página).
  De los permisos, solo «varias descargas seguidas» (para el segundo PDF del mismo trámite). **Solo navega** a gob.mx, www.gob.mx
  y curp.gob.mx (con sus subdominios), por https; sus marcos, también al reCAPTCHA de Google. Lo que la página carga para verse no
  se filtra. Las ventanas nuevas se quedan en el panel o no se abren (una en blanco, tampoco).
- **Atrapar:** la descarga (DownloadStarting) va a `%LocalAppData%\PapeleriaPos\tramites\T-0042\T-0042.pdf`, sin la ventanita
  de descargas, solo si es un PDF. Se revisa que empiece como PDF y que abra (Windows.Data.Pdf); si no, no se cobra.
- **Imprimir** con WPF, en un hilo aparte (la caja no se traba mientras sale) y a 200 dpi (alcanza para una hoja carta o A4, con
  menos de la mitad de memoria que a 300), con el nombre de trabajo «T-0042 · CURP»; las copias de más, aparte, como «T-0042 ·
  CURP · copias extra». **El módulo de impresión no lo adivina por el nombre:** la caja anota lo que manda
  (`TrabajosDeTramites`, un día, también en su base local) y su agente, que corre en la misma caja, reconoce sus trabajos por el
  nombre exacto y porque entraron a la cola en los 5 minutos siguientes, aunque salgan de la impresora horas después (apagada, sin
  papel, atascada) o después de reiniciar la caja; los manda marcados (`TrabajoMedidoDto.Tramite`). La copia incluida no sale en
  F2 ni lleva precio (se cobra con la CURP; se queda su costo), las de más salen en F2 al precio de la impresión, y **de ninguna se
  guarda la miniatura**. Un archivo de un cliente que se llame «T-0042.pdf» o «T-0042 · CURP» se cobra en F2 como cualquiera; si se
  llama exactamente como un trabajo de un trámite («T-0042 · CURP»), sin su miniatura: si la marca se perdiera, no se guarda la CURP
  de nadie. Lo que salga después de un día, también en F2.
- **Cobrar:** el producto con el código «CURP» (como en eleventa); si no hay, lo del rápido «CURP». Una vez por trámite; si no
  entra, se vuelve a intentar sin imprimir otra vez.
- **Terminar** (Esc, F12 ya cobrado, cambiar de usuario, cerrar la caja): se borra lo del perfil del panel, la carpeta del
  trámite y lo copiado al portapapeles. Lo que no se pudo borrar (algo lo tenía abierto) se vuelve a intentar a los 5 y a los 30 s,
  al terminar el siguiente trámite y al abrir la caja. Si el panel no llegó a abrir, igual se quita de encima del ticket. Un trámite nuevo espera a que se limpie el
  de antes, hasta 10 segundos: después suelta el panel de antes como esté (es InPrivate) y lo anota. El registro de la caja dice
  solo «Trámite T-0042 · CURP · impreso · 1 min 12 s» (o «sin documento (sin internet)», «solo cobrar», «(descargado en Edge)», «el
  PDF elegido no estaba en Descargas: no se borró»…), sin el nombre del archivo.
- **Sin internet o con el sitio caído,** el panel lo dice, con «Reintentar» y el plan B de Edge; sin documento no hay nada que
  cobrar.

### Lo que falta

- **Lo que solo se ve en Windows y en la tienda** ([la guía](pruebas-en-tienda.md#la-curp-en-la-caja-2)): que el panel atrape el
  PDF de la CURP, el nombre del trabajo en la cola y que el agente lo reconozca, la hoja a 200 dpi sin cortes y la caja sin
  trabarse al imprimir, el captcha dentro del panel, Esc y F12 desde la página (y que la primera Esc cierre las listas de la
  página), qué impresoras salen en la lista de la caja 2, la memoria USB (algunas se ven como disco fijo y la caja no las reconoce;
  su nombre y su letra), Edge InPrivate, la carpeta Descargas de Windows y el PDF borrado al entregarlo, que el perfil quede limpio
  y la memoria de la caja 2.
- **La cola del pico** (la CURP revisada con su dígito, el turno, copiar y pegar), para febrero.
- **Los otros trámites** (la cita de verificación, los del IMSS): cada uno es una entrada más en `Tramites.Todos`, con su
  dirección, sus sitios y su producto.
- **El aviso de privacidad** en el mostrador (decisión 9): no es código.

## La tabla

| Trámite | Sitio oficial | Qué pide | Captcha o cuenta | Cómo sale el documento | Veredicto | Esfuerzo |
|---|---|---|---|---|---|---|
| **CURP** | [gob.mx/curp](https://www.gob.mx/curp/) (RENAPO, Gobernación) | La CURP, o nombre, apellidos, fecha y estado de nacimiento y sexo | reCAPTCHA invisible de Google (no hay casilla) y el filtro contra robots de Akamai. Sin cuenta | **PDF al momento** («Descargar pdf») | **Sí, dentro del POS** | La base (mediano) y la CURP encima (chico) |
| **Recibo de CFE** | App [CFE Contigo](https://play.google.com/store/apps/details?id=mx.com.cfe.cfecontigo&hl=es_MX) y [MiCFE](https://app.cfe.mx/Aplicaciones/CCFE/MiEspacio/Login.aspx) (CFE) | App: una cuenta (con Google, Apple o correo) y el número de servicio o el código de barras del recibo. Web: además el nombre del titular y el total de un recibo reciente | **Cuenta**; la web, también captcha de imagen | PDF del último recibo, dentro de la cuenta | **En el celular del cliente**, con su Google. Con una cuenta de la tienda, no | Nada (con el panel, elegir el PDF) |
| **Vigencia de derechos (IMSS)** | [Servicios digitales del IMSS](https://serviciosdigitales.imss.gob.mx/gestionAsegurados-web-externo/vigencia) | CURP, NSS y correo, que **queda asociado a la CURP** | Captcha de imagen. Sin cuenta | **Liga al correo** del cliente y de ahí el PDF. Vale solo ese día | **Con límites:** solo con el correo del cliente | Chico |
| **No derechohabiencia (IMSS)** | [IMSS Digital](https://digital.imss.gob.mx/derechohabiencia/tramite/solicitudConstancia) | CURP y correo (asociado a la CURP) | Captcha de imagen. Sin cuenta | Al correo, según el IMSS (un medio dice que también en pantalla: por verificar). Vale solo ese día | **Con límites** (como la vigencia) | Chico |
| **No derechohabiencia (ISSSTEP)** | [issstep.puebla.gob.mx](https://issstep.puebla.gob.mx/) | — | — | No encontré trámite en línea | **No:** es en sus oficinas | — |
| **Cita para la verificación** | [verificacionvehicular.puebla.gob.mx](https://verificacionvehicular.puebla.gob.mx/) (Gobierno de Puebla) | Verificentro, día y hora; placa, serie, tarjeta de circulación, marca, submarca, modelo, año, color, estado y combustible; nombre y correo | Ninguno. Sin cuenta | **PDF al momento** («Descargar cita»); se recupera con el folio o la placa | **Sí, dentro del POS** | Chico |

**El esfuerzo, a grandes rasgos** (chico: días; mediano: una o dos semanas, con las pruebas en Windows):

- **La base** se hace una vez: el panel, atrapar el documento, imprimir, cobrar y borrar. Es mediana.
- **Cada trámite** encima es chico: su dirección, su producto y cómo sale su documento.
- **Ligar la impresión con el trámite** toca el [módulo de impresión](impresion.md) (mediano). Su agente se lanza solo
  cuando el dueño lo pide.

## El diseño recomendado

Esto es para la **caja de Windows**: la ventana WPF que muestra la caja con WebView2, el navegador de Edge que la caja
ya usa por dentro. La caja en el navegador va [aparte](#en-la-caja-del-navegador).

### El panel «Trámites»

- **Se abre desde la venta** (un rápido «Trámites», o el de la CURP; lo decide el dueño) y muestra la lista: CURP, cita
  de verificación, IMSS…
- **La página oficial, tal cual:** al elegir un trámite, el POS abre el sitio oficial dentro de la caja, en un WebView2
  aparte. No se le cambia nada: el cajero ve lo mismo que vería en Edge.
- **Una barra del POS arriba** con:
  - el trámite y su folio (T-0042);
  - **la dirección oficial en grande**, para no caer en sitios falsos que cobran por la CURP;
  - el estado («Esperando el documento»);
  - tres botones: **Terminar**, **Ya salió** (ver [atrapar el documento](#atrapar-el-documento)) y **Abrir en el
    navegador**, por si algo falla.
- **Su propio perfil, aislado:** el panel no comparte cookies, historial ni autollenado con la caja ni con Edge.
  - Va en modo InPrivate (como la ventana privada de Edge: lo que guarda vive en memoria).
  - Tiene **apagados el autollenado y el guardar contraseñas**. Si no, el siguiente cliente vería sugerencias con la
    CURP del anterior.
  - Al terminar cada trámite se borra lo del perfil: cookies, caché, historial y lo escrito (Microsoft documenta cómo
    borrar cada tipo de dato de un perfil:
    [carpeta de datos de WebView2](https://learn.microsoft.com/en-us/microsoft-edge/webview2/concepts/user-data-folder),
    consultada el 2026-10-30).
- **Solo sitios oficiales:** el panel navega solo a una lista fija de dominios (las direcciones de los sitios): gob.mx,
  curp.gob.mx, imss.gob.mx, issste.gob.mx y puebla.gob.mx. Un enlace a otro sitio no se abre ahí. Lo que cada página
  carga de otros lados (el reCAPTCHA de Google, por ejemplo) sí se deja, y las ventanas nuevas que abra el sitio se
  quedan en el panel.
- **Ligero para la caja 2:** lo recomendado era la misma carpeta de datos de la caja, con otro perfil (Microsoft
  recomienda perfiles en lugar de carpetas aparte porque cada carpeta arranca su propio navegador, que pesa en memoria).
  **No funcionó:** con el navegador de la página de la caja, el panel no se puede crear ([abajo](#el-panel-tiene-su-propio-navegador-medido-2026-12-08)).
  El panel tiene su propio navegador, y cuánto pesa en la caja 2, que tiene pocos recursos, se mide en la tienda.

#### El panel tiene su propio navegador (medido, 2026-12-08)

`/curp` nunca abrió en la tienda: la caja decía «La página oficial no abrió aquí». Una prueba en Windows que crea el panel de verdad
(PR #379, `tests/PapeleriaPos.Caja.Pruebas`) dio el error: `COMException 0x8007139F` («The group or resource is not in the correct
state…») al crear el panel con el navegador de la página de la caja (`CreateCoreWebView2ControllerAsync`).

Se midió cambiando una cosa a la vez, en dos corridas de usar y tirar en el CI de GitHub: la 48164313338 (todos los casos en un
proceso; job 147824914884) y la 48164550826 (cada caso en su propio proceso; job 147825771100). Windows Server 2025 (10.0.26100),
WebView2 Runtime 158.0.4370.45, SDK `Microsoft.Web.WebView2` 1.0.3179.45, `Microsoft.AspNetCore.Components.WebView.Wpf` 10.0.110.

| Caso | Con el navegador de la página de la caja | Resultado (las dos corridas) |
|---|---|---|
| A | perfil «Tramites» + InPrivate (lo de antes) | truena 0x8007139F |
| B | sin nombre de perfil, InPrivate | truena 0x8007139F |
| C | perfil «Tramites», sin InPrivate | truena 0x8007139F |
| D | sin ninguna opción (el perfil de la caja) | truena 0x8007139F |
| F | como A, después de que el control cargó | truena 0x8007139F |
| E | **su propio navegador** (otra carpeta), perfil «Tramites» + InPrivate | **abre**, con perfil «Tramites» e InPrivate |

Es lo medido con esas versiones, no una regla de WebView2: **todavía no se sabe por qué** falla hasta el caso D, sin ninguna opción.
Desde entonces el panel crea su propio navegador (con las opciones de siempre: sin argumentos de más ni el inicio de sesión de
Windows en las páginas), lo usa para todos los trámites mientras la caja está abierta y crea otro si falla al crear un panel o si su
navegador se cae. Si se instaló un WebView2 nuevo con la caja abierta, sigue con el de antes hasta que su navegador termina solo, en
un rato sin panel, y el siguiente trámite crea uno con la versión nueva: Microsoft pide esperar a que termine
([Handling process-related events in WebView2](https://learn.microsoft.com/en-us/microsoft-edge/webview2/concepts/process-related-events)),
porque con el de antes vivo en la misma carpeta el cambio de versión puede fallar. En la hora pico la caja sigue con la versión de
antes. Una actualización real de WebView2 no se probó nunca; la prueba marca el aviso a mano. Su carpeta es del usuario de Windows de la caja, como la de los documentos de
los trámites; al cerrar cada trámite se borra lo de su perfil, y al abrir la caja se vacía entera (o se deja entera si algo la
tiene abierta, para la siguiente vez). Como está en otra carpeta, cerrar un trámite nunca toca lo de la página de la caja. Lo que
confirma el arreglo es probar `/curp` en la tienda un fin de semana.

Lo que tarda el panel solo, con una página en blanco (CI de GitHub, Windows; PR #379 en afbfda9a, corrida 48187288707). Lo que tarda
la página oficial en cargar va encima y solo se mide en la tienda:

- El primer trámite de la caja crea el navegador: 0.5 a 1 s.
- El segundo, pedido en cuanto se cobró el primero: unos 1.9 s, casi todo esperando el primer cierre (borrar lo del perfil la primera
  vez). Se paga una vez por caja: después de que el navegador terminó por estar 5 s sin panel y arrancó otro, el cliente siguiente
  esperó 0.15 s.
- Los demás: unos 0.2 s cada uno (0.15 s esperando el cierre del de antes y 0.06 s abriendo el suyo), en 15 y en 100 clientes
  seguidos, con un solo navegador y su memoria entre 230 y 260 MB.
- Si el navegador del panel se cae, con el panel abierto o sin él, el siguiente trámite crea otro y abre en 0.4 s.

Por eso no se mantiene vivo el navegador entre clientes ni se quita el borrado al cerrar.

Medido también: el SDK da un objeto nuevo cada vez que se le pide `CoreWebView2.Environment`, aunque sea el mismo panel
(`ReferenceEquals` da falso). Para saber si dos paneles usan el mismo navegador no se comparan esos objetos: el panel cuenta cuántas
veces creó el suyo.

### (a) El cajero escribe o (b) el POS llena

| | (a) El cajero escribe en la página oficial | (b) Un formulario del POS llena la página |
|---|---|---|
| **Lo que gana** | Nada que mantener: si el sitio cambia, sigue funcionando | Se escribe una sola vez, y el POS revisa el formato antes de ir al sitio (la CURP trae un dígito verificador) |
| **Lo que cuesta** | Escribir en la página (la CURP son 18 letras y números) | Se rompe sin avisar cuando el sitio cambia sus campos, y se nota con un cliente enfrente. Varias páginas (las hechas con Angular o React) no toman un valor puesto por fuera sin trucos |
| **Los términos** | Es lo que el sitio espera | Los de gob.mx no lo prohíben ni lo permiten; piden que la información sea propia y auténtica. La CURP usa un reCAPTCHA que califica toda la sesión: llenar por script podría bajar la calificación (no se sabe) |
| **El botón y el captcha** | Del cajero | Del cajero |

**Recomendación: (a), con una ayuda para el pico.** La [cola del pico](#el-pico-hasta-100-al-día) guarda la CURP ya
revisada y, cuando le toca, **la copia al portapapeles**: el cajero la pega con Ctrl+V en la página oficial y da Buscar.
Se escribe una vez, el POS revisa el dígito verificador y nadie le mete mano a la página oficial. La copia se marca para
que no quede en el historial del portapapeles de Windows, y se borra al terminar.

### Atrapar el documento

- **Cuando la página oficial descarga un PDF, WebView2 le avisa al POS antes de guardarlo** (el evento
  `DownloadStarting`). Microsoft documenta que el programa puede cancelar la descarga, cambiar dónde se guarda y ocultar
  la ventana de descargas ([DownloadStarting](https://learn.microsoft.com/en-us/dotnet/api/microsoft.web.webview2.core.corewebview2.downloadstarting),
  consultada el 2026-10-30). El POS:
  1. lo guarda en una carpeta temporal suya **con un nombre neutro**, «T-0042.pdf». El sitio de la CURP lo llama
     `CURP_` más la CURP de la persona;
  2. revisa que sea un PDF que abre: en agosto de 2026 la página de la CURP entregó PDF que no abrían;
  3. lo muestra en su visor, con **Imprimir** y **Compartir**.
- **Si el sitio no descarga** y solo muestra una página para imprimir, **Ya salió** guarda esa página como PDF (WebView2
  lo permite) y sigue igual.
- **El archivo se borra** al imprimir o compartir, a los 15 minutos si nadie lo usó, y al abrir la caja (por si se cerró
  a la mitad de un trámite).
- **Nada personal se anota.** En el registro de la caja queda «Trámite T-0042 · CURP · documento atrapado (1 página)».
  Nunca la CURP, el nombre, el nombre original del archivo ni la dirección de una liga (las ligas del IMSS llevan una
  clave).
  - [LoQueEsSecreto](../src/PapeleriaPos.Servicio/LoQueEsSecreto.cs) tacha un valor cuando su nombre es el de un
    secreto (una clave, un PIN, un código). La CURP o el nombre de un cliente no se llaman así: no se tacharían.
  - Por eso la regla es otra: **lo del trámite no se escribe nunca** en el registro de la caja, en el del servicio ni en
    lo que junta el piloto.

### Imprimir sin cobrar dos veces

- **El nombre del trabajo lleva el folio:** el POS manda el PDF a la cola de la WF-6590 de la caja 2 como
  **«T-0042 · CURP»**, nunca con el nombre ni la CURP del cliente (el nombre del trabajo se ve en la cola de Windows y
  lo guarda el módulo). Si se imprime desde el visor de WebView2, lo más probable es que el trabajo tome el nombre del
  archivo, que ya es «T-0042.pdf»: también sirve. Qué nombre llega de verdad al agente se verifica en Windows.
- **El agente lo mide como siempre.** Al ver «T-…», el servicio **lo liga al trámite**:
  - guarda su costo (tinta y papel), para la utilidad del trámite;
  - **no le pone precio ni sale en F2 «por cobrar»**: dice «Incluida en el trámite T-0042».
- **Es el mismo mecanismo que ya está pensado para los pedidos** («P-0042 · archivo.pdf», en
  [pedidos](pedidos.md#quién-lo-prepara)) y que todavía no está hecho. Se haría una vez para los dos, en el
  [módulo de impresión](../src/Impresiones/README.md).
- **Sin miniatura.** Hoy el agente guarda una miniatura de la primera página de cada trabajo. La de un trámite sería la
  CURP de un cliente guardada en la base: no se guarda.
- **Una reimpresión** desde el visor también va ligada. Si una copia extra se cobra, lo [decide el
  dueño](#decisiones-para-el-dueño).
- **Lo que se imprime fuera del panel** (desde Edge, como hoy) sale en F2 como cualquier impresión y se cobra como hoy.
- **Cómo quedó** (revisión de servicios/curp, 2026-10-31): no por el nombre, que el archivo de un cliente puede repetir, sino por lo
  que la caja anotó al mandarlo ([qué hace por dentro](#qué-hace-por-dentro)).
- **En la caja principal**, mientras sigan eleventa y Control Print, no hay panel: ahí se sigue como hoy.

### Cobrar

- **Cuando el documento sale, el POS agrega el trámite al ticket en curso:** «CURP · T-0042 · $10». Se cobra con F12,
  como todo.
- **Si el documento no sale** (el sitio falló, el PDF no abre, no apareció la persona), no se agrega nada.
- **En el piloto, la línea llega a eleventa con su producto,** como hoy las impresiones llegan como IMP. CURP ($10) y
  RECIBO ($15) ya existen allá; los nuevos (cita de verificación, IMSS) necesitan su producto en eleventa o un
  «TRÁMITE» general (decisión del dueño). Con la terminación del puente (su PR 5,
  [plan](plan.md#2026-12-04-terminar-el-puente-con-eleventa)), el producto nuevo se crea en Productos (F3) y el POS lo da de alta
  en eleventa con su «Nombre en eleventa», aunque el interruptor esté apagado: nadie lo captura dos veces.

### Compartir

| Cómo | Privacidad | Esfuerzo | Lo que piden los clientes |
|---|---|---|---|
| **WhatsApp de la tienda** (WhatsApp Web en la caja, como hoy) | El PDF queda en el chat y en el celular de la tienda hasta que se borra. El POS no puede mandarlo solo: sin la API oficial, las librerías que lo automatizan se [descartaron](whatsapp.md#descartado) porque Meta banea esos números | Chico: el POS deja el archivo listo para arrastrarlo al chat y después lo borra | Lo más pedido, según el dueño (se confirma en la tienda) |
| **Correo** | Queda en los «Enviados» de la tienda; hay que darle al POS una cuenta y su clave | Mediano | Poco (se confirma en la tienda) |
| **QR para bajarlo de la caja por el Wi-Fi** | El celular del cliente tendría que entrar a la red de las cajas, y la regla es que el público no comparta red con ellas ([seguridad](notas.md#seguridad)) | Mediano | — |
| **Memoria USB** | Bien, si el POS solo escribe en ella y no abre nada de lo que trae | Chico: «Guardar en USB» con el diálogo de Windows que la caja ya usa | Algunos |

**Recomendación: WhatsApp (a mano, como hoy) y USB.** Después de mandarlo, el cajero lo borra del chat de la tienda
(«Eliminar para mí»: al cliente le queda) y el POS borra su copia. Conviene que el WhatsApp de la tienda no guarde en la
galería del celular lo que manda y recibe. El correo, solo si se pide seguido. El QR por Wi-Fi, no.

### Privacidad

- **El aviso de privacidad,** a la vista en el mostrador (el simplificado) y el integral a la mano. La ley lo pide
  ([abajo](#la-ley-de-datos-personales-2025)) y ya estaba pendiente para los pedidos ([pedidos](pedidos.md#archivos)).
- **Solo lo necesario, y nada después.**
  - La cola guarda solo lo que pide la página oficial, y se borra al entregar o, a más tardar, al cierre del día.
  - No queda ni la huella de la CURP: con ella sola se identifica a la persona, así que la huella también sería un dato
    personal. Los pedidos guardan la huella de sus archivos para detectar repetidos; un trámite no la necesita.
  - Del trámite queda solo el tipo, la hora, quién lo hizo, el precio y si salió.
- **Contraseñas de clientes: nunca.** Si un trámite pide la cuenta del cliente (CFE, SAT, Llave MX, INFONAVIT), el
  cliente lo hace en su celular y la tienda imprime lo que le manda. Al revés, tampoco: los servicios de los clientes no
  se agregan a una cuenta de la tienda ([CFE](recibo-cfe.md#la-ley-de-datos-personales)).
- **El correo de la tienda, nunca en el IMSS:** el IMSS lo asociaría a la CURP del cliente.
- **Lo que se queda en la PC:**
  - el perfil del panel se borra en cada trámite;
  - el PDF se borra al usarlo;
  - Windows guarda el trabajo en su cola mientras el agente lo mide (para eso pide «Conservar documentos impresos»), y
    el agente lo quita después, como hoy.
- **El personal:** la ley pide que quien trata datos guarde la confidencialidad aun después de dejar el trabajo
  (artículo 20). Basta una línea en las reglas de la tienda.

### Sin internet o con el sitio caído

- **Sin internet,** el panel lo dice y no deja empezar: «Sin internet: los trámites no funcionan. Toma los datos en la
  cola si el cliente quiere volver, o pídele que regrese». La venta sigue: la caja ya trabaja sin internet.
- **Con internet pero el sitio caído,** el panel ofrece **Reintentar** y no cobra nada. El mensaje de la CURP en esos
  casos es «El servicio no está disponible, por favor intenta más tarde.».
- **En el pico,** la cola guarda los pendientes para cuando el sitio vuelva.

### Si se termina el trámite mientras el panel abre (F1, 2026-12-09)

Si el panel recibe otra apertura (o un cierre) mientras una todavía espera, la de antes ya no debe dejar nada. Medido en Windows
(#394): con dos aperturas que esperaban el mismo cierre del de antes, quedaban dos paneles, y la primera regresaba como si
hubiera abierto. Con el navegador ya creado, la segunda cierra el WebView2 de la primera mientras arranca. Con el navegador
creándose, la creación regresó sin ceder en el CI, así que ese caso no se vio. Cada apertura lleva un número, que suben cada
apertura y cada cierre. Después de cada espera (el cierre del de antes, crear el navegador, arrancar el panel), una apertura que
ya no es la vigente no pone su panel ni le dice nada a su trámite, y el registro anota «una apertura del panel quedó atrás» con
en cuál espera (sin datos del cliente). Si un trámite que sigue abierto se queda sin su apertura, no se queda en «Abriendo»:
dice «La página oficial no abrió aquí» y ofrece «Reintentar».

### Si el panel se cae con un trámite abierto

(2026-12-08, con el PR de la CURP rápida.) Si se cae el navegador del panel, o el proceso de la página (el del marco principal), el
panel se quita de la pantalla y el trámite lo dice. La frase nunca culpa a la página oficial ni dice que no hay nada que cobrar:

| Cómo iba | Lo que dice | Lo que se queda | «Reintentar» |
|---|---|---|---|
| Abriendo, o en la página | «El panel de la página se cerró solo (falla de esta PC, no de la página oficial). «Reintentar» lo abre otra vez; lo que se había escrito ahí hay que escribirlo de nuevo.» | El folio; nada entró al ticket | Abre un panel nuevo |
| Bajando el PDF, o «Ya salió» guardándolo | «El panel de la página se cerró solo mientras llegaba el documento (falla de esta PC, no de la página oficial): no llegó. «Reintentar» abre la página otra vez para bajarlo de nuevo.» | El folio; lo bajado a medias se borra y ya no se espera | Abre un panel nuevo |
| El documento ya aquí (revisándolo, listo, impreso o compartido) | «El panel de la página se cerró solo (falla de esta PC, no de la página oficial). El documento ya está aquí: se imprime y se comparte igual.» | Todo: el documento, las copias, el renglón del ticket y lo copiado para WhatsApp | No hace falta |
| Ya sin página (sin internet, no contestó, no abrió, en Edge) | Lo que ya decía | Lo que ya tenía | Abre un panel nuevo |

- **Qué la dispara:** solo la caída del navegador o del proceso de la página. Una página que tarda en contestar no cierra nada (la
  caja 2 es lenta y puede volver); tampoco un marco (el reCAPTCHA), la GPU ni los procesos de utilidades. Esos solo se anotan, una
  vez.
- **El registro** lleva el tipo, la razón y el código de salida («el panel se cerró solo (BrowserProcessExited, Unexpected, código
  -1)»), con el folio: nunca marcos, direcciones ni nada de lo escrito.
- **«Reintentar» nunca vuelve al panel muerto:** abre uno nuevo. Si se cayó el navegador, el panel lo suelta en ese momento y el
  nuevo trae otro navegador.

### En la caja del navegador

- **Los sitios oficiales no se dejan meter en otra página** (un iframe). Lo revisado el 2026-10-30:
  - gob.mx/curp manda `X-Frame-Options: SAMEORIGIN` y `frame-ancestors 'self'`: solo se deja mostrar dentro de sí misma;
  - CFE, la página del IMSS (imss.gob.mx) y la Oficina Virtual del ISSSTE, lo mismo;
  - la plataforma del Registro Civil (las actas), `DENY`: en ningún lado;
  - las páginas de los trámites del IMSS (serviciosdigitales y digital.imss.gob.mx) y la de verificación no mandan ese
    aviso. Aun así, la página del POS no puede ver ni atrapar lo que se descarga dentro de otro sitio, y las cookies de
    un sitio metido en otro suelen fallar.
- **Plan B:** en el navegador, el panel abre el sitio oficial en otra pestaña.
  1. El cajero hace el trámite ahí y el PDF cae en Descargas.
  2. Lo **elige o lo arrastra al POS**, que lo imprime y agrega el trámite al ticket.
  3. El POS le recuerda borrarlo de Descargas: el navegador no deja que una página borre archivos de la PC.

  Es la misma idea del panel de descargas recientes de [WhatsApp, etapa 1](whatsapp.md#etapa-1-captura-desde-la-pc-fase-4).

## La CURP, paso a paso

### Un día normal

1. El cajero abre el trámite CURP (hoy el rápido CURP, Alt+2, vende 10 impresiones; el dueño decide si pasa a abrir el
   trámite). Se abre gob.mx/curp en el panel.
2. Pega la CURP en la página oficial (Ctrl+V: se escaneó o se tecleó en la caja, que la revisó y la copió; ver abajo) o
   escríbela ahí. Si el cliente no la sabe, usa la pestaña «Datos personales»: nombre, apellidos, día, mes y año de
   nacimiento, sexo y estado de nacimiento.
3. Da **Buscar**. El reCAPTCHA es invisible: no hay casilla ni imágenes. Si Google duda de la sesión, la página dice que
   no se pudo y se vuelve a intentar; si sigue fallando, **Abrir en el navegador**.
4. **Revisa con el cliente** el nombre y la fecha que muestra la página: con «Datos personales» puede salir otra persona
   con datos parecidos.
5. Da **Descargar pdf**. El POS lo atrapa y lo muestra.
6. **Imprimir** (una copia) y, si el cliente lo pide, **Compartir**.
7. El ticket ya trae «CURP · T-0042 · $10». F12.
8. **Terminar** (o se termina solo al imprimir y compartir): se borran el PDF y lo del perfil del panel.

A ojo, uno o dos minutos por CURP si el sitio responde bien; se mide en la tienda.

### La CURP, escaneada o tecleada en la caja

(2026-12-08, opción 2 del dueño; decisión 3.) En la hora pico el ciclo es: bajar la CURP, imprimirla, una o dos copias, F1, la
siguiente. Lo lento era teclear los 18 caracteres en la página oficial y, si había un error (sobre todo leyendo la INE), corregir
hasta que RENAPO contestara. Ahora:

1. **En la venta se escanea la CURP impresa** (el código de barras o el QR; la INE no sirve: sus QR van cifrados) **o se teclea**
   en el cuadro de captura y Enter. Abre el trámite de la CURP, como `/curp`: su cobro entra al ticket que esté en curso.
2. **La caja la revisa y la copia.** La revisión avisa, nunca frena (RENAPO es la autoridad): la fecha, el sexo (H, M o X), la
   entidad (las 32 o NE, nacido en el extranjero), tres consonantes y el dígito verificador. Si no cuadra, lo dice («El último
   dígito no cuadra: revisa la CURP») y queda copiada igual.
3. **El cajero la pega** con Ctrl+V en el campo de la página oficial y da Enter. Buscar y el captcha siguen siendo suyos: el POS
   nunca escribe en la página. La barra dice «La CURP está copiada… Se borra del portapapeles al terminar»; **Ctrl+K** la copia
   otra vez (desde la caja o desde la página), por si se copió otra cosa encima.
4. Bajar, imprimir, y **F1** termina el trámite y deja la venta a la vista para la siguiente (el renglón se queda sin cobrar; F12
   cobra). O, de una vez, **se escanea la siguiente CURP**: termina la de antes como F1 y abre la nueva con ella.

Lo que cuida:

- **Un producto con ese mismo código gana** (se revisa en la copia de la caja, sin la red). Con otra ventana que no se deja (F2, un
  cuadro con algo a medias), no abre y dice por qué, como `/curp`; en el cobro, dice que no se usó. En ningún caso se recuerda como lo
  que no entró.
- **Con un trámite ya abierto**, según cómo va:

  | Cómo va | La CURP |
  |---|---|
  | Entregado (impreso, compartido o cobrado) | Lo termina como F1 y abre el nuevo con ella, de una vez |
  | Todavía en la página: abriendo, en ella, sin internet, no contestó, no abrió el PDF, tras una caída del panel, o en Edge | Es para ese: se copia y la barra lo dice |
  | El documento ya aquí sin entregar, o imprimiéndose | No se usa ni se recuerda; dice por qué, como F1 |

  **Llega esté el cursor donde esté:** en el cuadro, en un botón de la barra («Imprimir» lo toma al llegar el documento) o en la
  página oficial. Por el puerto, la caja la manda a la venta; con el lector de teclado, en la barra también. Lo mismo con otro panel
  de la venta abierto: «Servicios» se cierra y abre el trámite con ella; uno que no se deja (F2 con algo a medias) dice por qué. **Con el lector de
  teclado y el cursor en la página oficial**, la CURP (o el QR entero) se teclea en el campo de la página donde esté el cursor, como
  cualquier teclado: la caja no la ve. Ningún aviso del lector la enseña: dicen «una CURP».
- **Ya entregado, otra descarga no reemplaza el documento** (ni lo copiado para WhatsApp). La barra dice qué hacer: para otra copia,
  «Imprimir» otra vez; para bajarlo de nuevo, F1 (o Esc) y abrir otro trámite. F1, Esc y F12 siguen como siempre.
- **Del QR solo se toma el primer campo** (la CURP); el nombre, el sexo, la fecha y la entidad se tiran ahí mismo, también en el
  lector por puerto (antes ese QR se descartaba entero por largo). Nunca se enseñan, se guardan ni se anotan.
- **No va a ninguna búsqueda:** ni a la de productos de la venta (en el servicio ni en la copia), ni al registro de búsquedas, ni se
  le pregunta a la caja principal por su código. En la venta, tampoco lo que se va tecleando, desde que trae las iniciales, la fecha
  y el sexo. **Y ninguna dirección que sale de la caja lleva una CURP completa** (Productos, Inventario, los folios: donde el lector
  la teclee): no se manda, y la página dice «Eso es una CURP: aquí no se busca y no sale de esta caja. Una CURP se escanea o se teclea
  en la venta, que abre su trámite.», sin repetir lo escrito. Ahí cuenta solo la completa,
  porque el principio puede ser un código de verdad.
- **No queda** en el ticket, el registro, el nombre del trabajo («T-0042 · CURP» como siempre) ni en el diagnóstico del lector
  (Configuración › Acerca de › Lector dice «una CURP (no se enseña)»). La copia del portapapeles va marcada para no entrar al
  historial de Windows (Win+V) ni a la nube, se quita al terminar el trámite (si sigue ahí) y, si la caja se cerró con una, al
  abrirla.
- **Por probar en la tienda:** cuántos Tab o qué clic lleva el cursor al campo de la página oficial (su página no lo enfoca sola), y
  que el lector de la tienda mande el QR completo (la barra «|» depende de cómo esté configurado).
- **Uno a la vez (2026-12-09):** mientras el trámite de antes se cierra (su perfil se limpia, hasta 10 s), otra tecla del
  trámite, «/curp», «Servicios» o la búsqueda no abren otro: el que viene ya está en camino. Una CURP que llega en ese rato es para
  el que se abre, y se queda la última (como con el trámite ya en su página). La CURP se le da en cuanto el trámite existe, antes
  de abrir el panel. Antes, dos llamadas en ese rato abrían dos trámites y el primero quedaba sin terminar (su folio sin línea en el
  registro).
- **El aviso de la CURP se queda:** si no cuadra o no se pudo copiar, cargar la página oficial ya no lo borra. Si abrir falla, se
  dice eso, y al cargar después vuelve el aviso de la CURP.

### El pico (hasta 100 al día)

**Cuándo llega:** con lo que pide la CURP del alumno y de sus papás.

- Las **preinscripciones de la SEP en Puebla** son en febrero. En 2026 fueron entre el 3 y el 13 o el 27 de febrero,
  según el nivel (los medios no coinciden), y para 2027 se proponen del 2 al 12 de febrero
  ([Expansión](https://politica.expansion.mx/mexico/2026/02/03/ya-empezaron-preinscripcioes-2026-preescolar-primaria-secundaria),
  2026-02-03).
- El **registro a la beca Rita Cetina** está abierto **del 26 de octubre al 6 de noviembre de 2026**, según el aviso de
  la portada de [gob.mx](https://www.gob.mx/) (consultada el 2026-10-30): puede haber un pico estos días. Ese registro
  pide la Llave MX del tutor ([Crónica](https://www.cronica.com.mx/nacional/2026/02/10/beca-rita-cetina-2026-fecha-de-inicio-de-registro-en-linea-para-estudiantes-de-primaria/),
  2026-02-10): la tienda no lo hace, pero imprime las CURP que pide.

**El flujo, con una cola:**

1. **Tomar los datos rápido.** Una pantalla «Cola de CURP»: el cajero escribe la CURP y el POS revisa al momento el
   formato y el dígito verificador (un error de dedo no llega a gob.mx). Si no la saben, se toman los datos. Cada uno
   lleva un **turno** (A-23) que se le dice al cliente. Nada más: ni teléfono ni nombre si no hacen falta.
2. **Procesar** en un rato libre, o en la otra caja. «Siguiente»: el POS copia la CURP, el cajero la pega y da Buscar y
   Descargar, y el POS imprime con el turno en el nombre del trabajo («T-0042 · A-23») para ordenar las hojas.
3. **Entregar y cobrar.** Cuando el cliente vuelve con su turno, «A-23» agrega el trámite al ticket, con lo impreso ya
   ligado, y se cobra. Si no vuelve, al cierre se borra su dato y la hoja queda como no vendida.
4. **Si el sitio falla,** la cola espera y se reintenta. Cada falla se cuenta, sin datos, para saber cuánto estuvo
   caído.

**¿Vale la pena llenar la página por script en el pico?** No. Copiar y pegar da casi toda la ganancia (se escribe una
vez y sin errores) y no se rompe cuando gob.mx cambia; llenar por script ahorraría unos segundos por CURP. La cola es la
misma idea de los [pedidos](pedidos.md) (un trámite ya está en su lista): si los pedidos se hacen antes, la cola es un
pedido de tipo trámite.

## Lo que se encontró en cada trámite

Todo se revisó el 2026-10-30, salvo lo que diga otra fecha. Lo marcado como «medio» viene de la prensa, no de una
fuente oficial.

### CURP

- **El sitio:** [gob.mx/curp](https://www.gob.mx/curp/), de RENAPO (Secretaría de Gobernación). La página consulta a
  RENAPO por gob.mx (`www.gob.mx/v1/renapoCURP/consulta`) y baja el PDF de `consultas.curp.gob.mx`.
- **Qué pide:** la CURP, o en «Datos personales»: nombre, primer y segundo apellido, día, mes y año de nacimiento, sexo
  (mujer, hombre o no binario) y estado de nacimiento.
- **Captcha:** reCAPTCHA Enterprise de Google, del que califica sin preguntar (invisible): corre solo al cargar la
  página y al buscar. No hay casilla que marcar ni imágenes que resolver. La página también trae el filtro contra robots
  de Akamai, la red que reparte gob.mx. Sin cuenta, sin correo y sin código por SMS.
- **El documento:** al dar «Descargar pdf», la página pide el PDF, lo arma en el navegador y lo descarga como un archivo
  normal, llamado `CURP_` más la CURP. WebView2 ve esa descarga.
- **Es gratis:** consultarla e imprimirla no cuesta. La ficha oficial que se citaba antes ya no abre (manda a la portada
  de gob.mx); los medios lo repiten y advierten de sitios falsos que cobran
  ([Excélsior](https://www.excelsior.com.mx/nacional/como-consultar-mi-curp-en-linea/1377637), 2025-05-07). La tienda
  cobra su servicio y la impresión, no la CURP.
- **Fallas conocidas:**
  - febrero de 2024, en plenas preinscripciones: «El servicio no está disponible» al buscar y al descargar
    ([N+](https://www.nmas.com.mx/nacional/curp-que-pasa-descarga-falla-plataforma-en-plenas-preinscripciones-2024/),
    2024-02-06);
  - julio de 2026: CURP que salían como inexistentes después de una actualización de la base
    ([Eje Central](https://www.ejecentral.com.mx/documentos-sin-control-actualizacion-provoca-desaparicion-de-algunas-curp),
    medio);
  - 14 de agosto de 2026: la búsqueda funcionaba, pero el PDF descargado no abría
    ([Por Esto](https://www.poresto.com/mexico/2026/8/14/reportan-falla-al-descargar-la-curp-en-pdf-desde-pagina-oficial-del-gobierno-de-mexico.html));
  - la página tiene un aviso de mantenimiento que se prende desde un archivo de gob.mx; el último que tiene guardado es
    de media hora en una madrugada de septiembre de 2024, y hoy está apagado.
- **La CURP biométrica es otra cosa:** se tramita en persona, con cita en RENAPO, y su constancia llega al correo que se
  da ahí ([Expansión](https://politica.expansion.mx/mexico/2026/06/03/curp-biometrica-requisito-indispensable-poder-descargar),
  2026-06-03). La CURP de siempre se sigue descargando en gob.mx/curp: la página funcionaba el 2026-10-30. La tienda no
  puede hacer la biométrica.
- **Veredicto: sí, dentro del POS.** Lo que gana la tienda: el cobro automático, la impresión ligada, nada en Descargas
  y la cola en el pico.

### Recibo de CFE

Se revisó otra vez el 2026-10-31, a pedido del dueño. El detalle, con sus fuentes, está en [recibo de
CFE](recibo-cfe.md).

- **La consulta sin cuenta se acabó.** La dirección que usaba gob.mx
  (`app.cfe.mx/Aplicaciones/CCFE/ReciboDeLuzGMX/Consulta`) muestra un aviso y manda a **MiCFE**: usuario, contraseña y
  captcha de imagen, sin entrada con Google. Según un servicio no oficial que la usaba, CFE la retiró el 12 de
  septiembre de 2026. Las guías que la describen, como una de mayo de 2026
  ([Infobae](https://www.infobae.com/mexico/2026/05/03/cfe-como-descargar-el-recibo-de-luz-desde-el-celular-gratis-y-sin-necesidad-de-registrarse/)),
  ya no sirven.
- **En la app es fácil, como dijo el dueño.** En CFE Contigo se entra con Google (o Apple, o correo), se agrega un
  servicio con su número o escaneando el código de barras del recibo, y sale el último recibo en PDF. No pide ser el
  titular.
- **Pero no es para hacerlo con una cuenta de la tienda:**
  - reseñas de octubre de 2026 dicen que la app bloquea la cuenta al pasar de unos 10 servicios, o al borrar uno y
    agregar otro, y que ya no se recupera;
  - los términos de CFE piden uso personal, no comercial, y quien tiene la cuenta responde por todo lo que se haga con
    ella;
  - los servicios de clientes en una cuenta de la tienda serían datos de terceros a cargo de la tienda;
  - la web, además, pide el nombre del titular y el total de un recibo reciente para agregar un servicio.
- **No hay API:** ni oficial ni para negocios. Lo que se vende como «API del recibo» es de terceros, sin convenio
  conocido con CFE, y no se usa.
- **El volumen:** en eleventa, RECIBO salió 13 veces en tres meses (copia del 2026-10-24).
- **Veredicto: en el celular del cliente.** El cliente entra a la app con su Google (no teclea contraseña), agrega su
  servicio y manda el PDF al WhatsApp de la tienda; se imprime y se cobra RECIBO ($15). No hay nada que programar; con
  el panel, el cajero elige el PDF y se cobra solo.

### Vigencia de derechos (IMSS)

- **El sitio:** [Servicios digitales del IMSS](https://serviciosdigitales.imss.gob.mx/gestionAsegurados-web-externo/vigencia).
  Es el trámite IMSS-02-020-B y es gratis ([ficha](https://www.imss.gob.mx/tramites/imss02020)).
- **Qué pide:**
  - CURP, NSS, correo y su confirmación (el campo de la confirmación no deja pegar);
  - las letras de un captcha de imagen («usa mayúsculas y minúsculas»).
- **El correo queda ligado:** la página avisa que el correo **queda asociado a la CURP**, y si ya hay otro correo
  ligado ofrece cambiarlo. Además rechaza los correos de Gmail con «+» o «-», así que no se puede usar una variante del
  correo de la tienda.
- **El documento:** después de Continuar, el IMSS manda una liga de confirmación al correo; al abrirla se descarga la
  constancia ([IDC](https://idconline.mx/seguridad-social/2026/07/31/vigencia-de-derechos-imss-descarga-tu-constancia-en-linea),
  2026-07-31). La constancia **vale solo el día en que se emite** (ficha del IMSS).
- **Protección:** Imperva, un filtro contra robots delante del sitio. La página no manda el aviso que impide meterla en
  otra página.
- **Las vías del cliente:** la app IMSS Digital o su Unidad de Medicina Familiar (ficha del IMSS).
- **Veredicto: con límites.**
  - En el POS, el cajero escribe los datos con el correo **del cliente** y resuelve el captcha.
  - El cliente abre la liga en su celular y, o baja el PDF y lo manda, o le pasa la liga a la tienda por WhatsApp y el
    panel la abre y atrapa el PDF. Que la liga funcione en otro navegador se verifica en la tienda.
  - Con el correo de la tienda, no: quedaría como el correo del cliente en el IMSS.
  - Lo que gana la tienda es menos que con la CURP: el cobro automático y que el PDF no quede en Descargas. La espera
    del correo es la misma.

### No derechohabiencia (IMSS e ISSSTEP)

- **IMSS:** la [página informativa](https://www.imss.gob.mx/constancia-no-derechohabiencia) lleva a
  [IMSS Digital](https://digital.imss.gob.mx/derechohabiencia/tramite/solicitudConstancia).
  - Pide la CURP (los demás datos salen de ella), el correo con su confirmación y un captcha de imagen de 5 letras.
  - Dice que el correo queda asociado a la CURP.
  - Según sus preguntas frecuentes, el documento llega a ese correo y el trámite solo se hace en línea. Una nota de
    [Crónica](https://www.cronica.com.mx/nacional/2026/09/28/constancia-de-no-derechohabiencia-del-imss-como-obtenerla-y-para-que-sirve/)
    (2026-09-28) dice que aparece para descargarlo e imprimirlo. **Por verificar** cuál de las dos.
  - Vale solo el día en que se emite, y no se emite si la persona sí tiene derecho al servicio médico.
- **ISSSTEP** (los trabajadores del gobierno de Puebla): su [sitio](https://issstep.puebla.gob.mx/) no tiene un trámite
  en línea de no derechohabiencia, y sus boletines hablan de la vigencia de derechos como un servicio de sus oficinas.
  **Es presencial.**
- **ISSSTE** (el federal), por si es lo que piden los clientes: su Oficina Virtual da la acreditación de no afiliación
  con solo la CURP. Va en [otros trámites](#otros-trámites-para-revisar).
- **Veredicto:** el del IMSS, con límites (como la vigencia); el del ISSSTEP, no.

### Cita para la verificación (Puebla)

- **El sitio:** [verificacionvehicular.puebla.gob.mx](https://verificacionvehicular.puebla.gob.mx/), del Gobierno de
  Puebla. Se actualizó en septiembre de 2026.
  - Antes las citas iban en citasenlinea.puebla.gob.mx, que se cayó en junio de 2023 a una semana del plazo
    ([Milenio](https://amp.milenio.com/politica/gobierno/colapsa-portal-citas-verificacion-vehicular-puebla),
    2023-06-22).
- **Qué pide,** en cuatro pasos:
  1. el verificentro;
  2. el día y la hora;
  3. el vehículo: placa, número de serie, número de tarjeta de circulación, marca, submarca, modelo, año, color, estado
     y combustible (y una casilla de verificación voluntaria para los de otro estado);
  4. el contacto: nombre completo (o razón social, si es empresa) y correo.
- **Captcha:** ninguno. Sin cuenta.
- **El documento:** la confirmación muestra el folio y un QR, y «Descargar cita» baja un PDF. La cita se vuelve a buscar
  con el folio o la placa, para descargarla o cancelarla.
- **Los costos,** según el mismo sitio: la verificación cuesta $628 (hologramas 00, 0, 1 y 2) y la multa por verificar
  tarde, $2,346. Agendar la cita no pide pago.
- **Lo que se lleva al verificentro,** según la confirmación: el folio impreso, una identificación, la tarjeta de
  circulación y el certificado anterior, entre otros.
- **No es una API:** la página habla con una interfaz interna suya (`/api/cita/…`). No está ofrecida a terceros, y
  usarla directo sería automatizar el sitio.
- **Veredicto: sí, dentro del POS.** Es donde más se escribe (unos 15 campos), pero todo viene de la tarjeta de
  circulación que el cliente trae en la mano, y se escribe en la página oficial, como la CURP.
  - El correo: el del cliente, porque ahí le llega lo que mande el sitio. Si no tiene, lo [decide el
    dueño](#decisiones-para-el-dueño).
  - Lo que gana la tienda: el PDF de la cita sale y se imprime en el mismo paso, y el trámite se cobra solo.

## Otros trámites, para revisar

Revisados el 2026-10-30.

| Trámite | Sitio | Lo que encontré | Veredicto |
|---|---|---|---|
| **Acreditación de no afiliación (ISSSTE)** | [Oficina Virtual del ISSSTE](https://oficinavirtual.issste.gob.mx/Servicios/Acreditaci%C3%B3n-de-No-Afiliaci%C3%B3n) | Solo la CURP y un reCAPTCHA de Google (parece el de la casilla; por confirmar). Si el documento sale al momento, por verificar | **Proponer:** parece tan simple como la CURP |
| **NSS, asignación o localización (IMSS)** | [Servicios digitales del IMSS](https://serviciosdigitales.imss.gob.mx/gestionAsegurados-web-externo/asignacionNSS) | CURP y correo (asociado a la CURP), captcha de imagen, y un paso para el domicilio. Cómo llega, por verificar: la [ficha](https://imss.gob.mx/tramites/imss02008) no lo dice. Gratis | Con límites, como la vigencia |
| **Semanas cotizadas (IMSS)** | [SISEC del IMSS](https://serviciosdigitales.imss.gob.mx/semanascotizadas-web/usuarios/IngresoAsegurado) | CURP, NSS, correo y celular (cada uno con su confirmación) y captcha de imagen; el correo queda ligado. Cómo llega, por verificar | Con límites, como la vigencia |
| **Acta de nacimiento** | gob.mx/ActaNacimiento manda a [miregistrocivil.gob.mx](https://www.miregistrocivil.gob.mx/), la Plataforma Nacional del Registro Civil | Se elige el estado; usa reCAPTCHA. La página pide la Llave MX (la cuenta de identidad del gobierno, con contraseña) para ver el estado de un trámite, y según medios también para pedir el acta, desde 2025 o 2026: no coinciden ([Expansión](https://politica.expansion.mx/mexico/2026/03/17/cambia-tramite-acta-de-nacimiento-certificada-llave-mx), 2026-03-17). Se paga en línea. En Puebla, $170 según un medio que cita la Ley de Ingresos ([Cultura Colectiva](https://news.culturacolectiva.com/noticias/mexico/acta-de-nacimiento-puebla-en-linea-costo-requisitos/), 2026-08-31) | **No:** cuenta y pago del cliente |
| **Constancia de situación fiscal (SAT)** | sat.gob.mx | RFC y contraseña o e.firma; sin ellas, SAT ID la manda al correo en días ([Bloomberg Línea](https://www.bloomberglinea.com/latinoamerica/mexico/constancia-de-situacion-fiscal-como-sacarla-en-linea-y-en-cuanto-tiempo-la-entrega-el-sat-en-2026/), medio) | **No:** la contraseña o la e.firma del cliente (la e.firma vale como su firma) |
| **Precalificación INFONAVIT** | Mi Cuenta Infonavit | Pide iniciar sesión; el sitio rechazó la lectura automática (403), así que no se revisó a fondo | **No:** cuenta del cliente |
| **Antecedentes no penales (Puebla)** | [Ventanilla digital de la Fiscalía](https://fiscalia.puebla.gob.mx/Ventanilla_Digital/Constancia_Digital) | En línea solo si la anterior es de hace un año o menos; si no, cita en persona. Se genera una referencia de pago | **No:** pago, y casi siempre en persona |
| **Licencia y control vehicular (Puebla)** | Ventanilla y citas del estado | Se pagan con línea de captura o tarjeta; la licencia es en persona, con cita en citasenlinea.puebla.gob.mx (con reCAPTCHA) | **No** por ahora (pagos); la cita, quizá después |
| **Preinscripción SEP Puebla** | preinscripcion.seppue.gob.mx | Solo abre en febrero; hoy su certificado no corresponde a su dirección (fuera de temporada) | **Revisar en enero:** llega junto con el pico de la CURP |
| **Registro a la beca Rita Cetina** | gob.mx | Abierto del 26 de octubre al 6 de noviembre de 2026; pide la Llave MX del tutor (medio) | **No** dentro del POS, pero explica picos de CURP como el de estos días |

Otros que también se piden, como la cita del pasaporte o la del INE, no se revisaron.

## La ley y los términos

### La ley de datos personales (2025)

- **Sí, la de 2025 reemplazó a la de 2010.** La nueva Ley Federal de Protección de Datos Personales en Posesión de los
  Particulares se publicó en el DOF el 20 de marzo de 2025, entró en vigor al día siguiente y abrogó la de 2010. Su
  texto vigente tiene una reforma del 14 de noviembre de 2025 ([Cámara de
  Diputados](https://www.diputados.gob.mx/LeyesBiblio/pdf/LFPDPPP.pdf), consultado el 2026-10-30).
  - La autoridad ya no es el INAI: es la **Secretaría Anticorrupción y Buen Gobierno** (artículo 2).
  - No encontré un reglamento nuevo publicado.
- **Aplica a la tienda:** aplica a cualquier persona o negocio privado que trate datos personales. Solo se exceptúa el
  uso personal, sin fines comerciales (artículo 1).
- **Lo que pide:**
  - **Un aviso de privacidad** (artículos 14 a 16) que diga quién es el responsable y su domicilio, qué datos se toman,
    para qué, cómo limitar su uso, cómo ejercer los derechos ARCO (acceso, rectificación, cancelación y oposición) y
    cómo se avisan los cambios. Cuando los datos se toman por medios electrónicos basta el **simplificado** (las
    primeras cuatro cosas y dónde ver el integral).
  - **El consentimiento** (artículos 7 a 9). Por regla vale el tácito: el aviso estaba a la vista y el cliente no se
    opuso. Los datos financieros o patrimoniales piden consentimiento expreso, y los **sensibles** (la salud, por
    ejemplo), **expreso y por escrito**. No hace falta cuando los datos se necesitan para cumplir lo que el cliente
    pidió (artículo 9, fracción IV): hacer su trámite. El aviso sí.
  - **Guardarlos lo mínimo** (artículo 10): cuando ya no se necesitan para lo que se tomaron, se borran.
  - **Medidas de seguridad** (artículo 18), y avisar de inmediato al titular de una fuga que lo afecte (artículo 19).
  - **La confidencialidad del personal,** aun después de dejar el trabajo (artículo 20).
  - **Las multas** van de 100 a 320,000 UMA (artículo 59), y hay cárcel para quien lucre con una fuga o con engaños
    (artículos 62 a 64).
- **Para los trámites:**
  - el aviso a la vista en el mostrador;
  - los datos, solo para hacer el trámite, y borrados al entregar;
  - nada de CURP en los registros, los PDF borrados y el perfil limpio;
  - ningún dato de salud guardado: las constancias del IMSS dicen si alguien tiene servicio médico, no cómo está de
    salud, pero tampoco se guardan.

### Lo que dicen los sitios

- **gob.mx** ([términos](https://www.gob.mx/terminos)):
  - autoriza ver y descargar sus materiales para uso personal y no comercial, y no pasarlos a terceros;
  - pide que quien hace un trámite dé información propia y auténtica;
  - prohíbe dañar o estorbar sus sistemas;
  - no dice nada de ayudar a otra persona con su trámite ni de abrir la página dentro de un programa.

  En la práctica, la tienda ayuda al titular, que está presente, con su propio documento, y cobra su servicio y la
  impresión, no el documento; al cliente se le dice que el trámite es gratis en gob.mx. Es una zona gris donde las
  papelerías trabajan desde siempre, pero no hay una autorización expresa.
- **CFE** ([términos](https://www.cfe.mx/Pages/TerminosyCondiciones.aspx), revisados otra vez el 2026-10-31): uso
  personal y no comercial, también en sus aplicaciones; la cuenta es personal y quien la tiene responde por todo lo que
  se haga con ella. Por eso la tienda no usa una cuenta suya para recibos de clientes: el cliente lo hace en su celular.
- **IMSS:** no encontré términos propios en esas páginas. Lo que sí dicen: el correo queda asociado a la CURP, y sus
  avisos de privacidad dicen para qué usan los datos.
- **Abrirlos dentro de la caja:** el aviso que impide meter un sitio en otra página (X-Frame-Options) aplica a los
  iframes, no a un navegador como WebView2, que abre la página completa, como Edge.
- **Automatizar:** ningún sitio lo permite expresamente, y la propuesta no automatiza nada: el cajero escribe, el cajero
  da clic y el cajero resuelve los captchas.

### ¿Hay una API oficial?

- **CURP (RENAPO): confirmado que no es para la tienda.** RENAPO da sus «Servicios Web de CURP» por **convenio de
  coordinación** a dependencias de gobierno. Por ejemplo, a la Secretaría de Educación de Guanajuato
  ([DOF](https://dof.gob.mx/nota_detalle.php?codigo=5793937), 2026-07-20) y a la Secretaría de Bienestar del Estado de
  México ([DOF](https://dof.gob.mx/nota_detalle.php?codigo=5799137), 2026-09-21). Esos convenios suspenden el servicio,
  entre otras causas, por **usarlo con fines de lucro**.
- **La Plataforma Única de Identidad** (lineamientos en el DOF del 27 de noviembre de 2025) tampoco: la usan las
  autoridades ([IDC](https://idconline.mx/corporativo/2025/11/27/publican-reglas-de-la-plataforma-unica-de-identidad)).
- **CFE: confirmado que no hay una para la tienda** (2026-10-31). No tiene portal para programadores, los comisionistas
  solo cobran, y lo que se vende como «API del recibo» son servicios no oficiales o de verificación de identidad, sin
  convenio conocido con CFE, que piden además el nombre del titular y el total de un recibo reciente
  ([detalle](recibo-cfe.md#hay-una-api)).
- **IMSS y verificación:** no encontré una API pública para estos trámites. Sus páginas hablan con interfaces internas
  suyas; usarlas directo sería automatizar el sitio, justo lo que no se quiere.

## Riesgos

- **Los sitios cambian, y rápido.** Entre 2025 y 2026, la consulta del recibo de CFE pasó a pedir cuenta (el 12 de
  septiembre de 2026, según un tercero), el acta se fue a una plataforma nueva con Llave MX y la página de verificación
  se rehízo. Por eso:
  - nada de llenar por script;
  - cada trámite es solo su dirección, su producto y cómo sale su documento;
  - si algo cambia, **Abrir en el navegador** y elegir el PDF siguen funcionando.
- **Los captchas.** El de la CURP es invisible: si Google califica mal la sesión (por ejemplo, muchas consultas seguidas
  desde la misma conexión en el pico), la búsqueda falla y no hay nada que resolver: se reintenta o se usa Edge. Los del
  IMSS son de imagen: los resuelve el cajero.
- **Los filtros contra robots** (Akamai en gob.mx; Imperva en el IMSS y en CFE): 100 consultas en un día desde la misma
  conexión podrían frenarse. Se ve en el pico.
- **Un PDF que no abre** (como en agosto de 2026): el POS lo revisa antes de imprimir y, si no abre, no cobra.
- **La persona equivocada:** con «Datos personales» puede salir otra persona; se confirma con el cliente antes de
  imprimir.
- **Las copias que quedan:**
  - las miniaturas: hoy el módulo guarda la de cada trabajo impreso, y Control Print también. Una CURP impresa hoy deja
    su miniatura en la base de quien la midió (Control Print en la caja principal, el POS en la caja 2): es una nota
    para el agente del módulo de impresión. En el POS, la miniatura se quita de la base a los 7 días de cobrada o no vendida y
    de la bandeja de la caja al subir; los respaldos de la base la guardan hasta que se borran (30 días);
  - WhatsApp guarda lo que se manda;
  - el portapapeles, si guarda historial;
  - la cola de Windows, mientras el agente mide.
- **La ley:** los términos piden uso personal (zona gris); el aviso de privacidad está pendiente; las multas son altas,
  aunque el riesgo práctico de una papelería sea bajo.
- **Las contraseñas de clientes:** la tentación de «hágamelo usted» con la cuenta del cliente. Va una regla firme.
- **Una cuenta de la tienda con servicios de clientes (CFE):** la app de CFE bloquea cuentas con muchos servicios, y
  no se recuperan (reseñas de octubre de 2026). Si fuera la cuenta con el servicio de luz de la propia tienda, se
  perdería también su recibo. Ninguna cuenta de la tienda lleva servicios de clientes.
- **Los sitios de «consulta sin registro» del recibo de luz:** no son de CFE, piden el nombre, el número y el total, y
  CFE advierte que esos sitios roban datos. Ni usarlos ni recomendarlos.
- **El correo de la tienda en el IMSS:** quedaría asociado a la CURP del cliente, y los avisos del IMSS para el cliente
  llegarían a la tienda.
- **La memoria de la caja 2:** un WebView2 más.

## Lo que solo se puede verificar en la tienda

Sábado o domingo, en la caja 2, con un cliente real que esté de acuerdo (o con los datos del dueño, si él quiere):

1. Que el panel atrape el PDF de la CURP (una descarga que el sitio arma en el navegador) y el de la cita de
   verificación, y que el visor los muestre.
2. Que el reCAPTCHA invisible de la CURP no falle más en el panel que en Edge, y cuántas veces sale «El servicio no está
   disponible».
3. Cuánto tarda cada trámite, de principio a fin, en un día normal y en uno de pico.
4. **IMSS:** que la liga del correo abra en el panel (otro navegador que el que la pidió) y baje el PDF; si la no
   derechohabiencia sale en pantalla o solo por correo; cómo llegan el NSS y las semanas cotizadas.
5. **ISSSTE:** qué captcha muestra y si el PDF sale al momento.
6. **Verificación:** que salga el PDF, y si el sitio también manda correo.
7. **Imprimir:** qué nombre de trabajo llega al agente («T-0042 · CURP» o «T-0042.pdf»), que no se guarde la miniatura y
   que el trabajo salga de la cola de Windows.
8. Cuánta memoria usa la caja 2 con el panel abierto.
9. **Qué piden los clientes:** ISSSTEP o ISSSTE, cuántos piden compartir y por dónde.
10. **CFE:** lo que piden hoy la app y MiCFE, que revisa el dueño con la cuenta y el servicio de la tienda: la lista en
    [recibo de CFE](recibo-cfe.md#lo-que-solo-se-sabe-con-una-sesión-real).
11. **La CURP escaneada en la caja:** cuántos Tab o qué clic llevan el cursor al campo de la página oficial para pegarla, que el
    lector mande completo el QR de la CURP impresa, y cuánto tarda una CURP con el ciclo nuevo
    ([La CURP, escaneada o tecleada en la caja](#la-curp-escaneada-o-tecleada-en-la-caja)).

Lo de la CURP ya está en la [guía del fin de semana](pruebas-en-tienda.md#la-curp-en-la-caja-2) (2026-10-31).

## Mientras tanto, sin programar nada

Para el pico de estos días (la beca Rita Cetina) y hasta que exista el panel:

- Los trámites, en una **ventana InPrivate de Edge**: no guarda historial ni autollenado. Se cierra entre cliente y
  cliente.
- **Nunca guardar contraseñas de clientes** en el navegador, ni teclearlas: el cliente escribe la suya en su celular.
- **Borrar de Descargas** los PDF de clientes al imprimirlos o, a más tardar, al cierre.
- En el IMSS, **solo el correo del cliente**.
- **El recibo de CFE:** guiar al cliente en su celular (CFE Contigo, entrar con su Google, agregar su servicio y mandar
  el PDF al WhatsApp de la tienda). Nunca en una cuenta de la tienda ni en sitios de «consulta sin registro».
- Cobrar con los productos de siempre (CURP $10, RECIBO $15).

## Decisiones para el dueño

El 2026-10-31, con el dueño fuera todo el día y su pedido de la CURP, se tomaron las 12 primeras con la recomendación:
**decidido, por revisar** (también en el [plan](plan.md#decidido-mientras-el-dueño-no-estaba-2026-10-17)). Ninguna contradice algo
que él ya decidió. La 13, el recibo de CFE, es de un estudio sin código: queda para el dueño.

| # | Decisión | Recomendación | Cómo quedó (2026-10-31) |
|---|---|---|---|
| 1 | Cuáles entran y en qué orden | CURP y cita de verificación primero. Después el IMSS (con el correo del cliente) y la no afiliación del ISSSTE. El recibo de CFE, en el celular del cliente (decisión 13). Acta, SAT, INFONAVIT y antecedentes, no: se imprime lo que el cliente traiga | Decidido, por revisar. Hoy solo la CURP (lo pidió el dueño); la verificación sigue, como una entrada más |
| 2 | Cuándo | Después de alcanzar a eleventa, porque eleventa no tiene trámites. Si el piloto lo permite, la CURP lista antes del pico de febrero de 2027 | Decidido, por revisar: la CURP ya está (el dueño la pidió hoy como función extra); lo demás, después de alcanzar a eleventa |
| 3 | (a) o (b) | (a): el cajero escribe en la página oficial; para el pico, la cola con copiar y pegar. Nada de llenar por script | Decidido, por revisar: (a). La cola del pico, todavía no. **2026-12-08, el dueño: opción 2.** La CURP se escanea o se teclea en la caja; el POS la revisa y la copia; el cajero da Ctrl+V y Enter en la página oficial ([La CURP, escaneada o tecleada en la caja](#la-curp-escaneada-o-tecleada-en-la-caja)). El POS nunca llena la página: la opción 3 (llenarla por script) quedó cerrada |
| 4 | Qué incluye el precio | La CURP a $10 con la primera copia; las copias extra, al precio de la impresión. «Solo compartir», también $10: el servicio es el mismo | Decidido, por revisar, así: la primera copia va como «T-0042 · CURP» (incluida) y las de más, en F2. Revisión de servicios/curp: en F2 solo en la impresora que mide el agente; en otra de la caja, la caja dice que se cobren a mano. Segunda revisión: lo anotado se recuerda un día, también en la base de la caja; lo que salga después, en F2 (sin miniatura). |
| 5 | Los productos en eleventa | CURP y RECIBO ya existen; para lo nuevo, un producto por trámite (se ve mejor en los reportes que un «TRÁMITE» general) | Decidido, por revisar: la CURP se cobra con el producto de código «CURP». Con la terminación del puente, el producto de un trámite nuevo se crea en el POS y el POS lo da de alta en eleventa |
| 6 | El rápido CURP (Alt+2) | Que abra el trámite, con un «Solo cobrar» para cuando el cliente trae su propio archivo (vende las 10 impresiones, como hoy) | Decidido, por revisar, así. Con la cantidad antes («2» y Alt+2) cobra directo, como antes |
| 7 | Compartir | WhatsApp a mano y USB. El correo, después y solo si se pide. El QR por Wi-Fi, no | Decidido, por revisar: «Copiar para WhatsApp» y «Guardar en USB» (revisión de servicios/curp: directo a la memoria, sin ventana de «Guardar como»; sin memoria, no se entrega). Segunda revisión: dice en qué memoria (su nombre y su letra). |
| 8 | Cuándo se cobra en el pico | Al entregar, como hoy: sin documento no hay cobro | Decidido, por revisar: al entregar (imprimir o compartir), también fuera del pico |
| 9 | El aviso de privacidad | Hacerlo ya, para los trámites y los pedidos: el responsable (el dueño o su empresa) y su domicilio, para qué se usan los datos, y un letrero en el mostrador | Decidido, por revisar: falta que el dueño lo escriba y lo ponga (no es código) |
| 10 | El cliente sin correo | IMSS: no se hace con el de la tienda; el cliente va a su clínica, usa la app IMSS Digital o abre su correo. Verificación: el de la tienda solo si se borra el mensaje al imprimir | Decidido, por revisar (para cuando entren el IMSS y la verificación) |
| 11 | Contraseñas de clientes | Una regla: la tienda nunca las teclea ni las guarda, ni agrega servicios de clientes a una cuenta suya | Decidido, por revisar: el panel no guarda contraseñas ni autollenado |
| 12 | Ligar la impresión por su nombre (T- y P-) y no guardar su miniatura | Pedirlo cuando se lance el agente del módulo de impresión, junto con revisar las miniaturas de documentos personales que hoy guarda Control Print | Decidido, por revisar: lo de los trámites («T-») se hizo hoy, chico, en el módulo (el pedido de hoy lo necesitaba). Revisión de servicios/curp: no por el nombre, que un cliente puede repetir, sino por lo que anotó la caja al mandarlo; su agente lo manda marcado. Lo de los pedidos («P-») y las miniaturas de Control Print, con el agente del módulo. Segunda revisión: lo anotado se guarda un día en la base de la caja, y lo que se llame exactamente como un trabajo de un trámite nunca guarda su miniatura. |
| 13 | El recibo de CFE | En el celular del cliente, con su Google; nunca con una cuenta de la tienda. Sus decisiones (precio, cliente sin celular, letrero), en [recibo de CFE](recibo-cfe.md#decisiones-para-el-dueño) | Sin decidir: es un estudio sin código ([recibo de CFE](recibo-cfe.md)); sus decisiones quedan para el dueño |
