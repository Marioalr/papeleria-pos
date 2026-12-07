using System.Text;
using PapeleriaPos.Nucleo.Contratos;

namespace PapeleriaPos.Interfaz;

/// <param name="Id">Fijo: con él se guardan las respuestas aunque cambie el texto.</param>
/// <param name="Hacer">Qué hacer, paso a paso.</param>
/// <param name="Esperado">Qué debe pasar.</param>
public sealed record TareaPrueba(string Id, string Tema, string Hacer, string Esperado);

/// <summary>
/// La guía de la prueba con una persona real (docs/plan.md): tareas cortas de lo que ya funciona, con lo que debe pasar.
/// Quien prueba marca si salió bien y escribe lo que vio; al final se guardan sus respuestas en un archivo.
/// </summary>
/// <remarks>
/// Es la de la pantalla de venta del rediseño (docs/propuesta-interfaz.md), la única desde el 2026-10-14 (el dueño quitó la
/// de antes: «no volveremos a esa versión»); la primera prueba (2026-10-10) fue con la pantalla de antes, y al dueño le
/// pareció horrible. Primero va entrar con la ficha y vender, para probar lo importante antes de que quien prueba se canse;
/// luego la tarjeta, la transferencia y el crédito, que siguen (el solo efectivo es del piloto con eleventa, y la prueba va
/// sin eleventa), y lo de la entrega 6: cambiar de usuario y el corte, del turno y del día. Con el turno del dueño, los
/// reportes de ventas (entrega 9). Después, las páginas de atrás (entrega 8): Productos, Inventario por tareas y Clientes,
/// con lista y detalle, que ya no son ventanas encima de la venta; se hacen con otro turno del cajero, abierto al terminar
/// los reportes. Al final, la Configuración nueva (entrega 7). Los temas van seguidos: la guía los agrupa.
/// <para>
/// La v5 (2026-10-24), para el instalador de prueba al igualar a eleventa, agrega lo de eleventa que ya hace la caja: «Varios»
/// (Ins), la nota del ticket (F4 al cobrar), la coma del dinero y de las cantidades («12,50» se pide con punto), cancelar una
/// salida, los reportes de ventas con su Excel y las ventas por período, las promociones con fechas, los productos en Excel y
/// «Agregar inventario». Lo que necesita un producto en particular usa los de «Léeme.txt» (los códigos para vender de la
/// factura de ejemplo), que la base de prueba trae siempre iguales (PruebaApiTests lo revisa).
/// </para>
/// </remarks>
public static class GuiaPrueba
{
    /// <summary>
    /// Las respuestas se guardan con la versión de la guía, y las de otra versión no se cargan: el mismo Id puede ser otra
    /// tarea, y la guía nueva saldría ya contestada. La 1 fue la de la primera prueba (2026-10-10, la pantalla de antes); la
    /// 2, la de la pantalla nueva; la 3 (2026-10-14), la de la entrada con fichas y el corte nuevo, donde «entrar»,
    /// «otro-turno», «alta-rapida» y «corte» cambiaron de sentido. Se sube cuando las tareas cambian de sentido. Con las
    /// páginas de atrás (entrega 8) sigue la 3: sus tareas piden lo mismo en las pantallas nuevas, y «paginas» es nueva. Con
    /// la guía v4 (2026-10-17) también: lo nuevo (las ventas de otros días y el historial de cortes, lo que se señala con
    /// Ctrl+M y sus fotos, cambiar precios de varios, empezar y terminar la temporada, los reportes del inventario y «al
    /// cobrar») va en tareas con Id nuevo, y las de antes piden lo mismo con lo que se les agregó (el corte del día como el de
    /// eleventa; los departamentos y el mínimo en Productos). La 4 es la de la guía v5 (2026-10-24): «alta-rapida» ya no agrega
    /// el otro artículo común con Ins sino con Ctrl+P (Ins es «Varios», como en eleventa), y en «al-cobrar» el ticket que no
    /// salió ya se imprime sin motivo («Imprimir» en «Ventas del día»): una respuesta de la 3 diría que salió bien lo que ahora
    /// es otra cosa. Lo demás nuevo va en tareas con Id nuevo, y «acciones», «historial-cortes», «productos» y «recibir» piden lo
    /// mismo con lo que se les agregó o se les quitó (lo de este turno abajo de F7; el corte del turno del dueño, que pasa al
    /// final de los reportes; que el departamento que se desactiva no sea «Cuadernos», que usan las tareas del Excel, y la
    /// tarjeta «Agregar inventario»). La 5 (2026-11-20, docs/propuestas/corte-y-salir.md): el corte del día y el historial de cortes
    /// se pasaron a Reportes, que abre siempre en «Venta de hoy»: «corte-del-dia», «historial-cortes» y «reportes» piden otra cosa.
    /// La 6 (2026-12-05): el efectivo se cobra exacto, sin redondeo al peso; «cobrar» y «tarjeta-transferencia» piden lo contrario
    /// de lo que una respuesta de la 5 confirmaba.
    /// </summary>
    public const int Version = 6;

    /// <summary>
    /// Cómo empiezan los temas de las páginas de atrás (entrega 8): Productos, Inventario y Clientes, desde la venta o en
    /// «Productos e inventario, sin cortar». Ya no queda nada que abra sus ventanas de antes.
    /// </summary>
    public static readonly IReadOnlyList<string> Paginas = ["Productos", "Inventario", "Clientes"];

    /// <summary>Si el tema es de las páginas de atrás.</summary>
    public static bool EsDeLasPaginas(string tema) => Paginas.Any(p => tema.StartsWith(p, StringComparison.Ordinal));

    /// <summary>El tema de lo último de la guía: la Configuración nueva (entrega 7).</summary>
    public const string ConfiguracionNueva = "Configuración";

    public static readonly IReadOnlyList<TareaPrueba> Tareas =
    [
        new("entrar", "Empezar",
            "En «¿Quién atiende?» toca la ficha «Cajero de prueba» (o oprime la C). Teclea primero un PIN equivocado, 0000; espera a que diga "
            + "que no es y teclea el bueno, 1111, con el teclado de la pantalla o con el de la PC. Abre el turno con un fondo de $500 y Enter.",
            "A la izquierda están la caja, la hora y cómo está todo: «Servicio en esta PC», la impresora de tickets (o «Ticket en pantalla») y "
            + "«Sin turno abierto». A la derecha, una ficha por usuario con su letra y lo que puede hacer: ya no se escribe el usuario. Con "
            + "0000 dice «PIN incorrecto. Te quedan 4 intentos.» bajo los puntos y los borra; un Enter después no quita el mensaje. Con la "
            + "cuarta cifra buena entra solo, sin Enter: «Abrir turno de Cajero de prueba», sin ningún error en rojo aunque hayas oprimido "
            + "Enter. Con el turno abierto se abre la pantalla de venta: arriba a la derecha estás tú («Cajero de prueba») con la hora del "
            + "turno, y el cursor está en el cuadro de captura."),

        // ── Vender ──
        new("escanear", "Vender",
            "Escribe en el cuadro de captura uno de los códigos para vender de «Léeme.txt» y Enter, como si lo escanearas. Escribe otra vez el "
            + "mismo. Luego escribe 3* antes de otro de esos códigos (3*7501…) y Enter.",
            "El producto entra al ticket y queda marcado; el mismo código otra vez suma uno en su renglón. Con 3* entran tres de una vez. El "
            + "total grande de la derecha cambia cada vez y el cursor se queda en el cuadro."),
        new("buscar", "Vender",
            "Escribe en el cuadro de captura, sin oprimir F10, dos pedazos de palabra: «cua pro», y luego al revés: «pro cua». Baja con ↓ hasta "
            + "uno y oprime Enter. Después oprime F10 y escribe «pl gel».",
            "La lista sale debajo del cuadro mientras escribes, sin abrir otra ventana, con lo escrito resaltado, el precio y la existencia; el "
            + "orden de los pedazos no importa. ↑ ↓ eligen, Enter agrega y Esc cierra la lista. F10 solo pone el cursor en el cuadro."),
        new("familias", "Vender",
            "Escribe «pluma gel». En el renglón de la familia oprime → (flecha derecha), baja a uno y oprime Enter. Escribe otra vez «pluma gel» "
            + "y oprime Tab.",
            "Lo que solo cambia en el color, el tamaño o la marca va en un solo renglón, con una ficha por cada uno (el color con su punto). → "
            + "despliega cada uno con su precio y existencia; ← o Esc lo cierran. Enter en el renglón agrega lo que escribiste (con «pluma gel "
            + "azul», la azul) y, si no dijiste cuál, lo que elegiste antes o el más vendido: abajo dice cuál. Tab despliega por "
            + "otra cosa (por ejemplo, la marca) y la próxima vez con ese texto se despliega igual."),
        new("variantes-compactas", "Vender",
            "Prende Configuración › Venta y cobro › «Modo compacto de las variantes». Escribe «pluma gel» y oprime → (flecha derecha); "
            + "muévete con ← →, escribe 3* y oprime Ctrl+Enter, muévete a otra y oprime Ctrl+Enter; luego Enter. Escribe otra vez «pluma gel», "
            + "oprime Mayús+↓, muévete con ↑ ↓ y oprime Mayús+↑. Al terminar, apágalo otra vez.",
            "→ ya no despliega: el cursor entra a las fichitas del mismo renglón, en la que agrega Enter, y ← → pasan de una a otra (se ven "
            + "todas, aunque sean más de 8). A la derecha salen el precio y la existencia de la elegida, y abajo su nombre completo; la que no "
            + "tiene existencia va con borde punteado rojo. Escribir o borrar la cantidad no mueve la elegida. Ctrl+Enter aparta con su "
            + "cantidad y Enter agrega los apartados. ↑ ↓ y Esc salen de las fichitas. Mayús+↓ despliega la lista completa, un renglón por "
            + "variante con su código, precio y existencia, con el cursor en la elegida; ↑ ↓ la recorren y Mayús+↑ regresa a las fichitas, "
            + "en la que quedó el cursor. Apagado, todo como siempre."),
        new("afinar", "Vender",
            "Escribe «folder» y toca una de las fichas de «Afinar» (por ejemplo «oficio»). Después escribe con un error de dedo: «sobre manial» "
            + "y luego «cuadreno».",
            "Con un texto general salen fichas con las palabras que separan los resultados, cada una con cuántos tiene; al tocar una se agrega "
            + "a lo escrito y la lista se achica. Con el error de dedo, la lista dice «Parecidos a …: nada coincide exacto, ¿será un error de "
            + "dedo?» y trae los sobres manila y los cuadernos."),
        new("rapidos", "Vender",
            "Escribe 20 en el cuadro y oprime Alt+1 (o toca «Copia B/N» en la fila de los rápidos). Luego oprime Alt+2 (CURP) y, en su panel, "
            + "«Solo cobrar».",
            "Entran 20 copias a $2.00 ($40.00) sin buscar nada. Alt+2 abre el trámite de la CURP; «Solo cobrar» (el cliente trae su archivo) "
            + "agrega $10.00 (vende 10 impresiones) y lo cierra."),
        new("cantidades", "Vender",
            "Escribe «3*cua pro» y Enter. Con el cuadro vacío, elige un renglón del ticket con ↑ ↓, escribe 5* y Enter. Cambia su cantidad con "
            + "los botones − y + del renglón (o con las teclas − y +, con el cuadro vacío) y quita otro renglón con Supr.",
            "Lo de antes del asterisco es la cantidad: entran tres del primero de la lista, y 5* solo deja ese renglón en cinco. − y + cambian "
            + "de uno en uno y el total cambia cada vez; Supr quita el renglón sin dejar rastro en el ticket."),
        new("mayoreo", "Vender",
            "Agrega un folder (tienen mayoreo desde 100), escribe 100 y oprime F11. Luego oprime F11 sin escribir nada.",
            "Al llegar a la cantidad el precio baja solo: el renglón dice «Mayoreo desde … · ahorra $…» y bajo el total sale «Ahorro por "
            + "mayoreo». F11 sin nada muestra sus escalas en el panel de la derecha, sin tapar el ticket. El ticket lo dice en «Usted ahorró»."),

        // ── El cobro en el panel del total ──
        new("cobrar", "Cobrar",
            "Agrega un producto y unas hojas blancas sueltas, para que el total lleve centavos. Oprime F12 y luego Esc. Oprime F12 otra vez, "
            + "escribe lo que te dio el cliente (por ejemplo 200) y Enter. En la siguiente venta oprime F12 y Enter, sin escribir nada.",
            "F12 apaga lo demás y deja el cursor en «Pagó con» con el total en gris, exacto, con sus centavos (sin redondear al peso); Esc "
            + "regresa al cuadro sin cobrar. Al escribir, el cambio sale al momento, con centavos; Enter cobra y el panel deja el cambio en "
            + "grande hasta que agregas lo del siguiente cliente. Sin impresora, el panel dice «Ticket A-… · verlo en pantalla»: el ticket no "
            + "se abre solo, y ese enlace lo muestra con el Total, sin renglón de redondeo. F12 y Enter cobra exacto. La prueba no tiene "
            + "impresora de tickets: «Reintentar» y «No imprimirlo» solo se ven con una impresora que falle."),
        // F1 y F2 en el cobro (2026-11-22): F1 vende con ticket, F2 sin él. Id nuevo: la de Alt+S (2026-11-21) cambió de sentido.
        new("cobro-con-y-sin-ticket", "Cobrar",
            "Sin tocar el ratón: agrega un producto y oprime F12. Oprime Alt+T, luego Alt+T otra vez; Alt+R y Alt+R; Alt+C (sin cliente). "
            + "Escribe 200 y oprime F1. Como cajero, en otra venta: F12 y F2. Luego como dueño (D y 3333), en otra venta: F12, 100 y F2. Abre "
            + "«Ventas del día» (/ventas), Enter en ese ticket y Alt+I.",
            "Junto a «Pagó con» cada forma dice su tecla: «Tarjeta Alt+T», «Transf. Alt+R», «Nota F4»; el botón verde dice «Cobrar … F1» y, "
            + "solo para quien tiene «Cobrar sin imprimir el ticket» (el dueño), debajo sale «Sin ticket F2». Alt+T agrega la tarjeta con lo "
            + "que falta y el cursor en su monto; otra vez, la quita. Alt+C sin cliente dice que primero se elige (Ctrl+L). F1 vende e imprime "
            + "(sin preguntar más); F1 y F2 no abren la venta ni las impresiones. Al cajero, F2 le dice que no tiene el permiso y no cobra. Al "
            + "dueño, F2 vende al momento y el panel dice «Ticket … sin imprimir»; en «Ventas del día» (Enter y Alt+I) se imprime sin pedir motivo. Enter y "
            + "F12 siguen cobrando con ticket."),
        new("cambio-grande", "Cobrar",
            "Cobra algo de menos de $100 como si te pagaran con un billete de $1,000: oprime F12, escribe 1000 y Enter.",
            "Antes del Enter, el panel ya dice el cambio en grande, y el botón, «Cobrar · cambio $…». Un solo Enter cobra, sin preguntar otra "
            + "vez (F12 ya es la confirmación), y el cambio se queda en grande para darlo."),
        new("nota", "Cobrar",
            "Agrega un producto, oprime F12 y luego F4 (o toca «Nota» junto a «Pagó con»). Escribe «Entregar a Juan» y Enter, y con otro Enter "
            + "cobra. Abre /ventas. Ciérralo con Esc, oprime F4 y regresa con F1.",
            "F4 abre ahí mismo «Nota en el ticket», con cuántas letras van («0 de 80»). Enter la deja: dice «Nota: Entregar a Juan» con «Cambiar "
            + "F4», y el cursor regresa a «Pagó con». La nota sale en el ticket, arriba del pie, y en «Ventas del día». Fuera del cobro, F4 sigue "
            + "siendo Inventario."),
        new("coma-en-el-dinero", "Cobrar",
            "Agrega un producto, oprime F12, escribe 12,50 en «Pagó con» y Enter; luego F12. Bórralo, escribe 1,000 y Enter. En la siguiente venta "
            + "agrega un producto y luego escribe 2,5* y otro de los códigos para vender de «Léeme.txt», y Enter; oprime F12. Escribe 1,000* y "
            + "ese código y Enter, quita ese renglón con Supr y cobra.",
            "Con 12,50, bajo «Pagó con» dice «Los centavos van con punto: 12.50 (la coma solo separa los miles: 1,250.00)» y no cobra, ni con "
            + "Enter ni con F12. 1,000 son mil pesos: cobra y da su cambio. 2,5* no agrega nada y dice «Los decimales van con punto: 2.5 (la coma "
            + "solo separa los miles: 1,000).»; lo escrito se queda en el cuadro, seleccionado, y F12 no cobra: «Corrige o borra lo del cuadro "
            + "antes de cobrar: «…» no se agregó.». Lo que escribes después lo reemplaza: 1,000* agrega mil."),

        // ── Lo demás de la venta ──
        new("acciones", "Más en la venta",
            "Escribe / en el cuadro y recorre la lista. Escribe «/sal» y Enter: haz una salida de efectivo de $100 con su motivo. Después oprime "
            + "F7 y haz una entrada.",
            "«/» muestra todo lo que puedes hacer, con su tecla; lo que pide autorización lleva candado y dice quién la da (por ejemplo «Lo "
            + "autoriza Dueño de prueba»), y lo que no puedes no sale. «/sal» deja solo las que dicen «sal» y Enter la abre. La salida y la "
            + "entrada se capturan en el panel de la derecha, piden motivo y salen en el corte. Abajo, «En este turno» trae las de este turno, y "
            + "el cajero no las cancela: «Cancelar una entrada o salida no lo tienes permitido: que entre quien puede (Ctrl+U), o haz la "
            + "contraria (F7 o F8).»"),
        new("verificador", "Más en la venta",
            "Oprime F9 y escribe (o escanea) un código. Oprime F9 otra vez. Vuelve a abrirlo y ciérralo con Esc.",
            "El verificador sale en el panel de la derecha: muestra el producto, su precio y su existencia sin agregarlo a la venta. F9 o Esc "
            + "regresan a vender, con el cursor en el cuadro."),
        new("alta-rapida", "Más en la venta",
            "Escribe un código que no existe (por ejemplo 7500000000017) y Enter, toca «Venderlo como artículo común» y agrégalo con su "
            + "descripción y su precio. Escribe otra vez el mismo código y Enter, y ahora dalo de alta con «Darlo de alta aquí» (nombre, "
            + "precio y departamento). Luego oprime Ctrl+P y agrega otro artículo común.",
            "Bajo el cuadro, en rojo: «No existe «7500000000017». Revisa el código o elige:», con «Darlo de alta aquí» y «Venderlo como "
            + "artículo común». El artículo común (también con Ctrl+P) y el alta se llenan en el panel de la derecha y entran a la venta; al "
            + "agregarlos, el aviso rojo se quita. El encargado verá el producto nuevo en Productos (F3), en «Por completar»."),
        new("varios", "Más en la venta",
            "Oprime Ins (o toca «Ins Varios» abajo), escribe 3 y Enter, y luego uno de los códigos para vender de «Léeme.txt» y Enter (o "
            + "escanéalo). Vuelve a oprimir Ins y, sin escribir la cantidad, escribe otro de esos códigos y Enter; luego, sin escribir nada, "
            + "Enter. Por último, Ins y Esc.",
            "Ins abre a la derecha «Varios: cantidad y código»: primero pide cuántos y luego el código, en el mismo cuadro de captura; con el "
            + "código entran las 3 piezas y se cierra. Si el código llega primero, se queda («Ya está el código: ahora la cantidad y Enter.») y "
            + "Enter sin nada agrega una. Esc lo cierra sin agregar nada. El artículo común sigue en Ctrl+P."),
        new("impresiones", "Más en la venta",
            "Oprime F2 (impresiones por cobrar): agrega una a la venta y cóbrala; marca otra como «no vendida» con su motivo.",
            "Las impresiones salen en el panel de la derecha. La cobrada entra en la línea «Impresiones» del ticket; la no vendida ya no "
            + "aparece por cobrar."),
        new("mostrador", "Lo que se señala",
            "Oprime Ctrl+M (o toca «Ctrl+M Mostrador» en la barra de abajo) y toca una pieza de «Todos Santos». Oprime Ctrl+M otra vez, pasa al "
            + "«Mostrador» con Tab (o tocándolo arriba del panel) y toca una pieza de la repisa de arriba. Luego escribe 3 en el cuadro, oprime "
            + "Ctrl+M y toca otra.",
            "El panel sale a la derecha, sin tapar el ticket: primero la temporada que corre («Todos Santos», con su mesa de la entrada) y luego "
            + "el «Mostrador», con la repisa de arriba y la de abajo; cada producto en su lugar, con su foto o, si no tiene, sus iniciales, su "
            + "nombre y su precio. Al tocar uno entra al ticket, el panel se cierra y queda el total, listo para F12. Con 3 antes entran tres. "
            + "No espera nada: sale de la copia de la caja."),
        new("mostrador-teclado", "Lo que se señala",
            "Con el cuadro vacío oprime Ctrl+M, muévete con las flechas y con Tab, y oprime Enter. Después escribe 2, oprime Ctrl+M, elige otra "
            + "pieza con las flechas y Enter. Por último abre Ctrl+M y escanea (o escribe y Enter) uno de los códigos para vender de "
            + "«Léeme.txt».",
            "El cursor no sale del cuadro: las flechas mueven la pieza marcada y Tab pasa al siguiente exhibidor o temporada (Shift+Tab, al "
            + "anterior). Enter agrega la marcada; con 2 antes, dos. Lo escaneado con el panel abierto entra al ticket como siempre y el panel "
            + "se cierra: un código nunca se toma como la cantidad, aunque sea corto (la cantidad es un número de hasta cuatro cifras; «45*» "
            + "siempre es cantidad)."),
        new("mostrador-verificador", "Lo que se señala",
            "Oprime F9 y luego Ctrl+M (o toca «Mostrador y temporada» en el verificador). Toca una pieza y después «Agregarlo al ticket».",
            "El cuadro de captura se pone en ámbar y el panel dice «Verificador: tocar uno solo muestra su precio.». Al tocar no entra nada al "
            + "ticket: el verificador enseña su foto (o sus iniciales) en grande, su nombre, su precio y su existencia. «Agregarlo al ticket» lo "
            + "agrega y regresa a vender."),
        new("temporada", "Lo que se señala",
            "Mira arriba de la venta, a la derecha del estado de la caja, y toca el chip «Todos Santos». Cierra el panel con Esc, ve a Clientes "
            + "y regresa a la venta con F1.",
            "Mientras corre una temporada (Todos Santos va del 16 de septiembre al 5 de noviembre) está su chip, con su nombre y Ctrl+M; al "
            + "tocarlo se abre el mostrador en ella. En Productos, Inventario y Clientes no sale. Al terminar sus fechas se quita solo."),

        // ── Los tickets en espera ──
        new("en-espera", "Tickets en espera",
            "Empieza una venta y oprime F6. Atiende otra y cóbrala. Deja en espera cuatro más, cada una con algo. Retoma una tocando su ficha, "
            + "otra con F5 y otra desde «Más».",
            "Cada ticket en espera queda como una ficha con su hora y su total, junto a «Poner en espera»; desde el cuarto van en «Más (…)». "
            + "Con F6 el cursor va a su ficha para el nombre: Enter sin escribir nada lo deja con su hora. F5 abre el menú con todos, con el "
            + "que lleva más tiempo esperando ya elegido: Enter lo retoma. Si el ticket que atiendes tiene algo, pasa a la espera: nunca se pierde nada y "
            + "ninguno pierde sus productos."),
        new("espera-con-nombre", "Tickets en espera",
            "Empieza una venta y oprime F6: escribe «Señora del uniforme» y Enter. Deja otro en espera con F6 y Esc. Pasa el mouse por la "
            + "ficha del primero. Oprime F5, baja con ↓ y retoma con Enter; luego F5 y Esc.",
            "Con F6 el cursor va a la ficha del ticket que se apartó; solo caben 15 letras («Señora del unif»). La ficha enseña lo que cabe y, "
            + "con el mouse encima, el nombre se desliza. El de Esc queda sin nombre, con su hora. F5 abre un menú con los dos: el nombre "
            + "completo, la hora, cuántos productos distintos y el total; ↓ elige, Enter lo retoma y Esc lo cierra sin cambiar nada. "
            + "Con uno solo en espera, F5 lo retoma directo."),
        new("espera-del-celular", "Tickets en espera",
            "Con la app del celular dada de alta en esta sucursal, arma un ticket de 4 artículos y mándalo a esta caja con la venta abierta. "
            + "Luego ve a Clientes y manda otro. Ahí mismo oprime F5.",
            "Al llegar, su ficha (con el ícono del celular y su nombre) brilla unos segundos y abajo a la izquierda sale «Llegó un ticket de "
            + "Celular de … · 4 art. · $… · F5 para elegirlo», sin detener lo que haces. En Clientes el aviso sale igual; F5 regresa a la "
            + "venta, la ficha nueva brilla y se abre el menú para elegirlo. El ticket que atendías no cambia."),
        new("espera-al-cerrar", "Tickets en espera",
            "Deja un ticket en espera y cierra la caja con la X de la ventana. Ábrela otra vez desde el escritorio y entra con tu ficha (C) y tu "
            + "PIN, 1111.",
            "Vuelves a la venta con tu mismo turno; dice «Volvió el ticket que estaba en espera» (si eran varios, «Volvieron los … tickets "
            + "que estaban en espera») y sus fichas están ahí, con sus productos y su nombre si se lo pusiste."),

        // ── Devolver y autorizar ──
        new("devolver", "Devolver y autorizar",
            "Escribe en el cuadro, con un guion adelante, el folio de un ticket que ya cobraste (sale en el panel al cobrar y abajo, en "
            + "«Último: 000…»: por ejemplo -000012) y Enter. Devuelve solo un producto: escribe 1 en «Devolver», el motivo y oprime «Devolver lo marcado».",
            "Ya no hay botón «Devoluciones»: el folio abre ese ticket en el panel de la derecha (sin el guion, solo el número, sería un código). "
            + "Se devuelve el importe de ese producto y vuelve al inventario."),
        new("descuento", "Devolver y autorizar",
            "Elige un renglón (con ↑ ↓ o tocándolo): debajo salen sus acciones. Haz un descuento de 5 % con «Precio y descuento» (o Ctrl+D): con ↑ "
            + "pasa a «Porcentaje», escribe 5 y Enter, sin motivo. Luego, a otro renglón, uno de 20 % con su motivo: cuando pida la "
            + "autorización, toca la ficha de «Dueño de prueba» y escribe su PIN (3333).",
            "La fila dice «Precio y descuento hasta 10 %». La ventana abre en «Precio final»; el motivo dice «(opcional hasta 10 %)» y el de 5 % "
            + "entra solo, sin motivo: el renglón dice «Descuento −$… (5 %)». Sin motivo, el de 20 % no sigue: pide el motivo. Con él, pide la autorización en el mismo panel: salen las fichas de "
            + "quienes pueden darla (Encargado de prueba y Dueño de prueba) y solo se escribe el PIN del que se toca. Vale una vez."),
        new("descuento-teclado", "Devolver y autorizar",
            "Sin tocar el ratón: agrega un producto, Ctrl+D, escribe en cuánto debe quedar (un peso menos que el total) y Enter. Abre Ctrl+D otra "
            + "vez y oprime ↓ dos veces y ↑ una; luego Tab hasta los modos y ← →. Esc.",
            "Los modos van «Precio final ($)», «Monto ($)» y «Porcentaje (%)», con «Precio final» elegido al abrir y «↑ ↓ cambian el modo» a la "
            + "vista. El precio final queda y el panel dice «Descuentos −$1.00 (…%)», con el porcentaje sobre el total. ↓ y ↑ cambian el modo sin salir de «Que quede en» / «Cuánto»; "
            + "con el cursor en los modos, ← → también."),
        // «Cambiar precio» y «Descuento» en una sola ventana (2026-11-22): un precio final más alto sube el precio.
        new("subir-precio", "Devolver y autorizar",
            "Como cajero, sin el ratón: agrega un producto, oprime Ctrl+E, escribe en «Que quede en» diez pesos más que su precio y Enter; "
            + "autoriza. Luego agrega otro producto, oprime Ctrl+D y, con la ventana abierta, toca «Quitar» debajo de ese renglón.",
            "Ctrl+E abre la misma ventana que Ctrl+D («Precio y descuento»). Más que lo que se cobra no es descuento: sin pedir motivo, pide la "
            + "autorización de «Cambiar precio» (solo el dueño, su PIN 3333). Con ella, el renglón dice «Precio cambiado», con el de antes "
            + "tachado. Al quitar el renglón con la ventana abierta, la ventana se cierra sola y dice «… ya no está en el ticket»."),
        new("cancelar", "Devolver y autorizar",
            "Escribe / y elige «Devolver o cancelar un ticket». Escribe el folio de otro ticket cobrado, escribe el motivo y oprime «Cancelar "
            + "todo el ticket». Autoriza tocando la ficha de «Encargado de prueba» (2222).",
            "La cancelación pide la autorización en el panel, con las fichas de quienes pueden darla. El ticket queda cancelado y la "
            + "cancelación aparece en «Avisos al dueño» (arriba, en la franja de prueba)."),
        // «Ventas del día» como la devolución (dueño, 2026-11-22): la lista de tickets, el día, la caja y el detalle, solo con el teclado.
        // Id nuevo (antes «ventas-del-dia»): el cajero ya no ve los de los demás, y una respuesta de antes diría otra cosa.
        new("tickets-del-dia", "Devolver y autorizar",
            "Sin tocar el ratón, como cajero: escribe /ventas y Enter. Oprime ↓ y Enter; Esc; ← y Alt+H; Alt+C dos veces. Escribe el folio del "
            + "ticket que cancelaste y Enter, y otra vez Enter. Luego entra como dueño (D y 3333) y repite: Alt+U, Enter en un ticket, Alt+I "
            + "(escribe un motivo y Enter); vuelve a abrir /ventas, Enter en otro ticket y Alt+D.",
            "Abre en hoy, de todas las cajas: los tickets en tarjetas, el más nuevo primero y elegido, cada uno con folio, total, hora, quién "
            + "cobró, caja, artículos, cómo se pagó y su estado («Cancelada», «Devuelta en parte», «Ticket sin imprimir»); abajo del folio, "
            + "las teclas. ↓ elige el de abajo y Enter lo abre: lo que lleva, el total, cómo se pagó (el cambio), la nota, lo devuelto y los "
            + "botones con su tecla; Esc regresa a la lista y otro Esc cierra. ← es ayer, Alt+H hoy y Alt+C cambia la caja. El cajero dice "
            + "«Solo tus tickets»: no ve los de los demás (tampoco por folio, y le dice que los devuelva desde la venta). El dueño ve los de "
            + "todos y Alt+U cambia el cajero; Alt+I reimprime con motivo y Alt+D abre la devolución con el folio ya escrito."),
        new("folio-sin-letra", "Devolver y autorizar",
            "Cobra un ticket y mira su folio en el panel y en el ticket impreso. Escribe /ventas y Enter; busca ese folio (si es 13, escribe "
            + "13; también con ceros, 000013) y Enter.",
            "El folio sale sin letra, sin guion y sin ceros a la izquierda («Folio 13»): en esta caja, la principal, lo de en línea nunca lleva "
            + "letra. «Ventas del día» lo encuentra igual con los ceros o sin ellos. Los tickets de antes que llevaban letra (A-5) se siguen "
            + "encontrando con ella."),
        new("cliente-venta", "Cliente del ticket",
            "Toca la flecha «Público en general» arriba del total (o Ctrl+L) y busca a la «Escuela Primaria Benito Juárez» por su teléfono "
            + "(escribe 1234). Agrega productos y cóbrala. En otra venta elige a «Papelería La Esquina» y agrega un solo folder.",
            "El panel del cliente entra por la derecha y la flecha lleva su nombre. La escuela lleva su 10 % en todo el ticket sin pedir "
            + "autorización. La papelería paga el folder a precio de mayoreo aunque sea uno: el renglón dice «Mayoreo de cliente». Si un "
            + "descuento deja algo debajo del costo, la autorización se pide al cobrar, en el panel, y luego sigue el cobro."),

        // ── Tarjeta, transferencia y crédito: siguen (el solo efectivo es del piloto con eleventa) ──
        new("tarjeta-transferencia", "Tarjeta, transferencia y crédito",
            "Cobra con tarjeta: F12 y toca «Tarjeta» junto a «Pagó con»; su monto ya trae el total. La referencia va en «Referencia» "
            + "(opcional); Enter cobra. En otra, deja la tarjeta en la mitad y paga el resto en «Pagó con». En otra, usa «Transf.».",
            "Cada forma agrega su renglón con lo que falta, en el mismo panel. La tarjeta va exacta, como el efectivo. En la mixta el "
            + "efectivo cubre el resto, el cambio es solo del efectivo y el ticket muestra las dos formas. La transferencia dice «queda por "
            + "verificar»."),
        new("credito-fiar", "Tarjeta, transferencia y crédito",
            "Con Ctrl+L elige al «Arq. Ramírez». Agrega productos por unos $200, oprime F12, toca «Crédito» junto a «Pagó con» y Enter.",
            "Al elegirlo, arriba del total dice que debe $350 y que está vencido, con «Abonar» (no impide fiarle). «Crédito» agrega su renglón "
            + "con todo el total y dice lo que debe y lo que le queda. Se cobra sin efectivo y el ticket trae «SU CUENTA»: lo fiado, cuánto debe "
            + "ahora y hasta cuándo paga."),
        new("credito-limite", "Tarjeta, transferencia y crédito",
            "Al mismo cliente fíale otra venta de unos $600 (su límite es $1,000). En otra, baja el monto del crédito y paga el resto en «Pagó "
            + "con».",
            "El panel avisa, con candado, que pasa su límite y quién lo autoriza; al cobrar pide la autorización ahí mismo, con la ficha del "
            + "encargado o del dueño. La autorización aparece en «Avisos al dueño». Con una parte en efectivo, el cambio es solo de lo que dio."),
        new("credito-abono", "Tarjeta, transferencia y crédito",
            "Oprime Ctrl+B, busca al «Arq. Ramírez» y abónale $300 en efectivo pagando con $500. Vuelve a oprimir Ctrl+B y en «Abonos de hoy» "
            + "escribe un motivo y reimprime el comprobante.",
            "El abono se hace en el panel de la derecha. Sale el comprobante con lo que debía, lo que abonó, el cambio ($200) y lo que queda; "
            + "la reimpresión sale igual."),
        new("credito-devolucion", "Tarjeta, transferencia y crédito",
            "Escribe en el cuadro el folio de una de las ventas fiadas y devuelve un producto.",
            "Dice que ese ticket se fió. No sale efectivo: el comprobante dice cuánto se descuenta de su cuenta y cuánto debe ahora."),
        new("credito-sin-conexion", "Tarjeta, transferencia y crédito",
            "En la caja de Windows, oprime «Simular sin conexión» en la franja de prueba. Con Ctrl+L elige a la «Escuela Primaria Benito "
            + "Juárez» y fíale unos $300 con «Crédito»; luego, otra venta de unos $2,500. Con Ctrl+B abónale $100. Oprime «Volver a conectar».",
            "Arriba, el estado dice «Sin la principal» y una franja avisa que se vende con la copia de esta caja. Se fía y se abona con el saldo "
            + "que conoce la caja: el ticket y el comprobante dicen «(saldo por confirmar)». La segunda venta (aun con su 10 %) pasa su límite "
            + "de $2,000 y pide la autorización con la ficha del encargado. Unos segundos después de volver, el aviso se quita y en «Clientes» "
            + "su cuenta tiene las dos ventas y el abono una sola vez, marcados «(sin conexión)»."),

        // ── Cambiar de usuario y el corte (entrega 6) ──
        new("otro-turno", "Cambiar de usuario",
            "Deja algo en el ticket que atiendes, sin cobrarlo ni ponerlo en espera. Oprime Ctrl+U (o «Salir de Cajero de prueba» arriba a la "
            + "derecha → «Cambiar de usuario»), oprime la E y teclea 2222 (Encargado de prueba). Elige «Productos e inventario, sin cortar» y "
            + "mira Productos (F3), Inventario (F4) y Clientes. Sal con «Salir de Encargado de prueba» arriba a la derecha (o Ctrl+S) y entra otra "
            + "vez como cajero (C y 1111).",
            "Ctrl+U regresa a «¿Quién atiende?»: la ficha del cajero dice «· turno abierto» y a la izquierda, «Turno abierto: Cajero de "
            + "prueba desde las …». Como el turno es del cajero, sale «Caja 1 tiene abierto el turno de Cajero de prueba» y «Cada cajero "
            + "responde por su efectivo: antes de que venda Encargado de prueba, se hace el corte del turno de Cajero de prueba.», con "
            + "«Hacer el corte de Cajero de prueba», «Productos e inventario, sin cortar», «Reportes, sin abrir turno» y «Volver» (Ctrl+U también regresa a las fichas). "
            + "Sin cortar, arriba va la misma barra que en la venta: la caja, Productos (F3), Inventario (F4), Clientes y tu nombre con «sin "
            + "vender»; abajo, las mismas páginas que desde la venta (Inventario con sus tarjetas, Productos y Clientes con su lista y su "
            + "detalle) y su barra de teclas, sin «Volver a la venta». F3 y F4 cambian de página. Al volver como cajero sigues en la venta, "
            + "con tu turno; dice «Volvieron los … tickets que estaban en espera» y lo que tenías en el ticket está en una de sus fichas, con "
            + "sus productos: cambiar de usuario no lo pierde."),
        new("entrar-sin-conexion", "Cambiar de usuario",
            "En la caja de Windows, oprime «Simular sin conexión» en la franja de prueba. Oprime Ctrl+U y, sin tocar la pantalla, oprime la "
            + "C, teclea 0000, espera a que diga cuántos intentos quedan, teclea 1111 y oprime Enter de más. Al terminar, «Volver a conectar».",
            "A la izquierda dice «Sin la caja principal: vende con su copia», con el punto ámbar. Las fichas y sus letras son las mismas, y la "
            + "letra y el PIN funcionan aunque acabes de oprimir el botón de la franja. Con 0000 dice cuántos intentos quedan; con 1111 entra "
            + "con la copia de esta caja y vuelves a tu venta, con tu turno. El Enter de más no oprime «Volver a conectar»."),
        new("minimizar", "Cambiar de usuario",
            "En la caja de Windows: oprime «–» arriba a la derecha (junto a «Salir de …») y regresa a la caja desde la barra de tareas. Oprime "
            + "Ctrl+Shift+M y regresa. Ve a Productos (F3) y oprime «–». Oprime Ctrl+U y, en «¿Quién atiende?», oprime «–» (o Ctrl+Shift+M).",
            "Cada vez la caja se va a la barra de tareas y regresa como estaba, con el ticket igual; «–» no abre «Salir». El botón está en la "
            + "venta, en las páginas, en «¿Quién atiende?» y al abrir el turno; en «Salir», «Minimizar la caja» va arriba. En el navegador no "
            + "hay «–»."),
        new("corte", "El corte",
            "Como cajero, oprime «Salir de Cajero de prueba» (arriba a la derecha, un solo botón con la hora del turno) o Ctrl+S y mira lo que dice. En «Efectivo contado», antes de escribir, escanea "
            + "cualquier producto con el lector (si hay). Luego escribe lo que cuentas (en la prueba no hay billetes: escribe, por ejemplo, 400) "
            + "y oprime Enter. Escribe un PIN equivocado (0000) y Enter; luego el tuyo (1111) y Enter. Después oprime Enter («Listo»).",
            "«Salir» abre con el cursor en «Efectivo contado»; arriba, «Turno de Cajero de prueba · Caja 1 · desde las …» y, a la derecha, "
            + "«Tu turno · corte X»: sus ventas, la tarjeta y las transferencias, sin el efectivo. Abajo, «Cambiar de usuario» («El turno sigue "
            + "abierto»), «Minimizar la caja» y «Cerrar la caja» (en Windows) y «Volver a la venta». Si hay tickets sin cobrar, dice que se "
            + "quedan en espera en esta caja para el siguiente turno. El cajero cierra su propio turno, sin llamar a nadie, y no ve cuánto "
            + "debería haber. El escaneo no se toma como dinero: el campo se queda como estaba y el turno no se cierra. Enter pide «Escribe tu "
            + "PIN para cerrar el turno»; con 0000 dice «PIN incorrecto. Te quedan 4 intentos.» y el turno sigue abierto. Con 1111 se cierra: "
            + "lo contado, lo esperado y el sobrante o faltante a nombre de Cajero de prueba, con el detalle (fondo, efectivo de ventas, "
            + "entradas, salidas…); si la diferencia pasa de $50 dice «se avisa por Telegram» y en «Avisos al dueño» llega «Diferencia en el "
            + "corte». Sale el corte impreso («CORTE DEL TURNO (Z)»; sin impresora, en el detalle). «Listo» (o Esc) lleva a «¿Quién atiende?»."),
        new("corte-del-dia", "El corte",
            "Entra con la ficha del dueño (D) y su PIN, 3333, y abre tu turno con $500. Toca la pestaña «Reportes»: abre en «Venta de hoy». "
            + "Oprime ← y luego →, y toca «Imprimir el corte del día». Baja hasta «Cerrar el día» y oprime «Hacer ese corte»: escribe un "
            + "total distinto del que dice «Debería haber», Enter, tu PIN y Enter; luego oprime «Cerrar el día» ahí mismo y «Abrir otro turno» "
            + "con $500.",
            "Con el turno del dueño, «Reportes» abre en «Venta de hoy · …». Arriba, junto a la venta neta, los tickets, el ticket promedio y "
            + "la utilidad, salen el efectivo (con lo que debe haber en las cajas) y las diferencias de corte («1 de 2 turnos cerrados»); los "
            + "dos con una raya a la izquierda: vienen del corte del día. Si el cajero dejó tickets sin cobrar, vuelven a la espera («Volvieron "
            + "los … tickets que estaban en espera»): son de la caja, no del turno; vuelven en el siguiente turno. Más abajo, «Quién vendió» y "
            + "«Formas de pago» (con las transferencias por verificar), una sola tabla por departamento con la utilidad y el margen, y «Turnos "
            + "y cortes»: el turno del cajero (lo esperado, lo contado y su diferencia) y el tuyo como «Turno abierto»; luego los movimientos "
            + "de efectivo: las salidas por motivo, las devoluciones, las cancelaciones, lo fiado y los abonos, y las impresiones cobradas. Al "
            + "encargado, «Reportes» solo le enseña el historial de cortes; al cajero no le sale. Mientras tu turno siga abierto, «Cerrar el "
            + "día» espera: «Falta cerrar el turno de Dueño de prueba (Caja 1).», y «Hacer ese corte» abre «Salir». Ahí el dueño sí ve "
            + "«Debería haber …» y, al escribir, «Faltan …» o «Sobran …»; a la derecha, «Venta de hoy · todas las cajas» con los turnos del "
            + "día. Al cerrar su turno, que era el último abierto, sale «Era el último turno abierto» con «Cerrar el día» (con el cursor): "
            + "«Día cerrado a las … por Dueño de prueba.», y el resumen no se manda otra vez: ya salió con el último corte. En «Avisos al "
            + "dueño» llega un «Resumen del día» con cada corte que deja la caja sin turno abierto; al cerrar el día, ninguno más. ← lleva a "
            + "la venta y al corte de ayer («Venta del …»), que solo se ven; «Imprimir el corte del día» lo saca en la impresora de tickets "
            + "(sin impresora, abajo en «Así sale impreso»). A la hora de cierre de Configuración › Tienda, en la venta del dueño sale «Falta "
            + "cerrar el día» hasta que se cierra; «Ir a cerrar el día» lleva a Reportes, en «Cerrar el día»."),
        new("historial-cortes", "El corte",
            "Con tu turno de dueño, escribe /historial y Enter. Con ↑ ↓ elige el turno del cajero y oprime «Reimprimir el corte». "
            + "Oprime ← y →, y luego Esc. Luego /ventas, ← y «Todas las cajas».",
            "Se abre «Reportes › Historial de cortes», con «← Reportes»: los turnos de hoy con lo esperado, lo contado, la diferencia, quién "
            + "hizo el corte y a qué hora; el tuyo, «Turno abierto». El corte sale igual que al cerrar el turno («CORTE DEL TURNO (Z)»; sin "
            + "impresora, ahí mismo). Esc regresa a «Venta de hoy». En «Ventas del día» el dueño ve los tickets de todas las cajas y Alt+C elige una."),
        new("cancelar-salida", "El corte",
            "Con tu turno de dueño, oprime F8 y haz una salida de $100 con su motivo. Oprime F7: abajo, en «En este turno», toca «Cancelar» en "
            + "esa salida, escribe un motivo y Enter. Luego cierra tu turno con «Salir» (Ctrl+S, cualquier total en «Efectivo contado», Enter, "
            + "tu PIN y Enter) y «Listo». Entra otra vez como dueño (D y 3333): en «Abrir turno» toca «Reportes, sin abrir turno», mira la venta "
            + "de hoy y regresa con F1; abre tu turno con $500.",
            "«Cancelar» pide el motivo ahí mismo; con Enter la salida queda tachada, con «Cancelada a las … por Dueño de prueba: …», y arriba "
            + "dice «Se canceló la salida de $100.00 de las … (…): ya no cuenta en el corte.». En el detalle del corte, «Salidas (1 cancelada)» "
            + "va en $0.00 y el esperado no la resta. «Listo» lleva a «¿Quién atiende?». «Reportes, sin abrir turno» abre Reportes en «Venta "
            + "de hoy», con la barra de «sin vender» (sin «Salir»); ahí se ve y se cierra el día sin abrir un turno. F1 regresa a abrir el turno."),

        // ── Los reportes de ventas (entrega 9), con el turno del dueño ──
        new("reportes", "Reportes",
            "Con tu turno de dueño, toca la pestaña «Reportes» (junto a «Clientes»). Pasa el ratón por las barras. Toca «Semana», «Mes» y «Año a "
            + "la fecha»; en el año oprime ← y luego →. Toca «Ver como tabla» y luego «Ver la gráfica». Oprime F1 y vuelve a «Reportes».",
            "Abre en «Venta de hoy · …», contra el mismo día de la semana del año pasado y hasta la misma hora: venta neta, tickets y ticket promedio, con "
            + "cuánto subieron o bajaron, y la utilidad bruta con su margen. La base de prueba trae ventas inventadas (el historial de eleventa) "
            + "del 1 de octubre de 2025 al 30 de septiembre de 2026; desde octubre, solo lo vendido en la prueba: contra el año pasado sale muy "
            + "abajo (en «Año a la fecha», al revés, muy arriba: el año pasado solo trae octubre), y el cajero y la forma de pago son solo los "
            + "de la prueba. Barras de este año (la de ahora, más clara) y la línea del año pasado; al pasar el "
            + "ratón, el detalle de cada hora. Abajo, quién vendió (con sus diferencias de corte), las formas de pago, por departamento y lo "
            + "que más se vende, con notas de dónde sale cada cosa. Cada botón cambia el título y la gráfica; ← lleva al año pasado completo, con «Al de "
            + "hoy», y → regresa. «Ver como tabla» da lo mismo en renglones. F1 regresa a la venta como estaba y, al volver, abre otra vez "
            + "en «Venta de hoy» (como tabla, si se dejó así)."),
        new("excel-y-ventas-por-periodo", "Reportes",
            "En «Reportes» toca «Hoy» y «Exportar a Excel», guárdalo en Documentos con el nombre que propone y ábrelo. Vuelve a la caja y toca "
            + "«Ventas por período»: luego «Ayer», «Este mes» y «Mes pasado», y oprime ← y →. Escribe del 1 al 30 de septiembre y elige «Caja 1 "
            + "(esta)». Toca «Hoy» e «Imprimir el resumen». Toca «Exportar a Excel» y esta vez cancela «Guardar como». Oprime Esc y luego F1. "
            + "Para seguir con lo de abajo, cierra tu turno («Salir», cualquier total en «Efectivo contado», Enter, tu PIN y Enter) y oprime «Listo» para "
            + "abrir otro turno del cajero (C, 1111 y $500); ya como cajero, busca la pestaña «Reportes» y escribe /report.",
            "Sale el «Guardar como» de Windows encima de la caja, en Documentos, con «Ventas AAAA-MM-DD.xlsx»; al guardar, junto al botón dice «Se "
            + "guardó en …» y el teclado sigue en la caja. El Excel trae una hoja por tabla (Resumen, Por hora, Departamentos, Cajeros, Formas de "
            + "pago y Lo más vendido), con la tienda, quién lo exportó y cuándo, pesos con centavos, títulos fijos y, con el dueño, la utilidad. "
            + "«Ventas por período» se abre ahí mismo, con «← Reportes»: los tickets de la prueba con folio, fecha y hora, caja, cajero, forma de "
            + "pago y total (el cancelado, apagado: «Cancelada · no cuenta»; el devuelto, marcado) y abajo los totales; cada botón y las fechas "
            + "cambian el título, y ← → van a los días de antes y de después. Septiembre no tiene tickets de la caja (en la base de prueba son "
            + "historial de eleventa): dice «Caja 1 no tuvo tickets en esos días.» y abajo, cuántos tiene el historial. El resumen, sin impresora, "
            + "sale abajo, en «Así sale impreso»: cada día, las formas de pago y los totales, sin cada ticket. Al cancelar dice «No se guardó: se "
            + "canceló.». Esc regresa a los reportes y F1, a la venta. Como cajero no están la pestaña «Reportes» ni «Reportes de ventas» en «/»: "
            + "solo los ve quien tiene «Ver reportes de ventas» (en la prueba, el dueño)."),

        // ── Las páginas de atrás (entrega 8): Productos, Inventario y Clientes, con otro turno del cajero ──
        new("paginas", "Productos, Inventario y Clientes",
            "Como cajero, con el turno nuevo, deja un ticket en espera (F6) y agrega dos cosas a otro. Oprime F12 y escribe 100, sin Enter "
            + "(sin cobrar). Oprime F4, toca «Clientes» arriba y luego oprime F1.",
            "Inventario y Clientes se abren en lugar de la venta, con su pestaña marcada, ya no encima del ticket; la barra de arriba (los "
            + "chips y tu nombre) se queda y abajo dice «F1 Volver a la venta». F1 (o la pestaña «Venta») regresa a la venta como estaba: el "
            + "ticket con sus productos, el que está en espera y los 100 en «Pagó con». En una página, Esc sin nada abierto también "
            + "regresa a la venta."),
        new("productos", "Productos (F3)",
            "Como encargado (Ctrl+U, E y 2222, y «Productos e inventario, sin cortar»), oprime F3. Sin escribir nada, baja por la lista con ↓ "
            + "(con el cursor en la búsqueda). Escribe parte del nombre de un producto y Enter; toca «Bajos en inventario» y luego «Todos». Con un "
            + "producto elegido, oprime «Editar»: cámbiale el precio, «Guardar» y Esc. Da de alta uno nuevo con «Nuevo producto» (arriba a la derecha, o Alt+N): «Sin código: "
            + "generar uno», Enter, el nombre, el departamento, «Lo que te cuesta» y el «Precio de venta»; abre «Mayoreo y cajas» y agrégale una "
            + "caja con 12 piezas. A un producto con 5 de existencia ponle «Mínimo de inventario» 10 en su ficha (en «Inventario») y toca «Bajos "
            + "en inventario». Con «Departamentos» (arriba, en la barra de Productos) da de alta uno, cámbiale el nombre y "
            + "desactiva uno que tenga productos (que no sea «Cuadernos»), pasándolos a otro. Vuelve como cajero («Salir de …» arriba o Ctrl+S, C y 1111) "
            + "y escribe ese código en la venta.",
            "Arriba, la barra de Productos: «Productos» marcada, las demás pestañas y «Nuevo producto» a la derecha; cada una abre su vista "
            + "a la derecha con «← Producto», que regresa (como Esc). Productos ya no abre vacío: trae la lista, lo más vendido primero, y abajo dice cuántos son («50 de …», con «Ver 50 más»). A la "
            + "derecha, el elegido: su nombre, marca, departamento y código, con «Etiqueta de código» y «Editar»; su precio (y su mayoreo, si tiene), su "
            + "existencia, su costo promedio y sus últimos movimientos («Inventario inicial», «Venta A-…»). El margen no sale: una nota dice que "
            + "lo ve quien tiene «Ver costos, utilidad y margen». ↓ cambia el detalle; lo escrito busca por nombre, marca, departamento o "
            + "código. «Bajos en inventario» deja lo que está en su mínimo o debajo (sin mínimo, 3 o menos). La ficha se abre ahí mismo, con el "
            + "cursor en el precio: el precio nuevo se guarda y Esc regresa al producto, ya con su precio. En el nuevo, el cursor empieza en el "
            + "código; el encargado ve el costo pero no la ganancia (la ve el dueño, en pesos y en %), y lo demás (inventario, "
            + "mayoreo y cajas, colores, otros datos) va cerrado, con lo que tiene escrito al lado. Con su mínimo en 10, el que tiene 5 sale en «Bajos en inventario» (y "
            + "en Inventario, en el reporte del mismo nombre). «Departamentos» dice cuántos productos tiene cada uno; el nuevo y su nombre nuevo salen en "
            + "el filtro y en la ficha, y al desactivar uno con productos pide a cuál pasan: ya no se ofrece. El producto nuevo se guarda y se "
            + "vende con su código."),
        new("promociones", "Productos (F3)",
            "Como encargado (Ctrl+U, E y 2222, y «Productos e inventario, sin cortar»), en Productos (F3) escribe «block» en la búsqueda y oprime "
            + "«Promociones» (arriba, en la barra de Productos). Oprime «Nueva promoción», deja «Lleva y paga» en 3 y 2 y toca en la lista el «Block de hojas» "
            + "con el código 7502380890866 (el de «Léeme.txt»). En el nombre escribe «3x2 block», Enter y Ctrl+Enter. Vuelve como cajero (Ctrl+U, "
            + "C y 1111): escribe 3*7502380890866 y Enter, luego 2*7506303647469 y Enter, y cobra.",
            "Al tocarlo, sus tres variantes entran abajo con su menudeo. Enter dice «3×2 · Toca 3 productos que se venden · ninguno queda debajo "
            + "del costo.»; Ctrl+Enter la guarda («Listo: se guardó la promoción «3x2 block»…») y enseña su detalle. Al encargado no le sale "
            + "«Dejar al costo» (es de quien ve la utilidad). En la venta, el renglón de tres dice «3x2 block · ahorra $36.00» y bajo el total sale "
            + "«Ahorro por promociones»; el de dos va a su precio: con dos no hay promoción. El ticket dice «Promoción 3x2 block» con -$36.00 y lo "
            + "cuenta en «Usted ahorró»."),
        new("promo-ctrl-e", "Productos (F3)",
            "Como cajero, escribe 3*7502380890866 y Enter. Con ese renglón elegido oprime Ctrl+E, escribe en «Que quede en» lo de las tres a "
            + "su precio, 108, y Enter; autoriza con la ficha del dueño (3333). Cobra.",
            "La ventana dice «Con la promoción «3x2 block» va en $72.00 ($24.00 c/u). Si le subes el precio, ya no lleva la promoción.». "
            + "Con la autorización, el renglón dice «Precio cambiado» y va sin la promoción ($108.00); se cobra a la primera."),
        new("promo-cliente", "Productos (F3)",
            "Como cajero, con Ctrl+L elige a la «Escuela Primaria Benito Juárez» (10 % de descuento). Escribe 3*7502380890866 y Enter, y luego "
            + "7509208072725 y Enter. Cobra.",
            "No se juntan: el block va con su «3x2 block · ahorra $36.00», sin el 10 % encima (la promoción le conviene más); las acuarelas, sin "
            + "promoción, con su 10 %."),
        new("dejar-al-costo", "Productos (F3)",
            "Como dueño (Ctrl+U, D y 3333, y «Productos e inventario, sin cortar»), en Productos escribe «acuarelas», oprime «Promociones» (arriba, en la barra de Productos) y "
            + "luego «Dejar al costo»; toca en la lista las «Acuarelas» con el código 7504798804251 y otras, y «Guardar». Como cajero (Ctrl+U, C "
            + "y 1111), escribe 7509208072725, Enter, y cobra. Como encargado (Ctrl+U, E y 2222, y «Productos e inventario, sin cortar»), en "
            + "Productos › «Promociones» abre «Al costo» y oprime «Terminar ahora».",
            "Llegan con el precio de su costo, su costo y margen 0 %, desde hoy y por un mes. En la venta, las acuarelas van «Al costo · ahorra "
            + "$…». Al terminarla dice «Se terminó la promoción «Al costo»: las cajas dejan de aplicarla con su copia.» y pasa a «Terminadas»."),
        new("promocion-debajo-del-costo", "Productos (F3)",
            "Como encargado, en «Promociones» (arriba, en la barra de Productos) oprime «Nueva promoción», ponle un nombre y elige «Un precio especial de cada producto». Busca "
            + "«pautado» en la lista y toca el «Cuaderno pautado de música»; en su «Precio especial» escribe 1 y Enter. Oprime «Guardar» y, cuando "
            + "avise, otra vez. Luego oprime «Terminar ahora».",
            "Enter dice «Quedan debajo del costo: «Cuaderno pautado de música Scribe». Para guardarla hace falta «Vender debajo del costo» o la "
            + "autorización de quien lo tiene; …», sin decir el costo. El primer «Guardar» avisa «Con esta promoción quedan productos debajo del "
            + "costo (abajo, en «Cómo queda»). Si así va, guárdala otra vez (Ctrl+Enter): la llevan aunque queden debajo.»; el segundo la guarda "
            + "(el encargado de la prueba tiene «Vender debajo del costo»)."),
        new("promo-fuera", "Productos (F3)",
            "Como encargado, en Productos busca «block», elige el «Block de hojas» con el código 7502380890866 y, en «Editar», cambia el precio de "
            + "«Cuadro» a 20; «Guardar». En «Promociones» (arriba, en la barra de Productos) abre «3x2 block». Como cajero (Ctrl+U, C y 1111), escribe 3*7506303647469, Enter, y "
            + "cobra. Como encargado (Ctrl+U, E y 2222, y «Productos e inventario, sin cortar»), en Productos › «Promociones» abre «3x2 block», "
            + "oprime «Editar» y Ctrl+Enter, y cuando avise, otra vez Ctrl+Enter.",
            "A $20, con el 3×2 el «Cuadro» quedaría debajo de lo que cuesta (unos $18): la promoción dice «Fuera por el costo (no la llevan: con "
            + "ella quedarían debajo de lo que cuestan): «Block de hojas Estrella Cuadro». …» y «Toca 2 productos que se venden.». En la venta, los "
            + "tres van a $20.00, sin promoción. Al guardarla otra vez avisa que quedan productos debajo del costo; con el segundo Ctrl+Enter se "
            + "guarda y ya lo lleva: «Toca 3 productos que se venden.», sin «Fuera por el costo»."),
        new("precios-varios", "Productos (F3)",
            "Como encargado (sin cortar), en Productos (F3) escribe «cuaderno» en la búsqueda y oprime «Cambiar precios» (arriba, en la barra de Productos). "
            + "Escribe 10 en el porcentaje y Enter; revisa lo que sale y oprime Esc. Toca «Los marcados», toca dos productos de la lista de la "
            + "izquierda, elige «Poner un precio», escribe 25, Enter y luego Ctrl+Enter. Después, como dueño (Ctrl+U, D y 3333, y «Productos e "
            + "inventario, sin cortar»), en «Cambiar precios» toca «Una marca», elige una, escribe 5, Enter y oprime «Aplicar a …». Cobra en la "
            + "venta uno de los que cambiaste.",
            "Se abre a la derecha con lo que buscabas («Los que coinciden» con «cuaderno»), y cada renglón de la lista trae una casilla. Enter "
            + "enseña «Cómo quedan» sin cambiar nada: cuántos cambian, cada producto con su precio de ahora y el nuevo (a los 50 centavos más "
            + "cercanos) y lo que cambia de su mayoreo; Esc la cierra. Un toque marca o desmarca, y «Los marcados» dice cuántos. Ctrl+Enter los "
            + "cambia: «Listo: cambió el precio de 2 productos…», y la lista ya trae los precios nuevos. El encargado no ve el margen; el dueño "
            + "ve el de ahora y el que queda, con «debajo del mínimo» en rojo si queda abajo del mínimo de Configuración › Inventario. La venta "
            + "cobra el precio nuevo, y en la bitácora queda un solo renglón con cuántos, cuáles y la regla. Si el mayoreo de alguno no cabe más "
            + "barato que el menudeo, la vista lo marca «ajustado» o dice por qué ese producto no cambia."),
        new("productos-excel", "Productos (F3)",
            "Como encargado (Ctrl+U, E y 2222, y «Productos e inventario, sin cortar»), en Productos (F3), con la búsqueda vacía, elige el "
            + "departamento «Cuadernos» y oprime «Excel» (arriba, en la barra de Productos). Toca «Exportar a Excel» y guárdalo con el nombre que "
            + "propone. Ábrelo en Excel: a un cuaderno que no hayas cambiado antes súbele el precio; a otro ponle en «Mayoreo 1: desde» 12 y en "
            + "«Mayoreo 1: precio» uno $1 abajo del suyo; a otro escríbele el precio 12,50 (si Excel lo cambia a $1,250.00, anótalo); y abajo "
            + "agrega un renglón con un código que no exista (2000000099991), un nombre, «Cuadernos» y un precio. Guárdalo en Excel. En la caja "
            + "toca «Importar de Excel…», elige ese archivo y revisa lo que sale; oprime Esc. Vuelve a elegirlo y oprime Ctrl+Enter. Como cajero "
            + "(Ctrl+U, C y 1111), en la venta escribe el código nuevo y luego el del cuaderno que subiste.",
            "El Excel trae arriba la tienda, quién lo exportó y cuándo y «Solo del departamento «Cuadernos».»; una fila por variante con código, "
            + "otros códigos, producto, variante, departamento, marca, unidad, precio, mayoreo, existencia, mínimo, máximo y «Se vende», sin "
            + "costo ni margen, con los títulos fijos; la hoja «Presentaciones» trae sus cajas (los cuadernos no tienen: lo dice). «Abrir» de "
            + "Windows sale encima de la caja, en la carpeta donde se guardó. Antes de cambiar nada dice «cambian 2 · 1 nuevo · se ignora 1 · … "
            + "sin cambios.»: cada cuaderno con su precio de antes → el nuevo y su mayoreo, el nuevo con su código y su precio, y el de 12,50 con "
            + "su renglón y que la coma solo separa los miles. Esc no cambia nada. Ctrl+Enter: «Listo: cambiaron 2 productos y se dio de alta 1 "
            + "producto nuevo. Las cajas ya los tienen y quedó en la bitácora.»; la lista trae los precios nuevos, el código nuevo se vende y el "
            + "cuaderno, al precio nuevo."),
        new("productos-excel-dueno", "Productos (F3)",
            "Como dueño (Ctrl+U, D y 3333, y «Productos e inventario, sin cortar»), en Productos elige «Cuadernos» y exporta otra vez; en Excel "
            + "bájale el precio a un cuaderno hasta abajo de su «Costo promedio» y guárdalo. Antes de importarlo, en la ficha de otro cuaderno "
            + "(«Editar») súbele el precio y «Guardar». Importa el Excel, oprime «Aplicarlos de todos modos» y luego Esc. En Configuración › "
            + "Bitácora, abre «Lo que cambió (Excel)» de la importación de hace rato.",
            "El Excel trae también «Costo promedio» y «Margen». El de debajo del costo se ignora y dice cuánto cuesta («Su precio de $… quedaría "
            + "debajo de su costo promedio ($… por pieza)…»). El que cambiaste en su ficha sale aparte, en «Cambiaron después de exportar este "
            + "Excel», con su precio de antes y el de ahora, y no se aplica; con «Aplicarlos de todos modos» pasa primero a «Cambian», resaltado, "
            + "con «regresa lo de antes». Esc no cambia nada. La bitácora guarda un Excel con cada precio de antes y el nuevo."),
        new("nuevo-con-hay", "Productos (F3)",
            "Como encargado (Ctrl+U, E y 2222, y «Productos e inventario, sin cortar»), en Productos (F3) oprime Alt+N y, solo con el teclado: "
            + "Tab a «Sin código: generar uno» y Enter; el nombre «Prueba con hay» y Enter; el departamento con ↓ y Tab hasta la marca; Enter; "
            + "10 en «Lo que te cuesta» y Enter; 18 en el precio y Enter; 12 en «¿Cuántas hay?» y Enter, y Enter en «Guardar». Luego, en "
            + "Inventario (F4) › «Agregar inventario», mira «Lo agregado hoy», y en la ficha del producto, «Ver kardex».",
            "Debajo del precio sale «¿Cuántas hay?» (en eleventa, «Hay»), con «Al guardar entran al inventario (como «Agregar inventario»), a lo "
            + "que te cuesta.». Cada Enter pasa a la casilla siguiente; el del precio, a «¿Cuántas hay?», y el de ahí, a «Guardar» (vacía "
            + "también: es opcional). Dice «Guardado: las cajas ya lo venden así. Entraron al inventario 12 piezas.», la casilla ya no sale y "
            + "«Inventario» (abajo) dice «Hay 12 · …». En «Lo agregado hoy» sale +12 «Prueba con hay» con «Encargado de prueba» y $10.00, y en "
            + "el kardex, un «Agregar inventario». Con «Es un servicio» (en «Otros datos») la casilla se quita."),
        new("ficha-seguida", "Productos (F3)",
            "Como encargado (sin cortar), en Productos (F3) oprime Alt+N. En el departamento, con ↑ elige «+ Nuevo departamento…», escribe "
            + "«Prueba seguida» y Enter. Escribe un nombre y el precio; con Tab llega al título «Inventario» y Enter, escribe 2; Enter en el "
            + "último campo (el máximo). Ctrl+Enter. Sin el ratón, da de alta otro (nombre, precio, Ctrl+Enter) y luego toca «Abrirlo». En otro "
            + "nuevo, elige «+ Nuevo departamento…» y oprime Esc.",
            "«+ Nuevo departamento…» es la primera de la lista: abre el nombre con el cursor ahí, Enter lo crea y el producto queda en él (el "
            + "cursor pasa a la marca). Enter en el título de «Inventario» la abre con el cursor en el mínimo (abierta, Enter no la cierra; "
            + "Espacio sí), y Enter en el último campo pasa al título de «Mayoreo y cajas». Al guardar, la ficha queda vacía con el cursor en "
            + "el código y arriba «Se guardó «…». Ya puedes dar de alta otro.», con el departamento y la marca del anterior; no pregunta por "
            + "cambios sin guardar. «Abrirlo» abre el guardado, y ahí Guardar ya no limpia. Esc en el nombre del departamento nuevo lo deja "
            + "y regresa al departamento de antes (no cierra la ficha)."),
        new("foto-pc", "Productos (F3)",
            "Como encargado (sin cortar), en Productos (F3) abre la «Calculadora Casio Científica». En «Foto» toca «Elegir una foto…» y elige "
            + "una imagen (o copia una de una página, haz clic en el cuadro de la foto y Ctrl+V); revisa cómo se ve y «Guardar la foto». Con F1: "
            + "Ctrl+M › «Mostrador»; escribe «calculadora»; F9, Ctrl+M y toca la calculadora. Al final, «Quitar la foto».",
            "Se ve antes de guardarla; dice «Guardada: así llega a las cajas (240×…, … KB)». En Ctrl+M la pieza enseña la foto en lugar de sus "
            + "iniciales, en la búsqueda sale chica a la izquierda y en el verificador grande; los demás siguen con iniciales. Al quitarla "
            + "vuelven sus iniciales."),
        new("foto-celular", "Productos (F3)",
            "Con un celular en el mismo wifi: en la ficha del «Compás Maped De precisión», «Con el celular…» y escanea el QR. Entra como "
            + "«encargado» / 2222, toca «Fotos», escribe «compás» y elígelo; «Tomar la foto» con el celular en vertical, revisa y «Guardar». En "
            + "la PC, Ctrl+M › «Mostrador».",
            "Salen «Contar» y «Fotos»; la cámara se abre desde la página; la foto se ve derecha; dice «Guardada: ya llega a las cajas». En unos "
            + "segundos la pieza del compás enseña su foto en la PC. Como cajero (1111) no sale «Fotos»."),
        new("empezar-temporada", "Productos (F3)",
            "Como encargado (sin cortar), en Productos (F3) toca «Temporadas» (arriba, en la barra de Productos) y elige «Navidad». Revisa la lista. En el "
            + "cuadro «Precio» del primero escribe un precio nuevo y Enter; en el siguiente escribe 1 y oprime Ctrl+Enter. Corrige el que salió "
            + "en rojo (o «Dejar los de hoy» y vuelve a escribir el primero) y Ctrl+Enter.",
            "Abre en la temporada que corre (Todos Santos); arriba se cambia a las demás y dice sus fechas, cuántos productos tiene y cuántos "
            + "sin foto. «1 · Empezar: precios» trae la lista del año pasado en el orden de la mesa: el precio de entonces (en la base de "
            + "prueba, el que más se cobró el año pasado), el de hoy, «sin foto» donde falta, y el cuadro del precio; el encargado no ve costo, "
            + "margen ni sugerido. Enter pasa al cuadro de abajo. Un precio igual o abajo de su mayoreo sale en rojo («más barato que su "
            + "mayoreo») y no deja confirmar. Ctrl+Enter: «Listo: cambió 1 precio; las cajas ya lo tienen.», arriba «Encargado de prueba "
            + "confirmó los precios el …», y la venta ya cobra el precio nuevo. Tocar el nombre de uno abre su ficha (ahí se le pone la foto) y "
            + "Esc regresa a la temporada."),
        new("temporada-costos", "Productos (F3)",
            "Como dueño (Ctrl+U, D y 3333), en la misma temporada.",
            "Salen además el costo de hoy, el margen (en rojo si queda abajo del mínimo) y el sugerido; «Todos al sugerido» los pone en los "
            + "cuadros (nunca baja un precio)."),
        new("hoja-temporada", "Productos (F3)",
            "En «2 · Hoja», «Vista previa». Luego «3 · Tarjetas», «Vista previa».",
            "Abajo se ve la hoja como saldrá: por lugar de la mesa, de tres en tres, cada producto con su foto (o sus iniciales), su nombre, su "
            + "precio y su código de barras, con «Hoja 1 de …». Las tarjetas: 18 por hoja carta con su línea para recortar, el nombre, el precio "
            + "grande y el código. Ya van marcadas las que no tiene. (Sin impresora: «Imprimir» abre el diálogo de Windows; si se imprime, "
            + "quedan anotadas.)"),
        new("tarjetas-reimprimir", "Productos (F3)",
            "En «3 · Tarjetas» oprime «Imprimir … tarjetas» (en el diálogo, cancela). Abre el primero de la lista, «Editar», cámbiale el precio, "
            + "«Guardar» y Esc. Arriba, en la barra de Productos, toca «Tarjetas de precio».",
            "La pestaña «Tarjetas de precio» trae un 1 en ámbar (las que hay que reimprimir). Abre en «Por reimprimir»: el producto con el precio de su tarjeta, «cambió "
            + "el precio» y el de hoy. Al imprimirla sale de la lista; «Ya no tiene» también la quita."),
        new("mas-preguntado", "Productos (F3)",
            "En la venta (F1), F9 y escanea (o escribe y Enter) el código de un producto tres veces y el de otro una vez. Regresa a Productos › "
            + "«Tarjetas de precio» › «Lo más preguntado».",
            "Salen los dos, primero el de «3 veces», sin marcar; lo que ya tiene tarjeta no sale. Tocarlos y «Imprimir» les da su tarjeta."),
        new("terminar-temporada", "Productos (F3)",
            "En «Temporadas» (arriba, en la barra de Productos), «Todos Santos», «4 · Terminar». En «Contado» de uno escribe un número y Enter. En el de abajo escribe 1.2345 y sal "
            + "del cuadro; corrígelo a 1 y sal otra vez. Oprime «Terminar la temporada» y «Sí, terminarla».",
            "Cada producto con lo que había, lo que se vendió y lo que quedó, y «se acabó», «no se vendió» o qué parte se vendió. En la base de "
            + "prueba dice «desde que se empezó a usar este POS» (su inventario empieza el 30 de septiembre). Lo contado se guarda al dar Enter "
            + "o salir del cuadro, y abajo dice «guardado; el sistema decía N»; 1.2345 no se guarda y dice «Revisa lo contado: escribe solo "
            + "cantidades, como 12 o 2.5.». Antes de terminarla pregunta (Esc la deja); después: «Encargado de prueba la terminó y contó lo que "
            + "sobró el …»; la existencia queda en lo contado (menos lo que se haya vendido después de contarlo) y el resumen ya no cambia. En "
            + "el piloto con eleventa no sale «Contado» y dice por qué."),
        new("recibir", "Inventario (F4) · Compras",
            "Como cajero, oprime F4 (o «Inventario» arriba) y toca la tarjeta «Recibir mercancía»: elige el proveedor de «Léeme.txt» y cuenta "
            + "lo que dice ahí para la factura (puedes contar uno menos de algo; el nuevo, con su código). Termina el conteo.",
            "Inventario abre con una tarjeta por tarea, ya sin la fila de pestañas, y el cajero solo ve las suyas: Agregar inventario (la "
            + "primera, con el cursor en ella), Recibir mercancía, Conteo del día (con cuántos faltan por contar), Mermas («tú: hasta $200.00»), Ajustes («lo autoriza Encargado de "
            + "prueba o Dueño de prueba»), Abrir un paquete y Proveedores («solo consulta»). «Recibir mercancía» abre ya en elegir el "
            + "proveedor, con «← Inventario» arriba. Mientras cuentas no ves la nota ni los costos. Lo que no está en el catálogo se cuenta "
            + "aparte. Al terminar, dice que falta que el encargado capture la nota."),
        new("agregar-inventario", "Inventario (F4) · Compras",
            "Como cajero, con «← Inventario» (o Esc), sin el ratón: el cursor ya está en «Agregar inventario», la primera tarjeta; oprime Enter. "
            + "Escribe (o escanea) 7502380890866, el block de «Léeme.txt», y Enter; escribe 12 en «Cuántos llegaron» y Enter. Escribe «block» "
            + "en el código y oprime F10; con ↓ elige un block y Enter, 1 y Enter. Haz lo mismo con 7504798804251 y 3, y luego con el block y 2.5. Escribe otra vez el "
            + "código del block y 5 y, sin Enter, con el lector (si hay) escanea otro producto; luego Esc. Como encargado (Ctrl+U, E y 2222, y "
            + "«Productos e inventario, sin cortar»), en «Agregar inventario» escribe el código del block, 6 en «Cuántos llegaron» y Enter; en «Costo "
            + "de cada pieza», uno más alto con coma de centavos (como 25,50) y Enter; corrígelo con punto (25.50) y Enter. Con «← Inventario», en "
            + "«Movimientos» toca «7 días», elige «Agregar inventario» en el tipo y toca «Exportar a Excel». En Productos (F3) busca «block» y, en "
            + "la ficha («Editar») del de código 7502380890866, oprime «Ver kardex» en «Blanco».",
            "La tarjeta dice «Lo que llegó de un producto: cuántos y su costo, sin proveedor ni nota.». Al escribir el código se ve el producto, "
            + "su variante y cuántos hay, y el cursor pasa a «Cuántos llegaron (piezas)»; el cajero no ve el costo (abajo dice que entra al costo "
            + "de ahora). Enter dice «Listo: +12 «…». Ahora hay …», el cursor regresa al código y «Lo agregado hoy» lo trae con la hora y «Cajero "
            + "de prueba», sin costo. F10 abre «Buscar por nombre» con «block» ya escrito y los resultados; ↓ y Enter llenan el producto y el "
            + "cursor pasa a «Cuántos llegaron». Con 2.5 dice que se cuenta en piezas enteras y no agrega nada. El código escaneado en «Cuántos llegaron» no "
            + "queda como cantidad: se elige ese producto y dice que lo escrito del block (5) no se agregó (si se queda escrito en el campo, "
            + "anótalo: hay que ajustar el ritmo del lector). Esc regresa a las tareas. El encargado ve «Costo de cada pieza» ya puesto con el de "
            + "ahora («su costo promedio»); el Enter de «Cuántos llegaron» lo lleva ahí (con el costo seleccionado) y el de ahí agrega; con la coma dice «Los centavos van con punto: 25.50 (la coma solo separa los miles: 1,250.00).» y no "
            + "agrega nada; con el punto, sí, y «Lo agregado hoy» trae el costo de cada uno. En Movimientos salen como «Agregar inventario» "
            + "(aparte de «Compras»), con cuántos, lo que quedó y quién; el Excel trae todos los de esos días, sin la columna «Costo» (el "
            + "encargado no la ve). En la ficha, su costo promedio subió y el kardex dice quién hizo cada movimiento. No hay deshacer: la página "
            + "dice que se corrige con un ajuste."),
        new("factura", "Inventario (F4) · Compras",
            "Como encargado (sin cortar), en Inventario toca «Compras y notas» (dice cuántas notas faltan por capturar), abre esa compra y "
            + "carga «Factura de ejemplo.xml» (en «Ejemplos de la prueba», en el escritorio). Confirma el que pregunta «¿Es…?», corrige lo que "
            + "quieras del producto nuevo y dalo de alta. Cierra la compra.",
            "El encargado ve todas las tarjetas, también Compras y notas, Órdenes de compra, Sugerido de compra, Etiquetas, Hoja de códigos y "
            + "Conteo completo. Todo el pedido queda precargado y se puede corregir renglón por renglón (del nuevo: nombre, precio, piezas). "
            + "Los productos con código llegan solos; el nuevo se da de alta con lo que contaste. La comparación marca lo que faltó y al "
            + "cerrar entra al inventario."),
        new("nota-pdf", "Inventario (F4) · Compras",
            "Haz otra compra con lo que dice «Léeme.txt» para la nota (el cajero la recibe en «Recibir mercancía» y el encargado la captura "
            + "en «Compras y notas») y carga «Nota de ejemplo.pdf».",
            "Lee los renglones del PDF, avisa que repartió el IVA y el producto que ligaste antes ya llega ligado."),
        new("sugerido", "Inventario (F4) · Compras",
            "Como encargado (sin cortar), en Inventario (F4) toca «Sugerido de compra». Cambia la cantidad de un producto, quita otro y da "
            + "«Hacer orden de compra» en un proveedor. Con «← Inventario» ve a «Órdenes de compra», abre esa orden y oprime «Copiar el texto».",
            "Sale lo que hay que pedir por proveedor, lo urgente marcado. La tarjeta «Órdenes de compra» dice cuántas hay abiertas. La orden "
            + "tiene lo que dejaste, y su texto se pega en otro lado (WhatsApp, Bloc de notas) con cantidades y claves."),
        new("paquete", "Inventario (F4)",
            "En Inventario (F4) toca «Abrir un paquete»: abre un producto en otro (por ejemplo, un paquete en sus piezas).",
            "Sale uno y entran sus piezas; aparece en la lista de abajo con tu nombre."),
        new("conteo", "Inventario (F4)",
            "Como cajero, toca «Conteo del día» abajo a la derecha, en la barra de teclas. Cuenta dos o tres de esos productos (en la prueba, "
            + "inventa la cantidad).",
            "El chip abre Inventario › Conteo del día y dice cuántos llevas de cuántos. No ves cuánto dice el sistema. Como encargado (sin "
            + "cortar), en Inventario → «Conteo del día» ves la diferencia; si vale $200 o más, sale en «Avisos al dueño»."),
        new("conteo-completo", "Inventario (F4)",
            "Como encargado (sin cortar), en Inventario (F4) toca «Conteo completo» y abre un departamento chico. Con un celular en el mismo "
            + "wifi, escanea su código QR, entra con el usuario «cajero» y el PIN 1111 (en el celular todavía se escribe el usuario) y "
            + "cuenta tres productos, uno en dos partes (anaquel y bodega). Luego, en la PC, «Revisar y cerrar».",
            "Sin celular, la dirección que muestra se abre en el navegador de esta PC. En el celular no se ve lo que dice el sistema y las dos "
            + "partes se suman. En la revisión salen las diferencias; al cerrar, lo contado queda como existencia, lo que nadie contó queda en "
            + "0 y sale en «Avisos al dueño»."),
        new("etiquetas", "Inventario (F4)",
            "Como encargado (sin cortar), en Productos (F3) elige un producto y oprime «Etiqueta de código», y luego «Ir a Etiquetas». Agrega la "
            + "compra que cerraste (quita «Solo lo que no trae código de fábrica») e imprime la hoja de prueba desde «Vista previa» (o a "
            + "«Microsoft Print to PDF»). Con «← Inventario», en «Hoja de códigos» agrega tres gomas y da «Vista previa».",
            "«Etiqueta de código» dice que el producto va en las etiquetas por imprimir, e «Ir a Etiquetas» abre Inventario › Etiquetas con él en la "
            + "lista; la tarjeta «Etiquetas» dice cuántas hay por imprimir. Sale una etiqueta por pieza con el nombre y su código de barras, "
            + "en hojas carta; la hoja de prueba marca dónde cae cada una. La hoja de códigos trae el nombre y el código de cada producto, "
            + "por departamento, y al volver a entrar la lista sigue ahí."),
        new("mermas-ajustes", "Inventario (F4)",
            "Como cajero, en Inventario (F4) toca «Mermas»: registra una merma de 1 producto dañado y luego una de 30 piezas de algo caro. "
            + "Con «← Inventario», en «Ajustes» corrige la existencia de un producto a la que cuentes en el anaquel, con su motivo.",
            "La tarjeta de las mermas dice «tú: hasta $200.00» y la de los ajustes «lo autoriza Encargado de prueba o Dueño de prueba». La "
            + "merma chica entra sola; la grande (más de $200 de costo) y la corrección piden la autorización: se toca la ficha del encargado "
            + "y se escribe su PIN. Todo queda en la lista y en la existencia; si la corrección vale $200 o más, sale en «Avisos al dueño»."),
        new("reportes-inventario", "Inventario (F4)",
            "Como dueño, sin cortar (Ctrl+U, D y 3333, y «Productos e inventario, sin cortar»), en Inventario (F4) abre «Lo que vale el "
            + "inventario» y elige un departamento. Con «← Inventario» abre «Movimientos» (los de hoy), elige «Ventas» en el tipo y mira el "
            + "folio de una venta de la prueba. Luego abre «Bajos en inventario».",
            "«Lo que vale el inventario» dice el total a costo y lo de cada departamento, con sus productos a un lado. «Movimientos» trae los de "
            + "hoy, del más reciente al más viejo, con su folio, quién y lo que quedó; con «Ventas» quedan solo las ventas, cada una con el "
            + "folio de su ticket. En «Bajos en inventario» sale el producto al que le pusiste mínimo 10, con cuánto pedir."),
        new("cliente-alta", "Clientes",
            "Como encargado (sin cortar → Clientes), da de alta un cliente con «Nuevo cliente», con teléfono y 5 % de descuento. Toca «Por "
            + "revisar»: elige a «Maestra Carmen», «Editar» y «Guardar». Elige al «Arq. Ramírez»: en «Del crédito sin conexión, por "
            + "revisar» lee lo que pasó, anota algo y márcalo «Revisado».",
            "Clientes tiene la lista a la izquierda (con lo que debe cada quien) y el elegido a la derecha, y se edita ahí mismo. El cliente "
            + "nuevo queda en la lista y ya se puede elegir con Ctrl+L. En «Avisos al dueño» llega que el encargado le dio privilegios. Al "
            + "guardar a Maestra Carmen se le quita «por revisar». Lo del Arq. Ramírez dice qué pasó, cuándo y por cuánto; al marcarlo sale "
            + "de su detalle."),
        new("credito-saldo-a-favor", "Clientes",
            "Como cajero, abre «Clientes» (arriba) y elige a «Papelería La Esquina» (dice «$150.00 a favor»). Oprime «Devolver saldo a "
            + "favor». Deja vacío «Cuánto» (todo) y oprime «Devolver».",
            "El cajero ve los clientes y sus cuentas, pero no los cambia: no tiene «Editar», «Límite y plazo» ni «Nuevo cliente», y su límite "
            + "dice quién lo da. «Devolver saldo a favor» lleva candado con quien lo autoriza: pide la autorización con la ficha del encargado "
            + "(2222). Sale un comprobante para que el cliente firme que recibió el efectivo y arriba dice cuánto entregar; su cuenta queda "
            + "al corriente y en «Avisos al dueño» llega que se devolvió."),
        new("credito-cuenta", "Clientes · El dueño",
            "Como dueño, sin cortar (Ctrl+U, D y 3333, y «Productos e inventario, sin cortar» → Clientes): toca «Solo los que deben» y elige "
            + "al «Arq. Ramírez». Con «Límite y plazo» ponle plazo de 15 días («Guardar límite y plazo»); imprime su «Estado de cuenta» y "
            + "oprime «Copiar para WhatsApp». Con «Todos», elige a «Papelería La Esquina» y dale $500 de crédito con «Límite y plazo».",
            "La lista dice cuánto debe cada quien (en rojo, si ya venció). En su detalle: lo que debe y cuándo venció lo más antiguo, su "
            + "límite («puedes cambiarlo»), cuánto compra al mes y si paga a tiempo; en «Movimientos de la cuenta», el saldo inicial, lo "
            + "fiado, los abonos y la devolución, cada uno con el saldo que dejó. El estado de cuenta y el texto copiado (pégalo en el Bloc "
            + "de notas) dicen lo mismo, con lo que falta pagar de cada compra y su vencimiento. Solo el dueño cambia el crédito."),

        // ── La Configuración nueva (entrega 7), al final ──
        new("margen", $"{ConfiguracionNueva} · El dueño",
            "Como dueño (sin cortar), abre «Configuración» (arriba) → Inventario y sube el «Margen mínimo» general a 50 (se guarda al salir "
            + "del campo). Luego cierra otra compra (en Inventario, F4, la tarjeta «Compras y notas»).",
            "Arriba dice «Guardado a las …», sin botón de guardar ni PIN. Los productos debajo del 50 % sugieren precio y se avisa al dueño. "
            + "Regrésalo a 30 al terminar."),
        new("sinonimos", $"{ConfiguracionNueva} · El dueño",
            "Como dueño, entra a vender: sal de «sin cortar» («Salir de Dueño de prueba» o Ctrl+S), entra otra vez (D y 3333) y oprime «Hacer el corte de "
            + "Cajero de prueba»; escribe cualquier total, Enter, tu PIN (3333) y Enter, y con «Listo: abrir el siguiente turno» abre tu turno con $500. Escribe «lapicero» en el cuadro de "
            + "captura. Luego, en Configuración → Venta y cobro → «Sinónimos de la búsqueda» (o escribe «sinónimos» en su buscador), agrega: "
            + "al escribir «lapicero» también busca «pluma». Vuelve a escribir «lapicero» en el cuadro.",
            "La primera vez no sale ninguna pluma: solo «Parecidos a «lapicero»…» (lapiceras y estuches). Con el sinónimo salen las plumas, y "
            + "cada renglón dice «por «lapicero»». Los sinónimos solo los dan de alta el dueño y el encargado; uno mal puesto mezcla "
            + "productos, y se quita ahí mismo."),
        new("acomodar", $"{ConfiguracionNueva} · El dueño",
            "Como dueño, vendiendo, oprime Ctrl+M, toca «Acomodar» y elige «Mostrador». En el cuadro para agregar escribe el nombre de un "
            + "producto, elígelo de la lista (↑ ↓) y Enter, o escanea su código. Muévelo con Shift+← y Shift+→ (Shift+↑ ↓ lo cambian de repisa), "
            + "quita otro con Supr y toca «Listo». Luego, en Configuración → Mostrador y temporadas (o escribe «temporada» en su buscador), "
            + "ponle a «Primavera» «del 21 de marzo al 30 de abril» y agrégale al Mostrador un lugar «Pared».",
            "«Acomodar» solo le sale a quien cambia «Productos, precios y etiquetas» (el dueño y el encargado; al cajero, no). Lo agregado entra "
            + "después de la pieza marcada; moverlo y quitarlo se guarda al momento, sin botón, y así queda en todas las cajas. Al acomodar "
            + "también salen las temporadas que no corren, para prepararlas. En la Configuración cada cambio se guarda solo («Guardado a las "
            + "…»), y una fecha que no existe (31/4) lo dice. «Pared» sale en Ctrl+M después de las repisas."),
        new("configuracion", $"{ConfiguracionNueva} · El dueño",
            "Como dueño, en Configuración escribe «fondo» en el buscador y pon el fondo sugerido en $500; en Ticket cambia el pie y mira «Así "
            + "sale». Mira «Usuarios y permisos» y la Bitácora. Abre «Avisos al dueño» en la franja de prueba.",
            "Cada cambio se guarda solo («Guardado a las …»), sin botón ni PIN, y el siguiente «Abrir turno» propone $500. En «Usuarios y "
            + "permisos», Dueño de prueba dice «Todos los permisos · primera cuenta», Encargado de prueba «Corte de turno, productos y "
            + "clientes» y Cajero de prueba «Permisos por defecto»; cada permiso es Puede, Con autorización o No (en Administración, solo "
            + "Puede o No). La bitácora tiene lo de hoy: cancelaciones, precios, autorizaciones, compras, los cortes del turno y el cierre del "
            + "día. En «Avisos al dueño» están los avisos que se habrían mandado: cancelaciones, cortes con diferencia, el resumen del día…"),
        new("al-cobrar", $"{ConfiguracionNueva} · El dueño",
            "Como dueño, en Configuración → Ticket, en «Al cobrar» toca «Ofrecerlo» y cierra la Configuración (Esc). Cobra una venta y oprime "
            + "Ctrl+I. Cobra otra y, sin oprimir nada, escanea lo del siguiente cliente. Vuelve a Configuración → Ticket, toca «No imprimirlo» y "
            + "cobra otra venta. Abre /ventas: Enter abre esa venta y Alt+I la imprime («Imprimir»); vuelve a abrir /ventas, Enter y Alt+I («Reimprimir»). Al terminar, "
            + "deja «Imprimir el ticket».",
            "La opción queda marcada al tocarla y arriba dice «Guardado a las …», sin botón ni PIN; el ajuste dice «Toda la tienda». Con "
            + "«Ofrecerlo» se cobra igual de rápido, sin ninguna pregunta, y el panel dice «Ticket A-… · Imprimir ticket Ctrl+I»; Ctrl+I lo "
            + "enseña en pantalla (la prueba no tiene impresora). En la otra venta, con el primer escaneo del siguiente cliente ya no se ofrece. "
            + "Con «No imprimirlo» el panel dice «Ticket A-… sin imprimir» y no ofrece nada. «Ventas del día» la marca «Ticket sin imprimir» y "
            + "«Imprimir» saca su ticket sin pedir motivo (sin impresora, en pantalla); después ya es «Reimprimir», con su motivo. Lo fiado sale "
            + "siempre."),
        // Cómo sale el ticket (dueño, 2026-11-21): limpio, con los nombres con mayúsculas y sus ajustes, solo con el teclado.
        new("ticket-como-sale", $"{ConfiguracionNueva} · El dueño",
            "Como dueño, abre Configuración (/) y llega a Ticket solo con el teclado (↑ ↓ en los grupos, Tab para entrar). Con Tab ve a "
            + "«Letra» y oprime →; luego a «Lo que se ahorró» y oprime Espacio en «No». Mira «Así sale». Regresa todo como estaba (← en «Letra», "
            + "Espacio en «Sí»), cobra una venta con un producto a mayoreo y mira su ticket.",
            "Cada opción se elige con → ← o con Espacio, queda marcada y arriba dice «Guardado a las …», sin tocar el ratón. Con la letra B, «Así "
            + "sale» se hace más ancho (64 por renglón); sin «Lo que se ahorró» cada renglón dice lo cobrado. El ticket del cobro trae los "
            + "nombres con mayúscula en cada palabra («Pluma Bic Azul»), «Ahorro por mayoreo» bajo el producto y ya no dice «Mayoreo desde …» "
            + "ni nada del IVA."),
    ];

    /// <summary>
    /// La primera tarea sin contestar después de <paramref name="desde"/> (-1: desde el principio), dando la vuelta; -1 si
    /// ya están todas. Es la que la franja de prueba enseña mientras se hace.
    /// </summary>
    public static int SinContestarDespuesDe(IReadOnlyDictionary<string, RespuestaTareaDto> respuestas, int desde)
    {
        var total = Tareas.Count;
        for (var k = 1; k <= total; k++)
        {
            var i = ((desde + k) % total + total) % total;
            if (respuestas.GetValueOrDefault(Tareas[i].Id)?.SalioBien is null)
                return i;
        }
        return -1;
    }

    /// <summary>
    /// «Siguiente» en la franja: la que sigue sin contestar (la que se saltó vuelve al dar la vuelta); si las demás ya
    /// están, la que sigue en orden; -1 si ya están todas.
    /// </summary>
    public static int Siguiente(IReadOnlyDictionary<string, RespuestaTareaDto> respuestas, int actual)
    {
        var siguiente = SinContestarDespuesDe(respuestas, actual);
        return siguiente == actual ? (actual + 1) % Tareas.Count : siguiente;
    }

    /// <summary>Las respuestas como documento: lo que se guarda en el escritorio para mandarlo.</summary>
    public static string Documento(RespuestasPruebaDto respuestas, DateTime ahora)
    {
        var t = new StringBuilder();
        t.AppendLine("# Respuestas de la prueba de Papelería POS");
        t.AppendLine();
        t.AppendLine($"- Quién probó: {(string.IsNullOrWhiteSpace(respuestas.Nombre) ? "(sin nombre)" : respuestas.Nombre.Trim())}");
        t.AppendLine($"- Fecha: {ahora:dd/MM/yyyy HH:mm}");
        t.AppendLine($"- Guía: versión {respuestas.Version}{(respuestas.Version == Version ? "" : $" (la de esta caja es la {Version})")}");
        var contestadas = Tareas.Count(x => respuestas.Tareas.GetValueOrDefault(x.Id)?.SalioBien is not null);
        var fallas = Tareas.Count(x => respuestas.Tareas.GetValueOrDefault(x.Id)?.SalioBien == false);
        t.AppendLine($"- Contestadas: {contestadas} de {Tareas.Count} · con problemas: {fallas}");
        foreach (var grupo in Tareas.GroupBy(x => x.Tema))
        {
            t.AppendLine();
            t.AppendLine($"## {grupo.Key}");
            foreach (var tarea in grupo)
            {
                var r = respuestas.Tareas.GetValueOrDefault(tarea.Id);
                var estado = r?.SalioBien switch { true => "Salió bien", false => "Algo falló", null => "Sin contestar" };
                t.AppendLine();
                t.AppendLine($"### {tarea.Hacer}");
                t.AppendLine($"- Debía pasar: {tarea.Esperado}");
                t.AppendLine($"- Resultado: **{estado}**");
                if (!string.IsNullOrWhiteSpace(r?.Nota))
                    t.AppendLine($"- Lo que vio: {r.Nota.Trim()}");
            }
        }
        if (!string.IsNullOrWhiteSpace(respuestas.Comentarios))
        {
            t.AppendLine();
            t.AppendLine("## Comentarios generales");
            t.AppendLine();
            t.AppendLine(respuestas.Comentarios.Trim());
        }
        return t.ToString();
    }
}
