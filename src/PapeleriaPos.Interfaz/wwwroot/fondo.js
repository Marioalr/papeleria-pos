// «Quitar fondo» (docs/propuestas/quitar-fondo-interfaz.md): las teclas de la ventanita. Las que son suyas se atrapan aquí, antes que el
// navegador (Alt+B no abre nada, + no acerca la página), y van a QuitarElFondo.TeclaAsync con dónde estaba el cursor. Enter en un botón y
// en una lista hace lo de siempre.
export function preparar(ventanita) {
    document.addEventListener('keydown', e => {
        const activo = document.activeElement;
        const donde = activo?.tagName === 'BUTTON' ? 'boton' : activo?.tagName === 'SELECT' ? 'lista' : activo?.tagName === 'INPUT' ? 'campo' : '';
        const k = e.key;
        const letra = k.length === 1 ? k.toLowerCase() : k;
        const conRecorte = document.getElementById('qf-recorte') !== null;
        const editando = document.getElementById('qf-editar') !== null;
        const flecha = ['ArrowLeft', 'ArrowRight', 'ArrowUp', 'ArrowDown'].includes(k);
        const nuestra = editando
            ? k === 'Escape' || (k === 'Enter' && donde !== 'boton')
            : (e.altKey && !e.ctrlKey && (['b', 'z', 't', 'o', 's', 'm', 'c'].includes(letra) || (conRecorte && (k === 'ArrowUp' || k === 'ArrowDown'))))
                || (e.ctrlKey && !e.altKey && letra === 'o')
                || k === 'Escape'
                || (!e.altKey && !e.ctrlKey && donde !== 'campo' && (k === '+' || k === '-'))
                || (!e.altKey && !e.ctrlKey && conRecorte && (donde === '' || donde === 'boton') && (flecha || k === 'Home'))
                || (k === 'Enter' && (donde === '' || donde === 'campo'));
        if (!nuestra)
            return;
        e.preventDefault();
        ventanita.invokeMethodAsync('TeclaAsync', k, e.altKey, e.ctrlKey, donde).catch(() => { });
    }, true);
}

export function enfocar(selector) {
    const elemento = document.querySelector(selector);
    if (elemento) {
        elemento.focus();
        if (elemento.select) elemento.select();
    }
}
