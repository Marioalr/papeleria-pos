# Central, entrega 6.1: subida y cuadre (diseño)

> **Propuesta, sin programar** (2026-11-30). El dueño dio por iniciada la fase dos del piloto y pidió retomar el
> [central](../servidor-remoto.md), empezando por el diseño. Este documento baja a detalle los «arreglos previos» y la
> entrega 6.1 de esa propuesta, contra el código de `main` de hoy (`5b3f98b4`). El dueño aprobó sus decisiones el mismo
> día ([al final](#aprobado-por-el-dueño-2026-11-30)).

## Qué entrega la 6.1

La caja principal de cada sucursal sube al central todo lo suyo, en segundos cuando hay internet, sin duplicar y sin
perder nada si no lo hay. El central guarda una **réplica** de cada sucursal y comprueba cada día que sea igual al
original. Todavía **no** baja nada a las tiendas (eso es la 6.2) y todavía no hay panel (6.3): al cerrar la 6.1 la
réplica se consulta con herramientas, y lo que el dueño gana ya es un respaldo vivo fuera de la tienda.

Nada de esto toca la venta: si el central o el internet fallan, la tienda ni se entera.

## Lo que encontré en el código y cambia el diseño

1. **Cada sucursal tiene hoy su propio catálogo.** En el piloto el catálogo lo lee el puente de cada eleventa, y la
   importación crea identificadores nuevos: el mismo lápiz tiene un Id en la matriz y otro en la sucursal 2. Además las
   dos nacen con la clave «M», y hay llaves únicas que chocarían al juntarlas (usuario, código de barras, marca,
   sinónimos, los permisos por defecto).
2. **Lo de la sucursal no es solo-agregar.** La venta se cancela, el cobro se verifica, el turno se cierra, la compra
   cambia de estado, y los renglones de compras, órdenes, traspasos y trabajos de impresión se borran físicamente.
3. **No todo pasa por el guardado normal.** El cobro de impresiones, las miniaturas, los folios y la reconstrucción de
   existencias escriben con SQL directo: una bandeja alimentada solo desde `SaveChanges` no los vería.
4. **Guardar una fila ajena con el `PosDbContext` de siempre la altera:** le pone versión y fecha del central, escribe
   historial de precios, puede encolar avisos y truena con lo protegido como solo-agregar.
5. **Son 100 tablas y cada semana nace alguna.** Un diseño que pida código por tabla se queda atrás solo.
6. **Ya hay dos moldes buenos:** la bandeja del puente (`EnviosAEleventa`: se escribe con el dato, anota el intento
   antes de mandar, distingue «sin red» de «rechazado») y la de contingencia de las cajas (Id puesto donde nace el
   dato, reenviar no duplica).
7. **De la lista vieja de arreglos previos, varios ya están hechos:** los borrados del catálogo ya dejan rastro
   (`Borrados`), el historial de precios ya lleva versión, los intentos de PIN ya no suben la versión y la llave del
   servicio ya funciona fuera de Windows.

## Las decisiones

### 1. Una réplica por sucursal, no una sola base (aprobado como punto de partida)

El central guarda `sucursales/<id>/replica.db`: la misma estructura que `pos.db`, con las filas de esa sucursal tal
cual, su catálogo incluido. Aparte, un `central.db` chico con lo propio del central.

- **Por qué:** con catálogos distintos (hallazgo 1) una sola base obligaría a unificarlos antes de subir la primera
  venta, y esa unificación es la 6.2 ([un solo catálogo](central-catalogo-unico.md)). Con réplicas separadas no choca ninguna llave, las
  referencias (venta → variante → usuario) quedan completas, y los reportes que ya existen corren sobre la réplica sin
  cambios: el panel de la 6.3 reutiliza las pantallas de hoy apuntando a otra base.
- **Lo que cuesta:** «ventas de las dos sucursales» se suma entre réplicas en vez de en una consulta. Con 2 sucursales
  (3 en un par de años) es trivial. Comparar un mismo producto entre sucursales se hace por código de barras mientras
  no exista el catálogo maestro.
- **Lo que cambia de la propuesta:** `servidor-remoto.md` hablaba de un solo `central.db` con todo; pasa a ser
  `central.db` más una réplica por sucursal. Litestream respalda todas.

### 2. Se replica por fila y de forma genérica

No hay código por documento. Para cada tabla que viaja, lo que sube es la fila como está en ese momento, por nombre de
columna; si la fila ya no existe, sube «se borró». El central la pone o la quita en la réplica.

- Mandar el **estado actual** y no el cambio hace que reenviar sea inocuo y que una fila que cambió cinco veces sin
  internet suba una sola vez.
- Una tabla nueva viaja sola. Una prueba automática exige que cada entidad del modelo esté clasificada («viaja» o «no
  viaja»), como ya se hace con `LoQueLlevaLaCopia`: quien agregue una tabla tiene que decidirlo o la suite no pasa.
- **Una columna nueva no sube sola** (segunda revisión del PR #269): de cada tabla que viaja, `LoQueSubeAlCentral` lista
  una por una las columnas que suben, y las que no, con su porqué. Una columna que no está en ninguna de las dos listas no
  sube, y la prueba no pasa hasta clasificarla.
- **Ningún texto que se guarde lleva el nombre del documento de una impresión:** la bitácora y las autorizaciones suben,
  así que el cambio de precio de una impresión la nombra «Impresión N». Lo que manda una caja de antes (el detalle de una
  autorización, por PIN o por Telegram, y la bitácora sin conexión) lo limpia el servicio al llegar, y lo que guardó una
  versión entre el #257 y la del #286 se limpia una vez al preparar la base (`SinNombreDeDocumento`). En la autorización
  solo cuentan las impresiones por cobrar (las que pueden cambiar de precio): así no se toca la del precio de un producto
  que se llame como una impresión ya cobrada. En lo de contingencia, que llega cuando la impresión ya se pudo cobrar, y en
  lo guardado, cuentan todas. Cuando cambia algo, lo dice en el registro, sin el nombre.
  - Lo que se escapa, a sabiendas: un nombre con « o », y una impresión que ya no está (en la autorización, también una que
    se cobró en medio).
- **La nota de una impresión que no se pudo medir** es un texto fijo, sin el mensaje de la excepción (podía traer la ruta
  del spool o el nombre). El agente de la tienda (1.0.101) todavía manda el mensaje: el servidor lo quita al registrarla, y
  lo ya guardado se limpia una vez (`NotaDelAgente`), dejando lo que el servidor agregó después.
- **El canario** (`CanarioDelDocumentoTests` y el de Control Print) pasa unas impresiones con un nombre corto que no se
  repite (siete letras ASCII: System.Text.Json escapa lo demás en los JSON que suben) por todo lo que les puede pasar y lo busca en cada columna TEXT que sube. Hoy no prueba las tarjetas del
  contador (no llevan el nombre de ningún documento) ni un escalón de precio por hojas (no existe todavía).
- **El número del día y su día** (paso 3b, revisión del PR #286): cada impresión guarda su número (`NumeroDelDia`) y el
  día del contador que se lo dio (`DiaDelNumero`); el central lee los dos y no recalcula el día de la hora. Son tres
  contadores, y cada uno se nombra por su tipo: «Impresión N» (las cajas), «Control Print N» y «Cotización N». El «#1234»
  de la línea «Impresiones» de la venta es el número de Control Print, otra cosa. Puede haber huecos (una tarjeta que se
  borra al encogerse, un guardado que falla después de numerar): el cuadre no supone números seguidos.

**No viajan:** las colas y marcas locales (`Secuencias`, `EnviosAEleventa` y lo demás del puente, `MensajesTelegram`,
`Avisos`, `Busquedas`) y lo de Telegram.

**No viajan nunca, por seguridad o privacidad (aprobado):**

| Qué | Por qué |
|---|---|
| El PIN de los usuarios (su huella) y los intentos fallidos | Un secreto no sale de la tienda mientras el central no lo necesite; en la 6.2 se decide cómo bajan los usuarios |
| La huella de la llave de cada caja | Igual |
| La miniatura de los trabajos de impresión | Es la imagen del documento de un cliente |
| El nombre del documento de cada impresión (también el del historial de Control Print) | Puede decir de quién es o qué es. En su lugar sube «Impresión 1», «Impresión 2»…, numeradas en el día (dueño, 2026-11-30) |
| El código de conexión de Control Print y cualquier token | Secretos |

**De cada impresión sube todo lo demás** (dueño, 2026-11-30): si está cobrada o no, la hora, las hojas y caras, la tinta
de cada una y lo que se cobró. Solo cambia el nombre. El número **se fija cuando la impresión se registra en la tienda y ya
no cambia** (por revisar): es el consecutivo del día en esa sucursal, guardado en la impresión. Una que llega tarde toma
el número que sigue, aunque su hora sea anterior; calcularlo cada vez por la hora recorrería los números de ese día. Así
la tienda y el central dicen el mismo número de la misma impresión. El nombre verdadero se queda en la tienda.

**Las fotos de los productos sí viajan,** como cualquier otra fila (dueño, 2026-11-30). Ya se guardan chicas dentro de
la base (un JPEG de unos 15 KB por producto) y en esta fase solo las tienen los productos de temporada, unas 100: es
cerca de 1.5 MB. Aun con foto en todo el catálogo serían menos de 100 MB.

### 3. La bandeja la llenan disparadores de la base

Una tabla nueva, `PorSubir`, con una fila por cada fila pendiente: tabla, llave y un número de cambio que solo crece.
La llenan **disparadores de SQLite** (uno por tabla que viaja, para alta, cambio y borrado), que el servicio crea al
arrancar a partir del modelo, después de migrar.

- **Por qué disparadores y no el guardado de EF:** ven también el SQL directo (hallazgo 3), escriben en la misma
  transacción que el dato (no puede haber venta cobrada sin su marca) y no obligan a tocar ningún `Registro*`.
- **Si la fila ya estaba pendiente,** solo se le sube el número: la bandeja no crece con los cambios repetidos.
- **Cuidados:** una migración que rehace una tabla se lleva sus disparadores, así que se recrean en cada arranque y una
  prueba compara los que hay contra el modelo. Una importación grande marca muchas filas; solo es trabajo de subida.
- **Hay que medirlo antes de encenderlo:** el cobro tiene meta de 500 ms y escanear, de 100 ms. Se mide con el
  simulador de cajas, con y sin disparadores, en el día pico. Si el costo se nota, el plan B es marcar desde
  `SaveChanges` más marcas a mano en las cinco escrituras directas.
- Apagada por omisión: sin central configurado no hay disparadores ni bandeja. En el modo de prueba también va apagada.
- **La subida completa, con una marca positiva** (revisión del #287). Lo marcado solo se manda si el central ya tiene todo
  lo de esta base en su época: la marca `bandeja:subida-completa:<época>` (en `Secuencias`, que no sube) guarda el `hasta`
  con que el central lo confirmó. Se niega por omisión (`BandejaDelCentral.QueSeEnviaAsync`):
  - en el modo de prueba, nada, aunque su base copiada traiga lo que tenía en la bandeja;
  - con la bandeja apagada, nada: lo que se escribe no se marca;
  - sin la marca de esta época, primero se sube todo. Pasa la primera vez que se enciende, después de apagarla y en una base
    de otra época (un respaldo restaurado).
- **Subir todo** (`EmpezarSubidaCompletaAsync`), en una transacción:
  - pide una época nueva, así que el central aparta la réplica anterior y empieza otra desde 0, y se van también las filas
    que se borraron mientras no se marcaba;
  - vacía la bandeja y marca cada fila de cada tabla que viaja;
  - deja la marca «en camino» con el último cambio que marcó. Mientras va en camino, se manda lo marcado como siempre.
  - Cuando el central contesta un `hasta` que llega a ese cambio (`ConfirmadoAsync`), queda la marca de la subida completa.
- **El hueco al apagarla y encenderla.** Apagarla (`Central:Bandeja` en `false`) quita los disparadores al arrancar y lo
  avisa en el registro. Lo ya marcado se queda, pero lo que se escriba mientras está apagada no se marca. Por eso apagarla
  olvida la subida completa, y encenderla sin ningún disparador puesto también, aunque los haya quitado otro (`EncenderAsync`).
  Quitarlos y ponerlos al migrar, en el mismo arranque, no es apagarla.
- **El eco.** Lo que la tienda aplica de lo que le manda el central va dentro de `SinMarcarAsync`, que pone la fila
  `bandeja:sin-marcar` en `Secuencias` dentro de la transacción y la quita antes de confirmar. Cada disparador lleva
  `WHEN NOT EXISTS` de esa fila. Con SQLite solo escribe una conexión a la vez y la fila nunca se confirma, así que solo deja
  de marcar lo de quien aplica: lo que escribe la tienda a la vez espera el candado y sí se marca.
- **Antes de regresar una migración, se apaga.** Con los disparadores puestos, rehacer una tabla al regresar truena
  («no such table: main.PorSubir»). Nada en el servicio regresa migraciones; esto es para quien lo haga a mano.
- **Una copia de la base se lleva la bandeja tal cual** (los disparadores y lo pendiente). El respaldo antes de importar
  la quiere así, porque restaurarlo es volver a ese punto, y la época de la instalación (paso 1) le dice al central que es
  otra historia. La copia que arma el simulador para probar quita la bandeja, para que nada de ahí suba.

### 4. El envío

**Para el paso 5** (revisión del #296), con lo que ya dejó la bandeja (`QueSeEnviaAsync`, `EmpezarSubidaCompletaAsync`,
`ConfirmadoAsync` y `SinMarcarAsync`):

- **Medir `EmpezarSubidaCompletaAsync`** sobre una copia de la base real: cuánto tarda, cuánto crece el WAL y cuánto esperan las
  cajas (`busy_timeout` es de 5 s). Si pasa de 2 o 3 s, hacerla antes de que Kestrel escuche, o por tabla en transacciones
  separadas.
- **No empezarla dos veces:** un candado contra llamarla con otra subida completa en camino.
- **Leer la cabecera (la época) en la misma lectura que el lote,** para que un lote no salga con la época de otro.
- **No enviar con una restauración pendiente.**
- **Las réplicas apartadas:** un límite o un aviso en el central, y un Warning en la tienda al empezar una subida completa
  (cada una aparta una réplica).
- **Con solo algunos disparadores faltando,** `EncenderAsync` los repone sin olvidar la subida completa: decidir si eso basta o
  también es un hueco.
- **Medir el `WHEN NOT EXISTS` de los disparadores** en el simulador de cajas, con lo demás del paso 3.
- **Pruebas que faltan:** una subida completa cortada a la mitad, un `PrepararAsync` real con una migración pendiente y los
  disparadores puestos, y `SinMarcarAsync` con una transacción de quien llama.

Un trabajador en el servicio de la principal, calcado del que manda a eleventa:

1. Toma lo pendiente en orden de número de cambio, por lotes (unas 500 filas, comprimidas).
2. Lee cada fila como está y arma el lote con: sucursal, época, de qué número a qué número, versión del protocolo y
   versión de la estructura de la base.
3. El central lo aplica en una sola transacción y contesta hasta qué número tiene. Solo entonces la principal borra
   esas marcas (si la fila volvió a cambiar mientras tanto, su número ya es mayor y se queda).
4. **Sin red:** espera y reintenta sola, con pausas que crecen hasta unos minutos. Nunca se rinde y nunca avisa en la
   caja: no es asunto del cajero.
5. **Rechazo del central** (no de la red): el lote va a cuarentena allá, el envío de esa sucursal se detiene y se ve en
   el estado. No se salta lotes: el orden importa.

Se despierta al haber algo nuevo; con internet, una venta está en el central en segundos.

**Época.** Cada base lleva un identificador de época. Si la tienda restaura un respaldo viejo, sus números de cambio
retroceden: el central lo nota (le llega un número menor al que ya confirmó), aparta la réplica que tenía y la tienda
sube todo otra vez con época nueva. Nada se mezcla ni se pisa en silencio. Mudar la base a otra PC conserva la época.
La época también cambia en cada subida completa (revisión del #287): la primera vez que se enciende la bandeja y cada vez
que estuvo apagada. Así el central aparta la réplica de antes y no se queda con filas que se borraron sin marcarse.

**Versiones distintas.** El central se actualiza primero. Si una tienda llega con una estructura más nueva que la del
central, el central contesta «todavía no» y la tienda guarda lo suyo hasta que el central se actualice; no se pierde
nada. Una columna que el central no conoce nunca se descarta callada.

**Primera subida.** Al enlazar, se marca todo y sube por el mismo camino. Con un año de ventas son cientos de miles de
filas: hay que medir cuánto tarda con la base ficticia. Si pasa de un par de horas, el plan B es sembrar la réplica con
un respaldo y subir solo lo posterior. El historial importado de eleventa sube al final y no detiene lo del día.

### 5. La réplica en el central

- Se escribe **sin** pasar por las reglas del `PosDbContext` (hallazgo 4): un aplicador propio pone la fila tal cual,
  con su versión y sus fechas de origen, sin historial, sin avisos y sin revisar solo-agregar.
- Las referencias entre filas se comprueban al cerrar cada lote, no fila por fila, para no depender del orden dentro
  del lote.
- La réplica es de solo lectura para todo lo demás. Nadie la edita: si algo está mal, se corrige en la tienda y sube.
- Su estructura la migra el central con las mismas migraciones del POS.

### 6. El cuadre diario

Dos comprobaciones, las dos automáticas:

- **Que la réplica es igual al original.** La tienda manda, al cerrar el día y cada cierto tiempo, un resumen por
  tabla: cuántas filas y una suma de comprobación. El central calcula lo mismo sobre la réplica. Si una tabla no
  coincide, la tienda vuelve a marcar esa tabla y sube de nuevo; si tras eso sigue sin coincidir, queda como
  **diferencia** visible y avisa.
- **Que el día cuadra como negocio.** Sobre la réplica corre el mismo cálculo del corte del día que usa la tienda;
  ventas, cobros, movimientos y cortes deben dar lo mismo que allá. Esto es lo que después enseña el panel.

El cuadre es también la red de seguridad de los disparadores: lo que se les escapara, aparece aquí.

### 7. Identidad y llaves

- **Esta instalación sabe qué sucursal es.** Hoy no existe ese dato: unos 10 lugares del servicio toman «la primera
  sucursal». Se guarda en la base (una fila única: sucursal de esta instalación y época) y esos lugares la usan. El más
  serio es la lectura de eleventa (`SincronizacionEleventa.cs:127`).
- **Enlazar una sucursal.** En el central se genera un código de un solo uso (en la 6.1, con un comando; en la 6.3,
  desde el panel). En la principal, Configuración pide la dirección del central y ese código, con permiso de dueño. El
  central devuelve la llave de la sucursal una sola vez; se guarda como la llave del servicio (cifrada por Windows,
  fuera de los respaldos) y el central guarda solo su huella. La llave nunca va a un archivo de texto, a la línea de
  órdenes ni a un registro.
- Cada petición lleva la llave; el central solo deja a cada sucursal escribir en su réplica.
- **La época cambia una sola vez por restauración** (visto al revisar el paso 1; también cambia en cada subida completa): si el último paso de restaurar falla y se
  repite al arrancar, no debe salir otra época, porque cada época nueva es apartar la réplica y subir todo. Y si una base
  tiene sucursal pero no identidad, la tienda no sube: primero se fija.
- **Sin confianza local en el central.** En modo central no existe el paso sin llave desde la misma PC, ni la página de
  la caja. Así el «hueco del proxy» de la lista vieja no llega a existir allá.

### 8. Por dónde viaja (aprobado)

Por NetBird, como el panel: el central no abre ningún puerto a internet y solo escucha en su dirección de la red
privada. NetBird ya cifra el tramo.

- **Lo que implica:** NetBird instalado en la caja principal de cada sucursal. El dueño ya lo aprobó para la matriz y
  la sucursal 2, en cualquier momento.
- **Si NetBird se cae** (tiene mantenimientos semanales), la subida espera y se pone al día sola.
- **Más adelante,** si se quiere que la subida no dependa de NetBird, el central se expone por HTTPS con Caddy; no
  cambia nada del protocolo.

### 9. El modo central

El mismo programa del servicio, con `PapeleriaPos:Modo` en `Central` en su configuración. Arranca solo lo suyo: recibir, las réplicas,
el cuadre y el latido. No arranca la venta, el puente de eleventa, Telegram, la vigilancia de impresoras, el
descubrimiento en la red ni Control Print.

Para que corra en la nube (Linux, ARM de 64 bits):

- **Carpeta de datos:** fuera de Windows, `/var/lib/papeleriapos` por omisión (antes caía en `/usr/share` y no arrancaba).
- **Publicación** `linux-arm64` en el flujo del instalador, además de la de Windows.
- **Lo nativo:** el servicio arrastra SkiaSharp (logo, fotos) y el quitafondos con su modelo de 26 MB. El central de la
  6.1 no usa ninguno. **Verificado (paso 2):** OnnxRuntime trae su parte para ARM; SkiaSharp no trae la de Linux (faltaría
  `SkiaSharp.NativeAssets.Linux`). El central no carga ninguno, y su publicación va sin el modelo ni OnnxRuntime.
- **Lo que quedó para después del paso 2:**
  - *Antes del paso 4:* `LlaveDelServicio` cifra con DPAPI, que no existe en Linux. Si el central necesita llave propia,
    va por otro camino. Pruebas de ese paso: las rutas exactas (ya está la de hoy), y que con llave, desde la misma
    máquina y sin llave, contesten 401.
  - *Antes del paso 5:* `Central:Urls` (dónde escucha el central) y `Central:Bandeja` (en la tienda) comparten sección
    con sentidos distintos. Decidir los nombres. Y `Central:Urls` acepta hoy cualquier IP concreta, también una pública
    y en HTTP: exigir loopback, `100.64.0.0/10` (NetBird) o `fd00::/8`, o al menos avisar.
  - *Antes del paso 8:* la publicación ARM solo se revisa con `file` y nunca se ha ejecutado (ver si hay un runner ARM).
    El programa fija `es-MX`, así que la autocontenida necesita `libicu`, y el guion la instala o la comprueba. La unidad
    de systemd: `Type=simple` (no usa `UseSystemd`), `Environment=PapeleriaPos__Modo=Central` (que no dependa de
    servicio.json, que es opcional), `StateDirectory=papeleriapos` y `StateDirectoryMode=0700`, y nunca como root
    (`SetUnixFileMode` sigue los enlaces: dejaría `/var/lib` en 0700). En Linux, exigir el modo explícito. Un modo inválido
    hoy termina en una excepción sin atrapar (SIGABRT, y con `Restart=` daría vueltas): salir con un código limpio o poner
    `RestartPreventExitStatus`. Y comprobar en la máquina que la ARM recortada corre sin `libonnxruntime*.so`, que su
    `.deps.json` todavía nombra (la `linux-x64` recortada igual sí arranca).
- **Restaurar** hoy reinicia el servicio «a la Windows»; en el central la restauración es otra (abajo).
- Un guion de instalación en el repositorio (`instalacion/central/`): usuario sin privilegios, servicio del sistema que
  se levanta solo, cortafuegos, NetBird, Litestream y el latido. Sin ningún secreto dentro: los pide al correrlo.

### 10. Respaldo y vigilancia del central

- **Litestream** copia de continuo `central.db` y cada réplica a Backblaze B2. El servidor es desechable.
- **Restaurar el central** = máquina nueva, guion, bajar de B2. Y si B2 también fallara, cada tienda puede volver a
  subir todo: las réplicas se reconstruyen desde su origen.
- **Healthchecks.io:** el central reporta su latido, y por cada sucursal reporta «la última vez que supe de ella».
  Avisa por correo si el central calla o si una principal no sube en horario.

### 11. Lo que se ve en la tienda

Una sola tarjeta en Configuración, «Central»: enlazada o no, cuánto falta por subir, cuándo fue la última subida y, si
la hay, la diferencia del último cuadre. Toda con teclado. Nada en la pantalla de venta.

## Arreglos previos: lo que de verdad hace falta antes

Revisada la lista vieja contra el código de hoy:

| Arreglo | Estado hoy | Cuándo |
|---|---|---|
| Identidad fija de la instalación; quitar «primera sucursal» (unos 10 lugares del servicio) | No existe | **Antes de la 6.1** |
| Carpeta de datos en Linux, publicación ARM, servicio del sistema | No existe | **Antes de la 6.1** |
| Guardar filas recibidas sin efectos (avisos, historial, versión) | No existe; lo resuelve el aplicador de la réplica | **En la 6.1** |
| Hueco de confianza local frente a un proxy | Acotado en la tienda; en el central no aplica | **En la 6.1** (modo central) |
| Clave «M» repetida en las dos sucursales | Sigue | 6.2 (con réplicas separadas no choca) |
| Llaves únicas que chocan (usuario, código, marca, sinónimo, permisos por defecto) | Siguen | 6.2 |
| Prefijo de sucursal en los códigos internos | No hay | 6.2 |
| Borrados sin rastro | Ya dejan rastro, salvo ligas con proveedor | 6.2, lo que falta |
| Autor y sucursal de origen en el historial de precios | Tiene versión; falta autor | 6.2 |
| Intentos de PIN fuera de la fila del usuario | Ya no suben versión; siguen en la fila | 6.2 |
| Un usuario de otra sucursal puede entrar y autorizar | Sigue | 6.2 (solo importa con usuarios compartidos) |
| Las dos trampas del precio por sucursal | Confirmadas; ningún código crea aún un precio por sucursal | 6.2, con pruebas antes |
| Días de descanso | No existen (solo hora de apertura y cierre) | Cuando haga falta; no toca la sincronización |

## Pasos (cada uno, un PR chico)

1. **Identidad de la instalación** y quitar los supuestos de «primera sucursal». **Hecho** (PR #265, 2026-11-30): la fila
   `Instalacion` con la sucursal y la época, que cambia al restaurar un respaldo y se conserva al mudar de PC.
2. **Linux:** carpeta de datos, publicación ARM en el flujo, arranque en modo central vacío. La suite ya corre en Linux.
   **Hecho** (PR #263 y #276, 2026-11-30): `/var/lib/papeleriapos` en 0700; `PapeleriaPos:Modo` en `Central` solo
   contesta `/api/central/estado`; un modo desconocido no arranca; `Central:Urls` solo acepta localhost o una IP
   concreta, y `Kestrel:Endpoints` no se deja; el trabajo `central-linux` de «Instalador de prueba» publica `linux-arm64` sin lo de la tienda. Queda pendiente
   (abajo, en «El modo central»).
3. **La bandeja:** `PorSubir`, los disparadores y la clasificación de tablas, apagada. Medir su costo con el simulador.
4. **El central recibe:** `central.db`, enlace de sucursal, réplica, aplicador, cuarentena, época y versiones.
5. **La tienda manda:** el trabajador de subida y la tarjeta «Central» en Configuración. No sube mientras exista el pedido de
   restauración (`pos.db.restaurar`, `RestauracionDeRespaldos.Pedido`): si al restaurar no se pudo guardar su renglón de la
   bitácora, la base sigue con la época del respaldo hasta el siguiente arranque, que la cambia (revisión del PR #268).
6. **El cuadre** y la resubida de lo que no coincida.
7. **El simulador con central:** dos sucursales simuladas y las [fallas a provocar](../prueba-sucursales-linux.md#fallas-a-provocar)
   (central apagado, tienda sin internet un día, corte a media subida, reenvío repetido, respaldo viejo restaurado).
   Las dos bases ficticias necesitan **semillas distintas**: con la misma, los datos ficticios dan el mismo
   identificador de sucursal (visto al revisar el paso 1).
8. **El servidor de verdad:** guion, Oracle, NetBird, Litestream, Healthchecks y una restauración completa ensayada.
9. **Encender en la matriz,** un fin de semana, con el dueño.

Los pasos 1 a 7 no necesitan ninguna cuenta ni tocar la tienda. Para el 8 el dueño crea las cuentas (Oracle con su
tarjeta, NetBird, Backblaze, Healthchecks); se le da la guía cuando toque.

## Cómo se sabe que salió bien

- Ninguna fila perdida ni duplicada: el cuadre de cada día en cero diferencias durante el ensayo.
- Una venta llega al central en menos de 2 minutos con internet; tras 8 horas sin conexión se pone al día en menos de
  2 minutos, y tras 3 días en menos de 5.
- El cobro y el escaneo no se hacen más lentos de forma medible con la bandeja encendida.
- Con el central apagado una noche entera, la tienda vende igual y al volver sube sola.
- El central reconstruido desde cero (máquina nueva más B2) en menos de 30 minutos.

## Fuera de la 6.1

Bajar catálogo, precios, usuarios o actualizaciones (6.2); el panel (6.3); traspasos en línea y compras repartidas
(6.4); la sucursal 2, que sigue con eleventa: mientras tanto la segunda sucursal del ensayo es simulada.

## Respuestas del dueño (2026-11-30)

- Hay tarjeta para Oracle. El panel empieza solo por NetBird y se prueba.
- El encargado y sus permisos, y la fecha, cajas y horario de la sucursal 2, no se deciden ahora: son configuración.
- Cambia precios de su sucursal quien tenga el permiso. La mercancía se recibe donde esté autorizado.
- No se devuelve en una sucursal lo comprado en la otra.
- La prueba en una máquina propia con Linux no hace falta: se ensaya directo en Oracle, con datos ficticios.

## Aprobado por el dueño (2026-11-30)

1. **Una réplica por sucursal** (decisión 1): sí, **como punto de partida**. Unir las sucursales en un solo catálogo es
   la razón principal de que exista el central, así que es **lo primero que se resuelve después de la subida**: el
   [diseño del catálogo único](central-catalogo-unico.md) (la 6.2) ya está escrito, y ningún paso de la 6.1 debe estorbarlo.
   Lo que hay que resolver ahí: emparejar los productos de las dos sucursales (hoy con identificadores distintos, cada
   uno de su eleventa), quién manda sobre el catálogo mientras eleventa siga en uso, y las llaves que chocan.
2. **No suben nunca** el PIN ni las miniaturas de documentos de clientes (decisión 2): «no hace falta tenerlos arriba».
   Las fotos de productos sí suben.
   Tampoco el nombre del documento de cada impresión: sube como «Impresión 1, 2, 3…», con todo lo demás de la impresión.
3. **NetBird en la caja principal** (decisión 8): sí; se puede instalar en cualquier momento, en la matriz y en la
   sucursal 2.
