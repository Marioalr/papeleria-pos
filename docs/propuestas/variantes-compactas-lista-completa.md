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

## Dentro de la lista completa

Es la lista que ya conoce la caja con el modo apagado, con lo que el modo compacto agregó:

- **↑ ↓ recorren las variantes**, y la que tiene el cursor pasa a ser la elegida. Más allá de la primera o de la última se sale
  de la familia, igual que ↑ ↓ desde las fichitas: lo buscado regresa al cuadro y el cursor pasa al renglón de arriba o de abajo.
- **Av Pág y Re Pág saltan de cinco en cinco** dentro de la lista, sin salir. Sirven en una familia de 23 colores.
- **← → no hacen nada.** La lista va de arriba abajo, y así no se sale por error de la costumbre de las fichitas.
- **Esc sale de todo**, como desde las fichitas: lo buscado regresa al cuadro.
- **Enter, Ctrl+Enter con su globito, Supr, F12 con apartados, el lector y la foto (Ctrl+Espacio)** funcionan igual que en las
  fichitas, con la variante del cursor.
- **Escribir filtra la lista, y la regla de la elegida no cambia:** escribir o borrar la cantidad no mueve el cursor. Por
  ejemplo, con «3*» el cursor pasa un momento por «3» y regresa a la misma variante. Es la misma regla que en las fichitas, para
  que el modo compacto se comporte igual en las dos vistas.
- **La que no tiene existencia** sigue marcada en su fichita, y su renglón dice «Sin existencia» en rojo, como hoy.
- **Con el mouse:** la banda de abajo de las fichitas tiene «Mayús+↓ lista completa» y la de la lista tiene «Mayús+↑ fichitas»;
  las dos se pueden tocar. La flecha del renglón, que se ve otra vez en la lista completa, también regresa a las fichitas. Un
  clic en una variante la agrega, como hoy.
- **La ayuda de abajo** dice: `→ fichitas · ← → elegir · Mayús+↓ lista completa · Esc regresa`.

## Con el modo apagado no cambia nada

Mayús+↓ sigue siendo ↓, como hoy. La lista se despliega con →, como siempre.

## Lo que no se hace

- No se agrega nada a la Configuración: la tecla viene con el modo compacto.
- Nada por producto ni ninguna autorización nueva.
- No se recuerda por caja ni por producto si la última vez se vio la lista completa: cada vez se entra a las fichitas.

## Cómo se haría (para el PR del código)

- **`caja.js`** (`:870`): con la lista de familias abierta, ↑ ↓ con Mayús se mandan como `Shift+ArrowUp` y
  `Shift+ArrowDown`. Es el único cambio ahí.
- **`PantallaVenta.razor`:**
  - Una bandera, `_listaCompleta`, que solo vale con el modo prendido.
  - La fichita elegida (`_fichita`) sigue siendo la que manda, así que Enter, Ctrl+Enter, la foto y el clic no cambian.
  - Con la bandera puesta, el renglón dibuja los renglones de las variantes, como el modo apagado, con el cursor en
    `FichitaALaVista()`.
  - ↑ ↓ mueven `_fichita` entre las que se ven y salen en las orillas. Av Pág y Re Pág mueven de cinco en cinco. Mayús+↑ quita
    la bandera.
  - Con el modo apagado, `Shift+ArrowUp` y `Shift+ArrowDown` se tratan como ↑ ↓, sin cambios.
- **`caja.css`:** nada nuevo; se usan los renglones de hoy.
- **La guía de la prueba:** una línea en el paso «variantes-compactas».
- **Pruebas:**
  - Las teclas, como las manda `caja.js`: Mayús+↓ desde las fichitas y desde el renglón (y en un renglón que no es familia,
    como ↓), ↑ ↓ dentro y en las orillas, Av Pág y Re Pág, Mayús+↑ de regreso con la elegida, Esc.
  - Enter, Ctrl+Enter y Supr con la variante del cursor.
  - La cantidad a paso de persona dentro de la lista.
  - Con el modo apagado, Mayús+↓ igual que ↓.
  - Fuera de la suite, el mismo recorrido con teclas de verdad en Firefox sin pantalla.
- **Choque conocido:** como el #343, toca `PantallaVenta.razor` y `caja.js`. Si para entonces hay un PR abierto del grupo 3A
  sobre esos archivos, se avisa antes de empezar.

## Decisiones para el dueño

Recomiendo las tres primeras opciones:

1. **La tecla:** Mayús+↓ abre y Mayús+↑ regresa. La otra opción es que Mayús+↓ abra y cierre, con la misma tecla.
2. **Desde el renglón:** Mayús+↓ también abre la lista sin entrar antes a las fichitas. La otra opción es que solo funcione
   desde las fichitas.
3. **En las orillas de la lista:** ↑ en la primera y ↓ en la última salen de la familia, como desde las fichitas. La otra opción
   es que se queden en la orilla, y para salir se use Esc o Mayús+↑.
