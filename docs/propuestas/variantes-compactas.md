# Variantes compactas: elegir entre las fichitas sin desplegar

Propuesta de interfaz (2026-12-04), **aprobada por el dueño el 2026-12-04 con las cuatro opciones recomendadas**
([decisiones](#decisiones-del-dueño)). Base: `origin/main` en 221ed90a. La maqueta está en
`variantes-compactas-maqueta.html`, junto a este archivo: se maneja con el teclado, igual que la caja. El código va en su
propio PR.

Lo que pidió el dueño:

> En lugar de desplegar el menú con los nombres completos, te permite moverte entre las fichitas que ya aparecen en
> pequeño con las teclas de flechas. Puedes agregar varias igual que en el menú desplegable; la única diferencia es que no
> se despliega todo el menú.

En resumen:

- Un ajuste nuevo, **Configuración › Venta y cobro › «Modo compacto de las variantes»**, con «Apagado» y «Prendido».
  Aplica a **toda la tienda**. Llega apagado.
- Con el modo prendido, **→ ya no despliega la familia: entra a sus fichitas**. Las fichitas siguen en el mismo renglón y
  **← → pasan de una a otra**. Todo lo demás sigue como en el menú desplegado: la cantidad con `3*`, el filtro escribiendo,
  Enter, Ctrl+Enter para apartar, Supr y Esc.
- **↑ ↓ siguen cambiando de renglón**, nunca de fichita. Así cada flecha tiene un solo papel: ↑ ↓ el producto, ← → la
  variante.
- Lo que el menú desplegado enseña de cada variante (su nombre completo, código, precio, existencia y «más vendido») se ve
  en el mismo renglón, pero **solo de la fichita elegida**.
- **Lo que se deja de ver**: el menú desplegado enseña el precio y la existencia de todas a la vez; el compacto, solo de la
  elegida. Para que una variante sin existencia se note sin llegar a ella, **su fichita va marcada** (decisión 4 del
  dueño): borde punteado y letra en rojo.
- **Con el modo apagado nada cambia**: la caja sigue exactamente como hoy.

---

## Lo que hay hoy

Al escribir un nombre, lo que solo cambia en el color, el tamaño, la marca, el contenido o el rayado va en **un renglón de
familia** (`PantallaVenta.razor:227`). El renglón enseña hasta 8 fichitas (`ValoresALaVista = 8`, `:3851`); la fichita
marcada es la que agrega Enter: lo escrito, lo que esta caja eligió antes con ese texto o el más vendido. Si hay más de 8,
el renglón dice «y N más →».

| Tecla | Qué hace hoy | Dónde |
|---|---|---|
| ↑ ↓ | Recorren los renglones y, en la familia desplegada, sus valores | `Navegables`, `:4036` |
| → (con el cursor al final del texto) | Despliega la familia: un renglón por variante, con nombre, código, precio y existencia. Guarda lo escrito, el cuadro se queda con la cantidad (`3*`) y el cursor va a lo que agrega Enter | `AbrirSeleccionada`, `:4065`; `caja.js:863` |
| ← o Esc | Cierran la familia, y lo buscado regresa al cuadro | `CerrarFamilia`, `:4084` |
| Escribir, con la familia desplegada | Deja solo los valores que lo dicen («az», el azul). Si no queda ninguno, Enter lo toma como código | `FiltrarFamilia`, `:3902` |
| Enter | Agrega el elegido con la cantidad del cuadro; con apartados, agrega solo los apartados | `EscaneadoAsync`, `:3672` |
| Ctrl+Enter | Aparta el elegido con la cantidad escrita, con un globito con su número; repetirlo le suma | `Apartar`, `:3964` |
| Supr / Esc | Supr quita el último apartado; con la familia cerrada, Esc quita todos | `:4615` |
| Av Pág / Re Pág | De cinco en cinco en la lista (con la familia desplegada, también entre sus valores) | `:4654`; `caja.js:890` |
| Tab / Mayús+Tab | Despliegan por otra cosa (color, tamaño, marca…). Se recuerda para ese texto | `CambiarEje`, `:4110` |
| El lector | Lo leído entra por su código, aunque la familia esté desplegada | `:3672` (`!delLector`) |

## Con el modo compacto prendido

### Moverse entre las fichitas

1. **→ entra a las fichitas** del renglón elegido. Funciona igual que hoy al desplegar: solo con el cursor del texto al
   final, guarda lo escrito, deja la cantidad en el cuadro y pone el cursor en la fichita que agrega Enter. La diferencia
   es que **no aparece ningún renglón nuevo**: la fichita elegida se rellena de azul y abajo sale la banda de siempre,
   «Escribe para buscar entre estos colores».
2. **← → pasan a la fichita de al lado**, en el orden en que salen. En la primera ← no hace nada, y en la última → tampoco:
   no da la vuelta. Si se oprime ← varias veces de más, no se sale de las fichitas ni se pierde lo filtrado.
3. **↑ ↓ cambian de renglón**, como siempre. Al salir de las fichitas pasa lo mismo que con Esc: lo buscado regresa al
   cuadro y los apartados se quedan. Para entrar a las fichitas del otro renglón, otra vez →.
4. **Av Pág y Re Pág hacen lo mismo que ↑ ↓**: salen de las fichitas y mueven cinco renglones, como hoy en la lista.
5. **Esc sale de las fichitas**, y lo buscado regresa al cuadro (hoy, Esc cierra la familia). Un segundo Esc hace lo de
   siempre.

**Al salir (con ↑ ↓, Av Pág, Re Pág, Esc o Tab) el cuadro regresa a lo que tenía al entrar**: «pluma gel», o «2*pluma gel»
si la cantidad se escribió antes de buscar. Lo que se escribió dentro de las fichitas se pierde, el filtro y también una
cantidad (un `3*` escrito dentro). Es lo mismo que pasa hoy al cerrar con ←. Los apartados no se pierden.

**La fichita elegida solo cambia con ← →** (o con un clic). Escribir o borrar en el cuadro no la mueve:

- Si lo escrito la deja a la vista, sigue siendo la elegida.
- Si la tapa, pero quedan otras («ro» con el Negro elegido), el cursor se ve en la primera que queda (Rojo), y Enter o
  Ctrl+Enter toman esa. La elegida se recuerda: al borrar el filtro, el cursor regresa al Negro. Si con el filtro puesto se
  oprime ← →, la elegida pasa a ser aquella a la que se llegó.
- Si no deja ninguna a la vista, la elegida se recuerda y regresa en cuanto vuelve a verse.

Lo que importa es la cantidad. Escribir `3*` pasa un momento por «3», y borrarlo también. En una familia de colores, «3» no
deja ninguna a la vista; con la regla, la elegida se queda y regresa con el `*` o con el cuadro vacío. Sin la regla, el
cursor se iría a la que agrega Enter (hoy pasa en el menú desplegado: `FiltrarFamilia`, `:3906-3916`). Cambiar `3*` por
`5*` tampoco la mueve. En una familia de tamaños sí se ve el paso: mientras no llega el `*`, «1» deja solo los que empiezan
con 1 («1.0», «1.5», «12.0»). Si la elegida es el «3.0», el cursor se ve un momento en el «1.0» y regresa al «3.0» al
escribir el `*`, con la cantidad puesta. Con el modo apagado esto no se toca: sigue como hoy.

**Arriba y abajo cambian de renglón, no de fichita.** Las razones:

- La regla de toda la lista se queda igual: ↑ ↓ eligen el renglón.
- Cuántas fichitas caben en una línea depende del ancho del texto de cada una. «La de abajo» cambiaría de un producto a
  otro y la cajera no podría anticiparla.
- Llegar lejos dentro de una familia grande es más rápido escribiendo: «mo» deja el morado. Pasa lo mismo hoy en el menú
  desplegado.

### Agregar varias, con su cantidad

Igual que en el menú desplegado, con la fichita elegida en lugar del renglón elegido:

- **Enter** agrega la fichita elegida con la cantidad del cuadro y cierra la lista. Si hay apartados, agrega solo los
  apartados, en orden.
- **Ctrl+Enter** aparta la fichita elegida con la cantidad escrita y la lista sigue abierta. La fichita lleva el globito
  con su número, y arriba de la lista sale la tira de «Apartados», como hoy. Repetirlo le suma.
- **La cantidad** va en el cuadro, como hoy: `3*` antes de buscar se queda al entrar a las fichitas, y también se puede
  escribir ya dentro de ellas. Ctrl+Enter no vacía el cuadro: la misma cantidad sirve para la siguiente fichita hasta que
  se borre o se cambie.
- **Supr** quita el último apartado, y **F12** no cobra mientras haya apartados (como hoy).

Ejemplo, con los colores en el orden Azul, Negro, Rojo, Verde: con «pluma gel» escrito, → entra a los colores en Azul (el
más vendido). Se escribe `3*` y Ctrl+Enter aparta 3 azules. → → llega a Rojo y Ctrl+Enter aparta 3 rojos. Retroceso dos
veces deja el cuadro vacío y el cursor se queda en Rojo. → pasa a Verde y Ctrl+Enter aparta 1. Enter agrega los tres
renglones al ticket.

### «y N más» con más de 8

- **Fuera de las fichitas no cambia nada**: el renglón enseña 8 y dice «y N más →».
- **Al entrar con →, el renglón enseña todas sus fichitas**, en las líneas que hagan falta, y el «y N más» desaparece.
  Siguen siendo fichitas chicas, sin nombres completos ni un renglón por variante: con 23 colores son unas tres líneas, no
  23 renglones. Escribir deja solo las que coinciden, y el renglón se vuelve a achicar. Al salir, regresa a 8.
- Se descartó una ventana de 8 que se recorre (como un carrusel), porque esconde lo que hay más adelante. Las fichitas
  sirven justo para ver de un vistazo los colores que hay.

### Cuál fichita está elegida, y su precio y existencia

- **La fichita elegida va rellena de azul**, con letra blanca, y la lista hace scroll hasta ella si hace falta. Fuera de las
  fichitas sigue el contorno de hoy en la que agrega Enter. Dentro, las dos cosas son la misma, así que solo se ve el relleno.
- **El precio y la existencia van en las columnas de siempre del renglón**, las mismas de un producto suelto: a la derecha,
  el precio de la fichita elegida (en lugar de «desde $…») y, en la última columna, su existencia, con los mismos colores
  de hoy («Quedan 2» en ámbar y «Sin existencia» en rojo). La flecha del renglón se oculta mientras se está en las fichitas.
- **La que no tiene existencia** (decisión 4): con el modo prendido, la fichita de una variante con existencia de cero o
  menos va con borde punteado y letra en rojo, tanto en el renglón como dentro de las fichitas; con el mouse encima, dice
  «Sin existencia», como hoy. Los servicios no llevan existencia y no se marcan. Elegida, va rellena como cualquier otra y la columna
  de la existencia dice «Sin existencia» en rojo. Solo avisa: se puede agregar como hoy.
- **La línea de abajo del renglón dice qué agrega Enter**, con el nombre completo y el código, como hoy los enseña el menú
  desplegado: «Enter agrega Pluma Gel Ficticia 0.7 mm Rojo · 9900000020012». Si es el más vendido, lleva su etiqueta.
- **La foto**: Ctrl+Espacio enseña en grande la de la fichita elegida, como hoy con el renglón elegido. No se agrega
  miniatura en el renglón, porque el renglón de familia no tiene esa columna.

### Tab (el eje) y el filtro

- **Tab y Mayús+Tab funcionan como hoy**: salen de las fichitas (lo buscado regresa al cuadro), reagrupan por lo siguiente
  que cambia y dejan el cursor en el primer renglón. Las fichitas pasan a ser las del eje nuevo (por ejemplo, de colores a
  marcas). Se recuerda para ese texto. Para elegir entre ellas, otra vez →.
- **El filtro funciona como hoy, sobre las fichitas**: con lo que se escribe dentro de ellas solo quedan las que lo dicen.
  La elegida sigue la regla de arriba: el filtro la tapa, pero no la cambia. La banda de abajo dice «“ro”: 2 de 12» (Rojo
  y Rosa) o «Ninguno dice «x»: Enter lo toma como código».
- Tab no se usa para moverse entre fichitas: ya tiene su papel, que es cambiar el eje.

### El lector y el mouse

- **Lo que lee el lector entra por su código**, como hoy, aunque se esté en las fichitas.
- **El mouse sigue siendo extra**, como hoy: un clic en una fichita la agrega, Ctrl+clic la aparta y la flecha del renglón
  entra a las fichitas. Mientras se está en ellas, la flecha no se ve, porque su lugar es de la existencia. Para salir sin
  agregar nada, la banda de abajo del renglón («Esc regresa a «pluma gel»») también se puede tocar, y hace lo mismo que Esc.
  Un clic en otro renglón lo agrega, como hoy.

### La ayuda de abajo de la lista

Con el modo prendido dice `→ fichitas · ← → elegir · Esc regresa`, en lugar de `→ desplegar · ← cerrar`. Lo demás
sigue igual: `Enter agregar`, `Ctrl+Enter apartar otro`, `Ctrl+Espacio foto`, `Esc cerrar`, `3* antes del texto = cantidad`
y `$20* lo que alcanza`.

## El interruptor en Configuración

**Configuración › Venta y cobro › «Modo compacto de las variantes»**, después de «Sinónimos de la búsqueda» (los dos son de
la búsqueda). Es un segmento «Apagado / Prendido» como el de «Administrar mínimos»: se llega con Tab, ← → lo cambian y se
guarda al momento. Ayuda: «Prendido: en la búsqueda, → entra a las fichitas del renglón (colores, tamaños…) y ← → eligen
entre ellas, sin desplegar la lista con los nombres completos. Apagado, como siempre: → despliega un renglón por cada uno.»

- **Alcance: «Toda la tienda».** Lo cambia quien tiene «Configurar la tienda», sin permiso nuevo. Llega **apagado**. El
  cambio queda en la bitácora como los demás ajustes de la tienda.
- La caja donde se cambia lo usa en cuanto se guarda. Las demás cajas lo toman la siguiente vez que se abre la venta (al
  entrar o al cambiar de usuario), igual que «Tickets en espera a la vista».

**Recomiendo toda la tienda y no por caja**, por tres razones:

1. **La misma tecla hace lo mismo en todas las cajas.** Quien cubre la otra caja no se encuentra con que → hace otra cosa,
   y la guía de la prueba y lo que se le enseña a cada quien describen una sola forma.
2. **«Venta y cobro» ya es «cómo se vende en todas las cajas»**, y un ajuste de tienda usa lo que ya existe: se guarda solo,
   queda en la bitácora, viaja con la copia de cada caja (funciona sin conexión) y sube al central.
3. **Por caja no hay hoy dónde guardarlo desde la Configuración.** Lo de cada PC (la impresora, las colas) vive en su
   `caja.json`, que escriben el instalador y la ventana de Windows, no esta pantalla. Hacerlo por caja sería poner una
   pieza nueva solo para esto.

Por usuario tampoco: sería una regla particular por persona, y la caja se enseña de una sola forma.

## Qué no cambia con el modo apagado

Todo sigue exactamente como hoy: → despliega, ← y Esc cierran, ↑ ↓ recorren los valores desplegados, las 8 fichitas con
«y N más», el contorno de la que agrega Enter, el filtro, Ctrl+Enter, Supr, Tab y el lector. Las pruebas de hoy
(`LoEscritoEnLaFamiliaTests` y las demás de la venta) siguen pasando sin tocarlas. Cada cambio en la venta pregunta primero
por el modo: apagado, la venta sigue el mismo camino de hoy.

## Lo que no se hace

- Nada por producto: el modo es igual para todas las familias.
- Ninguna autorización ni permiso nuevo.
- Ninguna tecla nueva: solo cambia lo que hacen → ← ↑ ↓, Av Pág, Re Pág y Esc dentro de las fichitas. Inicio y Fin no se
  agregan. (Después, el 2026-12-07, el dueño pidió una: Mayús+↓ despliega la lista completa y Mayús+↑ regresa a las fichitas;
  está en `docs/propuestas/variantes-compactas-lista-completa.md`.)
- No se toca cómo el menú desplegado (el modo apagado) mueve al elegido al escribir una cantidad: ahí hoy también salta a
  lo que agrega Enter. Si se corrige, va aparte.
- No cambia cómo se agrupan las familias ni qué agrega Enter.

## Cómo se haría (para el PR del código)

- **El ajuste**: `ConfiguracionSucursal.VariantesCompactas` (bool, apagado), con su DTO, su solicitud, la bitácora
  (`RegistroConfiguracion`), lo que lleva la copia (`LoQueLlevaLaCopia`) y lo que sube al central
  (`LoQueSubeAlCentral.SubenColumnas`). Lleva **una migración** (una columna). Si otro PR con migración se fusiona antes, se
  regenera la mía sobre la suya; si el #326 ya está en main, se prueba pasando por su respaldo de antes de migrar.
- **La venta** (`PantallaVenta.razor`): la familia abierta en modo compacto no agrega renglones a `Navegables`, y la fichita
  elegida se guarda aparte. Lo escrito no la cambia: solo decide cuál se ve (la regla de arriba). → ← ↑ ↓, Av Pág, Re Pág y Esc
  preguntan por el modo antes de hacer lo de hoy; con el modo apagado se sigue el camino de hoy, sin cambios. `Seleccionado()`,
  Enter, Ctrl+Enter, la foto y el clic se apoyan en la fichita que se ve.
- **`caja.js`**: en principio sin cambios, porque ya manda ← y Esc a la venta con la familia abierta (`data-familia-abierta`)
  y → con el cursor al final. Solo se toca si la prueba con teclas reales lo pide.
- **`caja.css`**: la fichita elegida (rellena), la marca de la que no tiene existencia, la columna de existencia en el
  renglón de familia y las fichitas en varias líneas.
- **La guía de la prueba** (`GuiaPrueba.cs`, «familias»): un paso para el modo compacto.
- **Pruebas**:
  - El recorrido con teclas en la venta: entrar, ← → en los extremos, ↑ ↓ y Av Pág / Re Pág salen y mueven, Esc, Enter
    con cantidad, Ctrl+Enter con varias y su globito, Supr, el filtro, Tab, más de 8 fichitas, el lector, F12 con apartados
    y la cantidad escrita dentro que se pierde al salir.
  - **La cantidad a paso de persona**: cada tecla llega a la venta como la manda `caja.js` a más de 50 ms (`RAFAGA_MS`), con
    cada texto intermedio («3», «3*», «3», «»). Va el ejemplo de arriba tal cual, el cambio de `3*` a `5*` y una familia de
    tamaños donde «1» sí filtra. Además, el mismo recorrido con teclas de verdad en Firefox sin pantalla, fuera de la suite.
  - La marca de la que no tiene existencia (solo con el modo prendido; los servicios no).
  - El interruptor en la Configuración con el teclado y su bitácora, y lo de hoy con el modo apagado. Todo con productos
    inventados.
- **Choque conocido**: `PantallaVenta.razor`, `caja.js` y `caja.css` también los toca el grupo 3A de la ola 3. Este PR va
  primero y 3A rebasa sobre él.

## Decisiones del dueño

El dueño (2026-12-04) aprobó las cuatro opciones recomendadas: «lo del modo compacto me parece bien».

1. **Alcance**: toda la tienda, no por caja.
2. **Arriba y abajo**: cambian de renglón, no de línea de fichitas. El costo: con varias líneas de fichitas, ↓ sale de
   ellas (no baja a la línea de abajo) y se pierde lo escrito dentro (el filtro o la cantidad).
3. **Más de 8**: al entrar se ven todas, no una ventana de 8 que se recorre.
4. **La que no tiene existencia**: sí se marca en su fichita, con borde punteado y letra en rojo (ver
   [arriba](#cuál-fichita-está-elegida-y-su-precio-y-existencia)).

Queda para cuando el dueño pruebe: después de apartar con un filtro puesto, al borrar el filtro el cursor vuelve a la
elegida de antes, no a la que se apartó. Si le extraña, la alternativa es que Ctrl+Enter deje como elegida la que apartó.
No se cambia mientras él no lo pida.
