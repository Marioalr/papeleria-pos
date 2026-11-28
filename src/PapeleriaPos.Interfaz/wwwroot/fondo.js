// «Quitar fondo» (docs/propuestas/quitar-fondo-interfaz.md): las teclas de la ventanita. Las que son suyas se atrapan aquí, antes que el
// navegador (Alt+B no abre nada, + no acerca la página), y van a QuitarElFondo.TeclaAsync con dónde estaba el cursor. Enter en un botón y
// en una lista hace lo de siempre.
export function preparar(ventanita) {
    document.addEventListener('keydown', e => {
        const activo = document.activeElement;
        const donde = activo?.tagName === 'BUTTON' ? 'boton' : activo?.tagName === 'SELECT' ? 'lista' : '';
        const k = e.key;
        const letra = k.length === 1 ? k.toLowerCase() : k;
        const nuestra = (e.altKey && !e.ctrlKey && ['b', 'z', 't', 'o', 's'].includes(letra))
            || (e.ctrlKey && !e.altKey && letra === 'o')
            || k === 'Escape'
            || (!e.altKey && !e.ctrlKey && (k === '+' || k === '-'))
            || (k === 'Enter' && donde === '');
        if (!nuestra)
            return;
        e.preventDefault();
        ventanita.invokeMethodAsync('TeclaAsync', k, e.altKey, e.ctrlKey, donde).catch(() => { });
    }, true);
}

export function enfocar(selector) {
    document.querySelector(selector)?.focus();
}
