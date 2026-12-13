# Central, paso 6: el cuadre diario (diseño)

> **Propuesta, sin programar** (2026-12-03). Baja a detalle el paso 6 de
> [central-subida-y-cuadre.md](central-subida-y-cuadre.md) («El cuadre diario»), contra el código de `main` de hoy
> (`4fbfdff0`). Lo marcado **«decidido, por revisar»** es recomendación mía que el dueño todavía no contesta. Aquí no se
> enciende nada: el central sigue apagado hasta su compuerta.
>
> **Cómo va** (2026-12-12). El dueño aprobó el diseño. Los pasos 6a (PR #335), 6b (PR #339), 6c (PR #349), 6d, 6e y 6f
> están en marcha con todo el paso 6 completo. Cada paso dejó anotado aquí lo que su código fijó.

## Qué entrega

Dos comprobaciones automáticas, sin que nadie las pida:

1. **La réplica es igual al original.** La tienda manda un resumen de cada tabla; el central calcula el mismo resumen sobre
   su réplica y los compara.
2. **El día cuadra como negocio.** El central corre sobre la réplica el mismo corte del día que ve la tienda, y da lo mismo.

Si algo no coincide, la tienda lo vuelve a subir sola. Si ni así, queda una «diferencia» a la vista y se avisa con palabras
llanas. Nada de esto toca la venta: si el central o el internet fallan, la tienda ni se entera.

El criterio del dueño para este paso: protección y persistencia de los datos, y que sobreviva sin personal técnico en la
tienda. Por eso lo que falla se repara solo o dice qué hacer.

## En una página

- **El resumen** de cada tabla son dos cosas: cuántas filas tiene y una suma de las huellas de sus filas. Lo calcula el
  mismo código en la tienda y en el central, leyendo la base de corrido. No lo llevan los disparadores: el cuadre es la red
  de seguridad de los disparadores y no puede depender de ellos.
- **«El mismo instante» es un número de cambio, no una hora.** La tienda toma el resumen cuando no le queda nada por subir
  y dice en qué cambio va. El central compara solo si su réplica va en ese mismo cambio. Si no, contesta «otro instante»,
  que no es una diferencia.
- **Siempre es completo**: todas las tablas que suben, cada vez. Medido con un año ficticio en la PC de desarrollo: medio
  segundo ([abajo](#7-lo-medido)).
- **Cuándo:** al arrancar el servicio, cada hora si hubo algo que subir, al cerrar el día y, como mucho, cada 24 horas. La
  hora es un punto de partida: se fija con lo que se mida en la PC de la tienda. Corre con prioridad baja, nunca dentro de
  un cobro.
- **Si una tabla no coincide**, la tienda y el central la parten en 256 tramos, encuentran las filas distintas y la tienda
  marca solo esas. Suben por el camino de siempre (los lotes). La reparación nunca escribe en la réplica.
- **Tres rondas sin mejorar** y queda como «diferencia»: aviso en el «!» de la caja, aviso en el central y, cuando exista,
  el latido. La subida sigue igual.
- **El día como negocio:** el corte de hoy y de los 7 días anteriores, partida por partida. El central contesta qué
  partidas no coinciden, nunca importes.
- **El contrato:** una ruta nueva, `POST /api/central/cuadre`, con su propia versión. El protocolo de los lotes no sube.
- **En la base de la tienda no hay migración nueva.** Lo que anota el cuadre son dos números en `Secuencias`, que no sube, y
  uno más por cada tabla que quedó en diferencia.
- **Con versiones distintas** en la tienda y el central no se compara, y se dice. No es una diferencia.

## Lo que encontré en el código y cambia el diseño

1. **Una réplica «en el cambio N» casi nunca es un estado que la tienda haya tenido.** El lote lleva cada fila como está
   al armarlo, y una fila que cambia después toma otra marca (`src/PapeleriaPos.Datos/Central/LotesDeLaTienda.cs`,
   `src/PapeleriaPos.Datos/PorSubir.cs`). Con marcas pendientes, la réplica tiene filas de momentos distintos. Solo cuando la
   bandeja está vacía la réplica debe ser igual a la tienda. Ese es el único momento comparable.
2. **El número de cambio ya da el instante, sin relojes.** La tienda guarda hasta dónde le confirmó el central
   (`LotesDeLaTienda.ConfirmadoAsync`) y el central guarda hasta dónde aplicó, en la misma transacción del lote
   (`__Recibido.Hasta`, `src/PapeleriaPos.Datos/Central/ReceptorDeLotes.cs`).
3. **Hay un solo remitente por tienda.** El trabajador `SubidaAlCentral` manda de uno en uno
   (`src/PapeleriaPos.Servicio/Central/SubidaAlCentral.cs`). Si manda el resumen antes del siguiente lote, nada se mete en
   medio. En el central ya hay un candado por sucursal (`ReceptorDeLotes`, y `LlavesQueNoSirven.EnCurso` en
   `src/PapeleriaPos.Servicio/Central/ApiCentral.cs`).
4. **Lo que anote el cuadre no puede ensuciar la bandeja.** Si su resultado se guardara en una tabla que sube, cada cuadre
   crearía un cambio y pediría otro cuadre. `Secuencias` y `Avisos` no suben (`NoViajanTipos` en
   `src/PapeleriaPos.Datos/LoQueSubeAlCentral.cs`): ahí va.
5. **El corte del día ya corre sobre una réplica tal cual.** `RegistroCorteDelDia` solo pide un `PosDbContext`
   (`src/PapeleriaPos.Datos/RegistroCorteDelDia.cs`). Depende de tres cosas de fuera de la base: la hora (`db.Reloj`), las
   cajas conectadas (en memoria) y si es piloto (configuración). Las tres se pueden fijar. Lo probé: con la hora fija y sin
   cajas conectadas, el corte de la tienda y el de la réplica salen iguales byte por byte ([abajo](#7-lo-medido)).
6. **En el piloto el día no se cierra en el POS**: lo cierra el corte de eleventa (`src/PapeleriaPos.Servicio/ApiCaja.cs`,
   ruta `corte-del-dia/cierre`). «Al cerrar el día» no puede ser el único momento del cuadre.
7. **Volver a subir la tabla entera no quita lo que sobra en el central.** Si la réplica tiene una fila que la tienda ya
   no tiene, subir otra vez todas las de la tienda no la borra. Hace falta comparar llave por llave.
8. **El central reconoce una réplica que es una copia de la base de la tienda, pero solo le quita los disparadores**
   (`ReplicasDelCentral.PrepararAsync`, `src/PapeleriaPos.Datos/Central/ReplicasDelCentral.cs`). Una réplica así traería el
   PIN, las llaves de las cajas y las miniaturas, que nunca deben estar en el central. Sembrar una réplica así no es un
   camino previsto; por si pasa, hay que vaciarlo ahí mismo ([abajo](#lo-que-no-debe-estar-en-el-central)).

## Las decisiones

### 1. La réplica igual al original

**Qué lleva el resumen.** Por cada tabla que sube: su nombre, la lista de sus columnas, cuántas filas tiene y su suma (32
letras y números). Más la cabecera: sucursal, época, estructura, versión del programa y el cambio en que se tomó.

**Qué tablas y columnas.** Las de `LoQueSubeAlCentral`: las tablas que viajan y, de cada una, su llave y las columnas que
suben, ordenadas por nombre. Es la misma lista que vigila el disparador de cambios
(`src/PapeleriaPos.Datos/BandejaDelCentral.cs`). Hoy son 87 tablas y 996 columnas. Sale del modelo: una tabla nueva entra
sola, sin código por tabla.

**Lo que no sube no se compara.** El PIN, las miniaturas, los documentos de clientes y el archivo de las facturas de compra
no entran en la suma. Así una réplica sin ellos cuadra, como prometió el diseño de la subida. Aparte, el central revisa que
de verdad no estén ([abajo](#lo-que-no-debe-estar-en-el-central)).

**Cómo se calcula, igual en los dos lados.** *Decidido, por revisar.*

- Cada fila se lee como la leen los lotes: el valor que guarda SQLite, sin convertir (`ValorDeFila`,
  `src/PapeleriaPos.Nucleo/Central/ContratoDeSubida.cs`).
- Cada valor se escribe en una forma fija: un byte que dice qué es y luego el valor. Nulo: nada más. Entero: 8 bytes. Real:
  sus 8 bytes. Texto: su largo y sus bytes en UTF-8. Bytes: su largo y los bytes. Con el largo delante, «ab» y «c» no se
  confunden con «a» y «bc».
- La huella de la fila es el SHA-256 de todos sus valores en ese orden. De ella se toman los primeros 16 bytes, como dos
  números de 8 bytes.
- La suma de la tabla es cada uno de esos dos números sumado sobre todas las filas, sin acarreo (módulo 2⁶⁴).
- Lo que el código dejó fijo (paso 6a, `src/PapeleriaPos.Nucleo/Central/ContratoDelCuadre.cs`): los números van con el byte
  más significativo primero, y el largo de un texto o de unos bytes ocupa 4 bytes. La suma viaja como esos dos números en
  hexadecimal, así que la de una sola fila son las primeras 32 letras de su SHA-256.

Por qué una suma y no una huella encadenada: no importa el orden de las filas. La tabla se lee una vez, sin ordenar y con
memoria fija, y la misma cuenta sirve para los tramos. No es un candado de seguridad: la tienda ya manda sobre su réplica.
Sirve para encontrar accidentes, y que dos errores se cancelen por casualidad es una entre 2¹²⁸.

El código es uno solo, compartido: lo usa la tienda sobre su base y el central sobre la réplica. Una prueba con valores
fijos impide que alguien lo cambie sin darse cuenta. Si un día tiene que cambiar, sube la versión del cuadre.

**No lo llevan los disparadores.** Llevar la suma al día con disparadores sería más barato, pero fallaría justo cuando hace
falta: si un disparador se pierde, se perdería también su parte de la suma. Leer la base completa cuesta medio segundo.

**El mismo instante.** *Decidido, por revisar.*

- La tienda calcula todo en **una sola lectura** de la base (la misma con que se arma un lote:
  `ReportesDeVentas.EnUnMismoMomentoAsync`, `src/PapeleriaPos.Datos/ReportesDeVentas.cs`). En esa lectura mira su época, hasta
  qué cambio le confirmó el central y que no haya ninguna marca después. Si hay algo por subir, no hay cuadre: primero se
  sube.
- El resumen viaja con ese número (`hasta`) y su época. Las ventas que entren mientras se calcula no cuentan: la lectura
  ve la base como estaba al empezar, y no detiene ningún cobro.
- El trabajador manda el resumen antes que cualquier lote nuevo. Lo natural es hacerlo donde hoy termina una vuelta sin
  nada que subir (`AlDiaAsync`, en `SubidaAlCentral.cs`).
- El central toma el candado de esa sucursal (el de los lotes: un lote y un cuadre nunca se cruzan), abre la réplica y lee
  `__Recibido`. Si la época y el `hasta` son los del resumen, calcula y compara. Si no, contesta **«otro instante»** con el
  suyo.
- «Otro instante» no es una diferencia. Casi siempre es que entró un lote en medio, y se reintenta. Pero si el central va
  **atrás** de lo que ya le había confirmado a la tienda, perdió algo (¿se restauró de un respaldo?): la tienda hace lo
  mismo que ya hace con un «hueco», subir todo con época nueva (`SubirTodoOtraVezAsync`). Así una tienda que vende poco se
  entera en la siguiente hora y no en la siguiente venta. Si la que va atrás es la tienda (una copia vieja puesta a mano),
  la subida ya lo detecta antes de mandar nada (`RegresoAsync`).
- No hay cuadre mientras se sube todo otra vez, con la subida detenida o en pausa, ni en el modo de prueba.

Lo que el código dejó fijo (paso 6c, `src/PapeleriaPos.Servicio/Central/SubidaAlCentral.Cuadre.cs`):

- El cuadre va al final de `AlDiaAsync`: ahí solo se llega con enlace, sin nada detenido y sin nada por subir. Cada petición
  es otra lectura de la base, con su propio `hasta`. Si en esa lectura ya hay algo por subir, no se manda: primero se sube.
- «Otro instante» con el central en la misma época y en el mismo cambio o adelante: se reintenta al minuto, y cada vez al
  doble, hasta una hora.
- «Otro instante» con el central atrás en la misma época: la tienda sube todo con época nueva. Lo mismo si el central no
  tiene la réplica de esa época (contesta la época en ceros, u otra). *Decidido, por revisar:* esto último no estaba dicho
  con esas palabras. Es el mismo caso: el cuadre solo corre cuando esa época ya subió completa, así que el central la tuvo
  y ya no la tiene. `SubirTodoOtraVezAsync` conserva sus topes (3 al día y 10 minutos entre una y otra); pasado el tope la
  subida se detiene con su aviso, como con un hueco.

**Cada cuánto.** *Decidido, por revisar.* Siempre el resumen completo, cuando la tienda está al día y pasa una de estas:

| Cuándo | Por qué |
|---|---|
| La primera vez que queda al día después de arrancar el servicio | Cubre una actualización, una migración, una restauración y la PC que se prende cada mañana |
| Pasó una hora desde el último y hubo algo que subir | Lo del día se comprueba el mismo día |
| Se cerró el día en el POS después del último | El cuadre «del día»; en el piloto no ocurre ([arriba](#lo-que-encontré-en-el-código-y-cambia-el-diseño), punto 6) |
| Pasaron 24 horas desde el último | Una tienda sin movimiento también se comprueba |
| Quedó una corrección pendiente | Se vuelve a cuadrar en cuanto sube, sin esperar la hora |

Entre dos cuadres de una tienda pasa al menos un minuto. Si la PC se apaga en la noche, lo último del día se cuadra a la
mañana siguiente, al arrancar.

Lo que el código dejó fijo (paso 6c). Los tiempos son constantes de `SubidaAlCentral` (`CuadreCadaHora`,
`CuadreAlMenosCada`, `EntreCuadres`), no configuración. «Hubo algo que subir» es que el central aceptó algún lote desde el
último cuadre. El cierre del día se busca en la bitácora (un corte del día hecho después del último cuadre), una vez por
cada vez que sube algo. El primero va también al empezar una época. Un cuadre que no llegó a compararse (sin respuesta,
«otro instante», «espera») se repite al pasar su pausa, sin esperar la hora. Que no toca se decide casi siempre con lo que
hay en memoria, porque se pregunta en cada vuelta de la subida.

**La frecuencia se fija con lo medido en la tienda.** El dueño dijo el 2026-12-03 que le importa más cuidar el procesador
que la memoria, y la PC de servicio de la tienda es mucho más lenta que la de [la medición](#7-lo-medido). «Cada hora» es
el punto de partida: se confirma o se alarga con lo que se mida en la tienda en el paso 9, antes de encender.

**Con prioridad baja y nunca dentro de un cobro.** El cálculo corre en el trabajador de fondo, en un hilo de prioridad
baja, tabla por tabla y soltando el procesador entre una y otra: si una caja pide algo, el servicio la atiende primero. Es
una lectura; no toma el candado de escribir y no va dentro de la petición de ningún cobro.

Paso 6c: el resumen y los tramos se leen en ese hilo (`ResumenDeLaBase.DeLaTiendaAsync`, del 6a). La lectura con que se
marca lo distinto (una tabla, y solo cuando llegó su detalle) corre en el trabajador de fondo, fuera de cualquier cobro y
sin el candado de escribir, pero no en el hilo de prioridad baja: para eso habría que abrir `ResumenDeLaBase.cs`, que este
paso no toca. *Por revisar.*

Cada intento lee la base completa antes de saber si el central contesta: el resumen tiene que ser del instante en que se
manda. Con la tienda sin internet y sin nada por subir, eso es una lectura por hora que no sirve. Se deja así. Si al medir
en la PC de la tienda (paso 9) esa lectura pesa, la salida es preguntarle antes al central con una petición barata.

Esto cambia una frase del diseño aprobado, que decía «al cerrar el día y cada cierto tiempo»: el cierre del día sigue, pero
no es el único momento, porque en el piloto no existe.

### 2. Cuando no coincide

**La tienda repara por el camino de siempre.** La reparación no escribe en la réplica: solo pone marcas en la bandeja de
la tienda, y lo marcado sube en lotes normales, con todas sus defensas. *Decidido, por revisar.*

1. **Primera petición: el resumen.** El central contesta qué tablas no coinciden. Lo normal es que ninguna, y ahí acaba.
2. **Segunda petición: los tramos.** De cada tabla distinta, la tienda manda 256 tramos: las filas se reparten por el
   primer byte de la huella de su llave, y de cada tramo van sus filas y su suma. Es otra lectura, con su propio `hasta`.
3. **El central contesta el detalle.** De los tramos que no coinciden, sus llaves con la huella de cada fila. Hasta 20,000
   llaves y 3 MB por respuesta: es un techo que nunca se pasa (paso 6b). Cada tramo va entero o no va. Si no cupieron todos,
   lo dice; si no cupo ni uno, la tabla va sin tramos.
4. **La tienda marca.** Compara ese detalle con sus filas y marca en `PorSubir`: las filas que el central no tiene o tiene
   distintas, y las llaves que el central tiene y la tienda no. Una marca de una fila que ya no existe sube como «borrado»
   (así funcionan ya los lotes, `LotesDeLaTienda.cs`). Si el detalle no cupo, además marca la tabla entera
   (`MigracionesQueEscriben.MarcarTablasAsync`, que ya existe): es más barato que pedir el resto por partes. Lo mismo si no
   llegó ningún tramo. Eso sube lo que al central le falta o tiene distinto; lo que le sobra en un tramo que nunca cabe no se
   corrige así, y termina como diferencia, con su aviso y su remedio.
5. **Sube y se vuelve a cuadrar.** En cuanto queda al día, otro resumen. Eso es una ronda.

Esto afina el diseño aprobado, que decía «la tienda vuelve a marcar esa tabla y la sube otra vez». Por tramos se arregla
también lo que sobra en el central (punto 7 de lo encontrado) y no se sube un historial entero por una fila.

**Cuántas veces.** Una tabla que lleva **tres rondas seguidas sin mejorar** (los mismos tramos distintos, o más) queda
como «diferencia». Una ronda que mejora no cuenta. Como tope, 20 rondas por tienda al día. Al cambiar de época o reiniciar
el servicio, la cuenta empieza de cero.

El aviso del central lo decide el central con los cuadres que guardó, no con lo que diga la tienda (paso 6b,
`CuadreDelCentral.SinCorregirse`). Para él, una ronda de una tabla es un cambio (`hasta`) en que no coincidió y llegaron sus
tramos: la tienda los manda una vez por cada intento de corregir. Mejoró si quedó en menos tramos distintos que en la ronda
anterior. Un cambio en que no llegaron sus tramos (la primera petición, o una tabla que espera su turno entre las 16) ni
cuenta ni corta la cuenta; uno en que coincidió la empieza de nuevo. Avisa en la tercera ronda seguida sin mejorar, que es el
cuarto cambio con tramos contando el que la encontró. Su cuenta no se reinicia con el servicio: sale de `central.db`. Para
el paso 6c: la ronda cuenta aunque a la tienda no le haya llegado el detalle, porque el cuadre se guarda antes de contestar.
Si la respuesta se pierde y la tienda reintenta con los tramos en otro cambio, cuatro así dan la diferencia sin que haya
podido corregir nada: el lado de la tienda lo tiene que cuidar.

**Cómo lo lleva la tienda** (paso 6c, `SubidaAlCentral.Cuadre.cs` y `BandejaDelCentral.MarcarLoDistintoAsync`).

- **La ronda de una tabla** es un cambio (`hasta`) en que la tienda mandó sus tramos y el central contestó que no coincide.
  Su medida es en cuántos tramos vino el detalle. Mejoró si es menor que la de la ronda anterior. Es la regla del central,
  y los dos llegan a la diferencia en el cuarto cambio con tramos. Una salvedad: cuando el detalle no cupo, la tienda no
  sabe en cuántos tramos no coincide (el central sí) y lo cuenta como «más que todos». Ahí las dos cuentas pueden ir una
  ronda desfasadas. No estorba: el aviso del central lo decide el central, y el de la tienda, la tienda.
- **Qué marca.** Con el detalle completo, solo llaves: las filas de la tienda que el central no tiene o tiene con otra
  huella, y las llaves que el central tiene y la tienda no. Con `completo: false`, lo que sí llegó se marca igual por llave
  (es lo único que corrige lo que sobra en el central) y además la tabla entera. Sin ningún tramo, o si la tabla ni viene
  en el detalle, la tabla entera. Y si el detalle cabe pero a la tienda le tocaría marcar más de 20,000 filas (al central
  le falta casi toda una tabla grande), marca la tabla entera de una sola orden, y por llave solo lo que el central tiene
  de más.
- **A lo más 16 tablas con tramos por petición.** Si hay más, las demás van en otra petición de la misma vuelta, mientras
  no se haya marcado nada. En cuanto se marca algo, primero se sube.
- **Tres rondas seguidas sin mejorar:** la tabla queda en diferencia. La tienda deja de mandar sus tramos y de marcarla,
  pone el aviso y sigue subiendo y cuadrando lo demás. Sale de la diferencia cuando un cuadre la compara y coincide. Nunca
  sube todo otra vez por su cuenta.
- **Un reinicio no la saca de la diferencia.** La PC de la tienda se apaga cada noche. Por eso cada tabla en diferencia
  queda anotada en `Secuencias` (`cuadre:diferencia:<tabla>`), y al prender la tienda sigue «solo avisa»: no manda sus
  tramos ni la marca. Sin esto, cada mañana volvería a intentar tres rondas, y con un detalle que no cabe eso es la tabla
  entera subida hasta tres veces al día. La nota se quita cuando la tabla coincide y al desenlazar.
- **Una época nueva sí empieza de cero.** La nota lleva su época, y la de otra época no cuenta. Al empezar una época se
  sube todo (es lo que hace el remedio del dueño, o una restauración), así que la tabla tiene otra vez sus tres rondas. El
  aviso se queda hasta que un cuadre coincida.
- **El detalle repetido en el mismo cambio.** Si el detalle de una tabla vuelve en el mismo `hasta` que su ronda anterior,
  lo que se marcó entonces no subió nada (si no, el cambio sería otro). La tienda lo cuenta como una ronda sin mejorar; el
  central, como la misma ronda. Así la tienda no se queda marcando lo mismo sin fin, y puede llegar a la diferencia antes
  que el central. *Decidido, por revisar.*
- **Si se pierde la respuesta de los tramos.** El central guarda el cuadre antes de contestar, así que pudo contar esa
  ronda. La tienda recuerda en qué cambio y de qué tablas mandó tramos sin respuesta. Si al reintentar sigue en ese cambio,
  manda los mismos tramos: para el central es la misma ronda. Si ya va en otro cambio, no los vuelve a pedir: marca esas
  tablas enteras, cuenta la ronda como suya y sube. Así cada ronda que el central pudo contar lleva un intento de corregir
  de la tienda. Solo se recuerda lo que pudo quedar guardado: sin respuesta, cortada, un 5xx que no sea 503 o un 200 que no
  se entiende. Un 429, un 503 o un 4xx no dejan nada guardado.
- **El tope de 20 al día** cuenta los cuadres en que hubo alguna ronda, no las tablas. Pasado el tope no se mandan tramos
  ni se marca nada hasta que salgan de las últimas 24 horas, tampoco por una respuesta perdida. Los cuadres siguen, y lo
  dice una vez en el registro.
- **Lo demás va en memoria.** Fuera de las tablas en diferencia, al reiniciar el servicio la tienda empieza de cero: las
  que se estaban corrigiendo vuelven a contar sus rondas, y el primer cuadre repone cuáles son. La cuenta del central no se
  reinicia. Una respuesta de tramos perdida justo antes de un reinicio no se recuerda, y el central pudo contar una ronda de
  más; tendría que pasar tres veces seguidas para dar una diferencia que nadie intentó corregir.

**El respaldo por tiempo** (paso 6b). Las rondas pueden no juntarse nunca: la petición de los tramos falla siempre, los
tramos distintos suben y bajan, o entre una ronda y la siguiente llegan más resúmenes de los que el central mira para
contar. Por eso, si los cuadres de una sucursal llevan **más de 36 horas saliendo distintos** sin que ninguno cuadre en
medio, es una diferencia aunque ninguna tabla haya juntado sus rondas: el mismo aviso, con las tablas distintas de ese
momento, puesto al guardar ese cuadre. Las 36 horas corren desde el primer cuadre que salió distinto después del último que
cuadró, o desde el primero que se comparó; así nunca avisa a la primera, y la tienda tiene con qué corregirse sola. No
depende de cuántos cuadres se miran para contar rondas. Si la tienda estuvo apagada en medio (un fin de semana), el aviso
puede salir en su primer cuadre al volver, y se quita solo cuando esas tablas coinciden.

**Lo que no se comparó no dice nada** (paso 6b). Una tabla que no se comparó en un cuadre (la tienda la resume con otras
columnas, o no la mandó) ni cuenta, ni corta la cuenta, ni quita el aviso, aunque en ese cuadre otra tabla salga distinta o
todo lo demás coincida. El aviso se quita solo cuando las tablas que estaban en diferencia se compararon y coinciden: un
`cuadra` en que alguna de ellas no se comparó lo deja puesto. Para eso el central pasa de un cuadre al siguiente qué tablas
siguen distintas, desde cuándo y cuáles ya son una diferencia (`CuadreDelCentral.SiguenDistintas`). Tampoco corta las 36
horas de esa tabla: si dejó de compararse en medio y vuelve a salir distinta, cuenta desde que empezó. Al cambiar de época el
tiempo empieza de cero y lo que solo salía distinto se olvida, pero lo que ya era una diferencia lo sigue siendo hasta que
se compare y coincida. Hay una salida más: una tabla que deja de estar en el modelo del central (una actualización la quitó)
ya no está entre las que siguen, y si era la única en diferencia el aviso se quita sin que se haya comparado. No queda con
qué compararla.

**La diferencia, y quién se entera.**

- **En la tienda:** un aviso en el «!» de la caja, que es el puerto genérico de los avisos (módulo «Central», nivel
  atención, `src/PapeleriaPos.Nucleo/Avisos/Aviso.cs`). Dice: «La copia del central no coincide con la tienda. Lo de la
  tienda está completo y se sigue vendiendo normal. No se pudo corregir solo en: Ventas, Cobros. Avísale al dueño.» Dice
  «al dueño», como los demás avisos de la caja. Nombres de tablas, nunca importes ni cantidades. Se quita solo cuando un
  cuadre coincide. Su clave empieza con `cuadre:` para que no lo borre la limpieza de avisos de la subida
  (`SubidaAlCentral.Avisos`), y se quita al desenlazar. Paso 6c: la clave es `cuadre:diferencia` y la primera frase es su
  título. Mientras no se compare (versiones distintas, un central que no cuadra) el aviso se queda como estaba. Al
  desenlazar se quitan también todas las notas del cuadre en `Secuencias`.
- **En el central:** un aviso en `central.db` (`AvisoDelCentral`, uno por sucursal y motivo mientras dure, como los que ya
  hay; `src/PapeleriaPos.Datos/Central/CentralDbContext.cs`). Se ve con `central-avisos`. Anotado, sin cambiarlo aquí: el
  avisador escribe «Aviso para el dueño» en el registro al crear el aviso, antes de que se confirme la transacción. Si esa
  falla y se contesta 503, el registro dice un aviso que no quedó guardado.
- **El latido** (Healthchecks, paso 8): este paso deja lista una sola consulta que dice si alguna sucursal tiene una
  diferencia sin resolver, lleva demasiado sin cuadre, nunca se ha comparado o su réplica no se deja leer, y por cuál de esas
  falla. El paso 8 la usa para marcar «falla». Sin importes.
- **Telegram** sigue en pausa: no se usa.

**La subida no se detiene por una diferencia.** Una réplica con una fila distinta sigue siendo un respaldo mejor que
ninguno.

**Qué se arregla solo y qué necesita a alguien.**

| Lo que pasó | Qué hace el sistema | ¿Necesita a alguien? |
|---|---|---|
| Una fila no se marcó (un disparador que faltó, una migración sin declarar) | La encuentra por tramos y la sube | No |
| Sobra una fila en el central | La marca y sube como borrado | No |
| El central se restauró y va atrás | Subida completa con época nueva (ya existe) | No |
| La base de la tienda se restauró | Época nueva (ya existe); se cuadra al terminar | No |
| Sin internet, central ocupado o apagado | Se reintenta después; no cuenta como diferencia | No |
| Versiones distintas en tienda y central | Espera y lo dice; compara al emparejarse | Solo actualizar, si dura más de 7 días |
| Una tabla que no se compara (un lado la resume con otras columnas) | Lo demás se compara; lo dice en `sinComparar` | Solo actualizar, si dura más de 7 días |
| Algo que no debía subir está en la réplica | El central lo vacía al preparar la réplica, lo revisa cada día y deja aviso | Solo enterarse |
| Tres rondas sin mejorar | Aviso en la tienda y en el central. No se pierde nada: la base de la tienda está completa y la subida sigue | **Sí:** el cajero le avisa al dueño, y el dueño desenlaza y vuelve a enlazar la tienda (los pasos, abajo de esta tabla) |
| Una fila que apunta a otra que no existe | Aviso en el central | **Sí** |
| La réplica está dañada | Ya existe: 503 y aviso `ReplicaDanada`; no hay cuadre | **Sí** |
| La réplica recibe lotes pero el cuadre no la puede leer | 503 y un aviso propio del cuadre; se quita cuando un cuadre la lee entera. El latido falla si la tienda lo intenta otra vez pasadas 36 horas y sigue igual | **Sí** |
| Una sucursal manda resúmenes y ninguno se ha comparado nunca | Lo dice el estado, con desde cuándo. El latido falla si pasados 7 días sigue llegando algo suyo | **Sí** |

**Qué hace la persona con una diferencia que no se corrigió sola.** Nada urgente.
Mientras tanto no se pierde nada: la base de la tienda está completa, se sigue vendiendo y la subida sigue. Lo único que
falta es que la copia del central quede idéntica.

1. **En la tienda,** quien vea el aviso solo le avisa al dueño. No tiene que tocar nada.
2. **El dueño** desenlaza la tienda y la vuelve a enlazar, en la tarjeta «Central» de Configuración, con un código nuevo
   del central (`central-codigo --reenlazar`). Es el remedio que ya existe: empieza una época nueva y sube todo, y el
   central aparta la réplica de antes.
3. El cuadre siguiente comprueba que quedó igual, y el aviso se quita solo.

Si quiere saber qué fue antes de volver a enlazar, `central-cuadre` dice la tabla, cuántas filas y la causa probable
([abajo](#6-lo-que-se-ve)).

**No se sube todo otra vez de forma automática como último recurso.** *Decidido, por revisar* (es la
[pregunta 2](#preguntas-para-el-dueño)). Cada época nueva aparta una réplica, el central guarda cinco y con cinco espera a
que alguien las borre a mano (`ReceptorDeLotes.ApartadasMaximas`). Y si la causa fuera un error del programa, subir todo
daría la misma diferencia.

**Las filas quitadas por un choque.** Cuando el central quita una fila por un duplicado, lo anota (`FilasQuitadas`, en
`central.db`). Si esa fila sigue en la tienda, el cuadre la ve como «solo en la tienda» y la vuelve a subir. Si choca otra
vez, no mejora y a la tercera ronda es una diferencia: `central-cuadre` la enseña junto a su renglón de `FilasQuitadas`,
que es la causa. Cuando la tabla cuadra, sus renglones de `FilasQuitadas` ya no dicen nada y se borran.

**Las referencias.** El diseño de la subida dejó dicho que la réplica no revisa las referencias al escribir y que las
revisa el cuadre. En cada cuadre el central corre la revisión de SQLite (`PRAGMA foreign_key_check`) sobre la réplica y
cuenta solo las que van entre tablas y columnas que suben. Si las tablas coinciden y aun así hay una fila suelta, es que la
tienda la tiene igual: no se inventa la fila que falta, se avisa.

#### Lo que no debe estar en el central

**Sembrar una réplica con una copia de la base de la tienda no es un camino previsto.** El diseño de la subida lo tuvo
como plan B para la primera subida y lo descartó al medir: subir todo toma minutos
([central-subida-y-cuadre.md](central-subida-y-cuadre.md), «Primera subida» y «Lo medido» del paso 5). Una copia de la base
de la tienda lleva los PIN y las llaves de las cajas, y **no debe salir de la tienda**. Una réplica nace de la plantilla
del central y se llena con lotes.

*Decidido, por revisar.* Aun así el central se defiende, en dos momentos. Lo que cuida son las columnas que nunca suben,
las de `NoSubenColumnas` (`LoQueSubeAlCentral.cs`): el PIN, los intentos fallidos, la llave de cada caja, las miniaturas y
los documentos.

- **Al preparar la réplica, de inmediato.** Una copia de la base de la tienda se reconoce porque trae disparadores
  (`ReplicasDelCentral.PrepararAsync`, que hoy solo se los quita). Ahí mismo, antes de que esa réplica reciba un lote o
  alguien la consulte, se vacían esas columnas. Se borran con `secure_delete`, para que no queden en las páginas libres
  del archivo, y queda un aviso con la tabla y la columna, nunca con el contenido. No puede esperar al cuadre: el primero
  solo ocurre con la tienda al día y la misma estructura, y pueden pasar días.
- **Cada día, como comprobación.** En el primer cuadre del día de cada sucursal, el central revisa que sigan vacías. Si
  encuentra algo, lo vacía igual y avisa.

Son las únicas veces que este paso escribe en una réplica, y ninguna depende de lo que diga la tienda. El dueño decidió que
el PIN y las miniaturas nunca suben: esto lo comprueba.

Las tablas que no viajan (`NoViajanTipos`: Telegram, avisos, búsquedas, la bandeja) no se comparan ni se tocan. No guardan
secretos ni documentos de clientes, y una migración puede sembrarlas distinto en cada réplica: compararlas con la plantilla
daría avisos falsos.

### 3. El día cuadra como negocio

**Se reutiliza el corte del día tal cual.** `RegistroCorteDelDia.ArmarAsync` en los dos lados, con lo mismo: la sucursal, el
día, sin cajas conectadas, con departamentos y con utilidad. No se escribe una segunda cuenta: si hubiera dos, lo que no
cuadraría sería el programa consigo mismo.

**Qué necesita la réplica.**

- Un `PosDbContext` sobre el archivo de la réplica, de solo lectura (`ReplicasDelCentral.Cadena`).
- **La hora de la tienda, no la del central.** La tienda manda cuándo tomó el resumen (`tomadoUtc`) y el central arma el
  corte con el reloj fijo en esa hora (`PosDbContext.Reloj` se puede fijar al crear el contexto,
  `src/PapeleriaPos.Datos/PosDbContext.cs`). Así «hoy», «de otro día» y lo esperado de un turno abierto dan lo mismo.
- **Si es piloto**, lo dice la tienda (sale de su configuración, `OpcionesEleventa.CorteEnEleventa`).
- Que suban todas las tablas que lee el corte. Hoy suben: lo demuestra que el corte sale idéntico. Una prueba lo deja fijo.

**Qué días.** Hoy y los 7 anteriores, en cada cuadre, en la misma lectura que el resumen. Cubre el fin de semana cerrado, la
transferencia que se verifica días después y la tienda que estuvo sin internet. Los días más viejos los cuida la
comparación de filas.

**Qué se compara.** El corte se pasa a una lista de **partidas**: un nombre y un número entero. *Decidido, por revisar.*

- Ventas: tickets y vendido.
- Cobros: efectivo, tarjeta, transferencia, fiado, transferencias por verificar y rechazadas.
- Movimientos: entradas, y salidas (cuántas y cuánto).
- Devoluciones, cancelaciones y abonos (cuántos y cuánto). Impresiones.
- Cortes: por cada turno, tickets, vendido, tarjeta, transferencia, esperado, contado, diferencia y si cerró.
- Por departamento, artículo común y utilidad (venta, costo, servicios sin costo).

No entran los textos ni lo que depende del momento: nombres, «por qué no se cierra», avisos, la cuenta de copias. Una prueba
obliga a que cada número nuevo del corte (`CorteDelDiaDto`, `src/PapeleriaPos.Nucleo/Contratos/Contratos.cs`) esté entre
las partidas o excluido a propósito.

**Cómo se dice una diferencia sin enseñar importes.**

- El central contesta el día y el **nombre** de las partidas que no coinciden: «2026-12-03: cobros en efectivo». Nunca
  cuánto.
- El aviso de la tienda, la tarjeta, el registro del servicio, los avisos del central y el latido llevan solo eso.
- El cuadre no guarda importes en `central.db`. Quien investiga pide el corte de ese día en la tienda (su pantalla de
  siempre, con su permiso) y en el central (`central-cuadre --dia … --con-importes`, escrito a propósito).
- La tienda sí manda sus números al central para que compare. No expone nada nuevo: son cuentas sobre filas que ya subieron,
  por el mismo canal y con la misma llave.

**Para qué sirve si las filas ya coinciden.** Comprueba otra cosa: que el corte, corrido sobre una réplica, da lo que ve la
tienda. Eso es lo que enseñará el panel. Si un día el corte leyera algo que no sube, las filas cuadrarían y el día no.

**Solo con la misma versión del programa.** La cuenta del corte puede cambiar entre versiones. Con versiones distintas se
dice «el día, sin comparar» ([abajo](#4-el-contrato)).

**La sucursal que casi no vende en el POS.** Su día en el POS es casi cero, y cero es igual a cero: el día «cuadra» sin
decir gran cosa. Lo que la protege es la comparación de filas, que cubre todo lo que tenga (catálogo, inventario,
impresiones, historial). Este cuadre compara el POS con su copia; **no** compara eleventa con el POS, que es trabajo del
puente. Cuando las ventas de eleventa lleguen al historial del POS, sus tablas entran solas en la comparación de filas,
porque es genérica. En la base ficticia de la medición ya van las tablas del historial y se compararon. Si además se quiere
como partida del día, es una partida más.

**Lo que el código dejó fijo (paso 6d).**

- **Un solo código para los dos lados**, `src/PapeleriaPos.Datos/Central/DiasDelCuadre.cs`: arma el corte de los 8 días con
  el reloj fijo en `tomadoUtc` y con el «piloto» que dice la tienda. La tienda lo corre dentro de la lectura de su resumen
  (`ResumenDeLaBase.DeLaTiendaAsync`), con la misma prioridad baja. El central lo corre sobre la réplica, con el candado de
  la sucursal y la conexión abierta solo para leer (`PRAGMA query_only`). Una prueba comprueba que cuadrar no escribe en la
  réplica.
- **Las partidas** (`src/PapeleriaPos.Nucleo/Central/PartidasDelCorte.cs`). De nombre fijo: `ventas.tickets` y
  `ventas.vendido`; `cobros.efectivo`, `.tarjeta`, `.transferencia`, `.fiado`, `.porVerificar`, `.rechazadas` y
  `.rechazadasImporte`; `movimientos.entradas`, `.salidas` y `.salidasImporte`; `devoluciones`, `cancelaciones` y `abonos`
  (cuántos e importe); `impresiones.importe`; `dia.cerrado`; `turnos.cuantos`; `utilidad.venta`, `.costo` y
  `.serviciosSinCosto`; `departamentos.cuantos`, `.impresiones`, `.impresionesCosto` y `.articuloComun`. Por turno,
  `turnos.<Id>.` con tickets, vendido, tarjeta, transferencia, esperado, contado, diferencia, cerrado y contingencia. Por
  departamento, `departamentos.<huella>.venta` y `.costo`.
- Un sí o un no va como 1 o 0. Lo que el corte no trae (lo contado de un turno abierto) no es una partida en cero: no está.
  Una partida que está en un lado y en el otro no, no coincide.
- **Lo excluido** lleva su razón en el código, propiedad por propiedad: textos y nombres, horas, lo que depende del momento
  y lo que sale de otras partidas (la utilidad y el margen salen de la venta y del costo).
- **Cómo se dice:** `PartidasDelCorte.EnPalabras` da «2026-12-03 (cobros en efectivo, lo vendido)». De un turno o de un
  departamento no dice cuál («lo esperado de un turno»). A lo más 6 partidas por día, y de las demás cuántas son.
- **Lo que el corte lee sí sube.** Una prueba le pregunta a SQLite qué tablas y qué columnas lee el corte de los 8 días (con
  devoluciones, cortando aquí y en eleventa, y con el rastreo de copias encendido) y las busca entre las que suben
  (`ResumenDeLaBase.Tablas`). Hoy lee 19 tablas y todas suben. Lee 4 columnas que no suben: el PIN, los intentos y el
  bloqueo de un usuario, y la llave del equipo de una caja. Llegan con la fila entera y ninguna partida las usa. Están
  anotadas en la prueba con su razón, y la prueba comprueba que el día coincide aunque la tienda y la réplica tengan ahí
  valores distintos.

Lo que decidí al programarlo. *Decidido, por revisar.*

1. **Los nombres de las partidas** de arriba. Tres no estaban en la lista del diseño: `dia.cerrado`, `turnos.cuantos` y
   `contingencia` de cada turno.
2. **El nombre de un departamento no viaja en el nombre de su partida:** va una huella de 16 caracteres. Dos departamentos
   con el mismo nombre suman en la misma partida.
3. **Un nombre de partida que este programa no conoce** se dice «desconocida». Su texto lo eligió quien lo mandó: no se
   guarda ni se repite.
4. **Los días van solo en la petición sin tramos.** Mientras una tabla se corrige con tramos, esa petición no lleva días.
5. **Se comparan solo las fechas que armaron los dos lados.** Con la misma versión y la misma hora son las mismas 8.
6. **Si el corte no se puede armar**, el día queda sin comparar y las filas se comparan igual. En la tienda: manda `dias`
   vacío y lo deja en su registro. En el central: lo deja en su registro, con el tipo de la falla y nada más.
7. **El aviso del día se pone solo con las filas iguales.** Con tablas distintas, que el día no coincida es lo esperado y se
   arregla al corregirlas. Lo quita solo un cuadre que comparó el día y coincide, también después de un reinicio.
8. **La tienda no puede corregir un día que no coincide con las filas iguales:** no hay fila que volver a subir. Solo
   avisa, sin rondas y con su cadencia normal. Queda como «diferencia» sin tablas, con los días en
   `SubidaAlCentral.Cuadre.Dias`, para la tarjeta del paso 6e.
9. **Un `distinto` que solo es del día cuenta como cuadre comparado** para el plazo de 36 horas: las tablas sí cuadraron.
10. **Un día con más de 1,000 partidas no se manda ni se compara**, en ninguno de los dos lados; los demás días sí. Harían
    falta más de cien turnos en un día. Si se mandara, el central rechazaría el resumen entero, con todo y sus filas.

### 4. El contrato

**Una ruta nueva: `POST /api/central/cuadre`.** Igual que los lotes: `Authorization: Bearer <llave>`, JSON con gzip. Sus
tipos van en un archivo nuevo, `src/PapeleriaPos.Nucleo/Central/ContratoDelCuadre.cs`.

```json
{
  "cuadre": 1,
  "sucursal": "5f0c1d2e-3a4b-4c5d-8e6f-708192a3b4c5",
  "epoca": "0a1b2c3d-4e5f-4061-8273-8495a6b7c8d9",
  "estructura": "20261201043502_NumeroDelDia",
  "programa": "1.0.160",
  "hasta": 1712,
  "tomadoUtc": "2026-12-04T02:10:11Z",
  "piloto": true,
  "cobraEnEleventa": true,
  "tablas": [
    { "tabla": "Marcas", "columnas": ["Id", "Nombre", "Version"], "filas": 12, "suma": "9f2c41d0…" }
  ],
  "dias": [ { "fecha": "2026-12-03", "partidas": { "ventas.tickets": 58, "cobros.efectivo": 123400 } } ],
  "tramos": [ { "tabla": "Marcas", "tramos": [[0, "0000…"], [1, "51ab…"]] } ]
}
```

`tramos` va solo en la segunda petición, con los 256 de cada tabla.

**Dos datos de eleventa, y no son lo mismo.** `piloto` dice que la tienda **corta** en eleventa (el corte del día se hace
allá; `OpcionesEleventa.CorteEnEleventa`). No dice que cobre allá: una tienda puede cobrar en eleventa y ya cortar en el POS.
Es el dato que necesita la cuenta del día. `cobraEnEleventa` (paso 6c) es aparte y opcional: si esta tienda cobra en
eleventa (`OpcionesEleventa.Piloto`), es decir, si parte de su venta no está en la réplica. Lo pidió el diseño del panel
([central-panel.md](central-panel.md)). El central lo acepta y todavía no lo guarda ni lo usa: guardarlo es del panel. Una
tienda de antes no lo manda, y eso es «no se sabe».

Lo que contesta el central:

```json
{
  "resultado": "distinto",
  "epoca": "0a1b2c3d-4e5f-4061-8273-8495a6b7c8d9",
  "hasta": 1712,
  "ahoraUtc": "2026-12-04T02:10:13Z",
  "distintas": ["Marcas"],
  "sinComparar": [],
  "dias": [ { "fecha": "2026-12-03", "partidas": ["cobros.efectivo"] } ],
  "diasComparados": 8,
  "detalle": [ { "tabla": "Marcas", "completo": true,
                 "tramos": [ { "tramo": 1, "llaves": [[["0F8FAD5B-…"], "a41c…"]] } ] } ]
}
```

| `resultado` | Qué significa | Qué hace la tienda |
|---|---|---|
| `cuadra` | Todo lo comparado coincide | Lo anota; quita su aviso si lo había |
| `distinto` | Hay tablas o partidas que no coinciden | Pide el detalle, marca y sube. Si solo es el día, avisa |
| `otroInstante` | La réplica va en otro cambio o en otra época | Reintenta; si el central va atrás, sube todo |
| `sinComparar` | Versiones distintas | Lo dice en la tarjeta; reintenta al día siguiente |
| `espera` | El central no conoce esa estructura o esa versión del cuadre | Reintenta después, como la cuarentena |

Lo que el código dejó fijo (paso 6b, `src/PapeleriaPos.Datos/Central/CuadreDelCentral.cs` y la ruta en `ApiCentral.cs`):

- Los cinco resultados se contestan con 200: son respuestas, no fallas. Lo demás no es un resultado: 401 sin llave, 403 con
  la llave de otra sucursal, 413 si pesa de más, 400 si no es gzip o no se lee, 422 si su forma no sirve, 429 si pasa del
  tope o ya hay otro cuadre de esa sucursal a medias, y 503 si la réplica está dañada o no se pudo leer, o si `central.db`
  no se dejó escribir. Con un 503 no queda nada a medio guardar: el cuadre, sus avisos y lo que borra van en una sola
  transacción. El motivo de un 400 o de un 422 es fijo: nunca repite lo que llegó.
- `otroInstante` también cuando la sucursal todavía no tiene réplica: la época va en ceros y `hasta` en 0. Y con cualquier
  época que no sea la de la réplica, sea una vieja ya apartada o una que el central nunca vio: el cuadre no consulta las
  épocas apartadas (rechazar una época apartada es cosa de los lotes).
- `cuadra` es «todo lo comparado coincide». Las tablas que no se compararon van en `sinComparar`: las que la tienda resume
  con otras columnas, las que el central no conoce y las que la tienda no mandó. Si no quedó ninguna que comparar, el
  resultado es `sinComparar`. En `central.db` se guardan solo las que son del modelo del central; de las que no conoce,
  cuántas. A la tienda sí le vuelven todas: son los nombres que ella mandó.
- Las 20,000 llaves del detalle son entre todas las tablas de una respuesta, y además el detalle pesa a lo más 3 MB
  (`BytesDelDetalleMaximos`); lo demás de la respuesta cabe de sobra en lo que falta para los 4 MB. Los dos son techos
  duros: un tramo que no cabe no va, aunque no vaya ningún otro, y entonces su tabla va con `completo: false`. Una tabla
  que llegó con sus tramos y coincide en todos va con `completo: true` y sin tramos.
- `dias` se compara desde el paso 6d: el central arma el corte sobre la réplica y contesta, de cada día que no coincide, su
  fecha y los nombres de sus partidas. Solo con la misma versión del programa (`programa`) y solo en un cuadre que se
  comparó. Un día que no coincide da `distinto`, aunque todas las tablas coincidan.
- `diasComparados` (paso 6d, opcional): cuántos días comparó. Va solo si comparó alguno. Sin él, la respuesta no dice nada
  del día: `dias` vacío no es «el día coincide». En `central.db` tiene tres valores. Nada: el resumen no traía `dias` (una
  petición con tramos, o una tienda de antes). Cero: traía `dias` y no se comparó ninguno (otra versión, `dias` vacío, o el
  corte no se pudo armar). O el número de días comparados.
- El tope por hora va por sucursal: se cuenta con la sucursal de la llave, ya revisada. Contesta `Retry-After` con lo que
  falta de esa hora; otro cuadre a medias, con 5 segundos. Tiene que ser 1 o más (`Central:CuadresPorHora`): con cero nadie
  podría cuadrar nunca, así que el central no arranca y lo dice.
- «Uno a la vez por sucursal» es un pase del cuadre, que la ruta toma antes de leer el cuerpo: el segundo recibe 429 sin que
  se lea lo que mandó. Es aparte de la cuenta de los lotes: un lote que llega a medio cuadre espera el candado y entra al
  terminar, nunca se rechaza por el cuadre.

Lo que el código dejó fijo del lado de la tienda (paso 6c, `SubidaAlCentral.Cuadre.cs`):

- **404:** el central todavía no cuadra. Se pregunta otra vez a las 24 horas.
- **429 y 503:** se espera lo que diga `Retry-After`, con la misma regla que los lotes.
- **Cualquier otra cosa** (sin conexión, otro código, un 200 que no es del contrato): «no hubo cuadre». Se repite al
  minuto, y cada vez al doble, hasta una hora.
- **`espera`:** se repite a los 15 minutos, como la cuarentena. La tarjeta dice «versiones distintas».
- **`sinComparar`:** se repite a las 24 horas. Una tabla que viene en `sinComparar` dentro de un cuadre que sí se comparó
  se queda como venía, y no se piden sus tramos.
- **El plazo** es de 2 minutos para toda la petición, también para leer la respuesta.
- **El día (paso 6d):** la tienda manda `dias` en la petición sin tramos, leídos en la misma lectura que el resumen. Si no
  pudo armar su corte, manda `dias` vacío y las filas se cuadran igual. Un día que no coincide con las filas iguales pone el
  aviso `cuadre:dia` («El corte del día no da lo mismo en el central»), con el día y las partidas en palabras. Se quita
  cuando un cuadre compara el día y coincide.
- **`ahoraUtc` (paso 6d):** se revisa con cada respuesta del contrato, sea cual sea su resultado
  ([el reloj de la PC](#5-casos-difíciles)).
- `tomadoUtc` es el reloj de la PC, y `programa` la versión del programa; si no tiene la forma del contrato, «0».

**La versión del protocolo no sube.** `ContratoDeSubida.Protocolo` se queda en 1: subirlo mandaría a cuarentena los lotes
de una tienda nueva contra un central viejo, sin razón. El cuadre lleva su propio número (`"cuadre": 1`).

**Tienda vieja y central nuevo.** La tienda no manda resúmenes. El central lo ve («sin cuadre: la tienda todavía no lo
manda») y no avisa por eso. Los lotes siguen.

**Tienda nueva y central viejo.** La ruta no existe: 404. La tienda lo toma como «el central todavía no cuadra», lo dice en
la tarjeta y reintenta al día siguiente. Los lotes siguen. No debería pasar, porque el central se actualiza primero.

**Versiones distintas, las dos con cuadre.** *Decidido, por revisar.* Las filas se comparan solo si la estructura (la última
migración) es la misma en los dos lados, y el día solo si es la misma versión del programa. Por qué: el central migra sus
réplicas antes de que la tienda se actualice, y una migración puede dejar filas distintas hasta que la tienda también migre.
Comparar ahí daría diferencias falsas y resubidas inútiles. No se pierde nada por esperar: el cuadre compara el estado
entero, así que lo que haya pasado mientras tanto se encuentra en el primer cuadre con versiones iguales. Si pasan 7 días
así, aviso de actualizar. Si en el ensayo las versiones pasan mucho tiempo distintas, hay un afinado posible: comparar las
tablas que ninguna migración de por medio tocó, que ya están declaradas en `MigracionesQueEscriben`.

**Lo que el central no le cree a la tienda.**

- **Quién es:** la sucursal sale de la llave. Un cuerpo que dice otra, 403, como en los lotes.
- **Que cuadra:** lo decide el central, calculando sobre su réplica. Un «ya lo corregí» no existe: una diferencia se
  resuelve solo con un cuadre que coincide.
- **Los nombres:** tablas y columnas pasan por `ContratoDeSubida.Nombre` y se buscan en el modelo del central. Las consultas
  se arman con los nombres del modelo, nunca con el texto que llegó. Una columna que el central no sube deja esa tabla
  «sin comparar».
- **Los números:** filas, sumas y partidas solo se comparan. No se guardan como verdad ni se enseñan.
- **La hora y el piloto:** solo son datos para repetir la misma cuenta. La hora del último cuadre que guarda el central es
  la suya.
- **El tamaño:** la petición pesa a lo más 256 KB comprimida y 2 MB sin comprimir; tramos de hasta 16 tablas por petición,
  y a lo más 8 días con 1,000 partidas cada uno (paso 6b).
  60 peticiones de cuadre por hora por sucursal, una a la vez. El cuadre no escribe en la réplica por nada que diga la
  tienda.

**Lo que la tienda no le cree al central.**

- Las llaves del detalle solo se convierten en marcas, y solo si tienen la forma de una llave de esa tabla. Una marca de
  más sube una fila de más o un borrado de algo que la tienda no tiene: no toca nada de la tienda.
- La respuesta pesa a lo más 4 MB, y el central la arma con ese techo (paso 6b). Una respuesta que no es del contrato
  (vacía, una página, un JSON cortado) no es un
  «cuadra»: es «no hubo cuadre», como ya hace `AtenderAsync` con los lotes.
- El cuadre nunca escribe en las tablas del negocio de la tienda: solo marcas en `PorSubir` y sus notas en `Secuencias`.
- Lo que el código dejó fijo (paso 6c). Un «cuadra» o un «distinto» que no trae la época y el `hasta` del resumen no es del
  contrato; un «cuadra» con tablas distintas, tampoco. Los 4 MB se cortan al leer, no solo por lo que diga el encabezado.
  Los nombres de tablas que contesta el central solo se buscan entre los de este programa: nunca van a una consulta. Una
  llave se marca solo si trae tantos valores como la llave de esa tabla y cada uno del tipo de su columna, que es la regla
  con que se revisa un lote antes de mandarlo; las demás se saltan y el registro dice cuántas. Un tramo fuera de 0 a 255 se
  ignora. Marcar va por partes de 500 llaves.

**Un cuadre que falla nunca detiene la subida.** Cualquier error (red, 4xx, 5xx, respuesta rara) es «no hubo cuadre»: se
anota en el registro, se reintenta con pausas que crecen y los lotes siguen.

**Sobre la auditoría 2.** No hay ruta nueva en la tienda que reciba un `usuarioId` (A6-10): el cuadre lo hace el trabajador
solo, y la tarjeta solo lee. No viaja nada nuevo por la red de la tienda (A6-12): el cuadre sale del servicio hacia el
central, por NetBird o `https://`, como los lotes.

### 5. Casos difíciles

**La base se restaura o cambia de época a media ronda.** Lo pendiente del cuadre se olvida: tablas en corrección, rondas y
detalle pedido. Un resumen de una época que ya no es la del central recibe «otro instante» y no se compara. No hay cuadre
hasta que termina la subida completa. El primer cuadre de la época nueva es la prueba de que esa subida dejó la réplica
igual.
Paso 6c: el aviso de una diferencia, si lo había, no se quita al cambiar de época: se queda hasta que un cuadre coincida.

**Una migración cambia filas con datos.** Dos capas. Si está declarada, sus tablas se marcan al arrancar
(`src/PapeleriaPos.Datos/MigracionesQueEscriben.cs`; una prueba obliga a declarar cada migración nueva,
`tests/PapeleriaPos.Pruebas/Datos/BandejaDelCentralTests.Paso5.cs`). Si se declaró mal, el cuadre de después de arrancar lo
encuentra y lo corrige por tramos. Por eso ese cuadre es obligatorio.

**Una migración se corta y el servicio regresa su respaldo solo** (PR #326, en revisión). Según su descripción, el
servicio respalda la base antes de migrar y, si la migración no termina, al siguiente arranque pone ese respaldo y vuelve a
migrar. Eso no cambia la época, y no rompe el instante: entre el respaldo y la restauración no se atendió a nadie ni subió
nada. La base se prepara antes de que arranquen el trabajador de la subida y la red (`PreparacionAlArrancar` va primero,
`src/PapeleriaPos.Servicio/Program.cs`). La base regresa justo a donde estaba, con la misma época, lo mismo confirmado y
las mismas marcas, así que la tienda y el central siguen en el mismo cambio. Lo mismo vale si falla dos veces y regresa
el programa de antes con esa base. Después de migrar, el cuadre obligatorio del arranque lo comprueba. Qué debe traer el
código: una prueba con una migración cortada y restaurada en la que lo confirmado dentro y fuera de la base coincide, no
hay época nueva y el cuadre siguiente coincide. Poner ese mismo respaldo a mano días después es otra cosa: una
restauración normal, con época nueva.

**El reloj de la PC está mal.** El cuadre compara igual con igual, porque el central usa la hora que dice la tienda: no da
diferencias falsas. Pero las ventas quedarían en el día equivocado, y eso sí importa. El central contesta su hora
(`ahoraUtc`); si difiere más de 10 minutos de la de la PC, la tienda pone un aviso en el «!»: «El reloj de esta PC está mal:
revisa la fecha y la hora de Windows». Se quita solo. El central nunca usa el reloj de la tienda para sus propias cuentas.
El aviso viene con el paso 6d, que es donde la hora decide algo (en qué día cae una venta). Lo que el código dejó fijo: es
el aviso `cuadre:reloj`, se revisa con cada respuesta del contrato y se quita con la primera que venga a menos de 10
minutos. *Decidido, por revisar:* dice «El reloj de la PC del servicio está mal» y pide revisar la fecha y la hora de
Windows en la caja principal, porque el aviso sale en todas las cajas y el reloj que cuenta es el de esa PC. Si el reloj
que está mal es el del central, lo dirán todas sus tiendas a la vez: esa es la pista. Lo que ya hacía el 6c: si el reloj
estaba adelantado y se corrige, la hora del último cuadre o de una pausa queda en el futuro. El trabajador cuenta entonces
desde ahora, así que como mucho pasa un día sin cuadre, y no hasta el siguiente reinicio.

**El día cruza la medianoche.** Los días son fechas de la hora de la tienda (`HoraMexico`), y los dos lados usan el mismo
instante. Una venta de las 23:59 y un cuadre de las 00:00 caen igual en los dos. La ventana de 8 días hace que «ayer» se
vuelva a comprobar hoy.

**Una sucursal no sube en horas.** Eso no es del cuadre: es del latido y de lo que ya hay («lleva un día sin subir», en la
tienda; `UltimoLoteUtc`, en el central). Lo del cuadre es otra cosa: una tienda que ya cuadraba, de la que pasadas 36 horas
de su último cuadre comparado siguen llegando lotes o resúmenes sin que ninguno se compare. Solo eso pone su aviso. Cuenta lo
que llega ya pasado el plazo (paso 6b): si subió un lote diez minutos después de su último cuadre y cerró día y medio, no
falla, porque lo que dejó a medias no dice que siga sin cuadrar. Si no llega nada, avisa el latido de la subida y no hay dos
alarmas por lo mismo. Queda un rato en que sí falla sin que nada esté mal: al volver de un cierre de más de 36 horas, entre
el primer lote y el cuadre que le sigue. Con la cadencia de la tienda (cuadra al arrancar, y cada hora si hubo algo que
subir) dura como mucho hasta ese cuadre; el paso 8 no debería dar la alarma por una sola lectura. Ese aviso no es un renglón
de `central-avisos` (paso 6b): el central no tiene un reloj propio que lo escriba, así que lo dice la consulta del latido
cada vez que se le pregunta (`CuadreDelCentral.EstadoAsync`, «sin cuadrar»). Quien la llame cada tanto, que es el paso 8, es
quien avisa.

**Dos plazos, y cuál gana** (paso 6b). Con versiones distintas, los cuadres de una tienda salen «sin comparar» o «espera», y
a las 36 horas el latido marcaría una falla que no lo es. Así que mientras salgan así no corre el plazo de 36 horas: corre
el de 7 días, contado desde el primero de esos cuadres. El estado dice desde cuándo y qué versión dijo la tienda. Al
primer cuadre que sí se compara vuelve el de 36 horas. Con los mismos 7 días falla una tabla del modelo del central que no
se compara aunque los cuadres sí se comparen: el estado dice cuál. Y con los mismos 7 días falla una sucursal que manda
resúmenes sin que ninguno se haya comparado nunca (todos salen «otro instante», por ejemplo): no es «sin cuadrar», porque
nunca cuadró, y sin esto nadie lo vería. Se cuentan desde su primer cuadre, y falla si pasado ese plazo sigue llegando algo
suyo, un lote o un resumen; el estado dice desde cuándo. La tienda que todavía no manda resúmenes no entra. Todos los plazos
(los del latido, las 36 horas de una diferencia y el borrado de los 90 días) confían en el reloj del central: si se atrasa
o se adelanta, se mueven con él.

**El día, en el latido** (paso 6d). Falla por dos cosas. Una: hay un día que no coincide con las filas iguales (el aviso
`cuadre-dia` del central, sin resolver); el estado dice qué días y qué partidas. Dos: la tienda manda sus días y el central
lleva 7 días sin comparar ninguno, con la tienda todavía ahí; el estado dice desde cuándo. Lo normal es que falte
actualizar uno de los dos lados; con la misma versión, el corte no se pudo armar y el registro dice en cuál. No cuentan los
cuadres que no traían días: los de antes de este paso, los de una tienda que todavía no los manda y las peticiones con
tramos. *Decidido, por revisar.*

**La réplica está dañada o apartada.** Dañada: el central contesta 503, como a los lotes, con el aviso que ya existe; no
hay cuadre, y la tienda lo ve en la tarjeta sin poner «!». Las apartadas nunca se comparan ni se tocan. Hay un caso que solo
ve el cuadre (paso 6b): la réplica recibe lotes pero no se puede leer para cuadrarla (no dice de quién es, es el archivo de
otra sucursal, o la base no se deja leer). También contesta 503, con un aviso propio que no dice que no recibe lotes; es uno
solo mientras dure, y se quita cuando un cuadre la lee entera. De esos intentos no queda ningún cuadre guardado, así que el
latido lo sabe por el aviso: falla cuando la tienda lo vuelve a intentar pasadas 36 horas del primer intento y la réplica
sigue sin dejarse leer, y el estado dice desde cuándo. Con la tienda cerrada no falla, como en «sin cuadrar».

**El central se restauró de un respaldo.** Va atrás de lo que la tienda tiene confirmado. El cuadre lo ve en la primera
petición y la tienda sube todo con época nueva, sin esperar a la siguiente venta
([arriba](#1-la-réplica-igual-al-original)).

**Una tabla enorme (el historial de ventas).** La lectura es de corrido y con memoria fija, y el costo crece parejo con las
filas: unos 2 microsegundos por fila en la medición. Cinco años serían unos 3 segundos en esa máquina. Una fila mala no
obliga a subir la tabla: se sube su tramo.

**Mientras se calcula entra un lote, o se cae la conexión.** El lote espera a que termine el cuadre (segundos). Si la
petición se pierde, se manda otra: el cuadre no cambia nada en el central, así que repetirlo no hace daño.

**La sucursal que casi no vende en el POS.** [Arriba](#3-el-día-cuadra-como-negocio): la protegen las filas, y la regla de
las 24 horas le da al menos un cuadre al día.

### 6. Lo que se ve

**En la tienda, solo la tarjeta «Central» de Configuración.** Un renglón más, de solo lectura. No hay botón nuevo, así que
no cambia nada del manejo con teclado. Nada en la pantalla de venta, salvo el «!» si hay una diferencia.

| Cómo va | Lo que dice el renglón |
|---|---|
| Todavía no hay | «Cuadre: todavía no hay.» |
| Coincide | «Cuadre: hoy 10:42. La copia del central es igual a la tienda.» |
| Corrigiendo | «Cuadre: hoy 10:42. Se están corrigiendo 2 tablas; se arregla solo.» |
| Diferencia | «Cuadre: hoy 10:42. No coincide y no se corrigió solo en: Ventas, Cobros. Avísale al dueño.» |
| Versiones distintas | «Cuadre: en espera. La tienda y el central tienen versiones distintas.» |
| Central viejo | «Cuadre: el central todavía no cuadra.» |

Son tres datos nuevos en `EstadoDelCentralDto` (`src/PapeleriaPos.Nucleo/Contratos/ContratosCentral.cs`), que la tarjeta
(`src/PapeleriaPos.Interfaz/Componentes/CentralConfiguracion.razor`) ya refresca cada 5 segundos.

Entre reinicios la tienda guarda dos números en `Secuencias`: cuándo fue el último cuadre y cómo salió, igual que ya guarda
la última subida (`LotesDeLaTienda.AnotarSubidaAsync`). `Secuencias` solo guarda números: los nombres de las tablas van en
el aviso y en la memoria del trabajador, y el cuadre de después de arrancar los repone.

Lo que el código dejó fijo (paso 6c): las dos notas son `cuadre:ultimo` (segundos desde 1970, con el reloj de la PC) y
`cuadre:como` (el número del renglón de la tabla de arriba). Hay una nota más por cada tabla en diferencia,
`cuadre:diferencia:<tabla>`: el nombre de la tabla va en el nombre de la nota y el número dice de qué época es. Así, al
arrancar, la tarjeta ya dice en qué tablas está la diferencia, sin esperar al primer cuadre. El trabajador lee las notas
al arrancar y expone lo que sabe en `SubidaAlCentral.Cuadre`: cómo va, cuándo fue el último y qué tablas, que son los tres
datos que el paso 6e pone en la tarjeta. El 6c no cambia la tarjeta ni su contrato.

**En el central, una herramienta de consola: `central-cuadre`.** Como `central-avisos` y `central-apartadas`, mientras no
hay panel.

- Sin nada: por sucursal, cuándo fue el último cuadre (hora del central), cómo salió, qué tablas están en corrección o en
  diferencia, qué días y partidas no coinciden, y si hay filas quitadas por choque o referencias sueltas.
- `--sucursal X`: sus últimos 30 días, un renglón por día. Es lo que se mira en el ensayo: «el cuadre de cada día en cero
  diferencias».
- `--dia F --con-importes`: el corte de ese día sobre la réplica. Es el único lugar donde el cuadre enseña importes, y hay
  que pedirlo.

El central guarda cada cuadre en `central.db` (sucursal, época, cambio, hora del central, resultado y nombres), 90 días.
Desde el paso 6b, en la tabla `Cuadres`: de cada tabla distinta guarda además en cuántos de sus 256 tramos no coincidió, que
es con lo que cuenta las rondas; qué tablas siguen distintas, desde cuándo y cuáles ya son una diferencia; y la estructura y
la versión del programa que dijo la tienda, que ya pasaron por la revisión de su forma. Los nombres de tablas que guarda son
solo los del modelo del central: de los que mandó la tienda y él no conoce guarda cuántos, nunca el texto. Nada de filas,
sumas ni importes. Los de más de 90 días los borra el mismo central cada vez que guarda un cuadre, de cualquier sucursal y
con una sola orden: no hace falta un reloj aparte, y dos cuadres a la par no se estorban. De cada sucursal queda siempre su
último cuadre, aunque sea viejo: es el que dice qué tablas seguían distintas. Y queda su último cuadre comparado: desde él se
cuenta «sin cuadrar», y si se borrara dejaría de fallar sin que nada se hubiera arreglado. Las filas quitadas por un choque
se borran cuando su tabla coincide, y solo las de la época de ese cuadre.

Desde el paso 6d, `Cuadres` tiene dos columnas más, con su migración de `central.db` (`DiaDelCuadre`): cuántos días se
compararon y cuáles no coincidieron, con los nombres de sus partidas. Las dos pueden ir vacías: los cuadres de antes no
dicen nada del día. Ni un importe: los números de la tienda se comparan y se sueltan. La base de la tienda no cambia.

### 7. Lo medido

**Con qué.** Una base **ficticia**, hecha con las herramientas del repositorio; ningún número sale de una base real.

- `generar-ficticios` (semilla 2026): un catálogo inventado y un año de historial inventado, 20,633 tickets.
- `preparar-caja`, y después `simular-cajas` con 2 cajas, 10,500 tickets cada una, sin pausas y el catálogo por 4. Son
  21,000 tickets del POS, 37,997 renglones, 21,402 cobros y 39,779 movimientos de inventario.
- En total 258,107 filas en las 87 tablas que suben, en una base de unos 100 MB.
- **La réplica es de verdad:** encendí la bandeja en esa base, hice la subida completa y recibí sus 517 lotes con el código
  del central (`ReceptorDeLotes`), en el mismo proceso y sin red.
- Un programa aparte, fuera del repositorio, calculó el resumen como se describe [arriba](#1-la-réplica-igual-al-original).

**Dónde.** La PC de desarrollo: Intel Core i9-13900HX, 32 GB, disco NVMe, Linux, .NET 10. Varias pasadas de cada medida;
va la última, con el archivo ya en la memoria del sistema.

| Qué | En la tienda | En el central |
|---|---|---|
| El resumen completo (87 tablas, 258,107 filas) | 0.55 s (0.82 s la primera pasada) | 0.55 s (0.83 s) |
| De eso, solo leer la base, sin huellas | 0.46 s | |
| Lo que pesa el resumen | 21 KB; 7.5 KB con gzip | |
| Los 256 tramos de una tabla de 40 mil filas | 0.1 s; 10.5 KB, 8.9 KB con gzip | 0.1 s |
| El detalle de 3 tramos (446 filas) | | 0.1 s; 50 KB, 28.5 KB con gzip |
| El corte de 8 días, con 20,580 tickets en un solo día | 1.2 s | 0.9 s |
| El corte de 8 días, con 118 tickets (una base de prueba chica) | 0.2 s | |
| Las referencias (`foreign_key_check`) | | 0.06 s |
| Lo que no debe estar (10 columnas) | | 0.95 s |

El corte de 20,580 tickets en un día es el peor caso: es el año entero en un día, porque el simulador vende todo «hoy».

**Lo que se comprobó, además de los tiempos.**

- El resumen de la tienda y el de la réplica hecha con lotes de verdad salieron **iguales en las 87 tablas**. La forma fija
  de cada valor no se rompe en el viaje.
- El corte de 8 días salió **igual byte por byte** en la tienda y en la réplica, con la hora fija y sin cajas conectadas.
- En una copia de la réplica cambié una fila, borré otra y agregué otra en una tabla de 38 mil, y cambié una en otra tabla.
  El resumen señaló esas dos tablas y ninguna más, aunque la primera tenía el mismo número de filas. Los tramos dejaron 3 de
  256 y 1 de 256, y el detalle encontró exactamente una distinta, una solo en la tienda y una solo en el central. El corte
  del día también cambió.
- En la réplica, las 10 columnas que no suben estaban vacías.

**Lo que no se midió.**

- **La PC de servicio de la tienda,** que es mucho más lenta. Se mide en el paso 9, y con eso se fija cada cuánto se cuadra
  ([arriba](#1-la-réplica-igual-al-original)).
- **Cuánto procesador ocupa con las cajas cobrando.** Aquí el cálculo corrió solo, sin ventas a la par. El dueño pidió
  cuidar el procesador más que la memoria (2026-12-03): en la tienda se mide cuánto tarda el resumen y cuánto tarda un
  cobro con el cuadre corriendo y sin él.
- **Cuánto crece el `-wal` de la base de la tienda durante un cuadre.** La lectura mantiene abierta una transacción, y
  mientras dura SQLite no puede pasar el `-wal` al archivo de la base: lo que cobren las cajas en ese rato se queda ahí.
  Con medio segundo no importa; se anota en el paso 9, en la PC de la tienda y con las cajas cobrando (revisión del paso 6a).
- El servidor del central (ARM, en el paso 8), la red y un disco frío.

**El lado del central (paso 6b),** con la misma base ficticia y su réplica, en la PC de desarrollo: contesta un cuadre que
coincide en 0.6 s, y con los tramos de 16 tablas en 0.7 s (esa petición pesa 139 KB con gzip, de los 256 que caben). Con
filas quitadas de la réplica a propósito: tres filas de la tabla más grande dan un detalle de 3 tramos y 470 llaves (37 KB);
dos mil filas, o filas de seis tablas grandes, llenan las 20,000 llaves y la respuesta pesa 1.6 MB, de los 4 que caben, en
0.7 a 0.8 s.

Aun diez veces más lento serían unos 6 segundos por cuadre, en una lectura de prioridad baja que no detiene cobros. Si en
la tienda pasara de 30 segundos, o un cobro se sintiera más lento, se alarga la frecuencia antes de encender.

### 8. Las pruebas

Las que debe traer el código, por tema:

- **El resumen.** Valores fijos conocidos (una fila con nulo, entero, real, texto con acentos y bytes da tal huella). El
  orden de las filas no cambia la suma. Cambiar, quitar o agregar una fila sí, aunque el conteo quede igual. Una columna que
  no sube no la cambia.
- **Igual en los dos lados.** Una base ficticia sube completa a una réplica (con `CentralDePrueba`,
  `tests/PapeleriaPos.Pruebas/Datos/CentralDePrueba.cs`) y los resúmenes coinciden en todas las tablas que viajan. La lista
  sale del modelo, para que una tabla nueva entre sola.
- **El instante.** Con marcas pendientes no se manda. Una venta a media lectura no entra. Una réplica en otro cambio contesta
  «otro instante» y no anota diferencia. Con el central atrás, la tienda sube todo. Un lote y un cuadre de la misma
  sucursal no se cruzan.
- **La reparación.** Una fila que falta, una distinta y una que sobra se corrigen en una ronda. Un detalle que no cabe marca
  la tabla y termina en las rondas siguientes. Tres rondas sin mejorar dejan la diferencia, el aviso de la tienda y el del
  central, y la subida sigue. Al coincidir se quitan los dos. Una fila quitada por choque se enseña como causa. En el
  central, además: una diferencia que dura más de 36 horas avisa aunque no junte sus rondas, y una tabla que no se comparó
  ni corta la cuenta ni quita el aviso.
- **El latido.** Cada razón por la que falla, y su plazo justo: una diferencia sin resolver; «sin cuadrar» solo con algo que
  llega pasadas las 36 horas (un lote de diez minutos después y la tienda cerrada, no); versiones distintas y una tabla sin
  compararse, a los 7 días; la que nunca se ha comparado, a los 7 días si sigue mandando; la réplica que no se deja leer, al
  intento de pasadas 36 horas. La tienda que no manda resúmenes no falla. El borrado de los 90 días no apaga «sin cuadrar».
- **El día.** El corte de la tienda y el de la réplica dan las mismas partidas, también con un turno abierto, con el reloj
  de la tienda desfasado y en la medianoche. Una partida alterada se nombra y ningún importe aparece en la respuesta, el
  aviso ni el registro (la prueba busca el número). Cada número de `CorteDelDiaDto` está en las partidas o excluido.
- **El contrato.** Sin llave, 401; otra sucursal, 403; nombres con comillas o SQL, rechazados sin repetirlos; cuerpo grande,
  413; más de 60 por hora, 429; una versión del cuadre desconocida, «espera». Una tienda que no manda cuadre no genera
  aviso. Un central sin la ruta (404) no detiene la subida. Una respuesta que no es del contrato no cuenta como «cuadra».
  Llaves inventadas en el detalle no tocan ninguna tabla del negocio de la tienda.
- **Versiones.** Con otra estructura no se comparan filas; con otra versión, no se compara el día. Ninguna deja diferencia.
- **Lo que no debe estar.** Una réplica que nace de una copia de la base de la tienda queda sin PIN, sin llaves de caja y
  sin miniaturas desde que se prepara, antes de recibir un lote, y el contenido tampoco queda en las páginas libres del
  archivo. El aviso nombra tabla y columna y no trae el contenido. La comprobación diaria vacía lo que encuentre.
- **Prioridad.** El resumen corre fuera de la petición de un cobro y no toma el candado de escribir: un cobro a media
  lectura no espera.
- **Lo que se ve.** La tarjeta dice cada uno de los seis renglones. `central-cuadre` no imprime importes sin
  `--con-importes`. Lo que anota el cuadre en la tienda no crea marcas en la bandeja.
- **Carga.** La medición de este documento, repetida dentro de la suite con la base ficticia, con un tope holgado. En la
  suite va solo el año del generador (unas 92 mil filas): las ventas del simulador tardan minutos en hacerse. La base
  completa de [lo medido](#7-lo-medido) se volvió a medir aparte con el código del paso 6a: la tienda y la réplica salieron
  iguales en las 87 tablas, en 0.6 s cada una.

**Lo que trajo el paso 6c, y dónde.** Todo con datos inventados.

- `SubidaAlCentralTests.cs`: la tienda y un central de verdad en memoria. Con una fila que falta, una distinta y una que
  sobra en la réplica, y otra tabla con una fila distinta, se corrige en una ronda y la réplica vuelve a ser igual, sin
  época nueva y sin avisos. Y con una réplica que se vuelve a dañar después de cada corrección: la tienda y el central
  llegan a la diferencia en el mismo cambio, cada uno pone su aviso, la tienda no sube todo otra vez y lo demás sigue
  subiendo; cuando la réplica coincide, los dos avisos se quitan solos.
- `SubidaAlCentralRespuestasTests.Cuadre.cs`: el trabajador contra un central de mentiras, respuesta por respuesta. Cuándo
  toca cuadrar; lo que dice el resumen de eleventa; el detalle que no cabe; las tres rondas sin mejorar; la respuesta de los
  tramos que se pierde; «otro instante» con el central atrás y adelante; lo que no es del contrato; el central sin la ruta;
  versiones distintas y `espera`; lo que invente el central; el tope de 20 rondas; reiniciar el servicio; desenlazar.
  También: al reiniciar con una tabla en diferencia la tienda sigue solo avisando; la nota de otra época no cuenta; y el
  reloj de la PC que se atrasa no deja a la tienda sin cuadres.
- `BandejaDelCentralCuadreTests.cs`: marcar por llave. Lo que falta, lo distinto y lo que sobra; lo ya marcado no se
  duplica; una llave sin la forma de su tabla no se marca; una tabla que no sube no se marca; con demasiadas filas por
  marcar, la tabla entera.

**Lo que trajo el paso 6d, y dónde.** Todo con datos inventados.

- `PartidasDelCorteTests.cs`: cada propiedad del corte es una partida o está excluida a propósito (también las de los
  turnos, las salidas, la utilidad y los departamentos); cambiar lo que entra cambia las partidas y cambiar lo excluido no;
  los nombres tienen la forma del contrato y se dicen en palabras sin un número.
- `CuadreDelDiaTests.cs`: una tienda con una semana inventada que tiene de todo, subida a un central de prueba con lotes de
  verdad. El corte sobre la réplica da las mismas partidas; el central usa la hora y el piloto que dice la tienda, también
  con su reloj adelantado, atrasado y en la medianoche; una
  cuenta distinta se dice con su día y su partida y el importe no aparece en la respuesta, en `central.db`, en el aviso ni en
  el registro (la prueba busca el número); con las filas distintas el día no pone su aviso; con otra versión queda sin
  comparar y a los 7 días falla el latido; si el corte no se puede armar se comparan las filas; cuadrar no escribe en la
  réplica; y todo lo que el corte lee sube.
- `SubidaAlCentralRespuestasTests.Dia.cs`: el trabajador contra un central de mentiras. Los días van solo sin tramos; el
  aviso del día se pone, y solo lo quita un cuadre que comparó el día, también después de reiniciar; lo que invente el
  central de un día no pasa de su nombre; el aviso del reloj se pone y se quita solo; cada aviso se quita por lo suyo y al
  desenlazar se quitan todos.
- `SubidaAlCentralTests.cs`: el día de punta a punta, con el trabajador y un central de verdad en memoria.
- `CentralDbMigracionesTests.cs`: un central que ya cuadraba pasa a la migración del día sin perder sus cuadres.
- `CentralRecibeTests.cs`: un lote se recibe con la réplica abierta en otra conexión. La prueba de que cuadrar no
  escribe deja una conexión abierta en la réplica mientras llega un lote, y en Windows el lote no entraba: el central
  abría el archivo para ver si era de SQLite sin dejar que otros lo tuvieran abierto para escribir. Se corrigió en
  `ReplicasDelCentral.cs` (viene del paso 4). En Linux no hay ese candado: lo decide la corrida de Windows.

Todo el paso 6 (6a–6f) quedó completo:

- **6e (lo que se ve):** `EstadoDelCentralDto` agrega `CuadreComo`, `UltimoCuadreUtc` y `CuadreTablas`; `ApiCentralDeLaTienda` los llena desde `SubidaAlCentral.Cuadre` y `CentralConfiguracion.razor` muestra las 6 líneas exactas sin agregar botones ni cambiar el foco. `CuadreEnLaConsola.cs` + `Program.cs` exponen el verbo `central-cuadre` (resumen sin importes por omisión, `--sucursal X` de 30 días, y `--dia F --con-importes` como único modo que corre el corte en la réplica en solo lectura y muestra importes).
- **6f (lo que no debe estar y las referencias):** `ReplicasDelCentral.PrepararAsync` vacía `LoQueSubeAlCentral.NoSuben` con `PRAGMA secure_delete = ON` cuando la réplica trae disparadores de tienda (copia de `pos.db`), emitiendo avisos de tabla/columna sin valores. `CuadreDelCentral` verifica una vez por día y sucursal que las columnas de `NoSuben` sigan vacías (vaciándolas con `secure_delete` y emitiendo aviso si encuentra algo) y revisa `PRAGMA foreign_key_check` sobre tablas y columnas sincronizadas para abrir o resolver el aviso `referencias-sueltas`.
- **`ApiCentral.cs` (`PoliticaDeLotes` → `TopeDeLotes`):** el tope por minuto se cuenta por sucursal ya autenticada tras validar su llave, al igual que el tope del cuadre.

### 9. El plan de PR

**No se programa nada hasta que el dueño apruebe este diseño.** Cuando lo apruebe, va en pasos chicos: cada uno deja
`main` funcionando y actualiza este documento. Y nada de esto enciende el central: sigue apagado hasta su compuerta
(seguridad, dinero y actualizaciones cerrados).

| Paso | Qué trae | Archivos | ¿Espera al #324? |
|---|---|---|---|
| 6a | El resumen y los tramos: el cálculo y su contrato | Nuevos: `Nucleo/Central/ContratoDelCuadre.cs`, `Datos/Central/ResumenDeLaBase.cs`, sus pruebas | No |
| 6b | El central cuadra: la ruta, comparar, el detalle, guardar el resultado, sus avisos | Nuevo: `Datos/Central/CuadreDelCentral.cs`. Cambian: `CentralDbContext.cs` y una migración de `central.db`, `ReceptorDeLotes.cs` (presta su candado), `ApiCentral.cs` (ruta y tope), `ModoCentral.cs` | No |
| 6c | La tienda manda el resumen y repara | Cambian: `SubidaAlCentral.cs`, `BandejaDelCentral.cs` (marcar llaves sueltas), `SubidaAlCentralTests.cs`. Al programarlo, además: `SubidaAlCentral.Cuadre.cs` (nuevo: la misma clase, en otro archivo), `ContratoDelCuadre.cs` (el dato opcional `cobraEnEleventa`) y sus pruebas | **Sí** |
| 6d | El día como negocio | Nuevo: `Nucleo/Central/PartidasDelCorte.cs`. Cambian: `CuadreDelCentral.cs`, `SubidaAlCentral.Cuadre.cs`. Al programarlo, además: `Datos/Central/DiasDelCuadre.cs` (nuevo: el corte de los 8 días, para los dos lados), `ResumenDeLaBase.cs` (los días en la misma lectura), `ContratoDelCuadre.cs` (`diasComparados` y la versión del programa), `CentralDbContext.cs` y una migración de `central.db`, `ReplicasDelCentral.cs` (abrir el archivo de la réplica sin estorbar a otra conexión) y sus pruebas, con `CentralRecibeTests.cs`. `SubidaAlCentral.cs` no cambió | **Sí**, por `SubidaAlCentral.cs` |
| 6e | Lo que se ve | Nuevo: `Servicio/Central/CuadreEnLaConsola.cs`. Cambian: `ContratosCentral.cs`, `ApiCentralDeLaTienda.cs`, `CentralConfiguracion.razor`, `Program.cs` (el verbo), `CentralEnLaCajaTests.cs` | **Sí** (hecho) |
| 6f | Lo que no debe estar y las referencias | Cambian: `ReplicasDelCentral.cs` (vaciar al preparar) y `CuadreDelCentral.cs` | No (hecho) |

**Lo que depende del #324.** El #324 cambia `SubidaAlCentral.cs`, `ApiCentralDeLaTienda.cs`, `ContratosCentral.cs`,
`CentralConfiguracion.razor` y sus pruebas. Todo lo del lado de la tienda (6c, 6d y 6e) espera a que esté en `main`. Lo
del central (6a, 6b y 6f) no espera al #324. Eso no quiere decir «ya»: espera, como todo, a que el dueño apruebe el
diseño.

El #324 ya está en `main`, y el dueño aprobó el diseño: el 6c se programó sobre eso. En `SubidaAlCentral.cs` el 6c deja
solo los puntos de enganche (dónde se cuadra, dónde se olvida lo pendiente y dónde se anota que algo subió); lo demás va
en `SubidaAlCentral.Cuadre.cs`, para estorbar lo menos posible a quien tenga abierto el primero. El 6d no necesitó otro
enganche: `SubidaAlCentral.cs` quedó como estaba.

**Los archivos de paso** que comparten otros grupos:

| Archivo | ¿Lo toca el paso 6? |
|---|---|
| `LoQueSubeAlCentral.cs` | No. No hay tabla nueva en la base de la tienda |
| `MigracionesQueEscriben.cs` | No. Se usa `MarcarTablasAsync` como está |
| `PosDbContextModelSnapshot.cs` | No. No hay migración del POS; la de `central.db` tiene su propia foto |
| `appsettings.json` | No. Los tiempos son constantes; el tope del central se lee con su valor por omisión |
| `ClienteCaja.cs` | No. La tarjeta recibe el mismo objeto, con tres datos más |
| `Program.cs` | Sí, en 6e: un renglón para el verbo `central-cuadre` |

Además, 6b toca `ApiCentral.cs` y `ReceptorDeLotes.cs`, que no son de paso pero sí del central: avisar si otro grupo los
tiene abiertos.

**Después del paso 6** sigue lo ya planeado: el simulador con el central y sus fallas (paso 7), que debe incluir un cuadre
con diferencias sembradas, el servidor de verdad (paso 8) y encender en la matriz (paso 9).

## Lo que cambia respecto al diseño aprobado

Para que no pase sin verse, porque [central-subida-y-cuadre.md](central-subida-y-cuadre.md) lo aprobó el dueño:

- El resumen se manda cuando la tienda está al día, no solo «al cerrar el día»: en el piloto el día no se cierra en el POS.
- Lo que no coincide se repara por tramos y por llave. Marcar la tabla entera queda para cuando el detalle no cabe.
- Con versiones distintas no se compara. El diseño aprobado no decía nada de esto.
- El central vacía lo que no debía subir si lo encuentra en una réplica. Tampoco estaba dicho.

Todo lo demás cumple lo que ese documento dejó para el paso 6: la red de seguridad de los disparadores, las referencias, las
filas quitadas por choque, lo que no sube sin contarlo como diferencia y los números del día sin suponerlos seguidos.

## Preguntas para el dueño

Busqué primero en los documentos y en las respuestas del 30 de noviembre y del 3 de diciembre. Lo que ya estaba contestado
no se pregunta: por dónde viaja, una réplica por sucursal, que el PIN y las miniaturas no suben, y que Telegram está en
pausa. Quedan dos.

1. **¿El central y las dos tiendas se actualizan el mismo fin de semana?** Mientras tengan versiones distintas no hay cuadre.
   En la práctica: si las tiendas se actualizan una semana después que el central, es una semana sin cuadre cada vez que
   hay versión nueva. En esa semana la subida sigue y el respaldo fuera de la tienda se sigue haciendo; solo falta la
   comprobación de que la copia es idéntica. Al emparejarse se compara todo, también lo de esa semana. **Recomiendo que
   sí:** primero el central, y las tiendas ese mismo sábado y domingo. Si no se puede, el aviso de actualizar sale a los 7
   días.
2. **Si una diferencia no se corrige sola en tres intentos, ¿solo avisa, o la tienda sube todo otra vez por su cuenta?**
   Subir todo tarda minutos y gasta una de las cinco copias apartadas que guarda el central; al llenarse, alguien tiene que
   borrarlas a mano. **Recomiendo que solo avise** durante el ensayo: una diferencia que no se corrige sola es justo lo que
   queremos ver y entender, y subir todo la taparía. Después del ensayo se puede cambiar, con lo que se haya visto.
   **Decidido, por revisar** (2026-12-05): solo avisa. Es la recomendación del diseño que el dueño aprobó, y así quedó en
   el paso 6c: la tienda nunca sube todo otra vez por una diferencia.

## Para enlazar este documento

Desde el paso 6c, [central-subida-y-cuadre.md](central-subida-y-cuadre.md) enlaza aquí: al final de su sección «6. El cuadre
diario» y en el paso 6 de «Pasos». Estaba pendiente de que el #324 llegara a `main`.
