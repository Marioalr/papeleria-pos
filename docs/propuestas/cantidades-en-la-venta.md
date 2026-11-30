# La cantidad en la venta: primero el producto, luego cuántos

> **Propuesta del 2026-11-29, decidida por el dueño ese mismo día (abajo, «Lo que se decidió») y hecha en el PR #250.** Falta
> probarla en la caja de Windows, con el teclado numérico y el lector.
>
> Qué se pidió (dueño, 2026-11-29): que cambiar la cantidad sea tan cómodo como en eleventa, donde un producto a granel abre
> una ventanita para escribir cuánto. Sobre todo para «agrégale medio más» y para poner 30 o 40 piezas sin dejar apretado
> + o −. La idea: escribir el número en el cuadro de captura y que se aplique al renglón elegido, con una señal (`*`, `**`
> o un gesto) para que no se confunda con un código. **Centrada en la fluidez.**

## En corto

Una sola regla nueva: **un número y el mismo signo dos veces (`++`, `--`, `**`) es para el renglón elegido**, en cuanto se
aprieta el segundo, sin Enter. Enter con solo un número sigue siendo un código.

| Se escribe en el cuadro | Qué pasa | ¿Existe hoy? |
|---|---|---|
| **`5++`** | **Suma 5 al renglón elegido** | Nuevo |
| **`.5++`** | **Le suma medio**: «agrégale medio más» | Nuevo |
| **`2--`** | **Le quita 2** (con el permiso de quitar, como hoy) | Nuevo |
| **`40**`** | **El renglón elegido queda en 40** | Nuevo (antes, `40*` y Enter, que sigue) |
| **`$20**`**, `$20*listón 1` | **Lo que alcanza con $20** al precio de ahora: el renglón queda en eso, o se agrega | Nuevo |
| `40*código` o `40*cuaderno` | Agrega 40 de eso | Sí |
| `40` y F11 | El renglón elegido queda en 40, como en eleventa | Sí |
| `+` / `−` con el cuadro vacío | Uno más o uno menos | Sí |

Con eso, el movimiento de eleventa (primero el producto, luego la cantidad) queda en el mismo cuadro, sin abrir ventanas, y
nada de lo que hoy funciona cambia.

## Por qué un número solo no puede ser la cantidad

En la copia de la base de la matriz (2026-10-24, solo leída en la PC de desarrollo) hay códigos de una y dos cifras, y **los
dos más vendidos de las hojas sueltas son de un dígito**: se cobran escribiendo ese número y Enter: juntos, más de mil tickets
en el último año. También hay códigos de 4 y 5 cifras (cartulinas, papel cascarón, confeti). Si `40` y Enter fuera «40
piezas», se dejaría de poder vender por código, y al revés: un código corto podría tomarse como cantidad.

Por eso **Enter con solo un número sigue siendo un código**, como hoy, y la cantidad necesita su señal.

## Por qué el signo doble

Idea del dueño (2026-11-29): «una especie de confirmación, y sirve para no cambiar por si se equivocaron al primer símbolo».

- **El primero avisa y el segundo hace.** Con `5+` escrito todavía no pasa nada: bajo el cuadro sale lo que va a pasar
  («otro `+`: Hoja blanca 40 → 45»). Si era `−`, Retroceso lo corrige antes de que cambie nada.
- **Los tres se escriben igual.** Antes, sumar era `5+` sin Enter y poner era `40*` con Enter; ahora es siempre el número y
  el signo dos veces.
- **Resuelve el `*`.** Con un solo `*`, aplicar al momento rompía `40*` y luego escanear (agregar 40 de algo que todavía no está
  en el ticket). Con `**`, `40*` sigue siendo el principio de «40 de eso» y `40**` es el renglón elegido.
- **No choca con nada.** Ningún código de la base es un número seguido de `++`, `--` o `**`. El único que es `++` no lleva
  número, y los folios para devolver empiezan con el guion (`-118`), nunca terminan con él. El lector nunca teclea dos signos
  tras un número: un escaneo sigue entrando como código.
- **Cuesta una tecla más, la misma.** En el teclado numérico `+`, `−` y `*` están junto a los números: el segundo toque es el
  mismo dedo, sin buscar nada.

## Cómo se comporta

- **El renglón elegido** es el que tiene el cursor del ticket: el último que entró, o el que se eligió con ↑ ↓. Igual que hoy
  con `+` y `−` solos. La línea de abajo dice cuál es antes del segundo signo.
- **Con un signo solo y Enter** (`5+`, `40*`), también se aplica: Enter confirma igual que el segundo signo. `40*` y Enter ya
  hacía eso y lo sigue haciendo.
- **Al cobrar con un signo a medias** (`5+`, `2-` o `$20*` en el cuadro; dueño, 2026-11-29): F12, Enter en «Pagó con» y el botón
  de cobrar no lo aplican, porque el primer signo solo avisa, y tampoco se detienen por él: se borra y se cobra lo que había.
  `40*` sí se aplica antes de cobrar, como siempre.
- **Fracciones** donde el producto las acepta: `.5++`, `0.25++`, `1,5**`. En algo por pieza (`.5++` en un cuaderno) no se
  aplica y lo dice bajo el cuadro: «Los cuadernos se venden por pieza». Lo escrito se queda, para corregirlo.
- **Al bajar de cero** se quita el renglón, como hoy con `−`. Con el permiso de quitar en No, `--` no baja nada y lo dice,
  como hoy.
- **Lo que se ve:** el renglón se ilumina, como al escanear, y bajo el cuadro queda «Hoja blanca: 40 → 45».
- **Mientras el cuadro tiene solo un número**, debajo sale una línea chica con lo que se puede hacer con él: «**40** → `++`
  suma al renglón «Hoja blanca» · `--` le quita · `**` lo deja en 40 · Alt+1 a Alt+6 un rápido · Enter busca el código 40».
  La pantalla del ticket vacío y la ayuda de la búsqueda lo enseñan también.

### El importe en pesos

El dueño: «permitirlo, pero creo que nunca se ha usado». Va donde va una cantidad, con `$` adelante:

- `$20**`: el renglón elegido queda en lo que alcanza con $20 a su precio de ahora (con el mayoreo que le toque).
- `$20*listón 1`: agrega lo que alcanza con $20.
- Se redondea hacia abajo a lo que el producto acepta (tres decimales en lo de granel; piezas enteras en lo de pieza) y la línea
  de abajo dice cuánto queda y en cuánto sale: «$20 → 2.857 m de Listón 1.0 · $19.99».
- Si el renglón tiene mayoreo, se parte de su precio de ahora y se baja hasta que el importe no pase: nunca se cobra más de lo
  dicho.
- `$20*código` con un producto que esta caja todavía no tiene en su copia (dado de alta en otra caja hace un momento) no se agrega:
  su precio no se sabe a tiempo. Lo dice: «escanéalo y luego escribe el importe con `**`».
- En la línea de ayuda sale solo cuando el cuadro empieza con `$`, para no llenarla; también va en la ayuda de la búsqueda.

## Lo que no cambia

- Un código y Enter agrega uno, o suma uno si ya está en el ticket. El mayoreo entra solo al llegar a su escala.
- **Lo que se vende a granel no pregunta nada al entrar** (dueño, 2026-11-29): entra con 1, como hoy, y se ajusta con `**`.
- Un número y Alt+1 a Alt+6 es un rápido. Ins es «Varios». F2 son las impresiones, que no se cambian aquí.
- Las impresiones (renglón «Impresiones») y el artículo común no cambian de cantidad así, como hoy: lo dice.
- La cantidad tiene el mismo tope que hoy, el de «Varios» y el mostrador: un código que se quedó en el cuadro nunca se toma
  como miles de piezas.
- El celular se queda como está (dueño, 2026-11-29).

## Lo que se decidió (dueño, 2026-11-29)

| | Pregunta | Decisión |
|---|---|---|
| 1 | ¿Aplicar sin Enter? | **Sí, sin Enter** |
| 2 | ¿Que lo de granel pregunte «¿Cuántos?» al entrar? | **No pregunta** |
| 3 | ¿El importe en pesos («$20 de listón»)? | **Sí, permitirlo**, aunque casi no se usa |
| 4 | ¿Signo doble (`++`, `--`, `**`)? | **Sí** (propuesta del dueño; arriba, «Por qué el signo doble») |
| 5 | ¿Al renglón elegido aunque no sea el último? | **Sí, al elegido** |
| 6 | ¿En el celular? | **No** |

## Cómo se probaría

- Pruebas de la pantalla de venta: `5++`, `.5++`, `2--` y `40**` sobre el renglón elegido; `5+` y Enter; `5+` y Retroceso no
  cambia nada; `40*` y escanear sigue agregando 40 de eso; una fracción en algo por pieza; bajar de cero; el permiso de quitar
  en No; un escaneo justo después de escribir `5`; los códigos de una cifra y el código `++` siguen entrando con Enter; `$20**`
  y `$20*código`, con y sin mayoreo.
- En la caja de Windows, el sábado o domingo: con el teclado numérico y con el lector, en hora tranquila.
