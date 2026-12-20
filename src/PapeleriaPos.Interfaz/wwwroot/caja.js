// Teclas de la caja, iguales a las de eleventa. Se atrapan antes que el navegador (F5 no recarga, Ctrl+P no imprime,
// Ctrl+E no busca, Ctrl+D no guarda un marcador).
let pantalla = null;
let hayVentana = false;
// La ventana abierta es un panel a la derecha: el ticket y la barra de teclas siguen a la vista.
let hayPanel = false;
// Se ve una página (Productos, Inventario o Clientes) en lugar de la venta (entrega 8): la venta está oculta.
let hayPagina = false;
// El mostrador (Ctrl+M, entrega 13) está abierto con el cursor en el cuadro de captura (no al acomodar).
let hayMostrador = false;
// «Varios» (Ins, como en eleventa) está abierto con el cursor en el cuadro de captura: la cantidad y luego el código.
let hayVarios = false;
let escribiendo = null;

export function registrar(referencia) {
    pantalla = referencia;
    document.addEventListener('keydown', alPresionar, true);
    document.addEventListener('input', alEscribir, true);
    document.addEventListener('mouseover', alPasarMouse, true);
    document.addEventListener('mouseout', fotoAlSalir, true);
    document.addEventListener('mousedown', esconderFotoFlotante, true);
    document.addEventListener('click', alTocarFlecha, true);
    document.addEventListener('scroll', alRodar, true);
}

export function quitar() {
    document.removeEventListener('keydown', alPresionar, true);
    document.removeEventListener('input', alEscribir, true);
    document.removeEventListener('mouseover', alPasarMouse, true);
    document.removeEventListener('mouseout', fotoAlSalir, true);
    document.removeEventListener('mousedown', esconderFotoFlotante, true);
    document.removeEventListener('click', alTocarFlecha, true);
    document.removeEventListener('scroll', alRodar, true);
    esconderFotoFlotante();
    fotoFlotante?.remove();
    fotoFlotante = null;
    clearTimeout(escribiendo);
    clearInterval(rodando);
    clearTimeout(mandarMedidos);
    mandarMedidos = null;
    medidos = [];
    rodando = null;
    rafaga = null;
    rafagas = null;
    rafagaDeCaptura = null;
    dejarDeObservarLugar();
    hayPagina = false;
    hayMostrador = false;
    hayVarios = false;
    pantalla = null;
}

// «Más» de los tickets en espera: con muchos, sus flechas deslizan la lista al pasar el mouse (o un renglón con un
// clic) y se apagan al llegar a la orilla. La rueda del mouse también la recorre.
let rodando = null;

function alPasarFlecha(e) {
    const flecha = e.target.closest?.('.vn-menu-flecha');
    if (!flecha || rodando) return;
    const paso = Number(flecha.dataset.rodar) * 3;
    rodando = setInterval(() => {
        const lista = document.getElementById('lista-espera');
        if (!lista || !flecha.isConnected || !flecha.matches(':hover')) {
            clearInterval(rodando);
            rodando = null;
            return;
        }
        lista.scrollTop += paso;
    }, 16);
}

function alTocarFlecha(e) {
    const flecha = e.target.closest?.('.vn-menu-flecha');
    if (!flecha) return;
    document.getElementById('lista-espera')?.scrollBy({ top: Number(flecha.dataset.rodar) * 42, behavior: 'smooth' });
}

function alPasarMouse(e) {
    alPasarFlecha(e);
    fotoAlPasar(e);
}

function alRodar(e) {
    esconderFotoFlotante();
    alRodarLista(e);
}

// La foto en grande al pasar el mouse (2026-11-26, el dueño: «vistazo rápido»): la foto chica de la lista de la búsqueda y el nombre
// de un renglón del ticket llevan data-foto (su src) y data-foto-nombre; con el mouse encima un rato (FOTO_RETRASO_MS: pasar por
// encima no la hace parpadear) sale una sola, flotando junto al renglón (a su derecha o, si no cabe, a su izquierda, sin salirse de
// la pantalla), y se va al quitarlo, al oprimir el mouse o una tecla, o al rodar. No toma el mouse (pointer-events: none): el clic
// sigue siendo del renglón. Un solo escucha para todos, aquí: los renglones no llevan manejadores nuevos en cada pintado.
const FOTO_RETRASO_MS = 350;
const FOTO_MARGEN = 12;
// Lo que tiene data-foto bajo el mouse, el reloj que espera para enseñarla y el cuadro que la enseña (uno, en el body, fuera de Blazor).
let fotoBajo = null;
let fotoReloj = null;
let fotoFlotante = null;

function fotoAlPasar(e) {
    const con = e.target?.closest?.('[data-foto]') ?? null;
    if (con === fotoBajo) return;
    esconderFotoFlotante();
    if (!con?.dataset.foto) return;
    fotoBajo = con;
    fotoReloj = setTimeout(() => mostrarFotoFlotante(con), FOTO_RETRASO_MS);
}

function fotoAlSalir(e) {
    if (!fotoBajo) return;
    const hacia = e.relatedTarget;
    if (hacia && fotoBajo.contains(hacia)) return;
    esconderFotoFlotante();
}

function esconderFotoFlotante() {
    clearTimeout(fotoReloj);
    fotoReloj = null;
    fotoBajo = null;
    if (fotoFlotante) fotoFlotante.hidden = true;
}

async function pedirFotoGrande(con, img, nombre) {
    let grande = null;
    try {
        grande = await pantalla?.invokeMethodAsync('FotoGrande', con.dataset.fotoClave ?? '');
    } catch {
        grande = null;
    }
    // Mientras llegaba, el mouse se fue a otro lado.
    if (fotoBajo !== con || !con.isConnected) return;
    img.src = grande ?? con.getAttribute('src') ?? '';
    img.alt = '';
    nombre.textContent = con.dataset.fotoNombre ?? '';
    acomodarFotoFlotante(con);
}

function mostrarFotoFlotante(con) {
    fotoReloj = null;
    // Se fue mientras (la pantalla se pintó otra vez sin él) o ya no tiene foto.
    if (!con.isConnected || !con.dataset.foto) return;
    if (!fotoFlotante?.isConnected) {
        fotoFlotante = document.createElement('div');
        fotoFlotante.className = 'vn-foto-flotante';
        fotoFlotante.setAttribute('aria-hidden', 'true');
        fotoFlotante.append(document.createElement('img'), document.createElement('div'));
        document.body.append(fotoFlotante);
    }
    const [img, nombre] = fotoFlotante.children;
    // Las tarjetas de F2 llevan su miniatura chica (2026-12-02): la grande se pide aquí, a la venta, solo al pasar el mouse.
    if (con.dataset.foto === 'pedir') {
        pedirFotoGrande(con, img, nombre);
        return;
    }
    img.src = con.dataset.foto;
    img.alt = '';
    nombre.textContent = con.dataset.fotoNombre ?? '';
    acomodarFotoFlotante(con);
}

function acomodarFotoFlotante(con) {
    fotoFlotante.hidden = false;
    // Junto al renglón (el de la lista, el del ticket o la tarjeta de F2), centrada con él; cerca de la orilla, se acomoda.
    const junto = (con.closest('.vn-res, tr, [data-tarjeta]') ?? con).getBoundingClientRect();
    const { offsetWidth: ancho, offsetHeight: alto } = fotoFlotante;
    const anchoVentana = document.documentElement.clientWidth;
    const altoVentana = document.documentElement.clientHeight;
    let x = junto.right + FOTO_MARGEN;
    if (x + ancho > anchoVentana - FOTO_MARGEN) x = junto.left - FOTO_MARGEN - ancho;
    // Ni a un lado ni al otro (el renglón ocupa casi todo el ancho): a la derecha de lo que tiene el mouse, dentro de la pantalla.
    if (x < FOTO_MARGEN) x = Math.min(con.getBoundingClientRect().right + FOTO_MARGEN, anchoVentana - FOTO_MARGEN - ancho);
    const y = junto.top + junto.height / 2 - alto / 2;
    fotoFlotante.style.left = `${Math.max(FOTO_MARGEN, x)}px`;
    fotoFlotante.style.top = `${Math.max(FOTO_MARGEN, Math.min(y, altoVentana - FOTO_MARGEN - alto))}px`;
}

function alRodarLista(e) {
    const lista = e.target;
    if (!(lista instanceof HTMLElement) || lista.id !== 'lista-espera') return;
    const [arriba, abajo] = lista.parentElement.querySelectorAll('.vn-menu-flecha');
    arriba?.classList.toggle('apagada', lista.scrollTop <= 1);
    abajo?.classList.toggle('apagada', lista.scrollTop + lista.clientHeight >= lista.scrollHeight - 1);
}

// El cuadro de captura no avisa a .NET con cada carácter del lector: al Enter, el texto se lee y el cuadro se vacía aquí
// mismo, y el código va en una sola llamada. Así un escaneo nunca se pega al siguiente aunque lleguen sin pausa, y el
// lector no repinta la pantalla con cada carácter. Lo que se escribe a mano con letras se avisa en cuanto se teclea: la
// búsqueda va contra la copia de la caja y sale al momento (entrega 5, parte 3; antes se esperaban 150 ms y la red). Lo que
// llega en ráfaga (el lector, que termina con su Enter antes de parar) y lo que no trae letras (la cantidad de un rápido o
// de F11) se avisa al dejar de teclear.
function esCaptura(elemento) {
    return elemento instanceof HTMLInputElement && elemento.dataset.captura !== undefined;
}

// La hora (del teclado) de lo último que se escribió en el cuadro de captura.
let ultimaEscrita = -Infinity;

// La hora de la PC en que se oprimió una tecla (milisegundos desde 1970, con el reloj del sistema: el mismo que el del lector por
// puerto, LectorPorPuerto). El evento dice cuándo pasó (timeStamp, con el reloj de la página): si la página estaba ocupada y la
// atiende después, cuenta cuando se oprimió. Va con las teclas que esperan lo que el puerto ya leyó (el cobro, F6, «5*», + y −…):
// esperan solo lo que empezó a leer antes de ellas; lo que se escaneó después es del siguiente paso (segunda revisión del PR #142).
function horaDe(e) {
    const hace = performance.now() - e.timeStamp;
    return Date.now() - (hace > 0 && hace < 10000 ? hace : 0);
}

function alEscribir(e) {
    if (!pantalla || !esCaptura(e.target)) return;
    clearTimeout(escribiendo);
    const campo = e.target;
    const enRafaga = e.timeStamp - ultimaEscrita < RAFAGA_MS;
    ultimaEscrita = e.timeStamp;
    const avisar = () => pantalla?.invokeMethodAsync('Escribiendo', campo.value);
    if (!enRafaga && /\p{L}/u.test(campo.value)) avisar();
    else escribiendo = setTimeout(avisar, RAFAGA_MS);
}

// Lo que hay escrito en el cuadro de captura; nada si está vacío. Para cobrar: lo que no se le dio Enter no se queda afuera sin decirlo.
function loEscritoEnElCuadro() {
    const valor = document.querySelector('[data-captura]')?.value;
    return valor && valor.trim() !== '' ? valor : null;
}

export function leerCaptura() {
    return loEscritoEnElCuadro();
}

export function limpiarCaptura() {
    const campo = document.querySelector('[data-captura]');
    if (campo) campo.value = '';
}

// Con una ventana abierta solo se atrapan las teclas que no escriben en sus campos: Esc, las F y las Ctrl de la caja (la
// pantalla de venta decide qué hacen; con un panel, las de la barra siguen funcionando). Supr, las flechas, + y −, Enter
// y Alt+1 a Alt+6 son de la ventana. Con un panel a la derecha, también Ins y Ctrl+Q. Con «varios», el panel es el de Ins
// y su Enter en el cuadro de captura va a la pantalla (enterDeVarios): las tres cosas cambian juntas, en una sola llamada,
// para que ningún Enter del lector caiga entre una y otra.
export function ventanaAbierta(abierta, enPanel = false, varios = false) {
    hayVentana = abierta;
    hayPanel = abierta && enPanel;
    hayVarios = hayPanel && varios;
}

// Una página en lugar de la venta (entrega 8). Con algo encima de ella (el corte, la Configuración, la guía de la prueba),
// manda la ventana, como en la venta.
export function paginaAbierta(abierta) {
    hayPagina = abierta;
}

// El mostrador (Ctrl+M, entrega 13): el cursor se queda en el cuadro de captura, como en el prototipo, y lo escrito ahí es la
// cantidad. Las flechas eligen la pieza, Tab el exhibidor o la temporada, y Enter la agrega (en el verificador, la enseña).
// El Enter dice si llegó en ráfaga (el lector, más rápido que una persona): lo escaneado va al ticket como siempre, nunca
// como cantidad. Lo demás (escribir, Esc, las F) es como con cualquier panel.
export function mostradorAbierto(abierto) {
    hayMostrador = abierto;
}

function teclaDelMostrador(e, campo) {
    const tecla = e.key;
    const flecha = tecla === 'ArrowLeft' || tecla === 'ArrowRight' || tecla === 'ArrowUp' || tecla === 'ArrowDown';
    if (e.ctrlKey || e.altKey || e.metaKey || !(flecha || tecla === 'Enter' || tecla === 'Tab')) return false;
    e.preventDefault();
    e.stopPropagation();
    clearTimeout(escribiendo);
    const texto = campo.value;
    if (tecla === 'Enter') {
        const delLector = texto.length >= RAFAGA_MINIMO && e.timeStamp - ultimaEscrita < RAFAGA_MS;
        enterDeLaCaptura(campo, texto, e.timeStamp, delLector, horaDe(e));
    } else {
        pantalla.invokeMethodAsync('EnMostrador', tecla === 'Tab' && e.shiftKey ? 'Shift+Tab' : tecla, texto, null, false);
    }
    return true;
}

// «Varios» (Ins, como en eleventa; 2026-10-22): el cursor se queda en el cuadro de captura, como con el mostrador, y lo que
// se escribe ahí es la cantidad y luego el código. Su Enter se toma como el de un escaneo: el texto se lee y el cuadro se
// vacía al momento (un escaneo nunca se pega al siguiente), y va a la pantalla con su hora y si llegó en ráfaga (el lector:
// es el código, nunca la cantidad). Lo demás (escribir, Esc, las F, Ins) es como con cualquier panel.
function enterDeVarios(e, campo) {
    if (e.key !== 'Enter' || e.ctrlKey || e.altKey || e.metaKey) return false;
    e.preventDefault();
    e.stopPropagation();
    const texto = campo.value;
    const delLector = texto.length >= RAFAGA_MINIMO && e.timeStamp - ultimaEscrita < RAFAGA_MS;
    enterDeLaCaptura(campo, texto, e.timeStamp, delLector, horaDe(e));
    return true;
}

// El Enter del cuadro de captura, del teclado o del lector por puerto (escaneoExterno): lo escrito se lee y el cuadro se vacía aquí
// mismo (un escaneo nunca se pega al siguiente). Con el mostrador o «Varios» abiertos va a su panel, con su hora y si es del lector
// (es el código, nunca la cantidad); sin ventana, a la venta, también con la hora de la PC del Enter (cuando, horaDe; vacía si llegó
// por el puerto): «5*» espera solo lo que el puerto empezó a leer antes. Devuelve a dónde fue.
// leido: lo que tecleó el lector (su ráfaga, de RAFAGA_MINIMO caracteres o más) o lo que entregó el puerto. A la venta va si es del
// lector (delLector): eso nunca empieza un comando («/curp», 2026-10-31). Con «/…» escrito a mano antes (la lista de las acciones
// abierta), va solo lo leído, como código: lo escaneado entra al ticket y la lista se cierra. Un código del lector de teclado de menos
// de RAFAGA_MINIMO caracteres no se distingue de alguien que teclea rápido: después de «/» se toma como lo escrito.
function enterDeLaCaptura(campo, texto, hora, delLector, cuando = null, leido = null) {
    clearTimeout(escribiendo);
    campo.value = '';
    if (hayMostrador && hayPanel) {
        pantalla.invokeMethodAsync('EnMostrador', 'Enter', texto, hora, delLector);
        return 'mostrador';
    }
    if (hayVarios) {
        pantalla.invokeMethodAsync('EnVarios', texto, hora, delLector);
        return 'varios';
    }
    if (delLector && leido !== null && leido.trim() !== '' && texto.trimStart().startsWith('/') && texto.trim() !== leido.trim()) texto = leido;
    // Lo que se buscaba a mano («cuad») no se le pega al código. Un número delante se queda: puede ser la primera cifra del mismo lector.
    else if (delLector && leido !== null && leido.trim() !== '' && texto.trim() !== leido.trim() && yaEscritoQueNoSirve(texto, leido)) texto = leido;
    // Con la hora del Enter (el reloj de la página): se mide cuánto tarda en verse su línea (pintado, abajo).
    // Vacío también, con una familia desplegada (el cuadro se quedó sin lo buscado: Enter agrega el elegido) o con apartados (los agrega).
    if (texto.trim() !== '' || (!delLector && document.querySelector('[data-familia-abierta], [data-apartados]')))
        pantalla.invokeMethodAsync('Escaneado', texto, hora, cuando, delLector);
    return 'captura';
}

// El signo doble (dueño, 2026-11-29; docs/propuestas/cantidades-en-la-venta.md): con «5+», «2-», «40*» o «$20*» en el cuadro, el mismo
// signo otra vez es para el renglón elegido, sin Enter: se manda como su Enter («5++»). El primero solo avisa (la línea bajo el cuadro) y
// se corrige con Retroceso. Solo a mano y con el cursor al final (revisión del PR #254): dentro de una ráfaga del lector («12--345») es
// parte del código, y el segundo signo se escribe y espera RAFAGA_MS: si llega otra tecla (un escaneo que empieza con «+»), era el
// principio de un código y se queda escrito, entero.
const CON_SU_SIGNO = /^\s*\$?\s*[0-9.,]*[0-9][0-9.,]*\s*([+\-*])\s*$/;
let signoEnEspera = null;

function signoDoble(e, campo) {
    const tecla = e.key;
    if ((tecla !== '+' && tecla !== '-' && tecla !== '*') || e.ctrlKey || e.altKey || e.metaKey) return false;
    if (campo.selectionStart !== campo.value.length || campo.selectionEnd !== campo.value.length) return false;
    const signo = CON_SU_SIGNO.exec(campo.value);
    if (signo === null || signo[1] !== tecla) return false;
    // El primer signo y este, seguidos como los teclea el lector: es un código.
    const r = rafagaDeCaptura;
    if (r !== null && r.campo === campo && r.texto.length >= 2) return false;
    const esperado = campo.value.trimEnd() + tecla;
    const hora = e.timeStamp;
    const cuando = horaDe(e);
    clearTimeout(signoEnEspera);
    signoEnEspera = setTimeout(() => {
        signoEnEspera = null;
        if (hayVentana || campo.value.trimEnd() !== esperado) return;
        rafagaDeCaptura = null;
        enterDeLaCaptura(campo, esperado, hora, false, cuando);
    }, RAFAGA_MS);
    // El signo se escribe como cualquier tecla: si no llega nada más, se manda.
    return false;
}

function yaEscritoQueNoSirve(texto, leido) {
    const antes = texto.slice(0, Math.max(0, texto.length - leido.length));
    return antes.trim() !== '' && !/^\s*[0-9][0-9.,]*\s*\*\s*$/.test(antes) && !/^[0-9.,\s]*$/.test(antes);
}

// La ráfaga del lector de teclado en el cuadro de captura (como la del cobro, rafagaDelLector): lo que va tecleando, cada tecla a
// RAFAGA_MS o menos de la anterior. Al Enter dice si lo mandado es del lector y qué parte tecleó: «3*» a mano y luego el escaneo son
// tres de ese código, como siempre; «/» a mano y luego el escaneo (de RAFAGA_MINIMO caracteres o más) es el código, nunca un comando.
let rafagaDeCaptura = null;

function teclaEnLaCaptura(e, campo) {
    if (e.key === 'Enter') return;
    const hora = e.timeStamp;
    if (e.key.length === 1 && !e.ctrlKey && !e.altKey && !e.metaKey) {
        if (rafagaDeCaptura && rafagaDeCaptura.campo === campo && hora - rafagaDeCaptura.ultima <= RAFAGA_MS) {
            rafagaDeCaptura.texto += e.key;
            rafagaDeCaptura.ultima = hora;
        } else {
            rafagaDeCaptura = { campo, texto: e.key, ultima: hora };
        }
    } else if (e.key !== 'Shift') {
        // Borrar, las flechas: es de una persona.
        rafagaDeCaptura = null;
    }
}

// Lo que tecleó el lector si este Enter lo cierra (al menos RAFAGA_MINIMO caracteres seguidos y el Enter enseguida); si no, null.
function leidoEnLaCaptura(campo, hora) {
    const r = rafagaDeCaptura;
    rafagaDeCaptura = null;
    return r !== null && r.campo === campo && r.texto.length >= RAFAGA_MINIMO && hora - r.ultima <= RAFAGA_MS ? r.texto : null;
}

// En una página: Esc, las F y las Ctrl de la caja van a la pantalla, que decide (F1 a la venta, F3 y F4 a su página, Esc
// cierra lo abierto); así F5 no recarga ni Ctrl+P imprime. Las flechas, Enter y lo que se escribe son de la página: ↑ ↓ en
// su búsqueda recorren la lista, y en la lista o en las tarjetas pasan a la de al lado. Lo que se escribe fuera de un campo
// va a la búsqueda de la página (data-busca), en lugar de lo que había: así el lector, o quien empieza a escribir con el
// cursor en la lista, busca sin poner antes el cursor ahí. Nada de esto toca a la venta, que está oculta.
function teclaDePagina(e) {
    const tecla = e.key;
    const funcion = /^F([1-9]|1[0-2])$/.test(tecla);
    const ctrlCaja = e.ctrlKey && !e.altKey && /^[pedlbuqmsPEDLBUQMS]$/.test(tecla);
    // Alt+N: «Nuevo producto» en Productos (la barra de Productos, por revisar), solo si su botón está (quien tiene el permiso).
    const altN = e.altKey && !e.ctrlKey && !e.metaKey && (tecla === 'n' || tecla === 'N') && document.getElementById('nuevo-producto') !== null;
    // Alt+E: el «Interruptor con eleventa» (terminar el puente, sección 6), en las pantallas con su franja (data-interruptor). Como Alt+N, sin
    // Ctrl ni Meta: AltGr+E, que en Windows llega como Ctrl+Alt+E, sigue escribiendo su letra.
    const altE = e.altKey && !e.ctrlKey && !e.metaKey && (tecla === 'e' || tecla === 'E') && document.querySelector('[data-interruptor]') !== null;
    // F10 en un campo con data-f10 (el código de Inventario › «Agregar inventario», 2026-11-21): es del campo, que abre «Buscar por
    // nombre», como F10 «Buscar» en la venta. Sin la tecla del navegador, pero sin detenerla: le llega a la página (su @onkeydown).
    if (tecla === 'F10' && !e.ctrlKey && !e.altKey && e.target instanceof HTMLElement && e.target.dataset?.f10 !== undefined) {
        e.preventDefault();
        return;
    }
    // Ctrl+Supr en un campo con data-ctrl-supr (la cantidad de Inventario › Conteos del celular, 2026-12-10): es del campo, que quita el
    // producto (su @onkeydown). Sin la tecla del navegador, que borraba el número (el cursor lo deja seleccionado al llegar) y «Regresar»
    // lo traía vacío; pero sin detenerla: le llega a la página. Con Shift o Alt también, como la pantalla, que quita con Ctrl sin ver más.
    if (tecla === 'Delete' && e.ctrlKey && e.target instanceof HTMLElement && e.target.dataset?.ctrlSupr !== undefined) {
        e.preventDefault();
        return;
    }
    // Esc en un campo con data-esc (el nombre del departamento nuevo en la ficha, 2026-11-21): es del campo (cancela lo suyo), no
    // cierra la ficha ni la página.
    if (tecla === 'Escape' && e.target instanceof HTMLElement && e.target.dataset?.esc !== undefined) return;
    if (tecla === 'Escape' || funcion || ctrlCaja || altN || altE) {
        e.preventDefault();
        e.stopPropagation();
        // Con Shift, Ctrl+M es Ctrl+Shift+M: minimizar la caja (2026-11-21), no el mostrador.
        const nombre = altN ? 'Alt+N' : altE ? 'Alt+E' : ctrlCaja && e.shiftKey && (tecla === 'm' || tecla === 'M') ? 'Ctrl+Shift+M'
            : ctrlCaja ? 'Ctrl+' + tecla.toUpperCase() : tecla;
        pantalla.invokeMethodAsync('Tecla', nombre, null, horaDe(e));
        return;
    }
    const donde = e.target instanceof HTMLElement ? e.target : null;
    if ((tecla === 'ArrowUp' || tecla === 'ArrowDown') && donde?.matches('[data-busca]')) {
        // La página las atiende (su @onkeydown); que el cursor no brinque al principio o al final de lo escrito.
        e.preventDefault();
        return;
    }
    if (tecla.startsWith('Arrow') && !e.ctrlKey && !e.altKey && !e.shiftKey && moverEnLista(donde, tecla)) {
        e.preventDefault();
        return;
    }
    const control = donde instanceof HTMLButtonElement || donde instanceof HTMLInputElement || donde instanceof HTMLSelectElement
        || donde instanceof HTMLAnchorElement;
    if (tecla.length !== 1 || e.ctrlKey || e.altKey || e.metaKey || esEditable(donde) || (tecla === ' ' && control)) return;
    const busca = [...document.querySelectorAll('[data-busca]')].find(c => c.offsetParent !== null);
    if (!busca) return;
    e.preventDefault();
    busca.focus();
    busca.select();
    busca.setRangeText(tecla, busca.selectionStart ?? 0, busca.selectionEnd ?? 0, 'end');
    busca.dispatchEvent(new Event('input', { bubbles: true }));
}

// Las secciones de la ficha del producto (data-seccion en su details, 2026-11-21, el dueño): Enter en su título la abre sin cerrarla
// (el navegador la abre y la cierra; Espacio la sigue cerrando) y la ficha pone el cursor en su primer campo (su @onkeydown, que sí
// le llega). Enter en el último campo de una sección pasa al título de la siguiente, o a «Guardar» si ya no hay. El Enter del lector
// en una casilla de código (data-escaneo) no salta de sección, ni el de un botón (lo oprime).
const CAMPOS_DE_SECCION = 'input:not([disabled]):not([type=hidden]), select:not([disabled]), textarea:not([disabled])';
function enterEnUnaSeccion(e) {
    if (e.key !== 'Enter' || e.ctrlKey || e.altKey || e.metaKey || e.shiftKey) return false;
    const donde = e.target instanceof HTMLElement ? e.target : null;
    const seccion = donde?.closest('[data-seccion]');
    if (!seccion) return false;
    if (donde.matches('summary')) {
        e.preventDefault();
        seccion.open = true;
        return true;
    }
    if (!(donde instanceof HTMLInputElement || donde instanceof HTMLSelectElement) || donde.dataset.escaneo !== undefined) return false;
    const campos = [...seccion.querySelectorAll(CAMPOS_DE_SECCION)].filter(c => c.offsetParent !== null);
    if (campos[campos.length - 1] !== donde) return false;
    let siguiente = seccion.nextElementSibling;
    while (siguiente && !siguiente.matches('[data-seccion]')) siguiente = siguiente.nextElementSibling;
    const destino = siguiente?.querySelector('summary') ?? document.getElementById('ficha-guardar');
    if (!destino) return false;
    e.preventDefault();
    destino.focus();
    return true;
}

function esEditable(elemento) {
    if (elemento instanceof HTMLTextAreaElement || elemento instanceof HTMLSelectElement) return true;
    if (elemento instanceof HTMLInputElement)
        return !['button', 'checkbox', 'radio', 'submit', 'reset', 'file', 'image', 'range', 'color'].includes(elemento.type);
    return elemento?.isContentEditable === true;
}

// ↑ ↓ en una lista (data-lista) eligen el de arriba o el de abajo, como un clic; las flechas en las tarjetas del
// inventario (data-rejilla) pasan el cursor a la de al lado, arriba o abajo, y Enter la abre.
function moverEnLista(donde, tecla) {
    const renglon = donde?.closest('[data-lista] .vn-item');
    if (renglon && (tecla === 'ArrowUp' || tecla === 'ArrowDown')) {
        const renglones = [...renglon.closest('[data-lista]').querySelectorAll('.vn-item')];
        const otro = renglones[renglones.indexOf(renglon) + (tecla === 'ArrowDown' ? 1 : -1)];
        if (otro) {
            otro.focus();
            otro.click();
        }
        return true;
    }
    // ← → en las pestañas de la barra de Productos pasan el cursor a la de al lado (Enter o Espacio la abren).
    const pestana = donde?.closest('.vn-prod-barra [role="tab"]');
    if (pestana && (tecla === 'ArrowLeft' || tecla === 'ArrowRight')) {
        const pestanas = [...pestana.closest('[role="tablist"]').querySelectorAll('[role="tab"]')];
        pestanas[pestanas.indexOf(pestana) + (tecla === 'ArrowRight' ? 1 : -1)]?.focus();
        return true;
    }
    const tarjeta = donde?.closest('[data-rejilla] .vn-tarea');
    if (tarjeta) {
        const rejilla = tarjeta.closest('[data-rejilla]');
        const tarjetas = [...rejilla.querySelectorAll('.vn-tarea')];
        const columnas = getComputedStyle(rejilla).gridTemplateColumns.split(' ').filter(Boolean).length || 1;
        const paso = { ArrowLeft: -1, ArrowRight: 1, ArrowUp: -columnas, ArrowDown: columnas }[tecla] ?? 0;
        tarjetas[tarjetas.indexOf(tarjeta) + paso]?.focus();
        return true;
    }
    return false;
}

// El cobro (data-cobro: todo el panel del total, con «Pagó con», los montos y referencias de tarjeta, transferencia y
// crédito y el botón de cobrar; también el abono): el lector se reconoce por su ritmo, más rápido que una persona y con
// Enter al final (docs/propuesta-interfaz.md, «El cuadro de captura»). Si escribe ahí, lo que tecleó se quita del
// campo, su Enter no cobra (ni oprime el botón) y el código va a la captura: un escaneo nunca se toma como dinero ni se
// cobra sin él. Una persona no baja de unos 80 ms entre tecla y tecla ni con el teclado numérico; un lector USB teclea
// cada carácter en pocos milisegundos. El ritmo del lector de la tienda falta medirlo allá (docs/plan.md, paso 7): si
// no se reconoce, se ajustan RAFAGA_MS y RAFAGA_MINIMO (el cambio no lleva tope: lo decidió el dueño el 2026-10-14).
// RAFAGA_MS también dice, en el cuadro de captura, qué se escribe en ráfaga y no busca hasta que se deja de teclear.
const RAFAGA_MS = 50;
// Menos caracteres no se distinguen de alguien que teclea rápido «200» y Enter.
const RAFAGA_MINIMO = 4;
// La ráfaga en curso: dónde se teclea, lo que tenía antes de empezar, lo que va tecleando y la hora de la última tecla.
let rafaga = null;

// Un campo o un botón marcado, o lo que esté dentro de algo marcado (el panel del total).
function esDelCobro(elemento) {
    return elemento instanceof HTMLElement && elemento.closest('[data-cobro]') !== null;
}

// Los campos de números de las páginas (data-rafaga: «Cuántos llegaron» y el costo de «Agregar inventario», revisión del PR
// #138) se cuidan igual que el cobro: lo que el lector teclea ahí se quita, su Enter no guarda y el código va a la página que
// los tiene (rafagasDe), que lo toma como el siguiente. Lo tecleado a mano, o lo de menos de RAFAGA_MINIMO caracteres, sigue
// siendo un número.
let rafagas = null;

export function rafagasDe(pagina) {
    rafagas = pagina;
    rafaga = null;
}

function esDeRafaga(elemento) {
    return elemento instanceof HTMLInputElement && elemento.dataset.rafaga !== undefined;
}

// Los campos de un número que se guarda con Enter (data-numero: lo contado en el conteo del día y en la temporada, el monto de una
// entrada o salida de efectivo, 2026-10-28; el precio de Ctrl+E, «Cuánto» de Ctrl+D, el precio y la cantidad del artículo común, el
// precio de la alta rápida, las cantidades y los importes de las compras, los precios de la temporada, lo de las promociones y
// «Cambiar precios», 2026-11-09): lo que el lector de teclado teclea ahí se quita y su Enter no guarda; el código no va a ningún lado
// y se dice arriba. Antes se guardaba un conteo, o una entrada de efectivo, de 7,501,234,567,890. Lo tecleado a mano, o lo de menos
// de RAFAGA_MINIMO caracteres, sigue siendo un número (con su punto o su «%»). El fondo al abrir el turno no tiene caja.js:
// lo cuida corte.js.
function esDeNumero(elemento) {
    return elemento instanceof HTMLInputElement && elemento.dataset.numero !== undefined;
}

// Donde no van códigos (data-sin-codigos, 2026-11-26, el dueño: «en la descripción de un producto agrega el reconocimiento de código de
// barras donde no van, por ejemplo la cantidad»): en el campo marcado, o en todos los de lo marcado (la ficha del producto, sus
// renglones de variantes y de cajas), salvo los de códigos (data-escaneo, data-busca) y las casillas. Lo que el lector de teclado
// teclea ahí (su ráfaga, como en el cobro) se quita, su Enter no hace lo de ese campo y el código va al campo de códigos de lo marcado
// (aLosCodigos): antes, una cantidad, un precio o la marca se quedaban con 7501234567890.
function esSinCodigos(elemento) {
    return elemento instanceof HTMLInputElement && elemento.type !== 'checkbox' && elemento.type !== 'radio' && !esParaCodigos(elemento)
        && elemento.closest('[data-sin-codigos]') !== null;
}

// El campo de códigos de lo marcado con data-sin-codigos más cercano al campo: el primero a la vista (y que se puede escribir) que sea
// de ese mismo grupo, no de uno de adentro. En la ficha de una pieza, su «Código de barras» (también desde el mayoreo); en el renglón de
// una variante, el suyo; en el de una caja, el de la caja. Con varias variantes, lo de arriba (la marca, el nombre) no tiene uno solo: no
// va a ninguno. Si ese grupo no tiene, el de afuera; sin ninguno, null.
function codigosDe(campo) {
    for (let grupo = campo.closest('[data-sin-codigos]'); grupo; grupo = grupo.parentElement?.closest('[data-sin-codigos]') ?? null) {
        const destino = [...grupo.querySelectorAll('[data-escaneo]')]
            .find(c => c instanceof HTMLInputElement && !c.disabled && seVe(c) && c.closest('[data-sin-codigos]') === grupo);
        if (destino) return destino;
    }
    return null;
}

// El código que se leyó en un campo donde no van (esSinCodigos), ya quitado de ahí: al campo de códigos (codigosDe), sin quitarle el
// cursor al campo donde se estaba escribiendo ni darle su Enter (en la ficha, el del código pasaría al nombre). Uno de varios
// (data-escaneo="varios") se agrega al final, si no lo tenía ya. Si es de otro producto, lo dice la ficha al guardar, como cuando se
// escanea en el código. Se dice arriba qué pasó. Devuelve a dónde fue, como entregarDelPuerto.
function aLosCodigos(campo, codigo) {
    const nombre = nombreDelCampo(campo) || 'ese campo';
    const destino = codigosDe(campo);
    if (!destino) {
        avisarDelLector(`Eso fue ${codigoDicho(codigo)}: no va en «${nombre}», no se escribió.`);
        return `sin-codigos:${nombre}`;
    }
    const donde = nombreDelCampo(destino) || 'el código';
    const tenia = (destino.value ?? '').split(/[\s,]+/).filter(c => c !== '');
    if (tenia.some(c => c.toLowerCase() === codigo.toLowerCase())) {
        avisarDelLector(`Eso fue ${codigoDicho(codigo)}: no va en «${nombre}», y ya estaba en «${donde}».`);
        return `ya-estaba:${donde}`;
    }
    destino.value = conElCodigo(destino, codigo);
    destino.dispatchEvent(new Event('input', { bubbles: true }));
    destino.dispatchEvent(new Event('change', { bubbles: true }));
    avisarDelLector(`Eso fue ${codigoDicho(codigo)}: no va en «${nombre}». Se puso en «${donde}».`);
    return `codigos:${donde}`;
}

// El campo donde no van códigos vuelve a lo que tenía, y .NET se entera por su @bind (el de oninput y el de onchange).
function regresarloComoEstaba(campo, antes) {
    campo.value = antes;
    campo.dispatchEvent(new Event('input', { bubbles: true }));
    campo.dispatchEvent(new Event('change', { bubbles: true }));
}

// Un botón, un enlace o una lista con una ventana o un panel abierto (el trámite y «Servicios», revisión de servicios/curp, 2026-10-31;
// también los de antes): el Enter del lector de teclado no lo oprime. Su código va a donde lo pondría el lector por puerto
// (entregarDelPuerto): al campo para códigos de lo de encima si tiene uno solo, y si no se dice arriba que no hay dónde escribirlo.
// Antes, un escaneo con el cursor en «Imprimir» imprimía la CURP y la cobraba, en «Servicios» abría el trámite, y el código se perdía
// sin aviso. Lo del cobro (data-cobro) sigue yendo al ticket, como siempre.
function esBotonConVentana(elemento) {
    return hayVentana && (elemento instanceof HTMLButtonElement || elemento instanceof HTMLAnchorElement || elemento instanceof HTMLSelectElement
        || esTarjeta(elemento));
}

// Una tarjeta de F2 (data-tarjeta, revisión de #155): se elige con el teclado. Para el lector es como un botón: su Enter no la agrega.
function esTarjeta(elemento) {
    return elemento instanceof HTMLElement && elemento.dataset?.tarjeta !== undefined;
}

// Cada tecla en el cobro (o en un campo de números de una página, o en un botón con una ventana abierta). Devuelve true si era el Enter
// de una ráfaga del lector: ya se mandó a la captura (o a la página, o a donde iría la del lector por puerto).
// La hora es la del teclado (timeStamp), no la de atenderla: si la página estuvo ocupada, lo que tecleó una persona no
// se junta en una ráfaga.
// El nombre del ticket que se acaba de poner en espera (F6, data-nombre-espera, 2026-11-22): lo que se teclea a mano es el nombre; lo que
// teclea el lector (su ráfaga) se quita de ahí y va al cuadro de captura, como el código del siguiente cliente. Salir del campo deja el
// nombre (lo hace la pantalla).
function esNombreDeEspera(elemento) {
    return elemento instanceof HTMLInputElement && elemento.dataset.nombreEspera !== undefined;
}

function rafagaDelLector(e) {
    const donde = e.target;
    if (!esDeRafaga(donde) && !esDelCobro(donde) && !esDeNumero(donde) && !esBotonConVentana(donde) && !esNombreDeEspera(donde) && !esSinCodigos(donde)) {
        rafaga = null;
        return false;
    }
    const hora = e.timeStamp;
    if (e.key === 'Enter') {
        const r = rafaga;
        rafaga = null;
        if (!r || r.donde !== donde || r.texto.length < RAFAGA_MINIMO || hora - r.ultima > RAFAGA_MS) return false;
        e.preventDefault();
        e.stopPropagation();
        if (esNombreDeEspera(donde)) {
            donde.value = r.antes;
            donde.dispatchEvent(new Event('input', { bubbles: true }));
            const captura = document.querySelector('[data-captura]');
            if (captura) enLaCaptura(captura, r.texto, hora);
            return true;
        }
        // Antes que data-numero: un número de la ficha (el precio, «¿Cuántas hay?») manda el código a sus códigos.
        if (esSinCodigos(donde) && !esDeRafaga(donde) && !esDelCobro(donde)) {
            regresarloComoEstaba(donde, r.antes);
            aLosCodigos(donde, r.texto);
            return true;
        }
        if (esDeNumero(donde)) {
            // El campo vuelve a lo que tenía (y .NET se entera por su @bind); su Enter no guarda.
            donde.value = r.antes;
            donde.dispatchEvent(new Event('input', { bubbles: true }));
            avisarDelLector(`Se leyó ${loLeido(r.texto)} con el cursor en «${nombreDelCampo(donde) || 'un número'}»: un código no es una cantidad, no se escribió ni se guardó.`);
            return true;
        }
        if (!esDeRafaga(donde) && !esDelCobro(donde)) {
            // Un botón con una ventana encima: no se oprime; el código va como el del lector por puerto.
            entregarDelPuerto(r.texto);
            return true;
        }
        rafagaEnCampo(donde, r.texto, r.antes, hora);
        return true;
    }
    if (e.key.length === 1 && !e.ctrlKey && !e.altKey && !e.metaKey) {
        const seguida = rafaga && rafaga.donde === donde && hora - rafaga.ultima <= RAFAGA_MS;
        if (seguida) {
            rafaga.texto += e.key;
            rafaga.ultima = hora;
        } else {
            rafaga = { donde, antes: donde instanceof HTMLInputElement ? donde.value : '', texto: e.key, ultima: hora };
        }
        // En una lista de los paneles de «Servicios» y del trámite (data-solo-flechas: la de impresoras), escribir elegiría otra opción y la
        // primera tecla del lector no se distingue de una persona: ahí nada de lo tecleado elige (con las flechas sí). Segunda revisión de
        // servicios/curp: el código cambiaba la impresora; tercera: solo ahí, donde se escanea lo del siguiente cliente con el panel
        // abierto; también la de la impresora en Cotizar y en las copias del panel de F2 (revisión de #155). Las demás listas (Descuento,
        // Abonar, F2, la Configuración…) eligen al teclear, como siempre. En un botón, un espacio
        // seguido (del lector) no lo oprime.
        const listaSoloConFlechas = donde instanceof HTMLSelectElement && donde.closest('[data-solo-flechas]') !== null;
        if (esBotonConVentana(donde) && (listaSoloConFlechas || (seguida && e.key === ' '))) e.preventDefault();
    } else if (e.key !== 'Shift') {
        // Las mayúsculas del lector llegan con Shift; cualquier otra tecla (borrar, flechas) es de una persona.
        rafaga = null;
    }
    return false;
}

// El código de una ráfaga del lector en el cobro o en un campo de números (data-rafaga), o el del lector por puerto con el cursor
// ahí (escaneoExterno): nunca es dinero ni cantidad. Devuelve a dónde fue.
function rafagaEnCampo(donde, codigo, antes, hora) {
    if (esDeRafaga(donde)) {
        // El campo vuelve a lo que tenía y la página lo pone igual de su lado con lo que se le manda (no con un input, que
        // podría llegarle después del código); el código es el siguiente producto, nunca la cantidad ni el costo.
        donde.value = antes;
        rafagas?.invokeMethodAsync('RafagaEnCampo', codigo, donde.id, antes);
        const nombre = nombreDelCampo(donde);
        return !rafagas ? 'sin-pagina' : nombre ? `numeros:${nombre}` : 'numeros';
    }
    // Un campo vuelve a lo que tenía (lo que se tecleó antes a mano se queda) y .NET se entera por su @bind; un botón no tiene
    // qué devolver. Del lector por puerto no se tecleó nada: el campo ya está como estaba.
    if (donde instanceof HTMLInputElement && donde.value !== antes) {
        donde.value = antes;
        donde.dispatchEvent(new Event('input', { bubbles: true }));
    }
    pantalla.invokeMethodAsync('EscaneoEnPago', codigo, hora);
    return 'cobro';
}

// La venta sin ventana: lo que se escribe con el cursor fuera de un campo (un clic en un hueco o en un aviso, Tab a un botón) va al cuadro
// de captura, como en las páginas a su búsqueda (teclaDePagina): el escaneo del lector de teclado se perdía sin aviso, y su Enter oprimía
// el botón. + y − se quedan: cambian la cantidad del renglón. El cobro tiene lo suyo (rafagaDelLector).
function alCuadroDeCaptura(e) {
    const tecla = e.key;
    if (tecla.length !== 1 || e.ctrlKey || e.altKey || e.metaKey || tecla === '+' || tecla === '-') return false;
    const donde = e.target instanceof HTMLElement ? e.target : null;
    const control = donde instanceof HTMLButtonElement || donde instanceof HTMLAnchorElement;
    if (esEditable(donde) || esDelCobro(donde) || (tecla === ' ' && control)) return false;
    const captura = document.querySelector('[data-captura]');
    if (!captura) return false;
    e.preventDefault();
    captura.focus();
    captura.setRangeText(tecla, captura.selectionStart ?? captura.value.length, captura.selectionEnd ?? captura.value.length, 'end');
    captura.dispatchEvent(new Event('input', { bubbles: true }));
    teclaEnLaCaptura(e, captura);
    return true;
}

function alPresionar(e) {
    if (!pantalla) return;
    // Con el PIN de quien entró a la vista, las teclas son suyas (teclaDelPin, antes que esto): nada va a la venta ni a su página.
    if (veloDelPin()) return;
    if (teclaDeLosAvisos(e)) return;
    if (teclaDeLaRevisionAMano(e)) return;
    quitarAvisoDelLectorConLaTecla(e);
    esconderFotoFlotante();
    const tecla = e.key;
    const campo = e.target instanceof HTMLInputElement ? e.target : null;
    if (rafagaDelLector(e)) return;
    // Esc con la foto en grande abierta (Ctrl+Espacio, 2026-11-26): solo la cierra; lo escrito en el cuadro y la lista se quedan.
    if (tecla === 'Escape' && !hayVentana && !hayPagina && document.getElementById('foto-grande')) {
        e.preventDefault();
        e.stopPropagation();
        pantalla.invokeMethodAsync('Tecla', 'Escape-foto', null, horaDe(e));
        return;
    }
    // Esc con el vistazo de una impresión abierto (F2, Ctrl+Espacio en una tarjeta, 2026-11-28): solo lo cierra, con el clic que lo
    // cierra (el cursor vuelve a su tarjeta); F2 se queda abierto.
    if (tecla === 'Escape' && hayVentana) {
        const vistazo = document.getElementById('imp-vistazo');
        if (vistazo) {
            e.preventDefault();
            e.stopPropagation();
            vistazo.click();
            return;
        }
    }
    // Esc en una tarjeta de F2 con su desglose abierto (→, 2026-12-02; revisión del PR #311): solo lo regresa, con el clic de su flecha;
    // F2 se queda abierto.
    if (tecla === 'Escape' && hayVentana && esTarjeta(e.target)) {
        const conFicha = e.target.closest('.desglosada');
        const flecha = conFicha?.id?.startsWith('imp-') ? document.getElementById('imp-desglose-' + conFicha.id.slice(4)) : null;
        if (flecha) {
            e.preventDefault();
            e.stopPropagation();
            flecha.click();
            return;
        }
    }
    // Esc dentro de un subpanel de F2 (Servicio, Papel o Cambiar precio): solo regresa a las tarjetas, con el clic de su «Volver»;
    // F2 se queda abierto.
    if (tecla === 'Escape' && hayVentana) {
        const volver = document.getElementById('imp-servicio-volver')
            || document.getElementById('imp-papel-volver')
            || document.getElementById('imp-precio-regresar');
        if (volver) {
            e.preventDefault();
            e.stopPropagation();
            volver.click();
            return;
        }
    }
    // Tab dentro de una ventana modal (.fondo-ventana): no deja que el cursor se vaya detrás de ella (A1-07).
    if (tecla === 'Tab') {
        const modales = document.querySelectorAll('.fondo-ventana .ventana');
        if (modales.length > 0) {
            const modal = modales[modales.length - 1];
            const enfocables = [...modal.querySelectorAll('a[href], button:not([disabled]), input:not([disabled]):not([type="hidden"]), select:not([disabled]), textarea:not([disabled]), [tabindex]:not([tabindex="-1"])')]
                .filter(el => el.offsetParent !== null || el === document.activeElement);
            if (enfocables.length === 0) {
                e.preventDefault();
                return;
            }
            const primero = enfocables[0];
            const ultimo = enfocables[enfocables.length - 1];
            const activo = document.activeElement;
            if (!modal.contains(activo)) {
                e.preventDefault();
                (e.shiftKey ? ultimo : primero).focus();
                return;
            }
            if (e.shiftKey && activo === primero) {
                e.preventDefault();
                ultimo.focus();
                return;
            }
            if (!e.shiftKey && activo === ultimo) {
                e.preventDefault();
                primero.focus();
                return;
            }
        }
    }
    if (enterEnUnaSeccion(e)) return;
    // En una tarjeta de F2, Espacio la elige y las flechas pasan a otra (lo hace la pantalla): que no muevan lo de atrás.
    if (hayVentana && esTarjeta(e.target) && (tecla === ' ' || tecla === 'ArrowUp' || tecla === 'ArrowDown')) e.preventDefault();
    // Esc con el recuadro del chip de eleventa abierto: se cierra él, como al tocar afuera, y lo de abajo se queda como estaba.
    if (tecla === 'Escape' && !hayVentana) {
        const fondo = document.querySelector('.vn-puente .vn-fondo-menu');
        if (fondo) {
            e.preventDefault();
            e.stopPropagation();
            fondo.click();
            return;
        }
    }
    if (hayPagina && !hayVentana) {
        teclaDePagina(e);
        return;
    }
    if (!hayVentana && alCuadroDeCaptura(e)) return;
    if (hayMostrador && hayPanel && esCaptura(campo) && teclaDelMostrador(e, campo)) return;
    if (hayVarios && esCaptura(campo) && enterDeVarios(e, campo)) return;
    if (esCaptura(campo)) teclaEnLaCaptura(e, campo);

    // Elegir varios de la lista (2026-11-07): Ctrl+Enter aparta lo elegido sin cerrarla ni vaciar el cuadro; Supr, con apartados y el
    // cursor al final de lo escrito, quita el último. Con la familia desplegada y buscando dentro de ella (.vn-res-filtro), Ctrl+Enter sí
    // vacía el cuadro, al instante, para escribir el siguiente (2026-12-10); si no había qué apartar, el servidor lo regresa.
    if (!hayVentana && esCaptura(campo) && document.querySelector('[data-familias], [data-apartados]')) {
        const alFinalDelCuadro = campo.selectionStart === campo.value.length && campo.selectionEnd === campo.value.length;
        const apartar = tecla === 'Enter' && e.ctrlKey && !e.altKey && !e.shiftKey;
        const quitar = tecla === 'Delete' && !e.ctrlKey && !e.altKey && alFinalDelCuadro && document.querySelector('[data-apartados]') !== null;
        if (apartar || quitar) {
            e.preventDefault();
            e.stopPropagation();
            clearTimeout(escribiendo);
            pantalla.invokeMethodAsync('Tecla', apartar ? 'Ctrl+Enter' : 'Delete-apartado', campo.value, horaDe(e));
            if (apartar && document.querySelector('.vn-res-filtro')) campo.value = '';
            return;
        }
    }
    if (!hayVentana && esCaptura(campo)) signoDoble(e, campo);
    if (tecla === 'Enter' && (!hayVentana || hayPanel) && esCaptura(campo)) {
        e.preventDefault();
        e.stopPropagation();
        const leido = leidoEnLaCaptura(campo, e.timeStamp);
        enterDeLaCaptura(campo, campo.value, e.timeStamp, leido !== null, horaDe(e), leido);
        return;
    }
    // Enter en «Pagó con» (o en el monto o la referencia de otra forma; data-cobrar), sin ventana: cobra, como F12 ahí. Va a la
    // pantalla con su hora, para que el cobro espere solo lo que el lector por puerto empezó a leer antes de él: el primer producto
    // del siguiente cliente, escaneado enseguida, no entra al ticket que se cobra (segunda revisión del PR #142). Sin caja.js lo
    // atiende el campo (su @onkeydown), sin hora. La nota del ticket también es del cobro, pero su Enter la deja: no lleva data-cobrar.
    if (tecla === 'Enter' && !hayVentana && campo !== null && campo.dataset.cobrar !== undefined) {
        e.preventDefault();
        e.stopPropagation();
        pantalla.invokeMethodAsync('Tecla', 'Enter-cobro', loEscritoEnElCuadro(), horaDe(e));
        return;
    }
    const enCodigo = esCaptura(campo);
    const enPago = campo !== null && campo.dataset.pago !== undefined;
    const vacio = campo === null || campo.value === '';
    // Los rápidos: Alt+1 a Alt+6.
    const rapido = e.altKey && !e.ctrlKey && /^[1-6]$/.test(tecla);
    const ctrlP = e.ctrlKey && (tecla === 'p' || tecla === 'P');
    const ctrlE = e.ctrlKey && (tecla === 'e' || tecla === 'E');
    const ctrlD = e.ctrlKey && (tecla === 'd' || tecla === 'D');
    const ctrlL = e.ctrlKey && (tecla === 'l' || tecla === 'L');
    const ctrlB = e.ctrlKey && (tecla === 'b' || tecla === 'B');
    // Ctrl+H: «Ventas del día» (2026-11-26; en el navegador sería el historial).
    const ctrlH = e.ctrlKey && !e.altKey && !e.shiftKey && (tecla === 'h' || tecla === 'H');
    // Ctrl+M: el mostrador y la temporada (entrega 13).
    const ctrlM = e.ctrlKey && !e.shiftKey && (tecla === 'm' || tecla === 'M');
    // Ctrl+Shift+M: minimizar la caja de Windows (2026-11-21; la ventana no tiene barra de título). En el navegador no hace nada.
    const ctrlShiftM = e.ctrlKey && e.shiftKey && !e.altKey && (tecla === 'm' || tecla === 'M');
    // Ctrl+U: cambiar de usuario (en el navegador sería ver el código de la página).
    const ctrlU = e.ctrlKey && (tecla === 'u' || tecla === 'U');
    // Ctrl+S: «Salir» (2026-11-20; en el navegador sería «Guardar como»: se cancela aquí, y en la caja de Windows el WebView ya no
    // tiene las teclas del navegador).
    const ctrlS = e.ctrlKey && !e.altKey && (tecla === 's' || tecla === 'S');
    // Ctrl+I: imprimir el ticket que se ofrece al cobrar (Configuración › Ticket › «Al cobrar»: «Ofrecerlo»). Sin ventana,
    // como los rápidos: el ticket que se ofrece está en el panel del total.
    const ctrlI = e.ctrlKey && !e.altKey && (tecla === 'i' || tecla === 'I');
    // Ctrl+K con un trámite abierto: la CURP otra vez al portapapeles (2026-12-08). Solo con una ventana: sin ella no hace nada.
    const ctrlK = hayVentana && e.ctrlKey && !e.altKey && !e.shiftKey && (tecla === 'k' || tecla === 'K');
    // En el cobro, sin el ratón (2026-11-21): Alt+T tarjeta, Alt+R transferencia, Alt+C crédito o saldo a favor y Alt+S vende sin imprimir
    // el ticket (como F2 desde el 2026-11-22). Solo sin ventana y con el cursor en el cobro (después de F12): fuera de él, Alt sigue como siempre.
    const altCobro = !hayVentana && e.altKey && !e.ctrlKey && !e.metaKey && /^[trcsTRCS]$/.test(tecla) && esDelCobro(e.target);
    // Ctrl+Espacio: la foto del renglón elegido en grande (2026-11-26; Espacio solo se escribe en el cuadro). Sin ventana; lo escrito en
    // el cuadro se queda (la lista de la búsqueda sigue abierta).
    const ctrlEspacio = !hayVentana && e.ctrlKey && !e.altKey && !e.metaKey && !e.shiftKey && tecla === ' ';
    const funcion = /^F([1-9]|1[0-2])$/.test(tecla);

    // Ctrl+Q: cotizar a una tecla. Sin ventana, el selector de archivos se abre aquí mismo, desde la tecla. Con un panel
    // abierto lo decide la pantalla de venta: si el panel se deja, abre el selector enseguida (al elegir el PDF, el panel
    // cambia al de cotizar); si espera su Enter (artículo común, descuento…) o una autorización, lo dice.
    if (e.ctrlKey && (tecla === 'q' || tecla === 'Q')) {
        e.preventDefault();
        e.stopPropagation();
        if (!hayVentana) document.getElementById('pdf-cotizar')?.click();
        else if (hayPanel) pantalla.invokeMethodAsync('Tecla', 'Ctrl+Q', null, horaDe(e));
        return;
    }

    // La lista con familias: → despliega la elegida (solo con el cursor al final del texto, para no estorbar al
    // corregir), ← y Esc la cierran y Tab despliega por otra cosa. Sin la lista, hacen lo de siempre.
    const lista = !hayVentana && esCaptura(campo) ? document.querySelector('[data-familias]') : null;
    if (lista && !e.ctrlKey && !e.altKey) {
        // Desplegada aunque lo escrito dentro de ella no deje ningún valor a la vista.
        const abierta = lista.querySelector('.vn-res-valor') !== null || lista.dataset.familiaAbierta !== undefined;
        const alFinal = campo.selectionStart === campo.value.length && campo.selectionEnd === campo.value.length;
        const familia = tecla === 'ArrowRight' && alFinal && !e.shiftKey ? 'ArrowRight'
            : tecla === 'ArrowLeft' && abierta && !e.shiftKey ? 'ArrowLeft'
                : tecla === 'Tab' ? (e.shiftKey ? 'Shift+Tab' : 'Tab')
                    : tecla === 'Escape' && abierta ? 'Escape-familia'
                        : null;
        if (familia) {
            e.preventDefault();
            e.stopPropagation();
            pantalla.invokeMethodAsync('Tecla', familia, campo.value, horaDe(e));
            return;
        }
    }

    let atrapar;
    if (hayVentana) {
        atrapar = tecla === 'Escape' || funcion || ctrlP || ctrlE || ctrlD || ctrlL || ctrlB || ctrlH || ctrlM || ctrlShiftM || ctrlU || ctrlS || ctrlK || (hayPanel && tecla === 'Insert');
    } else {
        atrapar = funcion || ctrlP || ctrlE || ctrlD || ctrlL || ctrlB || ctrlH || ctrlM || ctrlShiftM || ctrlU || ctrlS || ctrlI || rapido || altCobro || ctrlEspacio || tecla === 'Escape' || tecla === 'Insert'
            || (tecla === 'Delete' && vacio && !enPago)
            || ((tecla === 'ArrowUp' || tecla === 'ArrowDown') && (campo === null || enCodigo))
            || ((tecla === 'PageUp' || tecla === 'PageDown') && enCodigo && document.querySelector('.vn-resultados') !== null)
            || ((tecla === '+' || tecla === '-') && vacio && (campo === null || enCodigo));
    }
    if (!atrapar) return;

    e.preventDefault();
    e.stopPropagation();
    // Con lo que hay en el cuadro de captura (no está enlazado): «20» y Alt+1, las piezas y F11, o «5» e Ins («Varios»).
    // Lo que usa ese texto (un rápido, F11, Esc, Ins) vacía el cuadro aquí mismo, para que la tecla siguiente no lo vuelva a
    // usar; con Ins, además, lo que el lector teclee enseguida empieza en el cuadro vacío y no se pega a lo de antes.
    let texto = null;
    if (esCaptura(campo)) {
        clearTimeout(escribiendo);
        texto = campo.value;
        if (rapido || tecla === 'Escape' || tecla === 'Insert' || (tecla === 'F11' && texto !== '')) campo.value = '';
    } else if (tecla === 'F12' && !hayVentana) {
        // Con el cursor en otro lado (un clic en un hueco o en «Pagó con»), lo que se quedó escrito en el cuadro también cuenta.
        texto = loEscritoEnElCuadro();
    }
    let nombre = ctrlP ? 'Ctrl+P' : ctrlE ? 'Ctrl+E' : ctrlD ? 'Ctrl+D' : ctrlL ? 'Ctrl+L' : ctrlB ? 'Ctrl+B' : ctrlH ? 'Ctrl+H' : ctrlM ? 'Ctrl+M' : ctrlShiftM ? 'Ctrl+Shift+M' : ctrlU ? 'Ctrl+U' : ctrlS ? 'Ctrl+S'
        : ctrlI ? 'Ctrl+I' : ctrlK ? 'Ctrl+K' : ctrlEspacio ? 'Ctrl+Espacio' : rapido ? 'Alt+' + tecla : altCobro ? 'Alt+' + tecla.toUpperCase() : tecla;
    // F12: el cursor pasa a «Pagó con» aquí mismo, sin esperar la vuelta a .NET, para que lo que se teclee enseguida
    // (lo que dio el cliente) caiga ahí y no en el cuadro de captura. .NET sabe que ya se movió.
    if (tecla === 'F12' && !hayVentana && !enPago) {
        const pago = document.getElementById('pago-nuevo');
        if (pago) {
            pago.focus();
            pago.select();
            nombre = 'F12-pago';
        }
    }
    // F4 con el cursor en el cobro («Pagó con», sus montos, su botón): la nota del ticket, como en eleventa (2026-10-22). Solo sin
    // ventana: el panel del abono también es data-cobro, y ahí F4 sigue siendo Inventario, como en lo demás de la venta
    // (revisión del PR #133).
    if (tecla === 'F4' && !hayVentana && esDelCobro(e.target)) nombre = 'F4-cobro';
    // Mayús+↑ ↓ con la lista de familias (la lista completa del modo compacto, docs/propuestas/variantes-compactas-lista-completa.md):
    // la venta decide si abren la lista completa, regresan a las fichitas o son ↑ ↓, como antes. Va por aquí, el camino de ↑ ↓, que
    // ya dejó de esperar el «Escribiendo» pendiente; no por el bloque de las familias, que no lo detiene.
    if ((tecla === 'ArrowUp' || tecla === 'ArrowDown') && e.shiftKey && !e.ctrlKey && !e.altKey && lista) nombre = 'Shift+' + tecla;
    // F1 y F2 con el cursor en el cobro (2026-11-22): son del cobro, no de la venta ni de las impresiones. F1 vende e imprime el ticket,
    // F2 vende sin imprimirlo (con su permiso). Como Enter ahí, con lo que se quedó escrito en el cuadro y la hora de la tecla. Solo sin
    // ventana: con el abono (también data-cobro) siguen siendo las de siempre.
    if ((tecla === 'F1' || tecla === 'F2') && !hayVentana && !e.ctrlKey && !e.altKey && !e.shiftKey && esDelCobro(e.target)) {
        nombre = tecla + '-cobro';
        texto = loEscritoEnElCuadro();
    }
    pantalla.invokeMethodAsync('Tecla', nombre, texto, horaDe(e));
}

// ── El lector por puerto COM (piloto alfa, 2026-10-25) ──
// En la caja 2 el lector está configurado como puerto COM, como en eleventa: no teclea. La ventana de Windows lo lee
// (LectorPorPuerto) y entrega aquí cada código entero, ya sin su fin (EntregaDelLector, con ExecuteScriptAsync, por
// globalThis.cajaLector: esto es un módulo). Se entrega como una ráfaga del lector reconocida, donde esté el cursor y por el mismo
// camino que la del teclado, con sus protecciones; lo que llega por el puerto siempre es del lector, aunque sea corto:
// - en el cobro (o el abono) y en los campos de números de las páginas (data-rafaga), el código va al ticket o es el siguiente
//   producto, nunca dinero ni cantidad (rafagaEnCampo), si no hay una ventana encima de ellos;
// - en el cuadro de captura, como si el lector lo tecleara donde está el cursor (con lo que ya estaba: «3*» y el código son tres;
//   lo seleccionado, como lo rechazado que regresó, se reemplaza) y su Enter (enterDeLaCaptura): a la venta, a «Varios» o al
//   mostrador, siempre como escaneo. Con otro panel abierto, la venta decide (EscaneoConPanelAsync): nunca se queda escrito;
// - en un campo para códigos (data-busca, data-escaneo: el verificador, el folio, las búsquedas), se escribe sin pegarse a lo que
//   tenía (conElCodigo) y se le da su Enter, que la página atiende como siempre;
// - en «Efectivo contado» del corte (corte.js) no se toma como dinero, y en cualquier otro campo (un precio, una cantidad, un motivo,
//   un PIN) no se escribe: ahí el lector de teclado escribiría y su Enter haría lo de ese campo. Arriba se dice un momento. Donde no
//   van códigos (data-sin-codigos, la ficha del producto, 2026-11-26), va a su campo de códigos, como la ráfaga del teclado (aLosCodigos);
// - con el cursor fuera de un campo: en la venta, al cuadro de captura; en una página, a su búsqueda (como lo que se teclea ahí);
//   con un panel o una ventana, a su campo para códigos si tiene uno solo a la vista, y nunca a lo que quedó detrás.
// Con «Pon tu PIN para seguir» o «Pon tu PIN nuevo» a la vista (veloDelPin; revisión C2 del #365), en ningún lado: no se escribe, el
// cursor no se mueve y a la venta no le llega nada; se dice arriba que primero va el PIN. Va antes que todo, también sin la pantalla de
// venta («Pon tu PIN nuevo» va en lugar de ella). LectorRecibido se sigue mandando, si hay venta.
// Sin la pantalla de venta (la entrada, abrir el turno, el corte de otro turno) no se usa. Devuelve qué hizo, para la ventana
// (Configuración › Acerca de › Lector y el registro): una palabra y, a veces, «:» y el campo.
globalThis.cajaLector = { escaneoExterno };

// id: el número del código (EntregaDelLector). Ya dado, se le dice a la venta que lo recibió (LectorRecibido): va después de
// Escaneado, EscaneoEnPago, EnVarios o EnMostrador, en orden, y esos toman su lugar en la cola antes de esperar nada (también al
// cerrar el mostrador o el abono), así que ya está en ella. Mientras, el cobro, F6 y «5*» oprimidos después de que el puerto empezó a
// leerlo lo esperan (LectorPorPuerto.EsperarLoLeidoAsync, con la hora de la tecla: horaDe): con el teclado, el escaneo siempre llega
// antes que la tecla que sigue; por el puerto, no (revisión del PR #142). Lo que se escaneó después de la tecla no se espera.
export function escaneoExterno(codigo, id = null) {
    const quien = pantalla;
    const resultado = entregarDelPuerto(String(codigo ?? ''));
    if (quien && id !== null && id !== undefined) quien.invokeMethodAsync('LectorRecibido', id).catch(() => { });
    return resultado;
}

function entregarDelPuerto(texto) {
    if (veloDelPin()) return pinPrimero(texto);
    if (!pantalla) return 'sin-pantalla';
    if (texto.trim() === '') return 'sin-lugar';
    const avisoDeAntes = document.getElementById('aviso-lector');
    if (avisoDeAntes) avisoDeAntes.hidden = true;
    const hora = performance.now();
    const activo = document.activeElement;
    const donde = activo instanceof HTMLElement && activo !== document.body ? activo : null;
    // Con una ventana o un panel abierto, solo lo suyo: nunca el campo de la página o de la venta que quedó detrás (revisión del PR
    // #142: con la Configuración encima de una página, el código se escribía en el conteo de atrás y se le daba su Enter). También el
    // cobro y los números de una página (segunda revisión): con la Configuración encima, el código iba a «Cuántos llegaron» de atrás
    // como el siguiente producto, o EscaneoEnPago cerraba el corte para agregarlo al ticket.
    const encima = hayVentana ? loDeEncima() : null;
    const esDeLoDeEncima = elemento => !hayVentana || (encima !== null && encima.contains(elemento));
    // Una CURP con un panel de la venta abierto (revisión de #387, C2 y su sugerencia): a la venta, esté el cursor donde esté (en un botón
    // de la barra del trámite, «Imprimir» lo toma al llegar el documento; en la página oficial, el foco de la caja se queda en lo último
    // que tuvo; en «Servicios»). La venta decide con lo que ya cuida: el trámite abierto según cómo va, un panel que se deja se cierra y
    // abre el suyo, uno que no se deja dice por qué. Antes caía en «no hay dónde escribirlo». Un código de producto, como antes.
    if (pantalla && hayPanel && !hayVarios && !hayMostrador && curpLeida(texto) !== null) {
        pantalla.invokeMethodAsync('Escaneado', texto, hora, null, true);
        return 'curp';
    }
    if (esDeRafaga(donde) || esDelCobro(donde)) {
        return esDeLoDeEncima(donde) ? rafagaEnCampo(donde, texto, donde instanceof HTMLInputElement ? donde.value : '', hora)
            : sinLugar(texto, donde);
    }
    if (donde instanceof HTMLInputElement && donde.dataset.protegido !== undefined) {
        const nombre = nombreDelCampo(donde) || 'Efectivo contado';
        avisarDelLector(`Se leyó ${loLeido(texto)} con el cursor en «${nombre}»: un código no se toma como dinero. Escribe ahí lo que contaste.`);
        return `protegido:${nombre}`;
    }
    // Donde no van códigos (data-sin-codigos: la ficha del producto), como la ráfaga del teclado: a sus códigos. Del puerto no se
    // tecleó nada: el campo ya está como estaba.
    if (esSinCodigos(donde) && esDeLoDeEncima(donde)) return aLosCodigos(donde, texto);
    if (hayPagina && !hayVentana) {
        if (esEditable(donde)) return esParaCodigos(donde) ? teclearCodigo(donde, texto) : sinLugar(texto, donde);
        const busca = visibles('[data-busca]')[0];
        return busca ? teclearCodigo(busca, texto, 'busqueda') : sinLugar(texto, null);
    }
    const captura = document.querySelector('[data-captura]');
    if (esCaptura(donde)) return enLaCaptura(donde, texto, hora);
    // En el nombre del ticket que se puso en espera (F6): el código es del siguiente cliente, al cuadro (el nombre se queda).
    if (captura && !hayVentana && esNombreDeEspera(donde)) return enLaCaptura(captura, texto, hora);
    // Con el cursor en una tarjeta de F2, el código va al ticket como con el cursor en el cuadro (F2 se queda abierto).
    if (captura && hayPanel && esTarjeta(donde)) return enLaCaptura(captura, texto, hora);
    if (captura && !esEditable(donde) && (!hayVentana || hayVarios || (hayMostrador && hayPanel))) return enLaCaptura(captura, texto, hora);
    if (esEditable(donde)) return esParaCodigos(donde) && esDeLoDeEncima(donde) ? teclearCodigo(donde, texto) : sinLugar(texto, donde);
    const propios = encima ? [...encima.querySelectorAll('[data-escaneo], [data-busca]')].filter(seVe) : [];
    return propios.length === 1 ? teclearCodigo(propios[0], texto) : sinLugar(texto, null);
}

// Lo que está encima: la ventana de más arriba (la Configuración, el corte, la guía de la prueba: .fondo-ventana) o, si no hay, el
// panel de la derecha (.vn-panel). Vacío si no se ve ninguno.
function loDeEncima() {
    const ventanas = [...document.querySelectorAll('.fondo-ventana')].filter(seVe);
    if (ventanas.length > 0) return ventanas.at(-1);
    return [...document.querySelectorAll('.vn-panel')].filter(seVe).at(-1) ?? null;
}

// Si se ve: también lo que está fijo en la pantalla (una ventana), que no tiene offsetParent.
function seVe(elemento) {
    return elemento.offsetParent !== null || (elemento.getClientRects?.().length ?? 0) > 0;
}

// Como si el lector tecleara el código en el cuadro de captura, donde está su cursor, y luego su Enter.
function enLaCaptura(campo, codigo, hora) {
    if (document.activeElement !== campo) campo.focus();
    const valor = campo.value;
    const desde = Math.min(campo.selectionStart ?? valor.length, valor.length);
    const hasta = Math.min(Math.max(campo.selectionEnd ?? desde, desde), valor.length);
    const texto = valor.slice(0, desde) + codigo + valor.slice(hasta);
    if (!hayVentana || hayPanel) return enterDeLaCaptura(campo, texto, hora, true, null, codigo);
    // Con una ventana encima, el Enter del cuadro no hace nada: el código se queda escrito ahí, como con el teclado.
    clearTimeout(escribiendo);
    campo.value = texto;
    campo.setSelectionRange(desde + codigo.length, desde + codigo.length);
    escribiendo = setTimeout(() => pantalla?.invokeMethodAsync('Escribiendo', campo.value), RAFAGA_MS);
    return 'escrito';
}

// Un campo para códigos: lo que se escanea con el cursor ahí es lo que se busca (las búsquedas de las páginas, el código de las
// tareas del inventario, el verificador, el folio de una devolución).
function esParaCodigos(elemento) {
    return elemento instanceof HTMLInputElement && (elemento.dataset.busca !== undefined || elemento.dataset.escaneo !== undefined);
}

// Cómo queda el campo con el código, sin pegarse a lo que tenía (revisión del PR #142):
// - en uno de varios códigos (data-escaneo="varios": los de una presentación en la ficha, separados por espacio), se agrega al
//   final, con su espacio;
// - en los demás (un código: el verificador, el folio, el de la nota del proveedor, las búsquedas), reemplaza lo que tenía, salvo
//   una cantidad delante («12*», como en el cuadro de captura): esa se queda y el código va después.
function conElCodigo(campo, codigo) {
    const valor = campo.value ?? '';
    if (campo.dataset.escaneo === 'varios') {
        const antes = valor.trimEnd();
        return antes === '' ? codigo : `${antes} ${codigo}`;
    }
    const cantidad = /^\s*[0-9][0-9.,]*\s*\*\s*/.exec(valor)?.[0] ?? '';
    return cantidad + codigo;
}

// Como el teclado: el código en el campo (conElCodigo), el aviso de que cambió (su @bind) y su Enter, que atiende la página (su
// @onkeydown) como el de un escaneo del teclado.
function teclearCodigo(campo, codigo, como = 'campo') {
    campo.focus();
    const texto = conElCodigo(campo, codigo);
    campo.value = texto;
    try {
        campo.setSelectionRange(texto.length, texto.length);
    } catch {
        // Un campo sin cursor: no importa dónde quede.
    }
    campo.dispatchEvent(new Event('input', { bubbles: true }));
    campo.dispatchEvent(new Event('change', { bubbles: true }));
    const enter = { key: 'Enter', code: 'Enter', bubbles: true, cancelable: true };
    campo.dispatchEvent(new KeyboardEvent('keydown', enter));
    campo.dispatchEvent(new KeyboardEvent('keyup', enter));
    const nombre = nombreDelCampo(campo);
    return nombre ? `${como}:${nombre}` : como;
}

// Un campo donde no va un código: no se escribe nada, y se dice arriba.
// Una CURP leída (Curp.DeLoLeido): los 18 caracteres solos, o el primer campo del QR de RENAPO; en mayúsculas. null si no es.
const CURP_SOLA = /^[A-Z]{4}[0-9]{6}[HMX][A-Z]{5}[0-9A-Z][0-9]$/;
// Trae una CURP en cualquier parte (Curp.Contiene): con el lector de teclado, el QR entero (con el nombre) llega como un solo texto.
const CURP_DENTRO = /[A-Z]{4}[0-9]{6}[HMX][A-Z]{5}[0-9A-Z][0-9]/i;
function curpLeida(texto) {
    const primero = String(texto ?? '').trim().split('|')[0].trim().toUpperCase();
    return CURP_SOLA.test(primero) ? primero : null;
}

// Cómo dice un aviso lo que se leyó: una CURP nunca se enseña (revisión de #387, C2), ni lo demás de su QR.
function loLeido(texto) {
    return CURP_DENTRO.test(String(texto ?? '')) ? 'una CURP' : `«${texto}»`;
}

function codigoDicho(codigo) {
    return CURP_DENTRO.test(String(codigo ?? '')) ? 'una CURP' : `un código de barras (${codigo})`;
}

function sinLugar(codigo, campo) {
    const nombre = campo ? nombreDelCampo(campo) : '';
    avisarDelLector(campo
        ? `Se leyó ${loLeido(codigo)} con el cursor en «${nombre || 'otro campo'}», donde no va un código: no se escribió. Pon el cursor donde va el código (o cierra esto) y vuelve a escanear.`
        : `Se leyó ${loLeido(codigo)}, pero aquí no hay dónde escribirlo: pon el cursor donde va el código y vuelve a escanear.`);
    return nombre ? `sin-lugar:${nombre}` : 'sin-lugar';
}

// Cómo se llama un campo, como lo ve la cajera: su aria-label, su etiqueta o lo que dice vacío.
function nombreDelCampo(campo) {
    const texto = campo?.getAttribute?.('aria-label') || campo?.labels?.[0]?.textContent || campo?.placeholder || '';
    const limpio = String(texto).replace(/\s+/g, ' ').trim();
    return limpio.length > 40 ? `${limpio.slice(0, 39)}…` : limpio;
}

function visibles(selector) {
    return [...document.querySelectorAll(selector)].filter(e => e.offsetParent !== null);
}

// ── El PIN de quien entró (auditoría 2, 2G; revisión C1 del #365) ──
// «Pon tu PIN para seguir» va encima de la venta o de Administración, y «Pon tu PIN nuevo» en lugar de ellas. Mientras está, ninguna
// tecla llega a lo de abajo (la venta, su página, su ventana, ni otro programa de la página): se atienden aquí, en la ventana y antes
// que nadie, y no siguen. Las cifras, Retroceso, Supr, ← →, Inicio y Fin escriben en su campo; Enter en un campo sigue (PinDeQuienEntro.Enter)
// y en un botón lo oprime, como Espacio; Tab y Mayús+Tab dan la vuelta dentro del recuadro. Esc no hace nada: para salir, «Salir».
// Lo demás (las F, Ctrl, Alt, Ins, ↑ ↓) tampoco. Una tecla con el cursor fuera del recuadro no hace nada y el cursor regresa al PIN.
// El lector de teclado: lo que teclea en un campo del PIN nunca se manda como PIN (sería un PIN malo, que cuenta para el freno de la
// cuenta). Al terminar su ráfaga, con su Enter o sin él, el campo vuelve a lo que tenía y se dice arriba, como con el lector por puerto
// (pinPrimero). Con el cursor en un botón, su ráfaga no escribe y su Enter no lo oprime (ni «Salir» ni «Seguir»): también se dice arriba.
// El lector por puerto (entregarDelPuerto), con el recuadro a la vista, no escribe en ningún lado, no mueve el cursor y no le manda
// nada a la venta, esté donde esté el cursor y sea lo que sea lo de abajo (revisión C2 del #365).
// Todo esto vale mientras el recuadro está en la página (veloDelPin): si un pinCerrado no llegara, la venta no se queda sorda.
// Mientras está, el cursor no sale de él (focoDelPin): si lo de abajo lo pide para uno de sus campos (el cobro que no se hizo por la
// sesión lo pone en «Pagó con»), se queda en el recuadro y ese campo es a donde regresa al quitarse (revisión N4 del #365).
// Al quitarse, el cursor regresa a donde estaba (la captura de la venta, el campo de su página o de su ventana), si sigue ahí y nadie más
// lo tomó; si no, a la captura de la venta, si se ve.
let pinAbiertoEn = null;
let pinDeQuienEntro = null;
let rafagaDelPin = null;
let focoAntesDelPin = null;
let ultimoEnElPin = null;

export function pinAbierto(selector, referencia) {
    if (!pinAbiertoEn) {
        window.addEventListener('keydown', teclaDelPin, true);
        document.addEventListener('focusin', focoDelPin, true);
        ultimoEnElPin = null;
        const antes = document.activeElement;
        const recuadro = document.querySelector(selector);
        focoAntesDelPin = antes instanceof HTMLElement && antes !== document.body && !recuadro?.contains(antes) ? antes : null;
    }
    pinAbiertoEn = selector;
    pinDeQuienEntro = referencia;
    olvidarRafagaDelPin();
}

export function pinCerrado(selector) {
    if (pinAbiertoEn !== selector) return;
    window.removeEventListener('keydown', teclaDelPin, true);
    document.removeEventListener('focusin', focoDelPin, true);
    olvidarRafagaDelPin();
    pinAbiertoEn = null;
    pinDeQuienEntro = null;
    ultimoEnElPin = null;
    const antes = focoAntesDelPin;
    focoAntesDelPin = null;
    // Esto puede llegar antes de que la página quite el recuadro: se espera a que ya no esté (a lo más medio segundo).
    let vueltas = 0;
    const regresar = () => {
        if (pinAbiertoEn) return;
        if (document.querySelector(selector) && vueltas++ < 30) {
            requestAnimationFrame(regresar);
            return;
        }
        const ahora = document.activeElement;
        if (ahora && ahora !== document.body && ahora.isConnected) return;
        if (antes?.isConnected && antes.offsetParent !== null && !antes.disabled) antes.focus();
        if (document.activeElement !== antes) visibles('[data-captura]')[0]?.focus();
    };
    requestAnimationFrame(regresar);
}

// El recuadro del PIN, si está abierto y en la página; si no, null.
function veloDelPin() {
    return pinAbiertoEn ? document.querySelector(pinAbiertoEn) : null;
}

// El cursor llegó a algún lado con el recuadro a la vista: dentro, se anota; fuera (lo de abajo lo pidió), ahí regresará al quitarse, y
// por ahora vuelve a donde estaba en el recuadro. Sin esto, la primera cifra del PIN solo traía el cursor de vuelta y se perdía.
function focoDelPin(e) {
    const recuadro = veloDelPin();
    const nuevo = e.target;
    if (!recuadro || !(nuevo instanceof HTMLElement)) return;
    if (recuadro.contains(nuevo)) {
        ultimoEnElPin = nuevo;
        return;
    }
    focoAntesDelPin = nuevo;
    const regreso = ultimoEnElPin?.isConnected && recuadro.contains(ultimoEnElPin) ? ultimoEnElPin
        : [...recuadro.querySelectorAll('input, button')].find(c => !c.disabled && c.offsetParent !== null);
    regreso?.focus();
}

// Lo del lector (del puerto o del teclado) con el recuadro a la vista: no se escribe en ningún lado, y se dice arriba.
function pinPrimero(codigo) {
    avisarDelLector(`Se leyó ${loLeido(codigo)}, pero primero va tu PIN: no se escribió en ningún lado. Pon tu PIN y vuelve a escanear.`);
    return 'sin-lugar:pin';
}

function esCampoDelPin(elemento) {
    return elemento instanceof HTMLInputElement && elemento.dataset.pin !== undefined;
}

function olvidarRafagaDelPin() {
    clearTimeout(rafagaDelPin?.reloj);
    rafagaDelPin = null;
}

// La ráfaga terminó (su Enter, o ya no llegó otra tecla): si fue del lector, el campo vuelve a lo que tenía. Devuelve si lo fue.
function terminarRafagaDelPin() {
    const r = rafagaDelPin;
    olvidarRafagaDelPin();
    if (!r || r.texto.length < RAFAGA_MINIMO) return false;
    if (r.antes !== null && r.donde.isConnected) {
        r.donde.value = r.antes;
        r.donde.dispatchEvent(new Event('input', { bubbles: true }));
    }
    pinPrimero(r.texto);
    return true;
}

function teclaDelPin(e) {
    const recuadro = veloDelPin();
    if (!recuadro) return;
    e.stopPropagation();
    quitarAvisoDelLectorConLaTecla(e);
    const tecla = e.key;
    if (tecla === 'Shift' || tecla === 'Control' || tecla === 'Alt' || tecla === 'Meta') return;
    const donde = e.target instanceof HTMLElement && recuadro.contains(e.target) ? e.target : null;
    const enfocables = [...recuadro.querySelectorAll('input, button')].filter(c => !c.disabled && c.offsetParent !== null);
    if (!donde) {
        e.preventDefault();
        enfocables[0]?.focus();
        return;
    }
    if (tecla === 'Tab' && !e.ctrlKey && !e.altKey && !e.metaKey) {
        e.preventDefault();
        if (enfocables.length === 0) return;
        const aqui = enfocables.indexOf(donde);
        enfocables[(aqui + (e.shiftKey ? -1 : 1) + enfocables.length) % enfocables.length].focus();
        return;
    }
    const conModificador = e.ctrlKey || e.altKey || e.metaKey;
    const enCampo = esCampoDelPin(donde);
    const enBoton = donde instanceof HTMLButtonElement;
    // Lo que teclea el lector se junta en su ráfaga, en un campo (ahí se escribe) o en un botón (ahí no, pero su Enter no lo oprime).
    if (!conModificador && tecla.length === 1 && (enCampo || (enBoton && tecla !== ' '))) {
        const hora = e.timeStamp;
        const seguida = rafagaDelPin && rafagaDelPin.donde === donde && hora - rafagaDelPin.ultima <= RAFAGA_MS;
        if (seguida) {
            clearTimeout(rafagaDelPin.reloj);
            rafagaDelPin.texto += tecla;
            rafagaDelPin.ultima = hora;
        } else {
            olvidarRafagaDelPin();
            rafagaDelPin = { donde, antes: enCampo ? donde.value : null, texto: tecla, ultima: hora, reloj: null };
        }
        const esta = rafagaDelPin;
        esta.reloj = setTimeout(() => {
            if (rafagaDelPin === esta) terminarRafagaDelPin();
        }, RAFAGA_MS * 3);
        if (!enCampo) e.preventDefault();
        return;
    }
    if (tecla === 'Enter' && !conModificador && terminarRafagaDelPin()) {
        e.preventDefault();
        return;
    }
    if (enCampo && !conModificador) {
        if (tecla === 'Enter') {
            e.preventDefault();
            if (!e.repeat) pinDeQuienEntro?.invokeMethodAsync('Enter', donde.id);
            return;
        }
        if (['Backspace', 'Delete', 'ArrowLeft', 'ArrowRight', 'Home', 'End'].includes(tecla)) {
            olvidarRafagaDelPin();
            return;
        }
    }
    // Enter y Espacio en un botón lo oprimen (el clic del navegador, que sí llega a la página).
    if (enBoton && !conModificador && (tecla === 'Enter' || tecla === ' ')) {
        olvidarRafagaDelPin();
        return;
    }
    e.preventDefault();
}

// El aviso del lector por puerto, arriba al centro, hasta la siguiente tecla o el siguiente escaneo: ese código no entró a ningún lado, y a
// los 6 segundos se iba justo cuando se miraba el cobro o al cliente. Sin tomar el cursor ni tapar los clics. También lo da la venta
// (ModuloCaja.AvisarDelLectorAsync): «El lector tardó…», si lo que leyó el puerto no llegó a tiempo y la tecla siguió sin ello.
function quitarAvisoDelLectorConLaTecla(e) {
    if (e.key === 'Shift' || e.key === 'Control' || e.key === 'Alt') return;
    const aviso = document.getElementById('aviso-lector');
    if (aviso && !aviso.hidden) aviso.hidden = true;
}

export function avisarDelLector(texto) {
    let aviso = document.getElementById('aviso-lector');
    if (!aviso) {
        aviso = document.createElement('div');
        aviso.id = 'aviso-lector';
        aviso.className = 'vn-aviso-lector';
        aviso.setAttribute('role', 'status');
        document.body.appendChild(aviso);
    }
    aviso.textContent = texto;
    aviso.hidden = false;
}

// Del Enter a la línea pintada (entrega 5, docs/propuesta-interfaz.md, «Cómo se mide»): .NET avisa cuando ya dibujó lo de
// esos escaneos, con la hora de cada Enter; aquí se mide con el reloj de la página en el cuadro siguiente, el que la pinta,
// y se le manda a la pantalla de a varios (una vez por segundo), para no sumarle trabajo en plena ráfaga.
let medidos = [];
let mandarMedidos = null;

export function pintado(horas) {
    requestAnimationFrame(() => {
        const ahora = performance.now();
        for (const hora of horas) medidos.push(ahora - hora);
        if (mandarMedidos) return;
        mandarMedidos = setTimeout(() => {
            mandarMedidos = null;
            const lista = medidos.splice(0);
            if (lista.length > 0 && pantalla) pantalla.invokeMethodAsync('Pintados', lista).catch(() => { });
        }, 1000);
    });
}

// Lo que la venta no tomó (una cantidad con la coma de decimales, revisión de la coma) regresa al cuadro para corregirlo, pero
// solo si está vacío: lo que el lector ya va tecleando no se pisa ni se le pega. Queda seleccionado: un escaneo lo reemplaza.
// El cursor no se le quita a otro campo donde se está escribiendo («Pagó con», tras un F12 rápido): ahí, cobrar no cobra y lo
// regresa al cuadro. Devuelve si lo puso.
export function regresarACaptura(texto) {
    const campo = document.querySelector('[data-captura]');
    if (!campo || campo.value !== '') return false;
    campo.value = texto;
    const enfocado = document.activeElement;
    if (enfocado === campo || !(enfocado instanceof HTMLInputElement || enfocado instanceof HTMLTextAreaElement)) campo.focus();
    campo.select();
    return true;
}

// ── El lugar de la página de un trámite (2026-10-31) ──
// En la ventana de Windows, la página oficial de un trámite (un WebView2 aparte, con su propio perfil) va encima del lugar del ticket:
// la venta pone ahí un hueco (#tramite-lugar) y aquí se le dice dónde está y cuánto mide, en píxeles de la página, cada vez que cambia
// (la ventana cambia de tamaño; se va a otra página y el hueco se oculta: entonces mide cero y la página oficial se oculta).
let lugarObservado = null;

export function observarLugar(selector) {
    dejarDeObservarLugar();
    const elemento = document.querySelector(selector);
    let ultimo = '';
    const avisar = () => {
        const visto = elemento?.isConnected ? elemento.getBoundingClientRect() : null;
        const lugar = visto && visto.width >= 1 && visto.height >= 1 ? [visto.left, visto.top, visto.width, visto.height] : [0, 0, 0, 0];
        const clave = lugar.map(n => Math.round(n)).join(',');
        if (clave === ultimo) return;
        ultimo = clave;
        pantalla?.invokeMethodAsync('LugarDelTramite', ...lugar).catch(() => { });
    };
    const observador = typeof ResizeObserver === 'function' ? new ResizeObserver(avisar) : null;
    if (elemento) observador?.observe(elemento);
    globalThis.addEventListener?.('resize', avisar);
    // Lo que lo mueve sin cambiarle el tamaño (un aviso arriba que empuja el ticket): se revisa cada medio segundo, sin pintar nada.
    const reloj = setInterval(avisar, 500);
    lugarObservado = { observador, avisar, reloj };
    avisar();
}

export function dejarDeObservarLugar() {
    if (!lugarObservado) return;
    lugarObservado.observador?.disconnect();
    globalThis.removeEventListener?.('resize', lugarObservado.avisar);
    clearInterval(lugarObservado.reloj);
    lugarObservado = null;
}

// «/ Más acciones»: deja el texto en el cuadro de captura, con el cursor al final.
export function escribirCaptura(texto) {
    const campo = document.querySelector('[data-captura]');
    if (!campo) return;
    campo.value = texto;
    campo.focus();
    campo.setSelectionRange(texto.length, texto.length);
}

// «Cotizar un PDF» desde «/»: el selector de archivos, como con Ctrl+Q.
export function clic(selector) {
    document.querySelector(selector)?.click();
}

// El «!» de los avisos (2026-11-28), arriba: Alt+A lo abre desde cualquier lado (sin una ventana encima) con el cursor en el primer aviso,
// y se acuerda de dónde estaba el cursor para regresarlo al cerrar con Esc (regresarDeLosAvisos). Dentro de su menú, las flechas, Enter,
// Espacio, Esc, Inicio, Fin y Tab son del menú (su @onkeydown), no de la venta ni de la página; en el «!» mismo, ↑ ↓ Enter y Espacio lo
// abren, y Esc solo si está abierto. Lo demás (las F, Ctrl+…) sigue como siempre.
let antesDeLosAvisos = null;
const TECLAS_DEL_MENU = ['ArrowDown', 'ArrowUp', 'Enter', ' ', 'Escape', 'Home', 'End', 'Tab'];
function teclaDeLosAvisos(e) {
    const tecla = e.key;
    if (e.altKey && !e.ctrlKey && !e.metaKey && (tecla === 'a' || tecla === 'A')) {
        const boton = document.getElementById('boton-avisos');
        if (!boton || hayVentana) return false;
        e.preventDefault();
        e.stopPropagation();
        const donde = document.activeElement;
        if (!(donde instanceof HTMLElement) || !donde.closest('.vn-signo')) antesDeLosAvisos = donde;
        boton.focus();
        boton.dispatchEvent(new KeyboardEvent('keydown', { key: 'ArrowDown', bubbles: true }));
        return true;
    }
    const donde = e.target instanceof HTMLElement ? e.target : null;
    const avisos = donde?.closest('.vn-signo');
    if (!avisos || e.ctrlKey || e.altKey || e.metaKey) return false;
    if (donde.closest('.vn-signo-menu')) {
        // En «Anotar el papel» lo que se escribe es de sus campos; Enter y Esc los atiende el menú.
        if (TECLAS_DEL_MENU.includes(tecla) || tecla.length === 1) {
            // Que ↑ ↓ y Espacio no muevan la página ni cambien el renglón del ticket (en una lista, la cambian aquí: en sus campos, no).
            if (tecla === 'ArrowDown' || tecla === 'ArrowUp' || tecla === 'Home' || tecla === 'End') {
                if (!(donde instanceof HTMLSelectElement)) e.preventDefault();
            }
            // Enter y Espacio en un botón del menú los hace su @onkeydown: sin el clic que el navegador agregaría (se haría dos veces).
            if ((tecla === 'Enter' || tecla === ' ') && donde instanceof HTMLButtonElement) e.preventDefault();
            return true;
        }
        return false;
    }
    // El «!» mismo.
    if (tecla === 'ArrowDown' || tecla === 'ArrowUp' || tecla === 'Enter' || tecla === ' ') {
        e.preventDefault();
        return true;
    }
    return tecla === 'Escape' && avisos.dataset.abierto !== undefined;
}

// La revisión de una venta «a mano» en el recuadro del chip de eleventa (PuenteEleventa, auditoría 2, D12; revisión del PR #371): en su
// lista, ↑ ↓, Inicio, Fin, Enter y Esc son de ella (su @onkeydown), con o sin una página abierta. Sin esto, ↑ ↓ movían el renglón del
// ticket de atrás y Esc cerraba todo el recuadro; ahora Esc cancela solo la revisión y el cursor regresa a su botón. Que las flechas,
// Inicio y Fin tampoco desplacen la página.
const TECLAS_DE_LA_REVISION = ['ArrowDown', 'ArrowUp', 'Home', 'End', 'Enter', 'Escape'];
function teclaDeLaRevisionAMano(e) {
    const donde = e.target instanceof HTMLElement ? e.target : null;
    if (!donde?.closest('.vn-puente [role="listbox"]') || e.ctrlKey || e.altKey || e.metaKey) return false;
    if (!TECLAS_DE_LA_REVISION.includes(e.key)) return false;
    e.preventDefault();
    return true;
}

export function regresarDeLosAvisos() {
    const antes = antesDeLosAvisos;
    antesDeLosAvisos = null;
    if (antes instanceof HTMLElement && antes.isConnected && antes.offsetParent !== null) antes.focus();
    else document.getElementById('boton-avisos')?.focus();
}

export function enfocar(selector) {
    const elemento = document.querySelector(selector);
    if (elemento) {
        elemento.focus();
        if (elemento.select) elemento.select();
    }
}

// El cursor a ese campo solo si se perdió al mover su renglón (las curvas del margen, 2026-11-22): si ya está ahí, o si se hizo clic en
// otro lado, se queda donde está.
export function seguirA(selector) {
    const elemento = document.querySelector(selector);
    const activo = document.activeElement;
    if (!elemento || activo === elemento || (activo && activo !== document.body)) return;
    elemento.focus();
    if (elemento.select) elemento.select();
}

// La fila a la vista, con la tira de acciones que lleva debajo; con iluminar (lo que acaba de entrar al ticket), un momento de color,
// sin repintar, también si solo sumó uno a una línea que ya estaba (sin sonidos, decisión del dueño).
export function mostrar(selector, iluminar = false) {
    const fila = document.querySelector(selector);
    if (!fila) return;
    const siguiente = fila.nextElementSibling;
    if (siguiente?.classList?.contains('vn-acciones-fila')) siguiente.scrollIntoView({ block: 'nearest' });
    fila.scrollIntoView({ block: 'nearest' });
    if (iluminar) fila.animate?.([{ backgroundColor: 'rgba(34, 197, 94, .35)' }, { backgroundColor: 'transparent' }], { duration: 700 });
}

// Una parte de la página arriba, con lo que sigue debajo (un grupo de la Configuración abierto en una de sus partes).
export function irA(selector) {
    document.querySelector(selector)?.scrollIntoView({ block: 'start' });
}

// El resumen de una cotización, para pegarlo en WhatsApp.
export async function copiar(texto) {
    await navigator.clipboard.writeText(texto);
}

// Lo que recuerda el celular entre recargas (la sesión del conteo). Si el navegador no deja guardar, no pasa nada.
export function guardar(clave, valor) {
    try {
        if (valor === null) localStorage.removeItem(clave);
        else localStorage.setItem(clave, valor);
    } catch {
    }
}

export function leer(clave) {
    try {
        return localStorage.getItem(clave);
    } catch {
        return null;
    }
}

// Un archivo que se guarda desde la caja del navegador (el Excel de los reportes, entrega 9, parte 2): se descarga como cualquier
// otro, a la carpeta de descargas del navegador. Llega por un flujo (DotNetStreamReference). En la ventana de Windows no se usa:
// ahí sale «Guardar como» de Windows.
export async function descargar(nombre, tipo, contenido) {
    const datos = await contenido.arrayBuffer();
    const url = URL.createObjectURL(new Blob([datos], { type: tipo }));
    const enlace = document.createElement('a');
    enlace.href = url;
    enlace.download = nombre;
    enlace.style.display = 'none';
    document.body.appendChild(enlace);
    enlace.click();
    enlace.remove();
    // El navegador ya lo tomó: se suelta después, con calma.
    setTimeout(() => URL.revokeObjectURL(url), 60000);
}

// La hoja de etiquetas va en un marco: así se ve como saldrá y se imprime sola, sin la caja alrededor.
export function mostrarEnMarco(selector, html) {
    const marco = document.querySelector(selector);
    if (!marco) return Promise.resolve();
    return new Promise(listo => {
        marco.addEventListener('load', () => {
            // El marco crece a lo que mide la página (ya acomodada): se recorre con la barra de la vista previa.
            requestAnimationFrame(() => {
                const documento = marco.contentDocument;
                if (documento) marco.style.height = (documento.documentElement.scrollHeight + 4) + 'px';
                listo();
            });
        }, { once: true });
        marco.srcdoc = html;
    });
}

export function imprimirMarco(selector) {
    const marco = document.querySelector(selector);
    if (!marco || !marco.contentWindow) return;
    const previo = document.activeElement instanceof HTMLElement ? document.activeElement : null;
    const ventanaMarco = marco.contentWindow;
    let restaurado = false;
    const regresarFoco = () => {
        if (restaurado) return;
        restaurado = true;
        ventanaMarco.removeEventListener('afterprint', regresarFoco);
        window.focus?.();
        if (previo && previo.isConnected) previo.focus();
        else document.querySelector('#codigo')?.focus();
    };
    ventanaMarco.addEventListener('afterprint', regresarFoco, { once: true });
    ventanaMarco.focus();
    ventanaMarco.print();
    setTimeout(regresarFoco, 0);
}

// La foto de un producto (Productos, F3; entrega 13, parte 2): con el cursor en su cuadro, Ctrl+V pega la imagen que se
// copió (de otra página, de una captura de pantalla). Se achica aquí, a lo más 960 por lado y en JPEG, y se le pasa a la ficha
// (ImagenPegada) para verla antes de guardarla; el servicio la deja de 240. Lo que no es una imagen se pega como siempre.
export function pegarImagen(selector, ficha) {
    const zona = document.querySelector(selector);
    if (!zona) return;
    zona.onpaste = async e => {
        const imagen = [...(e.clipboardData?.items ?? [])].find(i => i.kind === 'file' && i.type.startsWith('image/'));
        if (!imagen) return;
        e.preventDefault();
        try {
            await ficha.invokeMethodAsync('ImagenPegada', await achicarImagen(imagen.getAsFile(), 960));
        } catch {
            ficha.invokeMethodAsync('ImagenPegada', null).catch(() => { });
        }
    };
}

async function achicarImagen(archivo, lado) {
    const imagen = await createImageBitmap(archivo);
    const escala = Math.min(1, lado / Math.max(imagen.width, imagen.height));
    const lienzo = document.createElement('canvas');
    lienzo.width = Math.max(1, Math.round(imagen.width * escala));
    lienzo.height = Math.max(1, Math.round(imagen.height * escala));
    const dibujo = lienzo.getContext('2d');
    // Lo transparente (una imagen de una página) queda blanco, como en la caja principal.
    dibujo.fillStyle = '#fff';
    dibujo.fillRect(0, 0, lienzo.width, lienzo.height);
    dibujo.drawImage(imagen, 0, 0, lienzo.width, lienzo.height);
    imagen.close();
    const jpeg = await new Promise(listo => lienzo.toBlob(listo, 'image/jpeg', 0.9));
    return new Uint8Array(await jpeg.arrayBuffer());
}
