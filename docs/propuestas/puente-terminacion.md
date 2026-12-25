# Terminar el puente con eleventa: propuesta

> **Aprobada por el dueño el 2026-12-04** («Aprobada»), con el visto bueno de la sesión que fusiona, y sus maquetas también
> («Aprobadas»). El código arrancó el 2026-12-11, en cinco PR (sección 10). Es la segunda versión tal como se aprobó, sin las
> rutas de los archivos de trabajo ni las maquetas, que viven fuera del repositorio.
>
> **Lo que cambió después de la aprobación** (cada cambio lleva su fecha donde va):
> - **2026-12-11, al agrupar** (secciones 2 y 12). La foto, el lugar en el exhibidor, las temporadas y las promociones son de la
>   variante, no del producto: se van con ella, y el producto que queda vacío se desactiva sin nada. Lo decidió la sesión que
>   fusiona al revisar el modelo, *por revisar* con el dueño: lo que decía antes no podía pasar.
> - **2026-12-11, los textos de la trastienda del piloto** (sección 10). Son textos de la pantalla, no un documento: cambian con
>   el código que cambia lo que dicen, los nombres en el PR 1 y el interruptor en el PR 3.
> - **2026-12-11, lo que ya existe solo en el POS** (sección 3.2). Su alta va con su existencia inicial (3.4), en el PR 5: en el PR 2 solo
>   recibe su alta lo que se crea. Si no, el alta entraría allá en cero y la lectura siguiente borraría lo que solo estaba aquí. Lo
>   decidió la sesión que fusiona al revisar el PR 2, *por revisar*.
> - **2026-12-11, la regla de la sección 7, al programarla** (PR 2): para qué envíos vale, el «nombre en eleventa» de lo protegido y un
>   límite conocido. Lo decidió la sesión que fusiona, *por revisar*.
> - **2026-12-11, agrupar dentro del mismo tipo** (sección 2). «Los dos llevan inventario, o ninguno» dejaba pasar un servicio a un
>   cobro de terceros, que tampoco lleva inventario. Se mueve solo a un producto del mismo tipo (`TipoProducto`). Lo pidió la revisión
>   del PR 1 (F2), y la sesión que fusiona dijo que sigue cumpliendo el diseño. Se corrige aquí con el PR 2.
> - **2026-12-11, el interruptor al programarlo** (sección 6, PR 3). Qué sostiene «Terminando de mandar» se acota (N2): los cambios de
>   lo que eleventa ya tiene, las recepciones (y las aperturas, con el PR 4) y las altas que esas esperan; un alta sola ya no lo
>   sostiene. También lo que el diseño no decía: qué baja a eleventa en cada estado, cuándo cuenta que alguien salió de sus
>   pantallas, las dos columnas de antes, la bitácora, una lectura que se cruza con un cambio de estado, y que las herramientas de
>   golpe siguen cerradas aunque esté prendido. Lo decidió la sesión que fusiona al contestar las dudas del PR 3, *por revisar*.

- **Estado:** segunda versión, 2026-12-04 — **implementación completa en `main` (`2cbb6f24`):** PR 1 (#413), PR 2 (#414), PR 3 (`d7e79348`), PR 4 (#434) y PR 5 (#437), más el cuadre del puente (#427). Quedan vigentes para revisión con el dueño los puntos marcados en la sección 12 («Decidido por mí, por revisar») y las observaciones en tienda de la sección 8.
  - La primera la aprobó el dueño («Aprobada»).
  - La sesión que fusiona la devolvió con correcciones (G1 a G5, M1 a M9 y menores) y tres decisiones para el dueño. El dueño
    ya las contestó (sección 11).
  - En la segunda lectura, la sesión que fusiona dio el visto bueno para las maquetas, con dos correcciones (N1 y N2) y ocho
    menores. Ya están escritas aquí tal como ella las propuso, así que no hace falta una tercera lectura.
  - Las maquetas (fuera del repositorio) las aprobó el dueño el 2026-12-04 («Aprobadas»), con lo que
    decidieron al dibujar (nombre «Interruptor con eleventa», horas de 0 a 24, Alt+E en todas sus pantallas).
  - La sesión que fusiona las revisó contra este diseño: lo decidido al dibujar no lo contradice. Pidió dibujar cuatro
    pantallas y corregir textos (P1 a P7 y menores, en su revisión `04-revision-maquetas.md`).
    El dueño contestó los dos puntos que cambiaban lo aprobado (respuestas 8 y 9). Todo eso ya está escrito aquí.
  - Las maquetas v2 (31) tienen el visto bueno final de la sesión que fusiona (2026-12-04), con «Solo el documento» corregido
    como ella lo propuso. No hace falta otra lectura: lo siguiente es el código, empezando por el PR 1.
  - Siguen las maquetas: primero para el dueño y luego para ella.
- **Base:** `main` en 221ed90a. Es solo diseño: no hay código, y nada se probó contra eleventa (sección 8). El código entra en
  2E, antes del central.
- **De dónde sale:** todo está en los archivos de trabajo del diseño, fuera del repositorio:
  - dos estudios del código, `01-que-modificar.md` y `02-revision.md`;
  - la revisión de la sesión que fusiona, `03-revision-sesion-que-fusiona.md`. Cada cosa que corrige lleva su número, por
    ejemplo **(G1)**;
  - la primera versión, `puente-terminacion-v1.md`.
- **Datos:** los ejemplos son inventados. No hay datos de la tienda.

**Lo que pidió el dueño:** que se note todavía menos la diferencia entre usar el POS y usar eleventa. Sus respuestas:
- un solo interruptor temporal por sucursal, que reemplaza a los dos de hoy;
- si el nombre cambia en los dos lados, gana el del POS;
- en «Recibir con factura», una casilla para que el paquete sea producto propio en eleventa;
- va junto con 2E.

## En corto: qué cambia para el dueño

1. **Cada producto tiene su nombre en el POS, y eleventa conserva el suyo.** Renombrar o agrupar en el POS no toca eleventa,
   así que se puede hacer siempre.
2. **Agrupar existe:** «Mover a otro producto…», en la ficha.
3. **El POS da de alta en eleventa lo que se crea aquí,** con su «Nombre en eleventa». Después le manda la existencia que ya
   tiene aquí.
4. **Un paquete puede ser producto propio en eleventa.**
   - Se marca con una casilla en «Recibir con factura». Al convertir una caja que ya existe, el POS pregunta cuántas cajas
     cerradas hay.
   - Se abre en el POS, y eso queda anotado en los dos lados.
5. **Un solo interruptor, «Interruptor con eleventa», que se apaga solo.** Va en seis pantallas, con Alt+E. Avisa qué no
   hacer en eleventa y pone un «!» en Ventas. Los dos interruptores de Configuración desaparecen.
6. **Nada se pierde.**
   - Lo que el POS ya guardó llega a eleventa aunque el interruptor se apague o el servicio se reinicie.
   - Mientras no llega, la lectura de eleventa no lo pisa.
7. **Se quita «Darlo de alta aquí» de Ventas,** lo que sale al escanear un código que no existe. El dueño no lo necesita.

## 1. Los nombres

**Hoy** el nombre del POS y el de eleventa son el mismo:
- con «El POS manda», renombrar aquí cambia la descripción en eleventa;
- con eleventa mandando, renombrar aquí está bloqueado, y la lectura vuelve a poner el nombre de eleventa.

**Con la propuesta:**
- **El POS escribe la descripción de eleventa una sola vez: al darlo de alta.**
- **Cada variante guarda su «nombre en eleventa».** La ficha lo enseña como texto de solo lectura: «En eleventa: …».
- **Cuando alguien cambia el nombre en eleventa:**
  - siempre se actualiza ese «nombre en eleventa»;
  - si el producto no se ha renombrado aquí, el POS lo sigue, como hoy. Así la depuración de nombres sigue llegando;
  - si ya se renombró aquí, se queda el del POS.
- **Cómo se sabe que se renombró aquí:** el nombre del POS ya no es igual al nombre de eleventa guardado.
  - Se comparan como los deja la lectura: sin espacios de más y sin la marca.
  - Solo aplica a productos de una variante, que son los únicos que la lectura renombra hoy.
- **Aviso al dueño:** un producto renombrado aquí ya no toma las correcciones de nombre que le hagas en eleventa.
- **Un error de dedo en el nombre de eleventa** se corrige en eleventa, con el interruptor apagado, y la lectura lo trae.

**Dónde sale cada nombre:**

| Dónde | Qué nombre |
|---|---|
| Ticket del POS, búsqueda, reportes, historial, central y app | El del POS |
| Lo que el POS deja en eleventa (ventas, kardex, ajustes y recepciones) | El de eleventa: el puente ya usa el de allá al escribir |
| La bandeja del puente y los conteos por capturar en eleventa | El del POS, más «en eleventa: …» cuando son distintos (nuevo) |
| Buscar por el nombre de antes | Si el de eleventa es distinto, también se encuentra por él, con la caja principal en línea. Sin conexión, no |

## 2. Agrupar

Es una operación nueva en la ficha: **«Mover a otro producto…»**.
- **Cómo se elige el destino:** con el buscador de siempre, todo con el teclado. Solo se puede mover a un producto del mismo
  tipo, el mismo `TipoProducto`: mercancía con mercancía, servicio con servicio, kit con kit, y cobro de terceros con cobro de
  terceros (2026-12-11).
- **La descripción:** el POS propone la de la variante dentro de su nuevo producto. Enter la acepta y Esc cancela.
- **Lo que se queda con la variante:** precio, códigos, existencia y presentaciones, y también lo que cuelga de ella (abajo).
- **Lo que toma del producto de destino:** marca, departamento, impuesto y clave SAT. La marca sale en el nombre. Si algo de
  esto cambia, la confirmación lo dice.
- **El producto que queda sin variantes** se desactiva.
  - ~~Sus fotos, sinónimos, exhibidor, temporadas y promociones por producto se quedan con él, desactivados. No se mudan.~~
    **Cambio del 2026-12-11:** en el modelo todo eso es de la variante, no del producto (solo la variante dice de qué producto
    es), y los sinónimos son pares de palabras. Así que se va con la variante: su foto, su lugar en el exhibidor, sus temporadas
    y sus promociones. Al producto vacío no le queda nada. *Por revisar.*
  - La confirmación dice lo que se lleva: precio, códigos, existencia y presentaciones, y su foto, su lugar en el exhibidor,
    sus temporadas y sus promociones cuando las tiene.
  - Si cambia el departamento o la marca, la confirmación dice también que desde ahí le tocan las promociones del departamento o
    la marca de destino, y dejan de tocarle las de antes: es un cambio de precio en la caja y no puede pasar callado.
- **Separar** es lo mismo, pero hacia un producto nuevo (P4 de la revisión de las maquetas; va en el PR 1):
  - en la lista de «Mover a otro producto…», la opción **«A un producto nuevo»**, solo para una variante de un producto con
    varias;
  - la confirmación propone el nombre del producto nuevo, que se puede cambiar, y enseña la marca, el departamento, el
    impuesto y la clave SAT, copiados del producto de origen. Un solo Enter.
- **Con cambios sin guardar en la ficha,** «Mover…» pide guardar primero.
- **En eleventa** no cambia nada, ni el departamento: desde el PR 2 («departamentos solo en altas»), un cambio de departamento ya
  no baja a eleventa. Mientras el PR 2 no entraba, con «El POS manda en el catálogo» prendido el departamento nuevo sí bajaba, y la
  confirmación lo decía; el PR 2 quitó esa frase (2026-12-11).
- **Quién:** quien tiene «Productos, precios y etiquetas».

## 3. Altas en eleventa desde el POS

### 3.1 El campo «Nombre en eleventa»

En la ficha, en cada variante que todavía no está en eleventa:
- **Viene lleno** con el nombre del POS (producto, marca y variante), y se puede cambiar.
- **Debajo, en gris y pequeño:** *«Temporal, mientras se use eleventa: así se llamará allá al darlo de alta.»*
- **Se puede cambiar hasta el primer intento de alta.**
  - En ese intento se fijan el nombre, el código y la hora del alta **(G4, N1)**. Se guardan en el POS antes de abrir la
    transacción de Firebird.
  - Así un alta que se reintenta se reconoce a sí misma, aunque entre un intento y otro se le agregue un código de
    fábrica.
  - Mientras eleventa esté caída y no haya habido intento, el nombre se puede seguir corrigiendo.
- **Acepta hasta 255 letras** (sección 8, punto 1) y no acepta caracteres que eleventa no guarda.
- **Si el producto ya está en eleventa,** se ve como texto de solo lectura.
- **En «Nuevo producto»,** con una sola variante, va debajo del nombre.
- **Al recibir con factura (P5):**
  - en «Nuevo producto» y «Variante de…» va en la ficha que se abre dentro de la factura, donde se fija en el primer
    intento;
  - en la caja convertida, que no tiene ficha, es un campo en el renglón de abajo: lleno, de hasta 255 letras y con la misma
    validación. Su alta se hace al «Recibir», así que ahí es la última vez que se puede corregir.

### 3.2 Qué se da de alta y cuándo

- **Lo nuevo se da de alta aunque el interruptor esté apagado.** Hace falta que esta PC tenga permitido escribirle a
  eleventa.
- **Lo que hoy ya está solo en el POS** se da de alta cuando se reciba o se edite, uno por uno, no todo de golpe. Va con su existencia
  inicial (3.4), en el PR 5 (2026-12-11). Mientras tanto, en el PR 2, solo recibe su alta lo que se crea, y la recepción de lo que ya
  existía solo aquí se queda solo aquí.
- **Lo creado con «Darlo de alta aquí»:** esa función de Ventas se quita (respuesta del dueño). Lo que hoy esté «por
  completar» espera a que alguien lo complete en Productos (F3).
- **Dónde se decide si es un alta o un cambio (M6):**
  - **al encolar:** si la variante no tiene producto de eleventa, es un alta. El nombre, el código y la hora se fijan en el
    primer intento (3.1);
  - **otra vez al escribir,** dentro de la transacción de Firebird, como hoy.
  - Puede pasar que un envío nacido como alta resulte ser un cambio, porque el producto ya apareció allá. En ese caso:
    - con el interruptor prendido o terminando de mandar, se escribe;
    - apagado, solo se empareja y allá no se cambia nada.

### 3.3 Que un alta no se duplique (G4)

- **El caso:** con el interruptor apagado, un alta entró a eleventa pero la respuesta no llegó. Hoy la lectura solo empareja
  por código con «El POS manda». Así que daría de alta aquí otro producto, sin código, y el alta original quedaría por
  revisar.
- **La regla (N1 a): el emparejado de un alta pendiente o intentada lo decide una sola parte, el envío.**
  - Cuando la lectura encuentra allá el código de una variante con un alta pendiente o intentada, la deja a un lado, en los
    dos modos. No la adopta como producto nuevo, no la empareja y no le mueve la existencia. Así no nace el duplicado.
  - El envío, al reintentar, compara contra el «nombre en eleventa» fijo, no contra el nombre del POS.
- **Cuándo un alta «insertó de verdad» (N1 b):**
  - cuando insertó en este intento;
  - o, en un reintento, cuando el producto que encontró lleva la marca del alta propia: su recibo «Alta inicial» con la hora
    y la caja de este envío. Los conteos ya reconocen lo del POS por producto y hora.
  - Sin esa marca, el producto ya estaba allá. Se empareja y vale la existencia de eleventa.
- **Si el envío se empareja solo, sin pantalla (N1 c)** (un alta que resultó ser un producto que ya estaba), quedan anotadas
  las dos cantidades, la del POS y la de eleventa, para quien revise la bandeja.
  - **Es una nota, no un envío «por revisar» (P7).** Se quita con «Ya lo revisé» y no protege ni detiene nada: la regla de
    la sección 7 no la cuenta, así que la lectura de eleventa sigue con esa variante. El chip lo cuenta aparte: «1 por
    revisar · 1 para ver».

### 3.4 La existencia del alta (G1, M1, M2)

**Hoy el alta deja el producto en 0 en eleventa,** a propósito: así la mercancía nunca entra dos veces
(`recibir-mercancia-con-eleventa.md`, «El alta con existencia»). Pero la lectura siguiente pone el POS en 0, y se pierde lo
que había solo aquí.

**La propuesta,** la que recomienda la sesión que fusiona:
- el alta sigue en 0, como hoy;
- en la misma transacción del POS en que se guarda el emparejado, se encola un envío de **«existencia inicial»**. Es un ajuste
  relativo, con su marca y sus reintentos, y no escribe en eleventa nada que no se haya observado.

**Cuánto lleva:**
- **La cuenta:** la existencia del POS menos lo que todavía no llega a eleventa de esa variante, con su signo. Eso incluye
  ventas, devoluciones, recepciones y conteos.
- **Cómo se calcula:** con la misma función que usa la lectura (`BandejaAsync`). Así, la lectura siguiente no mueve nada.
- **Ejemplo:** había 8 solo en el POS, se vendió 1 y llegan 5 con factura, así que el POS tiene 12.
  - Todavía no llegan la recepción (+5) ni la venta (−1). La venta sí resta allá, porque el producto se busca al mandar. En
    total, +4.
  - La existencia inicial es 12 − 4 = 8.
  - Eleventa queda con 0 + 8 + 5 − 1 = 12.

**Reglas:**
- **En «Nuevo producto»** se ofrece «¿Cuántas hay?» (P3). Lo que se escribe es la existencia del POS y sale como existencia
  inicial, con las mismas reglas, también con el interruptor apagado.
- **Mientras la existencia inicial esté pendiente,** la lectura la cuenta como cualquier envío que no ha llegado.
- **Si da 0 o menos,** no se manda nada y el alta se queda en 0. Pasa cuando el POS vendió sin existencia.
  - Ahí la lectura siguiente sí mueve el POS: toma lo de eleventa y el negativo se borra.
  - Ejemplo: −2 aquí y una recepción de 5 por llegar. Eleventa queda con 5, y el POS sube de 3 a 5.
- **Solo vale cuando el alta insertó de verdad** (3.3). Si el producto ya estaba allá y solo se emparejó, vale la existencia de
  eleventa. «Emparejar con …» enseña las dos cantidades.
- **Mientras un alta tenga un intento incierto,** las ventas de esa variante esperan en la bandeja.
  - «Incierto» es un intento del que no se sabe el resultado. Se resuelve en la siguiente conexión.
  - Un alta que queda «por revisar» (un rechazo cierto) ya no detiene las ventas: salen como artículo común, como hoy. Si no,
    un ticket se quedaría fuera del corte de eleventa sin plazo.
- **Para los conteos del celular (M2):** el ajuste de la existencia inicial se guarda como «del POS». Así, un conteo hecho
  antes del alta no lo toma por «llegó mercancía a eleventa». El recibo «Alta inicial» sigue en 0.
- **Una devolución hecha después del alta, de una venta que salió como artículo común:**
  - no regresa nada allá;
  - la pieza devuelta se pierde de la existencia en los dos lados hasta el siguiente conteo;
  - se acepta porque es raro: una venta de antes del alta, devuelta después. *Por revisar.*

## 4. Paquetes como producto propio en eleventa

**Para que eleventa lleve la existencia del paquete aparte, en el POS el paquete tiene que ser su propia variante.** Hoy un
paquete es una «presentación» de la pieza, y las presentaciones no tienen existencia propia.

**La casilla «Producto propio en eleventa»** va en «Recibir con factura» y se marca con Espacio.
- **Con «Nuevo producto» o «Variante de…»:** la casilla solo cambia qué precarga la ficha que se abre dentro de la factura:
  la variante del paquete, en vez de una pieza con su caja. Como hoy, el producto se crea al guardar esa ficha (Ctrl+Enter),
  antes de «Recibir», y el renglón queda emparejado. Ese guardado encola el alta en eleventa en ese momento, con el
  interruptor en cualquier estado (3.2 y G3). Es el caso más común: paquetes que no existen ni aquí ni allá.
- **Con un renglón emparejado con la caja de una pieza que ya existe (M4):**
  - **La caja vieja no se borra:** se queda oculta, con su historia. El POS no deja quitar una presentación usada en ventas,
    compras, conteos de compra u órdenes, y casi siempre ya se usó. Las compras cerradas no se reescriben.
  - **La variante nueva se lleva** los códigos de la caja y su liga con el proveedor.
  - **El precio:** la variante nueva nace con el precio de la caja. Si la caja no tenía precio propio, la casilla lo pide en el
    renglón. Sin precio, el alta quedaría por revisar y atoraría la recepción de esa factura.
  - **Las cajas cerradas que ya hay** (respuesta del dueño: «Preguntar cuántas hay»):
    - al convertir, el POS pregunta «¿Cuántas cajas cerradas hay?»;
    - esas cajas pasan de piezas a paquetes en los dos lados, con el mismo envío de «Abrir un paquete», al revés;
    - si la respuesta es 0, no se mueve nada;
    - si las cajas que se dicen suman más piezas de las que hay aquí, la pantalla lo avisa antes de dejar la pieza en
      negativo en los dos lados;
    - con «Emparejar con …» no se pregunta: vale la existencia de eleventa.
  - **La existencia inicial del paquete convertido da 0.** Lo que tiene el POS (las cajas cerradas y lo recibido) sigue por
    llegar: la apertura al revés y la recepción. Es el caso que más se va a probar.
  - **Otros borradores de factura** con un renglón emparejado con la caja ya oculta pasan a la variante nueva, y al abrirlos
    se avisa. *Por revisar.*
- **Antes de ofrecer la casilla,** el POS busca si eleventa ya tiene ese código. Si lo tiene, ofrece «Emparejar con …» en vez
  de dar de alta otro.
- **Al «Recibir», solo para la caja convertida** (la casilla sobre una caja que ya existe): se crea la variante, se da de
  alta con su «nombre en eleventa» y entra lo recibido en paquetes. La recepción espera a que el alta entre, como hoy. Con
  «Solo el documento» la caja no se convierte: el renglón sigue emparejado con la caja de siempre.

**Después:**
- vender un paquete baja el paquete, aquí y en eleventa;
- las piezas no se descuentan allá cuando bajan aquí (respuesta 3 del dueño);
- la siguiente factura ya trae el paquete emparejado;
- «Solo emparejar», para las facturas viejas del grupo 3C, no ofrece la casilla.

**Abrir un paquete en el POS,** con el interruptor prendido (respuesta del dueño: «En el POS, ya»):
- **Qué hace:** en el POS baja el paquete y suben las piezas. En eleventa van dos ajustes en una sola transacción: si uno no
  entra, no entra ninguno.
- **Mientras está pendiente o por revisar (M3),** la lectura lo cuenta en las dos variantes. Si no lo contara, regresaría el
  paquete y quitaría las piezas.
- **Si a alguna de las dos variantes le falta el alta,** la apertura espera. Abrir hacia una pieza que solo está en el POS
  encola primero su alta.
- **Si allá el paquete queda en negativo,** entra igual. La existencia del POS es la referencia, y el negativo de eleventa es
  el mismo caso que A11-01.
- **Los ajustes se guardan como «del POS»,** así que no descartan conteos del celular por «ajuste a mano».
- Queda anotado en la bitácora.
- **Solo aplica a un paquete que es su propia variante.** Una caja que sigue siendo presentación no se abre: al venderla ya
  bajan sus piezas.

## 5. La bandeja: que nada se pierda (G2, G3, G5)

Va antes del interruptor y en su propio PR. Es lo que hace seguro que el interruptor se apague solo.

- **Cada guardado encola lo suyo en la misma transacción (G3).**
  - Hoy, guardar un producto no pone nada en la bandeja: la vuelta lo descubre por versión, cada 30 segundos.
  - Un reinicio o un apagado en esa ventana dejaría el cambio solo en el POS, y la lectura lo pisaría.
  - Las recepciones ya se encolan así.
- **Lo que está en la bandeja se manda siempre (G2 a),** con el interruptor en cualquier estado y después de un reinicio. El
  interruptor solo decide si se puede editar algo nuevo que baje a eleventa.
- **La lectura no pisa una variante con un envío pendiente o por revisar,** en los dos modos (G2 c).
  - Lo revisa en la base, así que también vale para la herramienta `sincronizar-eleventa`, que corre fuera del servicio.
  - Hoy solo lo hace con «El POS manda».
- **Los departamentos se crean allá solo dentro de un alta, y nunca se cambian ni se borran desde aquí (G5).** Es lo que el
  dueño contestó: «Solo en altas».
  - Un cambio de producto ya no crea departamento allá ni escribe `DEPT`.
  - Se quitan los reencolados en masa (`SincronizacionEleventa.cs:279`, `:395-398` y `:417-428`;
    `CatalogoParaEleventa.cs:652-667`).
  - Desactivar o renombrar un departamento aquí no toca eleventa. Hoy, desactivarlo lo borra allá y manda sus productos a
    «Sin Departamento» (`EnvioEleventa.Catalogo.cs:368-375`). Eso choca con la regla del dueño del 2026-11-30.
  - Lo que ya está en eleventa se queda con su departamento de allá.
- **Con el interruptor prendido, la lectura no pisa ni vuelve a mandar nada del catálogo.** La existencia sí se sigue
  aplicando; si no, lo vendido en eleventa no bajaría aquí.

## 6. El interruptor temporal

**Uno por sucursal.** Reemplaza «El POS manda en el catálogo» y «Recibir mercancía en el POS».
- En Configuración › Inventario solo queda un renglón, con su estado y «Apagar ahora».
- El tercer interruptor, «Mandar los conteos a eleventa», sigue aparte y no cambia.

**Se llama «Interruptor con eleventa».** Las horas se escriben de 0 a 24, como en el resto de la caja.

**Dónde se prende:** arriba de Productos (la ficha), de «Agregar inventario», de «Recibir mercancía», de «Compras y notas»,
de «Recibir con factura» y de «Abrir un paquete». Son seis.
- **Inventario enseña siempre esas tarjetas (M8),** también con el interruptor apagado. Hoy las esconde. Cada tarjeta lleva
  una etiqueta con el estado: apagado, prendido o terminando de mandar.
- **La tecla es Alt+E en las seis.** Ninguna la usa, y va también en la barra de abajo.
  - Se lee como Alt+N en `teclaDePagina`, con `altKey && !ctrlKey && !metaKey`, para que AltGr+E siga escribiendo.
  - La confirmación se abre en la misma franja, no en una ventana encima.
  - Desde apagado o desde «Terminando de mandar», Alt+E enseña siempre el aviso de abajo. Solo «Prenderlo otra vez» lo
    salta (más abajo, «Si se apaga a media captura»).
  - Apagarlo con Alt+E desde la franja no pregunta, salvo que otra caja esté capturando en una de esas pantallas: entonces
    pregunta lo mismo que «Apagar ahora».
- **«Recibir mercancía» y «Compras y notas» van juntas (respuesta 8 del dueño).** Lo que se cuenta a ciegas entra al cerrar
  la compra en «Compras y notas» (`RegistroCompras.CerrarAsync`). Si solo una estuviera bajo el interruptor, lo contado no
  entraría ni aquí ni allá.
  - Capturar la nota (renglones, XML o PDF) no pide el interruptor, como hoy. «Cerrar» sí, con el flujo de «Si se apaga a
    media captura», salvo una cosa: con el interruptor apagado, «Cerrar» enseña el aviso de prender, porque quien captura la
    nota no lo había visto. Ya prendido, regresa a la confirmación de siempre: la compra no se cierra sola. *Decidido al
    dibujar, por revisar.*
  - Una compra contada que espera su nota no es un envío: no sostiene «Terminando de mandar» ni el «!».
- **«Recibir con factura» con el interruptor apagado (respuesta 9 del dueño):**
  - se puede cargar el XML, escribir «Llegó», emparejar y guardar. Nada va a eleventa ni mueve existencias, y esos
    guardados no cuentan para el reloj;
  - «Nuevo producto» y «Variante de…» funcionan como hoy: abren la ficha dentro de la factura, y al guardarla el producto
    ya existe y su alta va en camino (3.2 y G3). Al llegar a «Recibir», ese producto ya está en los dos lados, o va en
    camino;
  - la casilla de la caja convertida se puede marcar. La conversión y su alta se hacen al recibir, solo si se prende;
  - al oprimir «Recibir», pregunta con dos opciones a la vista. Esta pregunta reemplaza a la confirmación de «Recibir» de
    hoy y dice que no se deshace. Con el interruptor prendido sigue la confirmación de siempre:
    - **«Prenderlo y recibir aquí»** (Enter): sigue el aviso y la lectura, como al prender, y al terminar de leer recibe sin
      otra pregunta: entra lo que llegó, aquí y allá. La recepción espera a que entre un alta pendiente, como hoy. Si se
      apagó mientras se capturaba, no repite el aviso, como «Prenderlo otra vez». Esc durante la lectura regresa a la
      factura sin recibir. Si eleventa no contesta, prende con aviso y recibe: la recepción espera en la bandeja (M7);
    - **«Solo el documento: la mercancía se captura en eleventa con su F4»** (Alt+D, nunca Enter). Los productos nuevos de
      la factura ya están en eleventa (o van en camino), así que allá se captura lo que llegó, sobre ese producto: no hay
      duplicado y nadie lo da de alta a mano. La caja marcada como producto propio no se convierte. *Decidido, por
      revisar* (lo recomendó la sesión que fusiona);
    - Esc cancela.
- **Al prenderlo,** pregunta con este aviso (Enter prende, Esc no):

  > **No modifiques nada en eleventa mientras esté prendido: puede causar problemas.**
  > En eleventa sí puedes: vender, cancelar y devolver, entradas y salidas de efectivo, y el corte.
  > No: productos, precios, departamentos, recibir mercancía (F4), ajustes de inventario ni eliminar.
  > Se apaga solo 5 minutos después de salir de esta pantalla, o tras 15 minutos sin guardar nada.

- **Antes de prenderse, lee eleventa.** Mientras lee dice «Leyendo eleventa…». Esc cancela el prendido: no lo prende sin
  leer.
- **Si eleventa no contesta** (respuesta del dueño: «Prender con aviso», M7):
  - se prende sin esa lectura, y el «!» dice que eleventa no contesta;
  - lo guardado espera en la bandeja y llega cuando eleventa vuelva;
  - «Terminando de mandar» dura hasta entonces.
- **Ya prendido,** la franja dice desde cuándo, quién lo prendió y a qué hora se apaga. Esa hora se recorre con cada guardado.
  La misma tecla lo apaga.
- **La ficha** vuelve a cargar qué campos están bloqueados cada vez que el interruptor cambia, no solo al abrirse.
- **Con el interruptor apagado,** «Agregar inventario», «Recibir mercancía» y «Abrir un paquete» se abren pero no capturan:
  una línea dice cómo prenderlo. En la ficha, lo que baja a eleventa de lo que ya está allá (precio, costo, códigos y «Se
  vende») conserva su candado «Se cambia en eleventa». Lo que todavía no está en eleventa no lleva candados.
- **El renglón de Configuración › Inventario** enseña el estado: apagado; prendido, con quién lo prendió, dónde se está
  usando y «Apagar ahora»; o «Terminando de mandar: faltan N», sin «Apagar ahora».

**Se apaga solo** (*decidido, por revisar*):
- 5 minutos después de que nadie está en una de esas pantallas. Basta con que una caja siga en ellas para que siga prendido.
  En Productos cuenta la página F3, no la ficha abierta;
- tras 15 minutos sin guardar nada. En «Recibir con factura», con el interruptor prendido, cada renglón se guarda solo, así
  que capturar cuenta.

**Tres estados:**
- **Prendido.**
- **Terminando de mandar:**
  - **qué lo sostiene (N2):** ~~solo los envíos que siguen reintentando solos y que nacieron con el interruptor prendido.
    Son los cambios, las recepciones, las aperturas y sus altas.~~ **Acotado el 2026-12-11** (la sesión que fusiona, al
    contestar las dudas del PR 3; *por revisar*): los envíos que siguen reintentando solos de tres clases. Son los cambios de
    lo que eleventa ya tiene, las recepciones (y, con el PR 4, las aperturas) y las altas que esas esperan.
    - Un alta sola no lo sostiene ni pone el «!», haya nacido con el interruptor prendido o apagado: lo nuevo se da de alta
      en cualquier estado (3.2). Solo cuenta si una recepción la espera.
    - Lo «por revisar» tampoco lo sostiene. A esa variante la protege la regla de la sección 7: se ve en la bandeja, y le
      avisa a quien puede destrabarla, sin el texto de «no modifiques nada».
    - Una baja que espera a una venta en pantalla de eleventa tampoco lo sostiene, porque puede durar días con un ticket
      apartado allá. La protege la misma regla, y la bandeja lo dice.
  - no se edita;
  - el «!» dice «faltan N cambios por llegar», y N cuenta solo lo que lo sostiene (P6). Si algo tarda, dice por qué, con
    algo que sí lo sostiene, por ejemplo: «eleventa no contesta desde las 16:31» o «una recepción espera a que entre su
    alta». Una baja que espera a una venta de eleventa se ve en la bandeja, no aquí;
  - desde aquí se puede volver a prender;
  - la lectura no corre en modo «pisa» **(M7)**.
- **Apagado.**

**El estado vive en la memoria del servicio, con dos reglas (G2 b y d):**
- **al arrancar,** si queda en la bandeja algo de lo que sostiene «Terminando de mandar» (arriba), el estado es ese, no
  «Apagado»;
- **el «!» se recalcula al arrancar:** se quita, o se pone con la hora correcta. Es un renglón de la base: si no se
  recalcula, diría una hora vieja. **Al programarlo (2026-12-11):** no se guarda. Se calcula cada vez que se piden los
  avisos, con la hora que el servicio de verdad aplicará (respuesta 5 de la sesión que fusiona), así que nunca dice una hora
  vieja, tampoco después de un reinicio.

**Cada cambio de estado deja su renglón en la bitácora:** quién, cuándo y por qué (lo prendió, lo apagó a mano, se venció o
se reinició el servicio). La bitácora sí viaja al central. **2026-12-11** (respuesta 9 de la sesión que fusiona): también al
pasar a «terminando de mandar» y a «apagado» cuando termina de mandar, con la sucursal y la caja donde se prendió. El central
rearma el estado con esos renglones.

**Si se apaga a media captura (M8):**
- **quién lo revisa:** el servicio, al guardar, en la misma operación. No la pantalla;
- al guardar, la pantalla lo dice y ofrece prenderlo otra vez con Enter, o salir sin guardar con Esc;
- **lo tecleado no se pierde.** Al prender se vuelve a leer eleventa, y la ficha puede quedar con una versión vieja. Si hay un
  choque de versión, gana lo tecleado y la pantalla avisa qué cambió allá;
- **«Prenderlo otra vez»** lee eleventa sin repetir el aviso: quien estaba capturando ya lo vio. Esc durante la lectura
  regresa a la pantalla con lo tecleado. Si eleventa no contesta, prende con aviso, como al prender. Después falta guardar:
  no se guarda solo;
- vale igual en la ficha, «Recibir mercancía», «Agregar inventario», «Abrir un paquete» y, al «Cerrar», en «Compras y
  notas»;
- en «Recibir con factura» vale para «Recibir», no para cada renglón. Con el interruptor apagado, «solo el documento» se
  elige en la pregunta de «Recibir»: nunca pasa sin que alguien lo elija.

**El «!» en Ventas** sale en todas las cajas del POS mientras está prendido o terminando de mandar:
> No modifiques nada en eleventa: solo vender. Se apaga solo a las 16:35.

En las PC de eleventa no sale nada: ahí solo cuenta lo que se le diga a quien atiende.

**Las herramientas de golpe siguen bloqueadas en el piloto,** como hoy: «Cambiar precios de varios», «Productos en Excel» y
Temporadas. **2026-12-11** (respuesta 7 de la sesión que fusiona, *por revisar con el dueño*): con el interruptor en
cualquier estado, también prendido. Con «El POS manda en el catálogo» se abrían: eso deja de poderse.

**Permisos, solo Puede/No (M9):**

| Qué | Quién |
|---|---|
| Prender | Quien tiene el permiso de la pantalla donde se prende (respuesta 4 del dueño). Incluye a un cajero con «Agregar inventario». En «Compras y notas», quien tiene «Costear compra» |
| «Apagar ahora» | Quien puede prenderlo. Si otra caja está capturando en una de esas pantallas, lo avisa y pide confirmación. *Por revisar* |
| Destrabar un envío por revisar | Como hoy: «Configuración de la tienda», y para recepciones, «Recibir con factura: modificar lo que llegó». El cajero que lo prendió no puede: el «!» le dice que avise |

**Al programarlo (2026-12-11, PR 3).** Lo decidió la sesión que fusiona al contestar las dudas del PR 3, *por revisar*, salvo
lo que dice otra cosa:
- **Qué baja a eleventa en cada estado** (respuesta 1):
  - el alta de lo que se crea aquí entra a la bandeja con el interruptor en cualquier estado, y un alta en camino se
    reintenta en cualquier estado;
  - los cambios de lo que eleventa ya tiene entran solo con el interruptor prendido;
  - lo que ya existía solo en el POS espera al PR 5 (3.4);
  - un envío que nació como alta y resulta ser un cambio (eleventa ya tenía ese código y no es su alta, M6) se escribe solo
    prendido o terminando de mandar. Apagado, solo se empareja. **Límite conocido:** lo que no lleva inventario no deja el
    recibo «Alta inicial», así que de un alta suya que ya había entrado no se sabe que es suya: apagado, solo se empareja.
- **Cinco pantallas en el PR 3** (respuesta 6): «Abrir un paquete», con su franja y su Alt+E, llega con el PR 4. Mientras
  tanto, su tarjeta sigue cerrada en el piloto.
- **«Leyendo eleventa…»** (respuesta 4) es la lectura completa, la de cada pocos minutos. Esc no lo prende. Si eleventa no
  contesta en la espera de siempre de su lectura, se prende con aviso (M7). El ensayo en seco de «Quién manda en el catálogo»
  se va con esa pantalla.
- **Cuándo cuenta que alguien salió** (respuesta 5): cada pantalla abierta manda un latido cada 30 segundos y avisa al
  cerrarse o al dejarse; los 5 minutos cuentan desde ahí. Una caja que desaparece sin avisar (se apagó o perdió la red) cuenta
  como salida 70 segundos después de su último latido.
- **Las dos columnas de antes** (respuesta 3): `ElPosMandaEnElCatalogo` y `RecibirEnElPos` se quedan en la base, en falso, y
  ya no se leen. El primer arranque con el PR 3 las pone en falso si alguna estaba prendida, con su renglón en la bitácora. Se
  quitan con la entrega 6.2 del central.
- **Dónde vive** (respuesta 8): en la memoria del servicio de la caja principal. Fuera de él (la herramienta
  `sincronizar-eleventa`) está apagado: `sincronizar-eleventa` no se corre mientras el servicio lo tiene prendido o
  terminando de mandar.
- **Una lectura que se cruza con un cambio de estado** (E2): manda el estado al guardar la lectura, no al empezar. Prendido o
  terminando de mandar, de esa lectura solo se aplica la existencia, y lo del catálogo se descarta.
- **La lectura con el interruptor prendido o terminando de mandar** ya no regresa a la bandeja el precio ni la baja que
  cambiaron en eleventa (E1 de la revisión del PR 2). Lo distinto allá se queda así mientras dure, con el aviso de no tocar
  nada en eleventa; ya apagado, manda eleventa (sección 7). Eso cierra A11-03.
- **Prenderlo pide** en la caja principal el puente escribiendo y la opción de la PC del catálogo desde el POS, también para
  recibir: son los requisitos que pedía «El POS manda en el catálogo», y el interruptor es uno solo. *Al programarlo; lo
  revisa la sesión que fusiona con el PR 3.*
- **Sin migración,** y nada nuevo que observar en eleventa (sección 8).

## 7. Qué se queda cuando el interruptor se apaga (M5)

Al apagarse, eleventa vuelve a mandar, y lo que el POS ya escribió allá ya está allá.

**Regla:** la lectura no pisa ningún dato de una variante que tenga un envío pendiente o por revisar, hasta que se
resuelva.

**Al programarla (2026-12-11, PR 2; la sesión que fusiona, *por revisar*):**
- La regla es para los envíos del catálogo (de producto). La existencia se aplica siempre: la de eleventa más lo que todavía no llega.
- Tampoco se mueve su «nombre en eleventa»: si se guardara sin seguir el nombre del POS, la lectura siguiente creería que aquí se
  renombró.
- Cuando un envío entra, el puente escribe el «nombre en eleventa» solo en un alta, o si estaba vacío. Uno ya guardado solo lo mueve la
  lectura: si el envío lo moviera, la lectura siguiente tomaría la variante como renombrada aquí.
- **Límite conocido:** un nombre que se cambia en eleventa mientras el POS manda queda como «renombrado aquí», y el POS deja de
  seguirlo. Se arregla renombrándolo aquí.

| Dato | Mientras está prendido | Al apagarse |
|---|---|---|
| Nombre | El del POS; no baja | El de eleventa solo actualiza «En eleventa: …» (sección 1) |
| Precio y mayoreo | Los manda el POS | Los de eleventa, salvo con un envío pendiente o por revisar |
| Activo o baja | Lo manda el POS. La baja espera si una caja de eleventa tiene ese producto en una venta en pantalla | Lo de eleventa, salvo con un envío pendiente o por revisar |
| Código de la pieza | Algo que ya está en eleventa no cambia de código desde el POS: es su llave allá, y la lectura lo regresaría | El de eleventa |
| Códigos extra y presentaciones | Solo del POS | Solo del POS |
| Promociones por cantidad de eleventa | No se tocan | Las de eleventa |
| Departamento, mínimos y máximos | Solo del POS. El departamento baja solo en el alta | Solo del POS |
| Existencia | Se aplica siempre: la de eleventa más lo que todavía no llega | Igual |

## 8. Por observar en eleventa

Se observa en sábado o domingo, con el producto de prueba o sobre la copia, nunca contra la base de la tienda desde aquí.

1. Cuántas letras acepta la descripción en la ventana de producto. El esquema de prueba dice 255, pero el departamento, que
   también dice 255, se cortó a 20.
2. Qué hace eleventa con una letra que no puede guardar: si la cambia por «?» o falla.
3. **La más importante:** una venta en pantalla de eleventa con una recepción o un ajuste del POS entre escanear y cobrar.
   ¿Al cobrar, resta sobre lo que hay o escribe lo que leyó al escanear?
4. Un cambio de precio del POS mientras el producto está en una venta en pantalla de eleventa: ¿qué precio cobra?
5. Cómo vende y abre la tienda un paquete que ya es producto propio. Si usa los «kits» de eleventa, hoy el puente no los
   recibe.
6. Si eleventa deja vender un producto en 0 o en negativo.
7. Una recepción grande del POS mientras eleventa cobra uno de esos productos: ¿el cobro espera, falla o le enseña un error
   al cajero?
8. Un ajuste relativo justo después del alta de un producto por pieza: la existencia inicial.

## 9. Vender en eleventa con el interruptor prendido

**Lo que queda cubierto:**
- **La existencia:** el POS escribe restas, sumas o un valor calculado en el mismo instante, que se reintenta si choca. Lo
  vendido en eleventa llega al POS en la lectura siguiente.
- **Los productos:** una venta de eleventa no los toca.
- **Las bajas:** una baja espera si una caja de eleventa tiene ese producto en una venta en pantalla.

**Lo que solo cubre el aviso** («el riesgo es de quien lo prende»):
- recibir con F4 en eleventa: la mercancía entra dos veces;
- un ajuste o un conteo hecho a mano en eleventa;
- un precio editado en eleventa: se queda el del POS si ese producto se toca aquí;
- un alta hecha en eleventa: el POS la adopta, o la empareja si el código coincide;
- eliminar en eleventa algo que el POS está mandando;
- una venta que deja la existencia en negativo (A11-01).

## 10. Cómo se parte y cuándo entra

**Dentro de 2E, después de sus dos PR previstos** (el arreglo de la lectura y el historial de ventas de eleventa):

1. **«Nombre propio y agrupar».** Lleva una columna y funciona con los interruptores de hoy.
2. **«La bandeja sin interruptor»** (sección 5):
   - encolar al guardar;
   - mandar siempre lo encolado;
   - que la lectura no pise lo pendiente en ningún modo;
   - departamentos solo en altas;
   - que la lectura deje a un lado lo que tenga un alta pendiente o intentada (N1 a). Por eso este PR ya lleva la
     migración del nombre, el código y la hora fijos del alta.

   Se separa del PR del interruptor, que con esto sería demasiado grande (G3).
3. **«Interruptor temporal»** (sección 6). Quita los dos de hoy, así que cambia muchas pruebas: se usan en 12 archivos.
4. **«Abrir un paquete con eleventa».** Va antes de «Altas y paquetes», porque convertir una caja usa su mecanismo al revés.
   También va antes de 3C.
5. **«Altas y paquetes»:** el campo «Nombre en eleventa», la existencia inicial, la casilla y la conversión, y quitar «Darlo
   de alta aquí» de Ventas.

**Los cinco van antes del central** (respuesta 1 del dueño): son parte de 2E y de la compuerta.

**Lo que sale del primer PR de 2E:** A0-01, A11-53 y A11-03. Siguen abiertos en `main` hasta que entren «La bandeja sin
interruptor» y «Interruptor temporal».

**Con qué choca:**
- **2D:** «Nombre propio» toca la ficha, igual que 2D por la bitácora del costo. Va después de 2D.
- **2A:** el interruptor toca Configuración. Va después de 2A.
- **3B y 3C:** tocan las pantallas de inventario, las de facturas y «Abrir un paquete». Ellos rebasan sobre estos PR.
- **`ApiConfiguracion.cs`:** el corte es mayor que el que tiene asignado 2E.
- **`PantallaVenta.razor`:** quitar «Darlo de alta aquí» es un cambio chico en un archivo de 3A. El modo compacto ya está en
  `main` (#343, 35dba4db): «Altas y paquetes» rebasa sobre él, y 3A sobre los dos.

**Para el PR 2 de 2E:** `ImportacionFinal` vive en las herramientas, fuera de los archivos de 2E. Hay que moverlo para que el
servicio lo corra poco a poco.

**Para el central (la entrega 6.2, «un solo catálogo»):**
- Su diseño da por hecho que «El POS manda» es permanente. Con el interruptor temporal, un cambio de catálogo que baje del
  central a una tienda con eleventa no llegaría a eleventa.
- El panel ve el estado del interruptor por los renglones de la bitácora, que sí viajan. Así lo propone la sesión que
  fusiona, que es la que diseña el central.
- Hoy no estorba, porque la 6.2 va después del central en uso, pero queda anotado para su diseño.

**Los documentos** se corrigen en un PR antes del código:
- `recibir-con-factura.md`;
- `recibir-mercancia-con-eleventa.md`, que nombra los interruptores viejos en varias partes, y su «El alta con existencia»;
- las decisiones 2 a 4 y la sección A de `central-catalogo-unico.md`;
- `plan.md` y `tramites.md`;
- ~~los textos de la trastienda del piloto~~. **Cambio del 2026-12-11:** son textos de la pantalla; cambian con el código que
  cambia lo que dicen: los nombres en el PR 1 y el interruptor en el PR 3.

## 11. Respuestas del dueño (2026-12-04)

**Sobre la primera versión:**
1. ¿Detiene el central? «Sí, antes del central».
2. El departamento en eleventa: «Solo en altas».
3. Abrir un paquete: «En el POS, ya».
4. ¿Quién prende el interruptor? «El de la pantalla».

**Sobre la revisión:**

5. Las cajas cerradas al convertir una caja en producto propio (M4): «Preguntar cuántas hay».
6. El alta rápida de Ventas (M6): el dueño preguntó si era la de «cuando agrego un código y me sugiere crear un producto», y
   dijo: «esa función no la necesito». Se quita «Darlo de alta aquí» de Ventas.
7. Si eleventa no contesta al prender (M7): «Prender con aviso».

**Sobre las maquetas** (el dueño las aprobó: «Aprobadas»):

8. «Compras y notas» bajo el interruptor, junto con «Recibir mercancía»: «Las dos».
9. «Recibir con factura» con el interruptor apagado: «Preguntar al recibir».

## 12. Decidido por mí, por revisar

- Los tiempos: 5 minutos fuera de la pantalla y 15 sin guardar.
- Renombrar y agrupar se permiten con el interruptor apagado.
- Lo nuevo se da de alta en eleventa aunque el interruptor esté apagado.
- La existencia inicial va como ajuste relativo después del alta, como recomienda la sesión que fusiona.
- Una devolución de una venta de antes del alta no regresa nada a eleventa.
- «Apagar ahora» lo puede usar quien puede prenderlo.
- Qué sostiene «Terminando de mandar» y el «!» (N2): solo lo que nació con el interruptor prendido y sigue reintentando. Un
  alta con el interruptor apagado, lo «por revisar» y una baja que espera no ponen el «!». Va en las maquetas para el dueño.
  Acotado el 2026-12-11 por la sesión que fusiona (sección 6): los cambios de lo que eleventa ya tiene, las recepciones y las
  altas que esas esperan; un alta sola no.
- ~~Al agrupar, lo que cuelga del producto que queda vacío se queda con él, desactivado.~~ Al agrupar, lo que cuelga de la
  variante se va con ella y el producto vacío se desactiva sin nada (2026-12-11, la sesión que fusiona).
- Los borradores de factura con la caja oculta pasan a la variante nueva, con aviso.
- La búsqueda encuentra también por el nombre de eleventa, con la caja principal en línea.
- Las herramientas de golpe siguen bloqueadas en el piloto.
- En «Recibir con factura» apagado, la casilla de alta se puede marcar y el alta solo se hace con «Prenderlo y recibir
  aquí».
- Con «Solo el documento», los productos nuevos de la factura ya se crearon al guardar su ficha (como hoy) y su alta va en
  camino; solo la caja convertida se queda sin convertir (lo recomendó la sesión que fusiona).
- En «Compras y notas», «Cerrar» con el interruptor apagado enseña el aviso de prender (decidido al dibujar).

## Para quien programe

**Fuente técnica:** los archivos de trabajo del diseño (fuera del repositorio). Si `01` y `02` no coinciden, manda `02`.
La revisión, `03`, manda sobre los dos, y `04` (la revisión de las maquetas) manda sobre las maquetas. Las maquetas y su
generador también están fuera del repositorio.

**El modelo:**
- el nombre de eleventa va en la columna `Variante.NombreEnEleventa`:
  - en `NoLleva` de la copia, y en las columnas de `Variante` que suben al central;
  - con dos productos de eleventa en una variante, manda el de número menor;
- el código y la hora del primer intento de alta también quedan fijos, y la hora es la del recibo «Alta inicial» (N1 b);
- la marca de «renombrado aquí» se deduce: no se guarda. Una variante con `NombreEnEleventa` vacío, recién migrada, cuenta
  como «no renombrada aquí»: la lectura lo llena y sigue como hoy;
- `CambiarAsync` deja de escribir `DESCRIPCION` (`EnvioEleventa.Catalogo.cs:255-260`), también en el camino del reintento;
- `Presentacion.Activa`, `NombreEnEleventa` y las columnas fijas del alta se clasifican en `LoQueSubeAlCentral` y en la
  copia: la prueba lo exige. `NombreEnEleventa` sube al central;
- el interruptor vive en memoria. Su estado al arrancar sale de la bandeja;
- la caja convertida se oculta con `Presentacion.Activa`;
- hay dos tipos de envío nuevos, «existencia inicial» y «apertura de paquete», y los dos quedan como «del POS» para los
  conteos.

**Migraciones:** tres o cuatro en total, una a la vez en la ola:
- la columna del nombre (PR 1). El nombre, el código y la hora fijos del alta se adelantan al PR 2;
- `Presentacion.Activa`;
- las referencias de los envíos nuevos;
- quizá quitar las dos columnas de los interruptores viejos.
