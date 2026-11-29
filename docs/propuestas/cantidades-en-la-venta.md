# La cantidad en la venta: primero el producto, luego cuántos

> **Propuesta del 2026-11-29, para revisar con el dueño. No está hecha:** se implementa cuando la apruebe.
>
> Qué se pidió (dueño, 2026-11-29): que cambiar la cantidad sea tan cómodo como en eleventa, donde un producto a granel abre
> una ventanita para escribir cuánto. Sobre todo para «agrégale medio más» y para poner 30 o 40 piezas sin dejar apretado
> + o −. La idea: escribir el número en el cuadro de captura y que se aplique al renglón elegido, con una señal (`*`, `**`
> o un gesto) para que no se confunda con un código. **Centrada en la fluidez.**

## En corto

Una sola regla nueva: **un número y luego `+`, `−` o `*` es para el renglón elegido.** Enter solo sigue siendo un código.

| Se escribe en el cuadro | Qué pasa | ¿Existe hoy? |
|---|---|---|
| `40*` y Enter | El renglón elegido queda en 40 | Sí, pero no se enseña |
| `40` y F11 | Igual, como en eleventa | Sí |
| **`5+`** | **Suma 5 al renglón elegido, sin Enter** | Nuevo |
| **`.5+`** | **Suma medio**: «agrégale medio más» | Nuevo |
| **`2−`** | **Le quita 2, sin Enter** (con el permiso de quitar, como hoy) | Nuevo |
| `40*código` o `40*cuaderno` | Agrega 40 de eso | Sí |
| `+` / `−` con el cuadro vacío | Uno más o uno menos | Sí |
| **Un producto a granel sin cantidad** | **Entra con 1 y el cuadro pregunta «¿Cuántos?»** (abajo) | Nuevo |

Con eso, el movimiento de eleventa (primero el producto, luego la cantidad) queda en el mismo cuadro, sin abrir ventanas, y
nada de lo que hoy funciona cambia.

## Por qué un número solo no puede ser la cantidad

En la copia de la base de la matriz (2026-10-24, solo leída en la PC de desarrollo) hay códigos de una y dos cifras, y **los
dos más vendidos de las hojas sueltas son de un dígito**: se cobran escribiendo ese número y Enter: juntos, más de mil tickets
en el último año. También hay códigos de 4 y 5 cifras (cartulinas, papel cascarón, confeti). Si `40` y Enter fuera «40 piezas», se dejaría
de poder vender por código, y al revés: un código corto podría tomarse como cantidad.

Por eso **Enter con solo un número sigue siendo un código**, como hoy, y la cantidad necesita su tecla:

- **`+` y `−` después de un número no chocan con nada.** Ningún código de la base es un número seguido de `+` o `−`; los dos que
  llevan `+` tienen letras o son solo signos. Los folios para devolver empiezan con el guion (`-118`), nunca terminan con él.
- **El lector nunca teclea `+` ni `−` tras un número**: un escaneo sigue entrando como código, también a media cantidad.
- **En el teclado numérico, `+`, `−` y `*` están junto a los números**: todo se hace con la mano derecha, sin buscar nada.

## Lo nuevo, uno por uno

### 1. Un número y `+` o `−`: sumar o quitar al renglón elegido

- Se escribe `5` y, **al apretar `+`, el renglón elegido sube 5 en ese momento**: no hace falta Enter y el cuadro queda vacío
  para seguir. `−` baja. Acepta fracciones donde el producto las acepta: `.5+`, `0.25+`, `1,5+`.
- **El renglón elegido** es el que tiene el cursor del ticket: el último que entró, o el que se eligió con ↑ ↓. Igual que hoy
  con `+` y `−` solos.
- **Al bajar de cero** se quita el renglón, como hoy con `−`.
- **Con el permiso de quitar en No**, `−` no baja nada y lo dice, como hoy.
- **Una fracción en algo por pieza** (`.5+` en un cuaderno): no se aplica y lo dice bajo el cuadro: «Los cuadernos se venden
  por pieza». Lo escrito se queda, para corregirlo.
- **Lo que se ve:** el renglón se ilumina, como al escanear, y bajo el cuadro dice «Hoja blanca: 40 → 45».

**Por qué sin Enter:** «dame 5 más» es lo más común después de escanear. Con Enter serían dos teclas para una sola idea, y
`5` y Enter ya es un código.

### 2. `40*` y Enter: poner la cantidad exacta

Ya existe y no cambia: deja el renglón elegido en 40 (también `40` y F11). Lo nuevo es **que se enseñe**:

- **Mientras el cuadro tiene solo un número**, debajo sale una línea chica con lo que se puede hacer con él:
  «**40** → `+` suma al renglón «Hoja blanca» · `−` le quita · `*` y Enter lo deja en 40 · Alt+1 a Alt+6 un rápido ·
  Enter busca el código 40».
- **Con `40*` escrito**, la línea dice: «Enter: el renglón queda en 40 · o escanea o escribe qué: 40 de eso».
- La pantalla del ticket vacío y la ayuda de la búsqueda suman `5+` a lo que ya enseñan.

**Por qué no `*` sin Enter:** `40*` y luego el escaneo es la forma de agregar 40 de un producto que todavía no está en el
ticket. Si el `*` aplicara al momento, ese camino se rompería.

### 3. Lo que se vende a granel pregunta cuánto, en el mismo cuadro

Como en eleventa, pero sin ventana:

- Al agregar un producto a granel (pieza a granel, metro, litro o kilo) **sin cantidad escrita**, entra con 1 y **el cuadro
  cambia a «¿Cuántas Hoja blanca? (Enter deja 1)»**, con el cursor ahí.
- `40` y Enter lo deja en 40. Enter solo, Esc o ponerse a escribir otra cosa lo dejan en 1 y el cuadro vuelve a ser el de
  siempre.
- **Un escaneo mientras pregunta es otro producto**, nunca la cantidad: el lector se reconoce por su ritmo, como en «Varios»
  (Ins). Lo que se estaba preguntando se queda en 1.
- **Con la cantidad escrita antes** (`40*1`, `0.8*listón 1`), no pregunta nada.
- **Si ese producto ya está en el ticket** y se vuelve a escanear, suma 1 como hoy y vuelve a preguntar, ya con la cantidad
  de ahora escrita («¿Cuántas Hoja blanca? 41»), para corregirla de un golpe.

**Por qué así:** la mitad de los renglones vendidos en la matriz son productos a granel, sobre todo las hojas sueltas.
Quien viene de eleventa ya escribe el código, Enter y la cantidad: con esto, sus mismas teclas sirven en el POS. Y como el
renglón ya entró con 1, preguntar nunca detiene la venta.

## Lo que no cambia

- Un código y Enter agrega uno, o suma uno si ya está en el ticket. El mayoreo entra solo al llegar a su escala.
- Un número y Alt+1 a Alt+6 es un rápido. Ins es «Varios». F2 son las impresiones, que no se cambian aquí.
- Las impresiones (renglón «Impresiones») y el artículo común no cambian de cantidad así, como hoy: lo dice.
- La cantidad tiene el mismo tope que hoy, el de «Varios» y el mostrador: un código que se quedó en el cuadro nunca se toma
  como miles de piezas.

## Lo que falta decidir

| | Pregunta | Recomendación |
|---|---|---|
| 1 | ¿`+` y `−` después del número, sin Enter? | **Sí.** Es lo más rápido y no choca con códigos ni folios |
| 2 | ¿Que lo que se vende a granel pregunte «¿Cuántos?» al entrar sin cantidad? | **Sí, para todos los de granel**, como eleventa. Con una casilla en la ficha (F3) para el que no deba preguntar |
| 3 | En eleventa, la ventanita de granel también deja escribir el **importe en pesos** («dame $20 de listón»). ¿Lo traemos? | **Sí, con `$`:** «¿Cuántos?» acepta `$20` y calcula la cantidad con el precio de ahora. Antes, confirmar en la tienda cómo lo usan |
| 4 | ¿`**` para algo? | **No por ahora.** `+`, `−` y `*` cubren lo pedido; `**` sería una tecla más que aprender |
| 5 | Cuando el renglón elegido no es el último que entró (se movió con ↑ ↓), ¿`5+` va al elegido? | **Sí, al elegido**, como `+` y `−` hoy. La línea de abajo dice cuál es antes de apretar |
| 6 | ¿En el celular? | **Después.** El celular tiene su propia pantalla; primero las cajas |

## Cómo se probaría

- Pruebas de la pantalla de venta: `5+`, `.5+`, `2−` y `40*` sobre el renglón elegido; una fracción en algo por pieza; bajar
  de cero; el permiso de quitar en No; un escaneo justo después de escribir `5`; los códigos de una cifra siguen entrando con
  Enter.
- Lo que se vende a granel: pregunta, Enter deja 1, un escaneo mientras pregunta, `40*` antes no pregunta, el `$`.
- En la caja de Windows, el sábado o domingo: con el teclado numérico y con el lector, en hora tranquila.
