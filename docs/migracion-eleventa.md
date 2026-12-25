# Migración desde eleventa

## Fuente

- La carpeta de datos de eleventa multicaja. Guarda todo en una base Firebird, `PDVDATA.FDB` (≈ 90 MB, páginas de
  16 KB). En la tienda corre con Firebird 2.0.1 de 32 bits (carpeta `FirebirdSQL20`).
- La base es **ODS 10.1, creada con Firebird 1.5 de 32 bits.** El Firebird de 64 bits no la abre ("not a valid
  database"): las bases de antes de Firebird 3 dependen de la plataforma.
- Se lee **siempre sobre una copia,** nunca sobre la base en uso.

## Leer la base

`importar-eleventa` lee una copia de la base de dos formas: un archivo en esta PC (`--fdb`, con el Firebird embebido) o una
copia en el Firebird de otra PC, por la red (`--servidor`). Las dos leen lo mismo, en una sola transacción de solo lectura (una
sola foto), y nunca la base en uso.

**Con `--fdb` (un archivo en esta PC; la otra forma, en una PC con el repositorio: en la tienda se usa `--servidor`, abajo).**
El importador copia la base a una carpeta temporal, la respalda con el `gbak` de
Firebird 2.5 **de 32 bits** (el respaldo no depende de la plataforma), lo restaura como base de **64 bits** y lee esa. Al
terminar borra la carpeta temporal. Hace falta, fuera del repositorio, junto a la carpeta de la base:

| Carpeta | Qué lleva | De dónde |
|---|---|---|
| `firebird25` | Firebird 2.5 embebido de 64 bits (`fbembed.dll` y compañía) | `Firebird-2.5.9.27139-0_x64_embed.zip` |
| `firebird25-32\embed` | Firebird 2.5 embebido de 32 bits, más `gbak.exe` y `fbembed.dll` copiado como `fbclient.dll` | `Firebird-2.5.9.27139-0_Win32_embed.zip` y `gbak.exe` de `Firebird-2.5.9.27139-0_Win32.zip` |

Los tres ZIP están en los [releases oficiales de Firebird](https://github.com/FirebirdSQL/firebird/releases/tag/R2_5_9).
Nada se instala: son DLL que el importador carga.

```
dotnet run --project src/PapeleriaPos.Herramientas -- importar-eleventa --fdb C:\ruta\PDVDATA.FDB --salida eleventa.db
```

**Con `--servidor` (una copia en el Firebird de otra PC; revisión del PR #144).** Así se arma en la tienda la base de la caja 2,
desde la caja 2: ahí no hay SDK ni el Firebird embebido, y esta PC de desarrollo no llega al Firebird de la tienda. Primero se
hace la copia del ensayo en la caja principal con el `gbak` de su Firebird 2.0 (`PDVDATA-ENSAYO.FDB`, como dice
[el instructivo](pruebas-en-tienda.md#instalar-la-caja-2-para-el-piloto)); después, en la caja 2, con las herramientas de un
solo archivo (del flujo «Herramientas para la tienda»):

```
PapeleriaPos.Herramientas.exe importar-eleventa --servidor PRINCIPAL --ruta "C:\…\PDVDATA-ENSAYO.FDB" --usuario SYSDBA [--puerto 3050] --salida pos.db --duenio <su usuario o su número>
```

Lee por la red como la lectura de cada pocos minutos (el cliente .NET ya leyó así el Firebird 2.0 de la tienda desde la caja 2),
en una transacción de solo lectura: no escribe nada en ese Firebird. La clave de Firebird se pide al correrlo, sin que se vea
(o va en la variable `ELEVENTA_CLAVE`), nunca en la línea de comandos. **Nunca la base en uso:** una ruta que termina en
`PDVDATA.FDB` (o el alias `PDVDATA`) se rehúsa, sin forma de forzarlo (decidido, por revisar): la importación lee todo el
historial, y eso se lee de una copia con otro nombre.

## Cómo guarda eleventa los datos (esquema 216)

| Dato | Dónde y cómo |
|---|---|
| Productos | `PRODUCTOS`: el **código es la llave** (las ventas lo guardan por código, no por ID). `TVENTA` 'U' por pieza, 'D' a granel. `PFINAL` es el precio con impuestos (aquí igual a `PVENTA`: no se desglosa IVA). `ELIMINADO_EN` marca los borrados |
| Unidades | `MEDIDA_ID` → `MEDIDAS`: 1 pieza, 3 metro, 4 kilo, 5 litro. Muchos productos a granel tienen KG aunque se venden por metro o por pieza suelta (la medida KG está desactivada y la tienda no tiene báscula). Las impresiones son a granel con la medida pieza (`TVENTA` 'D', `MEDIDA_ID` 1) |
| Departamentos | `DEPARTAMENTOS` (`DEPTS` es una tabla vieja) |
| Existencias | `INVENTARIO_BALANCES.CANTIDAD_ACTUAL`; `PRODUCTOS.DINVENTARIO` está desactualizado |
| Mínimo y máximo | `PRODUCTOS.DINVMINIMO` y `DINVMAXIMO` (DOUBLE PRECISION), los de «Productos bajos en inventario», en la unidad del producto; 0 o vacío, sin. La tienda los usa: en cerca de 4 de cada 10 productos activos, siempre iguales (1, 2, 5, 10, 50, 100…), y la mitad de esos en su mínimo o debajo (base del 2026-10-24). `PRODUCTOS.CHECADO_EN` es una fecha sin hora: no dice cuándo cambió un producto |
| Tickets | `VENTATICKETS`: `VENDIDO_EN` (hora local; vacío si el ticket quedó abierto), `ESTA_CANCELADO` 't'/'f'. Solo efectivo |
| Líneas | `VENTATICKETS_ARTICULOS`: `GANANCIA` es la utilidad **por pieza** (costo de la línea = importe − cantidad × ganancia; hasta el 2026-10-11 se importaba como si fuera de toda la línea). **Las líneas viejas** (en la tienda, todas las de antes del 2024-10-05) **no tienen `TOTAL_ARTICULO` ni `PRECIO_FINAL`:** el precio está en `PRECIO_USADO` y el importe es `PRECIO_USADO × CANTIDAD`, y así todos los tickets cuadran (hasta el 2026-10-24 se leía `PRECIO_FINAL` y entraban en $0, con el costo en negativo) |
| Mayoreo | `PMAYOREOFINAL`: un segundo precio por pieza que el cajero **activa a mano** en la venta (`USA_MAYOREO`): se escriben las piezas del paquete y F11. Un producto «sin mayoreo» lo tiene igual a `PFINAL` (casi dos de cada tres en la tienda) o en cero, y eleventa no lo mueve al cambiar el precio: al subirlo, se queda en el de antes. Las escalas por cantidad están en `PROMOCIONES_POR_CANTIDAD` |
| Descuento | En el renglón, `PORCENTAJE_DESCUENTO`: cuánto bajó contra su precio de antes del descuento (el de menudeo o, con F11, el de mayoreo), en por ciento con cuatro decimales, y el precio ya rebajado en `PRECIO_USADO` y `PRECIO_FINAL`. El ticket guarda en `TOTAL_AHORRADO` todo lo ahorrado contra el precio de lista (el mayoreo y el descuento), y una devolución no lo cambia (base del 2026-10-24: así los 59 tickets con descuento) |
| Usuarios | `USUARIOS`: `ID`, `USUARIO` (con el que se entra a eleventa), `NOMBRE_COMPLETO`, `ACTIVO` ('1', '0' o vacío: uno con vacío vendió en 2025) y `ELIMINADO_EN` en los borrados. `CLAVE` (su contraseña) y `PERMISOS` (binario) **nunca se leen**. En la tienda hay 6, 2 activos (base del 2026-10-24) |
| Texto | Charset NONE con texto en **Windows-1252** (la ñ es el byte F1): se lee con la conexión en WIN1252 |
| Proveedores | `PROVEEDORES` está vacía; `PROVEEDORES_BASE` y `PRODUCTOS_BASE` son catálogos que trae eleventa, no de la tienda |
| Servicios | Impresiones, copias, engargolado y escaneo son productos a granel con fracciones ("0.8 a $10" = 8 impresiones de $1) |

## Qué se importa

- **Catálogo:** cada producto de eleventa queda como un producto con una sola variante, con su código, precio y
  departamento. Los borrados entran inactivos. Lo vendido con un código que ya no existe se crea como producto
  inactivo, para no perder esas ventas.
- **La unidad** sale de `TVENTA` y `MEDIDA_ID`: por pieza o, a granel, metro, litro o **pieza a granel**: con fracciones y sin
  «kg» en el ticket («0.2», 2026-10-24). Así entran las impresiones (la medida pieza) y, desde la revisión del PR #139
  (decidido, por revisar), lo que tiene la medida KG: en la tienda está desactivada y no hay báscula, y casi todo eso se vende
  por pieza suelta o por metro; su unidad se decide en la depuración (lo dice el aviso). Lo a granel cuyo nombre dice metro,
  metro. Antes todo eso entraba como kilo; en una base importada antes, la lectura del piloto corrige ese kilo.
- **Último costo** (`PCOSTO`), bajo un proveedor genérico, porque eleventa no tiene proveedores capturados.
- **Existencias** como inventario inicial al costo de eleventa (solo como referencia: el inventario de arranque sale
  del conteo físico). Las negativas no entran. Se redondean a la milésima como en la lectura: lo que el FLOAT de eleventa
  deja casi en cero (−0.0000012) es cero, no una existencia negativa (2026-10-24).
- **El mínimo y el máximo de inventario** (2026-10-24), los de «Productos bajos en inventario», en la variante de cada
  producto: en su unidad (a granel, metros o piezas sueltas) y con la misma conversión que la existencia; 0 o vacío, sin mínimo (o
  sin máximo). El mínimo igual al máximo, como los pone la tienda, se acepta: con eso o menos sale en «Bajos en
  inventario» y pide lo que falta para el máximo. Lo que la ficha no aceptaría no se toma y se avisa (media pieza en un
  producto por pieza, más de un millón); un máximo menor que el mínimo se deja fuera y queda el mínimo.
- **Historial de ventas** completo, con cancelados marcados: alimenta el análisis ABC, el sugerido de compra, la
  temporada y los reportes de ventas (el año pasado). Cada ticket trae lo que eleventa le bajó al devolver: lo devuelto
  cuenta el día de la venta. Su **artículo común** (código `COMUN-…` o, con un código que no es del catálogo, el
  departamento «Productos Comunes») queda marcado: los reportes lo cuentan como el de aquí, aparte y sin utilidad (eleventa
  le pone de ganancia todo el precio). Todos van a un solo producto inactivo, «Artículo común de eleventa», en el
  departamento de los comunes de eleventa (2026-10-24: antes, un producto por cada uno; 127 en la base de la tienda). Lo
  que llega sin departamento va al «- Sin Departamento -» de eleventa, sin crear otro junto a él. Las líneas viejas
  entran con su `PRECIO_USADO`. Un ticket cuyo total no es la suma de sus artículos se avisa, y en los reportes la
  diferencia sale «Sin desglose» (revisión del PR #131, 2026-10-22; lo ya importado se marca al migrar la base).
- **El mayoreo de F11 pasa a escala por cantidad** (fase 3): en eleventa, al vender un paquete se escribían sus piezas
  y se oprimía F11. De esas ventas sale el paquete: la cantidad que, junto con sus múltiplos (dos o tres paquetes),
  explica más ventas con F11, siempre que ella sola se haya vendido al menos 3 veces y explique la mitad. Con 12 ×3 y
  24 ×4 el paquete es 12, no 24. La escala queda desde ahí al precio de mayoreo. No cuentan las ventas del regreso a
  clases (F11 dejaba al costo los productos estratégicos) ni las vendidas sin ganancia. Si el paquete es el de una
  promoción por cantidad, se queda la promoción. Lo deducido también queda anotado, ya resuelto.
- **Lo que no se puede deducir queda en «Mayoreo de eleventa por revisar» (F3 › «De eleventa»):** pocas ventas, ninguna cantidad que domine, a
  granel, al costo, que choque con una promoción o con el código repetido en eleventa (sus ventas con F11 no se pueden
  separar). Ahí se ve el precio de mayoreo de eleventa (por pieza, metro o kilo) y lo más vendido con F11; el
  encargado captura desde cuántas o lo deja sin mayoreo. No se acepta una escala que haga subir el precio por pieza al
  subir la cantidad, ni una que tape una promoción con otro precio. Lo que se junta, se da de baja o cambia de unidad
  sale de la lista (con otra unidad, el mayoreo se captura en la ficha).
- **Al repetir el mayoreo en la importación final** vale la última decisión de cada producto, y cambia o quita la
  escala que esa importación haya deducido en vez de sumar otra: «sin mayoreo» la quita y «desde 10» la mueve a 10.
- **Los usuarios** (el piloto alfa, 2026-10-25): de cada usuario de eleventa activo y sin borrar, solo su número y su
  nombre (`NOMBRE_COMPLETO`, o su `USUARIO` si no tiene), nunca su clave ni sus permisos. Llega sin PIN y con los permisos
  por defecto: su ficha sale en la entrada, pero no entra hasta que el dueño le pone PIN. `--duenio` (su usuario o su número
  en eleventa) dice quién es el dueño: todos los permisos y el PIN que se pide ahí. Sin él, una base nueva no se importa
  ([cómo](#los-usuarios-de-eleventa-y-a-nombre-de-quién-va-cada-cosa-el-piloto-alfa)).

El importador termina con una lista de lo que hubo que interpretar ("para revisar"): unidades dudosas, códigos
inexistentes, mayoreo deducido y por revisar, promociones repetidas, existencias negativas, mínimos que no se tomaron y
tickets abiertos.

### Qué columna de eleventa va a dónde

| Eleventa | En el POS | Importación (base nueva) | Importación final | Lectura del piloto |
|---|---|---|---|---|
| `DEPARTAMENTOS` | Departamentos | Sí | — | Solo el nuevo de allá donde llega un producto nuevo (o el de aquí que se llama igual); los de aquí no se cambian (2026-11-07) |
| `PRODUCTOS.CODIGO` | Código de la pieza | Sí (repetido, del primero) | — | Sí, si aquí no lo tiene otro producto |
| `DESCRIPCION`, `ELIMINADO_EN` | Nombre, inactivo | Sí | — | Sí. El nombre de allá se guarda siempre aparte, en la variante (`Variante.NombreEnEleventa`, terminar el puente, 2026-12-11); el de aquí lo sigue si es de una sola variante y aquí no se renombró |
| `DEPT` | Departamento | Sí | — | Solo en un producto nuevo; el de lo que ya está aquí no se mueve (2026-11-07) |
| `TVENTA`, `MEDIDA_ID` | Unidad: pieza, pieza a granel, metro, litro (el kilo, en la depuración) | Sí | — | De `U` a `D`, una vez y con un aviso: toma metro, litro o pieza a granel (2026-11-07). De `D` a `U`, nada. También corrige el kilo de una importación de antes (2026-10-24) |
| `PFINAL` | Precio de menudeo | Sí | — | Sí |
| `PCOSTO` | Último costo, con un proveedor genérico | Sí | — | Sí |
| `PMAYOREOFINAL` | Escala deducida de las ventas con F11, o mayoreo por revisar | Sí | — | El precio de su escala, o por revisar (2026-10-24); igual a `PFINAL`, sin mayoreo |
| `DINVMINIMO`, `DINVMAXIMO` | Mínimo y máximo de la variante | Sí (2026-10-24) | Una sola vez, a lo que no tenga ninguno, si la base no los trajo | Solo en un producto nuevo, una vez; los de lo que ya está aquí son de aquí (2026-11-07) |
| `INVENTARIO_BALANCES.CANTIDAD_ACTUAL` | Existencia | Inventario inicial | — | Ajuste en el kardex |
| `PROMOCIONES_POR_CANTIDAD` | Escalas por cantidad | Sí | — | Sí: se agregan, cambian y se quitan |
| `VENTATICKETS`, `VENTATICKETS_ARTICULOS` | Historial de ventas (en las líneas viejas, con `PRECIO_USADO`) | Sí | Sí, sin lo de la caja 2 | No |
| `DEVOLUCIONES`, `DEVOLUCIONES_ARTICULOS` | Lo devuelto de un ticket | Ya bajado en el ticket | Para decir de quién es cada una | Solo las de los tickets de la caja 2: la vuelta |
| `USUARIOS.ID`, `NOMBRE_COMPLETO` (o `USUARIO`), `ACTIVO`, `ELIMINADO_EN` | Usuario ligado a su número de eleventa, sin PIN (2026-10-25) | Los activos y sin borrar | Los que falten | Sí: los nuevos, su nombre y las bajas (nunca los regresa ni los borra) |
| `USUARIOS.CLAVE`, `PERMISOS` | — | Nunca se leen | Nunca | Nunca |

La lectura compara todo el catálogo cada vez: eleventa no anota cuándo cambió un producto, así que un cambio solo de una
columna (el precio, el costo) también llega.

## Diagnóstico: primer entregable

Antes de que exista la caja, con los datos reales. Ya funciona sobre los datos ficticios
(`dotnet run --project src/PapeleriaPos.Herramientas -- diagnostico --base ficticios.db`) y deja un Excel con una
hoja por análisis:

| Hoja | Qué muestra |
|---|---|
| Resumen | Venta propia, costo, margen, ticket promedio, inventario, rotación y los hallazgos de las demás hojas |
| Dinero parado | Mercancía con existencia sin venta en los últimos 90 días, de mayor a menor valor |
| 80-20 | Variantes de la que más vende a la que menos, con clase A (80 % de la venta), B (15 %) y C (5 %) |
| Margen por departamento | Venta, costo, utilidad y margen; las recargas aparte porque solo la comisión es ingreso |
| Revisar catálogo | Sin código, con algún precio debajo del costo (menudeo, mayoreo o paquete) o posibles duplicados |
| Temporada | Venta por mes y lo que mueve el regreso a clases (15 de julio a 15 de septiembre) |

- **Duplicados:** mismo nombre con las palabras en otro orden, otras mayúsculas o acentos, o abreviadas ("p." por
  "punto"). Es estricto a propósito: "Lapicero Bic azul" y "Lapicero Bic negro" no se marcan.
- **Costo para comparar precios:** el promedio de la existencia; si no hay existencia, el último costo de compra.

## Limpieza

- **Variantes:** en eleventa probablemente son productos sueltos ("Lapicero azul", "Lapicero rojo"). Se agrupan de forma
  semiautomática por parecido del nombre y una persona revisa.
- **El nombre de eleventa queda como sinónimo** (2026-10-10). Si la depuración le cambia el nombre a un producto
  (abreviaturas expandidas, variantes juntas, otro orden de las palabras), el de eleventa se guarda como sinónimo suyo.
  Así, el nombre que cada cajero recuerda lo sigue encontrando mientras se acostumbra al nuevo, y la búsqueda le enseña
  el nombre nuevo ([propuesta](propuesta-interfaz.md#el-camino-de-siempre)). Los códigos cortos de eleventa se quedan
  como códigos.
- **Servicios:** se convierten en servicios con receta (ver [servicios](servicios.md)).

## El piloto: convivencia con eleventa

> **Decidido por el dueño (2026-10-10):** es el piloto, en la caja 2. Los pasos están en el
> [plan](plan.md#la-versión-unicaja-y-el-piloto-en-la-caja-2).

Durante un tiempo, la caja 2 vende con el POS nuevo y guarda en su propia base, pero **se hace pasar por una caja más de
eleventa multicaja** y manda cada venta a la caja principal, igual que hoy: la venta queda en los dos lados. Así
eleventa sigue siendo el sistema oficial (existencias, cortes, reportes de siempre) mientras el POS nuevo se prueba en
la tienda, y después se deja eleventa con las dos cajas.

> **Aclarado por el dueño (2026-10-11):** la base nueva se concentra en sus propias metas (el máximo rendimiento, etc.) y
> no se adapta a eleventa. La caja 2 guarda todo en su base y a la principal le manda solo lo que su eleventa necesita
> para registrarlo como una venta más; todo lo de eleventa vive en el puente (`PapeleriaPos.Eleventa` y la bandeja). Más
> adelante, una opción aparte exportará la base a una versión de eleventa.

Lo que hay que resolver antes:

- **Entender cómo escribe eleventa** una venta: qué tablas toca (venta, líneas, existencias, folios, turno o corte),
  en qué orden y con qué reglas. Se averigua sobre la copia, comparando la base antes y después de ventas de prueba
  hechas en un eleventa de pruebas, nunca en la tienda.
- **Riesgo de dañar la base de eleventa.** Escribir en una base ajena sin conocer todas sus reglas puede descuadrar
  existencias o cortes. Hace falta respaldo diario y probarlo semanas en una copia.
- **Firebird 2.0.1 de 32 bits con una base ODS 10.1:** para leer ya sabemos cómo (ver «Leer la base»), pero
  escribir en la base viva requiere hablarle al servidor de la tienda por red, como hace una caja de eleventa.
- **Qué pasa con lo que eleventa no tiene:** servicios con receta, pedidos, fracciones o códigos nuevos. Se manda
  solo lo que eleventa entiende (venta, cobro, existencia) y lo demás vive solo en el POS nuevo.
- **Si la red o la caja principal no contestan:** la caja 2 sigue vendiendo con su base y manda lo pendiente al volver,
  sin duplicar (una bandeja de salida, como la de la contingencia). En la tienda la red se cae cuando se va el internet
  ([red de la matriz](arquitectura.md#la-red-de-la-matriz)).

**El primer paso es solo leer** de eleventa (catálogo, precios y existencias cada pocos minutos), para que la caja 2
trabaje con datos al día sin escribir nada en eleventa. Cuando eso funcione, se agrega la escritura.

### La lectura de cada pocos minutos (paso 1)

La base de la caja 2 se arma una vez con `importar-eleventa`, desde una copia. Desde ahí, su servicio lee el eleventa de
la caja principal por la red, como lo abre una caja de eleventa, y se pone al día:

- **Qué lee:** departamentos, productos (nombre, código, precio, costo, mayoreo, borrados, y desde el 2026-10-24 el
  mínimo y el máximo de inventario), existencias y promociones por cantidad. Las ventas no, porque pesan y no hacen falta
  cada pocos minutos. Lee todo el catálogo cada vez y lo compara con la base: lo que cambió, aunque sea una sola columna,
  llega ([qué columna va a dónde](#qué-columna-de-eleventa-va-a-dónde)).
- **Cómo:** en una transacción de solo lectura y con foto fija, así todo es del mismo momento. No escribe nada en
  eleventa. Con la base real tarda menos de un segundo.
- **Qué cambia aquí** (eleventa manda):
  - las altas, con su código, precio, costo, existencia, departamento (el de allá; si es nuevo, se crea aquí o se toma el
    de aquí que se llama igual) y su mínimo y su máximo de eleventa, una vez, como al importar (2026-11-07);
  - el nombre, el código y si está activo;
  - el precio de menudeo y las promociones por cantidad: se agregan, cambian y se quitan;
  - el costo;
  - la existencia, con un ajuste en el kardex al costo promedio y a nombre de `lectura-eleventa`;
  - la unidad, una vez, cuando eleventa pasa un producto de por pieza a granel (`TVENTA` de `U` a `D`; 2026-11-07, el listón
    por metro): toma la que da su medida o su nombre (metro, litro o pieza a granel), con los mismos números, y su
    presentación base «Pieza» toma el nombre de la unidad. Queda anotado que ya se siguió: si aquí se regresa a pieza en
    F3, la lectura no lo vuelve a cambiar mientras eleventa siga en `D`. Lo que la depuración pasó a otra unidad (con su
    conversión) no se toca;
  - el mayoreo (F11) de lo que ya estaba (2026-10-24; decidido, por revisar): los precios se ponen en eleventa, así que
    su cambio también llega. Se compara con lo último que se supo de él (lo de cada producto queda anotado y no se repite;
    revisión del PR #139):
    - el mismo, nada, aunque el menudeo baje un rato abajo de él: la escala se queda (la caja nunca cobra una escala más cara
      que el menudeo) y vuelve a contar cuando el menudeo lo pasa;
    - si eleventa se lo quita (el precio de mayoreo igual al menudeo, como lo deja eleventa, o en cero), la escala se quita;
    - si cambia y aquí está su escala (la deducida al importar o la decidida en F3), la escala toma el precio nuevo, sin que el
      precio por pieza baje y luego suba con la cantidad (arriba del menudeo se queda sin cobrarse); si no (sin escala todavía,
      o uno que ya no cuadra), queda en «Mayoreo por revisar» (F3) con un aviso, como el de un producto nuevo;
    - uno nuevo, abajo del menudeo, queda por revisar con un aviso. El menudeo de antes que eleventa dejó al subir el precio de
      uno sin mayoreo no es un mayoreo nuevo: se anota sin aviso (en la tienda, casi dos de cada tres productos; antes, cada
      aumento así llenaba F3);
    - si la escala del F11 y una promoción por cantidad de eleventa son de la misma cantidad, comparten el renglón y manda la
      promoción: quitar el F11 no se lleva la promoción, y quitar la promoción regresa el renglón a la escala del F11, si
      eleventa la sigue teniendo.
- **Qué no toca:**
  - lo dado de alta aquí (con su mínimo y su máximo);
  - desde el 2026-11-07 (el dueño: «Necesito que los pongas tú en base al análisis de la db» y «para que la lista de compra
    coincida»), el mínimo y el máximo de inventario de lo que ya está aquí: son de aquí y se cambian en F3 o con «Productos
    en Excel». Del 2026-10-24 a esa fecha los ponía la lectura cada vez;
  - el departamento de lo que ya está aquí y los departamentos mismos (2026-11-07: el dueño reparte todos los productos en
    departamentos nuevos): un departamento que eleventa renombra, activa o desactiva se queda como está aquí, y un producto
    que allá cambia de departamento no se mueve. El puente no cambia: a eleventa se escribe el `DEPT` que tiene allá cada
    producto, no el de aquí. Un producto nuevo que llega a un departamento que aquí está desactivado llega ahí, con un aviso;
  - desde cuántas va una escala de mayoreo (la deducida del F11 o la capturada en F3): solo su precio, arriba;
  - la unidad, salvo el paso a granel de arriba: de `D` a `U` nunca cambia sola (lo que la importación dejó a granel porque
    se vendió con fracciones, como las copias, dice `U` en eleventa y se queda así). También corrige lo que una importación de
    antes puso en kilo (a granel con la medida pieza, como las impresiones, o con la medida KG, desactivada en la tienda): pasa
    a pieza a granel, una vez y con un aviso, y el ticket deja de decir «kg». Lo que eleventa tiene en metros o litros no se toca;
  - el nombre de un producto que la depuración ya agrupó, ni el de uno que se renombró aquí (terminar el puente, abajo);
  - lo juntado en la depuración.
- **El nombre propio en el POS** (terminar el puente, 2026-12-11, PR 1; [diseño](propuestas/puente-terminacion.md), sección 1):
  - cada lectura guarda en la variante cómo se llama en eleventa (`Variante.NombreEnEleventa`: su `DESCRIPCION` sin los espacios de los
    lados; con dos productos de eleventa en una variante, la del de número menor). La primera vez solo lo llena: no cuenta como cambio.
    No va en la copia de las cajas, así que no sube la versión del catálogo ni encola nada a eleventa; sí sube al central, como el mapeo;
  - el nombre de aquí lo sigue solo si el producto es de una variante y aquí no se renombró: si el de aquí ya no es el de eleventa que se
    tenía guardado (sin espacios de más), alguien lo renombró aquí y se queda. Sin el de eleventa guardado (recién migrada), cuenta como
    no renombrado. Si cambia en los dos lados, gana el del POS (respuesta del dueño, 2026-12-04);
  - al renombrar en la ficha un producto de eleventa que todavía no tiene el suyo guardado, se guarda antes el de ahora: así nada depende
    de que la lectura ya haya pasado. Lo mismo al moverlo o separarlo;
  - en el piloto, la ficha lo enseña de solo lectura («En eleventa: …») y, si ya es otro, «Renombrado aquí: ya no toma las correcciones
    de nombre que le hagas en eleventa»; la bandeja del puente y la lista por capturar en eleventa dicen «(en eleventa: …)» cuando es
    distinto; y la búsqueda de la caja principal también lo encuentra por el de allá (sin conexión, no: la copia no lo lleva);
  - ya no hay aviso de «producto con varias variantes»: el nombre de eleventa de cada una queda guardado.
- **Lo que necesita revisarse** queda como aviso, por ejemplo un código que aquí ya tiene otro producto. El mayoreo de
  un producto nuevo queda en F3 por revisar, porque todavía no tiene ventas con F11, y también el nuevo o cambiado de uno
  que aquí no tiene su escala.
- **Si eleventa no contesta** (la PC apagada, la red caída), la caja sigue vendiendo con lo último que se leyó y vuelve
  a intentar en la siguiente vuelta. El error se ve en `GET /api/eleventa`; `POST /api/eleventa/leer` lee ya, sin
  esperar la vuelta.
- **La existencia y una venta a la vez:** el ajuste se guarda con la base apartada para escribir, así una venta que se
  cobre en ese momento espera unos milisegundos y no se pierde. Entre dos ventas a la vez el riesgo sigue como antes, y
  `VerificarExistenciasAsync` lo detecta.
- **Lo que eleventa todavía no tiene de la caja 2** (solo del piloto, vive en el puente): la existencia queda en la de
  eleventa más lo que movieron, según su kardex, las ventas, cancelaciones y devoluciones de la bandeja que siguen
  pendientes, quedaron por revisar o se descartaron. Así la lectura no regresa una venta que todavía no llega ni la
  vuelve a quitar cuando llega. Lo enviado ya está allá. Lo que alguien dejó en eleventa a mano se anota con
  `POST /api/eleventa/envios/{id}/a-mano` (si está pendiente o por revisar): ya no se manda ni se descuenta. En
  cambio, `…/revisar` solo deja pasar lo demás: lo que queda por revisar no está allá y se sigue descontando. Lo que se
  mandó o se anotó a mano mientras se leía, o lo pendiente cuyo último intento falló por la red (se pudo cortar justo
  cuando eleventa ya lo había guardado), puede estar allá o no: esa vez sus productos no se ajustan («Existencia sin
  ajustar…» en los avisos) y se ajustan en otra lectura. Lo que eleventa rechazó no está allá y se descuenta, aunque la
  bandeja siga detenida en eso.
- **Lo que no se cambia en la caja 2 mientras lee** (solo del piloto, 2026-10-16): lo que pone la lectura, si se
  cambiara aquí, lo regresaría la siguiente sin decir nada, y en ese rato la caja vendería con lo que se escribió. Por
  eso las páginas no lo dejan cambiar, con una nota, y el servicio lo rechaza con el mismo aviso (también a una caja de
  antes); quien no tiene el permiso oye lo del permiso, como siempre:
  - en Productos (F3), de un producto de eleventa (con su ID): el nombre y si se vende, si es de una sola variante; si
    cada variante está activa; los códigos de su pieza (se pueden agregar otros); y el precio de menudeo y las promociones
    de eleventa. Tampoco se da de baja ni se junta (la depuración). Sí se cambian (2026-11-07: la base de aquí manda en
    ellos) el departamento, el mínimo y el máximo de inventario y la unidad, entre pieza, pieza a granel, metro y litro: con
    los mismos números, sin conversión, y en la bitácora; el kilo y lo que lleva conversión, en la depuración. A la pieza no
    se pasa con la existencia (en cualquier sucursal), el mínimo o el máximo con fracciones: el servicio lo dice. Lo mismo
    fuera del piloto, con lo que ya tiene movimientos. También se cambian, como antes, las escalas
    del F11 o de F3 (también el mayoreo por revisar), las otras presentaciones, la marca, las variantes nuevas y lo dado
    de alta aquí, que va a eleventa como artículo común. Al cambiar precios de varios a la vez (Productos › «Cambiar
    precios», 2026-10-17), igual: de lo de eleventa solo cambia su mayoreo de aquí, sin pasar de su menudeo ni de sus
    promociones, y la vista previa lo dice;
  - en Inventario (F4), lo que mueve existencias: recibir y cerrar compras, el conteo del día (la venta ya no enseña su
    chip), el conteo completo (también en el celular), ajustes, mermas y abrir un paquete. Tampoco con lo dado de alta
    aquí: una compra o un conteo junta los dos, y eleventa no lleva su existencia. Las órdenes, el sugerido, las
    etiquetas y la hoja de códigos siguen; lo que quedó abierto se consulta y se cancela;
  - los departamentos ya no: desde el 2026-11-07 son de aquí, y Productos › Departamentos los da de alta, les cambia el
    nombre y los desactiva en el piloto, con una nota de que eleventa ya no los cambia. «Productos en Excel» importa en el
    piloto, pero solo el mínimo, el máximo, el departamento y la marca de lo que ya está aquí; lo demás del archivo se ignora
    y los productos nuevos no se dan de alta (la vista lo dice una vez);
  - en Productos › Temporadas (2026-10-17): al empezarla, el precio de lo de eleventa se ve sin cuadro y se confirma como
    está (lo dado de alta aquí sí cambia); al terminarla, lo que sobró no se cuenta aquí, y lo dice. El resumen sí sale: lo
    que bajó con la lectura cuenta como vendido en la caja principal, y lo que subió, como lo que llegó. La hoja, las
    tarjetas de precio y las consultas del verificador son solo del POS y siguen igual.

**Son dos candados** (2026-11-30, [catálogo único](propuestas/central-catalogo-unico.md), paso A1): el del catálogo (lo de
Productos, la depuración, «Cambiar precios», «Productos en Excel» y los precios de las temporadas) y el del inventario (lo de
Inventario y contar lo que sobró de una temporada). El del catálogo se suelta cuando la sucursal dice que **el POS manda en el
catálogo** (`ConfiguracionesSucursal.ElPosMandaEnElCatalogo`, en la base y no en la configuración de la PC); el del inventario
sigue con `Eleventa:Activo`. Apagado, que es como llega, todo queda como arriba. Se prende en Configuración › «Quién manda en el
catálogo» ([abajo](#el-catálogo-mandado-a-eleventa-el-catálogo-único-paso-a3)). Las promociones del POS siguen apagadas con la
lectura prendida, mande quien mande.

Se configura en el servicio de la caja 2, sección `Eleventa`. Los datos reales van en la configuración de esa PC,
`C:\ProgramData\PapeleriaPos\servicio.json`, nunca aquí ni en el `appsettings.json` del programa, que se reemplaza al
actualizar ([actualizaciones](arquitectura.md#actualizaciones)). La clave va solo en la variable de entorno
`Eleventa__Clave` del servicio, nunca en un archivo.

```json
"Eleventa": { "Activo": true, "Servidor": "<la caja principal>", "Base": "C:\\…\\PDVDATA.FDB", "Usuario": "SYSDBA", "Minutos": 5 }
```

Para probarla una vez a mano, sobre una base ya importada (con `--simular` solo dice qué cambiaría). Por la red, la
clave se pide al correrlo, sin que se vea (o va en la variable `ELEVENTA_CLAVE`):

```
dotnet run --project src/PapeleriaPos.Herramientas -- sincronizar-eleventa --base eleventa.db --fdb C:\ruta\PDVDATA.FDB --simular
dotnet run --project src/PapeleriaPos.Herramientas -- sincronizar-eleventa --base eleventa.db --servidor <la caja principal> --ruta C:\…\PDVDATA.FDB --usuario SYSDBA --simular
```

Se probó primero con la base real, toda local:
1. Se importó la copia y se leyó la misma copia: sin cambios ni avisos.
2. Se leyó por la red desde un Firebird 2.5 local con otra copia: la misma respuesta en 0.2 s.
3. Se cambiaron un precio y una existencia en esa copia: llegaron, y la lectura siguiente salió sin cambios.
4. Se apagó ese Firebird: la caja siguió contestando y el error quedó en el estado.

Después, desde la caja 2 y contra el Firebird 2.0 de la caja principal (2026-10-11, con `--simular`): leyó todo el
catálogo por Wi-Fi en menos de un segundo, sin errores ni avisos, y encontró lo que cambió en eleventa desde la copia
(precios, costos y existencias).

### Cómo escribe eleventa una venta (paso 2)

Sacado de una copia de la base (esquema, triggers y ventas ya guardadas) y confirmado mirando a eleventa trabajar en la
caja 2 con `observar-eleventa` (2026-10-11: abrir la caja, escanear, borrar y cobrar). Los ejemplos son inventados.

**La base no tiene lógica.** Sus triggers solo ponen el ID desde su contador (`GEN_<TABLA>_ID`) y sus procedimientos solo
consultan. El folio, la existencia, el turno y el corte los escribe el programa de eleventa: la caja 2 nueva tiene
que escribir lo mismo.

**Una venta en efectivo** (la tienda solo cobra en efectivo) deja:

1. **El ticket** (`VENTATICKETS`).
   - Ya existía: cada caja con turno abierto tiene siempre un ticket abierto, con `ESTA_ABIERTO = 't'`, sin folio,
     `NOMBRE` «Ticket N», `CREADO_EN`, `CAJA_ID`, `CAJERO_ID`, `TURNO_ID` y `OPERACION_ID = -1`.
   - Al cobrar se llenan `FOLIO`, `VENDIDO_EN` y `PAGADO_EN` (la misma hora), `ESTA_ABIERTO = 'f'`, `SUBTOTAL`,
     `IMPUESTOS`, `TOTAL`, `GANANCIA`, `PAGO_CON`, `FORMA_PAGO = 'e'`, `NUMERO_ARTICULOS` y `TOTAL_FACTURABLE`.
   - Enseguida se crea el ticket abierto siguiente.
2. **Un renglón por artículo** (`VENTATICKETS_ARTICULOS`), **que se escribe al escanear**, no al cobrar.
   - Al escanear, eleventa agrega en la base de la caja principal el renglón y un apartado de inventario
     (`INVENTARIO_APARTADO`: producto, cantidad, ticket y caja). Al borrar el artículo, quita los dos.
   - O sea, cada escaneo es un viaje de ida y vuelta por la red a la caja principal: eso explica las pausas de eleventa
     por Wi-Fi. La caja 2 nueva no lo hace: escanea contra su copia y escribe en eleventa al cobrar (paso 3).
   - Lleva el código, el nombre, la cantidad, el departamento, `PRECIO_USADO` y `PRECIO_FINAL`, `TOTAL_ARTICULO`,
     `GANANCIA` y `USA_MAYOREO`. `AGREGADO_EN` es cuando se escaneó.
   - Al cobrar se llenan `PAGADO_EN` y `PORCENTAJE_PAGADO` (de 0 a 1000000). Siempre `IMPUESTOS_USADOS = ','`.
3. **El inventario.**
   - Un renglón por producto en `INVENTARIO_HISTORIAL`: «Venta #<folio>», `CANTIDAD_ANTERIOR`, `CANTIDAD`,
     `COSTO_UNITARIO`, `COSTO_DESPUES`, `VENTA_ID`, `CAJA_ID`, `USUARIO_ID` y `ALMACEN_ID = 1`.
   - La existencia baja en `INVENTARIO_BALANCES`. Su historial forma una cadena exacta, por ejemplo 12 → 10 → 9.
4. **Los acumulados**, en cada venta y no al cerrar (un turno abierto ya cuadra con sus ventas):
   - en `TURNOS`: `ACUMULADO_VENTAS`, `ACUMULADO_GANANCIA`, `VENTAS_EFECTIVO` y `NUMERO_VENTAS`;
   - en `CORTE_OPERACIONES`, el renglón del día y la caja (el turno apunta a él con `ID_OPERACION_INICIO`);
   - en `CORTE_VENTAS_POR_DEPTO`, el renglón del turno y el departamento, y en `CORTE_VENTAS_DEPTO_OPERACIONES`, el del
     día y el departamento (`ID_OPERACION`). Si no hay renglón para ese departamento, se crea con la primera venta.

**Al abrir la caja** (antes de la primera venta), eleventa:
1. anota la IP y la hora en `CAJAS` (`ULTIMA_IP`, `ULTIMO_INGRESO`);
2. crea el renglón del día de esa caja en `CORTE_OPERACIONES`, en ceros, si no existe;
3. abre el turno en `TURNOS`, con la caja, el cajero, `INICIO_EN`, `DINERO_INICIAL` y el renglón del día;
4. abre el primer ticket.

Lo demás:
- Sin impuestos desglosados no hay `VENTATICKETS_IMPUESTOS`, y sin pago mixto no hay `PAGOS_MIXTOS`. Las tablas viejas
  `VENTAS` y `OPERACIONES` ya no se usan.
- **La ganancia:**
  - la `GANANCIA` de cada artículo es por pieza: precio menos costo;
  - la del ticket es la suma de la cantidad por esa ganancia. Por ejemplo, 0.5 a $8 con costo $3: el artículo dice 5 y
    el ticket, 2.5;
  - la del turno, la del día y la del departamento suman la de los tickets.
- **El folio** es uno solo para todas las cajas y va en el orden en que se cobra. No sale de un contador de Firebird: el
  programa toma el último y le suma uno.
  - Ya pasó que dos cajas cobraran con dos segundos de diferencia y se repitiera un folio.
  - La caja 2 nueva tendrá el mismo riesgo mientras conviva con eleventa: hay que tomarlo justo antes de guardar, en la
    misma transacción, y revisar después que no se repitió.
- **Turnos:** uno abierto por caja (`UNIQUE (ID_CAJA, TERMINO_EN)`, `UNQ_TURNO_ABIERTO_CAJA`: con Firebird 2.x no
  deja dos turnos de la misma caja sin `TERMINO_EN`). En el piloto la caja 2 nueva adopta el que abre eleventa y toma
  su corte ([abajo](#lo-que-falta-para-el-piloto-diseño-2026-10-12-por-aprobar)).
- **Las otras operaciones del corte** van en `CORTE_MOVIMIENTOS`, de tipo `Entrada`, `Salida` y `Devolucion` (paso 4).
- **El día es el del cobro:** el acumulado de `CORTE_OPERACIONES` es lo vendido ese día en esa caja (cuadra en todos
  los días de la copia). Si un turno pasa de la medianoche, lo cobrado después suma al renglón del día siguiente.
- **Un producto va una sola vez por ticket:** si se escanea otra vez, sube la cantidad.
- **`NUMERO_ARTICULOS`** cuenta las piezas, y uno por cada producto a granel (`TVENTA = 'D'`).
- **El mayoreo (F11):** la línea lleva `USA_MAYOREO = 't'` y el ticket, en `TOTAL_AHORRADO`, lo ahorrado contra el
  menudeo: (menudeo − mayoreo) × cantidad. La caja 2 lo escribe igual en lo que cobró con una escala de mayoreo
  (2026-10-24; antes iba como menudeo, sin lo ahorrado).
- **El descuento:** la línea lleva su `PORCENTAJE_DESCUENTO` y el precio ya rebajado, y el descuento cuenta en el
  `TOTAL_AHORRADO` del ticket (arriba, «Descuento»). La caja 2 lo escribe igual con lo que rebajó (Ctrl+D, una promoción o el
  precio cambiado a la baja; revisión del PR #139): el porcentaje, contra el precio de antes del descuento, sin el redondeo del
  efectivo, que va en la línea más grande para que el total sea lo que entró a la caja y no es descuento.
- **«Ticket N»** cuenta los tickets cobrados del turno, sin el abierto (2026-10-24: la caja 2 contaba también el abierto).
- **El artículo común** lleva el código `COMUN-<número al azar>-<el contador de artículos antes de su renglón>`, el
  departamento «Productos Comunes», ganancia igual al precio y nada de inventario.
- **El código del producto** se guarda en las ventas y devoluciones con hasta 20 letras (`TCODIGOPRODUCTO`), aunque el
  producto admite 50; en la tienda el más largo tiene 20 (2026-10-24). La caja 2 no lo recorta (sería otro producto): una
  venta con un código más largo queda por revisar, para anotarla a mano, y la bandeja sigue. Un producto sin descripción
  o sin departamento allá va con el nombre de aquí y en el «- Sin Departamento -» de eleventa.
- No hay kits. En la tienda todos los productos llevan inventario (`USA_INVENTARIO`), pero quien administra puede marcar uno
  «no usa inventario» (un servicio, por ejemplo). Con `USA_INVENTARIO` en `f`, el puente escribe el ticket, su renglón, el
  turno, el día y lo de cada departamento, pero no le resta existencia ni le escribe kardex, como eleventa al darlo de alta
  (abajo, «Alta sin inventario»); tampoco al devolverlo o cancelarlo. Solo `f` (sin importar mayúsculas) cuenta como «no
  usa»: vacío o cualquier otra cosa resta como antes. Vale lo que dice eleventa al escribir, no al cobrar (auditoría 2,
  A11-01), con sus dos consecuencias: vendido cuando usaba inventario, cambiado a «no usa» y devuelto, no regresa nada;
  vendido como «no usa», cambiado a «sí usa» y devuelto, regresa una pieza que nunca salió. Eleventa, al venderlo, tampoco
  le escribe existencia, kardex ni apartado (abajo, «Vender uno que no usa inventario»).
- Las cantidades y los montos son `FLOAT` (unas 7 cifras); los acumulados del corte, `NUMERIC(18,4)`.
- Al cobrar no queda ningún apartado: se quitan los de ese ticket.

**Lo que falta confirmar mirando cómo trabaja:**
- en qué orden escribe al cobrar y si todo va en una sola transacción (la caja nueva lo escribe todo en una);
- cancelar, devolver, entradas y salidas, cerrar el turno y el corte: lo que se sabe sale de la copia («Cancelar,
  devolver y cerrar el turno» y «Entradas y salidas de dinero», abajo); falta verlos en vivo cuando pasen de verdad,
  sin hacer operaciones de prueba en la tienda.

Para eso está `observar-eleventa`. Toma una foto de toda la base, solo leyendo; después de hacer algo en eleventa toma
otra y dice qué renglones aparecieron o cambiaron y qué contadores avanzaron.
- Cada comparación se guarda fuera del repositorio y fuera de OneDrive (`AppData\Local\PapeleriaPos\observaciones-eleventa`),
  porque son datos reales.
- La primera vez, por el Wi-Fi de la caja 2, cada foto tardó unos 20 s: casi todo eran idas y vueltas. Ahora los
  contadores, los conteos y las llaves van juntos, y los renglones se piden de a 2,000.

```
dotnet run --project src/PapeleriaPos.Herramientas -- observar-eleventa --servidor <la caja principal> --ruta C:\…\PDVDATA.FDB --usuario SYSDBA
```

#### Verlo en vivo

Lo que la caja 2 escribe al cancelar, devolver y cerrar el turno salió de la copia (paso 4). Para confirmarlo cuando pase
de verdad, en la caja 2 se abre `scripts\observar-en-vivo.cmd`:
- **Se conecta solo:** toma la caja principal del eleventa de esa PC (`pdventa.ini`, `[EnRed] IPServidor`) y la ruta de una
  instalación normal. Pide la clave sin que se vea y abre `observar-eleventa`, solo leyendo.
- **Las notas** van en `Documents\TPV\observaciones-eleventa`, con los demás datos de la tienda.
- **Cuando pase una cancelación, una devolución o un cierre de turno** (en cualquier caja), se escribe qué fue. Además de lo
  que cambió, dice si eleventa hizo lo mismo que la caja 2 (`RevisionEnVivo`):
  - **✓** coincide, por ejemplo «el ticket quedó cancelado» o «el faltante quedó como Salida y en ACUMULADO_SALIDAS del turno»;
  - **✗** eleventa lo hizo distinto, o tocó una tabla que la caja 2 no escribe;
  - **·** no se alcanza a ver en la foto, como un ticket de hace mucho o ventas en el mismo rato.
- **No se hacen operaciones de prueba en la tienda:** se espera a que pasen.
- **Las entradas y salidas de dinero** no se revisan aquí.
- **Para probarlo contra una copia** en un Firebird de prueba están `ELEVENTA_SERVIDOR`, `ELEVENTA_PUERTO`, `ELEVENTA_RUTA` y
  `ELEVENTA_CLAVE`.

Lo que la caja 2 escribe pasa esa revisión sin una sola ✗: hay una prueba que lo fotografía antes y después de cancelar,
devolver y cerrar.

**Lo primero que se vio en vivo (2026-10-11):** en eleventa, una devolución parcial de algo a granel, la cancelación de
lo que quedó de ese ticket y un cierre de turno que cuadró, con una venta en el mismo rato.
- La devolución salió igual en todo.
- La cancelación tuvo dos ✗ que la copia ya tenía y no se habían visto: el subtotal también baja lo devuelto (queda en
  cero) y `NUMERO_ARTICULOS` baja las piezas, no lo de granel («Cancelar, devolver y cerrar el turno», abajo). La caja 2
  ya lo escribe así.
- En el cierre, la ✗ del ticket abierto era de la revisión: eleventa cobró con el ticket abierto y abrió otro, que el
  cierre borró. La revisión ya lo distingue.

### Mandar cada venta (paso 3)

**Ya está la escritura** (`EnvioEleventa.MandarAsync`): una venta en efectivo de la caja nueva entra a eleventa como la
escribe una caja de eleventa al cobrar. Deja el ticket con su folio, sus artículos, la salida de inventario y los
acumulados del turno, del día y del departamento.
- **Todo o nada:** va en una sola transacción. Si choca con otra caja que escribe lo mismo en ese instante (la misma
  existencia), lo vuelve a intentar unas veces.
- **Sin duplicar:** la marca de cada venta es la hora en que se empezó en la caja nueva (`CREADO_EN`, en diezmilésimas de
  segundo, de esa caja). Si se manda otra vez, por ejemplo porque se cortó la red justo al confirmar, regresa el folio
  que ya tenía y no escribe nada.
- **El folio** es el último más uno, tomado dentro de la transacción. Justo después revisa que otra caja no haya cobrado
  con el mismo; si pasó, el ticket de la caja 2 toma el siguiente, porque todavía no se entrega con él
  ([folios repetidos](#lo-que-falta-para-el-piloto-diseño-2026-10-12-por-aprobar)).
- **Lo de cada producto lo toma de eleventa:** su código, nombre, departamento y costo de ese momento. La caja nueva
  manda el ID de eleventa, la cantidad y el importe.
- **Lo que eleventa no tiene** (un artículo común, un producto dado de alta solo en la caja nueva o borrado en eleventa)
  va como artículo común. Así el total de eleventa es lo que entró a la caja.
- **Si eleventa no tiene un turno abierto para esa caja,** lo abre como lo abre eleventa: la hora y la IP en `CAJAS`, el
  renglón del día, el turno en ceros con el fondo y su ticket abierto. Cerrarlo es del paso 4.
- No pone los apartados que eleventa pone al escanear: la caja nueva escanea contra su propia base, y al cobrar ya no
  quedaría ninguno.
- **La nota del ticket (F4 al cobrar, 2026-10-22) no va:** `VENTATICKETS.NOTAS` sigue vacía. La columna existe (un BLOB
  binario, con `IMPRIMIR_NOTA` junto), pero no se sabe cómo la guarda eleventa (¿texto en Windows-1252, RTF?) ni si su
  reimpresión la saca, y escribir algo que eleventa no espera en su base real no vale el riesgo. La nota se queda en el
  POS (en su base, en el ticket de la caja 2 y en sus reimpresiones). Cuando pase una venta con nota en eleventa, se ve
  con `observar-eleventa` y el puente la puede mandar.

Se probó así:
- Con pruebas contra un Firebird de prueba en la misma PC: una base vacía con las mismas tablas, tipos, contadores y
  triggers de eleventa. Corren donde está la variable `PRUEBAS_FIREBIRD` («servidor:puerto»); en el CI no hay Firebird y
  se saltan.
- Contra una copia de la base real, con `probar-envio-eleventa`: lo que deja coincide campo por campo con lo que dejó
  eleventa en la caja 2 al cobrar, y tarda menos de 0.1 s en la misma PC. Esa herramienta escribe, así que solo acepta
  un Firebird en esta misma PC y nunca la base en uso (`PDVDATA.FDB`): donde eleventa vive en esa misma PC, su base también está
  en `127.0.0.1`, y la copia lleva otro nombre:

```
dotnet run --project src/PapeleriaPos.Herramientas -- probar-envio-eleventa --servidor 127.0.0.1 --ruta C:\…\copia.fdb --usuario SYSDBA --caja <ID> --cajero <ID> --articulo <ID>:<cantidad> --comun Recuerdo:15
```

**La bandeja de salida** (`EnvioVentasEleventa`, tabla `EnviosAEleventa`). Así viaja cada venta de la caja 2:
- **Al cobrar** entra a la bandeja en la misma transacción que la venta: aunque la caja se apague justo después, no queda
  una venta cobrada sin mandar. También las que suben de la bandeja de contingencia.
- **Enseguida se intenta mandar**, hasta 2 s (`SegundosAlCobrar`). Si eleventa contesta, el ticket se imprime con su
  folio (decidido por el dueño, 2026-10-10 y 2026-10-11), para devolver en cualquiera de las dos cajas.
- **Si no contesta a tiempo** (la principal apagada, el Wi-Fi caído o lento), el ticket sale con el folio de la caja 2
  (A-000123) y la venta se manda después. Su devolución se hace en la caja 2.
  - Tras una falla de red, o si va otro envío, el cobro no espera: solo el primer cobro sin red tarda los 2 s; los
    demás, lo normal.
- **Una vuelta de fondo** manda lo pendiente cada 30 s (`SegundosEntreEnvios`), de la más vieja a la más nueva. Si es la
  red, deja el resto para la siguiente vuelta. Al volver la red, cada venta toma el siguiente folio de eleventa, y su
  reimpresión ya lo lleva.
- **El ticket** imprime «Folio 4521» (el de eleventa) cuando lo hay. Desde el 2026-10-16 el ticket no lleva QR
  («primero igualar a eleventa»): para devolver se escribe el folio impreso, el de eleventa o el de la caja (B-000123).
  Si eleventa repitió ese folio en otra caja, la caja enseña los dos tickets y se elige por la hora y el total.
- **Lo que eleventa no entendería** queda por revisar y no se manda solo: lo que no fue en efectivo (la tienda solo
  cobra en efectivo). Lo que se canceló antes de intentar mandarlo se descarta: allá nunca existió. Pero si ya se
  intentó mandar, cualquier intento pudo dejarla en eleventa (se cortó por tiempo o por la red después de que eleventa
  la guardó), aunque el último ni se haya conectado: antes de descartarla se busca allá por su marca, y si está, queda
  como enviada y se manda su cancelación (revisiones del 2026-10-17). Si se descartara, eleventa la seguiría teniendo
  como vendida y la lectura no lo sabría: la existencia se iría corriendo. Mientras eleventa no conteste, no se sabe y
  no se descarta.
- **Al restaurar un respaldo de la base de la caja 2** (2026-10-23, [cómo](arquitectura.md#respaldos)): eleventa no se toca, y
  la bandeja regresa como estaba en el respaldo; lo que se mandó después vuelve a estar pendiente, a veces sin ningún
  intento. Mandarlo otra vez no lo duplica (la marca de arriba). Pero «nunca se intentó» ya no quiere decir «no está en
  eleventa»: al restaurar, todo lo pendiente queda con al menos un intento, así cancelarlo aquí, dejarlo por revisar, la
  lectura de las existencias y la búsqueda de un folio también lo buscan allá antes.
- **El redondeo del efectivo** va en la línea más grande, para que el total de eleventa sea lo que entró a la caja. Solo lo
  trae lo que se cobró al peso, hasta el 2026-12-05: desde entonces el efectivo se cobra exacto y no hay redondeo.
- **Cómo va:** `GET /api/eleventa/envios` dice cuántas ventas están pendientes y por revisar, el último error («No
  contesta el eleventa de…») y los folios repetidos. `POST /api/eleventa/enviar` hace la vuelta ya.

Se configura en el servicio de la caja 2, junto con la lectura, en `servicio.json` (la clave, solo en la variable de entorno
`Eleventa__Clave`). La caja y el cajero son los `ID` de eleventa: `CAJAS.ID` de la caja 2, y el cajero a cuyo nombre va lo
de quien no viene de eleventa. Desde el piloto alfa (2026-10-25) cada cosa va a nombre de quien la hizo
([abajo](#los-usuarios-de-eleventa-y-a-nombre-de-quién-va-cada-cosa-el-piloto-alfa)); el cajero sigue haciendo falta:

```json
"Eleventa": { "Activo": true, "Escribir": true, "Servidor": "<la caja principal>", "Base": "C:\\…\\PDVDATA.FDB", "Usuario": "SYSDBA", "Caja": 0, "Cajero": 0 }
```

Se probó de punta a punta en esta PC, con una base importada de la copia y otra copia servida por un Firebird de
prueba:
- se cobró una venta y el ticket salió con el siguiente folio de eleventa;
- se apagó ese Firebird: los tickets salieron con el folio de la caja, con una espera solo en el primer cobro;
- al prenderlo, las pendientes entraron en orden, sin repetirse, y el turno de eleventa cuadró con sus tickets.

### Cancelar, devolver y cerrar el turno (paso 4)

**Cómo lo hace eleventa**, sacado de una copia (sus cancelaciones, devoluciones y turnos cerrados). Los ejemplos son
inventados.

- **Cada devolución** deja un renglón en `DEVOLUCIONES`:
  - `TIPO_DEVOLUCION` es `C` (cancelación del ticket) o `P` (parcial);
  - lleva el turno, el ticket, `PAGADO_EN` del ticket y `DEVUELTO_EN`;
  - `CAJERO` y `CAJA` van como texto: `USUARIOS.USUARIO` y `CAJAS.NOMBRE`;
  - `TOTAL_DEVUELTO` es lo que salió de la caja.
- **La cancelación** deja el ticket con `ESTA_CANCELADO = 't'` y su total. A `SUBTOTAL` y a la ganancia les resta lo
  devuelto, así que quedan en cero, y sus renglones de artículos no se tocan. No lleva `DEVOLUCIONES_ARTICULOS`.
  - Si antes hubo una parcial, se cancela lo que quedó en el ticket.
  - Las cancelaciones de 2024 conservan subtotal, ganancia y artículos: era otra versión de eleventa.
- **La parcial** cambia el ticket original:
  - el artículo baja su `CANTIDAD` y su `TOTAL_ARTICULO`;
  - si se devolvió completo, el renglón se borra (eleventa no deja artículos en cero);
  - el ticket baja `TOTAL`, `SUBTOTAL`, `TOTAL_FACTURABLE` y `GANANCIA`;
  - lleva un renglón de `DEVOLUCIONES_ARTICULOS` por artículo;
  - `CANTIDAD_DEVUELTA` y `FUE_DEVUELTO` del artículo, y `TOTAL_DEVUELTO` del ticket, no se usan.
- **En las dos:**
  - `NUMERO_ARTICULOS` baja las piezas devueltas, nunca más de las que le quedan al ticket. Lo de granel contó uno al vender y no baja, aunque se devuelva todo y
    su renglón se borre; cuenta el tipo de venta que el producto tiene hoy. Así salen en la copia casi todas las
    cancelaciones y parciales desde 2025; las pocas que no, ya no cuadraban desde la venta;
  - un movimiento del corte por artículo (`CORTE_MOVIMIENTOS`, tipo `Devolucion`, `FORMA_PAGO = 'E'`,
    `RAZON_DEVOLUCION = 'V'`), por ejemplo «Devolución "Cuaderno profesional", Ticket #4521»;
  - una entrada al inventario por producto: «Devolución de venta #4521», con la cantidad en negativo y el costo del producto.
- **Los acumulados:** en el turno, el día y el departamento, `ACUMULADO_VENTAS` y la ganancia bajan, y
  `DEVOLUCIONES_VENTAS_EFECTIVO` sube. `VENTAS_EFECTIVO` no se toca. La cancelación también baja `NUMERO_VENTAS`.
- **Al cerrar el turno:**
  - se anotan `TERMINO_EN` y `EFECTIVO_AL_CIERRE`, que es el fondo más el efectivo, menos lo devuelto, más entradas y
    menos salidas;
  - se borra su ticket abierto;
  - si faltó o sobró al contar, queda un movimiento `Salida` («Efectivo faltante al cerrar turno de <cajero> del
    <día que abrió>») o `Entrada` («…sobrante…»), que entra a las salidas o entradas del turno y, como cualquier
    entrada o salida, a las del día solo si ese día ya tiene renglón («Entradas y salidas de dinero», abajo). Así
    `EFECTIVO_AL_CIERRE` es lo que se contó;
  - `ID_OPERACION_FIN` no se usa.
- En la copia todas las devoluciones son del mismo turno que su venta.

**La caja 2 hace lo mismo**, con la misma bandeja y en orden: una devolución nunca llega antes que su venta, ni un turno
se cierra antes que sus ventas.
- **Qué entra a la bandeja:**
  - la cancelación o devolución de una venta que fue a eleventa, en la misma transacción;
  - la devolución en la caja 2 de un ticket que se cobró en eleventa (la ida,
    [abajo](#lo-que-falta-para-el-piloto-diseño-2026-10-12-por-aprobar)), también en la misma transacción;
  - el corte Z de un turno que mandó algo, como el cierre del turno de eleventa;
  - lo que dependía de una venta descartada también se descarta; lo de una venta por revisar, también queda por revisar.
- **Dónde se aplica:** lo devuelto va al turno y al día en que se devuelve, que es cuando sale el dinero de la caja.
  Eleventa no lo ha hecho entre turnos, pero así cuadran sus cortes.
- **Devolver todo lo que le queda al ticket es cancelarlo** (2026-10-24; decidido, por revisar): eleventa nunca deja un
  ticket vendido en cero y sin artículos, y la tienda, para eso, lo cancela. Así lo escribe la caja 2: `C`, sin
  `DEVOLUCIONES_ARTICULOS` y con `NUMERO_VENTAS` uno menos; con una parcial antes, es la cancelación de lo que quedó, como
  la de eleventa. Sale lo que salió de la caja 2. Aquí sigue siendo una devolución (cancelar es de otro permiso y solo del
  mismo día), y la ventana lo dice antes de confirmar.
- **Lo que no se puede mandar solo:**
  - si algo no entra, lo que sigue espera en la bandeja;
  - si ya se arregló a mano en eleventa, `POST /api/eleventa/envios/{id}/a-mano` lo anota y lo demás pasa; si todavía
    falta revisarlo, `POST …/revisar` lo deja por revisar, lo demás pasa y la lectura lo sigue descontando hasta
    anotarlo a mano. Los dos los hace quien entró con «Configuración de la tienda», y quedan en la bitácora (desde el
    2026-10-17);
  - lo que volvió dañado no regresa al inventario de eleventa.
- **El cierre** usa la diferencia del corte Z de la caja 2 (contado menos esperado). Con las entradas y salidas ya en
  eleventa (abajo), su efectivo al cierre queda en lo contado.

**Mientras dure el piloto el corte de la caja 2 se hace en eleventa** (decisión del dueño, 2026-10-12; `CorteEnElPiloto`,
solo para convivir con eleventa):
- el servicio rechaza el corte Z de esa caja, y la caja lo avisa al intentar el corte y al salir;
- el turno de eleventa lo abre eleventa con su fondo y lo cierra su corte: el puente no lo abre ni lo cierra. Si allá no
  hay turno abierto, lo que se manda espera en la bandeja («Abre la caja en eleventa…») y entra en cuanto lo abran;
- un cierre que ya estaba en la bandeja, o el de un corte Z que sube de la contingencia, queda por revisar;
- la caja nueva toma el corte de eleventa: cierra su turno cuando eleventa cierra el que adoptó (2026-10-16,
  [abajo](#lo-que-falta-para-el-piloto-diseño-2026-10-12-por-aprobar)). Mientras eleventa no lo cierre, el turno de la
  caja nueva sigue abierto (puede durar días), así que solo se cancela un ticket del mismo día (después es devolución) y
  no sale el aviso de retiro (el cajón es de las dos).

Se probó como el paso 3, con pruebas contra el Firebird de prueba y de punta a punta contra copias: se cobraron dos
ventas, se canceló una y se devolvió parte de la otra (un artículo completo), y se hizo el corte Z con un faltante. En la
copia quedaron:
- la cancelación y la devolución como las deja eleventa;
- el inventario de vuelta;
- el turno cerrado con lo contado, el faltante como salida y sin ticket abierto.

### Entradas y salidas de dinero (paso 4)

**Cómo lo hace eleventa**, sacado de una copia. Ahí casi todas las `Salida` son faltantes al cerrar el turno y casi todas
las `Entrada`, sobrantes; a mano hay muy pocas (unas tres entradas y ninguna salida). Se distinguen por la descripción:
la del cierre dice «Efectivo faltante al cerrar turno de…», la de una a mano es el comentario que se escribió. Los
ejemplos son inventados.

- **Cada una deja un renglón en `CORTE_MOVIMIENTOS`:**
  - `TIPO` es `Entrada` o `Salida` y `MONTO`, lo que entró o salió, en positivo;
  - `DESCRIPCION` es el comentario tal cual, por ejemplo «Cambio del banco»;
  - `CUANDO_FUE` va con sus diezmilésimas de segundo, y lleva `ID_TURNO` e `ID_CAJA`;
  - sin `FORMA_PAGO` ni `RAZON_DEVOLUCION`, que son de las devoluciones.
- **Los acumulados**, en el momento y no al cerrar: `ACUMULADO_ENTRADAS` o `ACUMULADO_SALIDAS` del turno y del día
  (`CORTE_OPERACIONES`). Al cerrar, `EFECTIVO_AL_CIERRE` las cuenta (fondo + efectivo − devuelto + entradas − salidas).
- **Nada más:** ni ticket ni inventario. Las tablas viejas `MOVIMIENTOS` y `OPERACIONES` ya no se usan (sus últimos
  renglones son de 2024) y `HISTORIAL_USUARIOS` está vacía.
- **Un turno se puede abrir solo para meter dinero:** en la copia hay uno que se abrió, tuvo una entrada y se cerró, sin
  ventas.
- **El día solo si ya tiene renglón.** En la copia:
  - los turnos que abrieron y cerraron el mismo día llevan todo también en el día: las entradas a mano, los faltantes y
    los sobrantes;
  - los que cerraron al día siguiente (o días después) llevan su faltante solo en el turno, y en ninguno de esos casos
    ese día tenía todavía renglón: lo creó el turno siguiente al abrir;
  - o sea, eleventa suma al renglón de ese día y esa caja si ya existe, y no lo crea (una venta, en cambio, sí lo crea).
  - Esto corrige lo que se había dicho del cierre en el paso 4 («al turno, no al día»): los faltantes recientes de la
    copia son todos de turnos que cerraron otro día.

**Lo que no se puede saber de la copia** y queda por ver en vivo:
- una entrada o salida, o un cierre con diferencia, en un turno que ya pasó de la medianoche y ya vendió ese día (así
  ese día ya tiene renglón): si va al día, como lo hace la caja 2, o a ninguno. En la copia no hay ninguno así;
- que el eleventa de hoy siga sumando al día: los turnos de la copia que cerraron el mismo día con entradas, salidas o
  diferencia son todos de un mismo mes de 2025, y no se puede descartar que una versión posterior ya no lo haga;
- si eleventa pone un texto cuando no se escribe comentario (la caja 2 siempre lleva motivo);
- en qué orden escribe y si va en una sola transacción (la caja 2 lo escribe todo en una).

**La caja 2 hace lo mismo**, por la misma bandeja y en orden (`Tipo = MovimientoDeCaja`, con `MovimientoId`):
- **Qué entra a la bandeja:** cada F7 y F8, en la misma transacción que el movimiento, si esta caja manda a eleventa
  (`Eleventa:Escribir`) o si su turno ya mandó algo. También los que suben con la bandeja de contingencia.
- **Antes de la primera venta del turno** también va: si en eleventa no hay turno abierto, lo abre con el fondo, como lo
  abre eleventa (y como el turno de la copia que solo metió dinero). Así el corte de eleventa tiene todo lo que pasó por
  el cajón.
- **Se manda ya:** al guardarla se pide la vuelta, sin esperar los 30 s.
- **Sin duplicar:** su marca es la hora en que se hizo en la caja 2 (`CUANDO_FUE`, en diezmilésimas de segundo), con la
  caja y el tipo. Si se manda otra vez, no se escribe de nuevo.
- **La descripción** es el motivo que se escribió en la caja 2.
- **El día:** suma al de la hora en que se hizo, solo si ya tiene renglón, como eleventa. Lo mismo el faltante o
  sobrante del cierre.
- **Lo que sube sin conexión cuando su turno ya tenía corte Z** queda por revisar: en eleventa ese turno ya se cerró, y
  mandarla abriría otro. Se anota a mano.
- **El corte Z** cierra el turno de eleventa también si el turno solo tuvo entradas o salidas.
- **El cierre cuadra:** lo esperado del corte de la caja 2 ya cuenta entradas y salidas, así que con su diferencia
  (contado menos esperado) `EFECTIVO_AL_CIERRE` de eleventa queda en lo contado. No cuadra con lo que eleventa no tiene:
  los abonos de clientes, el saldo a favor que se devuelve y las ventas que quedaron por revisar (lo que no fue en
  efectivo, o fue mixto).

Se probó con pruebas contra el Firebird de prueba (una entrada antes de vender, una salida, sin duplicar, el día y la
medianoche), sin Firebird (la bandeja, también la de contingencia) y de punta a punta contra copias:
- una entrada antes de la primera venta abrió el turno de eleventa; después, una venta, una salida y el corte Z con
  sobrante. Eleventa cerró con lo contado, con las entradas y salidas en el turno y en el día;
- una salida que subió con la bandeja de contingencia también llegó, y el turno cerró con lo contado;
- una entrada que subió después del corte Z quedó por revisar.

### Cómo ajusta eleventa el inventario, y cómo lo escribe el puente (el conteo, entrega 2)

Para el conteo con el celular (2026-11-27): el POS le va a reportar a eleventa cada diferencia como un ajuste de inventario
igual al que eleventa hace a mano. Aquí está cómo lo guarda eleventa y cómo lo escribe el puente. Desde la entrega 3 lo
llama el servicio al aceptar un conteo del celular, **solo con el interruptor «Mandar los conteos a eleventa» prendido**
([abajo](#el-conteo-del-celular-mandado-a-eleventa-entrega-3)); también lo usan las pruebas y
`probar-envio-eleventa --ajuste`, contra copias.

**Cómo lo hace eleventa** (Inventario › Ajustes), sacado de una copia de la base y visto en vivo en la matriz el 2026-11-27
con `observar-eleventa`, que solo lee. Los ejemplos son inventados. Eleventa no tiene un módulo de conteo: ajusta un
producto a la vez. Un ajuste deja tres cosas y nada más:

| Tabla | Qué queda | Ejemplo: había 12 y quedan 9 |
|---|---|---|
| `INVENTARIO_AJUSTES` | Un renglón. `ID` del contador `GEN_INVENTARIO_AJUSTES_ID`; `FOLIO` igual al `ID` (el contador `INVENTARIO_AJUSTE_FOLIO` existe y no se usa); `CUANDO_FUE` al segundo, sin milésimas; `PRODUCTO_ID`; `CANTIDAD` = **la diferencia con su signo**; `COSTO_UNITARIO` = `PRODUCTOS.PCOSTO` de ese momento; `DESCRIPCION` = el nombre del producto; `MOTIVO`; `CAJA_ID`, `USUARIO_ID`; `ALMACEN_ID` 1 | `CANTIDAD` −3, «Lápiz HB», «Ajuste de inventario #412» |
| `INVENTARIO_HISTORIAL` (el kardex) | Un renglón con `AJUSTE_ID`: `CANTIDAD_ANTERIOR` = lo que había; `CANTIDAD` = la misma diferencia con su signo; `DESCRIPCION` = el motivo; `COSTO_UNITARIO` y `COSTO_DESPUES` = el costo; la misma hora, caja y usuario; `VENTA_POR_KIT` `f`; `ALMACEN_ID` 1; sin `VENTA_ID`, `RECIBO_INVENTARIO_ID` ni `TRANSFERENCIA_ID` | `CANTIDAD_ANTERIOR` 12, `CANTIDAD` −3 |
| `INVENTARIO_BALANCES` | `CANTIDAD_ACTUAL` = lo anterior **más** la diferencia | 9 |

- **El signo va al revés que en las ventas.** En el kardex una venta lleva la cantidad en positivo y la existencia baja
  («Venta #folio»); un ajuste lleva la diferencia con su signo y la existencia es lo anterior más eso. Con la aritmética de
  una venta, el ejemplo quedaría en 15.
- **El motivo:** sin escribir nada, «Ajuste de inventario #folio»; escribiendo algo, «Ajuste: » más lo escrito. El kardex
  lleva el mismo texto.
- **No lleva turno** y no toca `TURNOS`, el corte ni `PRODUCTOS` (`DINVENTARIO` sigue desactualizado). La ventana «Ajustar»
  a veces recalcula `PRODUCTOS.PORCENTAJE_GANANCIA` del producto con su precio y su costo: es un dato derivado, y el puente
  no lo escribe.
- **Eleventa lee lo que había al guardar, y se niega** si cambió: con la ventana «Ajustar» abierta se vendió una pieza en
  otra caja, y al guardar avisó que el inventario cambió y no guardó nada.
- Los triggers solo ponen el `ID` si viene vacío: lo que no se escriba, no pasa solo.

**Cómo lo escribe el puente** (`EnvioEleventa.AjustarInventarioAsync`, en `EnvioEleventa.Ajustes.cs`). Recibe el producto
de eleventa, **la diferencia con su signo** (nunca el total), la hora del ajuste y, si se quiere, la hora en que se contó.
Una transacción corta por producto, de las mismas de las ventas (foto fija, sin esperar candados), en este orden:

1. **La huella:** si eleventa se restauró a un respaldo anterior, no escribe (como en cada venta). El contador de los
   ajustes ya es uno de los que la huella sabe revisar.
2. **La marca, para no repetir.** El dueño decidió que el motivo sea el de un ajuste a mano, así que el motivo no dice de
   qué conteo viene. La marca es **el producto, la hora al segundo y la diferencia**: si ya hay un ajuste con las tres
   cosas, ya entró, y se regresa su `ID` sin escribir (se cortó la red al confirmar, o se restauró un respaldo del POS).
   Quien lo manda fija la hora **una vez**, la guarda antes de escribir y la repite igual en cada reintento.
3. **El producto:** su nombre y su costo se leen de eleventa en ese momento. Si eleventa ya lo borró (o no lo tiene), no se
   escribe y queda por revisar.
4. **Que nadie lo haya ajustado después de contarlo:** si el kardex del producto tiene un renglón con `AJUSTE_ID` y hora
   posterior a la del conteo, no se aplica: manda lo más nuevo. Una venta después de contar no lo detiene.
5. **Lee la existencia y escribe:** el ajuste (con el `ID` tomado antes del contador, porque el motivo lleva el folio), su
   renglón del kardex y la existencia = lo leído más la diferencia.

A nombre de la caja y del cajero de eleventa con los que el puente escribe las ventas de esa caja
(`Eleventa:Caja`, `Eleventa:Cajero`): en eleventa no queda quién contó ni quién aceptó. El método regresa el `ID` del
ajuste (que es su folio), si ya estaba, lo que había y lo que quedó.

- **Si eleventa vende mientras tanto,** Firebird rechaza la escritura (la existencia ya es otra), y el puente vuelve a leer
  y lo intenta de nuevo hasta cinco veces, como con las ventas; si sigue chocando, sale el error y no queda nada escrito.
  Es lo mismo que hace eleventa al negarse a guardar.
- **Nada queda a medias:** el ajuste, su kardex y la existencia entran juntos o no entra ninguno.
- **Las fracciones:** las cantidades de eleventa son `FLOAT`. La cuenta se hace con el número como se ve (1.1 − 0.7 = 0.4)
  y no con el error del `FLOAT` (0.40000004).

**Los huecos de la marca, y cómo se cierran** (decidido, por revisar):

| Hueco | Qué se hizo |
|---|---|
| Dos ajustes del mismo producto con la misma hora y la misma diferencia: el segundo se tomaría por el primero y no se escribiría | Es regla de quien manda: **nunca dos ajustes del mismo producto con la misma hora.** El puente no puede distinguir un reintento de un segundo ajuste igual; quien acepta el conteo (la entrega siguiente) le da a cada renglón su hora y, si un producto ya tiene esa, toma el segundo siguiente. `probar-envio-eleventa` ya lo hace así |
| Dos conteos del mismo producto el mismo día: el ajuste del primero tiene hora posterior a cuando se contó el segundo, y el paso 4 lo tomaría por un ajuste a mano | Quien manda dice qué ajustes de ese producto escribió el propio POS (`AjustesDelPos`, los `ID` que guarda): esos no cuentan como «a mano» |
| Alguien ajusta a mano en eleventa el mismo producto, en el mismo segundo y por la misma diferencia | Se tomaría por «ya entró» y el conteo no se aplicaría. No se cerró: la hora de la marca la fija el POS al aceptar, y haría falta que alguien guardara a mano el mismo ajuste en ese mismo segundo |
| Se restaura un respaldo del POS de antes de aceptar el conteo, y se acepta otra vez con otra hora | Lo detiene el paso 4: el ajuste que ya entró tiene hora posterior a la del conteo y el POS restaurado no lo conoce, así que no se aplica otra vez y queda por revisar |

**Otras decisiones** (decidido, por revisar):

- El usuario del ajuste es siempre el cajero de la configuración de la caja, no el de quien aceptó (en las ventas sí va
  quien cobró): es lo que pidió el dueño, que no quede el nombre de nadie.
- Un producto sin renglón en `INVENTARIO_BALANCES` parte de cero y se le crea, como en una venta. En la tienda todos lo tienen.
- Un producto con `PRODUCTOS.USA_INVENTARIO` en `f` no se ajusta: queda por revisar como «otra cosa» («no lleva inventario en
  eleventa: su conteo no se manda»), sin escribir nada, como en la recepción. No se ha visto qué hace Inventario › Ajustes de
  eleventa con un producto así (auditoría 2, A11-01).
- Un ajuste sin diferencia no se escribe (eleventa no tiene ajustes en cero): es un error de quien llama.
- El producto borrado queda por revisar como «otra cosa»; el ajustado a mano después, como «eleventa ya lo tenía»
  (`MotivoPorRevisar`): no se agregaron motivos nuevos.

**Las herramientas:**

- `probar-envio-eleventa --ajuste <producto>:<diferencia>` (se puede repetir; `--hora` fija la marca) escribe el ajuste en
  una copia y enseña qué cambió y la revisión de abajo. Sigue sin aceptar la base en uso (`PDVDATA.FDB`) ni un Firebird de
  otra PC.

```
dotnet run --project src/PapeleriaPos.Herramientas -- probar-envio-eleventa --ruta C:\…\copia.fdb --usuario SYSDBA --caja <ID> --cajero <ID> --ajuste <ID>:-3 --ajuste <ID>:0.5
```

- `observar-eleventa` revisa cada ajuste que ve entre dos fotos contra lo que escribiría el POS: el folio, la hora al
  segundo, el motivo, el nombre y el costo del producto, su renglón del kardex, que empiece en lo que había y que la
  existencia quede en lo anterior más la diferencia, y los dos contadores. Un motivo escrito a mano y el
  `PORCENTAJE_GANANCIA` recalculado salen con «·» (se esperan y el POS no los escribe). Si cambió otra tabla, lo dice: con
  ✗ si no es de nada conocido, y con «·» si es de una venta, una devolución o un corte, que pudo hacer otra caja en ese rato.

**Se probó así:**

- Con el Firebird de prueba (`AjusteDeInventarioEnEleventaTests`; el esquema de prueba ya trae `INVENTARIO_AJUSTES` y sus
  contadores): campo por campo; la cadena del kardex y la existencia con ajustes hacia arriba, hacia abajo, con fracción,
  hasta cero y con una venta en medio; repetir el mismo ajuste no lo duplica; un fallo justo antes de confirmar y un choque
  con otra caja no dejan nada; eleventa vende a media escritura (con el intermediario de red, protocolo 10) y el ajuste
  parte de la existencia nueva; el producto borrado; el ajuste a mano posterior; eleventa restaurada.
- Contra una copia de una base real, en la PC de desarrollo, con `probar-envio-eleventa --ajuste`: un ajuste hacia abajo,
  uno con fracción hacia arriba y uno hasta cero quedaron iguales, columna por columna, a los que la copia ya traía hechos
  a mano; solo cambiaron las tres tablas y los dos contadores; repetirlos con la misma hora no escribió nada; el producto
  borrado no se escribió. Cada uno tardó menos de 0.05 s.

**Lo que falta:** verlo en la tienda: cómo enseña eleventa (su kardex y su reporte de movimientos) un ajuste que no
escribió él, y si otra caja ve la existencia nueva sin reiniciar. Lo demás (el tipo de envío en la bandeja, el interruptor,
la hora de cada renglón, la huella y la lectura) es la sección que sigue.

### El conteo del celular, mandado a eleventa (entrega 3)

2026-11-27, la «entrega 3» de [la propuesta](propuestas/conteo-del-celular-a-eleventa.md). De punta a punta: el celular
manda la lista → en la caja, Inventario (F4) › «Conteos del celular» se revisa y se acepta con el teclado → cada producto
con diferencia entra a la bandeja hacia eleventa → el puente escribe el ajuste (la sección de arriba) → la pantalla y el
celular dicen de cada producto «Va a eleventa», «Ya quedó en eleventa» o «Eleventa no lo tomó: …». Lo marcado «por revisar»
se decidió sin el dueño.

**El interruptor.** «Mandar los conteos a eleventa», en Configuración › Inventario de la caja (solo se ve en el piloto, con
«Configuración de la tienda»; se maneja con el teclado; queda en la bitácora). **Apagado de fábrica.** Se manda solo si se
cumplen las tres cosas: la lectura prendida (`Eleventa:Activo`), el puente escribiendo (`Eleventa:Escribir`) y el
interruptor. Si falta cualquiera, aceptar deja la lista «por capturar» a mano, como en la entrega 1, y no se escribe nada.
El interruptor se revisa **otra vez al mandar cada ajuste**: si se apaga con algo en la bandeja, eso espera («Está apagado
«Mandar los conteos a eleventa»…») hasta prenderlo o dejarlo por revisar.

**Qué pasa al aceptar** (`ApiConteosDelCelular.AceptarAsync`, `ConteosParaEleventa`), en una sola transacción de la base del
POS, antes de escribirle nada a eleventa:

| Qué | Cómo queda |
|---|---|
| La diferencia de cada producto | `aceptado + movido desde que se contó − lo que dice el sistema`, como en la entrega 1. Nunca el total. Lo que cuadra no se manda; lo dado de alta aquí, tampoco |
| La existencia del POS | **Toma la diferencia ya**, con un movimiento de conteo de esa lista (como fuera del piloto) |
| La bandeja | Un envío por producto (`TipoEnvioEleventa.AjusteDeConteo`, con el renglón del conteo), en el orden de la lista |
| La marca | Cada renglón guarda su `MarcaUtc`: la hora del ajuste en eleventa, al segundo, fijada **una sola vez**. Cada renglón lleva su propio segundo (el primero, el de aceptar; los demás, los siguientes), y nunca una hora que ya tenga otro ajuste del POS de ese producto. Los reintentos repiten la misma |
| El renglón | «Va a eleventa» (`Pendiente`) |

**Qué manda el puente** de cada uno (`ConteosParaEleventa.ArmarAsync`): el producto de eleventa, la diferencia, la marca,
`ContadoLocal` = cuándo se contó ese producto y `AjustesDelPos` = los `INVENTARIO_AJUSTES.ID` que el POS ya escribió de ese
producto (cada renglón guarda el suyo al confirmarse, `AjusteEleventa`). A nombre de la caja y del cajero de la
configuración de la caja que aceptó.

**En la bandeja** va con lo demás, con el mismo candado, el respaldo del día, los reintentos y la huella, con estas
diferencias (por revisar):

- **No espera detrás de las ventas de su caja ni las detiene.** Un ajuste no lleva turno ni ticket: si la caja tiene una
  venta esperando (eleventa sin turno abierto), el conteo pasa; y si un ajuste no entra, lo que sigue pasa. Sin red, no
  entra nada de nadie, como siempre. Tampoco cuenta como «algo antes» para el folio del cobro.
- **Lo que eleventa no toma** (`ChoqueConEleventa`: borró el producto, o alguien lo ajustó allá después de contarlo) queda
  por revisar de inmediato, con su motivo: el renglón dice «Eleventa no lo tomó: …» y **la existencia del POS regresa** (el
  movimiento contrario, del mismo conteo). Los demás renglones siguen: va uno por transacción.
- **Eleventa restaurada:** la huella ya trae el contador de los ajustes (`GEN_INVENTARIO_AJUSTES_ID`); el puente se detiene
  como con las ventas. Al reanudar, el ajuste que se perdió queda por revisar («Eleventa ya no tiene este ajuste…») y su
  existencia de aquí regresa a la de eleventa.
- **«Dejar por revisar» y «Ya lo anoté en eleventa»** de la pantalla de la bandeja valen también para un ajuste: el
  primero lo busca antes en eleventa por su marca (si ya estaba, queda enviado); el segundo deja el renglón «capturado».

**La existencia del POS entre aceptar y la siguiente lectura** (lo que se decidió para que no rebote ni se cuente dos
veces):

| Momento | Eleventa | POS | Qué hace la lectura |
|---|---|---|---|
| Al aceptar (había 12, se contaron 9) | 12 | 9, con su movimiento de conteo | Nada todavía |
| El ajuste sigue pendiente | 12 | 9 | Lo cuenta como «lo que esta caja movió y allá no está» (−3), igual que una venta pendiente: 12 − 3 = 9, sin diferencia |
| Va en camino y no se sabe si entró (se cortó la red) | 12 o 9 | 9 | No ajusta ese producto esa vez («en camino»), como con una venta |
| Ya entró | 9 | 9 | Sin diferencia: **no anota ningún movimiento** |
| Eleventa vendió 2 mientras tanto | 7 | 9 → 7 | Su ajuste de siempre (−2): es venta de eleventa |
| Eleventa no lo tomó | 12 | 9 → 12 al quedar por revisar, con el movimiento contrario del conteo | Sin diferencia |

Así el ajuste que el propio POS escribió **no vuelve por la lectura como movimiento**, y ni la diferencia ni su regreso
cuentan como «movido» para el siguiente conteo (son movimientos del documento del conteo, que nunca cuentan).

**Lo movido desde que se contó, del kardex de eleventa** (`KardexDeEleventa`, `KardexDelConteo`; resuelve el límite de la
entrega 1). En el piloto, al abrir y al aceptar una lista se lee `INVENTARIO_HISTORIAL` de sus productos desde la hora en
que se contó cada uno (`CUANDO_FUE`), y de ahí sale lo que eleventa movió: una venta (con `VENTA_ID`) lleva la cantidad en
positivo y **resta**, su devolución va en negativo y suma; una recepción o un alta (con `RECIBO_INVENTARIO_ID`) **suma**. Los
ajustes que anota la lectura en el kardex del POS dejan de contar: decían cuándo se leyó, no cuándo pasó, y lo que eleventa
vendió en los minutos antes de contar se restaba dos veces.

- **Lo del propio POS no se cuenta dos veces:** los renglones de las ventas que mandó el puente (por su ticket), de sus
  devoluciones y de sus ajustes de conteos (por su `ID`) no cuentan; ya están en el kardex de aquí o son correcciones.
- **Un ajuste a mano en eleventa después de contar** se ve ahí mismo: ese producto no se aplica («Se ajustó en eleventa a
  las 10:42, después de contarlo: vale ese ajuste…») y no llega a la bandeja. Si lo ajustan después de aceptar, lo detiene
  el puente (arriba).
- **Un renglón que el POS no sabe sumar** (una transferencia, o uno sin venta, recibo ni ajuste) tampoco se aplica:
  «cuéntalo otra vez». En la copia de la tienda no hay ninguno (de unos 82 mil renglones, todos son venta, recibo o ajuste).
- **La existencia y el kardex, del mismo momento:** al aceptar se lee el kardex, se pide la lectura y se lee el kardex otra
  vez; si entre los dos algo cambió en esos productos, se repite (hasta 3 veces; después, 409 `eleventa-se-mueve`). Y si
  hay algo de esos productos en la bandeja que no se sabe si ya entró, no se acepta todavía (409 `en-camino`).
- Sin de dónde leer el kardex (las pruebas sin eleventa), vale lo de antes: lo que anotó la lectura.

**En la base del POS** (migración `MandarConteosAEleventa`): `ConfiguracionesSucursal.MandarConteosAEleventa`;
`EnviosAEleventa.ConteoRenglonId`; y en `ConteosDelCelularRenglones`, `MarcaUtc`, `AjusteEleventa` y `EleventaMotivo`. El
estado del renglón (`Eleventa`) gana `Pendiente`, `Enviado` y `PorRevisar`.

**Se probó así:**

- `ConteoMandadoAEleventaTests`, con el Firebird de prueba, la lectura y la bandeja de verdad, de punta a punta: mandar la
  lista como celular, aceptarla y ver en eleventa el ajuste, su kardex y la existencia campo por campo; eleventa vende
  antes de contar (no cuenta) y entre contar y aceptar (sí); la lectura siguiente no la deshace ni la duplica; dos conteos
  del mismo producto el mismo día; aceptar dos veces y el reintento tras un corte no duplican; un producto que eleventa no
  toma no detiene a los otros y su existencia regresa; el ajustado a mano después de contar; eleventa restaurada; el
  interruptor apagado, apagado con algo en la bandeja y el puente sin escribir no escriben nada.
- La pantalla y el interruptor, solo con el teclado: `ConteosDelCelularEnLaCajaTests` y `MandarConteosEnConfiguracionTests`.
- Contra una copia de una base real, en la PC de desarrollo (el servicio completo contra la copia servida en 127.0.0.1, con
  un guion haciendo de celular y de caja, y `observar-eleventa` tomando la foto antes y después): un conteo de 20
  productos, 16 con diferencia (hacia arriba, hacia abajo, con fracción y hasta cero), con una venta de eleventa antes de
  contar y otra entre contar y aceptar. Los 16 ajustes entraron en 0.6 s (unos 25 ms cada uno), todas las comparaciones de
  `observar-eleventa` salieron en ✓, solo cambiaron las tres tablas y los dos contadores, y después de la lectura la
  existencia del POS quedó igual a la de eleventa (más una venta de aquí que seguía por revisar, como debe).

**Lo que queda por revisar o por hacer:**

- **Los relojes.** «Desde que se contó» compara la hora del celular (corregida contra la de la PC del servicio) con la
  hora que cada caja de eleventa le pone a sus movimientos. Si el reloj de una caja de eleventa va distinto al de la PC del
  servicio, lo que esa caja vendió en ese desfase alrededor de la hora del conteo cuenta de más o de menos. Conviene
  revisar la hora de las PC antes del primer conteo real (ya está en Recomendaciones del plan: comparar la hora de la caja
  con la de eleventa).
- **La hora de los ajustes de un conteo grande:** cada renglón lleva su segundo, así que el último de una lista de 100
  diferencias queda con una hora 100 segundos después de aceptar. Solo se nota en el orden del kardex de eleventa.
- **La red caída a media bandeja** no se probó con ajustes en particular: es el mismo código de las ventas (se reintenta y
  la marca evita el duplicado), y lo que sí se probó es el reintento después de un corte.
- **No se ha visto en la tienda** (la entrega 4): contra `PDVDATA-ENSAYO.FDB`, con el eleventa de ensayo abierto.

### Cómo da de alta, edita y elimina eleventa un producto (el catálogo único)

Para que el POS pueda mandar en el catálogo ([catálogo único](propuestas/central-catalogo-unico.md), decisión 3): el puente
le va a escribir a eleventa las altas, los cambios y las bajas de los productos y de los departamentos que se hagan en el POS.
Aquí está cómo lo hace eleventa. **Lo vio el dueño en la matriz, con la base real,** con `observar-eleventa` (que solo lee):
el 27 de noviembre (nombre, departamento y código de un producto; crear, renombrar y borrar un departamento), el 28 (alta,
alta a granel, sin inventario, «Cambiar a kit», eliminar) y el 30 (alta, precio, mayoreo, costo, agregar existencia, crear y
borrar un departamento, eliminar un producto con existencia). Algunas cosas se completaron revisando una copia de la base de la
matriz del 2026-10-24, de solo lectura. Cada renglón dice de dónde sale: **visto** en la tienda o **deducido** de la copia. Los
ejemplos son inventados. **Ya no falta nada por observar para la parte A.**

**Las llaves.** En `PRODUCTOS` la llave primaria es **el código** (`CODIGO`, de hasta 50 letras): eleventa no acepta un código
repetido (visto). El `ID` lo pone el disparador con `GEN_PRODUCTOS_ID` si viene vacío. Ninguna tabla tiene una llave foránea a
`PRODUCTOS`. Unas tablas apuntan al producto por su **código** y otras por su **`ID`** (deducido de la copia, columna por columna):

| Por el código (texto) | Por el `ID` |
|---|---|
| `VENTATICKETS_ARTICULOS.PRODUCTO_CODIGO` (los artículos de cada ticket, también los de la venta en pantalla) | `INVENTARIO_BALANCES.PRODUCTO_ID` (la existencia) |
| `DEVOLUCIONES_ARTICULOS.CODIGO_PRODUCTO` | `INVENTARIO_HISTORIAL.PRODUCTO_ID` (el kardex) |
| `HISTORIAL_INVENTARIO.CODIGO_PRODUCTO` (el kardex viejo; en la copia tiene renglones) | `INVENTARIO_AJUSTES.PRODUCTO_ID` |
| `PROMOCIONES_POR_CANTIDAD.PRODUCTO_CODIGO` | `INVENTARIO_RECIBOS_DETALLE.PRODUCTO_ID` |
| `VENTAS`, `PRODUCTOS_CFDI`, `PRODUCTOS_UDF_RECARGAS`, `PRODUCTOS_UDF_SERVICIOS` (`PRODUCTO_CODIGO`; vacías en la copia) | `INVENTARIO_APARTADO.PRODUCTO_ID`, `ARTICULO_COMPONENTES` y `PRODUCTO_COMPONENTES` (vacías en la copia) |
| `LISTA_DE_COMPRA` y `ARTICULOS_DE_OC` (las dos: `CODIGO_PRODUCTO` y `ID_PRODUCTO`; vacías en la copia) | |

Por eso **cambiarle el código a un producto deja sus ventas, devoluciones, kardex viejo y promociones con el de antes**: la
existencia y el kardex nuevo lo siguen (van por `ID`), lo demás no.

| Caso | Qué escribe eleventa | De dónde |
|---|---|---|
| **Alta**, con inventario y sin existencia | `PRODUCTOS` (abajo); `INVENTARIO_BALANCES` en 0; un recibo «Alta inicial de producto» (abajo) | Visto (28 y 30) |
| **Alta a granel** con existencia | Lo mismo, con `TVENTA` `D` y su medida (`MEDIDA_ID` 3, metro, en lo observado); el balance, el recibo y el kardex con la existencia | Visto (28) |
| **Alta sin inventario** | Solo `PRODUCTOS`, con `USA_INVENTARIO` `f`: sin balance, recibo ni kardex | Visto (28) |
| **Vender uno que no usa inventario** | El ticket, sus renglones y las sumas; nada en `INVENTARIO_BALANCES`, `INVENTARIO_HISTORIAL` ni `INVENTARIO_APARTADO`, aunque tenga un renglón de existencia en negativo, y sin ningún mensaje | Visto en la VM de ensayo (2026-12-09: eleventa 5.10.3.21, base 216, productos inventados) |
| **Cambiar a «no usa inventario» uno en −1** | Solo `PRODUCTOS`: `USA_INVENTARIO` a `f` (y `CHECADO_EN`, como abajo). Su renglón de existencia se quedó en −1, sin kardex. Después, F4 › Agregar y el kardex ya no lo dejan: «Producto sin uso de inventario» | Visto en la VM de ensayo (2026-12-09) |
| **Cambiar el nombre** | Solo `PRODUCTOS.DESCRIPCION` | Visto (27) |
| **Cambiar el departamento** | Solo `PRODUCTOS.DEPT` | Visto (27 y 30) |
| **Cambiar el código** | Cambia `PRODUCTOS.CODIGO` y conserva el `ID` (lo demás sigue con el código de antes: arriba) | Visto (27) |
| **Cambiar solo el precio** | `PVENTA` y `PFINAL` al nuevo, `PVENTA_ANTERIOR` al de antes. Nada fuera de `PRODUCTOS` | Visto (30) |
| **Cambiar solo el mayoreo** | `MAYOREO` y `PMAYOREOFINAL` al nuevo, `PMAYOREO_ANTERIOR` al de antes | Visto (30) |
| **Cambiar solo el costo** | `PCOSTO` al nuevo, `PCOSTO_ANTERIOR` al de antes. No recalcula `PORCENTAJE_GANANCIA` | Visto (30) |
| **Precio y costo a la vez** | Los dos, cada uno con su `*_ANTERIOR` | Visto (30) |
| **Agregar existencia (F4) cambiando costo, precio y mayoreo** | Un recibo «Recepción de inventario #folio» (como el de abajo, uno por producto) con su renglón, kardex y balance; en `PRODUCTOS` el precio y el mayoreo con su `PVENTA_ANTERIOR`, `PMAYOREO_ANTERIOR` y `*FINAL`, y el costo en `PCOSTO` **sin tocar `PCOSTO_ANTERIOR`**; y aquí sí recalcula `PORCENTAJE_GANANCIA` = (precio − costo) / costo × 100 | Visto (30). Que el costo nuevo es el **costo promedio** con lo que había (opción `inventarios.metodo_costo` de eleventa, en «Costo Promedio») y que el porcentaje usa ese promedio: deducido de la copia ([recibir mercancía con eleventa](propuestas/recibir-mercancia-con-eleventa.md#lo-que-hace-eleventa-en-f4)) |
| **«Cambiar a kit»** (lo que la tienda usa para pasar de granel a pieza) | No lo marca como kit (`ES_KIT` sigue en `f`): solo `TVENTA` de `D` a `U` y `MEDIDA_ID` de 3 (metro) a 1 (pieza) | Visto (28) |
| **Eliminar** | No borra la fila: a `CODIGO` le agrega un guion y una cola al azar, y llena `ELIMINADO_EN`. El código queda libre para otro producto | Visto (28 y 30) |
| **Eliminar uno con existencia** | **No lo deja.** Primero se ajusta la existencia a 0 (un ajuste normal) y luego sí se elimina | Visto (30) |
| **Eliminar uno que está en la venta en pantalla de una caja** | No lo deja: hay que esperar a que esa caja cobre o lo quite | El dueño (30) |

La primera vez que se modifica un producto desde la ventana de Modificar, eleventa además llena `CHECADO_EN` con la fecha (visto
el 30); el 27 se vio también que rellena `PROVID` en −1 si está vacío. No es parte del cambio.

**La fila de `PRODUCTOS` en un alta** (vista el 28 y el 30):

- `CODIGO`, `DESCRIPCION`, `DEPT` (el `ID` de `DEPARTAMENTOS`);
- `TVENTA` `U` y `MEDIDA_ID` 1 por pieza; a granel, `D` y su medida (`MEDIDAS`: 1 pieza, 3 metro, 5 litro; el 4, kilo, está
  desactivado). La pieza a granel (las impresiones) es `D` con 1;
- `PCOSTO` (el costo); `PVENTA` y `PFINAL` iguales (el precio; aquí no se desglosa IVA: `IMPUESTOS` va vacío, nunca nulo);
  `MAYOREO` y `PMAYOREOFINAL` iguales (el precio de mayoreo; sin mayoreo, el mismo precio de menudeo: así está la mayoría
  de la copia);
- `PVENTA_ANTERIOR`, `PCOSTO_ANTERIOR` y `PMAYOREO_ANTERIOR` en 0; `ES_KIT` `f`; `USA_INVENTARIO` `t`;
- `DINVMINIMO` y `DINVMAXIMO` en 0 si no se escriben; `PROVID` −1;
- `CHECADO_EN` vacío en el alta (visto el 30; el 28, en un alta por pieza, salió con la fecha);
- `UMEDIDA` y `PORCENTAJE_GANANCIA` no dicen nada útil: `UMEDIDA` trae un número grande sin relación con la unidad ni con la
  medida, distinto entre productos (parece un resto de la memoria del programa), y `PORCENTAJE_GANANCIA` en el alta no es el
  margen (solo F4 lo recalcula con la fórmula de arriba).

**El recibo «Alta inicial de producto»** (visto el 28 y el 30; todos los recibos de alta de la copia tienen esa forma):

| Tabla | Qué queda |
|---|---|
| `INVENTARIO_RECIBOS` | `ID` del contador `GEN_INVENTARIO_RECIBOS_ID` (lo pone el disparador); `FOLIO` igual al `ID`; `RECIBIDO_EN` al segundo; `CAJA_ID`, `USUARIO_ID`; `ALMACEN_ID` 1; sin `ORDEN_DE_COMPRA_ID` |
| `INVENTARIO_RECIBOS_DETALLE` | Un renglón: `INVENTARIO_RECIBO_ID`, `SECUENCIA` 1, `PRODUCTO_ID`, `CANTIDAD_RECIBIDA` = la existencia inicial (0 si no se escribió), `COSTO_UNITARIO` = el costo |
| `INVENTARIO_HISTORIAL` (el kardex) | `RECIBO_INVENTARIO_ID`; `DESCRIPCION` «Alta inicial de producto»; `CANTIDAD_ANTERIOR` 0; `CANTIDAD` = la existencia inicial; `COSTO_UNITARIO` y `COSTO_DESPUES` = el costo; la misma hora, caja y usuario; `VENTA_POR_KIT` `f`; `ALMACEN_ID` 1 |
| `INVENTARIO_BALANCES` | `CANTIDAD_ACTUAL` = la existencia inicial, `ALMACEN_ID` 1 |

El 28, el contador de los tickets también avanzó uno, quizá por otra caja: el alta no escribió ningún ticket (el 30 no pasó).

**Eliminar** (visto el 28 y el 30). Al código se le agrega un guion y una cola al azar; en lo observado quedó de 20 letras en total
(deducido de pocos casos: no hay que contar con un largo fijo). La venta en pantalla de cada caja está en la base: es su ticket
con `ESTA_ABIERTO` `t` (la copia trae uno, vacío, por caja), y sus artículos guardan el código: por eso eleventa sabe que no puede
eliminar lo que está ahí. La otra caja de eleventa deja de ver un producto eliminado; uno **nuevo** lo encuentra de inmediato, sin
reiniciar (el dueño, 2026-11-30): eleventa busca en la base y no en una copia en memoria.

**Los departamentos** (`DEPARTAMENTOS`: `ID`, `NOMBRE`, `ACTIVO` de una letra, `PORCENTAJE_IMPUESTO`; ni el nombre es único ni hay
llaves foráneas: `PRODUCTOS.DEPT` y los acumulados del corte por departamento solo guardan el número. `DEPTS` y `GEN_DEPTS_ID` son
de una tabla vieja que no se usa).

| Caso | Qué escribe eleventa | De dónde |
|---|---|---|
| **Crear** | `GEN_DEPARTAMENTOS_ID` + 1 y un renglón con `NOMBRE`, `PORCENTAJE_IMPUESTO` 0 y `ACTIVO` 1. Nada más. **El nombre se corta a 20 letras** (se escribió uno más largo) | Visto (27 y 30) |
| **Renombrar** | Solo `NOMBRE` | Visto (27) |
| **Borrar** | Borrado suave: `NOMBRE` pasa a «<nombre> Eliminado dd/mm/aaaa hh:mm:ss» y `ACTIVO` a 0. Si tiene productos, eleventa lo deja y **sus productos pasan al departamento «- Sin Departamento -»** (su `ID` se busca por el nombre, no se fija) | Visto (27 y 30) |
| **La otra caja** ve el departamento nuevo de inmediato | | El dueño (30) |

### Recibir mercancía: cómo lo escribe el puente (R1)

2026-11-30, la entrega R1 de [recibir mercancía con eleventa](propuestas/recibir-mercancia-con-eleventa.md): el puente ya sabe
escribir una recepción como el F4 de eleventa. Desde R2 la llama la bandeja (abajo, «Recibir mercancía en el POS»); también
`probar-envio-eleventa --recepcion`, contra copias, que sale con 1 si no la escribió.

**Qué escribe** `EnvioEleventa.RecibirAsync` (`EnvioEleventa.Recepciones.cs`), toda la recepción en una sola transacción corta
(foto fija, sin esperar candados); de cada producto, en el orden en que llegó:

| Tabla | Qué queda |
|---|---|
| `INVENTARIO_RECIBOS` | Un recibo por producto: `ID` de `GEN_INVENTARIO_RECIBOS_ID`, `FOLIO` = `ID`, `RECIBIDO_EN` = la marca al segundo, la caja y el cajero de la configuración (`Eleventa:Caja`, `Eleventa:Cajero`), `ALMACEN_ID` 1 |
| `INVENTARIO_RECIBOS_DETALLE` | Su único renglón: `SECUENCIA` 1, la cantidad y el costo de la nota |
| `INVENTARIO_HISTORIAL` | «Recepción de inventario #folio», `CANTIDAD_ANTERIOR` = lo que había, la cantidad en positivo, `COSTO_UNITARIO` = el de la nota, `COSTO_DESPUES` = el promedio a tres decimales |
| `INVENTARIO_BALANCES` | Lo que había **más** lo recibido (sin renglón, se crea) |
| `PRODUCTOS` | `PCOSTO` = el promedio a cuatro decimales y `PORCENTAJE_GANANCIA` = (`PVENTA` − `PCOSTO`) / `PCOSTO` × 100 a tres. Nada más: ni `PCOSTO_ANTERIOR`, ni el precio, ni el mayoreo |

El promedio: con existencia, (lo que había × `PCOSTO` + lo recibido × el costo de la nota) / el total; sin existencia, el de la nota. Se
calcula con los números de eleventa en esa misma transacción. El mismo producto dos veces se junta en un recibo (la cantidad se suma
y el costo se pondera).

**Antes de escribir,** en la misma transacción, y si algo falla no se escribe nada (`ChoqueConEleventa`, queda por revisar):

1. La huella: el contador de los recibos ya es uno de los que sabe revisar (`RestauracionDeEleventa`).
2. La marca: si ya están los recibos de **todos** sus productos con esa hora y esas cantidades, ya entró y regresa los mismos sin
   escribir. Si están unos sí y otros no, no fue el POS (lo escribe todo junto): por revisar. `BuscarRecepcionAsync` lo busca sin escribir.
3. El método de costo de eleventa (`CONFIGURACION`, `inventarios.metodo_costo`) tiene que ser «Costo Promedio»; otro valor, o
   ninguno, no se escribe.
4. Todos los productos existen sin borrar, llevan inventario y no son kits (no se sabe qué hace F4 con ellos): dice todo lo que falta
   de una vez, con el nombre del que se borró. La existencia se lee al milésimo, como la lectura. **Con existencia negativa** (se vendió
   antes de que llegara la recepción) se recibe igual: queda lo que había más lo recibido, con el costo de la nota (decidido en la
   revisión de #305, **por revisar** hasta observar F4 así). Con lo que había en 0 o menos, el promedio de antes se pierde, y si la nota
   va a $0, `PCOSTO` queda en 0. **Sin costo capturado** (quien agregó no ve los costos, o el producto no venía en la nota), el recibo y
   el kardex llevan el costo que eleventa ya tiene y `PCOSTO` no se toca.

Escribe primero lo que ya existe (la existencia y `PRODUCTOS`) y al final los recibos: un choque con una caja sale antes de tomar
folios, que no regresan aunque se deshaga la transacción. Dos transacciones que crean a la vez el renglón de existencia
(`INVENTARIO_BALANCES`, y solo ese) también se reintentan. Una marca en UTC se pasa a la hora de México.

Con el costo o el precio en cero `PORCENTAJE_GANANCIA` se deja como estaba (no se sabe qué escribe eleventa: está en la lista de
observar); el costo sí se escribe. Si una caja de eleventa mueve alguna de esas existencias en ese instante, Firebird rechaza la
escritura y se reintenta hasta cinco veces, como con las ventas.

**Se probó así** (`RecepcionEnEleventaTests`, con el Firebird de prueba): campo por campo contra lo visto el 30 (con un producto inventado
sin existencia: el costo nuevo, la ganancia recalculada, `PCOSTO_ANTERIOR`, precio y mayoreo sin tocar, solo los dos contadores); el promedio con sus decimales,
también a granel; varios productos y el mismo producto dos veces; repetirla no duplica; parte de la marca ya en eleventa; producto
borrado o inexistente en medio de otros; la existencia negativa; sin costo capturado; otro método de costo o ninguno; un fallo justo antes de confirmar y
un choque con otra caja no dejan nada; eleventa vende a media escritura (con el intermediario de red, protocolo 10) y la recepción
parte de la existencia nueva; eleventa restaurada; los costos en cero y el producto sin renglón de existencia.

**Lo que falta:** probarla contra una copia de la base real y la observación de un fin de semana (los dos, en R3), y que
`observar-eleventa` revise cada recibo nuevo contra lo que escribiría el POS (hoy enseña qué cambió, sin compararlo).

### Recibir mercancía en el POS (R2)

2026-12-02, la entrega R2 de [recibir mercancía con eleventa](propuestas/recibir-mercancia-con-eleventa.md). **El interruptor**
es, desde el PR 3 de terminar el puente (2026-12-11), el «Interruptor con eleventa» (abajo, al final de «El catálogo, mandado a
eleventa»). Antes era «Recibir mercancía en el POS» (`ConfiguracionesSucursal.RecibirEnElPos`, que ya no se lee). Con la lectura
prendida, recibir se abre solo con el interruptor prendido **y** el puente escribiendo (`Eleventa:Escribir`); para prenderlo hace
falta también la opción de la PC `Eleventa:CatalogoDesdeElPos`. Sin la identidad de la instalación, no (`RecibirConEleventa`). Si al
guardar ya se apagó, no se guarda nada y la pantalla ofrece prenderlo otra vez. Abre «Agregar inventario» (y «¿Cuántas hay?» al dar de alta), «Recibir mercancía» a ciegas con su cierre en
«Compras y notas», y «Recibir con factura» moviendo existencias. Los ajustes, las mermas, abrir un paquete y los conteos siguen
cerrados.

**Al recibir,** en la misma transacción que el kardex de aquí: un envío `Recepcion` en la bandeja (con su compra o su entrada) y, de
cada variante que entró, un renglón en `RecepcionesEnEleventa` con su producto de eleventa, lo que llegó, lo que vale y la marca de
la recepción (al segundo; si ese segundo ya lo usa otra recepción del POS con alguno de sus productos, el siguiente libre, y un índice
único lo cuida; nunca se corre más allá de ese momento). Lo
que existía solo aquí no va (su existencia ya vive solo aquí; su alta llega con el PR 5 de terminar el puente). Lo que se crea en el
mismo guardado o tiene su alta en camino sí va, y la recepción espera a que entre su alta. La tabla no viaja al central.

**La bandeja** la manda como los ajustes: sin turno, sin esperar detrás de su caja ni detenerla, a nombre de la caja y del cajero de
la configuración, y sin detener el cierre del turno propio. Recibir pide la vuelta ya, y una venta con sus productos espera a la
recepción de antes (va primero): eleventa no vende lo que todavía no recibió. Lo que le pase no cuenta como lo atorado ni como el
último error de las ventas; rechazada una y otra vez, queda por revisar. El interruptor ya no se revisa al mandarla (terminar el
puente, PR 2, G2 a): lo que está en la bandeja se manda siempre. Esperando el alta de un producto, espera, y si ya se había intentado,
antes se busca por su marca. Sin su alta en la bandeja, queda por revisar. Cada
renglón guarda su recibo. Lo que eleventa no toma (un producto borrado, un kit, otro método de costo; rechazada cinco veces) o lo que
no se puede armar queda **por revisar, sin bajar la existencia de aquí**: la mercancía ya está en el anaquel. Un aviso de
Inventario dice qué recepción, qué productos y por qué, y no se va solo. En el puente con eleventa, con «Recibir con factura:
modificar lo que llegó» y a la bitácora: **Reintentar** (con la misma marca), **«Ya la capturé en eleventa»**, **«No va a
eleventa»** (pide confirmar; si ya se intentó, la busca antes por su marca; «Ya la capturé» también) y **quitar un producto** que eleventa ya no tiene
(solo ese, nunca el último; pide confirmar; se queda solo aquí). Las confirmaciones toman el cursor y Escape las cancela. Las que
esperan en la bandeja (el interruptor apagado, el alta) salen ahí con sus salidas, y al apagarlo se dice cuántas quedan.

**La lectura** cuenta la recepción pendiente o por revisar como «lo que esta caja movió y allá no está»; la que va en camino no
ajusta sus productos. **El kardex del conteo** no cuenta los recibos del POS, por su ID o por su marca (un intento que entró sin
saberse); de una capturada a mano allá, no se sabe. **La huella** vigila el contador de los recibos con
los del POS, y al reanudar una recepción que ya no está queda por revisar con su aviso (la existencia de aquí se queda). Las «Alta
inicial» de un producto del catálogo usan el mismo contador pero su recibo no se guarda aquí: todavía no cuentan en la huella.

**Se probó así:** en la base de aquí (`Datos/RecibirConEleventaTests`), el candado, sin la sucursal, las marcas en el mismo segundo,
lo dado de alta solo aquí y lo nuevo cuya alta va a eleventa (con y sin su alta en la bandeja), el corte y el kardex. Por la API, sin eleventa (en
el CI: `RecibirEnElPosApiTests`, `FacturasApiTests`), el interruptor y su permiso, apagado, sin escribir, dos sucursales, agregar, la
compra a ciegas cerrada y la factura recibida, sin identidad, y el permiso de las salidas y lo que no se quita. En la pantalla
(`RecibirEnElPosEnPantallaTests`), las salidas solo con el teclado; el interruptor, desde el PR 3 del puente, en `InterruptorApiTests`
y en `InterruptorEnPantallaTests`. De punta a punta con el Firebird de prueba
(`RecibirConEleventaApiTests`): agregar → F4 → la lectura no lo deshace ni lo duplica; apagado y sin escribir; por revisar con su aviso
y «No va a eleventa»; reintentar; quitar un producto; la restauración y reintentar después; eleventa y el POS venden entre recibir y
mandar; un intento que entró sin saberse; «Ya la capturé»; y el costo en cero. La compra y la factura contra la copia, en R3.

### Los usuarios de eleventa y a nombre de quién va cada cosa (el piloto alfa)

**Decidido por el dueño (2026-10-25, al aprobar el piloto alfa):** traer los usuarios de eleventa, solo su número y su
nombre (nunca su clave); el PIN de 4 cifras vive en el POS; y cada operación de la caja 2 se anota en eleventa a nombre de
quien la hizo. Antes todo iba a un solo cajero por PC (`Eleventa:Cajero`), y una base importada no tenía usuarios: la caja
decía «Esta caja todavía no tiene usuarios» y nadie podía dar de alta la PC como caja.

- **Al importar** (`importar-eleventa --duenio <su usuario o su número en eleventa>`, de un archivo o
  [por la red](#leer-la-base); [instalarlo](pruebas-en-tienda.md#instalar-la-caja-2-para-el-piloto)): cada usuario de eleventa
  activo y sin borrar es un usuario del POS ligado a su número (`EleventaId`, uno por sucursal), con su nombre completo (o, si
  no tiene, su usuario de eleventa; hasta 40 letras, lo que cabe en su ficha), sin PIN y con los permisos por defecto. El usuario con
  el que se entra donde todavía se escribe (dar de alta una caja, el celular) sale de su nombre, como el de los que se dan de
  alta aquí. El dueño queda con todos los permisos, como la primera cuenta, y con el PIN que se le pide ahí, dos veces y sin
  que se vea (solo para pruebas o para automatizar, en la variable `POS_PIN`). Sin `--duenio`, en una base sin dueño, se
  explica y no se importa: nadie podría entrar. Si el usuario no está o está dado de baja, dice cuáles hay (su número, su
  usuario y su nombre).
- **Repetirla** (la importación final) no duplica a nadie (se busca por el número) y nunca toca un PIN ni unos permisos ya
  puestos. `--duenio` solo hace falta en una base sin dueño; en una con dueño solo puede ser el mismo (los permisos se cambian
  en «Usuarios y permisos» y un PIN olvidado se pone con `pin-usuario`).
- **La lectura de cada pocos minutos** trae los usuarios en la misma foto que el catálogo. Los nuevos de eleventa llegan sin
  PIN; si eleventa le cambia el nombre a uno, aquí también; si lo da de baja o lo borra (o ya no está), aquí queda dado de
  baja. Nunca se borra a nadie, y nunca se tocan el PIN ni los permisos. Lo que cambia queda en la bitácora. Decidido, por
  revisar:
  - volver a darlo de alta en eleventa no lo regresa solo: lo regresa el dueño en «Usuarios y permisos» (así un PIN de
    antes no vuelve a entrar sin que lo vea, y no se le regresa a quien el dueño dio de baja aquí). Si el dueño lo regresa
    aquí y en eleventa sigue de baja, la siguiente lectura (a los 5 minutos) lo vuelve a dar de baja: primero va en eleventa;
  - nunca se da de baja al único de su sucursal que da los PIN y los permisos (activo, con PIN y con «Usuarios y permisos»):
    se queda, con un aviso. Se decide al guardar, con el mismo candado de escritura que usa «Usuarios y permisos» (revisión
    del PR #144): si mientras se leía eleventa el dueño le quitó «Usuarios y permisos» al otro que los daba, ya no se queda
    nadie sin poder darlos;
  - uno dado de alta aquí con el mismo nombre (sin acentos ni mayúsculas) que uno de eleventa se liga a él, con su PIN y sus
    permisos, en lugar de salir dos fichas de la misma persona, pero solo si se cumple todo (revisión del PR #144): está
    activo, no es la primera cuenta, no tiene «Usuarios y permisos», no tiene número de eleventa, y el nombre es de uno solo
    aquí y de uno solo en eleventa. Si no, el de eleventa llega con su propia ficha, sin PIN. Así no se liga a la cuenta de
    alguien que se fue (con el PIN de antes) ni al dueño con un cajero que se llama como él. Dos de eleventa que se llaman
    igual salen como «Ana» y «Ana (ana2)»;
  - `ACTIVO` vacío cuenta como activo (en la tienda, uno así vendió en 2025); '0', 'f', 'F', 'n' y 'N' son dado de baja.
  Los dados de alta aquí, sin número de eleventa, siguen como están.
- **Sin PIN:** su ficha sale en la entrada (dice «sin PIN»); al tocarla, en lugar del teclado del PIN dice «Todavía no tienes
  PIN: pídele al dueño que te lo ponga en Configuración › Usuarios y permisos.», con o sin la caja principal. Escribiendo su
  usuario (el celular, dar de alta una caja) tampoco entra, y oye lo mismo que con un usuario que no existe, «Usuario o PIN
  incorrecto.» (revisión del PR #144: dar de alta una caja está abierto en la red, y escribiendo usuarios al azar se habría
  sabido quién es de la tienda); lo mismo quien está dado de baja, tenga PIN o no. Con su ficha no suma intentos. No se le nombra para
  autorizar ni para hacer el corte, y no cuenta como quien da los PIN. En «Usuarios y permisos» dice «sin PIN» y de dónde
  viene, y el botón es «Ponerle PIN».
- **`pin-usuario`:** le pone o le cambia el PIN a alguien, al instalar o si se le olvidó (también al dueño). Lo pide dos veces
  y sin que se vea, con la misma regla que «Usuarios y permisos» (4 cifras; la pantalla no rechaza los fáciles, como 1234, y
  esto tampoco). Si no lo encuentra, dice quiénes hay: su nombre, su usuario, su número de eleventa y si ya tiene PIN (nunca el
  PIN). Queda en la bitácora, sin el PIN. Va en dos lugares:
  - en la PC donde está instalado el servicio (la caja 2 del piloto), con el programa del servicio y la base de su
    configuración: `"C:\Program Files\PapeleriaPos\Servicio\PapeleriaPos.Servicio.exe" pin-usuario --usuario <su nombre, su
    usuario o su número de eleventa>` (revisión del PR #144: el paquete de la tienda no trae las herramientas). Si a la base
    le faltan migraciones de esa versión, no hace nada y pide arrancar el servicio, que la pone al día con su respaldo;
  - con las herramientas, en cualquier base: `pin-usuario --base pos.db --usuario <…>`.
- **A nombre de quién va cada cosa:** al ponerse en la bandeja, cada venta, cancelación, devolución (también la de un ticket
  de eleventa) y entrada o salida guarda el número de eleventa de quien la hizo (`EnviosAEleventa.CajeroEleventa`): lo que
  cambie después (otro nombre, otro número) no le cambia el dueño a lo que ya pasó. El puente escribe con él:
  - la venta: `VENTATICKETS.CAJERO_ID` y el usuario de su salida de inventario (`INVENTARIO_HISTORIAL.USUARIO_ID`);
  - la cancelación o devolución: `DEVOLUCIONES.CAJERO`, como texto, con su `USUARIO` (como lo anota eleventa en las suyas:
    las 104 desde 2024-10 traen el usuario del cajero, nunca su nombre completo), y el usuario de su entrada al inventario;
  - las entradas y salidas (`CORTE_MOVIMIENTOS`) no tienen usuario en eleventa: van con el cajero de su turno;
  - fuera del piloto, el turno que abre el puente (`TURNOS.ID_CAJERO` y su ticket abierto) es de quien hizo lo primero, como
    en eleventa lo abre quien entra a la caja. En el piloto el puente no abre turnos.
- **Quien no viene de eleventa** (dado de alta aquí, o lo que se puso en la bandeja antes de esto): a nombre del cajero de la
  configuración (`Eleventa:Cajero`, que sigue haciendo falta), y queda en el registro del servicio.
- **Los turnos de eleventa** (revisado en una copia nueva de la base del 2026-10-24, solo leyendo): eleventa nunca le pone a una
  venta otro cajero que el de su turno (0 de 39,816 ventas con turno); el usuario de la salida de inventario de cada venta es
  siempre el del ticket (74,735 renglones), y el de sus devoluciones, también (171). Cada turno es de un cajero: cuando cambia
  el cajero de una caja el mismo día, eleventa cierra el turno y abre otro (de 37 cambios, 32 abrieron el nuevo menos de 2
  minutos después; 27, entre 4 y 11 segundos). O sea, en eleventa otro usuario no vende en un turno abierto: entrar con otro
  usuario cambia el turno. En el piloto el turno lo abre eleventa con su usuario y la caja nueva lo adopta; y la caja nueva
  también es de un cajero por turno (otro no vende sin el corte, que en el piloto se hace en eleventa). Así, si en la caja 2
  se abre eleventa con el usuario de quien vende, todo queda como lo deja eleventa. Si no (eleventa abierto con otro usuario),
  el puente escribe de todos modos a nombre de quien vendió, como lo decidió el dueño, no toca el turno de eleventa y lo dice
  en su registro y en la caja 2, en el chip «Eleventa» (revisión del PR #144), hasta que algo quede en el turno de quien lo
  hizo (decidido, por revisar).
- **observar-eleventa** (y su foto en `probar-envio-eleventa`) ya no lee `USUARIOS.CLAVE` ni `PERMISOS`: antes leía la tabla
  completa, y un usuario nuevo o una clave cambiada habrían salido en sus notas. Tampoco, en ninguna tabla, una columna cuyo
  nombre parezca secreto (lleva CLAVE, CONTRASE, PASS, PWD, LLAVE, SECRET, TOKEN, PFX o KEY), ni su valor ni su huella
  (revisión del PR #144): en la tienda, la clave de la llave privada del certificado de facturación
  (`FACTURACION_CERTIFICADOS.CLAVE_LLAVE_PRIVADA`, hoy vacía) y la llave misma; de paso, unas claves del SAT que no son secretas.

Se probó sin Firebird (la importación, la lectura, el dueño, `pin-usuario`, la entrada sin PIN en el servicio, en la pantalla
y sin conexión) y contra el Firebird de prueba, cuya tabla de usuarios truena si alguien lee la clave o los permisos: la
importación, la lectura y la foto no los leen, y cada venta, cancelación y devolución queda a nombre de quien la hizo, el de la
configuración para quien no viene de eleventa, con el número que tenía al ponerse en la bandeja. Con la revisión del PR #144,
también: ligar por nombre solo sin duda, la lectura y «Usuarios y permisos» al mismo tiempo, quién da los PIN en otra sucursal,
lo que oye quien escribe un usuario de baja o sin PIN, `pin-usuario` del programa del servicio, la foto sin la clave de la llave
privada de facturación, el aviso del turno de otro cajero en la caja 2, y leer por la red una copia como habla el Firebird 2.0
de la tienda (el protocolo 10) sin escribirle nada.

### Lo que falta para el piloto: diseño (2026-10-12, por aprobar)

Con las decisiones del dueño del 2026-10-12 ([plan](plan.md#la-versión-unicaja-y-el-piloto-en-la-caja-2)): solo
efectivo en la caja 2, eleventa abierto en la caja 2, devoluciones de ida y vuelta, la regla de adaptación y, al aprobar
el piloto, el modo multicaja. Va después de la pantalla nueva para la prueba del 17 y 18 de octubre; lo que se puede ver
antes en la tienda está en la [guía](pruebas-en-tienda.md#fin-de-semana-del-17-y-18-de-octubre). Todo lo de abajo es
puente: vive en `PapeleriaPos.Eleventa` y en tablas del puente, y se quita al dejar eleventa.

- **Primero, los riesgos verificados** (en curso, un PR por cada uno): el cobro que no espera el último escaneo y el
  escaneo que se toma como dinero en «Pagó con»; solo efectivo mientras se escribe en eleventa; la lectura de cada 5
  minutos que deshace lo que sigue en la bandeja; y la entrega 10 (la base contra apagones).
- **Eleventa abierto en la caja 2, en el mismo turno.** Hay una sola persona en la caja 2: vende en uno o en el otro.
  - La caja nueva adopta el turno abierto de esa caja en eleventa y guarda su `TURNOS.ID`; si no hay, lo abre al
    mandar lo primero, como hoy. Nunca deja de vender por esperar a eleventa.
  - El puente no abre un segundo turno: si el turno adoptado ya no está abierto o hay dos, lo que llegue queda por
    revisar, con aviso.
  - **El corte se hace en eleventa** (decisión del dueño, 2026-10-12): mientras dure el piloto, el puente no cierra el
    turno de eleventa (hoy el corte Z de la caja nueva lo cierra y borra los tickets abiertos del turno,
    `EnvioEleventa.Devoluciones.cs`). Por ahora, al intentar el corte o al salir, la caja nueva avisa que el corte se
    hace en eleventa. Después, la caja nueva toma ese corte: al ver cerrado el turno adoptado, cierra el suyo como
    «corte hecho en eleventa», sin conteo y con lo contado allá; lo que siga en la bandeja de ese turno queda por
    revisar, porque allá ya se contó.
  - Si se cae la red, se sigue en la caja nueva (contingencia): el eleventa de la caja 2 escribe en el Firebird de la
    principal y no vende sin red. Si falla la caja nueva, se cambia a eleventa.
  - **Avance (2026-10-16), en código** (`TurnosDelPiloto`, tabla del puente `TurnosEnEleventa`):
    - **Adoptar.** El turno de la caja nueva guarda el `TURNOS.ID` (y su `INICIO_EN`) del turno que eleventa tiene
      abierto en la caja 2: lo toma lo primero que manda, o la lectura de cada pocos minutos si allá hay uno solo. Sin
      turno en eleventa no se abre ninguno: lo que se manda espera («Abre la caja en eleventa…»), como desde el #86. Lo
      del diseño, «si no hay, lo abre… como hoy», se quedó como hoy: lo abre eleventa con su fondo. Con dos abiertos
      (la base no lo deja: `UNQ_TURNO_ABIERTO_CAJA`) no adopta ninguno y avisa.
    - **A qué turno va cada cosa: por su hora.** Lo que pasó en la caja nueva va al turno de eleventa que estaba abierto
      a esa hora o, si no había ninguno, al siguiente que se abrió (el primero de la caja que terminó después, o sigue
      abierto). Si ese turno ya se cortó, lo que no alcanzó a llegar ya se contó allá: queda por revisar, con el porqué,
      y no detiene la bandeja. Lo que se cobró después del corte de eleventa (antes de que la caja nueva lo viera, por
      ejemplo con la caja 2 apagada en la noche) entra al turno siguiente: así funciona «después del corte, la siguiente
      venta va al turno siguiente». Por eso no se dejan por revisar todos los pendientes del turno al tomar el corte:
      solo los de antes de la hora del corte.
    - **Tomar el corte.** Cuando la lectura ve cerrado el turno adoptado, cierra el de la caja nueva a la hora del corte
      de eleventa, sin corte Z ni conteo aquí, y guarda lo que se contó allá (`EFECTIVO_AL_CIERRE`) y lo que faltó o
      sobró (el movimiento «Efectivo faltante/sobrante al cerrar turno»). Si en ese turno se cobró después del corte
      (eleventa cortó con la caja 2 apagada y en la mañana se vendió antes de que la lectura lo viera), se cierra a la
      hora de lo último que pasó en él, para que siga en el corte del día; la hora del corte de eleventa se guarda aparte
      (revisión del 2026-10-17). Queda en la bitácora («Corte del turno de Ana
      hecho en eleventa…»). El corte del día enseña ese turno como «En eleventa», con lo contado allá en una nota: es el
      cajón de las dos cajas, así que no entra en lo contado ni en las diferencias del día. Después, cualquier cajero
      abre su turno en la caja nueva, y adopta el siguiente de eleventa.
    - **La lectura y la bandeja usan el mismo candado:** mientras la lectura lee y aplica, la bandeja no manda; el cobro
      no la espera (el ticket sale con el folio de la caja). Con límites (revisión del 2026-10-17): Firebird por sí solo
      espera sin fin a un eleventa que se quedó callado a media llamada, así que cada llamada de la lectura, la bandeja y
      las revisiones espera lo más 2 minutos (`Eleventa:SegundosMaximos`) y después se deja de esperar y se toma como
      falla de red (se reintenta); y la lectura espera el candado lo más el doble: si no, se deja para la siguiente
      vuelta. No se cancela (revisión del 2026-10-17, segunda vuelta): con el Firebird 2.0.1 de la tienda, FirebirdClient
      no sabe cancelar una llamada y, si se le pide, truena el servicio de la caja 2 (hay una prueba que habla con el
      Firebird de prueba como 2.0 y deja callada una escritura). La llamada que se dejó de esperar sigue sola por detrás,
      pero ya no confirma: justo antes de confirmar en eleventa pregunta si todavía se la espera y, si no, se deshace
      (cuarta revisión): si no, una escritura lenta podía entrar cuando aquí ya se había decidido sin ella (por ejemplo,
      descartar una venta que se canceló). Lo que ya había confirmado cuando se dejó de esperar lo encuentra el reintento
      por su marca; la revisión del folio solo lo mueve si todavía tiene el que se revisó (si corre dos veces, la segunda
      no lo mueve otra vez); y un choque de candados (otra escritura tenía los mismos renglones, quizá la que se dejó de
      esperar) no se da por rechazado: se reintenta. Lo
      mismo las lecturas en vivo de la ventana de devoluciones (3 segundos): lo que no contestó se deja con su conexión,
      porque cerrarla también esperaba a eleventa sin fin, con el candado de la bandeja tomado (la bandeja y la lectura
      se quedaban paradas).
    - Antes de que eleventa cierre su turno sigue el aviso de #86: al intentar el corte o al salir, la caja dice que el
      corte se hace en eleventa. Si el corte de eleventa cierra el turno con la caja nueva abierta, la venta lo nota
      (pregunta cada 30 s, en cuanto la lectura lo cerró): con el ticket vacío pasa sola a abrir el siguiente, sin volver a
      pedir el PIN; con algo en el ticket lo dice en el panel del total, con «Abrir el siguiente turno», que deja el ticket en
      espera. Si alguien cobra antes de eso, dice que el turno ya está cerrado. Con el turno de otro cajero en pantalla, pide
      la lectura al llegar y sigue sola cuando se cierre.
- **Devoluciones de ida y vuelta.**
  - Ida: si el folio no es de la caja 2, se lee el ticket en vivo en eleventa (el ticket, sus artículos y sus
    devoluciones). Solo efectivo, 7 días y las reglas de la caja nueva. Si eleventa no contesta, se espera a que
    vuelva la red. El ticket leído se guarda en tablas del puente, no como venta en el núcleo.
  - Vuelta: la lectura de cada 5 minutos trae, en la misma foto que las existencias, las devoluciones y cancelaciones
    de los tickets que mandó la caja 2, y las aplica antes de las existencias. Lo que vino de eleventa no entra a la
    bandeja. Lo propio se reconoce por `DEVOLUCIONES.ID` y por la marca `TICKET_ID` + `DEVUELTO_EN`; la lectura y el
    envío usan el mismo candado. Las listas `IN` van en grupos de menos de 1500 (límite de Firebird 2.0).
  - Antes de devolver un ticket de la caja 2 que ya está en eleventa, se revisa en vivo que allá no esté devuelto; si
    eleventa no contesta, se deja pasar (decisión del 2026-10-11) y un choque queda por revisar.
  - Un choque con eleventa («ya está cancelado») queda por revisar y no detiene la bandeja; solo la falla de red se
    reintenta. Lo que quede por revisar se ve en la pantalla de la caja 2 (el bot de Telegram todavía no existe).
  - Falta ver en la copia cómo anota eleventa una devolución de otra caja o de otro turno. Mientras, la caja 2 no las
    hace (decidido el 2026-10-17, por revisar con el dueño): se hacen en eleventa y llegan con la vuelta (abajo, «Solo
    lo del turno de ahora»).
  - **Avance (2026-10-16), en código** (`DevolucionesConEleventa`, `TicketsDeEleventa`; tablas del puente
    `DevolucionesDeEleventa`, la ida, y `DevolucionesDesdeEleventa`, la vuelta):
    - **La ida.** El folio que se escribe en la ventana de devoluciones se busca también en vivo en eleventa (hasta 3
      segundos). Si es un ticket de otra caja, o uno que se cobró en el eleventa de la caja 2, se abre ahí como uno de la
      caja, con «(eleventa)» y su caja: lo vendido, lo ya devuelto allá y lo que queda. Se devuelve aquí solo si es del
      turno que eleventa tiene abierto ahora en la caja 2 (se lee en vivo con el ticket; abajo, «Solo lo del turno de
      ahora»), por artículo (el ticket completo no se cancela aquí), si se cobró en efectivo, no está cancelado y tiene 7
      días o menos, con el motivo, el permiso de devolución y quien autoriza, como en la caja nueva. Sin eleventa no se
      devuelve: dice que se espere a la red.
    - Al devolver se vuelve a leer en vivo (otra caja pudo devolver algo mientras) y se guarda todo junto: el ticket como
      se leyó y lo devuelto (en el puente, no como venta del núcleo); la salida de efectivo del turno de la caja nueva
      («Devolución del ticket #4521 de eleventa (Principal): …»; no va a eleventa como salida); la apertura del cajón; la
      entrada al kardex de lo que regresa al inventario, y el envío a la bandeja, que la escribe en eleventa como eleventa
      escribe una parcial, renglón por renglón del ticket. Mientras no llega, la lectura la sigue sumando a las
      existencias.
    - **Lo que sale es exacto, al centavo** (revisión del 2026-10-17): eleventa cobró con centavos y dio el cambio con
      centavos, así que se regresa lo que dice eleventa, como lo regresaría eleventa. De cada artículo, si se devuelve todo
      lo que le queda, sale exacto lo que le queda en eleventa; si es una parte, con la regla de la caja (2026-10-24): lo que
      le toca a lo devuelto hasta ahora con esto, en proporción a lo vendido, menos lo que de verdad ya salió (allá, con el
      redondeo de eleventa, y aquí), sin pasarse de lo que le queda. Antes cada parte se redondeaba por su lado: de tres
      plumas por $20.00, devolver dos de una en una daba $13.34 y juntas $13.33. La ventana pide autorizar justo eso.
      Así el ticket de eleventa queda en cero al devolverlo todo (nunca abajo) y lo que sale del cajón es lo que eleventa
      anota como devuelto. Al peso (como cobraba la caja nueva hasta el 2026-12-05), un ticket de $9.50 devuelto completo
      salía en $10 y dejaba el de eleventa en −$0.50. Al escribirla, si eleventa cambió desde que
      se devolvió aquí y ya no le queda tanto a ese renglón, queda por revisar.
    - **Solo lo del turno de ahora** (revisión del 2026-10-17; decidido, por revisar con el dueño). El puente solo sabe
      escribir la devolución de un ticket del turno que eleventa tiene abierto en la caja 2: así la hace eleventa en la
      copia y en vivo, y la de otra caja o de otro turno todavía no se ha visto. Por eso, mientras dure el piloto, la caja
      2 solo devuelve o cancela lo que el puente sabe escribir: sus ventas y los tickets cobrados en el eleventa de la
      caja 2 cuyo ticket es del turno que eleventa tiene abierto ahora en la caja 2. Se ve en vivo, con el ticket (cuarta
      revisión: antes, para sus ventas, se veía su turno aquí, que se cierra hasta que la lectura toma el corte de
      eleventa: se aceptaba lo que ya era de otro turno y se rechazaba lo que se cobró después del corte); sin eleventa,
      para sus ventas, mientras su turno aquí siga abierto. De cualquier otro la ventana de devoluciones enseña el ticket,
      sin ofrecer devolverlo ni cancelarlo (el servicio también lo rechaza), y dice por qué: de una venta de la caja 2,
      «Este ticket es de otro turno: devuélvelo en eleventa (está abierto en esta caja). La devolución llega aquí sola con
      la lectura.»; de un ticket cobrado en eleventa, «Este ticket es de otro turno de eleventa…» o «Este ticket es de otra
      caja de eleventa (Principal)…», sin decir que llega aquí (no es una venta de aquí). Se devuelve en eleventa y, si es
      un ticket de la caja 2, entra a su venta con la vuelta como cualquier otra devolución de eleventa: sin efectivo de
      la caja nueva y sin nada que ligar. Antes la caja 2 los devolvía, quedaban por revisar para anotarlos a mano en
      eleventa, y había que adivinar cuál devolución de eleventa era esa anotación.

      Queda un caso raro: si al devolverla eleventa no contesta (o la bandeja está mandando) y eleventa ya cortó su turno
      sin que la lectura lo viera, o si eleventa corta justo entre que se acepta y se manda, al mandarla ya es de otro
      turno y queda por revisar, para anotarla a mano (abajo). Cuando se vea en la tienda cómo anota eleventa una
      devolución de otro turno o de otra caja
      ([guía](pruebas-en-tienda.md#fin-de-semana-del-17-y-18-de-octubre)), el puente puede aprender a escribirla y la caja 2
      a recibir esas devoluciones también.
    - **La vuelta.** La lectura de cada 5 minutos lee, en la misma foto que las existencias, las devoluciones y
      cancelaciones en eleventa de los tickets que mandó la caja 2 en los últimos 31 días (listas `IN` en grupos de
      1000). Antes de las existencias, cada una entra a su venta de aquí como una devolución del núcleo **sin efectivo**:
      el dinero salió de la caja de eleventa, así que el corte de la caja nueva no la cuenta. Va al turno de la venta, a
      nombre de su cajero, con la hora de eleventa y el motivo «Hecha en eleventa (Caja 2, cajera2, 16/10 12:30): no
      salió de esta caja». La cancelación devuelve lo que queda; la parcial, cada artículo en las líneas de su producto (o,
      si fue común, de su nombre), con lo que le toca por la regla de la caja: lo acumulado menos lo ya devuelto, así varias
      parciales de una línea suman su importe (2026-10-24; antes cada una se redondeaba por su lado y tres de tres podían
      sumar un centavo de más). Si el ticket ya tenía devoluciones, eleventa cancela lo que quedó: aquí es la
      devolución de lo que quedaba y la venta sigue cobrada, como cuando se devuelve todo en la caja (aquí no se cancela un
      ticket con devoluciones; cancelarla restaría dos veces lo ya devuelto en el corte del día y en los reportes; revisión
      del PR #131, 2026-10-22). En la bitácora queda como la cancelación que fue. Lo que regresa entra al kardex al costo
      con que salió, así que las existencias ya
      cuadran con eleventa y no salen como ajuste; los reportes de ventas la descuentan, y queda en la bitácora.
    - La vuelta nunca entra a la bandeja. Lo ya pasado se reconoce por `DEVOLUCIONES.ID` (con su `DEVUELTO_EN`) y lo que
      escribió la caja 2 por la marca `TICKET_ID` + `DEVUELTO_EN`. Si aquí ya no queda tanto (¿se devolvió en las dos
      cajas?), queda por revisar.
    - **La anotación a mano se elige, no se adivina** (revisión del 2026-10-17; decidido, por revisar con el dueño). Con
      «Solo lo del turno de ahora», que una devolución de aquí no pase sola a eleventa es raro: su turno de eleventa se
      cortó antes de mandarla (la lectura todavía no lo veía), se perdió al restaurar un respaldo, o alguien la dejó por
      revisar a mano. Queda por revisar, «anótala a mano», y su anotación en eleventa llega con la vuelta sin la marca de la
      caja 2, con la hora de eleventa: parecería otra devolución. Antes la vuelta adivinaba si era la misma (por sus
      artículos) o preguntaba «¿Es la misma?»; con dos devoluciones del mismo ticket, o una anotada en dos partes, se
      perdía o se repetía algo. Ahora:
      - cada envío que queda por revisar guarda por qué y desde cuándo: «se anota a mano» (de otro turno, de un turno ya
        cortado, perdido al restaurar, dejado por revisar a mano), «eleventa ya lo tenía» (el ticket ya está cancelado, ya
        no le queda eso por devolver; son dos reembolsos y los dos quedan a la vista) u otra cosa. Lo que ya estaba por
        revisar antes de este cambio lo saca de su texto, y desde cuándo, de su último intento. Y lo de eleventa que
        esperaba la pregunta «¿Es la misma?» de una de aquí ya marcada «Ya lo anoté en eleventa» (por ejemplo, anotada en
        dos partes) queda ligado con ella al actualizar: no se vuelve a pasar a la venta (cuarta revisión);
      - mientras una devolución de aquí espera su anotación a mano, la vuelta no pasa a la venta las devoluciones de
        eleventa de ese ticket hechas después (con 10 minutos de holgura por la hora de cada PC) que pueden ser su
        anotación: con algún artículo en común (por su producto de aquí, así dos productos de eleventa con el mismo código
        que aquí son uno cuentan como el mismo), o la cancelación del ticket. Esas esperan; lo que no tiene nada en común
        se pasa como siempre. Y la existencia sigue a eleventa mientras tanto: de lo que devolvió la de aquí (que todavía
        no llega allá y se suma) se descuenta lo que ya devolvió eso que espera, porque si es su anotación se contaría dos
        veces (cuarta revisión: antes se dejaba de ajustar esa existencia, y si se tardaba en decidir se quedaba atrás de
        eleventa). Esos tickets se siguen leyendo aunque sean de hace más de 31 días;
      - al marcarla «Ya lo anoté en eleventa», la pantalla de la caja 2 lee en vivo las devoluciones de eleventa de ese
        ticket de después de la de aquí (que no escribió la caja 2 ni se han pasado o ligado) y quien la anotó elige cuál
        es su anotación, o cuáles, si la anotó en partes. Tienen que devolver juntas lo mismo, artículo por artículo (o las
        dos ser la cancelación del ticket). La de aquí que devolvió todo lo que le quedaba a la venta también puede ser la
        cancelación del ticket, sola: así la escribe el puente y así la anota la tienda (revisión del PR #139). Si no, no se
        puede marcar todavía: lo que sobre o falte no se esconde en la liga. Sin eleventa no se puede marcar. Se ligan por `DEVOLUCIONES.ID`, no se pasan a la venta, y la de aquí queda
        anotada a mano (con lo elegido en la bitácora). Lo que esperaba y no se eligió se pasa en ese momento a la venta,
        leído en vivo, como cualquier otra de eleventa (si eleventa no contesta, en la siguiente lectura);
      - si lo anotado allá no cuadra con nada que se pueda elegir (dos de aquí anotadas en una sola allá, más o menos
        artículos, una cancelación anotada como devolución…), quien tiene «Configuración de la tienda» la marca «Resolverlo a
        mano» (queda en la bitácora, con su nota): la de aquí queda anotada a mano sin ligarse con nada, y lo que eleventa
        devolvió de ese ticket deja de esperar y se pasa en ese momento a la venta como cualquier otra devolución de allá
        (o queda por revisar si aquí ya no alcanza). Desde ahí la existencia sigue a eleventa;
      - si todavía se iba a mandar sola, primero se deja por revisar: desde ahí la lectura espera su anotación;
      - lo que sí llegó solo aunque aquí no se supo (se cortó al contestar, o se dejó por revisar mientras la bandeja lo
        mandaba) no se anota a mano: quedaría dos veces (cuarta revisión). «Dejar por revisar» toma el candado de la
        bandeja y, si ya se intentó mandar, lo busca antes en eleventa por su marca: si está, queda como enviado (sin
        eleventa no se sabe, y no se deja). Y una devolución de aquí que aparece en eleventa con su marca (en la lectura,
        o al ir a elegir su anotación) queda como enviada.

      Ligada, la de aquí no impide devolver aquí lo que queda: su dinero salió de esta caja.
    - **Antes de devolver aquí** un ticket de la caja 2 que ya está en eleventa, se leen en vivo sus devoluciones allá
      (con el candado de la bandeja, hasta 3 segundos) y entran primero. Si eleventa ya le devolvió algo, lo que queda se
      devuelve en eleventa: el reembolso de aquí se calcula con lo que salió de esta caja, y lo de eleventa no salió de
      ella. Si eleventa no contesta, se deja pasar; si al mandarla choca, queda por revisar.
    - **Por revisar, en la pantalla de la caja 2:** arriba, junto al estado de la caja, sale «Eleventa · 2 por revisar»
      cuando hay algo. Ahí está lo que la bandeja dejó por revisar, con el porqué, y las devoluciones de eleventa que no
      se pudieron pasar. Quien tiene «Configuración de la tienda» marca «Ya lo anoté en eleventa» (de una devolución de
      aquí, eligiendo cuál es su anotación allá) o «Ya lo revisé» (queda en la bitácora). También dice lo que espera para
      irse a eleventa y por qué, los folios repetidos y los avisos de la lectura.
- **Folios repetidos.** Justo después de guardar, el puente revisa si el folio ya lo tiene otro ticket; si todavía no
  se entregó, toma el siguiente y corrige solo su propio ticket y su kardex. Si ya salió impreso, no se cambia: sus
  reimpresiones salen con el folio de la caja 2, como cuando eleventa no contesta, y como el ticket ya no lleva QR
  (dueño, 2026-10-16: «primero igualar a eleventa»), al escribir ese folio para devolver la caja enseña los dos tickets
  (el de la caja 2 y el de la otra caja) para elegir por la hora y el total. La revisión tardía va en su propio paso,
  aunque la bandeja esté atorada.
  - **Avance (2026-10-16), en código** (`FoliosRepetidos`, tabla del puente `FoliosRepetidosEnEleventa`): la revisión al
    guardar toma el siguiente folio y cambia «Venta #folio» en su kardex (hasta tres veces; si sigue chocando, queda
    marcado). La venta que se mandó en la vuelta también: su folio de eleventa no se imprimió. La revisión tardía, en
    cada vuelta de la bandeja antes de mandar, vuelve a ver las ventas de la última hora; si otra caja tiene el mismo
    folio, marca la venta (`FolioRepetido`) y anota el otro ticket con su caja, su hora y su total. Al escribir el folio
    en la ventana de devoluciones (`GET /api/eleventa/folio/{folio}`), si son dos, se elige con «Es este»: el de la caja
    2 se abre ahí, y el de otra caja también, leído en vivo (la ida, arriba). Si eleventa no contesta, el de otra caja se
    devuelve en eleventa.
- **Los respaldos de eleventa.** Según sus páginas (consultadas el 2026-10-12): el [respaldo
  automático](https://eleventa.com/aprender/respaldo-automatico) se configura en Configuración ➜ Mantenimiento y puede
  respaldar al salir; en multicaja queda en `AbarrotesMultiCaja\respaldos` de la PC servidor;
  [restaurar](https://eleventa.com/aprender/restaurar-eleventa) regresa a la fecha del respaldo y pierde lo de después;
  la principal debe tener eleventa abierto para que las otras se conecten
  ([multicaja](https://eleventa.com/aprender/conexion-multicaja)). Su [historial de
  cambios](https://descargas.eleventa.com/HistorialCambios-Produccion.html) dice que, si el respaldo automático detecta
  la base dañada, «intenta restaurar de tu respaldo más reciente de forma automática», y que hubo avisos falsos de base
  dañada con el punto de venta o cajas secundarias abiertas. Si eso pasa con la caja 2 escribiendo, se pierde lo del día
  en eleventa. Por eso:
  - el puente detecta una restauración (tickets o turnos que mandó y ya no están, o números que regresan) y entonces
    deja de escribir y avisa; se reanuda a mano;
  - el puente hace su propio respaldo diario de eleventa con `gbak` (sirve en Firebird 2.0), antes de la primera
    escritura del día;
  - en la tienda se mira, sin cambiar nada: la versión de eleventa, su respaldo automático, la carpeta de respaldos y
    si existe `gbak.exe` ([guía](pruebas-en-tienda.md#fin-de-semana-del-17-y-18-de-octubre)).

  Sin verificar: si eleventa respalda con `gbak` o copiando el archivo, si saca a las otras cajas mientras respalda, y
  si la versión de la tienda sigue restaurando sola.
  - **Avance (2026-10-17), en código** (`RestauracionDeEleventa`, `RespaldoDeEleventa`; tabla del puente
    `DetencionesDelPuente`):
    - **Ver la restauración, solo con lo que escribió el puente.** Antes de cada escritura, en la misma transacción, y en
      la lectura de cada 5 minutos, en la misma foto, se revisa en eleventa:
      - que sigan ahí los últimos tickets que mandó la caja 2, con su folio y su marca (`CREADO_EN`): si ya no están, o
        ese número ya es de otro ticket (eleventa volvió a cobrar con los números del respaldo), se perdieron;
      - que siga el turno que adoptó, con su inicio;
      - y que los contadores de eleventa (tickets, turnos, devoluciones, entradas y salidas) no estén abajo de lo que ya
        le dieron a la caja 2.

      Lo que eleventa hace siempre no toca nada de eso: cancelar o devolver (también todo lo de un renglón, que lo
      borra), cobrar en otra caja y cortar el turno (que borra su ticket abierto) no dan falsas alarmas.
    - **Si eleventa se restauró, el puente se detiene:** lo que iba a escribir no se escribe y se queda en la bandeja,
      no escribe nada más, la lectura no aplica nada (las existencias, los precios, los turnos y la vuelta de eleventa
      ya no cuadran con lo que mandó la caja 2) y no se revisan folios. La caja sigue vendiendo: los tickets salen con
      el folio de la caja. En la pantalla de la caja 2 sale «Eleventa · detenido», con lo que se vio («ya no está el
      ticket #4522 que mandó el 16/10 10:05…»).
    - **Se reanuda a mano:** quien tiene «Configuración de la tienda» revisa eleventa y toca «Ya revisé eleventa:
      reanudar» (`POST /api/eleventa/reanudar`); queda en la bitácora, con lo que se vio y su nota. Al reanudar, con
      eleventa contestando (si no, no se puede: no se sabría qué se perdió):
      - lo que la caja 2 mandó en los últimos 31 días y ya no está allá como lo dejó (la venta por su ticket, su folio
        y su marca; la devolución y la entrada o salida por su renglón y su marca) queda por revisar, «Eleventa ya no lo
        tiene: se perdió al restaurar un respaldo… Anótalo a mano en eleventa». La venta conserva el folio que salió
        impreso, para devolverla; su número de ticket en eleventa se olvida, porque ya puede ser de otro;
      - si el turno adoptado ya no está, se suelta y la caja nueva toma el que eleventa tenga abierto;
      - el puente vuelve a escribir (primero lo que esperaba en la bandeja) y a leer.

      Decidido aquí, porque el diseño no lo decía: lo perdido no se vuelve a mandar solo, queda por revisar. Volver a
      mandarlo le daría folios nuevos que no son los impresos, a turnos que quizá allá ya no están; lo que queda por
      revisar sigue contando en las existencias de la caja nueva y se ve en la pantalla de la caja 2 hasta anotarlo a
      mano (queda la pregunta para el dueño, abajo).
    - **El respaldo propio del día, con gbak.** Antes de lo primero que escribe cada día, y en cuanto la lectura ve que
      eleventa contesta (así el primer cobro del día no espera a gbak), el puente corre el `gbak.exe` de la caja 2 con
      la base de la principal por la red (`gbak -b -g servidor:ruta archivo`; con Firebird 2.0, gbak escribe el
      respaldo en la PC que lo corre). El usuario y la clave van en el entorno (`ISC_USER`, `ISC_PASSWORD`), no en la
      línea de comandos. Queda `eleventa-AAAA-MM-DD-<base>.fbk` (`…-PDVDATA.fbk`, el de la copia del ensayo
      `…-PDVDATA-ENSAYO.fbk`: uno por día y por base, segunda revisión del PR #145) en
      `ProgramData\PapeleriaPos\respaldos-eleventa` (junto a la
      base de la caja 2, fuera de OneDrive), primero como `.tmp` y renombrado solo si gbak terminó bien; se guardan 5
      días. No acepta una carpeta en OneDrive. Se espera a gbak hasta 10 minutos. Junto a cada uno, su `.origen` dice de
      qué base es (la PC y la ruta, sin la clave; 2026-10-25): el ensayo del piloto alfa escribe en una copia y después
      se vuelve a la real, a veces el mismo día, y el respaldo de la copia no cuenta como el de la real
      ([el ensayo](pruebas-en-tienda.md#el-ensayo-contra-una-copia)). Uno sin su `.origen`, o con uno que no se deja leer,
      no cuenta para ninguna base: se vuelve a respaldar (revisión del PR #145). La base se compara sin los espacios ni los
      puntos del final del nombre (Windows los quita) y sin importar mayúsculas, y uno que salió bien pero no cuenta espera 5
      minutos, como uno que falló, y la caja dice por qué. En el registro del servicio queda cuándo empezó,
      cuánto tardó y cuánto mide cada uno, o por qué no se pudo.
    - **Sin el respaldo del día no se escribe en eleventa:** lo que va allá espera en la bandeja (la caja sigue
      vendiendo y el primer ticket del día sale con el folio de la caja mientras gbak termina) y la pantalla de la caja 2
      dice qué pasa («No se manda nada a eleventa hasta respaldarla…»; lo de gbak, solo a quien tiene «Configuración de la tienda» y en el registro); se vuelve a intentar cada 5 minutos. Con
      `RespaldoObligatorio` en falso se escribe aunque no se haya podido, con aviso. Sin la ruta de gbak y con el
      respaldo obligatorio (así viene), no se escribe nada: escribir en el eleventa real pide un respaldo.
    - **Si cambió la ruta de la base con algo pendiente, también se detiene** (auditoría, 2026-11-04): lo pendiente se hizo para
      la otra base (las ventas de prueba del ensayo). Reanudar es decir que sí van a esta. Otra IP u otro puerto no detiene nada: es la
      misma base.

    ```json
    "Eleventa": { …, "Gbak": "C:\\…\\bin\\gbak.exe", "CarpetaRespaldos": "C:\\ProgramData\\PapeleriaPos\\respaldos-eleventa", "DiasDeRespaldos": 5, "RespaldoObligatorio": true }
    ```

    Probado con un gbak de mentiras (nunca contra nada real) y contra el Firebird de prueba, haciendo a mano lo que deja
    una restauración (borrar los últimos tickets, regresar el contador y volver a cobrar con esos números). Falta ver en
    la tienda dónde está `gbak.exe` en la caja 2 y probar el respaldo contra la copia en el paso 5.

    Para el dueño: al reanudar después de una restauración, ¿lo que se perdió en eleventa se anota a mano allá (como
    quedó), o la caja 2 lo vuelve a mandar sola, con folios nuevos?
- **El modo multicaja con el puente (en código desde el 2026-11-09; el dueño lo adelantó para seguir en el piloto el
  proceso de cuando termine):** un solo servicio en la caja principal, como quedará al final; la base de la caja 2 se muda
  ahí (desde el 2026-11-11, con el instalador) y la caja 2 se conecta a él como «Otra caja»
  ([cómo, en la tienda](pruebas-en-tienda.md#el-piloto-con-el-servicio-en-la-caja-principal)).
  El puente se muda con él y escribe en el Firebird de la misma PC, una venta a la vez (el folio sigue siendo el último más
  uno, sin repetirse entre las cajas del POS), con el `CAJAS.ID` de cada caja. Eleventa sigue abierto en las dos cajas.
  - **De qué caja de eleventa es cada caja del POS:** `Eleventa:Cajas` en `servicio.json`, por la serie de la caja del POS
    (`"Cajas": { "B": { "Caja": 3 } }`; `Cajero` adentro es opcional). El ejemplo es el de la matriz: la caja 2 del POS es la serie B
    y escribe como la caja 3 de eleventa; la de la caja principal lleva el número que diga el dueño, en `Caja` o en `Cajas` con la
    clave `Principal` (no lleva letra desde 2026-11-22; una configuración de antes con su letra, `"A"`, se cambia a `"Principal"`). La que no está ahí usa `Caja`, como antes; sin `Cajas`, todas (el piloto con el servicio en la caja 2 sigue igual). Una
    que está sin su número no toma la de otra: lo que cobre espera en la bandeja y su franja lo dice. La pantalla del puente avisa si
    dos tienen el mismo número.
  - **En una mudanza, `Cajas` lo escribe el instalador** (2026-11-11; [instalar](instalacion.md#la-base-de-la-tienda)): cada caja de la
    base mudada que ya tuvo turnos queda con el número con que escribía en la PC de antes, y `Caja` es solo lo que se conteste en la PC
    nueva (vacío: sin caja de omisión, así una caja sin número espera en la bandeja y nunca escribe como otra). El puente llega como
    estaba: si allá escribía, sigue escribiendo; si solo leía, solo lee; y si estaba apagado, llega apagado (con eleventa en «No» no
    se escribe nada de esto). Fuera de una mudanza, `Cajas` se sigue escribiendo a mano.
  - **Cada cosa va como la caja que la hizo:** la venta, la de quien la cobró; la devolución o la cancelación, la de quien
    devolvió (el efectivo sale de su cajón); la entrada o salida y el turno, la suya. «El turno de ahora» para devolver es el
    que eleventa tiene abierto para la caja de quien devuelve: el ticket de la otra caja se sigue devolviendo en eleventa
    (o en la caja del POS que lo cobró), como el de otro turno.
  - **Los turnos:** el turno de cada caja del POS adopta el que eleventa tiene abierto para SU caja de allá y toma su corte;
    el corte de una no cierra el turno de la otra. Dos abiertos allá para una caja avisan y no detienen a la otra.
  - **La bandeja, una fila por caja del POS:** si lo de una no entra (eleventa no tiene abierto su turno, le falta su número),
    lo suyo espera y lo de las demás pasa; al cobrar, solo va primero lo pendiente de esa misma caja. La devolución de una
    venta que no ha entrado espera, sea de la caja que sea. Sin red no entra lo de nadie y no se insiste con cada caja.
  - **El celular** es una caja que nunca abre turno: no escribe nada y no se le avisa nada.
  - **Lo que sigue igual para todas** (son del servicio, no de cada caja): solo efectivo, el corte en eleventa, cancelar solo lo
    del día y los reportes del piloto. El aviso de «quedó en el turno de otro cajero» ya es de cada caja, con su nombre.
  - **Falta:** medir que la principal aguante eleventa, Firebird y el servicio juntos; ver qué hace el respaldo que eleventa hace
    al cerrarse con el puente escribiendo en la misma PC; que el instalador pregunte la caja de eleventa de cada caja fuera de una
    mudanza (en la mudanza ya la escribe él; si no, `Cajas` se escribe a mano en `servicio.json` y el instalador la conserva); y que
    el puente cierre el turno de la principal cuando ya no vea eleventa (la propuesta original; hoy el turno de la principal lo
    cierra el corte de su eleventa, como el de la caja 2).
- **Para la importación final:** las ventas que mandó el puente ya están en la base nueva; la importación de eleventa
  no las trae (por `VENTATICKETS.ID` y su marca), para no contarlas dos veces. Ya está en código (2026-10-17,
  [abajo](#la-importación-final)).

### El catálogo, mandado a eleventa (el catálogo único, paso A3)

Con la caja escribiéndole a eleventa (`Eleventa:Escribir`) y la opción de la PC `Eleventa:CatalogoDesdeElPos` (apagada de fábrica), el
puente pone en eleventa lo que se guarda aquí, por la misma bandeja que las ventas, según el «Interruptor con eleventa» de la sucursal
de esta instalación (abajo; terminar el puente, [sección 6](propuestas/puente-terminacion.md), PR 3). **Lo nuevo se da de alta con
el interruptor en cualquier estado; los cambios de lo que eleventa ya tiene entran a la bandeja solo con el interruptor prendido. Lo
que ya estaba en ella se manda igual** (sección 5, G2 a). Cómo lo hace eleventa está en «Cómo da de alta, edita y elimina eleventa un
producto». **Sin la opción de la PC, o mientras falte algo para poder prenderlo** (`CatalogoParaEleventa.FaltaParaEncender`), no entra
nada del catálogo a la bandeja (ni las altas), el interruptor no se prende y lo que ya estaba en ella espera. Hasta el PR 3 eran
«Quién manda en el catálogo» (`ConfiguracionesSucursal.ElPosMandaEnElCatalogo`, paso A1; [catálogo
único](propuestas/central-catalogo-unico.md), decisión 3), que prendía el dueño después de ver un ensayo en seco, y «Recibir mercancía
en el POS».

**Qué entra a la bandeja** (`BandejaDelCatalogo`, **al guardar, en la misma transacción**: terminar el puente, sección 5, G3):

- cada variante de **mercancía** cuyo producto, ella, sus presentaciones, sus códigos o sus precios generales cambian en un guardado (o
  se quitan), o a la que se le captura un costo a mano, **si eleventa ya la tiene, solo con el interruptor prendido** (o si quien guarda
  lo revisó prendido: `PosDbContext.ConElInterruptor`): un envío `Producto` por variante, uno pendiente a la vez.
  Lo hace `PosDbContext` al guardar, junto con la versión del catálogo: vale para F3, agrupar, el menudeo al recibir, los códigos de una
  factura, el mayoreo y la depuración, sin que cada uno se acuerde. Antes una vuelta lo descubría por la versión cada 30 s, y un reinicio
  en ese rato lo dejaba solo en el POS;
- **de lo que eleventa todavía no tiene**, con el interruptor en cualquier estado, solo entra el alta de una variante que se crea en ese
  guardado, o la de una cuya alta ya va en camino (pendiente o por revisar: un cambio la vuelve a intentar). Lo que ya existía solo aquí no se da de alta ni al editarlo ni al
  recibirlo, y su recepción se queda solo aquí: su alta, con su existencia inicial, llega con el PR 5 de terminar el puente (secciones
  3.2 y 3.4). Si no, el alta entraría allá en cero y la lectura siguiente borraría la existencia que solo estaba aquí. Una recepción
  espera el alta solo de lo que la tiene pendiente, así que ninguna queda por revisar por falta de alta;
- lo que guardan **la lectura de eleventa y la importación** no entra (`PosDbContext.SinEncolarElCatalogo`): viene de eleventa;
- **los departamentos ya no entran**: allá solo se crean dentro de un alta, y desde aquí nunca se renombran ni se borran (respuesta 2
  del dueño, «Solo en altas»).

**Prenderlo no manda nada por sí solo**: ni lo de antes ni «todo la primera vez». Solo lo que se guarde con el interruptor prendido.
Queda una marca (`Secuencias`, `catalogo-encendido`), que se pone la primera vez que se prende y ya no se quita: desde ella cuenta el
costo capturado a mano. Los servicios y los cobros de terceros no van.

**Qué se manda: lo que dice el POS al mandarlo, no al entrar.** Por eso no se repite: mandarlo dos veces deja lo mismo.

| Aquí | En eleventa |
|---|---|
| Sin su `PRODUCTOS.ID` (lo dado de alta aquí), o con uno que allá se eliminó | **Alta** (`EnvioEleventa.PonerProductoAsync`) como la vista el 30, con el último costo de aquí (`PCOSTO` y el recibo): la fila de `PRODUCTOS` (`CHECADO_EN` vacío; `UMEDIDA`, la del producto más reciente de allá; `PORCENTAJE_GANANCIA`, el que calcula eleventa en F4) y el recibo «Alta inicial de producto» en cero, a nombre de la caja y el cajero de la configuración. La existencia sigue siendo de eleventa: no se escribe ninguna. Su `PRODUCTOS.ID` se guarda como su mapeo y **desde ahí sus ventas y sus conteos ya no van como artículo común**. **En su primer intento se fijan su nombre, su código y su hora** (`Variante.NombreEnEleventa`, `CodigoDelAlta` y `HoraDelAltaUtc`, antes de abrir la transacción de Firebird; terminar el puente, sección 3.1, G4): los reintentos van con esos, aunque después se le agregue un código de fábrica, y la hora es la de su recibo «Alta inicial». Si eleventa ya tiene ese código con el mismo nombre, es el que dejó un intento que se cortó: se toma. Con otro nombre, un código de más de 20 o sin código, queda por revisar |
| Con su `PRODUCTOS.ID` | **Solo lo que cambió**: precio (`PVENTA` y `PFINAL`) y mayoreo (`MAYOREO` y `PMAYOREOFINAL`), con lo de antes en `*_ANTERIOR`, como al modificarlo en eleventa. El nombre no: eleventa conserva el suyo (terminar el puente, 2026-12-11), también en el reintento de un alta que se cortó. El departamento tampoco: allá se queda con el suyo (sección 5, «Solo en altas»). **El costo, solo si se capturó a mano aquí después de lo último que se le mandó y de encender** (sin la marca de encender, ninguno del historial; con `PCOSTO_ANTERIOR`, como el cambio de costo a mano visto el 30); si no, el de eleventa no se toca: lo deja su recepción de mercancía (F4, con «Costo Promedio», sin tocar `PCOSTO_ANTERIOR`). Sin mayoreo decidido aquí, tampoco se toca |
| Con su `PRODUCTOS.ID`, pero allá con un código que aquí ya no tiene | **Nada**: queda por revisar (el código es la llave allá y sus ventas lo guardan como texto) |
| Ya no se vende (el producto o la variante desactivados) | **Baja** como la de eleventa (código con cola, `ELIMINADO_EN`). Con existencia distinta de 0 allá no se elimina (eleventa tampoco): queda por revisar para ajustarla a 0; nada se ajusta solo. Si está en la venta en pantalla de una caja, espera y se reintenta. Si eleventa no lo tenía, no se manda |
| Juntada con otra en la depuración | Nada: juntar mueve existencias, y eso sigue siendo de eleventa |
| Por kilo | Nada, por revisar: el kilo (`MEDIDA_ID` 4) está desactivado en eleventa y no se ha visto un alta con él. Su baja sí va |
| Un alta a granel por litro o por pieza a granel | Nada, por revisar: solo se observó el alta a granel por metro (el 28). Los cambios a uno que eleventa ya tiene sí van |
| Se reactiva después de la baja | Alta otra vez (otro `PRODUCTOS.ID`); el mapeo viejo se quita |

- **El nombre:** solo en un alta. El que la variante ya tuvo allá si lo tiene guardado (uno que se eliminó allá y se vuelve a dar de alta); si no,
  el del producto más el de la variante si tiene. Al entrar se guarda como su nombre en eleventa. **Los códigos:** los de la pieza; el alta lleva
  el primero de fábrica.
- **El mayoreo (F11):** el precio de la escala que la lectura emparejó con el F11 de eleventa («Mayoreo por revisar»); sin ella, no se
  sabe y no se toca. «Sin mayoreo» (cero o el mismo menudeo) vale igual en los dos lados.
- **El departamento, solo en un alta** (terminar el puente, sección 5, «Solo en altas»): el emparejado si sigue activo allá (con dos de
  allá para uno de aquí, el de número más bajo), el «- Sin Departamento -» de eleventa para el «Sin departamento» de aquí (no se crea
  otro), o el activo que se llama igual (sin mayúsculas, acentos ni espacios de más); si no hay, **se crea como lo crea eleventa** (visto
  el 27 y el 30: «Cómo da de alta, edita y elimina eleventa un producto»), en la misma transacción que el producto, y queda emparejado.
  Sus demás productos no vuelven a la bandeja. Un departamento borrado allá no cuenta. **Un nombre de más de 20 letras no se crea ni se
  corta** (eleventa lo cortaría, y los nombres los decide el dueño): el alta queda en el «sin departamento» de eleventa y sale un aviso
  por departamento, que solo se quita cuando un alta lo pone allá con un nombre que cabe. El emparejado es un dato (el mapeo
  `Departamento`), no una regla: se puede cargar.
- **Los especiales de eleventa** («- Sin Departamento -» y «Productos Comunes») no se renombran ni se borran desde aquí: ningún
  departamento se renombra ni se borra. De ellos dependen las bajas, las altas sin departamento y las ventas con artículo común.
- **Con dos departamentos de allá emparejados con uno de aquí**, el puente y la lectura usan el mismo: el activo de número más bajo (si el
  más bajo se borró allá, el siguiente). Un `ACTIVO` vacío es activo, para los dos (eleventa lo pone en «1» por omisión). Como lo lee el
  mismo lector, también en la importación (`importar-eleventa`): un departamento con `ACTIVO` vacío entra activo.
- **Un departamento que se renombra o se desactiva aquí** no cambia allá, y sus productos de allá se quedan en él. Un envío de
  departamento de antes de terminar el puente (un renombre o un borrado que esperaba en la bandeja) ya no se manda: se descarta con su
  porqué. La lectura con el interruptor prendido no empareja por nombre uno desactivado aquí.
- **En el POS, con el interruptor prendido:** F3 no da de baja un producto o una variante con existencia distinta de 0: pide ajustarla a 0
  primero (en eleventa o con un conteo). La depuración (dar de baja, juntar, cambiar la unidad) sigue con el candado del inventario.
- **El orden y el tope:** en cada vuelta van primero las altas, luego lo demás de la bandeja (ventas, devoluciones…) y al final los
  cambios a productos que eleventa ya tiene; del catálogo, a lo más 50 por vuelta (un guardado grande, como un Excel, pone muchos a la
  vez y no deben atrasar las ventas). Lo que eleventa rechaza cinco veces queda por revisar: cuentan
  solo sus rechazos, no las fallas de red, el tiempo, un choque de candados, la configuración (la clave de Firebird, la base que se
  movió), la base en mantenimiento (apagada con gfix) ni la espera de un turno (`EnvioVentasEleventa.EsRechazoDelCatalogo`). Se cuentan en su renglón de la bandeja
  (`EnviosAEleventa.Rechazos`): un reinicio del servicio no los pierde. Lo del catálogo no es lo que detiene la bandeja (no sale
  como atorado) ni hace que el cobro deje de esperar a eleventa: sin red, solo lo del catálogo espera un minuto. Si a esta PC le
  quitaron `Eleventa:CatalogoDesdeElPos` (o vuelve a faltar algo para encender), lo del catálogo espera con su propio texto y sale un
  aviso. Apagar el interruptor no lo detiene. Una venta con un producto
  cuya alta todavía no llega espera a la vuelta: así no va como artículo común. El corte Z del turno propio no espera al catálogo.
- **Lo que no se hace todavía:** está en la propuesta del catálogo único, «Pendientes del paso A3».

**La lectura con el interruptor prendido o terminando de mandar** (paso A4, `SincronizacionEleventa.AplicarAsync`; M7). Sigue leyendo
cada pocos minutos, pero del catálogo no escribe nada encima. **El modo es el del interruptor al guardar la lectura, no al empezar**
(E2 de la revisión del PR 3): se revisa con el candado de escritura, y si cambió desde que empezó, no se guarda nada de eso y lo leído
se vuelve a aplicar en el modo de ahora:

| Lo que encuentra | Qué hace |
|---|---|
| Un producto que el POS ya tiene, con otro precio, eliminado allá o que ya no viene | No lo toma ni lo vuelve a mandar: se queda distinto mientras dure el interruptor (lo cubre su aviso: en eleventa no se modifica nada) y, ya apagado, la lectura toma lo de eleventa, salvo con un envío pendiente o por revisar. Hasta el PR 3 volvía a la bandeja con un aviso (E1 de la revisión del PR 2; A11-03) |
| Un producto que el POS ya tiene, con otro departamento allá | Nada: a lo que ya está allá no se le cambia el departamento (terminar el puente, sección 5, «Solo en altas»), así que ya no cuenta como cambio |
| Un producto nuevo en eleventa (alguien lo dio de alta allá por costumbre) | Se toma aquí como alta normal, con su existencia, y avisa. Si su código es de uno de aquí que eleventa no tiene y sin alta en camino, con el mismo nombre, es el mismo: se emparejan, vuelve a la bandeja y avisa |
| Un departamento de allá que se llama como uno de aquí sin emparejar | Se emparejan (así el alta siguiente va a ese) y se quita el aviso de que faltaba; sus productos no vuelven a la bandeja |
| Las promociones por cantidad, el mayoreo (F11), el costo, la unidad, el código | No se toman ni se comparan (el costo y el mayoreo guardan allá otra cosa que aquí; el código no se cambia) |

**En los dos modos** (con el interruptor prendido o apagado; terminar el puente, secciones 3.3, 5 y 7):

- **Una variante con un envío del catálogo pendiente, o cuyo último envío del catálogo quedó por revisar,** no se pisa: ni su nombre
  (tampoco su nombre en eleventa), ni su precio, ni si se vende. Su existencia sí se ajusta. Lo revisa en la base, así que vale también
  para `sincronizar-eleventa`. Lo por revisar se arregla allá o aquí, y se reintenta desde la bandeja.
- **El código de un alta que va en camino** (una variante sin producto de eleventa cuyo último envío del catálogo está pendiente o por
  revisar) se deja a un lado si aparece allá: no se toma como producto nuevo, no se empareja y no se le mueve la existencia. Lo decide el
  envío (N1 a).
- **Un código que ya existe allá con otro nombre** (se comparan sin mayúsculas ni acentos, `Texto.Normalizar`) no se empareja ni se toma: avisa
  «mismo código, otro nombre». Así un código reusado allá no se lleva el producto de aquí.
- Solo cuentan los **departamentos activos** de allá.
- **Otro nombre allá** ya no cuenta como cambio (terminar el puente, 2026-12-11): el puente ya no escribe el nombre en lo que está allá.
  Solo se guarda como su nombre en eleventa.

Lo que no es catálogo se lee igual: existencias, folios, turnos, devoluciones y usuarios. Por revisar (decisión 4 del catálogo único):
un cambio hecho en eleventa no se toma; la alternativa es ofrecer «tomar el de eleventa» en el aviso.

**El interruptor con eleventa** (terminar el puente, [sección 6](propuestas/puente-terminacion.md); PR 3, 2026-12-11). Reemplaza a
«Quién manda en el catálogo» y a «Recibir mercancía en el POS» de Configuración, y con ellos al ensayo en seco y sus rutas
(`…/configuracion/catalogo`, `…/catalogo/ensayo`). Es uno por sucursal y vive en la memoria del servicio de la caja principal
(`InterruptorConEleventa`, que lo revisa cada 5 s); `PosDbContext.Interruptor` lo toma del servicio. Fuera del servicio está apagado y
no se da de alta nada: **`sincronizar-eleventa` no se corre mientras el servicio tiene el interruptor prendido o terminando de mandar**
(respuesta 8 de la revisión del PR 3), porque su lectura pisaría el catálogo que el POS está mandando. Rutas: `GET
api/cajas/{id}/interruptor`, `POST …/interruptor/prender`, `…/apagar` y `…/latido`. Se maneja solo con teclado.

- **Tres estados** (`EstadoDelInterruptor`):
  - **prendido:** lo que se guarda en sus pantallas baja a eleventa (arriba, «Qué entra a la bandeja»), recibir se abre (R2) y la
    lectura no pisa el catálogo;
  - **terminando de mandar:** ya se apagó, pero falta que llegue algo de lo que lo sostiene (N2, acotado el 2026-12-11; `LoQueSostieneAsync`):
    los cambios pendientes de lo que eleventa ya tiene (no una baja que espera a que una caja de eleventa cobre), las recepciones
    pendientes y las altas que esas esperan. Un alta sola no lo sostiene. No se edita, la lectura sigue sin pisar y se apaga en cuanto
    no queda nada;
  - **apagado:** eleventa manda.
- **Prenderlo:** con Alt+E arriba de seis pantallas (`FranjaDelInterruptor`): Productos (F3), «Agregar inventario», «Recibir
  mercancía», «Compras y notas», «Recibir con factura» y «Abrir un paquete» (PR 4, #434). Lo prende quien tiene el permiso de esa
  pantalla (en «Compras y notas», «Costear compra»). La franja enseña el aviso (Enter prende, Esc no) y lee eleventa completo
  («Leyendo eleventa…»): Esc durante la lectura no lo prende y deja de esperarla, pero a Firebird nunca le llega esa cancelación
  (`FirebirdSinCancelar`: con el Firebird de la tienda, cancelar truena el servicio). La caja lo pide por su red de fondo, sin el tope de
  lo interactivo (15 s), con una espera de 5 minutos: la lectura puede tardar hasta su espera. Si eleventa no contesta en la espera de su lectura
  (`Eleventa:SegundosMaximos`), se prende con aviso y el «!» lo dice (M7). Pide el puente escribiendo, la opción de la PC
  `Eleventa:CatalogoDesdeElPos` (también para recibir) y que no falte nada de `FaltaParaEncender`. La primera vez pone la marca
  `catalogo-encendido`.
- **Se apaga solo** (*por revisar*): 15 minutos después del último guardado en sus pantallas (cada guardado lo recorre:
  `RecorreElInterruptor`), o 5 minutos después de que ninguna caja está en ellas. Cada pantalla abierta manda un latido cada 30 s y
  avisa al cerrarse o al dejarse, y los 5 minutos cuentan desde esa salida; una caja que dejó de latir sin avisar cuenta como salida
  70 s después de su último latido.
- **Apagarlo a mano:** Alt+E en la franja, o «Apagar ahora» en Configuración › Inventario, donde queda un solo renglón con su estado.
  Si otra caja está capturando en una de sus pantallas, pregunta antes (409 `interruptor-en-uso`). Apagarlo no descarta nada: lo que
  está en la bandeja llega igual (G2 a; A11-53).
- **Si se apaga a media captura:** cada guardado de sus pantallas revisa el interruptor en el servicio, en la misma operación
  (`PosDbContext.ConElInterruptor`): apagado, no guarda nada y contesta 409 `interruptor-apagado`. La pantalla lo dice, deja lo
  tecleado y ofrece «Prenderlo otra vez» (Enter, lee eleventa sin repetir el aviso) o salir (Esc).
- **El «!» de Ventas** sale en todas las cajas mientras está prendido o terminando de mandar, con la hora en que se apaga, o «faltan N
  cambios por llegar» y su porqué. No se guarda: se calcula al pedir los avisos, así que siempre dice la hora que el servicio
  aplicará, también tras un reinicio (G2 d).
- **La bitácora:** cada cambio de estado deja su renglón («Interruptor con eleventa · prendido · …», también «terminando de mandar» y
  «apagado»), con quién, la sucursal, la caja donde se prendió y el porqué (a mano, sin guardar, sin nadie en sus pantallas, terminó
  de mandar o el reinicio del servicio). Viaja al central, que rearma el estado con ellos.
- **Al arrancar,** el estado sale de la bandeja (G2 b): con algo de lo que sostiene «terminando de mandar», es ese; si no, apagado.
  Si quedaba prendida alguna de las dos columnas de antes (`ElPosMandaEnElCatalogo`, `RecibirEnElPos`), las pone en falso, con su
  renglón: ya no se leen, y se quitan con la entrega 6.2 del central (respuesta 3 de la revisión del PR 3).
- **Las herramientas de golpe** («Cambiar precios de varios», «Productos en Excel» y Temporadas) siguen cerradas en el piloto con el
  interruptor en cualquier estado (respuesta 7, *por revisar con el dueño*). Con «Quién manda en el catálogo» se abrían.
- **Altas, existencia inicial, conversión de cajas y cuadre en el corte (PR 5 #437, #425, #427):** el POS da de alta en eleventa lo creado aquí aunque el interruptor esté apagado (con su existencia inicial como ajuste relativo en `ExistenciasInicialesParaEleventa`), convierte paquetes en «Recibir con factura» preguntando cuántas cajas existen, prioriza las altas/movimientos pendientes del catálogo en la bandeja (`EnvioVentasEleventa`), retira «Darlo de alta aquí» de Ventas, y suma lo cobrado en eleventa más el renglón de cuadre en el corte del día (`RegistroCorteDelDia`, A9-56 / A11-56).

### El turno propio (2026-11-28)

**Lo que se vio.** El 2026-11-28, en la tienda y con la base real: eleventa escribe los acumulados del turno y del día (`TURNOS`,
`CORTE_OPERACIONES`, `CORTE_VENTAS_POR_DEPTO`, `CORTE_VENTAS_DEPTO_OPERACIONES`) como **valores absolutos, desde su memoria**. No
suma en la base: escribe lo que él lleva contado. Con el POS vendiendo en el mismo turno que un eleventa abierto (lo de arriba,
desde el 2026-10-12), cada venta de eleventa borra del turno lo que el puente le sumó. El ticket, sus artículos y la existencia
quedan bien; el corte de eleventa sale corto. Compartiendo el turno no tiene arreglo.

**La decisión del dueño (2026-11-28).** El POS tiene en eleventa **su propia caja y su propio turno**: una caja de `CAJAS` que
ningún eleventa tiene abierta (en la matriz, la 4, la que ya no usa ninguna PC). Las cajas y los celulares conectados al POS
le reportan al POS, y es el POS quien le manda a eleventa: en el piloto lo importante es que la base de eleventa quede bien, no a
nombre de qué caja queda cada venta. Se prende con `Eleventa:TurnoPropio` (apagado por omisión: sin él, todo sigue como arriba).

Con `Eleventa:Escribir` y `Eleventa:TurnoPropio` (`TurnoPropioEnEleventa`, tabla del puente `TurnosPropiosDeEleventa`):

- **Una caja y un turno de eleventa para todo el POS.** Todas las cajas de ese servicio (la principal, la caja 2 como «Otra caja»,
  lo que cobra el celular) escriben como `Eleventa:Caja` y en un solo turno de eleventa, aunque cada caja tenga su turno en el POS.
  `Eleventa:Cajas` (el mapa por serie) no se usa: si trae algo, el chip «Eleventa» dice que se quite. Cada cosa sigue a nombre de
  quien la hizo (`CAJERO_ID`, como antes); el turno de eleventa es de quien hizo lo primero, y su fondo, el del turno del POS que
  lo abrió (los fondos de las demás cajas no van a eleventa), o 0 si algo de ese turno del POS ya llegó a eleventa (su fondo ya
  está en otro turno del puente).
- **El puente abre el turno,** como lo abre eleventa (`TURNOS` en ceros con su `ID_OPERACION_INICIO`, el renglón del día en
  `CORTE_OPERACIONES`, su «Ticket 1» abierto y `CAJAS.ULTIMO_INGRESO`), con lo primero que haya que mandar. Antes de escribir anota
  en la base del POS la hora de inicio que le va a poner (`INICIO_EN`); después, su `TURNOS.ID`. Si se corta entre una cosa y la
  otra (o se reinicia el servicio), lo reconoce por esa hora.
- **La guarda contra el turno ajeno.** Solo se escribe en el turno que abrió el puente (por su número o por esa hora). Si la caja
  de eleventa tiene abierto otro turno (eleventa está abierto ahí, o quedó uno viejo), **no se escribe nada**: lo que se manda
  espera en la bandeja y el chip dice «En eleventa la caja 4 tiene un turno abierto que no es de esta caja (abierto el dd/mm
  hh:mm)…»; entra solo cuando ese turno se cierre. Tampoco abre un turno en una caja a la que eleventa entró en los últimos 7 días
  sin que fuera el puente («…se usó hace poco…»): un eleventa que entra todos los días seguiría, al entrar, el turno que abrió el
  puente. Así, `TurnoPropio` puesto por error sobre la caja de un eleventa en uso no escribe. Y si alguien cierra en eleventa el
  turno del puente, lo siguiente que se manda abre otro, solo.
- **Eleventa abierto en la caja del POS.** Cada entrada a eleventa cambia `CAJAS.ULTIMO_INGRESO`, aunque el turno siga abierto
  (visto en la matriz el 2026-11-28: salir de la caja 2 sin cerrar turno y volver a entrar), y el puente deja ahí la hora de inicio
  de su turno al abrirlo. Con su turno abierto, si esa hora es posterior, alguien entró a eleventa en esa caja: no se escribe ni se
  cierra nada y lo cobrado espera («…alguien entró a eleventa ahí…»). No se levanta solo.
- **Probado en la base real** (matriz, 2026-11-29, con el 1.0.97 y la caja 4): el puente abrió su turno con el primer cobro; con
  ventas alternadas, el turno del POS y el del eleventa de la principal conservaron cada uno lo suyo; los cobros de la caja 2 («Otra
  caja») y del celular cayeron en el mismo turno; el ajuste de un conteo del celular quedó como uno hecho a mano, y eleventa vendió
  ese producto partiendo de la existencia ajustada, sin reiniciarse; el corte Z del POS cerró el turno. En eleventa, las ventas de esa
  caja se ven como las de cualquier caja suya.
- **El corte de un turno de aquí que no escribió en el turno del puente no le anota su diferencia.** Ese día se cortó también un
  turno del POS que venía del modo compartido (del día anterior), y su faltante de $375 quedó como salida en el turno nuevo de
  eleventa, que cerró con efectivo negativo. Desde entonces, lo que faltó o sobró solo se anota si alguna venta, movimiento o
  devolución de ese turno (también la de un ticket cobrado en eleventa) entró en ese turno del puente: cada envío anota en qué turno
  del puente entró (auditoría 2, A11-61); si no, queda solo en el corte de aquí. Aun así, el cambio de modo se hace sin turno abierto
  en el POS.
- **Lo que se vio al cerrar un turno en eleventa** (matriz, 2026-11-28, turnos 1019 y 1020 de la caja 2): solo `TERMINO_EN` y
  `EFECTIVO_AL_CIERRE` en `TURNOS`, y se borra su ticket abierto; `ID_OPERACION_FIN` queda vacío y `CORTE_OPERACIONES` no cambia.
  Es lo que escribe el puente. Al abrir, eleventa reutiliza el renglón del día de esa caja en `CORTE_OPERACIONES`, pone `INICIO_EN`
  unos minutos después del ingreso (al capturar el fondo) y crea su ticket medio segundo antes; el puente pone la misma hora en todo.
- **El corte se hace en el POS,** no en eleventa: el corte Z de cada caja, como siempre (la pantalla ya no dice «el corte se hace
  en eleventa», tampoco sin conexión). El cierre de cada turno del POS va a la bandeja: anota en el turno de eleventa lo que faltó
  o sobró («Efectivo faltante al cerrar turno de <cajero> del <día>», como eleventa). El turno de eleventa queda con su
  `TERMINO_EN` y su `EFECTIVO_AL_CIERRE` (el fondo, más el efectivo, menos lo devuelto, más entradas y menos salidas: con las
  diferencias, lo que se contó entre todas). El celular no tiene turno (lo que cobra entra en el de una caja): no lo retiene.
- **Quién cierra el turno del puente** (auditoría 2, A11-61). Cada turno del puente es de los turnos del POS que escribieron en él
  (por el envío, no por la hora). **Terminó** cuando ninguno de ellos sigue abierto aquí y no falta nada suyo por llegar: el cierre
  de uno de ellos, o algo que se intentó escribir en él sin confirmarse (pudo quedar allá). Lo que queda por revisar, se anota a mano
  o se descarta no lo retiene. Entonces se cierra, sin diferencia y solo ese (por su número o su `INICIO_EN`):
  - con el cierre del último de sus turnos, como antes;
  - al final de la vuelta, si se quedó sin nadie que lo cierre (lo de un turno que sube después de su corte abre uno suyo, con fondo
    0, y la vuelta lo cierra en cuanto entra);
  - o antes de abrir otro, si lo que sigue es de un turno que no escribió en él.

  Lo de un turno del POS nuevo nunca cae en un turno del puente que ya terminó: va en uno suyo, con su fondo. Mientras uno no
  termina, lo de otro turno lo comparte (no espera); al cobrar, solo va lo que es una escritura (abrir con la venta, o escribir en
  uno con un turno abierto), y lo que cierra o comparte uno sin turnos abiertos va en la vuelta. Si eleventa no lo deja cerrar
  (alguien entró a esa caja, hay un turno ajeno, o lo rechaza), lo dice un aviso del módulo Eleventa, que se quita cuando se cierra;
  sin red no hay aviso: el puente ya dice que eleventa no contesta. Un turno del POS que escribió en él y se queda abierto días (el
  de un celular) lo mantiene abierto esos días, como antes; si pasa de 36 horas, el chip dice desde cuándo y por qué sigue abierto
  («El turno del POS en eleventa lleva abierto desde…»): qué turno lo tiene, qué cierre falta que llegue, qué falta confirmar, o por
  qué el puente no lo pudo cerrar.
- **Lo que no cambia:** solo efectivo mientras se escriba en eleventa; las entradas y salidas no se cancelan; lo devuelto en
  eleventa de un ticket del POS sigue entrando con la lectura. Lo que sí: se cancela en el mismo turno, como siempre (no «solo lo
  del día»); sale el aviso de retiro; el corte del día se cierra aquí; el turno de aquí no adopta el de eleventa ni toma su corte.
- **Devolver o cancelar:** aquí, solo lo que el puente sabe escribir, que es lo del turno de eleventa que sigue abierto (ahora, el
  del puente: lo de cualquier caja del POS desde su último cierre). Lo de un turno anterior, o lo que se cobró en el eleventa de
  otra caja, se devuelve en eleventa, en la caja donde esté abierto (decidido por lo más seguro; por revisar con el dueño).

**Contra los 954 turnos cerrados de la base real** (copia del 2026-10-24): `EFECTIVO_AL_CIERRE` es esa cuenta en los 954; los 25
cierres con diferencia la traen como `Entrada` (6) o `Salida` (19) de `CORTE_MOVIMIENTOS` con esa misma descripción, sumada al
turno; ninguno deja tickets abiertos; `SOSPECHOSO` siempre `F` y `SINCRONIZADO_EN` siempre vacío. Lo que no coincide o no se sabe:
`ID_OPERACION_FIN` viene en 2 de los 954 (el primero de la base y uno de diciembre de 2025) y el puente no lo escribe; el
movimiento de la diferencia lleva en eleventa la hora un milisegundo antes que `TERMINO_EN` y el puente les pone la misma; eleventa
entra a la caja (`ULTIMO_INGRESO`) unos segundos o minutos antes de abrir el turno y el puente pone las dos horas iguales (de ahí
reconoce sus turnos); y al abrir, eleventa cambia `CONFIGURACION` ID 129 (un dato de 19 bytes que cambia en cada apertura, no se
sabe qué es): el puente no lo escribe.

**El turno viejo de la caja elegida** se cierra antes con la herramienta `cerrar-turno-eleventa` ([cómo](pruebas-en-tienda.md#el-turno-propio-del-pos-en-eleventa)).

## La importación final

Al dejar eleventa, su historial de ventas entra a la base de la tienda, la que se armó con `importar-eleventa` y donde
corrió el piloto, para los reportes contra el año anterior (entrega 9). Solo el historial: el catálogo ya está (lo siguió
la lectura de cada pocos minutos) y las existencias salen del conteo físico. Primero con `--simular`, que dice qué haría
sin guardar nada:

```
dotnet run --project src/PapeleriaPos.Herramientas -- importar-eleventa --fdb C:\ruta\PDVDATA.FDB --base C:\…\pos.db --simular
dotnet run --project src/PapeleriaPos.Herramientas -- importar-eleventa --fdb C:\ruta\PDVDATA.FDB --base C:\…\pos.db
```

- **Sin lo que mandó el puente** (2026-10-17, `ImportacionFinal` y `LoQueMandoElPuente`). Las ventas de la caja 2 ya están
  en la base, con sus cancelaciones y devoluciones: las de la caja 2 y las que se hicieron en eleventa (la vuelta las pasó
  sin efectivo). Sus tickets no se traen, o contarían dos veces. Se reconocen como el puente reconoce lo suyo, nunca por el
  folio (eleventa lo repite entre cajas):
  - por el número que le dio eleventa (`VENTATICKETS.ID`) y su marca (`CREADO_EN`: cuándo se empezó la venta en la caja 2,
    en diezmilésimas de segundo);
  - si la caja 2 no supo su número (se cortó la red justo cuando eleventa lo guardó), por su marca y la hora del cobro
    (`VENDIDO_EN`).

  Lo que eleventa les devolvió o canceló ya se lo bajó a esos tickets, así que tampoco entra. Las devoluciones
  (`DEVOLUCIONES`) solo se leen para decir de quién fue cada una: de la caja 2 (su marca, `TICKET_ID` + `DEVUELTO_EN`, o la
  anotación a mano que se eligió para una de aquí) o de eleventa (la vuelta, por su `DEVOLUCIONES.ID`).
- **Lo de eleventa entra como en una base nueva:** cada ticket con lo que eleventa le bajó al devolver (también lo que
  devolvió la caja 2 de un ticket de eleventa, la ida) y los cancelados marcados.
- **Se puede correr más de una vez.** Lo que ya estaba igual no se toca; lo que cambió en eleventa desde la importación
  anterior (una devolución, una cancelación) se vuelve a escribir; lo nuevo entra una vez; lo que resultó ser de la caja 2
  se quita, y lo que ya no está en eleventa se deja. Los mapeos dicen qué ticket es cada venta del historial y, también,
  qué ticket de eleventa es cada venta de la caja 2 (`Venta`): si después se quita el puente, otra importación sigue sin
  traerlas.
- **Todo o nada,** en una transacción y con la base apartada para escribir, así que se corre con la caja cerrada. Antes
  deja una copia de la base junto a ella (`pos.antes-de-importar-AAAA-MM-DD-HHmmss.db`). No acepta una base que no se armó
  con `importar-eleventa`, ni una copia de eleventa más vieja que lo que ya se importó; si la copia es de antes de lo último
  que mandó la caja 2, lo dice primero (conviene sacar otra y repetirla).
- **Lo vendido con un producto que la base no tiene** (se dio de alta en eleventa después de la última lectura) se da de
  alta inactivo, con su Id de eleventa; lo vendido con un código que ya no es de ningún producto, como al importar una base
  nueva, y los artículos comunes, al producto de los comunes (uno solo, 2026-10-24). Una vez: al repetirla se usan los
  mismos.
- **Las líneas viejas que leyó mal una importación de antes** (en $0, sin `PRECIO_FINAL`) se corrigen con su
  `PRECIO_USADO` y se cuentan aparte, como corregidos: eleventa no las cambió (2026-10-24).
- **Del catálogo, solo el mínimo y el máximo de inventario** (2026-10-24; decidido, por revisar): los de eleventa, a sus
  productos que aquí no tienen ninguno, una sola vez: si la base no los trajo ya (se armó antes de que la importación los
  trajera y no siguió la lectura del piloto). La base nueva, la lectura del piloto y la primera importación final que los trae
  dejan la marca de que ya se trajeron; desde ahí son del POS: lo que tienen no se pisa y repetirla, también después de
  arrancar, no regresa los de eleventa, tampoco el que se quitó en F3 (revisión del PR #139: antes «sin ninguno» no
  distinguía «nunca tuvo» de «se lo quitaron aquí»). Dice cuántos puso, o que ya se habían traído.
- **Dice qué hizo:** cuántos tickets entraron, cambiaron, ya estaban o se quitaron; cuántos de la caja 2 no se trajeron,
  cuánto suman, cuántos estaban cancelados o tenían devoluciones (de la caja 2 o de eleventa); cuántas ventas de la caja 2
  no llegaron a eleventa (allá no hay nada que quitar), y cómo cuadra: lo que suma eleventa es el historial más lo de la
  caja 2.
- **Lo que no se decide solo queda en una lista, para revisarlo a mano** (decidido el 2026-10-17, por revisar: no se quita
  ni se aplica nada por adivinar):
  - una venta de la caja 2 que se anotó a mano en eleventa, o que quedó para anotarse: allá no lleva la marca y se trae
    como de eleventa; si se anotó, cuenta dos veces. Dice qué tickets de eleventa pueden ser (el mismo total cobrado,
    cobrados después);
  - una que se mandó y eleventa ya no tiene (¿se restauró un respaldo?), o que eleventa tiene dos veces;
  - una que aquí se canceló antes de llegar, o que sigue pendiente, y que eleventa sí tiene (no se trae). Desde el
    2026-10-17 la bandeja busca en eleventa la cancelada antes de descartarla, así que sería de antes;
  - una devolución que se hizo en eleventa de un ticket de la caja 2 y no está en su venta (la lectura no la trajo, o quedó
    por revisar): como ese ticket no se trae, no cuenta en ningún lado hasta pasarla. Si puede ser la anotación a mano de
    una devolución de aquí que todavía nadie elige («Ya lo anoté en eleventa»; mientras, la vuelta la retiene), lo dice:
    si es esa, aquí ya está. La que ya se eligió cuenta como de la caja 2;
  - una devolución de la caja 2 de un ticket de eleventa (la ida) que no llegó a eleventa: el ticket se trae sin ella y
    cuenta de más, salvo que se haya anotado a mano allá. Desde que la caja 2 solo devuelve lo del turno de ahora es raro:
    eleventa cortó ese turno antes de que llegara.

Se probó sin Firebird (las filas de eleventa con las marcas del puente: lo reconocido por su número o solo por su marca,
correrla dos veces, lo que cambió en eleventa, lo que ya estaba y era de la caja 2, sin la bandeja y la lista para
revisar, también la anotación a mano de una devolución de aquí, ya elegida o por elegir) y contra el Firebird de prueba: la
caja 2 vendió, canceló y devolvió por el puente, en eleventa se le devolvió algo (la vuelta), eleventa vendió, canceló y
devolvió lo suyo, y la caja 2 devolvió un ticket de su eleventa del turno de ahora (la ida; el de la principal no lo deja
devolver aquí y se devolvió en eleventa). El historial quedó exactamente con los tickets de eleventa, suma lo mismo que
eleventa sin los de la caja 2, y la segunda vez no cambió nada.

## Arranque (fase 5)

1. Depuración del catálogo sobre la base importada ([plan](plan.md#depuración-del-inventario)): bajas, duplicados,
   equipo de la tienda, unidades y servicios.
2. Conteo físico completo, por departamentos, en las semanas previas. Reemplaza todas las existencias de eleventa.
3. La importación final del historial de eleventa, sin lo que mandó el puente ([arriba](#la-importación-final)).
4. Arranque en un día tranquilo.
5. Eleventa queda instalado solo para consulta unas semanas, como respaldo, con un plan para regresar si algo falla.
6. Capacitación a cajeros y encargado antes del arranque, con datos de prueba.
