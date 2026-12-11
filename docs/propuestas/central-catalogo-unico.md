# Central, entrega 6.2: un solo catálogo (diseño)

> **Propuesta, sin programar** (2026-11-30). El dueño aprobó la [réplica por sucursal](central-subida-y-cuadre.md) como
> punto de partida, con una condición: unir las sucursales en un solo catálogo es la razón de ser del central y es lo
> primero que se resuelve después de la subida. Y aclaró cómo se deja eleventa: **no habrá día D**. Eleventa se deja
> poco a poco; un día el POS será el único que se usa y la base de eleventa seguirá recibiendo datos. Por eso **en
> cualquier momento el POS pasa a ser quien manda en el catálogo.** Lo marcado **por revisar** lo decidí yo.
>
> **2026-12-04, terminar el puente** (aprobado por el dueño; [diseño](puente-terminacion.md)): «El POS manda en el catálogo» y
> «Recibir mercancía en el POS» se reemplazan por un solo interruptor temporal, el «Interruptor con eleventa». Cambian las
> decisiones 2, 3 y 4 y los pasos de A (cada una lo dice abajo), y la 6.2 tiene una nota (B). **El interruptor entró con el PR 3
> del puente:** «Quién manda en el catálogo», su ensayo en seco y sus rutas ya no existen, y `ElPosMandaEnElCatalogo` se queda en
> falso, sin leerse, hasta la 6.2 ([migración](../migracion-eleventa.md#el-catálogo-mandado-a-eleventa-el-catálogo-único-paso-a3)).

## Qué entrega

Un catálogo, con los mismos productos y los mismos identificadores en las dos sucursales: lo que se da de alta o se
corrige en una aparece en la otra, y «el mismo lápiz» es el mismo en los reportes de las dos. Los precios pueden ser
distintos por sucursal; las existencias siempre son de cada una.

## Lo que encontré y cambia el diseño

1. **Los dos catálogos nacieron iguales.** La base de eleventa de la sucursal 2 se sacó de la de la matriz el
   2026-10-24: ese día coincidían todos los productos, campo por campo, y también departamentos y usuarios. Lo que haya
   cambiado son cinco semanas de altas y correcciones en cada tienda. Unirlos no es emparejar dos catálogos ajenos: es
   reconciliar una copia con su original.
2. **El código es la llave de un producto en eleventa, y sirve para emparejar.** El número interno (`ID`) no: las dos
   tiendas siguieron numerando desde el mismo punto, así que el mismo número ya nombra productos distintos en cada
   una. **Nunca se empareja por ID entre sucursales.**
3. **La mayoría de los códigos son de barras del fabricante,** y casan solos. El resto son códigos inventados en la
   tienda: una alta nueva con código inventado puede no casar, o peor, casar con otro producto. Son pocos, pero se
   revisan a mano.
4. **El nombre solo no identifica:** hay productos con el mismo nombre, otro código y otro precio, y muchos nombres
   tienen otro casi igual (colores y medidas).
5. **Hoy un solo interruptor hace todo.** `Eleventa:Activo`, en la configuración de la PC, decide a la vez leer el
   catálogo, seguir las existencias, seguir usuarios y turnos, y bloquear la trastienda del POS. No se puede decir «el
   POS manda en el catálogo» sin soltar también lo demás.
6. **La lectura pisa lo que se edite en el POS** (nombre, código, precio, costo, mayoreo, activo). Por eso hoy esos
   campos están con candado en F3.
7. **El puente todavía no sabe escribir productos en eleventa.** Manda ventas, cancelaciones, devoluciones, cortes,
   movimientos y ajustes de conteo. Un producto dado de alta en el POS se vende allá como artículo común. Ya estaba
   decidido (2026-11-28) que el puente aprenda a crear productos, y cómo lo hace eleventa ya se observó en la tienda
   (dueño, 2026-11-30).
8. **Lo que el POS tiene y eleventa no** no se pierde ni se toca al leer: departamentos nuevos, mínimos y máximos,
   marcas, presentaciones y códigos extra, escalas de mayoreo, fotos, sinónimos, exhibidores y las decisiones de la
   depuración. Todo eso vive en la base de la matriz, que es la que se ha trabajado.
9. **Los documentos viejos suponen un día de corte** (depuración, conteo físico de todo, importación final, arranque).
   Ya no aplica y hay que reescribirlos.

## Las decisiones

### 1. El catálogo maestro es el de la matriz

Es el que tiene todo el trabajo hecho (hallazgo 8). El POS de la sucursal 2 solo se ha usado para ensayos, sin una sola
escritura real: no hay nada suyo que conservar. Cuando la sucursal 2 se una, su base se **siembra** con el catálogo
maestro, con los mismos identificadores, y lo que su eleventa tenga distinto se reconcilia (decisión 6).

### 2. «Quién manda en el catálogo» es un interruptor propio, por sucursal y en la base

Se separa de `Eleventa:Activo` en dos preguntas distintas:

| Pregunta | Mientras eleventa manda | Cuando el POS manda |
|---|---|---|
| **El catálogo** (nombre, código, departamento, precio, mayoreo, costo, alta y baja) | Se edita en eleventa; la lectura lo trae y F3 tiene candado | Se edita en el POS; el puente lo escribe en eleventa; F3 sin candado |
| **Las existencias** | Las de eleventa; el POS las sigue | No cambia con este interruptor (decisión 5) |

- Vive en la base, por sucursal, para que viaje con el central y se vea en el panel. Lo cambia el dueño.
- Encenderlo **no necesita el central**: la matriz puede pasar a «el POS manda» en cuanto el puente sepa escribir
  productos, antes o después de la 6.1. Esa es la parte que cumple «en cualquier momento».
- **Se puede regresar, y lo que todavía no llegó a eleventa no se pierde** (terminar el puente, PR 2, 2026-12-11: «La bandeja
  sin interruptor»): lo que espera en la bandeja llega igual, y mientras tanto la lectura no lo pisa; lo que quedó por revisar
  tampoco se pisa hasta que se resuelva. Lo que se guarda aquí entra a la bandeja en el mismo guardado. Al apagarlo, la pantalla
  dice cuánto sigue en camino (`ApiConfiguracion.cs`;
  [migración](../migracion-eleventa.md#el-catálogo-mandado-a-eleventa-el-catálogo-único-paso-a3)). Lo que eleventa no sabe guardar
  (variantes, presentaciones, fotos) nunca vino de allá y se queda en el POS. Eso cierra lo que pidió el dueño en la compuerta de la
  auditoría 2 (P2, 2026-12-03): el A11-53 del [informe](../auditorias/auditoria-2-informe.md).

**Reemplazada el 2026-12-04 (dueño, [terminar el puente](puente-terminacion.md)).** Ya no es un interruptor que se queda
prendido, sino uno temporal, el «Interruptor con eleventa», que reemplaza también a «Recibir mercancía en el POS»:
- **Uno por sucursal.** Se prende con Alt+E arriba de la pantalla donde se usa: la ficha de Productos, «Agregar inventario»,
  «Recibir mercancía», «Compras y notas», «Recibir con factura» y «Abrir un paquete». Lo prende quien tiene el permiso de esa
  pantalla (respuesta del dueño: «El de la pantalla»). Antes de prenderse, lee eleventa; si eleventa no contesta, se prende con
  aviso (respuesta del dueño: «Prender con aviso»).
- **Se apaga solo:** 5 minutos después de que nadie está en esas pantallas, o tras 15 minutos sin guardar nada (*por revisar*).
  Mientras está prendido, Ventas enseña un «!» en todas las cajas del POS: «No modifiques nada en eleventa: solo vender».
- **Vive en la memoria del servicio,** no en la base: cada cambio de estado deja su renglón en la bitácora (quién, cuándo y
  por qué), y la bitácora sí viaja al central.
- **Apagarlo no pierde nada:** lo que ya está en la bandeja se manda siempre, también después de un reinicio. Mientras falta
  algo por llegar, el estado es «Terminando de mandar». Con eso se resuelve el A11-53, y el A0-01 (los dos interruptores no
  ligados) desaparece.
- **Lo que no baja a eleventa se cambia siempre aquí:** el nombre de cada producto (cada variante guarda su «nombre en
  eleventa»), agrupar y separar, el departamento, el mínimo y el máximo. Lo que todavía no está en eleventa se da de alta allá
  aunque el interruptor esté apagado.
- **«Mandar los conteos a eleventa»** sigue aparte y no cambia.

### 3. Con el POS mandando, el puente mantiene eleventa al día

Tipos nuevos en la misma bandeja de envíos, con el mismo cuidado que una venta (se anota con el cambio, no se repite,
lo rechazado queda por revisar): alta, cambio de nombre, de código, de departamento, de precio, de mayoreo, de costo y
baja. Al crear un producto allá se guarda el número que eleventa le dio, y desde ahí sus ventas y conteos dejan de ir
como artículo común.

- **Ya observado en la tienda** (dueño, 2026-11-30): cómo hace eleventa el alta, la edición y la baja de un producto.
  El cambio de nombre y de departamento se observaron el 27 de noviembre (solo tocan `PRODUCTOS`). Lo observado se
  junta en `docs/migracion-eleventa.md` al programar este paso, que ya no espera nada de la tienda.
- **Qué baja y qué no (por revisar):** una fila de eleventa por cada pieza que se vende sola, con su código principal y
  su precio. Una presentación con código propio (la caja de 12) baja como otro producto de eleventa. Un segundo código
  de la misma pieza no tiene dónde ir: eleventa guarda uno solo, así que en una caja de eleventa ese segundo código no
  cobraría. Tampoco bajan las promociones del POS que eleventa no conoce (3×2, porcentajes): siguen apagadas mientras
  alguna caja cobre con eleventa, para que las dos cajas no cobren distinto.
- **Cambiar un código es delicado** porque en eleventa es la llave del producto: se observa aparte antes de permitirlo.

**Con la terminación del puente** (2026-12-04; [diseño](puente-terminacion.md), secciones 1, 3 y 5):
- **El nombre baja una sola vez: al darlo de alta.** Cada variante guarda aparte su «nombre en eleventa»; renombrar o agrupar
  en el POS no toca eleventa. Si se cambia el nombre en eleventa, el POS lo sigue mientras aquí no se haya renombrado; si ya se
  renombró aquí, se queda el del POS (respuesta del dueño).
- **El departamento baja solo dentro de un alta** (respuesta del dueño: «Solo en altas»). Un cambio no crea departamento allá ni
  escribe `DEPT`, y desactivar o renombrar un departamento aquí no toca eleventa.
- **Las altas van aunque el interruptor esté apagado,** con su «Nombre en eleventa», y después la existencia que el POS ya tiene
  (la «existencia inicial»). Los cambios a lo que ya está en eleventa (precio, mayoreo, costo a mano y baja) se capturan con el
  interruptor prendido.
- **Cada guardado encola lo suyo** en la misma transacción, y lo encolado se manda siempre.

### 4. Con el POS mandando, la lectura deja de pisar

Sigue leyendo cada pocos minutos, pero del catálogo ya no escribe nada encima. Lo que encuentre distinto:

- **Un producto nuevo en eleventa** (alguien lo dio de alta allá por costumbre): se adopta en el POS como alta normal y
  se avisa. Dejarlo fuera rompería sus ventas y sus existencias.
- **Un cambio hecho en eleventa** a algo que ya manda el POS: no se toma; se avisa «en eleventa cambiaron…» y el puente
  vuelve a escribir lo del POS. Por revisar: la alternativa es ofrecer «tomar el de eleventa» en el aviso.

Lo que no es catálogo se sigue leyendo igual: existencias, folios, turnos y devoluciones.

**Con la terminación del puente** (2026-12-04; [diseño](puente-terminacion.md), secciones 5 y 7):
- **Con el interruptor prendido, la lectura no pisa ni vuelve a mandar nada del catálogo.** Lo cambiado en eleventa ya no regresa
  a la bandeja. La existencia sí se sigue aplicando: si no, lo vendido en eleventa no bajaría aquí.
- **Apagado, eleventa vuelve a mandar,** pero la lectura no pisa ningún dato de una variante con un envío pendiente o por
  revisar, hasta que se resuelva. Lo revisa en la base, en los dos modos, así que también vale para `sincronizar-eleventa`.
- **Un producto dado de alta en eleventa** se adopta en el POS o se empareja por su código. Si ese código es de una variante con
  un alta pendiente o intentada, la lectura la deja a un lado: el emparejado lo decide el envío, así el alta no se duplica.

### 5. Las existencias no necesitan día D

Hoy la existencia del POS es la de eleventa más lo que va en camino, y cada lectura corrige la diferencia. Eso no hay
que cambiarlo con un corte: mientras alguna caja venda con eleventa, la lectura sigue corrigiendo; conforme las cajas
pasan al POS, las correcciones se hacen menos; cuando ya nadie vende en eleventa, la lectura no encuentra nada que
corregir y el kardex del POS queda siendo la verdad sin que nadie lo declare.

- Los candados de inventario del POS (ajustes, mermas, compras, conteos) son un segundo interruptor, también por
  sucursal, que se suelta cuando el dueño lo decida. No es parte de la 6.2.
- La «importación final» deja de ser un paso del arranque: queda como una herramienta que trae el historial de ventas
  de eleventa y se puede correr las veces que haga falta.
- El conteo físico de todo, de un jalón, ya no es requisito: se cuenta por partes con el conteo cíclico.

### 6. Unir a la sucursal 2

Cuando se decida, con la sucursal 2 ya enlazada al central:

1. Su base del POS se siembra con el catálogo maestro (mismos identificadores que la matriz).
   Hace falta una operación que hoy no existe: **«esta base ahora es de la sucursal X»**. La identidad de la instalación
   (paso 1 de la 6.1) nunca cambia una vez puesta, así que una base sembrada con la de la matriz diría que es la matriz.
   Al unirse, la base recibe su propia sucursal y una época nueva.
2. Se empareja con **su** eleventa por código, nunca por número interno, y se guarda el emparejado en su base. Ese
   emparejado es de cada sucursal y no viaja: cada tienda sabe a qué fila de su propio eleventa corresponde cada producto.
3. Sale un informe de lo que no casó limpio, para decidir a mano:

| Caso | Qué se propone |
|---|---|
| Mismo código, mismo producto, **precio distinto** | Gana el de la matriz («iguales el primer día», dueño) y la lista queda para revisar; el que se quiera conservar se guarda como precio de la sucursal 2 |
| Mismo código, **nombre claramente distinto** | No se empareja solo: puede ser el mismo código inventado para dos productos. Se decide uno por uno |
| **Solo en la sucursal 2** | Se da de alta en el catálogo maestro, tras revisar que no sea un gemelo con otro código |
| **Solo en la matriz** | Nada: ya está en el maestro. En el eleventa de la sucursal 2 lo crea el puente la primera vez que haga falta |

4. Desde ahí la sucursal 2 queda como la matriz: recibe el catálogo del central y su puente mantiene su eleventa.

La sucursal 2 puede seguir vendiendo solo con eleventa todo el tiempo que quiera: unirla al catálogo no la obliga a
cambiar de caja.

**Hay que medir la divergencia real antes.** Solo tengo las dos fotos del 24 de octubre, que son iguales. Con una
copia reciente de cada eleventa el informe sale en minutos (la herramienta ya está hecha, fuera del repositorio).
Sin medir, por el ritmo de altas de la matriz: son decenas de productos, no miles.

### 7. Dónde vive el catálogo maestro y cómo baja

- **Vive en el central,** en una base propia de catálogo. Nace promoviendo el catálogo de la réplica de la matriz, que
  la 6.1 ya subió. Las réplicas por sucursal siguen para lo de cada tienda (ventas, cortes, existencias).
- **Baja por número de versión,** que ahora lo pone el central: cada sucursal dice «tengo hasta la versión N» y recibe
  lo posterior, altas, cambios y borrados (que ya dejan rastro). De noche las cajas se apagan; al encender se pone al día.
- **Sin eco:** la bandeja de la 6.1 marca todo lo que cambia en la base, también lo que llega del central, y eso
  volvería a subir. Al aplicar lo recibido, los disparadores de la bandeja se pausan para esas filas (una marca en la
  base que el disparador consulta); visto al revisar el paso 3 de la 6.1, que no lo trae y donde agregarlo es barato.
- **Al recibir,** la sucursal guarda la fila sin duplicar historial ni avisos, pero sí avanza su versión local, que es
  la que usan sus cajas para bajar la copia. Son dos números distintos: hasta dónde voy con el central, y qué le toca
  bajar a mis cajas.
- **Las ediciones** se hacen en cualquier caja con permiso, como hoy. Con conexión suben al central y bajan a todas en
  segundos. Sin conexión el cambio vale en esa tienda y sube como propuesta: si nadie tocó ese dato entra; si alguien
  lo tocó gana el de mayor rango, nunca la hora del reloj, y al otro se le avisa. (Regla que ya estaba decidida.)

### 8. Qué es de todos y qué es de cada sucursal

| De todos (catálogo maestro) | De cada sucursal |
|---|---|
| Producto, variante, presentaciones, códigos, departamento, marca | Existencias y kardex |
| Precio base y escalas de mayoreo | Precio de la sucursal, cuando difiere del base |
| Fotos, sinónimos, promociones | Exhibidores y lugares de la tienda |
| Proveedores y sus ligas | A qué fila de su eleventa corresponde cada producto |
| Usuarios y sus permisos | El PIN de cada usuario (por revisar, abajo) |

- **Mínimos y máximos:** por revisar si son de todos o por sucursal; hoy hay un solo juego. Propongo por sucursal, que
  es como se surte.
- **El PIN no sube nunca** (decidido en la 6.1). Entonces un usuario que trabaje en las dos sucursales llega a la otra
  sin PIN y lo pone ahí la primera vez, con autorización. Por revisar: es lo más seguro, pero son dos PIN que recordar
  o poner iguales a mano.

### 9. Arreglos que esta entrega sí necesita

De la lista de [arreglos previos](central-subida-y-cuadre.md#arreglos-previos-lo-que-de-verdad-hace-falta-antes) que se
dejaron para la 6.2:

- **Las dos trampas del precio por sucursal,** con pruebas antes de que exista el primero: hoy el precio propio de una
  presentación le gana a la escala de la sucursal, y el ajuste de margen en compras revisa el precio de la sucursal
  pero cambia el base. Ningún código crea todavía un precio por sucursal.
- **Precio de mi sucursal en F3,** con su permiso aparte (dueño: lo cambia quien tenga el permiso).
- **Códigos internos:** hoy las dos tiendas generarían los mismos. Llevan la sucursal dentro del código.
- **La clave «M»** repetida: la sucursal 2 recibe la suya al unirse.
- **Un usuario de otra sucursal** hoy puede entrar y autorizar con conexión: se limita a su sucursal, salvo los que
  son de todas.
- **Autor y sucursal de origen** en el historial de precios y en los borrados.
- **Intentos de PIN** fuera de la fila del usuario, para que no viajen.

## Pasos

**A. El POS manda en el catálogo** (no necesita el central; puede empezar ya). Los pasos 1 a 4 están programados (2026-11-30, cuatro
PR en serie; ver `docs/migracion-eleventa.md`, «El catálogo, mandado a eleventa»):

1. El interruptor por sucursal y separar los candados de catálogo de los de inventario.
2. Juntar en los documentos lo ya observado en la tienda del alta, la edición y la baja de un producto en eleventa.
3. El puente escribe el catálogo en eleventa.
4. La lectura en modo «el POS manda»: no pisa, adopta altas hechas allá y avisa diferencias.
5. Encender en la matriz, cuando el dueño lo decida.

**La terminación del puente** (dueño, 2026-12-04; [diseño](puente-terminacion.md)) cambia el paso 5: ya no se enciende un
interruptor permanente, sino que se usa el temporal cuando hace falta. Son cinco PR dentro de 2E, **antes del central**
(respuesta del dueño: «Sí, antes del central»):
1. **«Nombre propio y agrupar».** Cada variante guarda su nombre en eleventa, el puente deja de escribir el nombre al cambiar un
   producto, y «Mover a otro producto…» agrupa y separa en la ficha. Funciona con los interruptores de hoy.
2. **«La bandeja sin interruptor»:** encolar al guardar, mandar siempre lo encolado, que la lectura no pise lo pendiente en
   ningún modo, departamentos solo en altas, y el nombre, el código y la hora del primer intento de un alta, fijos.
3. **«Interruptor temporal».** Quita los dos de hoy.
4. **«Abrir un paquete con eleventa»** (respuesta del dueño: «En el POS, ya»).
5. **«Altas y paquetes»:** el campo «Nombre en eleventa», la existencia inicial, la casilla «Producto propio en eleventa» y la
   conversión de una caja; y se quita «Darlo de alta aquí» de Ventas (el dueño: «esa función no la necesito»).

Antes del código, un PR de documentos. Del primer PR de 2E salieron A0-01, A11-53 y A11-03: siguen abiertos en `main` hasta que
entren los PR 2 y 3 de esta lista.

**Pendientes del paso A3** (2026-11-30, de su revisión; ver `docs/migracion-eleventa.md`, «El catálogo, mandado a eleventa»):

- **Cambiar un código** desde el POS: hoy no se escribe allá (queda por revisar). Para hacerlo: `UPDATE CODIGO` con el mismo `ID`
  (visto el 27), rechazar un código repetido, esperar a que no esté en un ticket abierto, y decidir qué pasa con lo que guarda el código
  como texto (los artículos de los tickets, las devoluciones, el kardex viejo y `PROMOCIONES_POR_CANTIDAD.PRODUCTO_CODIGO`).
- **El costo de una recepción en eleventa (F4) no se concilia** (dueño, 2026-11-30): con el interruptor prendido no se recibe mercancía en
  eleventa, y el riesgo es de quien lo prende (lo dice la advertencia). El POS manda el costo solo en el alta y cuando se captura a mano.
- **Lo que no viaja:** los segundos códigos de una pieza, las presentaciones con código propio, el cambio de unidad de lo que ya está, el
  mínimo y el máximo, las promociones, el precio propio de una sucursal y los servicios.
- **Ya no hay primera pasada** (terminar el puente, PR 2): prenderlo no manda nada por sí solo. Un guardado grande (un Excel) va de a
  50 por vuelta y después de las ventas: tarda varias vueltas en vaciarse.
- **Lo que Firebird rechaza** sin ser un choque conocido se reintenta cinco veces y queda por revisar; no hay pantalla para reintentarlo.
- **Un alta reintentada después de cambiarle el nombre aquí** ya no choca con la que quedó allá: desde el PR 2 de la terminación del puente,
  el nombre, el código y la hora del primer intento quedan fijos.
- `PVENTA` = `PFINAL` solo vale sin impuestos (la tienda no desglosa IVA).
- `INVENTARIO_APARTADO` no se consulta antes de una baja.
- **Un mayoreo quitado aquí no viaja:** el F11 de eleventa no tiene «desde cuántas piezas»; si aquí se quita la escala emparejada con él,
  no se sabe qué mayoreo poner y el de eleventa no se toca (es intencional; por revisar con el dueño).
- **El código de eleventa en otra presentación de aquí** (no en la pieza): queda por revisar para siempre, porque solo se comparan los
  códigos de la pieza.
- **Un código de más de 20 letras** o un producto por kilo quedan por revisar.
- El aviso de un departamento que no cabe en 20 letras es uno por departamento; el nombre se corrige aquí (los nombres salen de la
  propuesta de departamentos del dueño).

**Pendientes del paso A4:**

- **El aviso de un cambio hecho en eleventa** sale en cada lectura en que se ve, no queda guardado: si nadie lo mira, solo queda lo que
  el puente vuelve a poner. Una lista persistente («cambiaron en eleventa…») sería mejor. Con la terminación del puente, la lectura con
  el interruptor prendido ya no vuelve a poner nada, así que el aviso casi no tiene uso (A11-03, con sus PR 2 y 3).
- **Un producto eliminado allá** vuelve a darse de alta allá desde aquí (con otro `PRODUCTOS.ID`); no se distingue de uno que se perdió.
- **El eco del departamento:** un departamento borrado allá que aquí sigue activo se vuelve a crear allá con el siguiente producto.
  Con la terminación del puente, solo con la siguiente alta: un cambio ya no crea departamentos allá.
- **El costo de F4 no se concilia** (dueño, 2026-11-30; ver arriba).
- **El borrado de un departamento espera a cualquier producto pendiente**, no solo a los suyos (dueño, 2026-12-02: «lo más seguro»):
  ninguno se queda en el «- Sin Departamento -», aunque un producto que no puede entrar (en la venta en pantalla de una caja) detenga el
  borrado. Se queda así.
- **Los rechazos del catálogo se guardan en su renglón de la bandeja** (`EnviosAEleventa.Rechazos`, migración `RechazosDelCatalogo`;
  dueño, 2026-12-02: «lo más seguro»): un reinicio del servicio ya no los cuenta desde cero. En el #302.
- **El alta a granel por litro o por pieza a granel** queda por revisar hasta observarla en eleventa.
- El mayoreo sin decidir ya no es un pendiente: es anulable, no se toca.
- **Condición para quitar «Falta recibir mercancía en el POS (paso R2)»** de `FaltaParaEncender` (en R2 o en otro PR), de la segunda
  revisión del #278. Antes tienen que estar:
  - **N1:** los departamentos especiales de eleventa («- Sin Departamento -» y «Productos Comunes») no se renombran ni se borran desde
    aquí;
  - **N2:** un error de configuración o de espera no cuenta como rechazo del catálogo;
  - **N3:** un departamento desactivado aquí no se borra después por haberse emparejado: el puente lo marca al emparejarlo, y la
    lectura no empareja uno desactivado aquí;
  - los rechazos del catálogo guardados en la base, no en la memoria del servicio.

  Entró con el #302, y R2 (#305) ya está en main: se quitó de `FaltaParaEncender` en un PR aparte.

**Para poder encender:**

- La opción de la PC `Eleventa:CatalogoDesdeElPos`, apagada de fábrica: sin ella, la bandeja no pone nada del catálogo y el interruptor
  no se ve.
- **Con «Recibir mercancía en el POS»:** «al prender uno se prenden los dos» (dueño, 2026-12-03). Hoy el catálogo se puede prender
  sin el otro (A0-01 del [informe](../auditorias/auditoria-2-informe.md)): por hacer ([plan](../plan.md#2026-12-03-lo-que-decidió-el-dueño-sobre-la-auditoría-2)).
  Con la terminación del puente son uno solo: el A0-01 se fue con su PR 3.
- `CatalogoParaEleventa.FaltaParaEncender`: vacía. Con el A4 la lectura ya no pisa y el ensayo en seco existe, y con R2 la mercancía se
  recibe en el POS («Recibir mercancía en el POS», Configuración › Inventario). Si algún paso vuelve a poner algo, mientras falte, la
  bandeja no pone nada del catálogo aunque alguien prenda el interruptor a mano.
- Al prenderlo (Configuración › «Quién manda en el catálogo»), el dueño ve el **ensayo en seco** junto a la confirmación (cuántas altas,
  cambios, bajas, por revisar, departamentos nuevos y borrados, con ejemplos; solo lee) y **confirma la advertencia**: «Mientras esté
  encendido, en eleventa no se modifican productos, precios ni departamentos ni se recibe mercancía: el POS lo pisa. Si alguien lo hace en
  eleventa, el riesgo es de quien lo enciende». Enter confirma, Escape cancela. Sin un ensayo que haya leído eleventa, no se prende. La
  bitácora guarda quién lo prendió y con qué advertencia.
- **Con la terminación del puente** el interruptor temporal se prende en su pantalla, con Alt+E, y no lleva ensayo: antes de
  prenderse lee eleventa («Leyendo eleventa…»; Esc cancela). Su aviso: «No modifiques nada en eleventa mientras esté prendido: puede
  causar problemas. En eleventa sí puedes: vender, cancelar y devolver, entradas y salidas de efectivo, y el corte. No: productos,
  precios, departamentos, recibir mercancía (F4), ajustes de inventario ni eliminar. Se apaga solo 5 minutos después de salir de esta
  pantalla, o tras 15 minutos sin guardar nada». Enter lo prende, Esc no.

**B. Un solo catálogo** (necesita la 6.1 funcionando):

> **Nota de la terminación del puente (2026-12-04), para el diseño de la 6.2.** Lo de abajo da por hecho que «El POS manda» es
> permanente. Con el interruptor temporal, un cambio de catálogo que baje del central a una tienda que todavía usa eleventa no
> llegaría a eleventa. El panel ve el estado del interruptor por los renglones de la bitácora, que sí viajan (lo propone la sesión
> que fusiona, que diseña el central). Hoy no estorba, porque la 6.2 va después del central en uso, pero su diseño lo resuelve.

6. Los arreglos de la decisión 9.
7. El catálogo maestro en el central y la clasificación «de todos / de cada sucursal», con su prueba.
8. La bajada por versión y el guardado sin efectos dobles.
9. Las ediciones suben al central; sin conexión, como propuesta.
10. Unir una sucursal: sembrar, emparejar por código y el informe de diferencias. Se ensaya con el simulador y con las
    copias de las dos bases.
11. Unir a la sucursal 2 de verdad, un fin de semana.

Y reescribir los documentos que suponen un día de corte: el arranque en `migracion-eleventa.md`, y lo que le
corresponde en `plan.md` y `paridad-eleventa.md`.

## Cómo se sabe que salió bien

- Un producto dado de alta en la matriz se puede vender en la sucursal 2 en menos de 2 minutos, y aparece también en
  el eleventa de las dos.
- Un cambio de precio base llega a las dos; uno de sucursal, solo a la suya.
- Tras unir a la sucursal 2, ningún producto quedó duplicado ni emparejado con otro: el informe de diferencias en
  cero pendientes.
- Con el POS mandando y eleventa todavía cobrando en una caja, las dos cajas cobran lo mismo por el mismo producto.
- Regresar el interruptor a «eleventa manda» sin nada pendiente ni por revisar no pierde ningún dato. Con algo sin llegar a
  eleventa, se pierde solo eso, y la pantalla lo dice antes; ofrecer esperar falta (arriba, decisión 2). Con la terminación del
  puente, apagarlo no pierde nada: lo encolado se manda siempre.

## Por revisar con el dueño

1. Qué baja a eleventa y qué no: el segundo código de una pieza no cobraría en una caja de eleventa (decisión 3).
2. Un cambio hecho directo en eleventa cuando ya manda el POS: no se toma y se avisa (decisión 4). Con la terminación del puente,
   mientras el interruptor está prendido no se toma ni se vuelve a mandar lo de aquí; apagado, eleventa manda.
3. El PIN por sucursal para quien trabaje en las dos (decisión 8).
4. Mínimos y máximos por sucursal (decisión 8).
5. Traer una copia reciente del eleventa de cada tienda para medir cuánto se han separado los catálogos (decisión 6).
