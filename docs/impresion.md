# Módulo de impresión

[Control Print](https://github.com/Marioalr/control-print) fue la prueba de concepto: demostró que se puede medir el
costo real de cada impresión en la WF-6590 y llevar la cola de lo que falta cobrar. Para el POS se **reescribe como
módulo propio.** Se conserva lo aprendido (formato del spool EMF, PrintTicket, lecturas SNMP de niveles y contadores,
método de calibración, atascos y cancelaciones) y se reusa código donde convenga.

## Por qué reescribirlo en lugar de conectarlo por API

- Un solo inicio de sesión, con los mismos permisos, base, instalador y actualizaciones.
- Las impresiones son líneas de venta y de pedido desde el principio, no algo que se sincroniza entre dos sistemas.
- El POS ya tiene un servidor por sucursal: el módulo solo necesita un agente en cada PC que imprime.

## Cómo encaja

- **Agente en cada PC que imprime:** vigila la cola, mide cada trabajo y manda el resultado al servicio de la sucursal.
- **Caja principal:** lee niveles y contadores de la impresora, calibra y verifica las hojas que salieron.
- **Cobro:** las impresiones y copias por cobrar aparecen en la caja y se agregan al ticket.
- **Margen real:** el costo de cada impresión entra a la utilidad del día y a la receta de los
  [servicios](servicios.md).
- **Papel:** las hojas impresas se descuentan del inventario de papel (consumo interno).
- **Copias en el panel de la impresora:** las detectadas por contador tienen que cobrarse o justificarse. Con el dueño
  ausente, esto cierra la fuga más común de una papelería con servicio de impresión.
- **Pedidos:** lo que se imprime desde un [pedido](pedidos.md) lleva el folio en el nombre del trabajo y se liga solo.
- **Repetidos:** la huella visual de cada página sale del mismo dibujo a 300 dpi que se hace para medir la tinta.
- **Cotizar:** los archivos que llegan a un pedido se cotizan antes de imprimir.

## Lo que hay que lograr

Pendientes que vienen de Control Print:

- Que los costos solo los vea quien tiene permiso, aplicado en el servidor y no solo en la pantalla. **Hecho en el editor de
  costos** (Configuración › Impresoras e impresiones, 2026-10-31): el servicio solo los da a quien tiene «Ver costos, utilidad
  y margen» y solo los cambia quien además tiene «Configurar la impresora». Ya lo hacían el costo de cada impresión y el de lo
  que se cotiza; falta revisar lo demás que el módulo enseñe de los costos cuando llegue.
- Cotizar PDF y detector de documentos comunes (CURP, recibo de luz).
- Impresiones desde el celular y copias hechas en el panel de la impresora. **Hecho por el contador** (2026-11-08): lo que nadie
  registró sale solo en F2 como «Copias o celular» ([abajo](#celular-y-copias-sin-registrar-las-tarjetas-copias-o-celular)).
- Varias impresoras: la matriz tiene **dos WF-6590 y una EcoTank L5590**, todas por red. Antes iban con la entrega 4; el
  2026-11-03 el dueño lanzó el trabajo del módulo y van ya ([varias impresoras](#varias-impresoras)).

Todo esto, en orden y con lo que hace Control Print cada día: [Reemplazar a Control Print en la caja
principal](#reemplazar-a-control-print-en-la-caja-principal).

## Los costos en la Configuración

Desde el 2026-10-31 (la instalación desde cero) los costos de cada sucursal se ven y se cambian en Configuración › Impresoras e
impresiones, en español: cada cartucho (su precio y lo que rinde), el papel de cada tamaño y tipo (lo que cuesta el paquete y sus
hojas, con el precio por hoja que sale), la caja de mantenimiento, el margen (uno para todo, por tramos del costo del trabajo o de
cada hoja, como el mayoreo de Control Print, o [por curvas](#las-curvas-del-margen) desde el 2026-11-08), el margen del papel (vacío: el mismo que lo demás), el cobro mínimo (a todo trabajo desde el
#283), el [mínimo de páginas](#el-mínimo-de-páginas) (2026-11-30) y el redondeo. Lo demás (la calibración, la luz, la depreciación, los tipos de papel) se queda como está. Antes
nada en el POS los cambiaba: eran los de Control Print (la caja 2) o los de fábrica, con el papel en cero.

- **Quién:** los ve quien tiene «Ver costos, utilidad y margen» y los cambia quien además tiene «Configurar la impresora»; lo revisa
  el servicio. Lo que se escribe se guarda solo, un renglón a la vez (un cartucho con su precio y lo que rinde, un papel con su paquete
  y sus hojas, un tramo): al salir del renglón, con Enter o al cerrar la Configuración, nunca a medias. Un renglón que no se pudo
  guardar se queda escrito, marcado, con su porqué. La bitácora dice qué cambió, sin los montos («el precio del
  cartucho negro»), porque la lee también quien no ve los costos; los de antes, con sus montos, quedan en `HistorialCostosImpresion`,
  como cuando llegan de Control Print.
- **Con Control Print** (la caja 2), los costos vienen de allá: se ven con la hora en que se leyeron y aquí no se cambian (el
  servicio lo rechaza); se cambian en Control Print, en Ajustes → Costos.
- **Lo que falta:** los precios en cero (de fábrica, el papel) salen arriba, y también en «Terminar la instalación».
- **El producto de cada papel y su precio** (2026-11-22): al elegir el producto del inventario de un papel, su precio de menudeo (lo
  que paga el cliente por la hoja) se toma como lo que se cobra por hoja de ese papel, y de ahí su margen, si el papel todavía no tiene
  margen propio o tiene el que se tomó del producto de antes. Si ya tenía otro escrito, se queda y se dice a cuánto se vende el
  producto. Sin el precio y las hojas del paquete no se saca el margen (se dice); un producto que se vende en menos de lo que cuesta
  la hoja, tampoco.

## Las curvas del margen

El dueño (2026-11-08): «el precio de venta se parece más bien a una curva logarítmica, tanto por hoja individual como por trabajo total:
cuanta más tinta lleva una hoja menor es el margen, y cuantas más hojas se imprimen menor es el margen; me gustaría poder configurar la
curva a mano e ingresando las cantidades exactas». Es un modo más del margen, **«Por curvas»**, junto a los de siempre (uno para todo y
los tramos de Control Print, que se quedan para comparar). **Al actualizar no cambia ningún precio:** las curvas llegan con unos puntos
sugeridos, pero el modo sigue siendo el que estaba hasta que el dueño elija «Por curvas».

- **Dos curvas, con sus puntos exactos:**
  - **por la tinta de cada cara:** la tinta de la cara (%) → su margen (%). Por ejemplo 5 % → 300 %, 20 % → 180 %, 50 % → 110 %,
    100 % → 70 %;
  - **por las caras del trabajo:** las caras impresas → un factor (%) que multiplica el margen de cada cara. Por ejemplo 1 → 100 %,
    10 → 85 %, 100 → 65 %, 500 → 55 %.
- **La tinta de una cara** es la suma de sus colores sobre la hoja, como la mide el módulo (cian + magenta + amarillo + negro, cada uno
  como la fracción de la página que cubriría al 100 %); en B/N, el negro (el gris de la página). Con varias páginas por hoja, cada página
  se reduce: cuatro páginas al 10 % en una cara dan 10 %. No lleva los factores de calidad, papel ni limpiezas (esos ya suben el costo).
  Como guía: **una carta de texto ≈ 5 %, con fotos ≈ 40 %, toda llena ≈ 100 % o más**; a color puede llegar a 400 % (los cuatro colores
  llenos). Va en porcentaje de tinta, no en pesos: si suben los cartuchos, el margen no baja.
- **Las caras impresas** son páginas × copias entre las páginas por hoja; una hoja a doble cara cuenta 2 (las mismas `Caras` del trabajo).
- **Entre dos puntos** la curva va en línea recta sobre un eje logarítmico (así, con 4 o 5 puntos sale la forma de un logaritmo): a la
  mitad entre 5 % y 20 % en esa escala (10 %), la mitad entre 300 % y 180 % (240 %). **Antes del primer punto y después del último**
  se queda en el valor del extremo: una cara en blanco (0 %) lleva el margen del primer punto.
- **El precio:** cada cara cuesta su tinta (la de sus páginas) más su parte, pareja, de lo demás por cara: el papel (una hoja a doble
  cara se reparte entre sus dos caras), la caja de mantenimiento, la luz, la depreciación y los extras por página o por hoja. Cada cara
  lleva el margen de su tinta × el factor de las caras del trabajo. Los extras por trabajo llevan el margen promedio de las caras. Luego,
  como siempre: el papel con margen propio lo sigue llevando, el redondeo hacia arriba y el cobro mínimo. El precio especial sigue
  igual: su propio margen sobre el costo, **nunca más alto que el precio calculado**.
- **Qué se ve del margen:** con el costo de cada impresión (al cotizar y en «Impresiones del día», para quien ve los costos) sale de
  dónde salió: «curva: 12 % de tinta → 210 % × 85 % (40 caras)», o con caras distintas «curva: de 5 % a 100 % de tinta → de 300 % a
  70 % × 85 % (40 caras); en promedio 180 %». Con los tramos, «mayoreo: costo del trabajo 0–100 → 100 %». El margen que se guarda con
  el trabajo es ese promedio (con él se cobra «solo lo que salió»).
- **En la Configuración** (Impresoras e impresiones › Costos, debajo del margen): las dos tablas con sus puntos, cada uno con sus
  cantidades exactas, que se guarda como los demás renglones (al salir de él o con Enter); «Agregar un punto» (al final, al doble de x)
  y «Quitar». Cada una con su gráfica (eje x logarítmico), que se mueve mientras se escribe. Y el **probador**: la tinta de cada cara,
  las caras, color o B/N, el tamaño y el papel → el margen por la tinta, el factor, el margen de cada cara, el costo y el precio de cada
  cara, el precio del trabajo con su desglose y el precio con el margen de hoy. Con **«Comparar con los últimos 30 días»**, lo impreso de
  verdad (impresiones y copias del panel, sin las no vendidas ni las de un trámite) con los costos de hoy: cuánto se cobró, cuánto daría
  el margen de hoy y cuánto las curvas, con las 10 diferencias más grandes. El probador y la comparación usan las curvas como se están
  escribiendo, sin guardarlas ni elegirlas. Las curvas se ven aunque el modo sea otro, para afinarlas antes de elegirlas.
- **Cada punto en su lugar** (el dueño, 2026-11-22: «cuando agrego un punto y pongo el % de tinta y me paso al por ciento de ganancia,
  inmediatamente acomodar en la lista»): «Agregar un punto» lleva el cursor a la x del punto nuevo; al salir de la x (Tab o clic), el
  renglón se va a su lugar por la x escrita y el cursor lo sigue a su y, aunque todavía no se guarde (se guarda al salir del renglón,
  como siempre). Con Enter en la x, se guarda y el cursor pasa a la y del punto ya en su lugar. Si ya hay otro punto en esa x, se dice
  en su renglón («Ya hay un punto con 60 % de tinta: cambia uno de los dos») y no se mueve ni se juntan; una x que no se puede leer
  tampoco lo mueve (su porqué sale al guardar). Igual en la curva por caras.
- **El margen del papel en el probador** (2026-11-22: «cuando se elige un papel, tomar el margen o precio final de éste
  precargado»): al elegir el tamaño y el papel, el probador trae el margen de ese papel en la tabla de papeles (el suyo o el del papel
  general), como % y como lo que se cobra por hoja, y dice de dónde sale. Se puede cambiar para probar (en % o en pesos por hoja); no
  se guarda. Si se escribió algo y luego se elige otro papel, lo escrito se queda y se dice; si no, se precarga el del otro papel.
- **Lo que no se deja:** menos de 2 puntos o más de 12 en una curva, dos puntos en la misma x, una tinta de 0 o de más de 400 %, un
  margen de más de 1,000 % (el mismo tope de siempre), caras que no sean enteras de 1 a 1,000,000 y un factor de más de 200 %. El
  porqué se queda en el renglón, como en los demás costos.
- **Cada impresora con sus márgenes** ([decisión 2](#decisiones-para-el-dueño-control-print)): una impresora con sus propios
  consumibles (la L5590) puede tener sus propios márgenes, con sus curvas («Márgenes de» arriba del margen: «Darle sus propios
  márgenes» empieza con una copia de los de la tienda; «Usar los de la tienda» los quita). Valen junto con sus consumibles: mientras le
  falte un precio de sus botellas cobra como una WF-6590, con todo lo de la tienda. Las WF-6590 usan los márgenes de la tienda. El cobro
  mínimo y el redondeo son de la tienda.
- **Quién:** como los demás costos, los ve (y usa el probador y la comparación) quien tiene «Ver costos, utilidad y margen», revisado
  en el servicio; los cambia quien además tiene «Configurar la impresora». La bitácora dice qué cambió, sin los números («la curva del
  margen por la tinta de cada cara»).
- **Con Control Print** (la caja 2), los costos y el margen de la tienda vienen de allá y no se cambian aquí: las curvas se ven y se
  prueban, pero «Por curvas» se elige hasta que Control Print se quite. Los márgenes de la L5590 sí se cambian aquí. Lo que se importa
  de Control Print llega sin curvas y toma las sugeridas.

**Los puntos sugeridos** (decidido, por revisar) son para que lo típico salga como hoy con los márgenes de fábrica (tramos por costo del
trabajo: 100 % hasta $100 de costo, 80 % hasta $500, 60 % hasta $1,000 y 50 % después):

| Curva | Puntos |
|---|---|
| Por la tinta de cada cara | 5 % → 100 %, 25 % → 100 %, 60 % → 90 %, 120 % → 80 %, 250 % → 70 % |
| Por las caras del trabajo | 1 → 100 %, 100 → 100 %, 250 → 85 %, 1,000 → 65 %, 2,500 → 55 % |

Medido con los costos de fábrica de la WF-6590 y el papel a $0.20 la hoja (una cara de texto cuesta unos $0.47; una con fotos al 40 %,
$1.67; una toda llena al 120 %, $4.33):

- **Texto, en B/N o a color, de 1 a 100 caras: el mismo precio que hoy** (100 %). De 200 a 2,000 caras, hasta unos 10 % arriba o abajo
  de hoy: los tramos bajan en escalón por el costo y la curva baja poco a poco por las caras.
- **Con fotos (40 %), de 1 a 50 caras:** igual o hasta 3 % menos.
- **Toda llena (120 %) o foto completa (240 %), de 1 a 20 caras:** entre 10 % y 15 % menos que hoy: es lo que pidió el dueño (más tinta,
  menos margen), pero suave para no mover mucho los precios de inicio.

Son solo el inicio: el dueño los afina con el probador y la comparación antes de elegir «Por curvas». Sus ejemplos (300 % para el
texto) subirían el texto al triple del margen de hoy.

## Varias impresoras

La matriz tiene dos WF-6590 y una EcoTank L5590, todas por red. Desde el 2026-11-03 el módulo lleva cada una por separado; antes
llevaba una por sucursal.

- **Cada impresora** tiene su número en la sucursal (1, 2, 3…), su nombre («WF-6590 de la entrada»), su modelo (WF-6590 o L5590), su
  IP, su aviso de tinta y cada cuánto se lee. Se agregan, se les cambia el nombre y se dan de baja en Configuración › Impresoras e
  impresiones. No se borran: una dada de baja guarda su historia y su número no se vuelve a usar; la última activa no se da de baja.
  Dos activas no pueden tener la misma IP: se rechaza al guardar y dice de cuál es.
- **La que ya había es la número 1**, una WF-6590 llamada «WF-6590», con su IP, sus lecturas y lo que salió de ella. Lo hace la
  migración `VariasImpresoras` al actualizar; sus costos no cambian. Una tienda instalada desde cero no trae ninguna: la Configuración
  enseña el campo de la IP de siempre y, al escribirlo, da de alta la 1.
- **Cada una se lee y se verifica con su contador:** la caja principal lee cada impresora por su IP, y lo que salió de la L5590 se
  verifica con el contador de la L5590. El contador contra lo registrado es de cada una; el del día de la sucursal es la suma. Si en su
  IP contesta otra serie (el módem le cambió la dirección), su contador es el de otra impresora: esas lecturas no se guardan, sus hojas
  no se verifican (nunca se inventa un faltante) y su bloque de la Configuración lo dice en rojo hasta que se corrija la IP; con
  Telegram en pausa, ese es el aviso. Si se cambió la impresora por otra, se da de baja y se agrega la nueva. Por eso conviene que
  cada una tenga su IP fija.
- **Los costos:**
  - lo comercial es de la sucursal, uno para todas: el cobro mínimo, el redondeo y el papel; los márgenes (con sus tramos y sus
    curvas) también, salvo los de una impresora con sus propios consumibles, que puede tener los suyos (2026-11-08, [decisión
    2](#decisiones-para-el-dueño-control-print));
  - la tinta, la caja de mantenimiento, la luz y la depreciación son del modelo: las dos WF-6590 usan los cartuchos de los costos de
    la sucursal (se cambian en un solo lugar), y la L5590 trae los suyos;
  - la calibración es de cada impresora: la 1 la sigue guardando en los costos de la sucursal (así llega la de Control Print en la
    caja 2) y las demás en lo suyo; una WF-6590 nueva usa la de la 1 hasta que se le aplique la suya.

  Lo que sale de cada impresora se cobra con sus costos y sus márgenes: el mismo documento puede costar distinto en la L5590 ([decisión
  2](#decisiones-para-el-dueño-control-print), del dueño).
- **La L5590** llega con sus botellas T544 y lo que rinden según la ficha de Epson (la negra hasta 4,300 páginas, las de color hasta
  7,300), sin precios, sin el precio ni lo que dura su caja de mantenimiento, con 12 W y sin depreciación. **Mientras le falte el precio de una botella cobra como
  una WF-6590, nunca gratis, y no se calibra.** Sus precios se escriben en los costos de la Configuración, debajo de los cartuchos;
  con Control Print también se cambian aquí, porque allá no están. **Lo que reportó el dueño el 2026-12-09** (lo vio él en la tienda;
  falta ver el renglón del registro de la caja):
  - por SNMP contesta como las WF-6590: modelo, número de serie, contador, y el «st» de color más el de B/N da el total;
  - una hoja de prueba subió el contador exactamente 1;
  - sus niveles llegan como números en los consumibles 1 a 4;
  - **sí tiene caja de mantenimiento, la C9344** (lo corrigió el dueño el mismo día: antes había dicho que no la traía). Es el código que da
    el manual de usuario de la L5590 para Latinoamérica ([sus códigos](https://files.support.epson.com/docid/cpd6/cpd62501/source/printers/source/ink_functions/reference/et4810_l5590/ink_part_numbers_latin_l5590.html)), y la C12C934461 que lista la ficha es la misma pieza (en
    Epson EE. UU., la página de la C12C934461 lleva a la de la C9344). Según el mismo manual, la impresora deja de imprimir cuando la caja
    llega a su límite y la cambia el usuario; cada cuándo depende del uso, y Epson no dice cuántas caras dura. En el POS no se cobra
    hasta que se escriben su precio y cuántas caras dura en Configuración › Impresoras e impresiones › Costos, en el renglón «Caja de
    mantenimiento» de la L5590 (que mientras dice «falta su precio y cuántas caras dura: no se cobra»), y ahí solo cuenta cuando ya están
    los precios de sus botellas. Cómo sacar cuántas caras dura sin inventar un número: [la guía del fin de
    semana](pruebas-en-tienda.md#varias-impresoras-y-control-print-en-la-caja-principal), paso 3;
  - su cola tiene `RawOnly` en `False`. Eso deja que Windows guarde sus trabajos en EMF, pero que se puedan medir todavía no se ha visto:
    lo prueban el «EMF: sí» en el registro de la caja y la hoja de prueba en F2 con su precio (pasos 4 y 5 de «Medir lo que imprime la
    L5590» en `docs/pruebas-en-tienda.md`).
- **Cada PC dice qué impresora es cada cola** en **Configuración › Impresoras e impresiones › «Colas de esta PC»** (2026-12-09), en la
  ventana de Windows de esa caja y con «Configurar la impresora». Sin cerrar la caja y sin el Bloc de notas:
  - **La tabla** tiene cada cola de Windows de esa PC (menos la de los tickets), con lo que daba `Get-Printer`: su driver, su puerto y la
    dirección del puerto, si conserva los documentos impresos, si Windows la guarda en EMF o en RAW, cuántos documentos impresos tiene y
    lo que dice su agente. Los avisos de cada cola salen en rojo, como texto, en su renglón.
  - **Se elige con el teclado.** ↑ y ↓ cambian de cola. En «Es la impresora» se elige el número (o «No se vigila»). La barra espaciadora
    la hace la de los trámites. → abre el detalle de la cola y ← lo cierra.
  - **«Guardar las colas de esta PC»** escribe `caja.json` con cada llave una vez: la de los trámites en `ColaImpresion` y todas, con su
    número, en `ColasImpresion`. **La caja empieza a vigilarlas al momento, sin cerrarse.** Si una cola que se va a vigilar ya tiene
    documentos impresos, antes de guardar dice qué les pasa: los de las últimas 24 horas llegan a F2 y los demás se quitan sin subir.
    Escape con cambios avisa, y otra vez los deja como estaban.
  - **«Activar «Conservar documentos impresos»»** está en el detalle de la cola. Si Windows no lo deja con los derechos de la caja,
    ofrece «Hacerlo como administrador de Windows». Eso abre **la ventana de Windows** para escribir la contraseña de un administrador: nadie la escribe en el POS y
    no se guarda en ningún lado.
  - **«Borrar los N documentos impresos»** quita solo los ya impresos de una cola que no se vigila y que los junta. No aparece si la
    sucursal cobra con Control Print.
  - **Lo que se cambia** queda en el registro de la caja y en la bitácora, sin nombres de documentos.
  - **En la caja de prueba** solo se lee.

  **A mano, solo si la sección no está** (una caja de antes): en `caja.json`, con el número de la impresora:

  ```json
  "ColasImpresion": [
    { "Cola": "EPSON WF-6590 Series", "Impresora": 1 },
    { "Cola": "EPSON L5590 Series", "Impresora": 3 }
  ]
  ```

  - **Ya hay un renglón `"ColasImpresion": null`** (la caja lo escribe al guardar, casi siempre al final): se cambia ese renglón, no se
    agrega otro. Solo si no existe, se agrega antes de la `}` final.
  - **La coma:** casi siempre es el último ajuste y va sin coma. Una coma de más o de menos deja a la caja sin abrir («La caja no pudo
    abrir.»).
  - **Nunca dos:** gana el de abajo. La caja lo dice arriba, con el chip «caja.json con una llave repetida», y en Configuración › Acerca
    de.
  - **Para ver que lo tomó:** el registro de la caja (`%LocalAppData%\PapeleriaPos\registros\caja-AAAA-MM-DD.log`, de la cuenta de
    Windows con que se usa la caja) dice, por cada cola, «Agente de impresión:» y abajo «Vigilando «<cola>» (driver …, puerto …, conserva
    impresos: …, EMF: …).», con « (impresora N)» al final en las que vienen de `ColasImpresion`.

  El agente vigila todas a la vez y manda cada trabajo con su número. `"ColaImpresion": "<cola>"` sigue igual: una cola, de la impresora
  1 (la primera activa). **La caja 2 del piloto no cambia nada.** Un número que no existe en la sucursal, o el de una dada de baja, no
  pierde el trabajo: se anota en la primera, con una nota que se ve en su tarjeta de F2, y sale un aviso (una vez por caja y número) para
  corregirlo en «Colas de esta PC» de esa caja. Cada cola necesita lo de siempre: «Conservar documentos impresos», EMF y su puerto
  TCP/IP.
- **F2 y las tarjetas** dicen de qué impresora salió cada trabajo cuando la sucursal tiene más de una activa; con una sola (aunque
  haya otra de baja), como antes. Un lote nunca junta lo de dos impresoras ni lo de dos PC. Las de
  Control Print dicen su cola cuando lo que se ve viene de más de una. Las copias del panel se registran en la impresora donde se
  hicieron, y se cotiza con la impresora que se elija.
- **Los trámites** (la CURP y los demás) ofrecen primero todas las colas que vigila el agente de esa caja, en su orden: en cualquiera de
  ellas sus copias de más salen en F2 ([trámites](tramites.md)).
- **Los avisos** (la tinta, la impresora que no contesta, las hojas que faltaron) dicen de qué impresora cuando hay más de una; los de la
  L5590 hablan de su tinta («tinta negra baja»).
- **Los permisos, como antes:** las impresoras las ve quien abre «Impresoras e impresiones» y las cambia quien tiene «Configurar la
  impresora»; los costos, quien tiene «Ver costos, utilidad y margen» (cambiarlos pide además «Configurar la impresora»). Agregar,
  cambiar el nombre y dar de baja quedan en la bitácora.

**Lo que necesitaría el instalador** (#150; en esta vuelta no se cambia):

- lo que haría falta para cada cola de la PC (su número en `ColasImpresion`, «Conservar documentos impresos») ya está en la
  Configuración, en «Colas de esta PC» (2026-12-09); el instalador sigue escribiendo solo `ColaImpresion`;
- en la caja principal, dar de alta las impresoras con su IP y su modelo (o dejarlo a la Configuración);
- al actualizar no estorba: `CajaJson` solo escribe sus claves y deja las demás, así que `ColasImpresion` se queda.

## Las hojas en la charola

El primer aviso del «!» de arriba de la caja (2026-11-28; [los avisos](#los-avisos-de-arriba-de-la-caja)): las hojas se están acabando.

### Lo que dice cada impresora

| | WF-6590 (2) | L5590 |
|---|---|---|
| Charolas (ficha de Epson, papel normal) | Charola de 500 y alimentador trasero de 80 (más dos de 500 opcionales) | Una bandeja de 100 |
| ¿Dice cuántas hojas le quedan? | **No, por lo que se sabe.** Ni Control Print ni el módulo lo leyeron nunca, y no hay una caminata SNMP de la tienda que lo muestre | **No se sabe**: nunca se ha leído en la tienda |
| ¿Dice «sin papel»? | Probablemente: el error 0x06 del campo 0x02 del `@BDC ST2` (el protocolo de Epson que documenta gutenprint, `escputil`), y quizá `prtInputCurrentLevel` en 0 | Igual, por verificar |

La evidencia:

- **Los datos de Control Print** (`~/.cache/control-print-datos/2026-11-20`, 2,581 lecturas de la WF-6590 del 26 de septiembre al 20 de
  noviembre): solo guardó tinta, caja de mantenimiento, contadores y serie; `errores_json` vacío en todas. Su lector (hoy
  `PrinterStatusReader`) nunca pidió el papel: ni `prtInputTable` (1.3.6.1.2.1.43.8.2) ni el estado del ST2.
- **El módulo**: `diagnosticar-impresoras` y su «antes y después» ya caminan todo el Printer-MIB y leen el ST2 (y nombran
  `prtInputCurrentLevel` y `prtInputStatus`), pero todavía no se han corrido en la tienda: no hay ninguna lectura de las bandejas.
- **Lo público**: las de inyección de Epson tienen un sensor de «hay papel» y no de cuánto. En el Printer-MIB, `prtInputCurrentLevel` vale
  -3 («hay al menos una»), -2 («no se sabe») o 0; no se encontró ninguna Epson de inyección que dé un número de hojas. Tampoco el WSD
  (que solo sirve para encontrarla e imprimir) ni la página de estado de Web Config lo enseñan.

**Así que se calcula**, y lo que diga la impresora se usa si lo dice: el «sin papel» (urgente al momento) y, si alguna bandeja da un
número de verdad (`prtInputCurrentLevel` ≥ 0 con `prtInputMaxCapacity` > 0), ese número en lugar del calculado. El lector de la impresora
ya los pide en cada lectura completa (`PrinterStatus.EpsonError`, `Inputs` y `PaperOut`).

### El cálculo

- **Al llenar se anota** cuántas hojas se pusieron, en qué charola y de qué tamaño, con el teclado, desde el «!»: Alt+A, Enter en el aviso
  (o en «Anotar el papel de una impresora», que siempre está al final), las hojas o «La llené», y Enter. Lo que quedó es lo puesto más
  lo que se calculaba que tenía, sin pasar de lo que le cabe (`CalculoDelPapel.QuedaronAlLlenar`); con «La llené», lo que le cabe. Si la
  impresora dijo «sin papel», lo de antes cuenta como cero.
- **Se restan las hojas** de lo que salió de esa impresora desde el llenado: las de cada trabajo, solo la parte que salió si faltaron
  caras, y una por cara en las tarjetas «Copias o celular» (`CalculoDelPapel.HojasDe`). Cada trabajo va a la charola que tiene su tamaño
  según su último llenado (oficio al alimentador trasero, si ahí se puso oficio); lo demás, a la principal.
- **Se avisa antes** con lo que se imprime a cada hora en esa charola (los últimos 28 días, entre los días en que se imprimió):
  - **Atención** si lo que queda no alcanza para las próximas 2 horas, o si la hora pico (las horas que imprimen 1.5 veces el promedio:
    en la tienda, de 18:00 a 21:00) empieza en menos de 3 horas, hasta que termine (sin pasar de 6 horas). También con poco (el 5 % de lo
    que le cabe, al menos 10).
  - **Urgente** si no alcanza para la próxima media hora, quedan 5 o menos, o la impresora dice que no tiene papel.
  - **Informativo** («anota el próximo llenado») mientras la charola principal no tenga ningún llenado anotado: así empieza.
- El aviso dice la impresora y la charola («WF-6590 2 · Charola: quedan ~40 hojas») y hasta cuándo alcanza («De aquí a las 21:00, el
  final de la hora pico, se imprimen unas 120: llénala antes»). Se revisa con cada lectura de la impresora (cada 5 minutos), con cada
  trabajo que llega y al anotar un llenado, que lo quita al momento.

En el código: `PapelEnLaImpresora.cs` (las charolas de cada modelo, `LlenadoPapel` y `CalculoDelPapel`) y
`PapeleriaPos.Impresiones.Datos/PapelDeLasImpresoras.cs` (el estado de cada charola, los avisos y anotar). La API:
`GET /api/sucursales/{id}/impresoras/papel` y `POST /api/sucursales/{id}/impresoras/{número}/papel`. Las pruebas:
`PapelDeLasImpresorasTests` (el módulo) y `AvisosApiTests` (de punta a punta).

**Por revisar** (decidido sin el dueño, 2026-11-28): los umbrales (2 horas, 3 antes del pico, 1.5 veces el promedio, el 5 %), que «sin
papel» sin bandeja es de la charola principal, que el alimentador trasero lleve oficio de inicio, y si el llenado se puede detectar solo
(la impresora pasa de «sin papel» a lista) en lugar de anotarse. Lo que se verifica en la tienda está en
[pruebas en tienda](pruebas-en-tienda.md#varias-impresoras-y-control-print-en-la-caja-principal) (las acciones `sin papel`).

### Los avisos de arriba de la caja

El registro de los avisos es del POS, no del módulo (`PapeleriaPos.Nucleo/Avisos`, `IAvisos`; sobre la base, `RegistroAvisos`): cada
módulo pone y quita los suyos con su clave, y dice de quién es (el módulo, con su nombre y su icono en `ModulosDeAvisos`), el nivel, el
título y el texto, desde cuándo (la primera vez que se puso: ponerlo otra vez no lo mueve) y su acción, si la hay (la clave que entiende
la caja, el texto del botón y sus datos). Quitarlo lo deja en la base como historia. Las cajas los piden a la caja principal
(`GET /api/sucursales/{id}/avisos?cajaId=…`, cada 30 s y al abrir el menú). Ya tienen su lugar el inventario («no se ha contado nada») y el
piloto con eleventa; un módulo que la caja no conoce sale con su clave y el icono de alerta, y una acción que no conoce, sin botón. Es el
puerto genérico que reemplaza a Telegram para lo nuevo (en pausa): el módulo lo pide por `IPosParaImpresiones.PonerAvisoAsync` y
`QuitarAvisosAsync`, que no guardan (como `Avisar`).

En la caja (`AvisosArriba.razor`), entre «Configuración» y el punto verde: atenuado y sin cuenta si no hay nada que atender (los
informativos están en el menú, sin contarse); ámbar con su cuenta si hay algo de atención; rojo si hay algo urgente. Se abre al ponerse
encima, con un clic o con **Alt+A** desde cualquier lado sin una ventana encima (o ↓, Enter o Espacio en el «!»). En el menú, ↑ ↓ (dan la
vuelta), Inicio y Fin; Enter hace la acción; Esc lo cierra y regresa el cursor a donde estaba (al cuadro de captura, si de ahí se
abrió); Tab lo cierra y sigue. Cada aviso dice su módulo, «desde las 14:05» (o su día) y su título, su texto y su acción («Enter Anotar el
papel que pusiste»). Las pruebas: `AvisosArribaTests` (solo con el teclado) y el punto 27 de `CajaJs/prueba-caja.mjs` (Alt+A y las teclas
del menú en caja.js).

## Celular y copias sin registrar: las tarjetas «Copias o celular»

El dueño (2026-11-08) aprobó la recomendación de la [investigación del celular](#lo-que-control-print-nunca-tuvo-y-cómo-entraría): los
clientes imprimen desde **su** celular con las apps de Epson y el personal saca copias en el panel; nada de eso se registra, solo se mueve
el contador de la impresora. Ahora eso sale en F2 para cobrarse.

**Qué hace**

- **Cada impresora por su cuenta.** La caja principal lee su contador de caras (SNMP) y, en las Epson, cuántas a color y cuántas en B/N
  (el estado `@BDC ST2`). Lo que contó desde que empezó el día, menos lo registrado en ella (lo que salió de las PC según su agente y las
  copias del panel anotadas) y menos lo que ya está en sus tarjetas, es lo que nadie registró.
- **Una tarjeta por racha.** Mientras la impresora se mueve se lee cada 10 s, solo el contador; si no, a su paso de siempre («Leer la
  impresora cada»). Cuando lleva **60 s sin caras nuevas** (la pausa, se cambia por impresora) y pasa **medio minuto más** (lo que tarda
  en llegar lo que una PC mandó y su agente midió), sale **«Copias o celular · 5 caras (4 B/N, 1 color)»**, a la hora en que pasó (la
  lectura de la última cara; dice «entre las 10:31 y las 10:33» si se sabe). Dos tandas con una pausa entre ellas son dos tarjetas. Lo
  que salga mientras la impresora se lee a su paso de siempre (cada 5 minutos) se nota en esa lectura: la hora es la de la lectura.
- **Precio estimado:** Carta, papel normal y **5 % de tinta por cara** (la negra en B/N; cada tinta a color), con los costos de esa
  impresora y el mismo cálculo de todo (margen, mínimo, redondeo): lo mismo que unas copias del panel de esas caras. La tarjeta dice
  «Precio estimado» y su costo es el de lo que contó la impresora. La tinta por cara se cambia por impresora.
- **Lo que hace el cajero en F2** (con el teclado, como lo demás: Tab llega a sus botones, Enter guarda):
  - **cobrarla** como cualquier impresión (va en la línea «Impresiones»; en el piloto, IMP);
  - **«Partir o corregir»:** cuántas fueron copias del panel (salen como «Copias del panel», en su línea, registradas en esa caja) y
    cuántas se cobran como del celular, en B/N y a color; lo que sobre no se cobra («3 de 4 caras»). Nunca más de lo que contó;
  - **«Ya se cobró como copias»:** elige unas copias del panel de hoy; la tarjeta se junta con ellas (si se anotaron en otra impresora, se
    pasan a esta) y deja de estar por cobrar; su precio no cambia;
  - **«No vendida»** con su motivo (una hoja de prueba, un atasco), como cualquier impresión.
- **Las copias del panel se anotan igual que antes.** Si hay una tarjeta por cobrar en esa impresora, sus caras se toman de ella primero
  (se encoge o se quita al momento): no se cobra dos veces. Si se anotan antes de sacarlas, la tarjeta ya no sale.
- **Lo que llega tarde de una PC** (su agente lo midió después, o estaba sin red) encoge la tarjeta si sigue por cobrar, o la quita. Si ya
  se cobró, no se toca nada: la impresión de la PC dice en su nota «La impresora ya contó sus caras en «Copias o celular» de las 10:31…:
  revisa que no se cobre dos veces».
- **Nunca inventa caras:** si en su IP contesta otra serie (#155: esas lecturas ni se guardan), si el contador bajó (se cambió o se
  reinició) o si salta más de lo que una impresora puede imprimir en ese tiempo, se vuelve a contar desde esa lectura, sin tarjeta. Al
  cambiar la IP de una impresora, al darla de alta otra vez o al ponerle las tarjetas, se cuenta desde ahí. Lo de antes de la primera
  lectura con esto instalado tampoco es tarjeta.
- **En la Configuración** (Impresoras e impresiones, en cada impresora): ponerlas o quitarlas, la tinta por cara (B/N y color) y la
  pausa que cierra una tarjeta; y lo del día: ««Copias o celular» hoy: 12 caras en tarjetas (8 cobradas, 2 por cobrar y 2 no vendidas)»,
  junto a lo que contó la impresora y lo registrado (desde las PC y en copias).

**Las copias del panel, contadas por la impresora (2026-11-28)**

El dueño: «solo la detección de copias, para poder agregarlas al ticket similar a una impresión». La medición del 2026-11-28 en la WF-6590
de la matriz (su revisión está fuera del repositorio: son datos de la tienda) encontró que su tabla de caras **por función**
(`1248.1.2.2.27.6.1`, privada de Epson) separa las copiadas de las impresas, y que sus filas suman exacto el contador de caras.

- **Se lee con el contador** (en cada lectura y cada 10 s mientras se mueve): las caras copiadas y cuántas a color, y las hojas que ha
  tomado cada entrada de papel. Solo valen si las cuatro filas suman el contador (y las de color, el color del ST2); si no cuadran (otro
  firmware, otra impresora), todo sigue como antes, con el contador solo.
- **Dos cuentas en lugar de una.** Las copias, contra las registradas a mano: lo de más sale en F2 como **«Copias del panel · 3 caras
  (B/N)»**, por cobrar, y se cobra en la línea **«Copias»** (en el piloto, COP), como las registradas. Lo impreso (el total menos las
  copias), contra lo de las PC: lo que sobra sigue en su tarjeta, ahora **«Celular o sin registrar»**, porque ya no lleva copias.
- **Sin esperar a nadie:** ninguna PC manda copias, así que salen en cuanto pasa la pausa (60 s sin caras nuevas), sin el medio minuto
  más que espera lo de las PC.
- **El mismo precio estimado** que las tarjetas: carta, papel normal y la tinta por cara de la impresora.
- **El papel:** la charola de 500 casi nunca cambia de papel, pero en el alimentador trasero entra de todo (oficio, fotográfico, opalina,
  vinil; el dueño). Si en esas horas el alimentador trasero tomó hojas, la tarjeta dice «Salieron del alimentador trasero: revisa el
  papel (el precio es de carta, papel normal)».
- **Las registradas a mano** (el botón «Copias del panel» de F2) encogen las que contó la impresora, como encogían las tarjetas: no se
  cobran dos veces.
- **Con Control Print** (la caja 2 del piloto) también salen: las copias del panel no las registra nadie. Lo impreso sigue sin tarjeta en
  las impresoras que comparte con él.
- **Lo que falta** (por medir un fin de semana, con la guía «medir-grupos-de-copias», fuera del repositorio): dos clientes seguidos en la hora pico
  salen en la misma tarjeta si no hay una pausa entre ellos. La idea es que el contador del escáner los separe.

**Cuáles las tienen**

- **Las WF-6590: puestas** (su contador y su color/B/N se vieron en la tienda con Control Print). **La L5590: quitadas** hasta confirmar su
  contador en la tienda.
- **Con Control Print en la caja principal (la caja 2 del piloto), solo donde el POS sabe todo lo registrado:** lo que imprime la caja
  principal lo registra Control Print, y aquí saldría como «sin registrar». Por eso **no se ponen en las impresoras que comparte con
  Control Print** (las que usan los cartuchos de la sucursal: las dos WF-6590, aunque estén puestas; la Configuración lo dice y no deja
  ponerlas). La L5590 no está en Control Print: **se ponen solo si todas las PC que imprimen en ella tienen el agente del POS** con su cola
  en `ColasImpresion`; hoy la caja principal no lo tiene, así que **en el piloto ninguna impresora las tiene todavía**. Al quitar Control
  Print (o con el agente del POS en cada PC que imprime), las WF-6590 las tienen solas.

**Lo que no puede saber**

- **El tamaño del papel:** se toma Carta. Si fue oficio, el cajero anota esas copias en oficio con «Copias del panel»: sus caras se toman
  de la tarjeta.
- **La tinta real:** se estima un 5 % por cara; una foto a página completa lleva mucho más.
- **Si fue el celular o una copia:** el contador no lo dice. Lo dice el cajero al partirla. Con IPP (Get-Jobs) se sabría solo lo que entra
  por IPP, y solo si la prueba de la tienda sale bien ([investigación](#lo-que-control-print-nunca-tuvo-y-cómo-entraría)).
- **Dos clientes muy seguidos** salen en la misma tarjeta (menos de 60 s entre uno y otro): se parte.
- **El dúplex:** cada cara cuenta; el papel se estima a una cara por hoja.
- **Escaneos:** no mueven el contador; se cobran a mano.

## La bitácora de copias y de lo impreso sin PC (paso 1)

Viene de la propuesta [cuenta-de-copias](propuestas/cuenta-de-copias.md). En hora pico la impresora no se detiene, y las tarjetas «Copias del
panel» juntan clientes. Además de lo aprobado en la propuesta, el dueño decidió el 2026-12-01:

- **«Rastreo de copias» es una opción de cada sucursal,** apagada al llegar. La idea era empezar por la sucursal 2 (una impresora, sin picos),
  pero la bitácora compara con lo cobrado **en el POS**. En la sucursal 2 el POS solo lee (no escribe) y todo se cobra en eleventa, así que
  ahí no hay copias cobradas que comparar: medir en la sucursal 2 necesita que el POS cobre ahí (la primera escritura real, decisión del dueño).
  Si no, se empieza en la matriz cuando el POS cobre ahí. Un día sin ventas del POS, la bitácora lo dice («Esta sucursal no cobró en el POS ese
  día: no hay copias cobradas que comparar») en vez de enseñar todo como «posible sin cobrar».
- **Nada fijo:** qué productos son copias, sus precios y los rápidos son de cada sucursal. Una sucursal nueva empieza apagada y vacía.
- **Copias por pieza:** en la sucursal donde se mida, Alt+1 apunta a un producto «Copia» por pieza. El cajero escribe cuántas copias sacó y Alt+1; a
  eleventa sigue llegando como COP por el monto.
- La Epson no tiene códigos por usuario, y una impresora por cajero no sirve en hora pico. Por eso, en la matriz se cuadra con el informe por
  tienda y por hora, sin saber quién sacó cada copia.

**Qué hace este paso.** Solo muestra: no toca el inventario, los costos ni las tarjetas.

- **Configuración › Venta y cobro › Rastreo de copias.** La casilla «Armar la bitácora de copias en esta sucursal» y los productos que son
  copias (hasta 10, del catálogo). Lo cambia quien tiene «Configuración de la tienda» y queda en la bitácora.
  Los productos de copias van por pieza: uno a granel por monto (como COP en eleventa) contaría el monto entre su precio, no copias.
- **Reportes › Impresiones por período**, sección «Bitácora de copias», y su hoja en el Excel. Por día y por hora, para toda la sucursal
  (`BitacoraDeCopias`, `BitacoraDeCopiasDelPeriodo`):

  | Columna | Qué es |
  |---|---|
  | Contó la impresora | Lo que contaron sus impresoras, caras |
  | Caras copiadas | De eso, las copias del panel (y cuántas a color), según la tabla por función (#243) |
  | Impreso, desde las PC, impreso sin PC | Lo contado menos las copias, lo que mandaron los agentes (lo que contó la impresora de cada trabajo, si se sabe) y la diferencia |
  | Copias cobradas | Piezas: las ventas de los productos de copias, menos lo devuelto, a la hora del cobro, y las copias de F2 cobradas, a la hora en que salieron |
  | Tarjetas cobradas | Caras de las tarjetas del contador cobradas. La columna vive mientras haya tarjetas: se va con ellas en el paso 2 |
  | Servicios | Los productos de tipo servicio vendidos, sin los de copias ni los de por monto |
  | Por monto | Los productos que se cobran por importe (en el piloto, IMP o COP vendidos a mano, sin las líneas que arma F2): no dicen cuántas copias fueron |
  | Cobraban | Quién vendió en esa hora y, con «(en turno)», quien solo tenía el turno abierto. No dice quién sacó las copias |

  También trae lo cobrado por producto, por servicio y por cajero (solo lo cobrado: la impresora no sabe quién la usó).
- **El corte del día** trae un renglón de toda la tienda (no de esa caja): «En toda la tienda hoy, hasta ahora: caras copiadas N · copias
  cobradas M · impreso sin PC K caras», con el aviso de «no cobra en el POS» y las notas del día si las hay. No se guarda al cerrar el día: el de
  un día pasado se calcula al verlo, con lo que la base tiene hoy, y dice «(calculado ahora)».

**Reglas.**

- **Caras contra piezas:** lo contado son caras (una copia a doble cara cuenta 2) y lo cobrado son piezas (se cobra 1).
- **Sin dato, no cero:** una impresora que no separa las copias (sin la tabla por función, o si no cuadra) deja «sin dato» en esa hora. Lo
  mismo el color de las copias si no se sabe. Su total contado sí cuenta.
- **Una impresora que dio la tabla por función** alguna vez solo cuenta entre sus lecturas con la tabla (como las tarjetas del contador): una
  lectura que llegó sin ella no deja la hora ni el día sin dato.
- **Lo contado entre dos lecturas** va a la hora de la segunda. Si entre ellas pasaron más de 70 minutos, esa hora lo dice: «Incluye lo de las
  9:10 a las 11:40, sin lectura»; las horas de en medio con cobros dicen que lo suyo cayó en la siguiente, y una hora con cobros en la que no se
  leyó ninguna impresora lo dice también.
- **Nunca inventa:** con otra serie, un contador que bajó o un salto imposible, ese tramo no se cuenta, la hora lo dice y sus copias quedan
  «sin dato» (no en cero).
- **Lo que no se pudo contar no se estima** (revisión del #300): una hora sin lectura o con un tramo que no se contó, y el día que la tiene, no
  tienen «posible sin cobrar», no se marcan «Fuera de lo normal» y no entran a lo normal. Lo dicen en sus notas.
- **Lo que mandaron las PC** es lo que contó la impresora de cada trabajo; si no se sabe, sus caras solo si salió (uno cancelado no cuenta).
- **Impreso sin PC nunca es negativo:** si una hora da menos, es 0 con la nota «La impresora contó N menos de lo que mandaron las PC en esta
  hora». El total del día lo absorbe.
- **Solo las ventas del POS:** lo cobrado en una caja de eleventa no llega aquí.

**Para leerla** (el dueño, 2026-12-01; detalle en [la propuesta](propuestas/cuenta-de-copias.md#para-leerla-el-dueño-2026-12-01)):

- «Cómo leer esta tabla», plegada en el reporte y en la hoja «Cómo leer la bitácora» del Excel: los tres casos y los cuidados
  (`TextosDeLaBitacora`).
- «Posible sin cobrar (aprox.)», por hora y por día: las caras copiadas menos las caras de lo cobrado. Las de F2 llevan sus caras; una pieza
  de un producto cuenta una cara. Si no se puede estimar, dice por qué. Un negativo (se cobró más de lo contado) lo dice en sus notas. Al lado,
  quién vendió y quién tenía el turno («Cobraban»: no dice quién sacó las copias; un turno de más de un día solo si vendió).
- Lo normal, de los 28 días de antes (con al menos 7 días que se pudieron estimar y con copias; si no, «todavía sin historial (N de 7 días…)»).
  Lo que pasa de ahí: «Fuera de lo normal: …».

**Lo que sigue (paso 2, otro PR, cuando el dueño lo confirme):**

- apagar las tarjetas en las impresoras de la matriz (el interruptor ya existe);
- el costo de lo «sin trabajo» por el contador;
- la salida «Papel del contador» por día e impresora. El día en que se actualice, las tarjetas que queden por cobrar todavía descuentan su
  carta: ese día «Papel del contador» empieza al día siguiente, o resta las caras de esas tarjetas, para no duplicar.

## Dónde vive el código

El dueño pidió (2026-10-14) separar el núcleo de Control Print, sin retirarlo, para seguir trabajando su lógica sin
afectar el resto del POS. Desde el 2026-10-15 vive aparte, en `src/Impresiones`, con sus pruebas en `tests/Impresiones`:
el POS lo usa por un puerto (lo que el módulo le pide: la hora, las cajas, el horario y a quién avisar) y por una fachada
(lo que la venta hace con las impresiones), y sus tablas siguen en la base del POS. Los proyectos, sus límites, sus
pruebas y cómo cambiar su esquema: su [README](../src/Impresiones/README.md).

## Transición

**Terminada: Control Print ya se desinstaló** (el dueño, 2026-11-30). Los márgenes y costos de las impresiones ya estaban configurados y
probados en el POS (2026-11-29), y el servicio de la tienda nunca se configuró con Control Print: en la tienda, la parte de Control Print
del POS no hace nada. **No se corre `importar-control-print`:** pisaría esa configuración. De él solo se trae su historial, para consultar
(`importar-historial-control-print`).

Lo que se había decidido (el dueño, 2026-11-08): Control Print seguía en uso hasta que el POS lo reemplazara en la matriz, y se
desinstalaba por completo en la segunda fase del piloto, cuando el POS se instalara en la caja principal. Lo de abajo sobre Control Print
queda como historia.

## Reemplazar a Control Print en la caja principal

El dueño (2026-11-01): «en cuanto el apartado de Control Print del POS funcione, se desinstalará de la caja principal». Hasta
entonces **el POS solo lee a Control Print** (2026-10-25, confirmado el 2026-10-29): nunca le escribe ni marca nada como cobrado,
y en la caja principal no se instala nada sin el visto bueno del dueño. Aquí está el camino con lo que se sabe hoy
(2026-11-03), sacado del código y de los documentos de Control Print 1.12; los datos reales del sábado lo afinan.

### Lo que hace Control Print cada día, y lo que ya hace el módulo

| En el día | Control Print 1.12 (en PRINCIPAL, modo Servidor) | El módulo del POS hoy |
|---|---|---|
| Medir cada impresión | Vigila las colas de la WF-6590 de cada PC, mide la tinta de cada página a 300 dpi y guarda una miniatura | Igual: el agente de cada caja. Hasta hoy, una cola y una impresora; desde esta vuelta, [varias](#varias-impresoras) |
| Ponerle precio | Tinta, papel, caja de mantenimiento, luz, depreciación y extras, con margen por tramos, mínimo de $2 y pesos cerrados | El mismo cálculo; los costos se cambian en Configuración › Impresoras e impresiones |
| Avisar que se imprimió | Una notificación de Windows con el precio | El chip «Impresiones por cobrar» arriba y F2; sin notificación |
| La cola por cobrar | Tarjetas con miniatura, número, título, resumen y chips, en lotes («Cobrar 3 · $25») | F2, con las mismas tarjetas y lotes |
| Cobrar | «Cobrado» en Control Print y, aparte, IMP a mano en eleventa | En la misma venta: en el piloto llega a eleventa como IMP o COP, sin escribirlo |
| Precio especial | Con el nombre del cliente (Ctrl+E) y su propio margen | No hay: vuelve con los clientes registrados, después del piloto ([Recomendaciones](plan.md#recomendaciones)) |
| Otro precio | El administrador lo escribe | **Ctrl+E en F2** (2026-11-29), con «Cambiar un precio en la venta» en el nivel de cada quien, también para un lote; nunca debajo del costo ([propuesta](propuestas/cambiar-precio-de-una-impresion.md)) |
| No vendida | Con motivo | Igual |
| Atasco o cancelación | El contador dice cuántas caras salieron; «cobrar lo que salió» | Igual |
| Nombrar y buscar | Etiqueta («Juan, tarea»), búsqueda, otro día, «No vendidas», «Especiales» | F2 solo enseña lo que falta cobrar; lo de un día, en la Configuración |
| Copias del panel | «Cobrar copias» (Ctrl+K), con lo que contó la impresora contra lo registrado | Igual (F2 › Copias del panel; el contador, en la Configuración) |
| Cotizar | Un PDF arrastrado o con «Elegir PDF…» (Ctrl+Q), guardar la cotización 15 días y «Cobrar lo cotizado» | Un PDF elegido (Ctrl+Q, en la caja de Windows), con el precio de lo medido mientras mide; se guarda sola 15 días y su impresión se liga sola en F2, con lo cotizado ([abajo](#cotizar-por-qué-daba-menos-que-imprimir)). Desde el 2026-11-29, el papel de la lista de la Configuración y «Opciones del driver…» (las Preferencias de impresión de Epson; [propuesta](propuestas/cotizar-con-el-driver.md)) |
| La impresora | Niveles, contador, caja de mantenimiento, calibración y avisos de consumibles | Igual; desde esta vuelta, de cada impresora. La calibración ya no se topa en ×2.5 con datos confiables ([abajo](#la-calibración-sin-el-tope-de-25)) |
| Reportes | Ventas, costo y ganancia por periodo, por usuario y PC, especiales y no vendidas, en Excel | Reportes › «Impresiones por período» (2026-11-20): por día, quien atendió, PC, impresora y tipo, las no vendidas por motivo y las hojas que faltaron, en Excel ([abajo](#los-reportes-de-impresiones)); los especiales, cuando haya precio especial |
| Usuarios, respaldos y red | Los suyos (administrador, empleado, invitado), respaldo diario, PC conectadas | Los del POS |

### La calibración sin el tope de 2.5

Control Print corrige el costo de cada tinta con lo que bajó el cartucho contra lo que estimó el modelo (`Calibrator`), pero nunca
más de ×2.5 ni menos de ×0.4. Con los datos de la tienda (2026-11-20: 2,581 lecturas, más de un cartucho por tinta), el cian bajó ×4.0 y
el magenta ×3.1, y con el tope se cobraban de menos (unos $4,700 en ocho semanas, el 11 % del precio). **El dueño (2026-11-20):
«cámbialo».** Desde entonces el módulo usa:

- con pocos datos (preliminar, de 3 a 10 puntos): el tope de Control Print, de ×0.4 a ×2.5;
- con datos confiables (10 puntos o más): el factor medido, solo limitado de ×0.2 a ×6 contra una lectura absurda.

El factor sigue entrando poco a poco: pesa completo a los 20 puntos. Control Print no cambia: ya no se desarrolla. Lo que falta revisar: el
negro sale en ×0.53, como si la impresora armara el negro de un documento a color con tinta de color. Si es así, el modelo reparte mal la
tinta entre colores, aunque el total con la calibración ya sale bien.

### El papel: por omisión y el de cada impresión (2026-11-29)

El dueño: «un botón rápido de agregar papel» en cada impresión («si detectó cartulina pero no fue así, rápidamente elijo el papel
correcto») y «un papel por defecto en configuración, ese papel se elige si no se especifica o no está configurado».

- **El papel por omisión:** en Configuración › Impresoras e impresiones, la tabla de los papeles trae la columna «Por omisión»: «Usar»
  elige ese papel; otro clic lo quita. Con él se cobra una impresión que no dice su papel, que trae un tipo que no se conoce o un papel que
  no está en la lista (un oficio cartulina, por ejemplo); el cálculo lo dice en sus avisos. Sin elegir uno, todo sigue como antes. Va en
  los costos de la sucursal (y a la bitácora, sin montos). Con Control Print en la caja 2 los costos vienen de allá: ahí no se elige.
- **El papel de una impresión, en F2** (2026-11-29; del inventario desde el 2026-11-30, el dueño: «debería poder seleccionarse un papel del
  inventario»): con el cursor en la tarjeta, **P** (o su botón «Papel») abre los papeles del inventario, los productos de los departamentos
  que empiezan con «Papel», con su precio por hoja. **Sin departamento de papel todavía** (el dueño, 2026-12-02: «limitar la tecla P»), solo
  ofrece los papeles de la Configuración de esa impresora que tienen su producto del inventario, nunca todo el catálogo; si ninguno lo tiene, lo
  dice y el cursor queda en «Volver» (Esc o Enter regresan). El servicio rechaza otro producto aunque llegue por la API. Enter cambia el papel:
  - **la tinta no cambia** (el dueño, 2026-11-30: «se debe tomar la tinta medida»): la puso la impresora con el tipo de papel del driver, que
    se queda en la impresión;
  - el papel cuesta lo de la hoja de ese producto (su último costo; si no se sabe, su precio) y se cobra a su precio de menudeo por hoja; lo
    demás lleva el margen de la impresión, su redondeo y el cobro mínimo;
  - al cobrar, baja ese producto del inventario (antes, el del papel de la Configuración);
  - la tarjeta dice el papel elegido, y su nota «Papel cambiado en F2 (antes: Carta · Cartulina)».

  Esc regresa sin cambiar nada. Si ya estaba en el ticket, el ticket se pone al día. No se cambia lo cotizado, lo de «solo lo que salió», lo
  ya cobrado, lo marcado como servicio ni lo que tiene el precio cambiado. Cotizar sí elige el tipo de papel, porque ahí se simula lo que el
  driver mandaría.
- **El papel por omisión no cambia la tinta** (2026-11-30): cuando se cobra con él, solo cambia el papel que se cobra; la tinta es la del tipo
  que mandó el driver.
- **Doble clic en una tarjeta de F2** la agrega al ticket. Desde el 2026-12-07 (el dueño: recién impresa no entraba) solo entra esa
  tarjeta, con lo que ya iba en el ticket, y F2 sigue abierto: la tarjeta dice «En el ticket» y abajo sale «… ya está en el ticket». Lo
  elegido con Espacio se queda elegido y fuera, y Enter lo agrega después (y cierra, como siempre). Un servicio con su producto entra
  completo. No se rechaza porque la lista cambió al abrir si la tarjeta, como se veía al darle el doble clic, sigue igual en la lista
  confirmada; si cambió de precio lo dice con el de ahora y el siguiente doble clic la agrega; si ya no está o no se pudo confirmar, no
  entra. Solo cuenta si los dos clics cayeron en la misma tarjeta (una nueva que llega arriba recorre la lista).
- **Un clic en una tarjeta de F2 la señala** (2026-12-07): el cursor queda en ella, como con ↑ ↓, y no la elige. → o la flecha de la
  tarjeta abren su desglose (Esc o ← lo regresan) y S, Enter y Espacio son para ella. Eligen Espacio y la palomita de la tarjeta. Con
  nada elegido fuera de lo que ya va en el ticket, «Agregar al ticket» agrega la señalada y «Servicio» la marca, como Enter y S.
- **Su desglose:** la flecha de la tarjeta (o → con el cursor en ella) desliza sobre toda la tarjeta su ficha (2026-12-02: antes se
  desplegaba abajo, apretada): cuánto sale cada hoja (el total entre sus hojas), cada cara y cada copia, y el desglose de Control Print;
  ← (o la flecha) la regresa. El precio por hoja es el promedio: cada página lleva su tinta. Ver «El desglose de una impresión». Las listas de papel de F2 y Cotizar dicen lo que se cobra por la hoja de cada
  papel («Carta · Cartulina · $22.50 la hoja»), si tiene margen propio o el del papel general.
- **Al elegir el producto de un papel se precarga su costo** (el dueño, 2026-11-30): su costo promedio en la sucursal o, sin existencia, su
  último costo de compra, por hoja, llena el precio del paquete (con sus hojas; sin ellas, 500). Luego, como antes, su precio de venta da el
  margen. La Configuración dice qué tomó («Se tomó su costo promedio de «Hoja bond»: $0.16 la hoja ($80.00 el paquete de 500).»). El costo
  solo lo da el servicio a quien tiene «Ver costos, utilidad y margen».
- **Elegir el producto de un papel** (la misma tabla, sin un departamento de papel): «Elegir» pone el cursor en el cuadro para buscar;
  Enter elige el primero que encontró y Esc cancela.

### La calibración escrita a mano

El dueño (2026-11-28): para no esperar a que el POS junte sus propios datos (al menos 10 puntos por tinta), la calibración de cada impresora
también se escribe a mano: Configuración › Impresoras e impresiones › Calibración de la tinta › «Escribir a mano». Lleva la corrección de
cada tinta (1 es sin corregir; de 0.2 a 6, lo mismo que se permite con datos confiables) y, si tiene, las caras por caja de mantenimiento.
Se guarda como «Aplicar» (la 1, con los cartuchos de la sucursal, en los costos de la sucursal; las demás en lo suyo).
Las caras por caja, escritas o medidas, en una impresora con sus propios consumibles (la L5590) van a su caja de Costos y solo
cuando su caja ya está ahí: lo último que se escribe, en Costos o aquí, es lo que se ve y lo que se cobra (revisión de #404). La medición
sigue igual: lo que mide el POS es la tinta real contra la del cálculo sin corregir, así que después se puede aplicar encima. Solo con
«Configurar la impresora»; lo que se puso va a la bitácora. Con Control Print en la caja 2, la 1 se sigue calibrando allá.

Lo que midió Control Print en su WF-6590 (sus datos del 2026-11-20, de 137 a 140 puntos por tinta, «confiable»): negro 0.529, cian 3.995,
magenta 3.108, amarillo 1.684 (Control Print usaba 2.5 en el cian y el magenta por su tope) y 35,878 caras por caja de mantenimiento. Solo
valen para esa impresora: en la otra WF-6590 sirven de punto de partida (sin calibración propia ya usa la de la sucursal); en la L5590, no.

### Los reportes de impresiones

Lo que daba el reporte de Control Print (2026-11-20), en Reportes, junto a «Ventas por período» y con el mismo acomodo: los días de
un toque (hoy, ayer, esta semana, este mes, el mes pasado) o de una fecha a otra, y ← → para los de antes o después. Para quien
tiene «Ver reportes de ventas»; el costo, la utilidad y la pérdida, solo con «Ver costos, utilidad y margen».

- **Arriba, los totales:** impresiones, caras (y cuántas a color), lo cobrado, lo que sigue por cobrar, las no vendidas y, con el
  permiso, la utilidad (lo cobrado menos el costo de lo cobrado) y la pérdida (el costo de las no vendidas).
- **Las tablas:** por tipo (desde las PC, copias del panel, «Copias o celular» del contador), por quién atendió, por PC, por
  impresora (si hay más de una), las no vendidas por motivo, las hojas que faltaron (cuántas caras salieron de cuántas, y si se
  cobró solo lo que salió) y cada día. Cada grupo, del que más cobró al que menos.
- **Cómo cuenta:** por el día en que se imprimió, aunque se cobre otro día. Las copias de un trámite van con su producto y no
  llevan precio; su costo sí cuenta.
- **Exportar a Excel:** una hoja por tabla y otra con cada impresión de esos días (sin la miniatura), hasta 60,000.
- **En el piloto,** solo lo que se imprimió desde la caja 2, y lo dice: lo de la principal sigue en Control Print.

### F2 con muchas por cobrar (2026-12-02)

El dueño: con unas 150 por cobrar (las que se cobraron en eleventa), F2 tardaba unos 2 s en abrir y «no vendida», un segundo. En el
servicio, todo es rápido: la lista de 150 sale en unos 15 ms y «no vendida» en menos de 15 ms. Lo pesado era lo que recibía la pantalla:

- **La miniatura chica en la tarjeta:** la tarjeta la enseña a 46×60 px, pero llevaba la del agente completa (hasta 320 px, en PNG)
  dos veces, en la imagen y en `data-foto`. Ahora lleva una JPEG de 120 px (unos KB); la completa sigue para el vistazo (Ctrl+Espacio)
  y para verla en grande con el mouse, que caja.js pide a la venta (`FotoGrande`) solo entonces.
- **«No vendida» quita la tarjeta al momento**, sin volver a leer toda la lista. Si cambió algo más, la vigilancia de cada 5 s lo trae.
  El cursor pasa a la tarjeta de al lado (la siguiente; si era la última, la de antes; si ya no hay, la barra para buscar o «Cotizar»), y
  una lectura que salió antes no la vuelve a traer. Si la caja principal no la acepta, se queda y lo dice.
- **Si la miniatura no se puede achicar** (una imagen dañada, sin memoria), la tarjeta lleva la que llegó: nunca tumba F2 ni la venta.
- **Por medir en la tienda:** cuánto tarda ahora en la PC de la caja (con Windows y WebView2). Aquí F2 abre en 20–50 ms con 150.

### El nombre de las impresiones en eleventa (2026-12-02)

En el piloto la línea iba a eleventa como «Impresiones de PRINCIPAL», con la PC de cada impresión. Ahora va con el nombre de su producto
(IMP o COP), como la cobra la tienda; el ticket dice «Impresiones». Solo una venta vieja con números de Control Print («#1234») lleva
todavía los suyos; Control Print ya se desinstaló. Las que ya esperaban con el nombre de antes también van con el del producto.

### El desglose de una impresión (2026-12-02)

El dueño: «el desglose de una impresión no incluye el mismo que el de Control Print». Ahora la ficha de → trae lo que Control Print mostraba
al elegir un trabajo:

- **Sin «Ver costos, utilidad y margen»:** solo lo que se cobra, su precio y por hoja, cara y copia (el dueño, 2026-12-02); la ficha ni
  pide el desglose.
- **Con el permiso** (lo revisa la API): con qué salió («Calidad normal · Papel normal · Carta · Dúplex · 3 hojas»; con P, el papel del
  inventario), cómo se midió («Cobertura medida página por página» o «Estimado por número de páginas»), y cada tinta (con sus in² y la calibración), el papel, la caja de mantenimiento,
  la luz, los extras, la depreciación, el costo con el factor de tinta, la ganancia con su margen (o su curva o tramo) y el precio (redondeado,
  cobro mínimo, mínimo por página, cambiado a mano, lo cotizado…), y los avisos del cálculo.
- **Lo guardado manda:** cada grupo (tinta, papel, lo demás), el costo y el precio son los de la impresión (con su papel cambiado o solo lo
  que salió). El cálculo con los costos de hoy solo reparte cada grupo entre sus renglones; si no se puede volver a calcular (las del
  contador), van los grupos.
- No viene en la lista de F2 (pesaría con 150 por cobrar): se pide al abrir la ficha (`GET api/impresiones/{id}/desglose`) y se guarda
  mientras F2 esté abierto; si cambia su precio o su papel (P, Ctrl+E, S, solo lo que salió, o lo trae la vigilancia de otra caja), la
  ficha abierta pide el nuevo y mientras tanto enseña el último.
- **Revisión del PR #311:** la ficha lleva el precio de la impresión para todos (tapa el de la tarjeta) y «Revisar hojas»; Esc con la
  ficha abierta solo la regresa (F2 se queda); los renglones van en centavos y suman exacto el costo (lo que falta del redondeo, en el
  mayor); la ganancia no dice su margen si el precio no salió de él (a mano, servicio, lo cotizado, un mínimo); y la ficha dice que el
  reparto, la calibración y el factor de tinta son con los costos de hoy. Con la ficha abierta, Espacio, Enter, S, P y Ctrl+E siguen
  actuando sobre la tarjeta.
- **Seguimiento del #311:** lo de menos de un centavo (la luz de un trabajo corto) no sale; si pedir el desglose falla, el error se queda
  hasta la respuesta nueva y no se vuelve a pedir con cada relectura (solo al abrir la ficha otra vez o si cambia su precio o papel).

### Lo que falta o no funciona

- **Cotizar** («no funciona en lo absoluto», el dueño). Cómo está cada falla de Control Print en el módulo:
  - acepta un PDF arrastrado o con «Elegir PDF…» → el módulo lo elige con su botón; arrastrar no está probado en la caja;
  - rechaza los PDF con `IsPasswordProtected` aunque abran sin contraseña → **el módulo ya no** (revisión de #155): lo que abre sin
    clave se mide; un PDF muy grande se dibuja a menos dpi y una página dañada lo dice (falta probarlo en Windows);
  - en una PC Conectada la ventana truena por un 404 → no aplica (la caja dice el error del servicio); se revisa en Windows;
  - se cierra al cambiar la sesión → por revisar en la caja (Ctrl+U con Cotizar abierto);
  - no da precio hasta medir todas las páginas → **el módulo ya sí** (2026-11-08): «Precio de lo medido (N de M páginas)» mientras
    sigue, y el final al terminar;
  - «Cobrar lo cotizado» casi nunca aparece → **el módulo guarda cada cotización** (sola, 15 días) y liga su impresión por el nombre y
    las páginas con tolerancia; F2 dice «Cotizado $X» y, si salió igual, cobra lo cotizado
    ([abajo](#cotizar-por-qué-daba-menos-que-imprimir));
  - **cotizaba menos que lo que se cobraba al imprimirlo** (el dueño, 2026-11-08) → las causas y lo que se corrigió, [abajo](#cotizar-por-qué-daba-menos-que-imprimir);
    falta medirlo en la tienda ([la guía](pruebas-en-tienda.md#cotizar-contra-imprimir)).
  - Falta en la caja: arrastrar el PDF, y «Ctrl+U con Cotizar abierto».
- **Los costos, solo con permiso:** hecho en el servicio para F2, las tarjetas de Control Print, cotizar, el desglose del día y el
  editor (#151) y los reportes de impresiones (2026-11-20). Falta cuidarlo en lo nuevo: el aviso al imprimir.
- **Lo de cada día que el módulo no tiene:** el aviso al imprimir (los reportes de impresiones ya están, 2026-11-20); después, porque casi no se usan (datos de Control Print, 2026-11-20): precio especial con nombre, otro precio con
  permiso, etiqueta y búsqueda, y otros días en F2. Guardar cotizaciones ya está (2026-11-08).
- **El detector de documentos comunes, el celular y las copias del panel sin registrar:** Control Print nunca los tuvo; van
  [abajo](#lo-que-control-print-nunca-tuvo-y-cómo-entraría).
- **Varias impresoras:** las dos WF-6590 y la L5590, en esta vuelta. De la L5590 falta revisar en la tienda su renglón en el
  registro de la caja, si sus trabajos se pueden medir (EMF) y si su página de estado da el nivel de su caja de mantenimiento (la tiene:
  la C9344); lo que contesta por SNMP ya lo vio el dueño el 2026-12-09 ([arriba](#varias-impresoras)).
- **Los avisos de hojas faltantes en la PC que imprimió:** hoy van a los avisos del dueño (en pausa con Telegram); la caja que
  imprimió no se entera. Desde el 2026-11-28 hay dónde: el «!» de arriba ([los avisos](#los-avisos-de-arriba-de-la-caja)) con un
  aviso solo para esa caja (`CajaId`); falta pasarlos ahí.
- **Datos personales en las miniaturas:** las de los trámites ya no se guardan (#152); faltan las de los pedidos («P-…») y la base
  de Control Print, que tiene la miniatura de todo lo que imprimió (CURP incluidas) y se queda al desinstalarlo, con sus respaldos
  de 30 días.
- **Cobrar mientras la caja principal venda con eleventa:** ya no hace falta «Cobrada en eleventa». Control Print se desinstala en la
  segunda fase del piloto, cuando el POS se instale en la caja principal (que sigue mandando a eleventa), y desde ahí las impresiones se
  cobran en el ticket del POS ([decisión 1](#decisiones-para-el-dueño-control-print), del dueño).
- ~~**El mosaico no se detecta**~~ **Ya se detecta en la WF-6590 (2026-11-30):** se lee de la parte privada del driver, medida en la
  tienda, y cada página se cobra en sus hojas ([el póster, medido](propuestas/cotizar-con-el-driver.md#el-póster-medido-2026-11-30)).
  Con otro modelo de Epson sigue sin detectarse hasta medirlo. Lo de antes (el dueño, 2026-11-08): si una hoja se manda imprimir en 4
  hojas (el póster o mosaico del driver), se cuenta 1 y se cobra 1. Pasa en Control Print y en el módulo: el spool trae una sola página lógica y el driver la parte al imprimir.
  Pistas: el contador de la impresora sí cuenta las caras que salieron (la verificación de hojas puede marcar el trabajo con caras de
  más, como hoy marca las que faltan), y el DEVMODE del driver de Epson quizá dice que está en modo póster (hay que ver en Windows qué
  campo cambia). Por ahora no se detecta.
- **Las dos no pueden vigilar la misma cola:** cada una quita de la cola lo que ya midió, así que la otra lo pierde. Y Control Print
  no vigila solo su cola: vigila **todas** las colas de la PC con el driver de la WF-6590, menos las que empiezan con «ControlPrint Lab»
  (`PrinterDiscovery`). Una cola aparte con el mismo driver no basta: Control Print la mediría y borraría lo medido. Un ensayo en la
  caja principal va en una cola que se llame **«ControlPrint Lab POS»** (con el driver de la WF-6590 y su puerto TCP/IP), que Control
  Print se salta, con hojas de prueba.

### Cotizar: por qué daba menos que imprimir

El dueño (2026-11-08): «el cotizar que tenía Control Print no era preciso: probé con varios documentos cotizándolos y luego
imprimiéndolos, y cotizar daba un precio inferior al calculado en la impresión». El módulo heredó ese diseño. Se compararon los dos
caminos paso a paso (`MedidorPdfWindows` y `QuoteCalculator` contra el agente: `JobAnalyzer`, `PageRasterizer.Measure` y
`CostCalculator.Calculate`), en el módulo y en el código de Control Print 1.12:

| | Al cotizar | Al imprimir | Efecto en lo cotizado | Estado |
|---|---|---|---|---|
| **Calidad** | Empezaba en «Normal» (`Standard`, factor 1.0) | La del PrintTicket: «Normal (colores vivos)» lleva 1.15 y «Alta» 1.3 | **Menos**: 13 % a 23 % menos tinta si la tienda imprime en vivos o alta; en el precio, según cuánto pese la tinta contra el papel (una hoja de texto casi nada, una foto casi todo) | **Corregido:** empieza con la calidad más usada en esa impresora (sus últimos 100 trabajos de 60 días). Qué calidad usa la tienda lo dicen los datos del sábado |
| **Papel** | Papel normal | El del PrintTicket (fotográfico: 1.3 a 1.5 de tinta y el papel más caro) | Menos, si se imprime en otro papel sin cambiarlo al cotizar | **Corregido** igual que la calidad |
| **Impresora** | La primera de la sucursal | La de su cola, con su calibración (otra WF-6590 calibrada aparte, la L5590 con sus botellas) | Cualquiera: lo que se aleje la calibración de una de la otra | **Corregido:** empieza en la impresora donde imprime la caja (la de su último trabajo) |
| **Costos en la caja 2** | Los guardados en la base | Los que leyó de Control Print en ese momento | Casi siempre iguales (se guardan al leerlos); distintos justo después de un cambio | **Corregido:** cotizar usa los mismos que la impresión |
| **El tamaño de la página** | Suponía que la página llenaba el área imprimible de la hoja (88.9 in² en carta) | El programa la ajusta: «Ajustar» (Acrobat, Edge y Chrome) la reduce al área imprimible (88.4 in² una carta, 81.9 una A4 en carta); «Tamaño real» pone la página completa (93.5 in²) y recorta los márgenes | Carta con «Ajustar»: +0.6 %; carta con «Tamaño real»: **5 % menos**; A4 u oficio en carta: 9 % y 24 % **más** | **Corregido** el ajuste (Cotizar ya manda el tamaño de cada página y se ajusta como al imprimir, girándola si va acostada). Si la tienda imprime en «Tamaño real», lo absorbe la corrección |
| **Cómo se dibuja** | El motor de PDF de Windows (Direct2D: suavizado gris, sin perfiles de color) | El EMF que manda el programa, dibujado con GDI: sin suavizado, letras ajustadas a la rejilla; Acrobat convierte el CMYK con perfiles; un navegador puede mandar la página como imagen | Se espera **menos** en el texto (GDI engruesa los trazos delgados); en fotos, cualquiera. Medido en Linux con poppler a 300 dpi: con y sin suavizado, ±4 %. Con GDI en Windows, por medir. La investigación de Control Print (2026-09-26) comparó el EMF con lo que manda el driver: < 1 %; Cotizar nunca se comparó | **Corrección por impresora** (abajo), aprendida con lo que se imprime |
| **Lo que agrega el programa** | Solo la página | Encabezado y pie del navegador (fecha, dirección, número de página); los campos de un formulario llenado y las anotaciones (Windows.Data.Pdf podría no dibujarlos: por revisar) | Menos: poco con el encabezado (< 0.5 % de la página), mucho en un formulario llenado | Corrección y la tienda (un formulario en la lista de PDF de prueba) |
| **CMYK y negro rico** | Sin perfil: el negro de un PDF en CMYK sale negro puro (solo K) | Con perfil (Acrobat): casi negro con algo de color | Mezclado: lo cotizado lleva más K y menos color; el precio casi igual (las caras a color no cambian el precio) | La tienda (un PDF en CMYK) |
| **Copias, doble cara, páginas por hoja, tamaño** | Lo que elige el cajero | Lo que se manda a imprimir | Cualquiera, y mucho, si no coincide | Ahora F2 lo reconoce: lo impreso distinto lo dice y no cobra lo cotizado sin preguntar |
| Mínimo, redondeo, márgenes por tramos | `CostCalculator.Calculate` | El mismo | Ninguno | Igual (lo prueban `CotizarTests`) |
| Más de 500 páginas | El promedio de las medidas | El promedio | Ninguno en el total (el promedio por las que faltan da la misma suma) | Igual |
| Un documento sin color, en B/N | Cotizar lo pone en B/N | La cola lo imprime en color | Ninguno: en color, el gris va todo a K, igual que en B/N | Igual |
| La calibración cambia | La de ese momento | La del día que se imprime | Cualquiera, poco en días | — |

Lo que se puede arreglar sin la tienda está arreglado: **cotizar usa la misma medición por página y el mismo cálculo que la impresión, con
los ajustes y la impresora con que se va a imprimir.** Lo que solo se mide en la tienda (el dibujo, lo que agrega el programa, «Tamaño
real») va en **la corrección de cotizar de cada impresora** (`Impresora.FactorCotizacion`): multiplica la tinta medida al cotizar (no
el papel ni lo demás, que ya salen exactos). Empieza en 1 (sin corregir), va de 0.5 a 2 y se cambia en Configuración › Impresoras e
impresiones, en el bloque de cada impresora, «Corrección al cotizar» (quien tiene «Configurar la impresora»; queda en la bitácora).

**Cómo se mide desde ahora:** cada cotización guarda su tinta sin corregir; al ligarse a su impresión guarda la tinta y el precio de lo
impreso. Con las que se imprimieron igual (mismas páginas, copias, doble cara, páginas por hoja, tamaño, papel, calidad y color, en la
impresora en que se cotizó), la Configuración dice de cada impresora cuántas son, cuánto salió lo impreso contra lo cotizado en promedio
(últimos 90 días) y, con 5 o más, la corrección que las igualaría (la tinta impresa entre la cotizada), con un botón «Usar». No se
aplica sola: la pone quien configura la impresora. Para lo de antes, `analizar-control-print` saca lo mismo de los datos de Control
Print ([analizarlos](#analizarlos)).

### Cotizar, desde el 2026-11-08

- **Empieza como se imprime:** en la impresora donde imprime la caja y con lo más usado en ella (calidad, papel, tamaño, color, doble
  cara y páginas por hoja); lo dice arriba del precio («Con lo que más se imprime en la WF-6590 2…»). Al cambiar de impresora, toma lo
  de esa. Las copias y el rango, no.
- **Precio mientras mide:** «Precio de lo medido (N de M páginas): sigue midiendo», como mucho cada 0.7 s, sin el rango; el final, al
  terminar.
- **Se guarda sola** al terminar de medir y otra vez con cada cambio de opciones (la misma cotización: vale lo último que se vio), por
  15 días, en `CotizacionesImpresion`: el nombre del archivo, sus páginas, los ajustes, la impresora, el precio, su costo y su tinta.
  **Ni el PDF, ni su miniatura, ni su texto** (la CURP de un cliente no se queda en la base). Abajo, «Cotizaciones de los últimos 15
  días», de todas las cajas, con si ya se imprimió.
- **Se reconoce al imprimir:** el mismo documento (el nombre del trabajo contiene el del archivo: Edge le agrega el suyo, otros la
  carpeta), con una página de más o de menos (o el 10 % en uno largo), impreso desde 5 minutos antes de cotizar hasta que vence; una
  cotización se usa una vez, y si hay varias, la que salió igual y la más nueva.
- **Qué se cobra:** si salió igual que lo cotizado y lo impreso está a ±20 % (o ±$2 en uno chico), **lo cotizado**, sin preguntar: es lo
  que se le dijo al cliente. F2 lo dice («Cotizado $X» y «Se cobra lo cotizado; al imprimir salió $Y») con «Cobrar lo impreso». Si salió
  distinto o se aleja más, se cobra lo impreso y F2 enseña los dos con «Cobrar lo cotizado»: elige el cajero, sin pedir permiso (como
  «cobrar lo que salió»). Queda en la impresión qué se cobró y los dos precios.

### Lo que Control Print nunca tuvo, y cómo entraría

- **Celular y copias sin registrar: hecho** (2026-11-08). Cada impresora con su contador: lo que cuenta y nadie registró sale solo en F2
  como «Copias o celular · N caras», con el precio estimado ([cómo](#celular-y-copias-sin-registrar-las-tarjetas-copias-o-celular)).
  Saber si fue el celular (IPP) queda para después de probarlo en la tienda.
- **Documentos comunes (CURP, recibo de luz):** «Servicios» ya cobra la CURP con su trámite (#152). El detector serviría para lo que
  el cliente trae hecho: reconocerlo por el nombre o el texto y sugerir el cargo, sin guardar sus datos ni su miniatura.
  **Hecho el 2026-11-28, para medir:** F2 sugiere el servicio por el nombre («¿CURP?») y con S se marca cualquier impresión como
  servicio, con lo que se cobró. Se sigue cobrando en «Impresiones» (el dueño: todo como ahora); el Excel de Impresiones por período
  trae los servicios y lo reconocido, también del historial de Control Print. [Propuesta](propuestas/servicios-en-las-impresiones.md).
  **Corregido el 2026-12-02:** los servicios registrados (CURP, RECIBO, ACTA) van en su propia línea, con su producto (a eleventa, RECIBO 1),
  por lo que se cobró y con el costo de sus hojas más el de su producto; si el producto no está (o en el piloto no está ligado a eleventa),
  en «Impresiones», y F2 lo dice. Se devuelve completa y regresa por cobrar solo sus trabajos. El reporte de impresiones por período no la
  cuenta dos veces: suma el costo de los trabajos; las ventas y el corte, el de la línea (en el departamento de su producto).
- **Pedidos:** lo impreso desde un pedido lleva su folio («P-0123 · …»), se liga solo y no guarda miniatura.
- **El precio de cada impresora:** la L5590 gasta menos tinta; el mismo documento sale al precio que dan sus costos y sus márgenes
  ([decisión 2](#decisiones-para-el-dueño-control-print), del dueño).
- **El aviso en la caja que imprimió:** el precio al momento, las hojas que faltaron y la tinta que se acaba.
- **El papel en el inventario:** las hojas impresas se descuentan del papel (consumo interno). El costo de cada impresión ya entra a
  la utilidad de los reportes.
- **Repetidos:** la huella de cada página para avisar «esto ya se imprimió hoy» (una reimpresión o un doble cobro).

### Lo que solo dicen los datos, la tienda o Windows

- **Los datos de Control Print: leídos el 2026-11-20** (`analizar-control-print`, #180; 3,475 trabajos del 26 de septiembre al 20 de
  noviembre). Lo que dijeron:
  - En Control Print casi no se cobra: el 99.5 % sigue «por cobrar». Se ve el precio ahí y se cobra en eleventa con IMP.
  - El cálculo del módulo es el de Control Print: con la calibración con que salió cada trabajo coincide el 96.7 %; lo demás es la caja
    de mantenimiento, que también se vuelve a medir.
  - El cian y el magenta se cobraban de menos por el tope de la calibración: se quitó con datos confiables
    ([arriba](#la-calibración-sin-el-tope-de-25), #181).
  - La impresora cuenta unas 77 caras B/N al día que nadie registra: son las tarjetas [«Copias o celular»](#celular-y-copias-sin-registrar-las-tarjetas-copias-o-celular).
  - Casi no se usan el precio especial (2 en 8 semanas), el precio a mano (1), las etiquetas ni las notas (0). En 17 trabajos faltaron
    hojas y ninguno se resolvió. No hay ninguna cotización guardada, pero **se cotiza seguido en el mostrador** (el dueño, 2026-11-20):
    en Control Print no funcionaba.
  - En eleventa se cobra más que lo que calcula Control Print (23 % del 26 de septiembre al 23 de octubre), pero **IMP también se usa
    para otros servicios que llevan un costo extra** (el dueño, 2026-11-20): no mide el margen. El precio final lo ajusta el dueño a mano
    con [las curvas del margen](#las-curvas-del-margen).
  - La hora pico va de las 18:00 a las 21:00; lo más en 15 minutos fueron 23 trabajos.
- **La tienda** (sábado y domingo): las colas de cada PC (nombre, driver, puerto y a qué impresora van), la IP, la serie y el
  contador de las tres impresoras, de la L5590 su renglón en el registro de la caja, si guarda los trabajos en EMF y qué dice de su caja de
  mantenimiento (por SNMP ya contestó, 2026-12-09),
  y cómo se usa Control Print en el mostrador: lo que no puede faltar el día que se quite. La lista está en [la guía del fin de
  semana](pruebas-en-tienda.md#varias-impresoras-y-control-print-en-la-caja-principal).
- **Windows:** el agente con varias colas a la vez, medir el spool de la L5590, cotizar un PDF con contraseña de propietario y
  todo lo que se instale en la caja principal.

### Los hitos, en orden

Reordenados con los datos de Control Print (el dueño, 2026-11-20: «sí, ese orden»).

1. Varias impresoras en el módulo (hecho) y la L5590 revisada en la tienda.
2. Los datos de Control Print, leídos: **hecho el 2026-11-20** ([lo que dijeron](#lo-que-solo-dicen-los-datos-la-tienda-o-windows)).
3. **Cotizar, comparado en la tienda** (sube: se cotiza seguido). Lo del módulo está hecho desde el 2026-11-08 (precio mientras mide,
   guardar la cotización y «Cobrar lo cotizado»); falta compararlo con cada impresora en la tienda
   ([la guía](pruebas-en-tienda.md#cotizar-contra-imprimir)) y poner su corrección.
4. **Reportes de impresiones**, para que nada se pierda al quitar Control Print: por periodo, usuario, PC e impresora, y las no vendidas.
   **Hecho el 2026-11-20** ([«Impresiones por período»](#los-reportes-de-impresiones)); falta verlo en Windows.
5. **Las hojas que faltaron** (17 en 8 semanas, ninguna resuelta): el aviso en la caja que imprimió, con el precio al imprimir.
6. Ensayo en la caja principal, con el visto bueno del dueño: la caja y su agente en la cola «ControlPrint Lab POS» (Control Print se
   salta las que empiezan así), con hojas de prueba.
7. **Segunda fase del piloto: el POS en la caja principal** (que sigue mandando a eleventa para tener el inventario al día) y **Control
   Print se desinstala por completo** (el dueño, 2026-11-08): juntar sus datos por última vez, desinstalarlo y decidir qué pasa con su
   base y sus respaldos. Desde ahí las impresiones se cobran en el ticket del POS.
8. Después, porque casi no se usan: el precio especial (2 veces en 8 semanas) y los especiales en los reportes, otro precio con permiso
   (1), la etiqueta y la búsqueda (0), y otros días en F2. Y el detector de documentos, los pedidos y el papel en el inventario. (Celular
   y copias por el contador: hecho el 2026-11-08.)

### Decisiones para el dueño (Control Print)

1. **¿Cuándo se quita Control Print?** **Decidido por el dueño (2026-11-08): Control Print se desinstala por completo en la segunda
   fase del piloto**, cuando el POS se instale en la caja principal (que seguirá mandando a eleventa para mantener el inventario al
   día); desde ahí las impresiones se cobran en el ticket del POS. «Cobrada en eleventa» ya no hace falta.
2. **¿El mismo documento cuesta igual en todas las impresoras?** **Decidido por el dueño (2026-11-08): el mismo documento se vende al
   precio que calcula cada impresora con sus costos y su configuración de márgenes.** Por eso una impresora con sus propios consumibles
   (la L5590) puede tener sus propios márgenes ([las curvas del margen](#las-curvas-del-margen)).
3. **La base de Control Print al desinstalarlo** tiene la miniatura de cada impresión (CURP incluidas). Recomendado: juntar sus
   datos una última vez y borrarla con sus respaldos.
4. **El precio especial:** ¿con un nombre escrito, como en Control Print, o con los clientes registrados del POS? Recomendado: los
   clientes registrados (sin nombres a mano, como pedía el plan de Control Print).

Las que se tomaron para poder seguir quedan en el [plan](plan.md#2026-11-03-el-módulo-de-impresión-reemplazar-a-control-print-y-varias-impresoras)
como **decidido, por revisar**.

## Control Print en la caja 2: sus tarjetas y la cola de la caja 2

El dueño (2026-10-25): «agrega ya las tarjetas de la cola de Control Print (el sistema sigue instalado en la caja principal),
de esta forma podemos empezar a integrarlo al uso diario». Control Print sigue en la caja principal y no se puede instalar en
la caja 2 (pide Windows 11). Así que, en la caja 2:

- **F2 enseña la cola «por cobrar» de Control Print**, como sus tarjetas, y **el POS solo la lee** (el dueño, 2026-10-25):
  nunca marca nada como cobrado allá ni le escribe nada. Lo que se cobra en la caja 2 va a la venta del POS y, en el piloto,
  a eleventa, como cualquier venta.
- **Lo que se imprime en la caja 2 lo mide el agente de impresión del POS** (la cola de la WF-6590 de esa PC) y le pone
  precio con los costos de Control Print, leídos de su servidor. Eso tampoco va a Control Print: allá no aparece.

**Lo que hay que saber en la caja principal** (decisión del dueño, 2026-10-29: «Solo los lee»): lo que se cobra en la caja 2
**sigue «por cobrar» en Control Print**, y ahí se puede volver a cobrar, por ejemplo en un lote («Cobrar 3 · $25») que junte
lo de otro cliente. **Antes de cobrar en Control Print, mira si la caja 2 dice que ya lo cobró:** su aviso de «Cobradas dos
veces» (arriba y en F2) o su venta, que en eleventa lleva el renglón IMP o COP con el número del trabajo («Impresión #1234»).
Si de todos modos se cobra dos veces, la caja 2 lo nota en cuanto Control Print deja de tenerlo por cobrar y lo avisa (ver
«Cobrarlas»).

### Las tarjetas en F2

- **Como en Control Print:** la miniatura, el número (#1234), el título (la etiqueta o el documento), «3 págs × 2 copias ·
  Color · Carta · Papel normal · Dúplex», los chips (la hora, la PC y quién atendía, Especial, Cotizado, Copias en impresora,
  Revisar hojas) y el precio (el puesto allá o el calculado). Las de la caja 2, junto a ellas, con su chip «Impresa en CAJA2»
  y sus botones de siempre (No vendida, Cobrar lo que salió). El costo, solo para quien tiene «Ver costos, utilidad y
  margen».
- **En lotes, como en Control Print:** lo mandado a 2 minutos o menos uno del otro va junto, con «lote de 3 trabajos · $25» y
  «Elegir 3 · $25», que elige todo el lote. Del más nuevo al más viejo. A diferencia de Control Print, un lote es de una sola PC y una
  sola impresora: lo de la caja principal y lo de la caja 2 a la misma hora son de dos clientes (auditoría, 2026-11-04).
- **Con el teclado** (revisión de #155): al abrir F2 el cursor está en la tarjeta más nueva; ↑ ↓ pasan a otra, Espacio la elige y
  Enter agrega lo elegido (sin nada elegido, la que tiene el cursor; con impresiones ya en el ticket, solo si el cajero la señaló con un clic o con ↑ ↓, y nunca una que ya va en el ticket, desde el 2026-12-07). Un escaneo con el cursor en una tarjeta entra al ticket, como
  con el cursor en el cuadro.
- **Las de la caja 2** dicen «Terminó con error» si la impresora las detuvo (aunque no se lea el contador), «Precio estimado» si no
  se pudieron medir, y su nota. Su resumen dice B/N si no llevan tinta de color, aunque el driver estuviera en color. La lista trae
  hasta las 200 más nuevas, sin miniaturas: cada una se pide al mostrarse.
- **Cuáles:** las por cobrar de hoy y de ayer (`ControlPrint:Dias`). Se leen todas las de esos días (hasta 2,000), se quita
  lo que ya se cobró aquí (allá sigue por cobrar) y de lo que queda salen hasta 200: así lo cobrado en la caja 2 no ocupa el
  lugar de lo que de verdad falta. Lo de antes que siga por cobrar allá ya no sale aquí. Si Control Print está en «cada quien
  ve sus trabajos», sin sesión solo se ven los de «Sin sesión», y F2 lo dice.
- **Con «Revisar hojas» no se cobra aquí** (la impresora contó menos de las que se mandaron): aquí solo se cobraría completa
  y el cliente pagaría hojas que no salieron. La tarjeta sale apagada y dice que se resuelve en la caja principal («cobrar lo
  que salió» o «no vendida»); después sale para cobrarse con su precio.
- **Ligero para la caja 2:** el servicio tiene la cola siempre al día (espera los avisos de Control Print, `api/changes`; si
  no los da, lee cada 10 s). Con F2 abierto, la caja pregunta cada 5 s cuántas hay y solo vuelve a leer y a pintar lo que
  cambió. Las miniaturas se piden cuando se van a ver, de una en una, y se quedan guardadas en el servicio y en la caja. Si
  Control Print deja de contestar, «Agregar al ticket» no saca las suyas que ya estaban en el ticket: se quedan con lo último que se
  leyó, y al cobrar se revisan como siempre.
  Arriba, el chip de «Impresiones por cobrar» cuenta las dos, sin leer las listas.

### Cobrarlas

- **Tocar una tarjeta la elige** (o «Elegir» un lote) y «Agregar al ticket» las pone en el ticket, con las de la caja 2, en
  **dos líneas**: las impresiones y, aparte, las copias del panel de la impresora (las de Control Print de ese tipo y las
  registradas en F2), como las separa la tienda. Con trabajos de Control Print cada línea dice cuáles: «Impresión #1234»,
  «Impresiones #1234, #1235 y 1 de CAJA2», «Copias #1240»; los números seguidos van juntos («#1234–#1240») y, si no caben en
  las 120 letras de la línea, termina en «y 12 más» (la caja guarda la lista completa).
- **Justo antes de cobrar, el servicio vuelve a leer en Control Print** (solo leer) los trabajos del ticket: todos a la vez,
  sin sus miniaturas y con **medio segundo** como lo más que espera. Si alguno ya no está por cobrar allá (se cobró en la
  caja principal, se marcó no vendido, se canceló), ya se cobró en esta caja, le cambiaron el precio o tiene hojas por
  revisar, **no se cobra nada**: la caja lo quita del ticket (o pone el precio de ahora), dice por qué y el cajero cobra otra
  vez. **Nunca se cobra dos veces.** La caja espera el cobro 2.5 s (2 del folio de eleventa y medio para la red y la base):
  lo que tarde Control Print se le quita a la espera de eleventa, así que por él el cobro nunca pasa de ese plazo. En el piloto,
  el renglón de cada cobro en el registro del servicio dice las dos: «Cobro con eleventa · Venta B-000123 · el cajero esperó
  1.62 s (antes, 0.31 s la revisión en Control Print) · salió con el folio 4521 de eleventa».
- **Si Control Print no contesta en ese medio segundo** (2026-10-29, decidido, por revisar): lo que sí contestó a tiempo
  cuenta tal cual (lo cobrado allá, lo no vendido o con otro precio no se cobra, ni siquiera «sin revisar»). Solo una tarjeta
  sin respuesta se cobra con lo último que se leyó de ella, si es de hace 10 minutos o menos (a ese precio), y queda «sin
  revisar»; cuando Control Print vuelve a contestar, se revisa. Si es de antes, no se cobra: «Control Print no contesta:
  cóbrala cuando conteste». **Nunca a mano con IMP:** eso no la ligaba a su trabajo, su tarjeta volvía a salir y se cobraba
  otra vez.
- **La caja 2 recuerda lo que cobró** (la tabla `TrabajosControlPrintCobrados`: el número, cuándo lo vio Control Print, la
  venta, el precio, el costo, si eran copias y si se cobró sin revisar), así sus tarjetas ya no salen aunque allá sigan por
  cobrar. Un Control Print que se reinstala vuelve a empezar sus números: por eso se compara también la hora.
- **Lo cobrado aquí que después se cobra también en la caja principal se nota** (2026-10-29): mientras está por cobrar allá,
  la caja 2 lo sigue viendo en cada lectura; cuando deja de estarlo, lo lee, y si allá también se cobró, lo avisa con qué
  trabajo, en qué venta de aquí y quién lo cobró allá: arriba («Cobradas dos veces», un chip que abre F2), en F2, en `GET
  /api/controlprint`, en los avisos del dueño (con su propio tipo de aviso, «Impresión cobrada dos veces»: apagar los de la
  impresora no lo apaga) y en el registro del servicio. Se queda guardado (sigue después de reiniciar) y se ve mientras la
  venta de aquí siga cobrada, en los días que se ven. Se revisa con el cliente y se le devuelve uno. Es la única defensa: el
  POS nunca le escribe a Control Print (el dueño, 2026-10-29: «Solo los lee»).
  - **Cuándo se nota:** Control Print 1.12 avisa a sus PC un lote («Cobrar 3 · $25»), pero no el «Cobrar» de una sola
    tarjeta: por eso la cola se vuelve a leer cada 20 s aunque no avise nada (una búsqueda de lo que sigue por cobrar, sin
    miniaturas; casi siempre una página). Un lote se nota en unos segundos; el «Cobrar» de una sola tarjeta, en unos 20.
  - **Días después:** lo cobrado aquí sigue «por cobrar» allá para siempre; lo de antes de los días que se ven se revisa cada
    15 minutos, hasta 30 días atrás. Lo que allá se cancela, se marca no vendido o se borra queda revisado (sin cobro doble)
    y ya no se busca.
- **En el piloto, a eleventa como las cobra la tienda:** la línea de impresiones va como el producto **IMP «Impresiones»** y
  la de copias como **COP «Copias»** (los dos a granel a $10; COP en el departamento de papelería, con otro costo): la
  cantidad es el monto entre su precio (0.2 = $2, 1.5 = $15) y el renglón lleva los números («Impresión #1234»). Nunca quedan
  por revisar por ser de aquí: si el catálogo no sabe cuál es IMP o COP en eleventa, el puente lo busca allá por su código
  (`Eleventa:ProductoImpresiones`, `Eleventa:ProductoCopias`). Si en el mismo ticket se vendió IMP o COP a mano, eleventa lo
  junta en un solo renglón (como lo hace ella). Fuera del piloto, cada línea es una pieza por el monto.
- **Cancelar o devolver:** cada línea se devuelve completa (la ventana de devolver solo ofrece «Completa») y solo suelta lo
  suyo (con una sola línea de impresiones, como en las ventas de antes de separar las copias, suelta todo lo que se cobró con
  ella): sus trabajos vuelven a estar por cobrar (los de la caja 2 en el módulo y los de Control Print vuelven a salir en F2
  si allá siguen por cobrar). Si el cliente se queda con alguno, se vuelve a cobrar desde F2. Una parte devuelta en eleventa
  (eleventa sí la deja) llega a la línea con la lectura, como dinero que se le regresó, y las impresiones siguen cobradas; si
  con eso se devuelve completa, se sueltan.

### Si Control Print no contesta

- Arriba sale «Control Print no contesta» (un aviso: cede como los demás, «Control Print no…») y F2 lo dice, sin sus tarjetas
  (no se podrían revisar al cobrar): se cobran cuando conteste, nunca a mano. Lo impreso en la caja 2 sigue igual: nada
  detiene la venta.
- Lo nota al revisar un cobro (medio segundo) o, si la caja principal se apaga sin avisar, en unos 13 s (la espera de cambios
  es de 10 s); antes tardaba hasta 40 s.
- Una tarjeta que ya estaba en el ticket se cobra con lo último que se leyó si es de hace 10 minutos o menos; si no, sale del
  ticket (ver «Cobrarlas»).
- El servicio lo vuelve a intentar cada 10 s y, cuando contesta, vuelve a leer todo solo y revisa lo que se cobró sin
  revisar.

### La cola de la caja 2

- **El agente del POS** (`AgenteImpresion`, lo arranca la caja con `ColaImpresion` en su `caja.json`) vigila la cola de la
  WF-6590 de la caja 2, mide la tinta de cada trabajo cuando Windows ya lo imprimió y lo manda al servicio, que le pone
  precio con **los costos de Control Print** (`GET /api/settings/cost`, solo leer): de memoria mientras estén al día (5
  minutos, o hasta que Control Print avise que cambiaron). Cuando cambian, quedan también como los de la sucursal: con ellos
  se cobran las copias del panel y se cotiza, y si al arrancar Control Print no contesta, se usan esos. Los que se reemplazan
  se quedan en su historial (`HistorialCostosImpresion`, con su fecha): nada se pierde, ni la calibración de la tinta. **Los
  de fábrica de Control Print no se usan** (un Control Print reinstalado arranca con ellos): se sigue con los de antes y `GET
  /api/controlprint` y el registro lo avisan.
- **Lo que necesita la cola** (como Control Print en sus PC): una cola de esta PC con su puerto TCP/IP a la impresora (no la
  compartida desde la caja principal), el driver «EPSON WF-6590 Series», **«Habilitar características de impresión
  avanzadas»** (así Windows guarda cada trabajo en EMF, que es lo que se mide; sin eso queda en RAW y solo se estima por
  páginas) y **«Conservar documentos impresos»** (para leerlo ya impreso; el agente lo quita de la cola después; lo que encuentra ya
  impreso al abrir la caja va con la hora en que entró a la cola, y lo de más de un día no se sube, 2026-11-09). El agente
  anota en el registro de la caja si algo de eso falta. Cómo dejarla: [la guía del fin de
  semana](pruebas-en-tienda.md#control-print-en-la-caja-2-sus-tarjetas-y-la-cola-de-la-caja-2).

### Cómo se configura (el servicio de la caja 2)

- En `servicio.json`, la sección `ControlPrint`: `Servidor` (la IP de la caja principal; por ejemplo, «192.168.1.140»), `Puerto` (47815),
  `Huella` (opcional) y `Dias` (2). **Sin la sección no hay tarjetas**, como antes.
- **El código de conexión va solo en la variable de entorno del servicio, `ControlPrint__Codigo`** (como `Eleventa__Clave`):
  lo pone `instalacion\poner-codigo-controlprint.ps1`, que lo pide sin que se vea, reinicia el servicio y dice si Control
  Print contestó. Nunca va en un archivo ni se escribe en pantalla: **uno en `servicio.json` (o en otro archivo) se ignora**
  y el registro del servicio y `GET /api/controlprint` dicen dónde está y dónde va, sin repetirlo. Si por error se pone en
  `Servidor` (o ahí va algo que no es una IP ni el nombre de una PC), no se busca en la red ni se repite: F2 y `GET
  /api/controlprint` dicen que se corrija. Y si Control Print lo mandara en algún texto (el nombre de un documento, una nota,
  sus costos), ese texto llega vacío: no sale en F2 ni se guarda.
- **El certificado de Control Print queda fijado** en el primer saludo con el código correcto (o es el de `Huella`): su
  huella se guarda junto a la base (`pos.controlprint`) y desde ahí otro certificado en esa dirección se rechaza sin mandarle
  nada. Si Control Print se reinstala (certificado nuevo), se borra ese archivo (o se pone la huella nueva en `Huella`) y se
  reinicia el servicio.
- `GET /api/controlprint` (en la caja 2, `http://localhost:5080/api/controlprint`) dice cómo lo ve el servicio: si contesta,
  su nombre y versión, la huella fijada, cuántas por cobrar leyó, si no contesta por qué, y sus avisos (el código en un
  archivo, los costos de fábrica, lo cobrado dos veces). Nunca el código.

## Cómo lee el POS a Control Print

Mientras tanto, el POS lee a Control Print por su red (para juntar sus datos y, después, para mostrar su cola en la caja 2),
y **nunca le escribe** (el dueño, 2026-10-25).

Lo que se vio el 2026-10-25 desde la PC de desarrollo, en la red de la matriz: la caja principal es **PRINCIPAL**
(su IP de la red local no se anota aquí) y tiene Control Print **1.12.0 en modo Servidor**: HTTPS en el puerto **47815**, protocolo 1, con su
certificado propio «Control Print PRINCIPAL» (su huella SHA-256 tampoco se anota en el repositorio). La búsqueda por UDP no
contesta (el firewall); el puerto 47815, sí. Sin el código de conexión solo contesta el saludo. En la caja principal no se
instala nada.

`ClienteControlPrint` (en el módulo, [README](../src/Impresiones/README.md#control-print-por-la-red)) habla el mismo protocolo
que las PC «Conectadas» de Control Print (ControlPrint.Net):

- **El saludo, sin el código:** `api/hello` con un reto de esta PC. Control Print contesta su nombre, su versión y una prueba
  (un HMAC del código, del reto y de la huella de su certificado). El cliente la compara con el código que se escribió sin
  mandarlo: si no coincide, no se le manda nada (un código mal escrito, o una PC que se hace pasar por Control Print). Si
  coincide, fija ese certificado: si después otro contesta en la misma dirección con otro certificado, se rechaza. Con la
  huella de arriba (`--huella`), se rechaza desde el saludo.
- **Después, cada lectura** lleva el código (`X-CP-Key`), el nombre de la PC con «(POS)» (`X-CP-Device`) y la versión del
  POS (`X-CP-Version`): así sale en Control Print, Ajustes → Red, entre las PC conectadas de las últimas 12 horas.
- **Solo lee:** no inicia sesión, no cobra, no hace acciones de un trabajo, no cambia la configuración ni le pide una
  lectura a la impresora. Solo GET y la búsqueda de trabajos (un POST que solo lee); el cliente rechaza cualquier otra cosa
  antes de mandarla, y las pruebas lo vigilan con un Control Print falso que falla si recibe una escritura. Por lo mismo no
  lee el reporte de Control Print, que pide la sesión del administrador: la búsqueda trae los mismos campos.
- **Llamadas cortas,** como en Control Print: 3 s para conectar, 8 s cada una (30 s todo el historial de lecturas o de
  cotizaciones) y, sin conexión, las siguientes fallan al instante durante 5 s.
- **Lo que lee:** los trabajos por fecha y de página en página, un trabajo con su miniatura, el resumen de un día, las caras
  registradas (para el contador), las lecturas de la impresora, la calibración, cómo está el servidor, las cotizaciones, los
  usuarios (solo número, nombre, perfil y si está activo: aunque el servidor mandara más, no se guarda), la configuración y
  la espera de cambios (sus contadores).
- **Los costos** (Ajustes → Costos) llegan como `CostSettings`, el mismo tipo con que el módulo calcula: para ponerle precio,
  como Control Print, a lo que imprima la caja 2 con el agente del POS. Se guardan en memoria y se vuelven a leer cuando
  Control Print avisa que cambió su configuración, cada 5 minutos o cuando se pide; si no contesta, se dan los de antes y se
  dice que son de antes.
- **«Cada quien ve sus trabajos»:** si Control Print está así (Ajustes), sin sesión solo deja ver los del invitado («Sin
  sesión»). El POS no inicia sesión, así que solo vería esos; `recopilar-control-print` lo avisa.

## Recopilar los datos de Control Print

Para seguir con el módulo con datos de verdad, `recopilar-control-print` (PapeleriaPos.Herramientas) junta lo que tiene
Control Print, solo leyendo.

### Cómo correrlo

Desde una PC con el repositorio, en la red de la tienda (la de desarrollo), con la huella del certificado de Control Print
(se guarda fuera del repositorio, por ejemplo en la variable `CONTROLPRINT_HUELLA` de esa PC):

```
dotnet run --project src/PapeleriaPos.Herramientas -- recopilar-control-print --servidor <IP de la caja principal> --huella <huella SHA-256 de su certificado>
```

- **Con `--huella`,** desde el saludo solo contesta el Control Print de verdad: el nombre y la versión que dice antes de pedir
  el código ya son los suyos. Sin ella, esos no se comprueban hasta escribir el código (si no coincide, no se le manda nada,
  pero lo que se vio pudo decirlo otro). Si Control Print se reinstaló (otro certificado), lo dice y no manda nada: entonces se
  corre sin `--huella`, como la primera vez (el código comprueba que es él antes de mandarle algo), y la huella nueva que
  muestra se guarda en esa variable, nunca en el repositorio.
- **El código de conexión:** espera a que salga «Código de conexión:» y escríbelo entonces. Lo que se teclee antes (mientras
  compila `dotnet run` o mientras saluda) queda a la vista: la terminal de Linux lo muestra tal cual. Está en la caja
  principal, Control Print → Ajustes → Red, «Código de conexión» (16 letras y números; los guiones y las mayúsculas dan
  igual). No se ve al escribirlo (salen asteriscos); si no coincide, lo vuelve a pedir, hasta tres veces. Nunca va en la línea
  de comandos ni se escribe en pantalla o en archivos. La variable `CONTROLPRINT_CODIGO` es para las pruebas y la
  automatización, no para correrlo a mano: escrita en la terminal, el código se queda en su historial.
- **Opciones:** `--puerto` (47815), `--salida <carpeta>`, `--desde AAAA-MM-DD` (solo los trabajos, cotizaciones y lecturas
  desde ese día), `--miniaturas` (también la de cada trabajo, en PNG: una petición por trabajo, tarda más) y `--huella <SHA-256>`
  (el certificado que tiene que presentar). En `--servidor` va la IP o el nombre de la PC: si lo que se pone parece el código
  de conexión (escrito como sea), no se acepta, no se busca en la red y no se repite.
- **Lo que deja** en `--salida` (por omisión `~/.cache/control-print-datos` en Linux y `Documentos\TPV\control-print-datos` en
  Windows): una carpeta con la fecha con `control-print.db` (SQLite: los trabajos con todos los campos que manda Control Print
  —estado, páginas, color o B/N, costos, precio, cobrado o no vendido con su motivo, la PC, quién atendió, las fechas, su
  desglose—, las copias del panel, el resumen y las caras de cada día, las cotizaciones, las lecturas de la impresora, la
  configuración y los usuarios), `miniaturas/` y un `README.md` con cuántos hay de cada cosa y de qué fechas. Todo llega hasta
  la hora en que empezó (la de corte): Control Print da su resumen solo de días enteros, así que el del día que no había
  terminado a esa hora se calcula de los trabajos, como lo calcula él, y queda marcado. Son datos reales: nunca van al
  repositorio.
- **Al final compara cada mes** con lo que cuenta Control Print: una PC que estuvo sin red sube sus trabajos al volver, con la
  fecha en que se imprimieron, y pueden caer en un mes ya leído. El mes que cambió se vuelve a leer, una vez. Si aun así no
  cuadra, su README no dice «Completa»: dice cuántos faltan o sobran, en qué mes y que hay que volver a correrlo.
- **Se puede detener** con Ctrl+C (la segunda vez sale ya): lee mes por mes, de 50 en 50 trabajos, y guarda cada página en una
  transacción. Al volver a correrlo el mismo día con las mismas opciones, sigue en la misma carpeta donde se quedó y llega
  hasta la misma hora que la primera vez. Si Control Print deja de contestar, reintenta tres veces y se detiene igual. Una
  recopilación terminada no se toca: otra del mismo día va en «fecha-2».

### En la caja 2

La caja 2 no tiene el SDK de .NET: las herramientas van en un solo `.exe`, con .NET adentro (unos 55 MB), aparte del paquete
de la caja y del servicio.

1. **El `.exe`:** el flujo «Herramientas para la tienda» de GitHub Actions (a mano, en la pestaña Actions, o con una etiqueta
   `herramientas-*`) deja el artefacto `PapeleriaPos-Herramientas-1.0.<corrida>` con `PapeleriaPos.Herramientas.exe` y
   `recopilar-control-print.cmd`. O en cualquier PC con el SDK, también en la de desarrollo (Linux):

   ```
   dotnet publish src/PapeleriaPos.Herramientas -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=none -o publicar/herramientas
   ```

   y `scripts\recopilar-control-print.cmd` se copia junto al `.exe`.
2. **En la caja 2,** los dos en una carpeta (por ejemplo `Documentos\TPV\herramientas`), sin instalar nada, y se abre
   `recopilar-control-print.cmd`. Busca Control Print en `PRINCIPAL` (o en la variable `CONTROLPRINT_SERVIDOR`) con la huella
   de la variable `CONTROLPRINT_HUELLA` (sin ella, como la primera vez); con la IP (esta es de ejemplo): `recopilar-control-print.cmd --servidor 192.168.1.140`. Lo
   demás se pasa igual: `recopilar-control-print.cmd --miniaturas`. El código, cuando salga «Código de conexión:». Lo
   recopilado queda en `Documentos\TPV\control-print-datos`.
3. La primera vez, .NET deja unos archivos suyos en `%TEMP%\.net`. Si el `.exe` llegó descargado del navegador, Windows puede
   preguntar antes de abrirlo (SmartScreen: no está firmado): «Más información» → «Ejecutar de todas formas».

### Analizarlos

`analizar-control-print` (2026-11-03) lee una recopilación, **solo leyendo**, y deja un informe corto para leerlo con el dueño
(`analisis.md`, junto a la recopilación: no va al repositorio). Contesta las preguntas de [lo que solo dicen los
datos](#lo-que-solo-dicen-los-datos-la-tienda-o-windows):

```
dotnet run --project src/PapeleriaPos.Herramientas -- analizar-control-print [--carpeta <recopilación>] [--base pos.db [--sucursal M]] [--eleventa ventas-eleventa.csv]
```

- **Los trabajos por mes, PC y cola:** cuántos, sus caras, lo cobrado, lo que sigue por cobrar, las no vendidas y los cancelados; y en
  cuántas colas se imprimió (cada una sería de una impresora en el módulo).
- **Las copias del panel** por mes, y qué parte son de lo registrado.
- **Las cotizaciones:** cuántas se guardaron, se usaron, se cobraron con su precio y vencieron sin usarse.
- **Los precios puestos** (a mano, especial, solo lo que salió, cotizado): cuántos, cuánto contra el calculado y quién los puso; de los
  clientes, solo cuántos son.
- **Las no vendidas** por motivo, con su costo; **las hojas que faltaron** y cómo se resolvieron; **lo medido** contra lo estimado, por
  PC y cola.
- **Lo cotizado contra lo impreso** (2026-11-08): cada cotización con su impresión (la que ligó Control Print o, si no, el mismo
  documento con casi las mismas páginas mientras valía), el precio de una y otra, cuántas se imprimieron igual y, con su tinta, la
  corrección inicial de cotizar; las que se imprimieron distinto, en qué (calidad, papel, caras). Y **la calidad y el papel con que se
  imprime** en cada cola, contra los de las cotizaciones.
- **El precio de Control Print contra el del módulo:** vuelve a calcular cada trabajo con su desglose (la tinta de cada página) y los
  costos que tiene Control Print, y dice cuántos dan el mismo precio y cuáles se alejan más; con `--base`, también con los costos de
  esa base del POS.

- **Por qué no coincide el precio** (2026-11-20): Control Print recalibra la tinta cada pocos días y cada trabajo guarda la calibración
  con que salió. Los que no coinciden con la de hoy se vuelven a calcular con la suya; los que aun así no coinciden dicen en qué parte se
  alejan (tinta, papel, mantenimiento, margen), y todo va por semana.
- **La tinta: lo que estimó el modelo contra lo que bajó** (2026-11-20): la calibración vuelta a calcular con el `Calibrator` del módulo
  sobre las lecturas de la impresora (cuánto bajó cada cartucho contra lo estimado, el factor con su tope de 0.4 a 2.5, el que aplica
  Control Print), los cambios de cartucho, las caras por caja de mantenimiento y cuánto cambiaría el precio si la tinta se cobrara como
  bajó de verdad, sin el tope.
- **Lo que contó la impresora y no se registró** (2026-11-20): el contador de color y de B/N contra las caras registradas, entre cada par
  de lecturas y por semana. Es lo que el módulo vuelve tarjetas «Copias o celular».
- **Cuándo se imprime** (2026-11-20): por día de la semana y por hora de la tienda, y los 15 minutos con más trabajos.
- **Lo cobrado en eleventa** (2026-11-20, con `--eleventa <ventas.csv>`): IMP y COP (y el código de los centavos, si se agrega en la
  copia local del script) de los tickets no cancelados contra lo que calculó Control Print, por semana, en los días que están en
  los dos (el último día de las ventas no cuenta: la copia se sacó ese día). El
  archivo sale de una **copia** de la base de eleventa, nunca de la de la caja principal, con
  [`scripts/ventas-impresiones-eleventa.sql`](../scripts/ventas-impresiones-eleventa.sql):

  ```
  isql -u SYSDBA -ch WIN1252 -i scripts/ventas-impresiones-eleventa.sql <copia>.fdb -o ventas-eleventa.csv
  ```

  En la PC de desarrollo (Linux), con el Firebird de 32 bits de Wine: `fb.sh isql …` con las rutas como `Z:/…`.

Sin documentos, notas ni nombres de clientes: los trabajos van por su número y su día. Por omisión toma la recopilación más nueva de
`~/.cache/control-print-datos` (en Windows, `Documentos\TPV\control-print-datos`).

## El mínimo de páginas

El dueño (2026-11-30): «si pongo 10 hojas, siempre que se impriman menos de 10 hojas, sin importar que tengan una milésima de tinta,
cobrará 2 × las hojas impresas». El 2026-12-01 lo precisó: «a menos de 10 páginas ninguna página cuesta menos de $2, sin importar si son
a doble cara o no». Se escribe en Configuración › Impresoras, junto al cobro mínimo (de 0 a 500; 0, sin él, como llega).

- Con menos páginas que el mínimo, **ninguna página cuesta menos que el cobro mínimo**: 5 páginas de texto, $10, en simple o en dúplex
  (antes de esta precisión contaba hojas: 5 páginas en dúplex, 3 hojas, $6). Si por la tinta sale más, lo de siempre: nunca baja.
- **Página por página** (con las curvas, como cobra la tienda): 4 páginas de texto y una foto son 4 × $2 más la foto, no «$10 o lo
  calculado». Con un margen para todo o por tramos no hay precio por página: ahí es el total, por lo menos $2 × páginas.
- Son **páginas impresas** (caras, con sus copias): 3 páginas × 3 copias son 9; con 2 por hoja, cada cara cuenta una; con póster, cada
  hoja del póster.
- **El salto en N es decisión del dueño** (2026-11-30): «es preferible el salto hacia arriba (la hoja 9 más cara que la 10), debido a los
  márgenes en ese rango de hojas prácticamente nunca pasará, y con una breve instrucción al cajero se soluciona». Con $2 y 10, 9 páginas
  cuestan por lo menos $18 y 10 páginas lo de siempre; igual en dúplex y en el precio especial con mínimo. No llevan tope: son la misma
  regla. La regla de «nunca baja» (abajo) no se aplica al mínimo de páginas.
- **Para el cajero:** con menos páginas que el mínimo se cobra el cobro mínimo por página, así que 9 páginas pueden costar más que 10. Si
  el cliente lo nota, el precio se cambia a mano en F2 con Ctrl+E.
- Va al registrar, al cotizar, en las tarjetas del contador, en el precio especial con mínimo y en «solo lo que salió» (con las páginas
  que salieron, y nunca más que el trabajo completo). Lo que se recalcula sin las páginas (P, volver al papel, «solo lo que salió») parte
  del margen promedio del trabajo, que ya trae la subida de cada página, y lleva el piso del total.
- **F2 dice por qué cuesta eso:** cuando todo el trabajo queda en el mínimo, la tarjeta trae «Mínimo por página: 3 × $2.00.», como la
  del póster.
- **Lo que ya está por cobrar y lo cotizado antes** se vuelven a calcular con el de hoy cuando se recalculan: conviene prenderlo con la
  lista de por cobrar limpia.
- **Con Control Print configurado**, sus costos reemplazan todos los de la sucursal: el mínimo de páginas se borra y no se puede
  cambiar (como el resto de los costos). En la tienda ya no hay Control Print.
- **Las tarjetas «Copias o celular» del contador también lo llevan:** se calculan con el mismo `CostCalculator.Calculate`
  (`TarjetasDelContador`), así que con menos páginas que el mínimo cada página va al cobro mínimo, con su salto en N. Si deben llevarlo
  se le pregunta al dueño; hasta que conteste, se queda así.

## El precio nunca baja al crecer el trabajo

El dueño (2026-11-30): «que pongan la regla de nunca baja». Un barrido (de 1 a 40 páginas, poca, media y mucha tinta, simple y dúplex,
cada modo del margen) encontró dos escalones que ya estaban, y se quitan sin quitar los tramos:

- **El cobro mínimo «solo a lo de una cara»:** 1 página costaba $2 y 2 páginas $1. Ahora el cobro mínimo vale para todo trabajo. El
  ajuste «a qué se cobra el mínimo» se quitó de la Configuración (el dueño, 2026-12-01: «ninguna página cuesta menos de $2, sin
  importar si son a doble cara o no»); lo guardado se queda sin efecto.
- **Por tramos (del costo del trabajo o de cada hoja):** 24 páginas de mucha tinta costaban $196 y 25 páginas $184, porque al cruzar
  de tramo baja el margen de todo el trabajo; y con más tinta pasaba igual (el dueño lo vio: «la que tenía un poco más salía más
  barata»; por el costo de cada hoja, una página de color al 67 % de tinta $6 y al 68 % $5). El tramo se queda, pero el precio se queda
  en lo más alto del tramo de antes hasta que el nuevo lo alcanza, con más páginas o con más tinta.
- Con margen de papel (general o por papel), el piso toma lo más alto que pudo cobrar el tramo de antes: con un margen de papel mayor que el
  del tramo, todo su papel; si no, nada. Antes se escalaba el papel y, con más tinta, el piso bajaba (papel a $0.20 con 400 %: 67 % de
  tinta $7 y 68 % $6).
- Lo que se recalcula sin las páginas lleva los mismos pisos (`CostCalculator.PriceWithFloors`): P con un papel del inventario, volver al
  papel de la Configuración, las tarjetas del contador con papel elegido y «solo lo que salió» (que pone o quita «Mínimo por página…»).
- Lo ya registrado o cobrado no cambia: la regla vale para lo que se calcula de aquí en adelante. **Ojo:** una impresión que ya estaba
  por cobrar antes de este cambio, si se le cambia el papel con P o se cobra «solo lo que salió», se recalcula con los pisos nuevos (el
  del tramo, el cobro mínimo para todo y el mínimo de páginas), así que su precio puede subir.
- **Con las curvas**, el dueño (2026-12-01): «el motivo principal […] es evitar cobrar menos por más tinta […] que al menos cueste lo
  mismo que costaría un trabajo con apenas unos puntos menos de tinta». Una curva por tinta que baja de golpe hace que más tinta cobre
  menos: con una de ejemplo (5 % → 250 %, 20 % → 230, 25 % → 220, 30 % → 170, 50 % → 130, 100 % → 35, 200 % → 25), los costos de fábrica
  y papel a $0.20, 100 páginas al 25 % salían en $322.02 y al 30 % en $307.34; al 75 % en $405.77 y al 100 % en $403.15. Ahora **cada cara cobra por lo menos lo que
  cobraría con menos tinta** (la misma mezcla de colores, de 1 en 1 %): en esos trechos el precio se queda parejo hasta que la curva lo
  alcanza; donde la curva no baja, todo igual. El detalle del margen lo dice («N caras al precio de menos tinta»). Por páginas, el
  descuento de la curva por caras se queda: el dueño lo da a propósito en trabajos grandes. `CurvasNuncaBajanTests` lo revisa con esa curva de ejemplo
  (con ella, al 30 % ya sale $322.02 y al 100 % $407.39).
- **Para después:** la columna «Al cambiar de tramo» usa una cuenta aparte (sin margen de papel ni redondeo) y con un tramo corto da datos
  falsos (con 0→100 %, 100→80 % y 105→60 %: dice «$189 hasta $118.13», y lo real es $200 parejo hasta $125). En pantalla dice
  «aproximado, por revisar» y la marca de $15 a $50 va con texto («cae entre $15 y $50»); falta que use el cálculo real
  (`PriceWithFloors`) o quitarla, según lo que diga el dueño. La curva por caras no lleva piso (con más
  páginas baja, a propósito). Los tramos no se validan para que el margen baje. Control Print no conserva el mínimo de páginas.
- **Para después (tercera revisión del #283):**
  - `PageCosts.Compute` y el probador de curvas usan `PageMargins` sin los pisos (por tinta y por página): el precio por página puede no
    sumar el total. Falta la prueba de que cuadren.
  - El piso por tinta recorre la tinta de 1 en 1 %: con un punto de la curva en un % con decimales puede quedar una bajada de centavos
    dentro de ese 1 %. Y llena el margen de 1 a 400 % en cada cálculo; basta hasta la tinta más alta del trabajo.
  - El precio especial con curvas lleva el mínimo de páginas al total, no página por página.
  - `MinimumApplies` y `MinimoATodos` (sin efecto) se quitan en una limpieza.
- `PrecioNuncaBajaTests` lo revisa con cada modo, los dos alcances del mínimo y el precio especial, con más páginas (de 1 a 40) y con
  más tinta (de 1 % a 100 %), sin el mínimo de páginas (su salto es decisión del dueño, arriba).

