# Propuesta: la lista completa desde el modo compacto (Mayús+↓)

**Pedido del dueño (2026-12-07):** «propón una tecla rápida, por ejemplo Shift abajo, para desplegar la lista completa en el modo
compacto».

Agrega una sola cosa al modo compacto de las variantes (`docs/propuestas/variantes-compactas.md`, en main desde el #343): ver
de vez en cuando la lista completa de una familia, con un renglón por variante, su código, precio y existencia, sin apagar el
modo. La maqueta es la misma de antes, con esto agregado (`docs/propuestas/variantes-compactas-maqueta.html`, paso 6 de «Para
probar»).

## La tecla: Mayús+↓ abre y Mayús+↑ regresa

- **Mayús+↓ despliega la lista completa** de la familia: la misma que el modo apagado despliega con →. El cursor queda en la
  variante elegida. Funciona desde las fichitas y también desde el renglón de una familia sin haber entrado antes; en ese caso
  el cursor queda en la que agrega Enter.
- **Mayús+↑ regresa a las fichitas**, con la elegida en la variante donde quedó el cursor. No se pierde nada: ni lo escrito, ni
  la cantidad, ni los apartados.

Por qué esta pareja:

- **Está libre.** Hoy, en el cuadro de la venta, Mayús+↓ hace lo mismo que ↓ (`caja.js` no mira el Mayús en ↑ ↓, `:889`).
  Ninguna pantalla de la venta la usa para otra cosa.
- **Se enseña en una frase:** «Mayús+↓ para ver todo, Mayús+↑ para regresar». Sigue la regla que el dueño ya escogió:
  ↑ ↓ son de arriba abajo y ← → de lado a lado.
- **Mayús derecha queda junto a las flechas**, así que se oprime sin mover la mano de ahí.

Se descartaron:

- **Alt+↓.** En Windows es la tecla de «abrir lista», pero en la caja Alt es de los rápidos y del cobro (Alt+1 a Alt+6 y las
  letras del cobro). Una tercera familia de teclas con Alt se confundiría con ellas.
- **Una tecla F.** Ya casi todas tienen su función en la venta.
- **Espacio.** Se escribe en el cuadro (en «pluma gel», por ejemplo).
- **↓ sola.** El dueño escogió que ↓ cambie de renglón (decisión 2).

### Lo que hacen en cada lugar

Con el modo prendido:

| Dónde está el cursor                       | Mayús+↓                    | Mayús+↑                 |
|--------------------------------------------|----------------------------|-------------------------|
| Un renglón que no es familia               | Lo mismo que ↓             | Lo mismo que ↑          |
| El renglón de una familia, sin entrar      | Abre la lista completa     | Lo mismo que ↑          |
| Las fichitas                               | Abre la lista completa     | Nada                    |
| La lista completa                          | Nada                       | Regresa a las fichitas  |
| Con «/» en el cuadro (la lista de acciones) | Lo mismo que ↓            | Lo mismo que ↑          |

Los dos «Nada» son a propósito, por la repetición de la tecla: si se deja apretada, Windows la repite. Mayús+↓ sostenida
después de abrir la lista no mueve el cursor ni lo saca de la familia, y Mayús+↑ sostenida después de regresar no sale de las
fichitas. Sostenida desde un renglón suelto, Mayús+↓ baja como ↓ hasta la primera familia, la abre y ahí se queda.

Con el modo apagado, Mayús+↓ y Mayús+↑ son ↓ y ↑ en todos lados (abajo, «Con el modo apagado no cambia nada»).

## Dentro de la lista completa

Es la lista que ya conoce la caja con el modo apagado, con lo que el modo compacto agregó:

- **↑ ↓ recorren las variantes**, y la que tiene el cursor pasa a ser la elegida.
- **En las orillas, el cursor da un paso más hacia el renglón que se ve junto, y la familia se cierra:**
  - ↑ en la primera variante deja el cursor en el renglón de la familia, que está justo arriba. Es el mismo paso que en el modo
    apagado, donde ↑ desde el primer valor va al renglón de la familia; la diferencia es que aquí la familia se cierra, porque
    en el modo compacto el cursor en el renglón de una familia quiere decir que está cerrada.
  - ↓ en la última variante pasa el cursor al renglón de abajo. Si la familia es el último renglón, el cursor se queda en ella.
  - En los dos casos lo buscado regresa al cuadro, como con Esc.
- **Av Pág y Re Pág saltan de cinco en cinco** dentro de la lista, sin salir. Sirven en una familia de 23 colores.
- **← → no hacen nada.** La lista va de arriba abajo, y así no se sale por error de la costumbre de las fichitas.
- **Esc sale de todo**, como desde las fichitas: lo buscado regresa al cuadro.
- **Tab y Mayús+Tab despliegan por otra cosa**, como desde las fichitas: la familia se cierra y la lista se agrupa de nuevo.
- **Enter, Ctrl+Enter con su globito, Supr, F12 con apartados, el lector y la foto (Ctrl+Espacio)** funcionan igual que en las
  fichitas, con la variante del cursor.
- **Escribir filtra la lista, y la regla de la elegida no cambia:** escribir o borrar la cantidad no mueve el cursor. Por
  ejemplo, con «3*» el cursor pasa un momento por «3» y regresa a la misma variante. Es la misma regla que en las fichitas, para
  que el modo compacto se comporte igual en las dos vistas.
- **El renglón de la familia**, arriba de la lista, se ve sin el contorno de «Enter agrega»: lo que agrega Enter es la variante
  del cursor, que puede ser una de las que no caben en ese renglón. Tampoco dice «y N más →», porque ahí → no hace nada. Dice
  cuántas son y que Mayús+↑ regresa a las fichitas.
- **La que no tiene existencia** sigue marcada en su fichita, y su renglón dice «Sin existencia» en rojo, como hoy.
- **Con el mouse:** la banda de abajo de las fichitas tiene «Mayús+↓ lista completa» y la de la lista tiene «Mayús+↑ fichitas»;
  las dos se pueden tocar. La flecha del renglón, que se ve otra vez en la lista completa, también regresa a las fichitas. Un
  clic en una variante la agrega, como hoy.
- **La ayuda de abajo** dice: `→ fichitas · ← → elegir · Mayús+↓ lista completa · Esc regresa`.

## Con el modo apagado no cambia nada

Mayús+↓ y Mayús+↑ siguen siendo ↓ y ↑, como hoy, también dentro de una familia desplegada. La lista se despliega con →, como
siempre.

## Lo que no se hace

- No se agrega nada a la Configuración: la tecla viene con el modo compacto.
- Nada por producto ni ninguna autorización nueva.
- No se recuerda por caja ni por producto si la última vez se vio la lista completa: cada vez se entra a las fichitas.

## Cómo se haría (para el PR del código)

- **`caja.js`:** con la lista de familias en la pantalla, ↑ ↓ con Mayús se mandan como `Shift+ArrowUp` y `Shift+ArrowDown`. El
  nombre se cambia en el camino general, el mismo que hoy lleva ↑ ↓ (`:889`) y que limpia el «Escribiendo» pendiente
  (`clearTimeout(escribiendo)`, `:902`). No pasan por el bloque de las familias (`:866–880`), que no limpia ese temporizador: si
  pasaran por ahí, con el modo apagado el «Escribiendo» pendiente se dispararía después del movimiento, y ya no quedaría «sin
  cambios». Es el único cambio en `caja.js`.
- **`PantallaVenta.razor`:**
  - Una bandera, `_listaCompleta`, que solo vale con el modo prendido.
  - **En la entrada misma de `TeclaAsync`, antes que nada**, `Shift+ArrowUp` y `Shift+ArrowDown` se quedan con ese nombre solo
    donde la tabla de arriba dice que abren, regresan o no hacen nada. En todos los demás casos se cambian por `ArrowUp` y
    `ArrowDown`, como hoy `Escape-familia` por `Escape`:
    - el modo apagado;
    - las acciones con «/» en el cuadro;
    - un renglón que no es familia (y Mayús+↑ en el renglón de una familia);
    - la lista que desapareció entre que se apretó la tecla y que llegó;
    - lo escrito que todavía no es lo buscado: se tecleó y la flecha llegó antes que la lista nueva (`:4801`). Busca y mueve,
      como ↓ hoy.

    Así esas teclas toman el mismo camino que ↑ ↓, con `EsperarAsync` (`:4859`) y `EsTeclaSinVentana` (`:5112`). Ningún nombre
    desconocido llega a «cualquier otra tecla» (`:4840`), que cerraría la lista.
  - La fichita elegida (`_fichita`) sigue siendo la que manda, así que Enter, Ctrl+Enter, la foto y el clic no cambian.
  - Con la bandera puesta, el renglón dibuja los renglones de las variantes, como el modo apagado, con el cursor en
    `FichitaALaVista()`.
  - Esos renglones llevan su propio id (`completa-{renglón}-{valor}`) y no corren el contador de `res-N`. En el modo compacto
    `Navegables()` no los cuenta, y `Js.MostrarAsync($"#res-{_indiceResultado}")` supone que `res-N` es su lugar ahí. Al
    moverse, se muestra la variante por su id, como con `_mostrarFichita`.
  - ↑ ↓ mueven `_fichita` entre las que se ven. En las orillas, ↑ cierra y deja el cursor en el renglón de la familia, y ↓
    cierra y pasa al de abajo. Av Pág y Re Pág mueven de cinco en cinco. Mayús+↑ quita la bandera.
  - El renglón de la familia, con la bandera puesta, va sin la clase `agrega` y sin «y N más →».
  - La bandera se limpia donde se limpia `_fichita` (`CerrarFamilia`, `Agrupar`), así que también cuando otra PC apaga el modo
    con la lista abierta (`:2243`, que llama a `CerrarFamilia`).
- **`caja.css`:** nada nuevo; se usan los renglones de hoy.
- **La barra de ayuda de abajo** crece con «Mayús+↓ lista completa»: se cuentan sus renglones al ancho de la caja.
- **`variantes-compactas.md`:** donde dice «Ninguna tecla nueva» (línea 197), una referencia a este documento.
- **La guía de la prueba:** una línea en el paso «variantes-compactas».
- **Pruebas:**
  - Las teclas, como las manda `caja.js`: la tabla de arriba entera, lugar por lugar (Mayús+↓ y Mayús+↑ en un renglón suelto,
    en el de una familia, en las fichitas y en la lista completa).
  - La tecla sostenida: Mayús+↓ repetida después de abrir deja el cursor en la elegida, y Mayús+↑ repetida después de regresar
    se queda en las fichitas.
  - ↑ ↓ dentro y en las dos orillas (↑ en la primera, al renglón de la familia; ↓ en la última, al de abajo), Av Pág y Re Pág,
    Esc, Tab y Mayús+Tab.
  - Enter, Ctrl+Enter y Supr con la variante del cursor.
  - La cantidad a paso de persona dentro de la lista.
  - Con el modo apagado, Mayús+↓ igual que ↓, también dentro de una familia desplegada.
  - Mayús+↓ con «/» en el cuadro: recorre las acciones.
  - Mayús+↓ justo después de escribir: busca y mueve, como ↓.
  - Otra PC apaga el modo con la lista completa abierta.
  - Fuera de la suite, el mismo recorrido con teclas de verdad en Firefox sin pantalla.
- **Choque conocido:** como el #343, toca `PantallaVenta.razor` y `caja.js`. Si para entonces hay un PR abierto del grupo 3A
  sobre esos archivos, se avisa antes de empezar.

## Decisiones para el dueño

Recomiendo las tres primeras opciones:

1. **La tecla:** Mayús+↓ abre y Mayús+↑ regresa. La otra opción es que Mayús+↓ abra y cierre, con la misma tecla; pero
   entonces, con la tecla apretada un momento de más, la lista se abriría y cerraría una y otra vez.
2. **Desde el renglón:** Mayús+↓ también abre la lista sin entrar antes a las fichitas. La otra opción es que solo funcione
   desde las fichitas; en el renglón de una familia, Mayús+↓ sería lo mismo que ↓.
3. **En las orillas de la lista:** ↑ en la primera variante cierra la familia y deja el cursor en su renglón, justo arriba; ↓ en
   la última la cierra y pasa al renglón de abajo. La otra opción es que el cursor se quede en la orilla, y para salir se use
   Esc o Mayús+↑.
