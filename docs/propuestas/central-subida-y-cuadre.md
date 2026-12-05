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
  cambios: el panel de la 6.3 reutiliza sus cuentas, con páginas propias.
  *Corregido el 2026-12-04:* aquí decía que el panel «reutiliza las pantallas de hoy apuntando a otra base». No se puede:
  ninguna pantalla lee la base ([central-panel.md](central-panel.md), hallazgo 1).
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

**Para el paso 5** (revisión del #296; resuelto en [«La tienda manda»](#la-tienda-manda-paso-5)), con lo que ya dejó la bandeja (`QueSeEnviaAsync`, `EmpezarSubidaCompletaAsync`,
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
En el central, cada una aparta una réplica entera, con un aviso para el dueño: hasta 5 apartadas por sucursal y al menos
10 minutos entre una época y otra; más allá, contesta 503 ([abajo](#lo-que-contesta-el-central)).

**Versiones distintas.** El central se actualiza primero. Si una tienda llega con una estructura que el central no conoce
(una que no está entre sus migraciones), el central contesta «todavía no» y la tienda guarda lo suyo hasta que el central se actualice; no se pierde
nada. Una columna que el central no conoce nunca se descarta callada.

**Primera subida.** Al enlazar, se marca todo y sube por el mismo camino. Con un año de ventas son cientos de miles de
filas: hay que medir cuánto tarda con la base ficticia. Si pasa de un par de horas, el plan B es sembrar la réplica con
un respaldo y subir solo lo posterior. El historial importado de eleventa sube al final y no detiene lo del día.

### 5. La réplica en el central

- Se escribe **sin** pasar por las reglas del `PosDbContext` (hallazgo 4): un aplicador propio pone la fila tal cual,
  con su versión y sus fechas de origen, sin historial, sin avisos y sin revisar solo-agregar.
- Las referencias entre filas no se exigen al aplicar: el corte entre lotes puede dejar un renglón antes que su venta
  (visto al escribir el contrato, [abajo](#lo-que-aplica-el-central-no-confía-en-la-tienda)). Las revisa el cuadre.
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

El detalle del paso 6 (qué se resume, cuándo, cómo se repara y su contrato) está en [central-cuadre.md](central-cuadre.md).

### 7. Identidad y llaves

- **Esta instalación sabe qué sucursal es.** Hoy no existe ese dato: unos 10 lugares del servicio toman «la primera
  sucursal». Se guarda en la base (una fila única: sucursal de esta instalación y época) y esos lugares la usan. El más
  serio es la lectura de eleventa (`SincronizacionEleventa.cs:127`).
- **Enlazar una sucursal.** En el central se genera un código de un solo uso (en la 6.1, con un comando; en la 6.3,
  desde el panel). En la principal, Configuración pide la dirección del central, ese código y el PIN de quien enlaza, con
  permiso de dueño, y solo en la ventana de la caja principal ([cómo](#enlazar-con-pin-auditoría-2-ad-01-y-ad-02)). El
  central devuelve la llave de la sucursal una sola vez; se guarda como la llave del servicio (cifrada por Windows,
  fuera de los respaldos) y el central guarda solo su huella. La llave nunca va a un archivo de texto, a la línea de
  órdenes ni a un registro.
- Cada petición lleva la llave; el central solo deja a cada sucursal escribir en su réplica.
- **La época cambia una sola vez por restauración** (visto al revisar el paso 1; también cambia en cada subida completa): si el último paso de restaurar falla y se
  repite al arrancar, no debe salir otra época, porque cada época nueva es apartar la réplica y subir todo. Y si una base
  tiene sucursal pero no identidad, la tienda no sube: primero se fija. Además de restaurar, la cambia **cada subida
  completa** (#296): apagar y encender la bandeja cuesta una réplica apartada en el central.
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
    máquina y sin llave, contesten 401. **Resuelto en [el contrato](#el-enlace):** el central no tiene llave propia ni
    cifra nada; guarda solo la huella de la llave de cada sucursal.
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
la hay, la diferencia del último cuadre. Toda con teclado. Nada en la pantalla de venta. Solo sale donde el central está
encendido (`Central:Activo`, apagado de fábrica): una sucursal sin central no la ve.

## El contrato de la subida (paso 4)

Lo que se dicen la tienda y el central, escrito antes del código (2026-12-01). Los tipos están en
`PapeleriaPos.Nucleo.Central` (`ContratoDeSubida`, `LoteDeSubida`, `ValorDeFila`), que usan los dos lados: la tienda arma y
manda (paso 5) y el central recibe (paso 4). Si algo cambia de forma que el otro lado no lo entienda, sube la versión del
protocolo (hoy, 1).

### El lote

`POST /api/central/lotes`, con `Authorization: Bearer <llave>` y `Content-Encoding: gzip`: un JSON comprimido. Sin ese
encabezado, el central contesta 400 sin leer el cuerpo.

```json
{
  "protocolo": 1,
  "sucursal": "5f0c1d2e-3a4b-4c5d-8e6f-708192a3b4c5",
  "epoca": "0a1b2c3d-4e5f-4061-8273-8495a6b7c8d9",
  "estructura": "20261201043502_NumeroDelDia",
  "desde": 1200,
  "hasta": 1712,
  "tablas": [
    { "tabla": "Departamentos", "columnas": ["Id", "Nombre", "Version"],
      "filas": [["7C9E6679-7425-40DE-944B-E07FC1F90AE7", "Papelería", 3]] }
  ],
  "borrados": [
    { "tabla": "Marcas", "llave": ["0F8FAD5B-D9CB-469F-A165-70867728950E"] }
  ]
}
```

- **La cabecera** dice de quién es (la sucursal de la identidad de la base, que tiene que ser la de su llave), de qué época,
  de qué estructura (la última migración aplicada en esa base) y qué tramo trae. Sus nombres no cambian entre versiones del
  protocolo: de un lote más nuevo, el central lee al menos eso.
- **El tramo:** trae todo lo marcado en la bandeja con número de cambio mayor que `desde` y hasta `hasta`, sin saltarse
  nada. `desde` es lo último que el central le confirmó a la tienda (0 la primera vez y al empezar una época). Los números
  de la bandeja no van seguidos (una fila que vuelve a cambiar toma otro), así que el lote no dice cuáles trae, sino el
  tramo entero. Un lote sin filas, con `desde` igual a `hasta`, sirve para preguntar dónde va el central. De una época que
  el central no conoce, con `desde` en 0, empieza esa época (aparta la réplica anterior) y contesta «repetido» con 0; con
  `desde` mayor que 0, contesta «hueco» con 0 y no crea nada.
- **Las filas,** por tabla: cada una como está ahora en la tienda, con su llave entre sus columnas. Cada valor va con su
  tipo de SQLite y sin convertir: `null`, entero (`42`), real (siempre con punto o exponente: `42.0`), texto, y los bytes
  como `{"b64": "…"}`. Un Guid es el texto que guardó la base. Así el cuadre compara lo mismo de los dos lados.
- **Los borrados:** la tabla y la llave, la de `PorSubir.Llave` tal cual (ya es un arreglo JSON con esa forma).
- Cada fila (tabla y llave) va una sola vez en el lote, entre las filas o entre los borrados.
- **Los nombres** de tablas y columnas son letras sin acento, números y guion bajo (hasta 128), y la estructura es el Id de
  una migración (14 dígitos, guion bajo y su nombre). Un lote con otra cosa (comillas, espacios, saltos de línea, SQL) se
  rechaza sin buscar el nombre en el modelo ni repetirlo en ningún mensaje. A lo más 200 tablas y 200 columnas por tabla.

### Lo que contesta el central

| Resultado | HTTP | Cuándo | Lo que hace la tienda |
|---|---|---|---|
| Aceptado | 200 | `desde` ≤ donde va el central < `hasta` | Borra sus marcas hasta `hasta` |
| Repetido | 200 | `hasta` ≤ donde va el central: ya lo tiene, no lo vuelve a aplicar | Borra sus marcas hasta el `hasta` de la respuesta |
| Hueco | 409 | `desde` pasa de donde va el central, o es una época nueva que no empieza en 0 | Vuelve a mandar desde el `hasta` de la respuesta |
| Cuarentena | 202 | Un protocolo más nuevo que el del central, una estructura desconocida (no está entre sus migraciones) o una tabla que no conoce | No borra nada; deja de mandar esa sucursal y reintenta cada tanto |
| Rechazado | 400, 413, 422 | No se lee (gzip o JSON rotos o cortados), pasa los límites, su forma no sirve, un valor no es del tipo de su columna (o es nulo donde no puede), es de una época ya apartada, o la tienda es más vieja de lo que el central lee | No borra nada; se detiene y lo dice en su estado |

Cada respuesta lleva el resultado, `hasta` y, si no se aceptó, el motivo en palabras. `hasta` es dónde va el central en
esa época después del lote; en «rechazado» es **siempre 0** (no dice nada de dónde va). Los motivos son textos fijos: lo
que dijo el lector de gzip o de JSON (que puede traer pedazos del lote) va solo al registro del central. El rechazo por una
época ya apartada lleva además `codigo` = `epoca-apartada` (paso 5, tercera revisión): la tienda actúa por el código y el
motivo queda para personas; un rechazo sin código la detiene. Sin código, `codigo` no va en el JSON: las demás respuestas
no cambian.

Las que no son sobre el lote llevan solo el motivo:
- **401** sin llave o con una que no es, también desde la misma máquina. Más de 20 en un minuto desde una misma dirección
  se contestan **429**.
- **403** si el lote es de otra sucursal.
- **429** por ir muy rápido: 120 lotes por minuto por llave, o con otro lote de la misma llave todavía a medias (la tienda
  manda uno a la vez).
- **503** si el central no puede ahora: sin espacio en disco, la sucursal ya tiene 5 réplicas apartadas, empezó otra
  época hace menos de 10 minutos (abajo), o su réplica está dañada (las demás sucursales siguen).

Con 429 y 503 la tienda reintenta después (`Retry-After`), como sin red. La tienda solo borra marcas con «aceptado» o
«repetido»; con cualquier otra respuesta, o sin respuesta, se quedan.

**En qué orden revisa el central** (lo primero que falla es lo que contesta):
1. La llave (401) y los topes de peticiones (429).
2. Que no haya otro lote de esa llave a medias (429): de cada llave, uno a la vez desde antes de leer el cuerpo.
3. `Content-Encoding: gzip` (400) y el tamaño del cuerpo comprimido (413), al leerlo y antes de descomprimir.
4. Lo descomprimido (413), con el candado de la sucursal: de cada una, un lote a la vez en memoria.
5. Que se lea la cabecera (400) y que la estructura tenga la forma de un Id de migración (422).
6. Que el lote sea de la sucursal de la llave (403).
7. Un protocolo más nuevo o una estructura desconocida: cuarentena. Una estructura más vieja que la mínima: rechazado.
8. La forma del lote (400 o 422) y una tabla que no conoce: cuarentena.
9. Contra el modelo: llave completa, filas sin repetir, tipos (422).
10. La época: apartada (422); nueva que no empieza en 0 (hueco); nueva con 5 apartadas o muy seguida (503).
11. La réplica: dañada (503 y un aviso; no detiene a las demás sucursales).
12. El orden: hueco, repetido o aceptado. Si al escribir falla una restricción de la base (un nulo donde no puede ir), se
   deshace el lote entero y se contesta rechazado (422), no un error 500 que la tienda repetiría para siempre.

`GET /api/central/estado` es la única ruta sin llave ni código (`ContratoDeSubida.RutaDelEstado`), y contesta solo el modo y la
versión del programa.

- **En «repetido», `hasta` es dónde va el central,** que puede ser más que el `hasta` del lote (otro lote ya llegó más
  lejos). La tienda borra sus marcas hasta ese número: una marca que sigue en su bandeja con un número menor no cambió
  desde que subió (si hubiera cambiado, tendría un número nuevo y mayor).

- **Fuera de orden es un hueco:** el central no guarda un lote que llega antes que el anterior. Lo que trae es el estado
  de sus filas cuando se armó; guardarlo para después podría poner encima un estado más viejo que uno ya aplicado.
- **Un lote que se encima** con lo que ya tiene el central (`desde` antes de donde va, `hasta` después) se aplica entero:
  pasa si se perdió una respuesta y la tienda volvió a armar desde lo último confirmado. Como cada fila es su estado
  actual, aplicarla otra vez no cambia nada.
- **Una época nueva** que empieza en 0 aparta la réplica de la época anterior (no la mezcla ni la borra) y empieza otra.
  Un lote de una época ya apartada (de esa sucursal) se rechaza. Se acepta sin preguntar (quien tiene la llave es la tienda
  misma), pero queda como **aviso para el dueño**, en una fila de `central.db` y en el registro: «la sucursal X empezó una
  época nueva el día D». Pasa al restaurar un respaldo y en cada subida completa (#296): apagar y encender la bandeja aparta
  una réplica entera.
- **Las réplicas apartadas no se borran solas, y tienen tope:** hasta 5 por sucursal. Con 5, una época nueva no aparta
  otra: contesta 503, deja **un** aviso y espera a que alguien borre a mano las que ya no sirvan. Ese aviso es uno por
  sucursal y motivo mientras dure: cada reintento de la tienda le pone la fecha nueva y le suma a su cuenta, en lugar de
  escribir otro. Con menos de 2 GB libres en el disco, también avisa (igual, uno mientras dure).
- **Borrar una apartada es a mano y explícito:** `central-apartadas` las lista; `central-apartadas --borrar <sucursal>
  <época>` pide confirmarlo (escribir la época otra vez) y borra la carpeta y su renglón en `central.db`. Nunca se borra
  nada solo.
- **Entre dos épocas nuevas de una sucursal pasan al menos 10 minutos.** Una más seguida contesta 503 con el tiempo que
  falta, sin apartar nada: una tienda que reinicia su subida completa una y otra vez no llena el disco.
- Los avisos se ven en la máquina del central con `central-avisos` y, desde la 6.3, en el panel.

### Lo que aplica el central: no confía en la tienda

- **Con su propia lista** (`LoQueSubeAlCentral` de su versión): solo las tablas que viajan y solo las columnas que suben.
  Una columna de más (el `Documento` de una tienda vieja o alterada) **se descarta** y queda en el registro del central en
  una sola línea por lote («N columnas descartadas», con las primeras por nombre), nunca el valor. Una tabla que conoce y
  que no viaja, igual.
- **Cada valor, del tipo de su columna** en el modelo del central: entero, real, texto o bytes, y nulo solo donde la
  columna lo deja. Uno que no, rechaza el lote entero (422) sin aplicar nada.
- **Lo que no conoce espera (cuarentena):** una tabla que no existe en su modelo, una estructura que no está entre sus
  migraciones o un protocolo más nuevo. No aplica nada ni guarda el cuerpo ni ningún archivo: la tienda no borra sus marcas
  hasta que un lote se acepta, así que el lote no se pierde. El central anota en `central.db` que la sucursal espera a que
  se actualice, con la cabecera del lote (época, tramo y estructura), el motivo y la huella del cuerpo; queda también en el
  registro, y se quita cuando le acepta un lote o le contesta «repetido». La tienda reintenta cada tanto; con el central ya
  actualizado, el mismo lote entra.
- **El central se actualiza antes que las tiendas.** Una tienda más vieja sube igual mientras su estructura no sea más
  vieja que la **estructura mínima** que el central todavía lee (`ContratoDeSubida.EstructuraMinima`): lo que el central
  tenga de más queda en la réplica con su valor por omisión. Pero si una migración del central quitó o renombró una columna
  (o una tabla) que viaja, lo de una tienda de antes de esa migración ya no cae donde debe: la columna vieja llegaría «de
  más» y se descartaría callada. Esa migración sube la estructura mínima, y un lote de una tienda más vieja que la mínima no
  se aplica: se rechaza con «actualiza la tienda» y la tienda no borra sus marcas; al actualizarse, sube con la estructura
  nueva. Una prueba del repositorio revisa las migraciones posteriores a la mínima: si una quita o renombra una columna o
  una tabla que viaja, no pasa hasta subir la mínima (o decidir otra cosa).
- **Pone cada fila tal cual** (`INSERT … ON CONFLICT (llave) DO UPDATE`), sin pasar por el `PosDbContext` (hallazgo 4): sin
  versión ni fechas del central, sin historial y sin avisos. No usa `INSERT OR REPLACE`: en SQLite reemplazar es borrar y
  agregar, y con las referencias encendidas borrar una venta se llevaría sus renglones. Además, **la conexión de la
  réplica va con `PRAGMA foreign_keys=OFF` y la réplica no tiene disparadores**: ni un borrado se lleva a otras filas (cada
  hija que se borró en la tienda llega con su propio borrado). Una prueba lo revisa: volver a poner una fila madre no borra
  ni toca a sus hijas. Lo que no sube (el PIN, la miniatura, el nombre del documento) queda vacío al agregar la fila y no se
  toca al cambiarla. Primero los borrados, después las filas.
- **Una fila que choca con otra por un valor único** (un código de barras que pasó de un producto a otro): la otra se
  quita, porque en la tienda ya no lo tiene y su estado nuevo viene en el mismo lote o en uno siguiente. Si viene en el
  mismo lote, no hay nada que decir. Si no, no pasa callado: queda en el registro del central (la tabla y la llave de la que
  se quitó, nunca sus valores) y en una fila de `central.db` con la sucursal, la tabla y la llave, para el cuadre. Si un
  duplicado de verdad se perdiera así, el cuadre lo encuentra ahí.
- **Las referencias no se exigen al aplicar** (cambia lo que decía la decisión 5). Un renglón de venta puede llegar en un
  lote y su venta en el siguiente: la venta que cambió después de sus renglones (al cobrarse) tomó un número de cambio
  mayor, y el corte entre lotes puede caer en medio. Exigirlas al cerrar cada lote detendría la subida en algo normal. La
  réplica no las revisa al escribir; el cuadre (paso 6) sí.
- **Todo el lote en una transacción de la réplica,** con «hasta dónde voy» (la tabla `__Recibido` de la réplica) en la
  misma. Un corte a la mitad (un apagón, el disco lleno) no deja nada a medias: la tienda lo vuelve a mandar.
- Los lotes de una sucursal se aplican de uno en uno; los de sucursales distintas, a la par.
- **La réplica no lleva disparadores de la bandeja ni corre nada de la tienda** (ni la numeración de impresiones, ni la
  limpieza de nombres, ni los permisos de fábrica): se abre migrada y nada más. Si alguna trajera disparadores (una copia
  de una base de tienda), se le quitan antes de migrarla.
- **Las réplicas se migran al arrancar el central,** antes de atender, como la base de la tienda: primero se quitan los
  disparadores que trajera, después el candado de una migración cortada (`QuitarCandadoDeMigraciones`) y luego se migra,
  sin cancelarse a la mitad. Una réplica nueva sale de una plantilla ya migrada en la carpeta del central
  (`plantilla-replica.db`), que se rehace cuando el programa trae migraciones nuevas. Una réplica dañada (o un archivo que no
  es SQLite) no detiene el arranque: se aparta como cualquier otra si no es SQLite, o queda con un aviso y su sucursal recibe
  503 mientras tanto; las demás siguen. `central.db` se migra solo si le falta algo, y antes se le quita el candado de una
  migración cortada.

### Límites

- Un lote pesa a lo más 24 MB comprimido y 64 MB descomprimido (al leer se corta ahí: una bomba de gzip no pasa), con
  5000 filas y borrados. La tienda los arma de 500 filas o 4 MB, lo que llegue primero; una fila más grande va sola. La
  más grande que podía subir era un documento de compra de 10 MB, que cabe; desde el paso 5 su archivo no sube.
- **Las columnas de bytes que viajan hoy:**

  | Columna | Lo más que pesa |
  |---|---|
  | `FotosProducto.Datos` | Un JPEG de 240 píxeles por lado, unos 20 KB |
  | `ConfiguracionesTicket.LogoBits` | El logo en un bit por punto, 384 × 240: 11.5 KB |
  | `ComprasDocumentos.Contenido` | El XML o PDF de una factura de compra, hasta 10 MB: **no sube al principio** ([abajo](#el-trabajador)) |

  `TrabajosImpresion.Miniatura` no sube. **Decidido por el dueño (2026-12-02):** los archivos de las facturas de compra tampoco
  suben al principio; la fila sube sin él. Si después hacen falta en el central, irán por un camino aparte (su tamaño y su
  huella en la fila, los bytes después).
- 120 lotes por minuto por sucursal (la tienda manda uno a la vez y espera); 10 pedidos de enlace por minuto por
  dirección; 20 peticiones sin una llave que sirva por minuto por dirección; un pedido de enlace pesa a lo más 4 KB.
- Los nombres, la estructura y el número de tablas y columnas tienen su límite ([arriba](#el-lote)).

### El enlace

- **El código se genera en el central, en su máquina:** `PapeleriaPos.Servicio central-codigo` (con el usuario del servicio,
  que es el dueño de la carpeta de datos). No hay ruta para generarlo. Son 12 letras y números, sin los que se
  confunden (ni 0 ni O, ni 1 ni I): `K7QM-2XRA-9HTC`. Es de un solo uso y vence a los 30 minutos.
- La tienda manda `POST /api/central/enlace` con el protocolo, el código, su sucursal y su nombre (hasta 100 caracteres, sin
  saltos de línea ni otros caracteres de control). El central contesta la
  llave de esa sucursal, **una sola vez**: 32 bytes al azar en Base64url.
- **`central.db` guarda solo la huella** (SHA-256) de cada llave y de cada código, nunca el valor. Sin DPAPI: en el central
  no hay nada que descifrar. Ni la llave ni el código van a ningún registro.
- **Intentos:** cada código que no sirve cuenta contra todos los vigentes; al quinto se anulan y hay que generar otro.
  Las huellas se comparan en tiempo constante.
- `central-codigo` escribe el código una vez en la terminal de quien lo pidió y nunca en un registro.
- Una sucursal ya enlazada no se enlaza otra vez con un código normal (409): para cambiarle la llave se genera con
  `central-codigo --reenlazar <sucursal>`, y la anterior deja de servir. **Eso también resuelve una respuesta perdida:** si
  el código se gastó pero la llave no llegó a la tienda, se genera uno con `--reenlazar` y se enlaza otra vez.
- Todas las rutas nuevas piden la llave de su sucursal, también desde la misma máquina; la del enlace pide el código. El
  central escucha solo en `Central:Urls`, sin TLS propio: va por NetBird.

### Los archivos del central

- `central.db`: lo propio del central, con su contexto y sus migraciones (`CentralDbContext`), aparte del `PosDbContext`:
  las sucursales enlazadas con la huella de su llave y si esperan a que se actualice el central; los códigos, las épocas
  apartadas (por sucursal y época), las filas quitadas por chocar y los avisos para el dueño.
- `plantilla-replica.db`: una réplica vacía ya migrada, de donde sale cada réplica nueva.
- `sucursales/<id>/replica.db`: un `PosDbContext` migrado con las migraciones de siempre, más `__Recibido`.
- `sucursales/<id>/apartadas/<época>/replica.db`: la réplica de una época anterior, hasta que alguien la borre a mano.
- Fuera de Windows, cada carpeta queda en 0700 y cada base en 0600, solo para el usuario del servicio.

### Hallazgos al escribir el contrato

- **Lo que una migración escribe en la tienda no se marca:** para migrar se quitan los disparadores de la bandeja y se
  reponen después (`BaseDeDatos.PrepararAsync`). Una migración que rellena una columna nueva cambia filas sin marcarlas, y
  en el central la misma migración ya corrió antes, sobre la réplica, cuando las filas de la tienda vieja todavía no
  llegaban. Las dos quedan distintas hasta que el cuadre (paso 6) lo encuentre y la tienda vuelva a subir esa tabla.
  **Decidido, por revisar con el dueño (para el paso 5):** cada migración declara qué tablas que viajan toca con datos (una
  lista por Id de migración, casi siempre vacía); una prueba exige la declaración de cada migración nueva, y al migrar con
  la bandeja encendida la tienda marca completas esas tablas. Todavía no hay ni la lista ni la prueba.

### Para el paso 5

Resuelto en [«La tienda manda»](#la-tienda-manda-paso-5).

- **La tienda revisa los tipos antes de mandar,** con la misma tabla que el central (entero, real, texto o bytes según la
  columna del modelo): un lote con un valor de otro tipo se rechaza entero y la subida se detiene. Antes, medir `typeof()`
  de cada columna que viaja en una copia de la base real, para saber si hay valores guardados con otro tipo.
- **`EstructuraMinimaTests` también debe ver** un cambio de tipo de columna (`AlterColumn`) y un índice único nuevo en una
  tabla que viaja: los dos pueden dejar a una tienda vieja subiendo algo que el central ya no acepta.

## La tienda manda (paso 5)

Escrito antes del código (2026-12-02), cuando el dueño pidió el paso 5. Usa lo que ya dejaron la bandeja (paso 3 y #296) y el
contrato (paso 4).

### Lo medido

Sobre una **copia** de una base del POS armada con los datos reales de eleventa, con el catálogo y el historial completos. Nunca
sobre la original, y aquí no va ningún dato de la tienda, ni cuántos productos o ventas tiene: solo tiempos y tamaños.

- **La subida completa** (`EmpezarSubidaCompletaAsync`):
  - marca cientos de miles de filas en 0.25 s;
  - la base crece unos 40 MB (la bandeja con su índice) y el WAL llega a 39 MB;
  - una caja que escribe a la vez espera a lo más 137 a 190 ms según la corrida (la mediana, 10 a 12 ms), muy por debajo de
    los 5 s de `busy_timeout`.

  Así que se hace con el servicio atendiendo, sin esperar a que Kestrel escuche y sin partirla por tabla. En la PC de la
  tienda (Windows, otro disco) puede tardar varias veces más: se vuelve a medir ahí al encender (paso 9).
- **Los disparadores,** con el `WHEN NOT EXISTS` del eco y cientos de miles de marcas pendientes: escribir con y sin la bandeja cuesta lo
  mismo dentro del ruido (2.3 a 3.6 ms contra 2.7 a 2.8 ms por escritura confirmada; lo que pesa es escribir en el disco).
- **Los tipos guardados:** de las 993 columnas que suben (sin el archivo de las facturas de compra), ninguna tiene un valor de otro
  tipo que el de su columna.
- **La primera subida, sin la red:** armar, revisar, comprimir y confirmar todos los lotes (13 MB comprimidos) toma 9.2 s (4.4 s
  con la lectura diferida de abajo). Con
  la red de la tienda serán minutos, no las «un par de horas» que pedirían sembrar la réplica con un respaldo: el plan B de
  «Primera subida» no hace falta.
- **Armar un lote no detiene un cobro** (revisión del #304): el lote se lee en una lectura diferida, sin el candado de escribir.
  Armar un lote toma 3 ms de mediana y a lo más 79 ms: es lo que antes, con `BEGIN IMMEDIATE`, una caja podía esperar por
  cada lote. Ahora, mientras se arman y confirman todos los lotes de la primera subida, una caja que escribe cada 50 ms espera
  a lo más 15 ms (la mediana, 8 ms): solo lo de confirmar cada lote, que sí escribe.

### El enlace en la tienda

- **Solo con el central encendido en la PC del servicio** (`Central:Activo` en `servicio.json`, apagado de fábrica). Sin él
  no existen las rutas de la tarjeta (contestan 404, o 405 a un POST), la Configuración no la enseña y no sube nada.
- **En Configuración › Central,** con «Configuración de la tienda» (la del dueño), en la ventana de la caja principal y con
  el PIN de quien enlaza: la dirección del central y el código que dio `central-codigo`. El servicio le pide la llave al
  central con la sucursal y el nombre de esta base. Lo de quién y desde dónde está en
  [Enlazar con PIN](#enlazar-con-pin-auditoría-2-ad-01-y-ad-02).
- **La llave se guarda en `central.enlace`,** junto a la base y fuera de sus respaldos, con la dirección y la sucursal. En
  Windows va cifrada para esa PC (DPAPI de la máquina, como `pos.llave`); fuera de Windows, solo la lee el usuario del
  servicio. Ni la llave ni el código van al registro, a la bitácora ni a la base. La bitácora dice «Enlazó la sucursal con
  el central en <dirección>».
- **La dirección** es la del central en NetBird, con su puerto y sin ruta. Va con `http://` solo porque NetBird ya cifra el
  tramo (el dueño decidió que el central se use solo por NetBird): por esa petición viajan el código de un solo uso y la llave
  de la sucursal. Por eso con `http://` solo se acepta la IP de NetBird del central (`100.64.0.0/10`) o la de la misma
  máquina (`127.0.0.0/8`, `::1`: las pruebas y un ensayo con el central en la misma PC). **Las demás redes privadas no**
  (`10/8`, `172.16/12`, `192.168/16`, `fc00::/7`): son la red de la tienda, donde viajarían en claro. Un nombre o una IP
  pública tampoco. La IP se revisa como la entiende `Uri` (`0x64.0x40.0.1`, `1681915905` o `[::ffff:100.64.0.1]` son
  `100.64.0.1`), y esa misma es a la que se conecta.
- **Con `https://`** (el dueño lo aprobó el 2026-12-03, «https me parece bien»): cualquier nombre o IP, con su puerto y sin
  ruta, **solo con la validación normal del certificado**. El cliente no lleva nada que se la salte (ni «aceptar cualquier
  certificado» ni una función propia que decida): un certificado vencido, firmado por sí mismo o de otro nombre no se acepta,
  no se le manda el código y la tarjeta dice «no tiene un certificado válido». Es lo que sirve si algún día el central se
  expone por internet con Caddy.
- **Solo a esa dirección:** el cliente no sigue redirecciones (con un 307 el código o los lotes irían a otra parte) ni usa el proxy
  del sistema (saldrían de NetBird), y no espera más de 10 segundos a conectar.
- **Al enlazar,** lo que contesta tiene que ser un central: una página u otro servicio («En <dirección> no hay un central»), una
  respuesta sin la llave o de otra sucursal no se guardan. En el modo de prueba no se enlaza.
- **Desenlazar** (con confirmación) borra `central.enlace` y apaga la bandeja. Las marcas pendientes se quedan en la base, pero
  apagarla olvida la subida completa: al **enlazar otra vez** se empieza una época nueva y se sube todo, así que el central
  aparta la réplica de antes y cuenta para su tope (5 apartadas, 10 minutos entre épocas). Una sucursal que ya estuvo enlazada
  se enlaza con un código de `central-codigo --reenlazar <sucursal>`. La confirmación dice las tres cosas.
- **`--reenlazar` no es, por sí solo, una época nueva:** en el central solo cambia la llave de la sucursal (la de antes deja de
  servir y la tienda se detiene con «hay que enlazarla otra vez»). La época nueva viene de la tienda: en la tarjeta, enlazar otra
  vez pide desenlazar antes, y desenlazar apaga la bandeja.
- **Una copia de la base en otra PC no lleva el enlace,** porque DPAPI no la deja leer: ahí no sube nada hasta enlazar. Al
  mudar la base a otra PC, el servicio de la nueva arranca sin enlace y apaga la bandeja, que olvida la subida completa: al
  enlazarla (con `--reenlazar`) es una época nueva y se sube todo, como al desenlazar. `instalar-pc.ps1` aparta
  `central.enlace` y `central.confirmado` junto con la base de antes, para que una PC que recibe otra base no suba con la llave
  de la anterior.
- **Si `central.enlace` está pero no sirve** (cifrado en otra PC, dañado): cuenta como sin enlace, y la tarjeta y el «!» dicen que
  hay que enlazar otra vez. **Si está pero ahora no se pudo abrir** (otro lo tiene abierto, un permiso): no cuenta como sin
  enlace. Al arrancar, los disparadores se dejan como estaban (apagarlos olvidaría la subida completa) y el trabajador lo
  vuelve a intentar.

### La bandeja se enciende con el enlace

- Encendida si la base está enlazada y el central está encendido en la PC (`Central:Activo`), salvo en el modo de prueba. Se
  enciende al enlazar, sin reiniciar el servicio, y se apaga al desenlazar. Un `central.enlace` que quedó de cuando estaba
  encendido no cuenta: al arrancar se apaga la bandeja, el trabajador no manda nada y lo dice una vez en el registro.
- `Central:Bandeja` en `false` la apaga aunque esté enlazada; en `true` la enciende sin enlace. **`true` es solo para el
  simulador y las pruebas:** sin enlace nada sube y las marcas se juntan sin tope. Si el servicio arranca así fuera del modo de
  prueba, lo avisa en su registro. Sin ponerlo, sigue al enlace.
- Los nombres se quedan como están: `Central:Urls` es dónde escucha el central, `Central:Bandeja` es la bandeja de la
  tienda (lo que quedaba «antes del paso 5» en «El modo central») y `Central:Activo` enciende el central en la tienda (en el
  central no se usa: allá manda `PapeleriaPos:Modo`).

### El trabajador

`SubidaAlCentral`, un trabajo de fondo del servicio de la caja principal, calcado del que manda a eleventa.

- **Cuándo:**
  - cada 2 segundos revisa, con una consulta barata (`HayQueSubirAsync`), si hay algo después de lo confirmado; solo si hay,
    arma un lote;
  - al enlazar, en el momento (también si estaba detenida).
- **Qué manda** (`BandejaDelCentral.QueSeEnviaAsync`):
  - nada en el modo de prueba, con la bandeja apagada o sin enlace;
  - nada mientras exista el pedido de restaurar (`pos.db.restaurar`);
  - si el central no tiene todo, primero la subida completa.
- **La subida completa:**
  - deja un Warning en el registro: el central aparta la réplica de antes;
  - no se empieza dos veces: con una en camino, `EmpezarSubidaCompletaAsync` devuelve esa en lugar de pedir otra época;
  - si el central contesta 503 (su tope de 5 apartadas, o menos de 10 minutos desde la anterior), espera lo que diga.
- **El lote:**
  - en una sola lectura diferida (`BEGIN DEFERRED`, sin el candado de escribir), con la misma vista de la base: la época, las
    marcas después de lo confirmado en orden de cambio, y cada fila como está ahora (o su borrado si ya no está);
  - hasta 500 filas o 4 MB; una fila más grande va sola;
  - se revisa con la misma regla de tipos del central (`AplicadorDeLotes`). Si algo no cuadra, no se manda: la subida se
    detiene; la tabla y la columna (nunca el valor) van al registro;
  - si no se puede armar (una marca de una tabla que ya no viaja, un real infinito), también se detiene y dice la tabla y la
    columna, en lugar de reintentar sin fin. Al poner los disparadores se quitan las marcas de las tablas que ya no viajan, y si
    el disparador de una tabla cambió (otras columnas suben), esa tabla se marca completa.
- **Lo confirmado** va en `Secuencias` (`bandeja:confirmado:<época>`), que no sube y viaja con la base. Si la época cambió
  entre leer el lote y la respuesta (se restauró un respaldo, se empezó otra subida completa), no se borra nada ni se anota
  como confirmado.
- **Los archivos de las facturas de compra no suben al principio** (el dueño, 2026-12-02: «si solo catálogo al principio»).
  `ComprasDocumentos.Contenido` pasa a lo que no sube (`LoQueSubeAlCentral.NoSuben`): la fila sube sin el archivo (su nombre,
  su folio, su total, quién y cuándo) y en la réplica queda vacío. El cuadre (paso 6) compara solo lo que sube, así que no lo
  cuenta como diferencia. Una prueba revisa que el archivo nunca sale de la tienda.

**Al restaurar un respaldo en la tienda.** La base restaurada trae su «confirmado» y su contador de cambios de antes: si
siguiera en la misma época, sus cambios nuevos tomarían números que el central ya aceptó, le contestaría «repetido» y la tienda
borraría marcas de cambios que nunca subieron. Para que no pase:

- **Restaurar cambia la época** (paso 1: `RestauracionDeRespaldos.DespuesDeMigrarAsync` llama a
  `IdentidadDeLaInstalacion.NuevaEpocaAsync`). En la época nueva no hay ni «confirmado» ni marca de subida completa (las dos van
  por época), así que `QueSeEnviaAsync` contesta «subir todo»: época nueva, se sube todo desde 0 y el central aparta la
  réplica de antes.
- **Mientras exista el pedido de restaurar** (`pos.db.restaurar`) no se manda nada: si el último paso de restaurar falla, la
  base sigue con la época del respaldo hasta el siguiente arranque, que la cambia.
- **Si aun así una base regresa en el tiempo sin cambiar de época** (alguien copia a mano un respaldo viejo encima, con el
  servicio detenido): la base sola no basta para notarlo. Con más cambios nuevos que la ventaja que le llevaba el central, su
  contador ya pasa de donde va el central, y el primer lote quedaría por debajo de él (el central contestaría «repetido» con su
  `hasta` y la tienda borraría marcas que nunca subieron) o lo cruzaría (se aplicaría como si nada). Por eso lo confirmado va
  también **fuera de la base**, en `central.confirmado` (junto a ella y fuera de sus respaldos, escrito de un jalón como el
  enlace): la época y su último `hasta` confirmado, y las 50 épocas que ya pasaron en esa PC. Se escribe después de anotarlo en
  la base, así que si algo se corta queda atrás, que nunca da un regreso falso; al empezar una subida completa se escribe la
  época nueva (y la de antes pasa a las que ya pasaron).
- **Antes de mandar cada lote,** si la base dice menos confirmado que `central.confirmado` en su época, o su época es una que ya
  pasó, la tienda no manda ni borra nada, olvida la subida completa y sube todo con época nueva. Queda también la revisión de
  antes: lo confirmado de su época, o el `hasta` que contesta el central, no puede pasar del contador de `PorSubir`.
- **Nunca sigue a ciegas sin `central.confirmado`** (tercera revisión). La base anota `bandeja:confirmado-fuera` después de
  escribir el archivo la primera vez; con eso se distinguen los dos casos en que falta o no se entiende:
  - **la base ya lo había escrito:** alguien lo quitó o se dañó, y una copia vieja de la base ya no se notaría. Cuenta como
    regreso: se sube todo con época nueva, y el archivo se escribe otra vez con ella. Ningún camino normal llega aquí (mudar la
    base y restaurar un respaldo desde el POS pasan por «subir todo» y escriben el archivo con la época nueva);
  - **la base nunca lo escribió:** es la primera vez con esta versión (o nunca se pudo escribir). Se crea desde lo que dice la
    base y se sigue en la misma época, sin subir todo;
  - **está, pero ahora no se abre** (un permiso, el antivirus): no se manda nada y se reintenta; si sigue igual, avisa (abajo);
  - **se quedó atrás** (se cortó entre la base y el archivo): se pone al día con lo de la base en la siguiente revisión;
  - **no se puede escribir:** lo aceptado se da por bueno igual (se borran sus marcas, avanza la última subida y la pausa vuelve
    a 5 segundos); va al registro una vez por error distinto (no en cada vuelta) y, con 10 veces seguidas, un aviso en la caja
    que se quita en cuanto se escribe;
  - **falta y tampoco se puede escribir** (revisión de los menores): sube todo con época nueva una vez y, si al empezarla el
    archivo no se puede escribir, la caja lo dice ya («no se puede escribir `central.confirmado`», no «tuvo que subir todo varias
    veces»). Que falte el archivo de la época que esa corrida empezó no cuenta como otra copia vieja: sigue subiendo en ella y
    reintenta escribirlo. Si aun así llega al tope de épocas, la detenida dice eso mismo.
- **El límite que queda:** `central.confirmado` va junto a la base, así que copiar a mano toda la carpeta de datos (la base y
  él) los regresa juntos, y eso no se nota. La forma de regresar a un momento anterior es restaurar un respaldo desde el POS, que
  cambia la época.
- **Si el central contesta que la época ya está apartada** (una copia de una época vieja y sin `central.confirmado`), tampoco
  hay nada que reintentar en ella: sube todo con época nueva, sin detenerse. La tienda lo reconoce por el código de la respuesta
  (`epoca-apartada`), no por el texto, que es para personas.
- **Cada vez que la tienda empieza una época por su cuenta** (una copia vieja, un central restaurado que contesta «hueco», una
  época apartada, un `hasta` que pasa de lo que ha marcado), se ve en la tienda: un renglón en la bitácora y un aviso en el «!»
  («La tienda está subiendo todo otra vez al central»), que se quita solo al terminar. Y tiene tope, para que un central que
  contesta mal no la ponga a marcar todo una y otra vez en la base de la caja: nunca dos a menos de 10 minutos (espera lo que
  falta), y con más de 3 en un día se detiene y avisa. Los 10 minutos cuentan, recién arrancado el servicio, desde que empezó la
  época de la base (`Instalacion.EpocaDesdeUtc`), así que un servicio que se reinicia una y otra vez tampoco marca todo en cada
  arranque; las 3 por día se cuentan en memoria.
- Lo prueban `SubidaAlCentralTests` con el central de verdad (una copia de la base puesta encima, con más cambios nuevos que la
  ventaja del central: un primer lote entero por debajo y uno que la cruza; la réplica queda con lo mismo que la tienda),
  `SubidaAlCentralRespuestasTests` (un respaldo restaurado, una copia de la misma época y una de una época que ya pasó; sin
  `central.confirmado` o dañado; la primera vez con esta versión; un corte entre la base y el archivo; un archivo que no se
  puede escribir o abrir; uno que falta y no se puede escribir; el tope de épocas, también al reiniciar) y
  `ConfirmadoFueraDeLaBaseTests`.

**Si la subida se detiene, alguien se entera.** «Rechazado», 401 o 403, un tipo que no cuadra o una base de otra sucursal
detienen toda la subida de la sucursal, y la tarjeta solo la ve quien abre Configuración:

- **Al detenerse, un aviso** por el puerto genérico de los avisos (el «!» de la caja, módulo «Central», nivel atención; no es
  Telegram), con qué hacer en palabras del dueño. Se quita solo cuando vuelve a subir.
- **Con un día sin una subida aceptada** y algo por subir (sin red, el central apagado, NetBird caído), otro aviso igual: la
  venta sigue, pero la tienda lleva un día sin respaldo fuera. Cuenta desde que hay algo por subir (`bandeja:pendiente-desde`),
  no desde la última subida: un domingo cerrado no lo dispara con la primera venta del lunes. También se quita solo.
- **Nunca se queda callada.** Lo de «un día sin subir» se revisa en cada vuelta, también en las que fallan, y desde cuándo hay
  algo por subir se anota en cuanto se ve, antes de armar el lote. Con 10 vueltas seguidas que fallan igual (el archivo del
  enlace o el de lo confirmado que no se abren, algo que truena siempre), un aviso en la caja que se quita con la siguiente vuelta
  buena (también la primera después de reiniciar el servicio). Si lo que truena es armar el lote, a las 10 seguidas se detiene,
  como con un lote que no se puede armar; cualquier vuelta buena en medio empieza la cuenta otra vez.
- **Detenida se queda detenida.** Una vuelta que falla de paso no la pasa a «sin conexión»: el lote rechazado no se vuelve a
  mandar sin «Reintentar» (o reiniciar el servicio).
- **Un aviso ya no vale si se desenlazó** mientras el lote iba en camino: no se pone. Enlazar o desenlazar quita los de antes.
- **Al reiniciar el servicio se reintenta solo,** sin oprimir nada: la detenida vive en memoria. Si el problema sigue, se
  vuelve a detener y a avisar.
- **En el central,** «la sucursal X no ha subido nada en N horas» es parte del latido (Healthchecks, paso 8) y del cuadre
  (paso 6): no de este paso.

Lo que hace la tienda con cada respuesta:

| Respuesta | Lo que hace la tienda |
|---|---|
| Aceptado (`hasta`, el del lote) o repetido (`hasta`, al menos el del lote) | Borra sus marcas hasta `hasta`, si la época sigue siendo la del lote, y lo anota como confirmado (en la base y en `central.confirmado`). Si era la subida completa y `hasta` llega a su último cambio, queda su marca (`ConfirmadoAsync`) |
| Hueco (`hasta`, menos que el `desde` del lote) | El central tiene menos de lo que la tienda ya le confirmó (se restauró el central, o una época nueva que no empezó en 0): olvida la subida completa y sube todo con época nueva |
| Cuarentena | No borra nada. Reintenta cada 15 minutos; la tarjeta dice que espera a que se actualice el central |
| Rechazado | No borra nada. Se detiene y avisa; la tarjeta tiene «Reintentar», y al reiniciar el servicio se reintenta solo. Con el código `epoca-apartada`, sube todo con época nueva |
| 401 o 403 | Se detiene y avisa: la llave ya no sirve; se enlaza otra vez |
| 429 o 503 | Espera lo que diga `Retry-After` (de 5 segundos a una hora; sin él, un minuto) |
| Algo que no es del contrato | Un cuerpo que no se entiende («{}», vacío, HTML de otro servidor, JSON cortado), un aceptado sin `hasta` o con otro que el del lote, un repetido con menos, un hueco al que no le falta nada (`hasta` desde el `desde` del lote), un 5xx o una redirección: no borra nada ni lo cuenta como subida, y reintenta como sin red |
| Sin red o tiempo agotado | Reintenta con pausas de 5 segundos a 5 minutos, que solo vuelven a 5 segundos con una subida aceptada. Nunca se rinde ni avisa en la caja (salvo el aviso de un día) |
| Otro error en la tienda | Reintenta igual; con 10 vueltas seguidas que fallan igual, avisa en la caja (y si es al armar el lote, se detiene) |

### La tarjeta «Central»

- **Solo con `Central:Activo`** en la PC del servicio: sin él, la Configuración no enseña el grupo (tampoco al buscar).
- **Sin enlazar,** en la ventana de la caja principal: la dirección, el código, «Tu PIN» y «Enlazar». Desde otra caja: que se
  enlaza en la caja principal, sin los campos (lo dice el servicio con `SeEnlazaAqui`).
- **Enlazada:**
  - la dirección;
  - el estado: al día, subiendo (faltan N), sin conexión desde tal hora (con su fecha si no es de hoy), esperando a que se
    actualice el central, o detenida; recién enlazada, «Revisando…» hasta la primera vuelta;
  - detenida, en palabras del dueño y con qué hacer («hay que enlazarla otra vez», «avísale a quien lleva el sistema; lo de
    la tienda se guarda aquí y no se pierde»), nunca el error tal cual, que va al registro;
  - la última subida aceptada (se guarda en la base: sobrevive a un reinicio);
  - «Reintentar» si está detenida, y «Desenlazar…», cuya confirmación dice que enlazar otra vez es subir todo, con
    `--reenlazar` y los 10 minutos.
- La diferencia del último cuadre llega con el paso 6.
- Toda con teclado; nada en la pantalla de venta:
  - Enter en la dirección pasa al código y en el código pasa al PIN; con los tres escritos, Enter enlaza (dejarlo oprimido no
    lo repite: el central acepta pocos enlaces por minuto);
  - el PIN se borra después de cada intento; si falla, el foco va a lo que hay que corregir: la dirección, el código o el PIN;
  - Esc en la confirmación la cancela sin cerrar la Configuración (`data-esc` en ella y en sus botones); mientras desenlaza, el
    foco se queda en la confirmación (el botón se deshabilita) y Esc no hace nada;
  - si algo falla, el foco se queda en lo que se oprimió y el error se queda hasta la siguiente acción.

### Enlazar con PIN (auditoría 2, AD-01 y AD-02)

La auditoría 2 encontró que con la llave de cualquier caja, también la del celular, y sin ningún PIN, la sucursal se
enlazaba con un «central» ajeno y le mandaba toda la base y cada venta nueva, aunque el central viniera apagado; y que la
tarjeta salía en toda sucursal. Desde el 2026-12-03:

1. **El ajuste de la PC.** `Central:Activo` en `servicio.json` de la caja principal, apagado de fábrica. Sin él no existen
   las rutas, no hay tarjeta y no sube nada. Se enciende al encender el central en esa sucursal (paso 9), no antes.
2. **Solo desde la ventana de la caja principal, en la PC del servicio.** El servicio lo revisa con tres cosas: la petición
   trae la llave de una caja (no la de la página del servicio, que se abre desde cualquier PC de la red y le habla al
   servicio desde la misma PC), esa caja es la principal (no el celular ni otra caja) y la petición llega de la misma PC
   (`127.0.0.1`). **Lo último es débil:** la auditoría lo señala en A6-17 (un proxy o un túnel en esa PC) y se arregla
   antes de encender el central (ola 4B). Cada intento desde otro lado queda en la bitácora como negado, con la caja de
   la llave.
3. **El PIN de quien enlaza,** otra vez, como al restaurar un respaldo, con los mismos intentos que al entrar. **Es lo que de
   verdad protege:** la llave de la caja principal la puede abrir cualquier cuenta de Windows de esa PC (A6-13). Decidido,
   por revisar (parte de D1 de la auditoría 2).
4. **Nunca con la llave del celular:** el celular no es la caja principal, así que el punto 2 lo rechaza aunque traiga el PIN.
5. **La dirección:** con `http://`, solo la IP de NetBird del central o la misma máquina, nunca la red de la tienda; con
   `https://`, cualquiera, pero solo con un certificado válido ([arriba](#el-enlace-en-la-tienda)).
6. **Un aviso en el «!» de todas las cajas** al enlazar y al desenlazar (cambiar de central es las dos cosas): quién, desde
   qué caja y cuándo, nunca el código ni la llave. Nadie los quita a mano: el trabajador de la subida los retira a los tres
   días, haya o no enlace.

En qué orden se revisa al enlazar, para no gastar nada de más: el permiso de quien entró, que sea la ventana de la caja
principal, el modo de prueba, la dirección (escribirla mal no gasta un intento de PIN), el PIN (sin él no se le habla al
central y el código no se gasta) y, al final, el código en el central.

### Migraciones que escriben datos

Resuelve el hallazgo de arriba, como se decidió.

- **`MigracionesQueEscriben`** dice, por Id de migración, a qué tablas que viajan les escribe datos (`UPDATE`, `INSERT`,
  `UpdateData`…). Una prueba exige que cada migración desde la de la bandeja esté en la lista; casi siempre va vacía.
- **Al migrar con la bandeja encendida,** después de reponer los disparadores, `PrepararAsync` marca completas esas tablas,
  sin quitar las marcas pendientes (un borrado se queda). Con la bandeja apagada no hace falta: encenderla sube todo.
- **Agregar una columna con su valor por omisión no cuenta:** la réplica corre la misma migración y queda igual.
- **Hoy** todas las migraciones después de la de la bandeja van vacías.
- **Reponer los disparadores y marcar** lo de las migraciones va en una sola transacción.

### Lo que queda del #296

- **`EstructuraMinimaTests` también ve** un cambio de tipo de una columna que viaja, o una que deja de aceptar nulos
  (`AlterColumn`), y un índice único nuevo en una tabla que viaja.
- **Con solo algunos disparadores faltando** también hay hueco: lo que se escribió en esas tablas no se marcó. `EncenderAsync`
  olvida la subida completa si falta cualquiera de los que pide el modelo, no solo si faltan todos.
- **Las pruebas que faltaban:**
  - una subida completa cortada a la mitad;
  - un `PrepararAsync` real con una migración pendiente y los disparadores puestos;
  - `SinMarcarAsync` dentro de una transacción de quien llama.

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
4. **El central recibe:** `central.db`, enlace de sucursal, réplica, aplicador, cuarentena, época y versiones. Primero
   [el contrato](#el-contrato-de-la-subida-paso-4), en un PR aparte. **Hecho** (PR #292, el contrato, y #293, 2026-12-01):
   `CentralDbContext` con sus migraciones, `ReplicasDelCentral`, `AplicadorDeLotes`, `ReceptorDeLotes`, `EnlaceDeSucursales`
   y los verbos `central-codigo` y `central-avisos`; `scripts/probar-central.sh` enlaza y sube un lote con el central publicado.
5. **La tienda manda:** el trabajador de subida y la tarjeta «Central» en Configuración. Primero
   [su diseño](#la-tienda-manda-paso-5), en un PR aparte. **Hecho** (2026-12-02, PR #303, el diseño, y #304, el código):
   `SubidaAlCentral`, `LotesDeLaTienda`, `EnlaceConElCentral` (`central.enlace`), la tarjeta `CentralConfiguracion`, los avisos
   del módulo «Central», `MigracionesQueEscriben` y lo que quedaba del #296. No sube mientras exista el pedido de
   restauración (`pos.db.restaurar`, `RestauracionDeRespaldos.Pedido`): si al restaurar no se pudo guardar su renglón de la
   bitácora, la base sigue con la época del respaldo hasta el siguiente arranque, que la cambia (revisión del PR #268).
6. **El cuadre** y la resubida de lo que no coincida. Su detalle, y lo que ya está programado, en
   [central-cuadre.md](central-cuadre.md).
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

El diseño del panel mínimo de solo consulta está en [central-panel.md](central-panel.md).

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
