# Pruebas en la tienda

> Desde el 2026-11-04, `C:\ProgramData\PapeleriaPos` solo lo leen y lo cambian los administradores (menos `Caja`): la base, los
> respaldos, los registros y el `gbak`. Los bloques de PowerShell y el Bloc de notas de esta guía sobre esa carpeta, **como administrador**.
> Y en Edge, sin llave, solo salen `api/estado`, `api/eleventa`, `api/eleventa/envios` y `api/controlprint`.

> Las pruebas reales en la matriz solo se pueden hacer **sábado y domingo** ([forma de
> trabajar](notas.md#forma-de-trabajar)). Aquí se junta lo que necesita la tienda, en orden, para prepararlo entre
> semana y no perder tiempo ahí. Sin tocar los datos de eleventa: en la tienda solo se lee, y escribir en el eleventa
> real va después de las semanas de prueba contra una copia y con el visto bueno del dueño
> ([piloto](migracion-eleventa.md#lo-que-falta-para-el-piloto-diseño-2026-10-12-por-aprobar)). Su configuración de red
> solo se cambia en el fin de semana de la red, si el dueño lo aprueba, con respaldo y la forma de regresar.

## Entre semana, antes de cada fin de semana

- **La lista del fin de semana,** en orden de importancia, con el tiempo de cada cosa y quién ayuda.
- **Lo que se lleva listo:** el instalador probado en una PC limpia, los scripts (el de diagnóstico de red, probado en
  una PC con Windows, y el que junta la configuración de cada PC), cables de red, cinta de color y una memoria USB con
  todo.
- **Las herramientas de prueba,** probadas antes en la PC de desarrollo. Las de la impresora de tickets y el lector ya
  están (2026-10-16): `probar-impresora-tickets` y `probar-lector` (desde el 2026-10-25 también el lector por puerto
  COM: `probar-lector --puerto COM3`, [abajo](#el-lector-de-la-caja-2-por-puerto-com-piloto-alfa)); el simulador de
  cajas para el día pico, desde el 2026-10-17 (`simular-dia-pico`, [abajo](#el-día-pico-en-la-caja-principal-real)).
  La que lee por SNMP las tres impresoras de inyección está desde el 2026-11-03: `diagnosticar-impresoras`
  ([abajo](#varias-impresoras-y-control-print-en-la-caja-principal)).
- **Sin compras** (2026-10-09): todo se hace con lo que ya hay en la tienda.

## Fin de semana del 17 y 18 de octubre

Para la siguiente prueba con una persona real y el piloto en la caja 2
([plan](plan.md#la-versión-unicaja-y-el-piloto-en-la-caja-2)). En la tienda solo se mira y se prueba sin tocar los
datos de eleventa.

1. **La prueba con una persona real, con la pantalla nueva:** el instalador de prueba armado entre semana con lo último
   de `main` (su propio puerto y su base de prueba, aparte de eleventa) y la guía al día, en una PC con Windows.
2. **El paso 7 del piloto:** la pantalla nueva en la ventana de Windows a 1366×768, y en la caja 2, con el repositorio
   al día (como `observar-en-vivo`):
   - `scripts\probar-impresora-tickets.cmd`: dos tickets de prueba a la impresora de tickets, primero a la vez y después
     casi juntos, con la caja 2 sola (en la caja principal no se instala el repositorio). Pide la IP de la impresora. Se anota lo que dijo de cada ticket y si salieron completos, hasta «Fin del ticket». Solo
     gasta papel: no toca eleventa.
   - `scripts\probar-lector.cmd`: escanear varios códigos, uno de 11 cifras (comparado con el de ese producto en
     eleventa). Dice qué llegó y si en el cobro la caja lo reconoce como el lector por su ritmo; si no, cuánto subir
     `RAFAGA_MS` en `caja.js`. Sin QR: el ticket no lo lleva por ahora (2026-10-16).
3. **Solo mirar, por eleventa**
   ([por qué](migracion-eleventa.md#lo-que-falta-para-el-piloto-diseño-2026-10-12-por-aprobar)):
   - la versión de eleventa en las dos cajas (Configuración ➜ Mantenimiento ➜ Licencia);
   - su respaldo automático: si está activo, si respalda al salir, en qué carpeta, y la hora, el tamaño y el tipo de los
     últimos respaldos;
   - si existe `gbak.exe` en la carpeta de Firebird (`FirebirdSQL20\bin`) y si Firebird corre como servicio de Windows;
   - en la caja 2, la ruta completa de un `gbak.exe` de Firebird 2.0 (con `fbclient.dll` o `gds32.dll` junto a él) y el
     espacio libre del disco: la caja nueva lo usa para respaldar eleventa antes de escribirle cada día (va en
     `Eleventa:Gbak`; los respaldos, unos 5 días, en `ProgramData\PapeleriaPos\respaldos-eleventa`). Solo mirar: no correr
     gbak en la tienda;
   - en la caja principal, con `netstat -ano`, qué programa escucha en los puertos 3050 y 3309;
   - la hora de cada caja contra la del celular (en el piloto, la caja nueva compara la hora de lo que manda con la del
     corte de eleventa para saber si ya se contó allá);
   - cómo se hace el corte de la caja 2 en eleventa al final del día: quién lo hace, a qué hora, si después se cierra
     eleventa o se deja abierto, y si en la mañana se abre eleventa en la caja 2 antes de vender (la caja nueva adopta el
     turno que abre eleventa y toma su corte);
   - si OneDrive sincroniza Documentos en la caja 2 (las notas de `observar-en-vivo` son datos reales);
   - con `observar-en-vivo` en la caja 2: entradas y salidas de dinero, un cierre con diferencia y, si se dan de
     verdad, algo después de medianoche y una devolución o cancelación de un ticket de otra caja o de otro turno (por
     ejemplo, en la caja 2 algo que se vendió en la principal, o un ticket de ayer). Esto último es lo que más falta: el
     script dice en qué turno y con qué caja la anota eleventa. Mientras no se vea, la caja 2 no hace esas devoluciones
     (dice que se hagan en eleventa, que llegan solas con la lectura); cuando se vea, el puente puede aprender a
     escribirlas y la caja 2 a recibirlas también;
   - lo que la [paridad con eleventa](paridad-eleventa.md#qué-mirar-en-la-tienda) marca «por confirmar»: si los cajeros
     usan Ins para la cantidad y si el ticket sale siempre, cómo se hace y se imprime el corte, si se consultan ventas o
     cortes de otros días y qué se mira del inventario.
4. **Lo que siga pendiente de conocer la tienda** ([abajo](#primer-fin-de-semana-conocer-la-tienda)), si da tiempo y
   el dueño lo aprueba.

## El día pico en la caja principal real

Cualquier fin de semana, en un rato sin venta (antes de abrir o al cerrar): unos 15 minutos con la caja principal libre. Mide
el servicio del POS en el procesador y el disco de la caja principal de verdad, con un día pico de dos cajas
([plan](plan.md#para-el-piloto-con-dos-cajas)). **Eleventa no se toca:** no lo abre ni lo lee; usa una base ficticia que arma
él mismo, nunca la de eleventa. **En la caja principal no se instala nada,** ni .NET ni el repositorio: todo corre desde la
memoria USB.

- **Qué hace** el simulador de cajas de las herramientas: arranca el servicio del paquete solo para él (en esta PC, en un puerto
  propio, sin red hacia afuera) con la papelería ficticia en una carpeta temporal, y dos cajas simuladas venden 120 tickets cada
  una en 10 minutos, como la caja de verdad: con su copia, cobros, búsquedas, devoluciones, cancelaciones, entradas y salidas, un precio que cambia, un producto
  que llega, y la red de la segunda caída 30 segundos a la mitad del día. Al final hace el corte de cada turno, cuadra todo,
  detiene el servicio y borra su carpeta.
- **Antes:** en la memoria USB, `PapeleriaPos.Herramientas.exe` y el paquete descomprimido en una carpeta `paquete`, los dos del
  mismo commit ([de dónde salen](#instalar-la-caja-2-para-el-piloto)). En la caja principal, cerrado lo pesado. Eleventa puede
  quedarse abierto, sin vender: el simulador le quita procesador.
- **Se corre** en PowerShell (sin administrador), con `E:` la letra de la memoria:

  ```
  E:\PapeleriaPos.Herramientas.exe simular-cajas --iniciar-servicio E:\paquete\servicio\PapeleriaPos.Servicio.exe --cajas 2 --tickets 120 --minutos 10 --caida 30s@50% --donde "$env:COMPUTERNAME (caja principal)" --salida E:\dia-pico.md
  ```

  Tarda unos 13 minutos y dice cómo va; al final, «Cuadra» o qué no cuadró. Termina borrando su carpeta temporal. Lo único que queda en esa PC
  es `%TEMP%\.net`, lo que el `.exe` desempaca para correr: no toca nada y se puede borrar. Si Windows pregunta antes de abrirlo (no está
  firmado): «Más información» › «Ejecutar de todas formas». (`scripts\simular-dia-pico.cmd` hace lo mismo, pero compila: es para la PC de desarrollo.)
- **Se anota:** el informe `E:\dia-pico.md` (los tiempos contra las metas, la memoria del servicio, el cuadre, lo que pasó y la
  PC). Se trae a la PC de desarrollo: no tiene datos de la tienda.
- **Sale bien si** cuadra (ninguna venta perdida ni duplicada, los cortes al centavo, las existencias con su kardex) y los
  tiempos de 19 de cada 20 quedan en sus metas; si no, el informe dice qué y cuánto, y se revisa entre semana.
- **Con la red de verdad:** no se hace por ahora. Pide un servicio del POS instalado en la caja principal y abierto a la red, y
  ahí no se instala nada; se ve al dejar eleventa, cuando el servicio ya viva ahí.

## Con el POS en la caja 2: las fotos de lo que se señala

Las fotos de los productos ([entrega 13, parte 2](plan.md#primero-la-versión-unicaja-entrega-0)) se toman en la tienda, con
los productos enfrente, contra el catálogo de verdad: el fin de semana del piloto en la caja 2 (el paso 7), cuando ya lee el
catálogo de eleventa. Las fotos son solo del POS: no tocan los datos de eleventa.

- **Entre semana:** acomodar en Ctrl+M el mostrador y la temporada que corra (Todos Santos, hasta el 5 de noviembre;
  Navidad, desde el 20 de noviembre): así se sabe qué productos fotografiar. Quién las toma (con «Productos, precios y
  etiquetas»: el dueño o el encargado) y con qué celular.
- **En la tienda:**
  1. El celular, con la app dada de alta: entrar con el usuario y el PIN y tocar «Fotos» (la página del navegador ya no
     se abre desde la red de la tienda).
  2. Por cada producto: escanear su código (o escribir su nombre), «Tomar la foto», revisar que se vea el producto y
     «Guardar». Con buena luz, de frente, sobre algo liso y llenando la foto.
  3. En la caja 2: Ctrl+M (cada pieza con su foto), buscar uno por su nombre (la foto chica a la izquierda) y F9 (grande).
- **Qué anotar:** si la cámara se abre directo desde la app y en qué celulares; cuánto tarda cada foto, desde «Tomar la
  foto» hasta «Guardada»; cuánto tarda en salir en la caja 2 y si se reconoce bien el producto en su pantalla; cuántas se
  tomaron y en cuánto tiempo.

## Con el POS en la caja 2: la hoja de la temporada y las tarjetas de precio

La hoja de la temporada y las tarjetas de precio ([entrega 13, parte 3](plan.md#primero-la-versión-unicaja-entrega-0)) se
imprimen en las impresoras de inyección y en la láser, que solo están en la tienda. El mismo fin de semana de las fotos, ya
con la temporada acomodada y sus fotos tomadas:

- **En la tienda,** en la caja 2, Productos (F3) › «Temporadas» (arriba, en la barra de Productos), la temporada que corra:
  1. «2 · Hoja» › «Vista previa» y luego «Imprimir la hoja», en la WF-6590 y en la L5590, al **100 % (tamaño real)**, sin
     márgenes que la achiquen.
  2. «3 · Tarjetas» › «Imprimir…» una hoja de tarjetas; recortar dos por su línea.
  3. En la venta, escanear con el lector de la caja 2 el código de una tarjeta recortada y uno de la hoja: cada uno entra al
     ticket como el producto.
- **Qué anotar:** si la hoja sale completa y en su tamaño (medir una tarjeta: 6.5 × 4.2 cm), si las fotos se reconocen
  impresas (en blanco y negro y a color), si el lector lee los códigos a la primera (también a través de un portatarjetas o
  una mica), y cuánto tarda en salir cada hoja.

## El piloto alfa en la caja 2

El dueño aprobó el piloto alfa el 2026-10-25, «para recopilar datos en un entorno real»: la caja 2 vende con el POS nuevo,
lee el catálogo de eleventa y le manda cada venta como una caja más, y todo lo que pasa queda anotado (lo que tarda cada
venta, cada envío a eleventa, cada lectura) sin cambiar lo que ve el cajero. En la caja principal **no se instala nada**
(solo se aprueba crear ahí, para el ensayo, una copia de la base, que se queda junto a la real; una segunda, para probar el respaldo, solo si el dueño está de acuerdo). El orden:

1. **[Instalar la caja 2](#instalar-la-caja-2-para-el-piloto)**, un sábado o domingo: primero la copia de la base de eleventa
   para el ensayo, después la base de la caja 2 hecha de esa copia (con los usuarios de eleventa), **[la clave de
   Firebird](#la-clave-de-firebird)**, los ajustes del **[lector por puerto COM](#el-lector-de-la-caja-2-por-puerto-com-piloto-alfa)**
   y **[Control Print](#control-print-en-la-caja-2-sus-tarjetas-y-la-cola-de-la-caja-2)**: la caja 2 solo lee eleventa (y a
   Control Print nunca le escribe).
2. **[El ensayo contra esa copia](#el-ensayo-contra-una-copia)**, el mismo día: la caja 2 escribe en la COPIA de la base de
   eleventa, servida por el Firebird de la caja principal; la base real no se toca.
3. **[Escribir en la base real](#empezar-a-escribir-en-la-base-real),** cuando el dueño lo decida, aparte del ensayo: con su
   respaldo y su regreso.
4. **Cada fin de semana, [juntar los datos](#juntar-los-datos-del-piloto)** y traerlos a la PC de desarrollo.
5. **[Regresar o terminar el piloto](#regresar-o-terminar-el-piloto)** cuando haga falta, y **[restaurar un respaldo de
   eleventa](#restaurar-un-respaldo-de-eleventa-fbk)** solo si eleventa se daña, con el dueño.
6. **[La CURP en la caja 2](#la-curp-en-la-caja-2)** («Servicios», 2026-10-31), cuando el dueño quiera: con su propia CURP o la de
   un cliente que esté de acuerdo.

Si algo falla en la venta, se sigue en el eleventa que está abierto en la misma caja 2, en el mismo turno: no se cambia ninguna
configuración. **Con el lector por puerto COM solo uno de los dos lo tiene:** se cierra la caja nueva (si se trabó, en el
Administrador de tareas, la caja, «PapeleriaPos.Caja» › Finalizar tarea) y, si el lector sigue sin leer en eleventa, se cierra y se abre
eleventa (lo que se anotó en el [4.2 del lector](#el-lector-de-la-caja-2-por-puerto-com-piloto-alfa)). Mientras, el código se teclea.

### Instalar la caja 2 para el piloto

**Con el instalador** ([Instalar Papelería POS](instalacion.md)), lo de los pasos 1 (WebView2), 3 (el servicio y la caja), 6
(`servicio.json`; el instalador nunca prende `Escribir`), 7 (la clave), 9 (la impresora de tickets), 10 (el puerto y la velocidad del
lector) y 11 (Control Print) se contesta en sus páginas. Lo de abajo, a mano, se queda como el respaldo. El orden:

1. **Antes del instalador, el `gbak`** (abajo, «El `gbak.exe` de Firebird 2.0 en la caja 2»): el asistente lo pregunta, y sin él la casilla se
   queda vacía sin que nada lo detenga, pero tampoco se respalda eleventa ni se le escribe.
2. **Del paso 2, solo las herramientas:** en PowerShell como administrador, `mkdir C:\PapeleriaPos-paquete` y copiar ahí
   `PapeleriaPos.Herramientas.exe`. El paso 5 empieza en esa carpeta.
3. **El instalador.** El número del cajero se deja vacío: se sabe hasta el paso 5. Al final, «Abrir la caja para terminar» viene sin
   marcar: se deja así. Es normal que «Cómo quedó» diga que eleventa todavía no se lee porque no hay tienda.
4. **Los pasos 4 y 5 de aquí** (la copia y la base de eleventa), en una ventana de PowerShell como administrador.
5. **`Cajero`:** en `servicio.json` (paso 6), agregar el renglón `"Cajero": <el número que dijo el paso 5>,` debajo del de `"Caja"` (con el
   cajero vacío el asistente no lo pone), y `Restart-Service PapeleriaPos`. Si se queda sin él, el 3.2 del ensayo dice `"activo": false`.
6. **Al final, el paso 8** (abrir la caja), y lo demás de «Sale bien si».
7. **Control Print:** el asistente solo elige la cola y prende su «Conservar documentos impresos». Lo demás es a mano: el puerto de la cola, como
   dice el paso 3 de [su sección](#control-print-en-la-caja-2-sus-tarjetas-y-la-cola-de-la-caja-2), anotando el de antes. **Si el ensayo no se hace
   hoy,** al terminar se regresa la cola como dice el paso 11, porque la caja se queda cerrada y cada documento de cliente se quedaría guardado.

Con el servicio y la caja de verdad (no el instalador de la prueba con una persona real), un sábado o domingo, en un rato sin
venta y con el dueño. La base de la caja 2 se arma ahí mismo, desde la caja 2, con la copia de la base de eleventa que también
sirve para el [ensayo](#el-ensayo-contra-una-copia): por eso se hacen el mismo día.

- **Antes, entre semana:** el paquete y las herramientas, **los dos del mismo commit**, uno que ya traiga lo de este piloto
  (el PR #145, ya en `main`) y, si ya se juntó, Control Print en la caja 2 (el PR #146): de `main`. En GitHub, Actions, en cada
  flujo «Run workflow» con esa misma rama:
  - **«Instalador de prueba»:** el paquete `PapeleriaPos-Actualizacion-1.0.<número>`. Trae `actualizar.ps1`, `servicio\` y
    `caja\`; en `servicio\` vienen también `instalar-servicio.ps1`, `poner-clave-eleventa.ps1`, `juntar-datos-piloto.ps1`,
    `restaurar.ps1` y, con Control Print, `poner-codigo-controlprint.ps1`.
  - **«Herramientas para la tienda»:** `PapeleriaPos.Herramientas.exe`, en un solo archivo (no necesita nada instalado). Con
    ellas se arma la base de la caja 2 y se observa la copia en el ensayo.
  - Los dos van en la memoria USB.
- **El `gbak.exe` de Firebird 2.0 en la caja 2,** ya en la tienda, antes de la copia (paso 4) y, con el instalador,
  antes de abrirlo: con él se hace la copia, y el servicio respalda eleventa con él antes de lo primero que le escribe cada día
  (sin ese respaldo no escribe). Si en la caja 2 no hay un Firebird 2.0 con su `gbak.exe`, se copia (solo se copia, no se instala
  nada) de la caja principal a la memoria USB, en una carpeta `firebird20`: la carpeta `bin` de su Firebird 2.0
  (`…\FirebirdSQL20\bin` o `…\Firebird_2_0\bin`: `gbak.exe` con su `fbclient.dll` o `gds32.dll` y lo demás que traiga) y el
  `firebird.msg` de la carpeta de arriba de `bin` (decidido el 2026-10-17:
  [la tabla](plan.md#decidido-mientras-el-dueño-no-estaba-2026-10-17)). De la memoria a la caja 2, en PowerShell como administrador
  (en esa carpeta solo escriben los administradores; `E:` es la letra de la memoria):

  ```
  mkdir C:\ProgramData\PapeleriaPos\firebird20 -Force
  Copy-Item -Recurse E:\firebird20\* C:\ProgramData\PapeleriaPos\firebird20
  ```

  Nunca el `gbak` de Firebird 2.5: su restauración deja la base en un formato que el Firebird 2.0 de eleventa ya no abre.
- **En la caja 2:**
  1. **WebView2:** la caja lo necesita (viene con Windows 10 actualizado). En PowerShell:
     `Get-ItemProperty 'HKLM:\SOFTWARE\WOW6432Node\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}' | Select-Object pv`
     dice su versión; si dice que no existe, se instala «Microsoft Edge WebView2 Runtime» (gratis, de la página de
     Microsoft) antes de abrir la caja.
  2. **Descomprimir el paquete** en la carpeta `C:\PapeleriaPos-paquete` (así, corta y siempre la misma: los pasos de abajo la
     usan) y copiar ahí también `PapeleriaPos.Herramientas.exe`. Quedan `C:\PapeleriaPos-paquete\servicio`,
     `C:\PapeleriaPos-paquete\caja` y `C:\PapeleriaPos-paquete\PapeleriaPos.Herramientas.exe`.
  3. Inicio › escribir «PowerShell» › «Ejecutar como administrador», y ahí:

     ```
     cd C:\PapeleriaPos-paquete\servicio
     powershell -ExecutionPolicy Bypass -File .\instalar-servicio.ps1
     cd C:\PapeleriaPos-paquete\caja
     powershell -ExecutionPolicy Bypass -File .\instalar-caja.ps1
     ```

     El servicio queda en `C:\Program Files\PapeleriaPos\Servicio`, arranca con Windows y se reinicia solo si falla; la caja,
     con su acceso «Caja Papelería POS» en el escritorio. Si en la caja 2 está la prueba con una persona real, se puede quedar
     (tiene su propio puerto y su carpeta), pero no se abren las dos cajas a la vez.
  4. **La copia de la base de eleventa,** la del ensayo, con el eleventa de la caja 2 abierto con su turno del día, como
     cualquier día (así la copia lleva ese turno abierto, que la caja nueva adopta en el ensayo: en el piloto el puente no abre
     turnos en eleventa). En la misma ventana, con el `gbak` de Firebird 2.0, en tres bloques: cada uno se pega cuando el
     anterior terminó. El primero termina pidiendo la clave de Firebird, sin que se vea (va en las variables de esa ventana, que
     gbak lee, y se borra al cerrarla): se escribe y Enter.

     ```
     $gbak = "C:\ProgramData\PapeleriaPos\firebird20\bin\gbak.exe"
     $principal = "<la IP de la caja principal>"
     $env:ISC_USER = "SYSDBA"
     $c = Read-Host "Clave de Firebird" -AsSecureString
     ```

     ```
     $env:ISC_PASSWORD = [Runtime.InteropServices.Marshal]::PtrToStringBSTR([Runtime.InteropServices.Marshal]::SecureStringToBSTR($c))
     mkdir C:\ProgramData\PapeleriaPos\ensayo
     & $gbak -b -g -v "${principal}:C:\Program Files (x86)\AbarrotesMultiCaja\db\PDVDATA.FDB" C:\ProgramData\PapeleriaPos\ensayo\pdvdata-ensayo.fbk
     $LASTEXITCODE
     ```

     ```
     & $gbak -c -v C:\ProgramData\PapeleriaPos\ensayo\pdvdata-ensayo.fbk "${principal}:C:\Program Files (x86)\AbarrotesMultiCaja\db\PDVDATA-ENSAYO.FDB"
     $LASTEXITCODE
     ```

     - El segundo bloque respalda la base real por la red, solo leyendo (`-b`), sin limpiarla mientras eleventa trabaja
       (`-g`): unos 90 MB a la caja 2, uno o dos minutos. Es lo mismo que hará el servicio cada día.
     - El tercero la restaura como un archivo **nuevo** en la caja principal, junto a la real (`-c`: si ya existe, no hace
       nada). La escribe el Firebird de la caja principal con lo que le llega por la red: unos minutos. Se pega solo si el
       segundo terminó en `0`.
     - Con `-v` cada uno va diciendo lo que hace (tabla por tabla): **no cerrar la ventana** aunque tarde. Terminó bien si el
       `$LASTEXITCODE` de abajo dice `0`.
     - **Si el tercero se corta** (se cerró la ventana, se fue la red, dio un error): el archivo a medias se queda, y otro
       `-c` con el mismo nombre se niega. **No se borra nada en la caja principal:** se repite el tercero con otro nombre,
       `PDVDATA-ENSAYO-2.FDB` (y `-3` si hiciera falta), y desde ahí se usa ese nombre donde abajo dice `PDVDATA-ENSAYO.FDB`
       (en `--ruta` y en `Base`). El de a medias se queda ahí, sin estorbar a eleventa.
     - Las rutas son las de una instalación normal de eleventa (las mismas de `servicio.json`). Revisar dos veces que la
       ruta del tercero termine en `PDVDATA-ENSAYO.FDB`. En la caja principal no se instala nada: solo queda la copia, junto a la base.
  5. **La base de la caja 2 (`pos.db`), de esa copia, con el dueño:** en la misma ventana, con las herramientas:

     ```
     cd C:\PapeleriaPos-paquete
     mkdir base
     .\PapeleriaPos.Herramientas.exe importar-eleventa --servidor $principal --ruta "C:\Program Files (x86)\AbarrotesMultiCaja\db\PDVDATA-ENSAYO.FDB" --usuario SYSDBA --salida "base\pos-$(Get-Date -Format yyyy-MM-dd)-importada.db" --duenio <su usuario o su número en eleventa>
     ```

     - Pide la clave de Firebird y luego el PIN del dueño, de 4 cifras, dos veces; nada de eso se ve al escribirlo, ni queda
       en el historial de la ventana. Lee la copia por la red, solo leyendo; una ruta que termina en `PDVDATA.FDB` (la base
       en uso) no la acepta.
     - Trae a los usuarios de eleventa, solo su número y su nombre (nunca su clave); el PIN de cada quien vive en el POS
       ([cómo funciona](migracion-eleventa.md#los-usuarios-de-eleventa-y-a-nombre-de-quién-va-cada-cosa-el-piloto-alfa)). El
       dueño queda con todos los permisos; los demás usuarios activos de eleventa llegan sin PIN.
     - Al final dice el usuario del dueño, el que se escribe para dar de alta la caja, y **su número en eleventa: anotarlo**,
       va en `Cajero` (paso 6). Sin `--duenio` no importa; si se escribió mal, dice cuáles hay (su número, su usuario y su
       nombre). Si dice que la base ya existe (de un intento de antes), se corre otra vez con `--reemplazar` al final.
     - Después, esa base en lugar de la vacía que hizo el servicio, con el mismo script que restaura un respaldo:

       ```
       powershell -ExecutionPolicy Bypass -File "C:\Program Files\PapeleriaPos\Servicio\restaurar.ps1" -Carpeta C:\PapeleriaPos-paquete\base -Respaldo 1 -Si
       ```

       Detiene el servicio y espera a que su proceso suelte la base; aparta la vacía (con su `-wal` y su `-shm`) en
       `C:\ProgramData\PapeleriaPos\antes-de-restaurar-<fecha>`, sin borrarla; copia la nueva y revisa que la copia quedó
       completa; arranca el servicio y espera a que conteste. Si algo falla, lo dice y termina con otro código (`$LASTEXITCODE`):
       entonces no se sigue, y se le avisa a quien hizo esto con lo que dijo (también queda en `restaurar.log`, en esa carpeta).
       Con `1` la base se quedó como estaba. Con `2` la base nueva ya se puso o se quedó a medias, la vacía está en esa carpeta y el
       servicio no arranca (por ejemplo, herramientas de un commit más nuevo que el paquete): se corre otra vez, con una base armada
       con las herramientas del mismo commit. Si sale bien (dice «Se restauro el respaldo…»), ya se puede borrar la de la carpeta
       del paquete (son datos de la tienda):
       `Remove-Item -Recurse C:\PapeleriaPos-paquete\base`. Ya con `servicio.json` y la clave (pasos 6 y 7), la lectura de
       cada 5 minutos la pone al día sola. (También se puede armar con una copia en archivo, en una PC con el repositorio y
       el Firebird embebido: [cómo](migracion-eleventa.md#leer-la-base). En la tienda, así: desde la caja 2.)
     - **Cerrar esta ventana:** tiene la clave de Firebird en sus variables, y cualquiera que se siente ahí la puede leer. Lo que
       sigue se hace en otra.
  6. **`servicio.json`:** abrir `C:\ProgramData\PapeleriaPos\servicio.json` con el Bloc de notas como administrador y dejarlo
     así (las barras de las rutas van dobles):

     ```jsonc
     {
       "Eleventa": {
         "Activo": true,
         "Escribir": false,
         "Servidor": "<la IP de la caja principal>",
         "Puerto": 3050,
         "Base": "C:\\Program Files (x86)\\AbarrotesMultiCaja\\db\\PDVDATA.FDB",
         "Caja": 3,
         "Cajero": <el número en eleventa del dueño, del paso 5>,
         "Gbak": "C:\\ProgramData\\PapeleriaPos\\firebird20\\bin\\gbak.exe",
         "CarpetaRespaldos": "C:\\ProgramData\\PapeleriaPos\\respaldos-eleventa"
       }
     }
     ```

     - `Activo` es leer eleventa y `Escribir`, mandarle cada venta. **`Escribir` se queda en `false`** hasta el 3.2 del ensayo
       (contra la copia) o hasta que el dueño decida escribir en la real: revisar la clave no lo cambia. Con `Activo` sin
       `Escribir` solo lee y no se manda nada, y **en ese modo no se vende en la caja nueva** (lo vendido no llegaría a eleventa, y la
       franja de la caja lo dice). Los dos en `false`, el puente apagado.
     - `Servidor`: la IP de la caja principal, la que tiene el eleventa de la caja 2 en
       `C:\Program Files (x86)\AbarrotesMultiCaja\pdventa.ini` (`IPServidor=`, en `[EnRed]`).
     - `Base`: la ruta de `PDVDATA.FDB` en la caja principal (la de arriba es la de una instalación normal de eleventa:
       confirmarla en esa PC). En el ensayo va aquí la de la copia.
     - `Caja`: el `CAJAS.ID` en eleventa de la caja de esta PC: la 3 en la base del 2026-10-24.
     - `Cajero`: el usuario de eleventa (`USUARIOS.ID`) a cuyo nombre va lo que haga en la caja nueva alguien que no venga
       de eleventa (alguien que se dé de alta aquí); con los usuarios importados, cada operación va a nombre de quien la hizo.
       Se pone el número en eleventa del dueño, el que dijo la importación en el paso 5.
     - `Gbak` y `CarpetaRespaldos`: el `gbak.exe` de arriba y dónde van los respaldos de eleventa (5 días de unos 90 MB). Revisar
       que haya 10 GB libres: entre esto, los 30 días de copias de la base y los respaldos de cada actualización el POS ocupa unos
       4 GB (con menos de 2 GB libres, la franja de la caja avisa). Nunca en OneDrive.
     - Guardar y, en PowerShell como administrador, `Restart-Service PapeleriaPos`. Si quedó mal escrito, el servicio no
       arranca y el Visor de eventos dice en qué renglón.
  7. **La clave de Firebird:** [abajo](#la-clave-de-firebird). Con ella, la lectura de eleventa sale bien.
  8. **La caja y los PIN:** abrir «Caja Papelería POS» con la cuenta de Windows de todos los días. La primera vez busca sola el
     servicio de la misma caja 2 (si no contesta, su dirección: `http://localhost:5080`) y pide el usuario del dueño que dijo la
     importación, con su PIN. Después pregunta «¿Qué caja es esta PC?»: **«Caja nueva», nombre `Caja 2` y serie `B`** (propone
     «Caja 1»; en la PC del servicio es la principal y no pide letra, 2026-11-22) y «Dar de alta». Después, el dueño entra con su ficha, abre Configuración › Usuarios y permisos y a cada uno le
     pone su PIN («Ponerle PIN»). Mientras, su ficha dice «sin PIN» y al tocarla dice que se lo pida al dueño.
  9. **La impresora de tickets** (la POS-8360 que comparten las dos cajas), por su IP: cerrar la caja, abrir
     `C:\ProgramData\PapeleriaPos\Caja\caja.json` con el Bloc de notas, poner `"Impresora": "tcp://<IP de la impresora>:9100"`,
     guardar y volver a abrir la caja. Si en vez de la IP se pone el nombre de la cola de Windows, el chip de arriba lo dice.
  10. **El lector por puerto COM:** sus ajustes, de eleventa a `caja.json`, como dicen los pasos 1 y 2 de
      [el lector de la caja 2](#el-lector-de-la-caja-2-por-puerto-com-piloto-alfa) (eleventa no se cambia). Se prueba en el
      ensayo.
  11. **Control Print,** si el paquete lo trae (el PR #146): su sección en `servicio.json`, su código, la cola de la WF-6590 de
      la caja 2 y `caja.json`, como dicen los pasos 1 a 4 de
      [Control Print en la caja 2](#control-print-en-la-caja-2-sus-tarjetas-y-la-cola-de-la-caja-2) (en la caja principal no se
      toca nada). Se prueba en el ensayo. **Si el ensayo no se hace hoy,** al terminar se regresa la cola, porque la caja se queda cerrada: el puerto anotado
      y, en PowerShell como administrador, `Set-Printer -Name "<la cola>" -KeepPrintedJobs $false` y
      `Get-PrintJob -PrinterName "<la cola>" | Remove-PrintJob` (como en el [7.8 del ensayo](#el-ensayo-contra-una-copia)). Al empezar
      el ensayo se pone otra vez.
- **Sale bien si:** entrar con la ficha y el PIN (al pedir el turno, «Productos e inventario, sin abrir turno»: todavía no se vende);
  Configuración › Acerca de dice la versión del paquete; en Edge,
  `http://localhost:5080/api/eleventa` dice `"bien": true` y en `origen` la IP y la base de la caja principal;
  `http://localhost:5080/api/eleventa/envios` dice `"activo": false` y `"problema": null` (todavía no se le manda nada; si `problema` dice algo,
  `Escribir` quedó prendido y lo que se cobre entra a la bandeja); y
  `C:\ProgramData\PapeleriaPos\registros\servicio-AAAA-MM-DD.log` (el de hoy) tiene renglones «Lectura de eleventa · …». Con
  Control Print, `http://localhost:5080/api/controlprint` dice `"contesta": true`.
- **Lo que anota solo, desde ese día** (eso es lo que se junta):
  - **el servicio**, en `C:\ProgramData\PapeleriaPos\registros\servicio-AAAA-MM-DD.log` (uno por día, 30 días): cada envío a
    eleventa («Envío a eleventa · Venta B-000123 · intento 1 al cobrar · 412 ms · enviada con el folio 4521»; si no entró, con
    su error, aunque después entre), lo que esperó el cajero al cobrar y con qué folio salió el ticket (con tarjetas de
    Control Print, en el mismo renglón lo que tardó antes su revisión), cada lectura con lo que tardó y lo que cambió, el
    respaldo de eleventa del día (cuándo, cuánto tardó y cuánto mide), los turnos que toma de eleventa y su corte, lo que sube
    de una caja que vendió sin conexión, y los avisos y errores. Nunca la clave, el código de Control Print ni un PIN;
  - **la caja**, en `%LocalAppData%\PapeleriaPos\registros\caja-AAAA-MM-DD.log` de la cuenta con que se usa: cada venta (del
    primer artículo al cobro, cuántos renglones, cuánto tardó el cobro y cuánto de eso esperó a eleventa, con qué folio
    salió) y, cada hora y al terminar el turno, cuánto tardaron los escaneos (la mitad, el 95 %, el 99 % y el más lento);
  - **la red**, en las bitácoras de siempre ([abajo](#después-de-una-caída-la-bitácora-de-red)).

### La clave de Firebird

La clave de Firebird de eleventa (la de `SYSDBA`) va solo en una variable de entorno del servicio, `Eleventa__Clave`, nunca
en un archivo ni en `servicio.json`. La pone un script, sin que se vea:

1. Inicio › «PowerShell» › «Ejecutar como administrador», y ahí:

   ```
   powershell -ExecutionPolicy Bypass -File "C:\Program Files\PapeleriaPos\Servicio\poner-clave-eleventa.ps1"
   ```

2. Pide la clave dos veces (no se ve al escribirla). La guarda en las variables de entorno del servicio (en el registro de
   Windows, `HKLM\SYSTEM\CurrentControlSet\Services\PapeleriaPos`, valor `Environment`), sin tocar las demás que tenga, y
   reinicia el servicio.
3. Espera a la primera lectura de eleventa y dice cómo salió:
   - «Listo: el servicio leyó eleventa con la clave»: ya está;
   - «… eleventa no aceptó el usuario o la clave»: correrlo otra vez con la clave buena;
   - «… no contesta el eleventa de …»: la caja principal apagada, otra IP en `Servidor` o la red; la clave sí quedó;
   - «… el servicio no lee eleventa»: falta `Activo`, `Servidor` o `Base` en `servicio.json`.
- **Para quitarla:** el mismo script con `-Quitar` (las demás variables se quedan) y reinicia el servicio; la lectura y el
  puente no hacen nada y el chip «Eleventa» de la caja dice que falta. Lo que se venda mientras espera en la bandeja y se manda
  al volver a poner la clave.
- **Al actualizar** (`actualizar.ps1`) la clave se queda: el servicio es el mismo. **Al desinstalar** el servicio
  (`instalar-servicio.ps1 -Quitar`) se va con él: al volver a instalarlo, se corre este script otra vez.
- En el registro, esa variable la pueden leer las cuentas de Windows de la caja 2 (así guarda Windows lo de los servicios):
  hay una [recomendación](plan.md#recomendaciones) para guardarla cifrada, por decidir.

### Los usuarios en el día a día

- **Si la caja nueva falla con un cliente enfrente** (lo que se le enseña a quien atiende): se cierra y se cobra en el eleventa
  abierto. Si el lector no lee en eleventa, se cierra y se abre eleventa; mientras, el código se teclea.
- **En eleventa, en la caja 2, entrar con el usuario de quien vende** (eleventa sigue abierto ahí): el turno de eleventa es de
  quien entra, y eleventa nunca pone una venta a nombre de otro en un turno. Si eleventa está abierto con otro usuario, lo de la
  caja nueva va de todos modos a nombre de quien lo vendió, y lo dicen la caja 2, en el chip «Eleventa» de arriba, y el
  registro del servicio (cada envío dice además el cajero de eleventa con que se escribió). **Mirar:** que en eleventa una
  venta de la caja 2 diga el cajero de quien la cobró (el ticket y el reporte de ventas por cajero).
- **Al instalar la versión con la red cifrada (auditoría 2, 2G), cada quien que administra pone su PIN nuevo de 6 cifras en la
  caja principal,** justo después de instalar y antes de abrir: entra con su ficha y su PIN de antes, y la caja le pide el nuevo
  (dos veces, distinto del de antes) antes de cualquier otra cosa. Administra quien tiene en «Puede» «Usuarios y permisos», «Dar
  de alta y quitar cajas» o «Configuración de la tienda». Hasta ponerlo no entra ni autoriza en las demás cajas (la caja le dice
  que lo ponga en la principal), y en una caja sin actualizar tampoco entra. Los cajeros siguen con su PIN de 4. Si después se le
  da uno de esos permisos a un cajero, se le cierra la sesión y al entrar otra vez pone el suyo de 6 en la principal. Si nadie
  puede entrar ahí (se le olvidó el PIN de antes), `pin-usuario` le pone uno de 6 cifras (abajo).
- **Si a alguien se le olvida el PIN (también al dueño),** en la caja 2, con el programa del servicio que ya está instalado
  ahí y su misma base (no hacen falta las herramientas). En Inicio › «PowerShell» › «Ejecutar como administrador»:

  ```
  & "C:\Program Files\PapeleriaPos\Servicio\PapeleriaPos.Servicio.exe" pin-usuario --usuario <su nombre, su usuario o su número de eleventa>
  ```

  Lo pide dos veces y sin que se vea, y queda en la bitácora (sin el PIN); sirve al momento, aunque el servicio esté
  corriendo. Si dice que la base no está al día, se arranca el servicio (la pone al día) y se corre otra vez.
- **Cambiar la llave del servicio, planeado** (auditoría 2, 2G): en la caja principal, con el mismo programa y como
  administrador. Solo con la transición a la red cifrada ya cerrada (Configuración › Cajas), y una vez cada 7 días como mucho:

  ```
  & "C:\Program Files\PapeleriaPos\Servicio\PapeleriaPos.Servicio.exe" cambiar-llave
  Restart-Service PapeleriaPos
  ```

  La de ahora queda junto a la base como `pos.llave.anterior` y el servicio firma la nueva con ella: cada caja y cada celular
  que ya habla cifrado la aprende solo al conectarse (la caja lo anota en su bitácora de red). Uno que no se conecte antes del
  siguiente cambio se da de alta otra vez. **No sirve si se sospecha que la llave se filtró:** entonces, con el servicio
  detenido, se quita `pos.llave` (al arrancar hace otra, y aparta la anterior) y todos los equipos se dan de alta otra vez.

### El lector de la caja 2 por puerto COM (piloto alfa)

En la caja 2 el lector de códigos está configurado como **puerto COM** (serie), como lo tiene eleventa en esa PC, y no como
teclado. Desde el 2026-10-25 la caja del POS también lo lee así, con la sección «Lector» de su `caja.json`; el lector como
teclado sigue funcionando igual, a la par. eleventa guarda esto en cada PC (no en su base): los ajustes se leen ahí, en la caja
2, al instalarla (su [paso 10](#instalar-la-caja-2-para-el-piloto): los pasos 1 y 2 de aquí), y el lector se prueba en el
[ensayo](#el-ensayo-contra-una-copia), con el eleventa de la caja 2 cerrado unos minutos (los pasos 3 a 5). **No se cambia
nada de eleventa:** solo se mira.

1. **Leer los ajustes del lector en eleventa, en la caja 2:**
   - En eleventa, Configuración ➜ Dispositivos ➜ Lector de códigos (en otras versiones, Configuración ➜ General ➜ Lector de
     códigos; así lo dice su [ayuda](https://eleventa.com/aprender/lector-codigo-de-barras), consultada el 2026-10-25): ahí
     está marcada «Utilizo un lector de código de barras serial», con sus «Parámetros de configuración serial». La ayuda no
     nombra cada campo: anotar el puerto (COM1, COM3…), la velocidad («bits por segundo» o baudios), los bits de datos, la
     paridad, los bits de parada, el control de flujo y, si lo dice, con qué termina cada código (Enter o CR, LF), y la ruta
     del menú que sí tiene esa versión. Una foto de esa pantalla con el celular, y salir con «Cancelar» (o cerrando la
     ventana) para no guardar nada.
   - En Windows, el Administrador de dispositivos › «Puertos (COM y LPT)»: qué es ese puerto («Dispositivo serie USB (COM3)»,
     «Prolific USB-to-Serial…», «Puerto de comunicaciones (COM1)»). Si el lector es USB, al desconectarlo su puerto sale de la
     lista: así se sabe cuál es.
   - La caja del POS también los dice, sin abrir nada: Configuración › Acerca de › Lector, «Puertos COM en esta PC» (también
     sin «Lector» en `caja.json`).
2. **Copiarlos a `caja.json`:** cerrar la caja del POS (eleventa no), abrir con el Bloc de notas
   `C:\ProgramData\PapeleriaPos\Caja\caja.json` y **buscar `"Lector": null`** (queda ahí desde el alta): cambiar ese renglón por
   este, con la coma al final si el de abajo sigue, y con los de eleventa:

   ```
   "Lector": { "Puerto": "COM3", "Baudios": 9600, "Paridad": "None", "BitsDeDatos": 8, "BitsDeParada": 1 },
   ```

   Solo si no hay ningún renglón `"Lector"`, se agrega justo después de la primera llave, `{`. **Nunca dos:** gana el de abajo, y si
   es el `null`, la caja abre sin lector y sin avisar. La paridad se puede escribir como la dice eleventa («Ninguna», «Par», «Impar») o en inglés. Lo que no
   se ponga queda así: 9600 baudios, 8 bits, sin paridad y 1 bit de parada (9600 8N1). Con qué termina cada código (`"Fin"`)
   mejor no ponerlo: la caja toma CR, LF o CRLF, o una pausa de 100 ms si el lector no manda nada; si se pone (`"CR"`, `"LF"`,
   `"CRLF"`, `"Tab"` o `"Silencio"`), lo que llegue sin ese fin se descarta. Guardar y abrir la caja: si no abre, el renglón quedó mal (las comillas o la coma); si algo
   de «Lector» no se entiende (por ejemplo `"Baudios": "rápido"`), la caja abre igual, arriba dice «Lector con error» y
   Configuración › Acerca de › Lector dice qué. En la caja de la prueba con una persona real el archivo es el que está junto al
   programa (`C:\Program Files\PapeleriaPos-Prueba\Caja\caja.json`, como administrador; un instalador nuevo lo reemplaza).
3. **Probarlo con eleventa cerrado:**
   - Abrir la caja del POS: arriba no sale nada del lector. En Configuración › Acerca de › Lector: «Listo desde las …», los
     puertos de la PC y «Escanea un código».
   - Escanear tres o cuatro productos en la venta: cada uno entra al ticket como con el lector de teclado. En Acerca de › Lector
     sale cada uno con sus bytes como llegaron (por ejemplo `7501234567890<CR>`; en hexadecimal al pasar el ratón), lo que tardó,
     con qué terminó (CR, CRLF o una pausa) y a dónde fue. Si dice «se descartó: trae caracteres que no son de un código», o
     que el puerto dio errores de la línea, la velocidad o la paridad no son las del lector: revisarlas contra eleventa.
   - Donde esté el cursor, como con el lector de teclado: «3*» y el escaneo son tres piezas; en «Pagó con» el código entra al
     ticket, nunca como dinero (también uno corto); con Ins «Varios» es el código; F9 enseña su precio; y en un campo que no es
     para códigos (el motivo de F7, un precio) no se escribe nada y arriba dice por qué, un momento. Con la ventana de la caja
     detrás de otra (eleventa al frente), el código no se usa: el registro lo dice.
   - Escanear y, enseguida, F12 y Enter (o «5*» y Enter): el producto entra antes de cobrar (o se lleva los cinco). Si el cobro
     lo alcanza, no cobra todavía y dice «Llegó lo último que escaneaste»: se vuelve a cobrar con todo.
   - Al revés: cobrar (Enter) o F6 y, enseguida, escanear el primer producto del siguiente cliente: se cobra (o queda en espera)
     sin él, y entra al ticket nuevo. Si arriba sale «El lector tardó: revisa que esté todo en el ticket», el registro dice por
     qué; anotarlo.
   - Si el lector es USB, desconectarlo: arriba sale «Lector sin conectar»; al conectarlo, el chip se quita solo en unos
     segundos y vuelve a leer, sin cerrar la caja.
   - Si la caja 2 tiene el repositorio y .NET (como para `observar-en-vivo`), con la caja del POS cerrada:
     `scripts\probar-lector.cmd --puertos` dice los puertos y `scripts\probar-lector.cmd --puerto COM3 --baudios 9600` abre el
     puerto como la caja y enseña cada pedazo que llega, con sus bytes y su tiempo; al terminar (Esc) dice cómo queda «Lector».
4. **¿eleventa se queda con el puerto mientras está abierto?** Es lo que más importa: en el piloto eleventa sigue abierto en la
   caja 2 (para pasarse a él si algo falla), y un puerto COM lo puede tener abierto un solo programa a la vez.
   1. Con la caja del POS abierta y leyendo, abrir eleventa y entrar a su venta: ¿avisa algo del puerto? ¿Su lector funciona?
      (Lo esperado: no, porque lo tiene el POS.)
   2. Cerrar la caja del POS: ¿el lector empieza a funcionar en eleventa solo, o hasta cerrar y volver a abrir eleventa?
   3. Con eleventa abierto primero, abrir la caja del POS: si arriba sale «Lector ocupado: ¿eleventa abierto?», eleventa tiene el
      puerto. Dejar eleventa en su menú principal, fuera de la venta, unos segundos: ¿se quita el chip (eleventa lo suelta fuera
      de la venta)? Luego cerrar eleventa: el chip se quita en unos 3 segundos y el POS lee.
   4. Anotarlo. El registro de la caja (`%LocalAppData%\PapeleriaPos\registros\caja-AAAA-MM-DD.log`) tiene cada «se abrió»,
      «está ocupado» y «se desconectó» del lector, con su hora.
5. **Si eleventa se queda con el puerto,** sin cambiar la configuración de eleventa:
   - Se decide qué programa tiene el lector: para vender con el POS, se abre antes que eleventa en la mañana (o con eleventa
     cerrado) y eleventa queda sin lector (en eleventa se teclea el código). Para pasarse a eleventa, se cierra la caja del POS
     y, si en el 4.2 hizo falta, se cierra y se vuelve a abrir eleventa.
   - Si en el 4.3 eleventa suelta el puerto fuera de su venta, probar `"SoloAlFrente": true` dentro de «Lector»: la caja
     suelta el puerto mientras su ventana no está al frente y lo vuelve a tomar al regresar, si está libre. Así cada programa lo
     tiene cuando se usa (con eleventa al frente, lo que se escanea es de eleventa).
   - Para después, con el visto bueno del dueño: el lector como teclado (con los códigos de configuración de su manual) y
     eleventa con el lector como teclado (eso sí cambia eleventa): los dos programas lo leen igual, y el POS ya reconoce el
     ritmo del lector; o un programa que comparta un puerto COM entre dos (com0com, se instala en la caja 2).
- **Qué anotar:** la ruta del menú de eleventa y sus ajustes (la foto), qué es el puerto en el Administrador de dispositivos,
  lo que dijo Acerca de › Lector de tres códigos (sus bytes y con qué terminaron), lo que pasó en el 4.1 a 4.3 con eleventa, y
  si algún código entró dos veces, a medias o no entró.

### El lector pasado de puerto COM a teclado (2026-11-27)

El dueño cambió un lector que entraba como «Dispositivo serie USB (COM3)» a «Dispositivo de teclado HID». El cambio quedó
guardado en el lector (sigue como teclado al desconectarlo y conectarlo) y eleventa agrega el producto al escanear, sin Enter.
La nota del dueño no dice en qué PC está: el que estaba por COM era el de la caja 2
([arriba](#el-lector-de-la-caja-2-por-puerto-com-piloto-alfa)).

**Lo que cambia en esa PC:**

- **En eleventa:** ya no va marcado «Utilizo un lector de código de barras serial»: entra como teclado.
- **En la caja del POS:** el renglón `"Lector"` de `C:\ProgramData\PapeleriaPos\Caja\caja.json` vuelve a `"Lector": null`
  (como teclado). Si se deja con `"Puerto": "COM3"`, ese puerto ya no existe y arriba dice «Lector sin conectar». Un instalador
  nuevo en esa PC se contesta «Como teclado».
- **Ya no hay que decidir quién tiene el lector:** como teclado, el código le llega a la ventana que está al frente, sea
  eleventa o el POS. Lo de «eleventa se queda con el puerto» (pasos 4 y 5 de arriba) deja de aplicar en esa PC.
- **Falta probarlo en el POS** con ese lector: escanear en la venta y, si algo entra raro, `scripts\probar-lector.cmd` dice
  si la caja lo reconoce como lector por su ritmo.

**El lector:** omnidireccional de escritorio, 1D y 2D, genérico, sin marca. Por USB se llama `USBScn Module`: `VID_0218` y
`PID_0212` por COM (controlador `usbser`), `PID_0210` como teclado. Contesta al protocolo serie de los módulos de la familia
GM65 (9600 baudios, 8N1); no se encontró el manual de este modelo. El modo de salida está en el registro `0x000D`: traía `0xA3`
(los dos bits bajos en `11`, COM por USB) y quedó en `0xA1` (`01`, teclado por USB). El significado de esos bits sale del
protocolo GM65 y el lector lo confirmó al comportarse así.

**Cómo se hizo,** con eleventa y la caja del POS cerrados (el puerto lo abre un solo programa):

1. Leer el registro por COM3: se manda `7E 00 07 01 00 0D 01 AB CD` y contesta `02 00 00 01 A3 B6 B8`.
2. Escribir el valor y guardar **en un solo envío.** Por separado no sirve: al escribir, el lector se reinicia como teclado
   antes de recibir el guardado, y al reconectarlo vuelve a COM3. Juntos no contesta (se reinicia), pero sí guarda.

Para repetirlo en otro lector igual que siga por COM (cambiar `COM3` si es otro puerto), en PowerShell:

```powershell
$p = New-Object System.IO.Ports.SerialPort 'COM3',9600,'None',8,'One'
$p.DtrEnable = $true; $p.RtsEnable = $true
$p.Open()
[byte[]]$cmd = 0x7E,0x00,0x08,0x01,0x00,0x0D,0xA1,0xAB,0xCD,   # escribir 0xA1 en 0x000D
               0x7E,0x00,0x09,0x01,0x00,0x00,0x00,0xDE,0xC8    # guardar
$p.Write($cmd, 0, $cmd.Length)
Start-Sleep -Milliseconds 700
try { $p.Close() } catch {}
```

**Para regresar a COM:** como teclado ya no hay puerto serie, así que no se puede con comandos. Habría que escanear el código
de configuración «USB Virtual COM» de un manual de la familia GM65 (por ejemplo, el
[de Waveshare](https://files.waveshare.com/upload/7/74/Barcode_Scanner_Module_%28B%29_Setup_Manual-EN.pdf)); no se probó que
este lector acepte esos códigos.

### Control Print en la caja 2: sus tarjetas y la cola de la caja 2

> **Ya no aplica: Control Print se desinstaló el 2026-11-30** (el dueño), y el servicio de la tienda nunca se configuró con él. Esta
> sección queda como historia: no se pone la sección de Control Print en `servicio.json` ni se corre `importar-control-print`
> ([transición](impresion.md#transición)).

Desde el 2026-10-25 la caja 2 enseña en F2 la cola «por cobrar» de Control Print de la caja principal y mide lo que se
imprime en ella misma ([cómo funciona](impresion.md#control-print-en-la-caja-2-sus-tarjetas-y-la-cola-de-la-caja-2)). El POS
**solo lee** Control Print (el dueño, 2026-10-29: «Solo los lee»): lo que se cobra en la caja 2 va a eleventa como IMP (las
copias del panel, como COP) y **en Control Print sigue «por cobrar»**. **En la caja principal, antes de cobrar en Control
Print, hay que mirar si la caja 2 ya lo cobró** (su aviso «Cobradas dos veces» o su venta): si se cobra dos veces, la caja 2
lo avisa después. En la caja principal no se instala ni se cambia nada; todo lo de aquí es en la caja 2. En el piloto se pone
al instalar la caja 2 (su [paso 11](#instalar-la-caja-2-para-el-piloto): los pasos 1 a 4 de aquí) y se prueba en el
[ensayo](#el-ensayo-contra-una-copia) (su paso 4: «Qué revisar», de aquí), con sus ventas de prueba.

- **El paquete:** el de la instalación lo trae si es de un commit con Control Print en la caja 2 (el PR #146; de `main`, ya
  juntado). Si la caja 2 ya estaba instalada sin él, antes se [actualiza](#actualizar-la-caja-2-del-piloto).
- **En la caja 2, una vez** (el paso 11 de la instalación):
  1. En `C:\ProgramData\PapeleriaPos\servicio.json` (con el Bloc de notas como administrador), la sección de Control Print
     junto a la de eleventa:

     ```json
     "ControlPrint": { "Servidor": "192.168.1.140" }
     ```

     El puerto es 47815 (no hace falta escribirlo). Si se quiere fijar desde ya su certificado: `"Huella":
     "<las 64 cifras de su SHA-256>"` (la que mostró el primer saludo; la IP de arriba es de
     ejemplo); sin ella, se fija en el primer saludo. Sin la sección no hay tarjetas, como antes.
  2. El código de conexión: en la caja principal, Control Print → Ajustes → Red, «Código de conexión» (lo ve el administrador
     de Control Print). En la caja 2, Inicio › «PowerShell» › «Ejecutar como administrador»:

     ```
     powershell -ExecutionPolicy Bypass -File "C:\Program Files\PapeleriaPos\Servicio\poner-codigo-controlprint.ps1"
     ```

     Lo pide sin que se vea, lo pone en la variable del servicio (`ControlPrint__Codigo`, junto a la clave de eleventa),
     reinicia el servicio y dice cómo salió. **Sale bien si** termina con «Listo: Control Print 1.12.0 en PRINCIPAL contesta
     con el código; hay N por cobrar de hoy y ayer». Si dice que el código no coincide, se corre otra vez con el de Ajustes →
     Red. Nunca escribe el código. Actualizar no lo toca.
  3. La cola de la WF-6590 en la caja 2 (la que se usa al imprimir desde esa PC). En Configuración › Dispositivos ›
     Impresoras y escáneres, la WF-6590 › Administrar › Propiedades de impresora:
     - **Puertos:** el de TCP/IP de la impresora (su IP, la misma que tiene Control Print en Ajustes), no la impresora
       compartida desde la caja principal (`\\PRINCIPAL\…`): con la compartida la tinta no se puede medir. **Antes de cambiarlo,
       anotar cuál estaba marcado:** con otro puerto, lo que imprime la caja 2 ya no pasa por Control Print, y mientras la caja esté
       cerrada nadie lo mide: al regresar del ensayo se pone el de antes.
     - **Opciones avanzadas:** el controlador «EPSON WF-6590 Series», **«Habilitar características de impresión avanzadas»
       activado** (así Windows guarda cada trabajo en EMF; sin eso queda en RAW y solo se estima por páginas) y **«Conservar
       documentos impresos» activado** (también lo pone `instalar-caja.ps1 -ColaImpresion "<nombre de la cola>"`). Con la caja
       abierta la cola no se llena: el agente quita cada trabajo ya medido. **Con la caja cerrada nadie lo quita:** cada documento de
       cliente se queda guardado. Al volver a abrirla, el agente manda lo de hasta un día con la hora en que entró a la cola (sale en
       F2 con su día, no como de hoy) y lo de antes no lo sube: lo quita de la cola y lo anota en el registro de la caja, sin el nombre
       del documento (2026-11-09). Aun así, para no guardar documentos de clientes, se apaga mientras la caja no se usa
       (al terminar la instalación si el ensayo es otro día, al regresar del ensayo y al apagar el puente) y se prende al empezar el
       ensayo y al [empezar a escribir](#empezar-a-escribir-en-la-base-real).
     - Para revisarlo, en PowerShell: `Get-Printer | Format-Table Name,DriverName,PortName,Shared,KeepPrintedJobs` y
       `Get-CimInstance Win32_Printer | Format-Table Name,RawOnly` (la de la WF-6590 tiene que decir `KeepPrintedJobs True` y
       `RawOnly False`).
  4. Cerrar la caja y, en `C:\ProgramData\PapeleriaPos\Caja\caja.json`, poner `"ColaImpresion": "<nombre de la cola>"`
     (exacto como sale en `Get-Printer`). Al abrir la caja, en `registros\caja-AAAA-MM-DD.log` sale «Agente de impresión:
     Vigilando «…» (driver EPSON WF-6590 Series, puerto …, conserva impresos: sí, EMF: sí)»; si falta algo, ahí lo dice.
- **Qué revisar, en el ensayo** (su paso 4), con hojas de prueba y no con los trabajos de los clientes: lo que se cobra en la
  caja 2 va a la copia de eleventa (`observar-eleventa` lo dice) y, al regresar del ensayo, la caja 2 lo olvida. Lo que se hace
  en la caja principal (imprimir, cobrar en Control Print, cerrarlo un momento), en un rato sin clientes ahí y con quien atiende
  enterado. **No saltarse la 8 ni la 9.**
  1. F2 en la caja 2: las tarjetas de Control Print con su número, título, resumen, hora, PC, precio y miniatura, en sus
     lotes; arriba de ellas, la línea que dice que solo se leen.
  2. Imprimir algo en la caja principal: sale en F2 de la caja 2 en unos segundos, sin cerrarlo ni abrirlo.
  3. Cobrar en la caja 2 una tarjeta de Control Print: el ticket dice «Impresión #…»; en eleventa (en el ensayo, la copia), la
     venta de la caja 2 lleva IMP con la cantidad (el monto entre 10) y el número; en Control Print sigue «por cobrar» y en F2
     de la caja 2 ya no sale. Con unas copias del panel (las de Control Print o las registradas en F2), van en su propia línea
     «Copias» y en eleventa como COP.
  4. Imprimir algo desde la caja 2: sale en F2 con «Impresa en …» y su precio, puesto con los costos de Control Print
     (comparar con lo que daría Control Print para el mismo documento).
  5. Poner en un ticket de la caja 2 una tarjeta, cobrarla en la caja principal (Control Print) y luego cobrar en la caja 2:
     dice «#… ya se cobró en Control Print», la quita y se cobra lo demás.
  6. Cancelar en la caja 2 una venta con impresiones: sus tarjetas vuelven a salir en F2.
  7. Cerrar Control Print en la caja principal un momento (sin tocar la red: la caja principal también sirve la base de
     eleventa): en unos 13 s arriba sale «Control Print no contesta» y F2 lo dice, sin sus tarjetas; lo impreso en la caja 2
     sigue. Una tarjeta que ya estaba en el ticket se cobra (se leyó hace un momento) y nada dice que se cobre a mano. Al
     volver, las tarjetas regresan solas.
  8. Cobrado dos veces, con una hoja de prueba: cobrarla en la caja 2 y después, en la caja principal, cobrarla también en
     Control Print. La caja 2 lo avisa: arriba «Cobradas dos veces» y en F2 qué trabajo, en qué venta y quién lo cobró allá.
     Con el «Cobrar» de esa sola tarjeta (Control Print no lo avisa a sus PC) tarda unos 20 s; en un lote («Cobrar N · $X»),
     unos segundos. Anotar cuánto tardó. Devolver la venta de la caja 2 lo quita.
  9. Una impresión con «Revisar hojas» (cancelarla en el panel de la impresora a medias): en F2 de la caja 2 sale apagada y
     no se puede elegir; después de «cobrar lo que salió» en la caja principal, sale con ese precio y se cobra.
- **Al terminar el ensayo** (sus pasos 7.7 y 7.8): lo de prueba que siga «por cobrar» en Control Print se marca «No vendida» en la
  caja principal; si no, vuelve a salir en F2 (al regresar, la caja 2 olvida que lo cobró). Y la cola se regresa como estaba.
- **Qué anotar:** cuánto tarda en salir en la caja 2 una impresión de la caja principal; si las miniaturas se ven; si el
  precio de lo impreso en la caja 2 coincide con Control Print; si la caja 2 se siente lenta con F2 abierto (y cuántas
  tarjetas había); si en la caja principal se entendió que lo cobrado en la caja 2 sigue «por cobrar» allá y que antes de
  cobrar en Control Print se mira la caja 2. **La memoria:** al final de un día de mucho trabajo, en el Administrador de
  tareas de la caja 2, cuánto ocupan «PapeleriaPos.Servicio» y la caja (las miniaturas se guardan por cuántas son, hasta 300
  y 400, no por cuánto pesan: está en las recomendaciones del plan).
- **Para quitarlo:** `poner-codigo-controlprint.ps1 -Quitar`, borrar la sección `ControlPrint` de `servicio.json` y poner
  `"ColaImpresion": null` en `caja.json`; y en la cola, como administrador, `Set-Printer -Name "<la cola>" -KeepPrintedJobs $false`, y
  `Get-PrintJob -PrinterName "<la cola>" | Remove-PrintJob` cuando no haya nada imprimiéndose: sin la caja, nadie quita lo ya impreso y
  Windows lo guarda para siempre. Si Control Print se reinstala (su certificado cambia), el servicio ya no se le
  conecta (dice «otra huella»): borrar `C:\ProgramData\PapeleriaPos\pos.controlprint` (o poner la huella nueva en `Huella`) y
  reiniciar el servicio.

### El ensayo contra una copia

Aprobado por el dueño (2026-10-25) como el primer paso real del piloto, un sábado o domingo: la caja 2 escribe en una
**copia** de la base de eleventa, hecha en la misma caja principal y servida por su mismo Firebird 2.0.1, así que se prueba
todo como será (la red, el Wi-Fi, el Firebird de la tienda) **sin tocar la base real**. En la caja principal no se instala
nada: solo queda un archivo más, la copia, junto a la base. Eleventa sigue trabajando normal en las dos cajas mientras tanto
(salvo unos minutos en la caja 2, para probar el lector).

**Lo que nunca se hace en el ensayo:** escribir en `PDVDATA.FDB` (la base real), restaurar encima de ella, borrar o renombrar
algo en su carpeta, o usar el `gbak` de Firebird 2.5. El respaldo con `gbak -b` solo lee; la restauración con `-c` crea un
archivo **nuevo** y se niega si ya existe; y el servicio solo escribe en la base que dice `Base` en `servicio.json`, que se
revisa antes de prender `Escribir`.

- **Antes de empezar:** la caja 2 instalada y leyendo eleventa ([arriba](#instalar-la-caja-2-para-el-piloto)), con
  `Escribir` en `false`, y la copia `PDVDATA-ENSAYO.FDB` hecha ese mismo día en su paso 4, con el turno de eleventa de la caja
  2 abierto: la caja nueva adopta ese turno (en el piloto el puente no abre turnos en eleventa; sin uno, lo que se cobre en el
  ensayo se queda esperando). Las ventas del ensayo son de prueba (se cobran y se cancelan o devuelven), no de clientes: no
  llegan a la base real de eleventa. **Todo el ensayo se hace con un solo usuario, el del dueño:** otro, al entrar, ve «tiene abierto
  el turno de…» y solo «Volver», porque el turno de la copia no se corta. Como el eleventa de la caja 2 está abierto con quien
  atiende, es normal que el chip «Eleventa» diga que lo del dueño «quedó en eleventa a su nombre, pero en el turno» de otro y pida
  cerrar ese turno allá: **en el ensayo se ignora,** no se cierra nada en eleventa, que usa la base real.
- **1. El punto de partida,** anotado en papel:
  - en la caja 2, antes de abrir turno, Configuración › Respaldos › «Respaldar ahora», y **el nombre exacto** del respaldo que sale
    (`pos-AAAA-MM-DD-ahora-HHmm.db`, con la hora de ese momento). Al terminar se regresa a ese, no al más reciente (el paso
    6 hace otro);
  - en la caja principal, en eleventa, **el folio del último ticket**: al final sirve para ver en eleventa mismo que a la
    base real no llegó nada del ensayo.
- **2. La copia:** la del [paso 4 de la instalación](#instalar-la-caja-2-para-el-piloto). Si la instalación fue otro día, se
  hace otra igual, con el turno del día abierto y otro nombre (`PDVDATA-ENSAYO-2.FDB`: nunca se borra la de antes), y se usa
  esa. Al terminar, **se cierra esa ventana:** tiene la clave en sus variables. Y con Control Print, si la cola se regresó al terminar la
  instalación, otra vez como en [el paso 11](#control-print-en-la-caja-2-sus-tarjetas-y-la-cola-de-la-caja-2): su puerto de TCP/IP y, en
  PowerShell como administrador, `Set-Printer -Name "<la cola>" -KeepPrintedJobs $true`.
- **3. Apuntar la caja 2 a la copia, en dos cambios,** cada uno con su revisión (en `servicio.json`, como administrador):
  1. Solo `Base`, con `PDVDATA-ENSAYO.FDB` (`Escribir` sigue en `false`); `Restart-Service PapeleriaPos`. En Edge,
     `http://localhost:5080/api/eleventa` dice en `origen` `…PDVDATA-ENSAYO.FDB` y, cuando termina la primera lectura (uno o
     dos minutos después de arrancar: recargar con F5 hasta que cambie `"lecturas"`), `"bien": true`. Si a los 5 minutos no,
     o `origen` dice otra cosa, no se sigue: se corrige `Base`. Y `http://localhost:5080/api/eleventa/envios` dice `"activo": false`.
  2. Ya revisada la base, `Escribir` en `true` (con `Activo` en `true`); `Restart-Service PapeleriaPos`.
     `http://localhost:5080/api/eleventa/envios` dice `"activo": true` y en `destino` `…PDVDATA-ENSAYO.FDB`. Si dice
     `PDVDATA.FDB`, `Escribir` otra vez en `false` y reiniciar antes de cualquier venta. Si dice `"activo": false`, falta algo
     de la configuración (`problema` lo dice): se corrige y se reinicia antes de cobrar.

  Antes de lo primero que le escribe, el servicio respalda la copia («Respaldo de eleventa del día · empieza: gbak de
  …PDVDATA-ENSAYO.FDB» en su registro). Ese respaldo es de la copia, y su nombre lo dice:
  `respaldos-eleventa\eleventa-AAAA-MM-DD-PDVDATA-ENSAYO.fbk`; nunca toma el lugar de uno de la base real
  (`…-PDVDATA.fbk`). Al volver a la base real, el servicio respalda la real antes de escribirle, aunque sea el mismo día.

  **Antes del paso 4, esperar ese respaldo:** después de reiniciar va primero la lectura (uno o dos minutos) y luego gbak (otro
  tanto). Lo que se cobre en ese rato sale con el folio de la caja y se manda después: no es una falla. Está listo cuando existe ese
  `.fbk` de hoy y su `.origen` (un `.tmp` es que sigue); en PowerShell como administrador:

  ```
  Get-ChildItem C:\ProgramData\PapeleriaPos\respaldos-eleventa\*ENSAYO*
  ```
- **4. Qué probar** (cada cosa, una vez), y qué mirar:
  - **una venta en efectivo:** el ticket sale con el folio de eleventa (el siguiente de la copia), sin esperar más de lo
    normal. En el registro de la caja, la línea de esa venta con lo que tardó y lo que esperó a eleventa;
  - **una venta con un artículo común, una con mayoreo (la cantidad de su escala: el precio baja solo, F11 solo enseña las escalas)
    y una con descuento (Ctrl+D):** que se vean así en la copia;
  - **cancelar una venta y devolver parte de otra** (del mismo turno), y **una entrada (F7) y una salida (F8)** de efectivo;
  - **a nombre de quién:** en la copia, cada venta con el cajero del dueño, que la cobró (el registro del servicio dice el cajero de
    cada envío). Con otro usuario se ve en el primer cambio de turno de verdad, al escribir en la real;
  - **eleventa que no contesta,** sin tocar la red (quitar el Wi-Fi de la caja 2 dejaría sin eleventa también al eleventa de la caja
    2) y sin cambiar `Puerto` (con otro puerto el respaldo del día ya no cuenta, y no se llega a intentar nada): una regla del
    firewall de Windows que solo detiene al servicio del POS hacia el 3050. Con el respaldo de la copia ya hecho, en PowerShell como
    administrador, sin reiniciar nada:

    ```
    New-NetFirewallRule -DisplayName "Ensayo POS sin eleventa" -Direction Outbound -Action Block -Protocol TCP -RemotePort 3050 -Program "C:\Program Files\PapeleriaPos\Servicio\PapeleriaPos.Servicio.exe"
    ```

    Cobrar: el ticket sale con el folio de la caja y la venta espera en la bandeja (el chip de arriba lo dice). El eleventa de la
    caja 2 sigue trabajando. **Siempre, al terminar,** quitarla:

    ```
    Remove-NetFirewallRule -DisplayName "Ensayo POS sin eleventa"
    ```

    En unos 30 s se manda sola, y su reimpresión ya trae el folio de eleventa. En el registro del servicio quedan los intentos que no
    entraron, con su error. Si el ticket salió con el folio de eleventa, el firewall de esa PC está apagado: se quita la regla y esta
    prueba se anota como no hecha;
  - **el lector,** en un rato sin clientes en la caja 2: **cerrar el eleventa de la caja 2** (tiene ocupado el puerto COM del
    lector; con él abierto, el chip de arriba lo dice) y seguir los pasos 3 y 4 de
    [el lector de la caja 2](#el-lector-de-la-caja-2-por-puerto-com-piloto-alfa): que cada código entre una vez y completo, y
    qué hace eleventa con el puerto al volver a abrirlo (si se queda con él, su paso 5). Al terminar, **eleventa abierto otra
    vez en la caja 2** con el usuario de quien vende, como siempre;
  - **la impresora:** dos tickets seguidos y una reimpresión; si uno dice «no salió», «Reintentar» o «No imprimirlo»;
  - **Control Print,** si se puso en el paso 11 de la instalación: lo de «Qué revisar» de
    [Control Print en la caja 2](#control-print-en-la-caja-2-sus-tarjetas-y-la-cola-de-la-caja-2), del 1 al 9, con hojas de
    prueba: lo que se cobra va a la copia, con IMP o COP. **Sobre todo la 8 y la 9,** que se hacen también en la caja
    principal: lo cobrado dos veces (cobrar una hoja de prueba en la caja 2 y después en Control Print: la caja 2 lo avisa;
    anotar cuánto tardó) y una impresión con «Revisar hojas» (en la caja 2 no se cobra hasta que se resuelve allá);
  - **que el respaldo del servicio se puede restaurar,** al final y si el dueño está de acuerdo (queda otro archivo junto a la base,
    que no estorba y no se borra). En una ventana de PowerShell como administrador, con la fecha de hoy:

    ```
    $gbak = "C:\ProgramData\PapeleriaPos\firebird20\bin\gbak.exe"
    $principal = "<la IP de la caja principal>"
    $env:ISC_USER = "SYSDBA"
    $c = Read-Host "Clave de Firebird" -AsSecureString
    ```

    Se escribe (sin que se vea), Enter, y luego; **al terminar se cierra la ventana,** que tiene la clave en sus variables:

    ```
    $env:ISC_PASSWORD = [Runtime.InteropServices.Marshal]::PtrToStringBSTR([Runtime.InteropServices.Marshal]::SecureStringToBSTR($c))
    & $gbak -c -v C:\ProgramData\PapeleriaPos\respaldos-eleventa\eleventa-AAAA-MM-DD-PDVDATA-ENSAYO.fbk "${principal}:C:\Program Files (x86)\AbarrotesMultiCaja\db\PDVDATA-ENSAYO-PRUEBA.FDB"
    $LASTEXITCODE
    ```

    Tiene que decir `0`: el respaldo que hace el servicio cada día, el mismo de restaurar eleventa, se puede leer de vuelta. Si no, se
    anota: es lo primero que se revisa antes de escribir en la real. Que eleventa mismo abra una base restaurada no se puede ver
    aquí sin tocar la suya;
  - **los tiempos:** cobrar varios tickets de 1 a 10 artículos como en un día normal; al final, comparar lo que dice el
    registro de la caja con lo que se sintió;
  - **la lectura:** cambiar el precio de un producto en eleventa no sirve (eleventa usa la base real, no la copia): se ve
    en la siguiente lectura que la existencia de lo vendido bajó en la copia y la caja 2 la tiene igual.
  - El corte se hace en eleventa, que usa la base real: en el ensayo no se puede probar (el turno de la copia se queda
    abierto); ya se vio contra copias en la PC de desarrollo.
- **5. Compararlo con eleventa,** a la par del paso 4 (se abre antes de empezarlo): `observar-eleventa`, de las herramientas,
  apuntando a la copia. En otra ventana de PowerShell:

  ```
  cd C:\PapeleriaPos-paquete
  .\PapeleriaPos.Herramientas.exe observar-eleventa --servidor <la IP de la caja principal> --ruta "C:\Program Files (x86)\AbarrotesMultiCaja\db\PDVDATA-ENSAYO.FDB" --usuario SYSDBA
  ```

  Pide la clave de Firebird (sin que se vea) y toma una foto de la copia, solo leyendo. Después de cada cosa del paso 4 se
  escribe aquí qué fue («venta en efectivo») y Enter: toma otra foto y dice qué renglones aparecieron o cambiaron en la copia
  (el ticket con sus artículos, el inventario, los acumulados del turno y del día), como los deja una caja de eleventa
  ([qué esperar](migracion-eleventa.md#mandar-cada-venta-paso-3)); «fin» termina. Lo guarda en
  `%LocalAppData%\PapeleriaPos\observaciones-eleventa`, que el script de juntar los datos se lleva. Con
  `PDVDATA-ENSAYO-2.FDB` (si el paso 4 de la instalación se repitió), esa en `--ruta`. Nunca `PDVDATA.FDB`: es la real.
- **6. Juntar los datos** del ensayo con el script ([abajo](#juntar-los-datos-del-piloto)), antes de lo que sigue.
- **7. Al terminar, regresar,** en este orden y sin saltarse la revisión de cada paso:
  1. En la caja: cobrar o cancelar lo que esté abierto, salir y cerrarla. Si en la bandeja se quedaron ventas del ensayo que no
     llegaron a la copia (el chip de arriba lo dice), se dejan así: el paso 3 las quita (la caja 2 regresa a como estaba antes
     del ensayo) y nunca van a la base real. Si por un descuido `Base` cambia con `Escribir` prendido y eso pendiente, el puente se
     detiene y el chip lo dice («Cambió la base de eleventa»): no se reanuda; se sigue este paso 7.
  2. **El puente apagado y revisado, con `Base` todavía en la copia;** en este orden, cada cambio en `servicio.json` (como
     administrador) con su `Restart-Service PapeleriaPos`:
     1. `Activo` y `Escribir` en `false`, los dos, **sin tocar `Base`** (sigue en la copia).
     2. En Edge, `http://localhost:5080/api/eleventa/envios` tiene que decir `"activo": false`, `"destino": null` y `"problema": null`. Si dice
        `"activo": true` o `problema` trae algo (`Escribir` sigue prendido y le falta algo), no se sigue: se corrige `servicio.json` y se reinicia otra vez. Mientras `Base` siga en la copia, lo que
        quedó en la bandeja solo podría ir a la copia, nunca a la real. (El `origen` de `api/eleventa` no sirve para esto: es la
        base que se lee, y dice lo mismo escriba o no.)
     3. Solo entonces, `Base` otra vez con `PDVDATA.FDB`, con los dos todavía en `false`. Otra vez en Edge:
        `"activo": false` y `"problema": null`.
  3. **La caja 2, a su punto de partida:** abrir la caja, entrar con el dueño y Configuración › Respaldos › «Restaurar un respaldo» ([cómo](#restaurar-un-respaldo)),
     **el que se anotó en el paso 1** (`pos-…-ahora-HHmm.db` con esa hora; no el más reciente, que es el del paso 6). Así la
     caja 2 olvida las ventas del ensayo y lo que mandó a la copia (si no, al ver la base real creería que eleventa se
     restauró y detendría el puente). La base del ensayo no se borra: queda en
     `C:\ProgramData\PapeleriaPos\antes-de-restaurar-<fecha>`.
  4. **Antes que nada más, la bandeja vacía y sin turno:** `http://localhost:5080/api/eleventa/envios` dice `"pendientes": 0`,
     `"porRevisar": 0`, `"enviadas": 0` y otra vez `"activo": false` y `"problema": null`. Si hay algo en cualquiera de ellos, se restauró otro respaldo:
     se repite el paso 3 con el anotado. Después, en la caja, con el dueño: el turno del ensayo regresa solo en unos segundos
     (la caja lo vuelve a dar de alta), y si se queda abierto, el día de escribir en la real la cajera no puede vender. **Siempre,** sin
     ventas (con `Escribir` en `false` el corte se hace en la caja nueva): «Salir» (Ctrl+S), `0` en «Efectivo contado» (no hay dinero de
     verdad), Enter, el PIN del dueño y Enter (sale su ticket de corte: se tira) y «Abrir otro turno», hasta que la caja pida abrir turno.
     Ahí, «Volver» sin abrirlo. Si la pidió desde que entraste, esperar un minuto y entrar otra vez: si ya hay turno, este mismo corte. Cerrar la caja.
  5. **Que a la base real no llegó nada,** en eleventa mismo: en la caja principal, los tickets que siguen al folio anotado en
     el paso 1 son solo ventas de la tienda, cobradas en eleventa. Ninguno tiene la hora y el total de un ticket del ensayo (los
     tickets impresos del ensayo los dicen, con su folio de la copia).
  6. **La copia se queda en la caja principal:** no se borra a mano (está junto a la base real, y ahí un error costaría la
     base) y no estorba a eleventa; igual `PDVDATA-ENSAYO-PRUEBA.FDB`, si se probó el respaldo; en la caja principal no se toca nada. En la caja 2 sí se borra la carpeta del ensayo: el
     respaldo de la base real que se hizo en el paso 4 de la instalación (`pdvdata-ensayo.fbk`, datos de la tienda). En
     PowerShell como administrador, en la caja 2:

     ```
     Remove-Item -Recurse -Force C:\ProgramData\PapeleriaPos\ensayo
     ```
  7. **Control Print,** si se probó: lo de prueba que siga «por cobrar», quien atiende la caja principal lo marca «No vendida»
     en Control Print, como cualquier impresión que no se vendió. Si no, vuelve a salir en F2 de la caja 2, que al regresar
     olvidó que lo cobró.
  8. **La cola de la WF-6590,** si se puso: en sus Propiedades › Puertos, **el puerto que se anotó** (si se cambió), y en PowerShell
     como administrador, cuando no haya nada imprimiéndose (el agente ya no sube lo de más de un día y lo de antes sale con su día, pero
     así la cola no guarda documentos de clientes mientras la caja está cerrada):

     ```
     Set-Printer -Name "<la cola>" -KeepPrintedJobs $false
     Get-PrintJob -PrinterName "<la cola>" | Remove-PrintJob
     ```

  9. **El acceso de la caja, fuera del escritorio,** para que nadie la abra por costumbre (en la misma ventana; regresa al empezar a
     escribir). Y **escanear algo en eleventa** antes de irse: si el lector no lee, cerrar y abrir eleventa.

     ```
     Move-Item "$env:PUBLIC\Desktop\Caja Papeler*.lnk" C:\ProgramData\PapeleriaPos
     ```
- **Después del ensayo** la caja 2 queda con el puente apagado (no lee ni escribe en eleventa) y no se vende en la caja nueva: si
  alguien la abre, cobra igual y la franja dice «Esta caja no le manda a eleventa», y eso nunca llegaría allá.
  **Escribir en la base real es otra decisión del dueño,** aparte del ensayo: [abajo](#empezar-a-escribir-en-la-base-real),
  con su respaldo y su regreso.

### Empezar a escribir en la base real

Solo cuando el dueño lo decida, después del ensayo y con él presente: desde ahí la caja 2 le manda cada venta a la base real
de eleventa. En un rato tranquilo, con eleventa trabajando normal en las dos cajas.

1. **Su respaldo:** ese día, antes, un respaldo de eleventa con su propia función (como lo hace el dueño). Además, el servicio
   respalda la base real antes de lo primero que le escribe cada día, y sin ese respaldo no escribe.
2. **Sin turno abierto, y como se usa:** con `Escribir` todavía en `false`, abrir la caja (`C:\Program Files\PapeleriaPos\Caja\PapeleriaPos.Caja.exe`)
   y entrar con el dueño. Si no pide abrir turno, el corte del [7.4 del ensayo](#el-ensayo-contra-una-copia) («Salir» con Ctrl+S, `0` en «Efectivo contado», Enter, el PIN y Enter, «Abrir otro turno»), hasta que la caja pida abrir turno, y «Volver» sin abrirlo: con
   `Escribir` prendido ese turno ya no se puede cortar aquí, y la cajera no podría vender hasta que eleventa lo cierre. Ese corte con `0` es solo
   para el turno del ensayo, que no tiene ventas: antes de cerrarlo, mirar la tarjeta de al lado. **Si «Ventas del turno» dice más de 0, no se corta:** ese turno tuvo ventas de verdad,
   y un `0` anotaría de faltante todo su efectivo. Se deja abierto y «Volver»: con `Escribir` prendido, la caja toma el corte de eleventa y lo cierra sola. En PowerShell
   como administrador, el acceso del escritorio de regreso y, con Control Print, la cola de la WF-6590 otra vez como en
   [el paso 11](#control-print-en-la-caja-2-sus-tarjetas-y-la-cola-de-la-caja-2) (su puerto de TCP/IP, si se regresó al de antes):

   ```
   Move-Item "C:\ProgramData\PapeleriaPos\Caja Papeler*.lnk" "$env:PUBLIC\Desktop"
   Set-Printer -Name "<la cola>" -KeepPrintedJobs $true
   ```

3. **Primero la base, después escribir,** en dos cambios como en el ensayo (en `servicio.json`, como administrador):
   1. `Activo` en `true`, `Base` con `PDVDATA.FDB` y `Escribir` todavía en `false`; `Restart-Service PapeleriaPos`.
      `http://localhost:5080/api/eleventa` dice `"bien": true` y en `origen` `…PDVDATA.FDB`.
   2. `Escribir` en `true`; `Restart-Service PapeleriaPos`. `http://localhost:5080/api/eleventa/envios` dice `"activo": true` y
      en `destino` `…PDVDATA.FDB, caja 3`.
4. **El primer cobro:** antes, el servicio hace su respaldo del día («Respaldo de eleventa del día · listo» en su registro, y
   `eleventa-AAAA-MM-DD-PDVDATA.fbk` de hoy en `C:\ProgramData\PapeleriaPos\respaldos-eleventa`); lo que se cobre mientras sale con el
   folio de la caja y se manda después. En eleventa, en la caja principal, el ticket aparece con el cajero de quien lo cobró.
5. **Su regreso:** [apagar el puente](#regresar-o-terminar-el-piloto), en cualquier momento; y si eleventa se dañara,
   [restaurar un respaldo de eleventa](#restaurar-un-respaldo-de-eleventa-fbk), con el dueño.

### Juntar los datos del piloto

Al final de cada fin de semana (y del ensayo), en la caja 2. No cambia nada de la caja ni de eleventa.

1. Conectar la memoria USB y abrir PowerShell **como administrador** (los registros y los respaldos solo los leen los
   administradores; así junta también el registro de la caja de las otras cuentas de Windows de esa PC):

   ```
   powershell -ExecutionPolicy Bypass -File "C:\Program Files\PapeleriaPos\Servicio\juntar-datos-piloto.ps1"
   ```

2. Pregunta dónde dejar el .zip (Enter: la memoria USB; sin memoria, el Escritorio). Nunca en OneDrive: si el Escritorio (o la
   carpeta que se escriba) se sube a OneDrive, lo deja en `C:\ProgramData\PapeleriaPos\datos-del-piloto` y lo dice.
3. Para una copia de la base de ese momento, pide el usuario y el PIN de quien tiene «Configuración de la tienda» (el dueño):
   el servicio la hace como con «Respaldar ahora». Con Enter, toma el respaldo más reciente que ya hizo el servicio (el
   del día: lo de después no viene).
4. Junta, de los días del piloto (desde el primer día que la caja 2 mandó algo a eleventa; con `-Dias 3`, los últimos tres
   días; con `-Desde 2026-10-31`, desde ese día): los registros del servicio y de la caja y las bitácoras de red; la copia de
   la base sin secretos (sin los PIN, las llaves de las cajas, los códigos de Telegram ni los nombres y miniaturas de los documentos impresos, ni el texto de los mensajes de Telegram; el respaldo mismo no se toca; los registros del servicio sí pueden nombrar un documento, en la línea de un cobro doble o de un lote sin verificar); en
   CSV (para Excel), sacados de esa copia y nunca de la base en uso, la bandeja hacia eleventa (con el último error de cada
   envío) y la bitácora de esos días; `servicio.json` y `caja.json` sin claves, códigos ni llaves; lo que anotó
   `observar-eleventa`; y un `LEEME.txt` con lo que trae y lo que no pudo juntar.
5. Termina con «Listo: …\datos-piloto-<PC>-<fecha>.zip». Se lleva así a la PC de desarrollo.

Son datos reales de la tienda (las ventas, los usuarios y los clientes; la base va sin los PIN): se guardan como los demás
datos de la tienda, fuera de OneDrive, y nunca en el repositorio.

### La CURP en la caja 2

«Servicios» con la CURP ([cómo funciona](tramites.md#la-curp-en-la-caja-2026-10-31)) solo se puede probar de verdad aquí: que la
página oficial atrape el PDF, el captcha, el nombre del trabajo en la cola y que no quede nada del cliente. Unos 15 minutos, un
sábado o domingo, en un rato sin clientes en la caja 2. **Solo con la CURP del dueño, o la de un cliente que esté de acuerdo, y la
escribe el dueño.** Nada de esto se anota en otro lado ni se manda.

- **Antes:** la caja 2 [actualizada](#actualizar-la-caja-2-del-piloto) con un paquete de este commit o posterior, y su cola de la
  WF-6590 en `ColaImpresion` (como en [Control Print en la caja 2](#control-print-en-la-caja-2-sus-tarjetas-y-la-cola-de-la-caja-2)).
  El producto CURP de eleventa ($10, código CURP) ya llega con la lectura del catálogo: en la venta, «CURP» y Enter lo agrega.
- **En la caja 2:**
  1. `/curp` y Enter (o Alt+2). La página oficial abre en el lugar del ticket y a la derecha dice «CURP · T-0001» y
     **gob.mx/curp** en grande. Anotar cuánto tarda en verse.
  2. El dueño escribe su CURP y da «Buscar». Anotar si sale algún captcha (debe ser invisible) o «El servicio no está disponible», y
     cuántas veces hubo que intentar.
  3. «Descargar pdf». **Sale bien si** el panel dice «Documento listo: T-0001.pdf · 1 página», el PDF se ve en el lugar del ticket,
     no sale la ventanita de descargas de Edge y en la carpeta Descargas no aparece nada.
  4. En «Imprimir en» sale primero la WF-6590 de `ColaImpresion`, y no salen «Microsoft Print to PDF», XPS, OneNote, fax, las
     compartidas desde la caja principal (`\\…\…`, ni una cola cuyo puerto sea esa compartida), las de AnyDesk o TeamViewer ni la de
     tickets. Anotar cuáles salen (en PowerShell, `Get-Printer | Format-Table Name,PortName` dice las que hay). «Imprimir» (Enter)
     en la WF-6590, una copia. **Sale bien si** sale la hoja completa y legible (sin cortes en la orilla) y la caja no se traba
     mientras sale; en PowerShell, mientras está en la cola, `Get-PrintJob -PrinterName "<la cola>"` dice `T-0001 · CURP` en
     `DocumentName`; el ticket trae la CURP una vez; en F2 **no** sale por cobrar, y en Configuración › Impresora › «Impresiones
     del día» sale «T-0001 · CURP», «Incluida en su trámite», sin miniatura.
  5. «Imprimir» otra vez con 2 copias: el panel dice que las de más salen en F2, y ahí salen como «T-0001 · CURP · copias extra»,
     con su precio y sin miniatura. Como es de prueba, marcarlas «No vendida».
  6. «Copiar para WhatsApp» y pegarlo (Ctrl+V) en WhatsApp Web, en el chat del dueño consigo mismo: llega como `CURP.pdf`. Borrarlo
     del chat («Eliminar para mí»). «Guardar en USB» sin memoria: dice «Conecta la memoria USB…» y no abre ninguna ventana. Con
     una memoria USB: lo guarda como `CURP.pdf` en ella, sin preguntar dónde, y dice en cuál (su nombre y su letra). Borrarlo de la
     memoria. Si con la memoria puesta
     sigue diciendo que la conecte, anotar su marca: Windows la ve como disco fijo.
  7. F12: el trámite se cierra y se abre el cobro, con la CURP en el ticket. **No se cobra** (en el piloto llegaría a eleventa):
     Esc cierra el cobro y, con la CURP elegida en el ticket, Supr la quita. El ticket queda vacío y no se cobró nada.
- **Qué revisar después:** que `%LocalAppData%\PapeleriaPos\tramites` quede vacío; que el registro de la caja
  (`registros\caja-AAAA-MM-DD.log`) tenga una sola línea del trámite, como «Trámite T-0001 · CURP · impreso (3 copias), … · 2 min
  5 s», sin la CURP, el nombre ni el nombre del archivo; y abrir `/curp` otra vez: el campo de la CURP no sugiere la de antes ni la
  página recuerda nada. Con el cursor en la página oficial: F12 dice que primero se termine el trámite; abrir una lista de la página
  (el estado de nacimiento) y Esc la cierra sin cerrar el trámite (arriba dice «Esc otra vez para terminar el trámite»); Esc otra
  vez enseguida lo cierra.
- **Qué anotar:** cuánto tarda una CURP de principio a fin; si el captcha se dejó ver; cuánta memoria ocupa la caja con el panel
  abierto (Administrador de tareas: «Caja» y los «Microsoft Edge WebView2»); si se entendió dónde va cada botón.
- **Si algo falla:** si la página no carga, «Abrir en el navegador» (Edge InPrivate): descargar ahí el PDF y en la caja «Elegir el
  PDF descargado». La caja dice cuál va a borrar y, al imprimirlo, lo borra de Descargas y lo dice con su nombre (revisar que ya no
  esté en Descargas, ni en la Papelera). O, como hoy, Edge y el producto CURP. Nada de esto toca eleventa.
- **Al terminar,** si el puente sigue apagado y la caja se queda cerrada: regresar la cola como en el 7.8 ([del ensayo](#el-ensayo-contra-una-copia)),
  porque con la caja cerrada nadie quita lo impreso.

### Regresar o terminar el piloto

- **En el momento, si algo falla:** se vende en el eleventa abierto en la caja 2; no se cambia ninguna configuración. Con el lector
  por puerto COM, se cierra la caja nueva (si se trabó, en el Administrador de tareas) y, si el lector sigue sin leer, se cierra y se
  abre eleventa. Lo que la caja nueva tenga pendiente se queda en su bandeja y se manda cuando eleventa conteste, con su servicio
  andando aunque la caja esté cerrada.
- **Si tras una caída de la red o un apagón el chip sigue diciendo «Eleventa está ocupado con esos mismos datos»:** una venta que iba
  a medias dejó apartados esos renglones en la caja principal, y Firebird los suelta solo al notar la conexión muerta (lo normal en
  Windows, hasta unas 2 horas). No se pierde nada y no hay que tocar datos: se espera o, si estorba, el dueño reinicia el servicio de
  Firebird de la caja principal fuera de horario, con eleventa cerrado en las dos cajas.
- **Para apagar el puente** (dejar de leer y de escribir en eleventa):
  1. **Antes, lo pendiente:** con eleventa contestando, abrir la caja: si el chip de arriba dice algo del puente, tocarlo.
     - **Pendiente** (no ha entrado, por ejemplo por la red): esperar a que entre (se reintenta cada 30 s). Si se apaga el
       puente con algo pendiente, eso no llega a eleventa (eleventa queda sin esa venta y su existencia) hasta volver a
       prenderlo: no se pierde, sigue en la base de la caja 2.
     - **«Eleventa rechaza … y detiene lo que sigue»** (eleventa contesta que no a esa venta, 3 veces seguidas; no se arregla solo. Una clave o una ruta de la base que ya no sirven no salen aquí: el aviso de pendientes dice la causa y se corrige la configuración): quien tiene
       «Configuración de la tienda» la deja con «Dejarla por revisar», lo demás pasa y ella se anota a mano como lo de abajo.
     - **Por revisar** (no pasa solo a eleventa): anotarlo a mano en eleventa y marcarlo con «Ya lo anoté en eleventa»
       (quien tiene «Configuración de la tienda»), como cualquier día del piloto.
     - **Lo recién cobrado no sale en el chip:** al final, en Edge, `http://localhost:5080/api/eleventa/envios` tiene que decir
       `"pendientes": 0` y `"porRevisar": 0`. Si no se puede esperar, anotar cuáles quedan.
  2. Juntar los datos ([arriba](#juntar-los-datos-del-piloto)).
  3. En `servicio.json` (como administrador), `Activo` y `Escribir` en `false`, los dos; `Restart-Service PapeleriaPos`. En
     Edge, `http://localhost:5080/api/eleventa/envios` dice `"activo": false`, `"destino": null` y `"problema": null`.
  4. **Desde ahí no se vende en la caja nueva:** sin el puente, lo que venda ya no llega a eleventa (y deja de ser solo en
     efectivo y su corte deja de ir en eleventa); cobra igual, y la franja dice «Esta caja no le manda a eleventa». Se cierra y se
     vende solo en eleventa. **Si va para rato,** con el mismo cuidado del ensayo, los pasos 8 y 9
     de [su regreso](#el-ensayo-contra-una-copia) (la cola de la WF-6590 y el acceso del escritorio), y lo de
     [empezar a escribir](#empezar-a-escribir-en-la-base-real) al seguir. El turno que siga abierto se deja así, sin Corte: es uno del
     piloto, con ventas de verdad, y su corte es el de eleventa (un corte aquí anotaría un faltante falso y su cierre quedaría por revisar).
- **Seguir después:** como al [empezar a escribir](#empezar-a-escribir-en-la-base-real), sin el corte de su paso 2 (ese es para el turno
  del ensayo), en dos cambios con su revisión (la clave sigue en el servicio). Lo que estaba pendiente se manda solo. Si quedó un turno
  abierto, con `Escribir` prendido la caja lo adopta o toma el corte de eleventa, y se cierra solo con ese corte.
- **Quitar el POS de la caja 2:** si se instaló con el instalador, Configuración › Aplicaciones › «Papelería POS» › Desinstalar
  ([qué pregunta](instalacion.md#desinstalar)). A mano, en PowerShell como administrador, parado fuera de esas carpetas:

  ```
  cd C:\
  powershell -ExecutionPolicy Bypass -File "C:\Program Files\PapeleriaPos\Caja\instalar-caja.ps1" -Quitar
  powershell -ExecutionPolicy Bypass -File "C:\Program Files\PapeleriaPos\Servicio\instalar-servicio.ps1" -Quitar
  ```

  La clave de eleventa y el código de Control Print se van con el servicio.
- **Dónde quedan los datos** (no se borran solos al quitarlo): en `C:\ProgramData\PapeleriaPos` la base (`pos.db`, y junto a
  ella `pos.controlprint`, la huella de Control Print), sus respaldos (`respaldos`), los respaldos de eleventa
  (`respaldos-eleventa`, los últimos 5 días: datos de la tienda), `servicio.json` y los registros (`registros`, 30 días); lo de
  la caja en `C:\ProgramData\PapeleriaPos\Caja` y su alta y su copia en `%LocalAppData%\PapeleriaPos\Caja` de la cuenta que
  la usa; y el registro de la caja en `%LocalAppData%\PapeleriaPos\registros` de cada cuenta de Windows. Cuando ya no hagan falta, se borran a mano.

### Restaurar un respaldo de eleventa (.fbk)

Solo si la base de eleventa se daña o algo salió muy mal y **el dueño** decide regresarla a un respaldo, con él presente. Se
pierde lo que se hizo en eleventa después de ese respaldo, en las dos cajas (los tickets impresos siguen en papel). Los
respaldos de eleventa: los que haga eleventa con su propia función y los del servicio de la caja 2, en
`C:\ProgramData\PapeleriaPos\respaldos-eleventa`, uno por día y por base, antes de lo primero que le escribe:

- **Solo los de la base real sirven aquí:** `eleventa-AAAA-MM-DD-PDVDATA.fbk`. Los que terminan en `-PDVDATA-ENSAYO.fbk` (o
  `-ENSAYO-2`) son de la copia del ensayo: **nunca** se restauran en eleventa.
- **Para estar seguros,** junto a cada uno está su `.origen` (`eleventa-AAAA-MM-DD-PDVDATA.fbk.origen`): abrirlo con el Bloc de
  notas. Tiene que decir la IP de la caja principal y `…\PDVDATA.FDB` (por ejemplo
  `192.168.1.140:3050/C:\Program Files (x86)\AbarrotesMultiCaja\db\PDVDATA.FDB`). Si dice `PDVDATA-ENSAYO`, o no tiene
  `.origen`, ese no.
- Se elige el del día al que se quiere regresar; abajo va como ejemplo `eleventa-2026-11-07-PDVDATA.fbk`.

1. **Todo cerrado:** eleventa cerrado en las dos cajas (sin venta abierta), la caja nueva cerrada y su servicio detenido
   (en la caja 2, PowerShell como administrador: `Stop-Service PapeleriaPos`). Nadie escribe en la base mientras tanto.
2. **Restaurar a un archivo nuevo, nunca encima de la base:** desde la caja 2, en PowerShell como administrador. Primero esto, que
   termina pidiendo la clave de Firebird, sin que se vea:

   ```
   $gbak = "C:\ProgramData\PapeleriaPos\firebird20\bin\gbak.exe"
   $principal = "<la IP de la caja principal>"
   $env:ISC_USER = "SYSDBA"
   $c = Read-Host "Clave de Firebird" -AsSecureString
   ```

   Se escribe, Enter, y luego:

   ```
   $env:ISC_PASSWORD = [Runtime.InteropServices.Marshal]::PtrToStringBSTR([Runtime.InteropServices.Marshal]::SecureStringToBSTR($c))
   & $gbak -c -v C:\ProgramData\PapeleriaPos\respaldos-eleventa\eleventa-2026-11-07-PDVDATA.fbk "${principal}:C:\Program Files (x86)\AbarrotesMultiCaja\db\PDVDATA-RESTAURADA.FDB"
   $LASTEXITCODE
   ```

   Con `-c` crea el archivo nuevo y se niega si ya existe; con `-v` va diciendo lo que restaura: no cerrar la ventana aunque
   tarde. Terminó bien si `$LASTEXITCODE` dice `0`. Si termina con un error, no se cambia nada: la base de eleventa sigue como
   estaba. Si se cortó a la mitad, el archivo a medias se queda (no se borra nada junto a la base): se repite con otro nombre,
   `PDVDATA-RESTAURADA-2.FDB`, y en el paso 3 se usa ese. Al terminar, **cerrar la ventana:** tiene la clave en sus variables.
3. **El cambio, en la caja principal,** con el Explorador, en la carpeta de la base de eleventa: renombrar `PDVDATA.FDB` a
   `PDVDATA-ANTES-<fecha>.FDB` (no se borra: es la de antes, por si hay que rescatar algo) y después `PDVDATA-RESTAURADA.FDB`
   a `PDVDATA.FDB`. Si Windows dice que el archivo está en uso, esperar un minuto (Firebird lo suelta cuando nadie lo usa);
   si sigue, reiniciar la caja principal y volver a intentar.
4. **Abrir eleventa en la caja principal** y revisar que los últimos tickets y el corte sean los de la fecha del respaldo;
   después, en la caja 2. Si eleventa no la abre, se regresan los nombres como estaban (`PDVDATA.FDB` otra vez la de antes) y
   se avisa: nada se perdió.
5. **La caja nueva:** `Start-Service PapeleriaPos` y abrirla. El puente nota que eleventa ya no tiene lo que le mandó y se
   detiene solo (el chip de arriba lo dice; [cómo funciona](migracion-eleventa.md#lo-que-falta-para-el-piloto-diseño-2026-10-12-por-aprobar)).
   Se revisa eleventa y quien tiene «Configuración de la tienda» toca «Ya revisé eleventa: reanudar»: entonces sale «por revisar» lo
   que la caja 2 había mandado después del respaldo, para anotarlo a mano en eleventa.

## El piloto con el servicio en la caja principal

Decisión del dueño (2026-11-09): el POS se instala en la PC principal, que habla con el eleventa de esa misma PC, y la caja 2 y el
celular se conectan al POS de la principal. Es el proceso de cuando termine el piloto, adelantado: **la principal sigue vendiendo en
eleventa**, la caja 2 vende con el POS como hasta ahora, y la base del POS (la más al día) ya vive en la principal
([cómo funciona](migracion-eleventa.md#lo-que-falta-para-el-piloto-diseño-2026-10-12-por-aprobar)).

**La mudanza la hace el instalador** (desde el 2026-11-11; [qué hace en cada corrida](instalacion.md#la-base-de-la-tienda)). Se corre
tres veces: en la caja 2, en la principal y otra vez en la caja 2. La base viaja en la memoria USB que lleva el instalador. Sin
PowerShell, sin Bloc de notas y sin escribir el PIN del dueño en el instalador. Un sábado o domingo, con el dueño. Los pasos de antes,
a mano, quedan como [plan B](#plan-b-a-mano).

**Si algo sale mal en cualquier paso,** las dos cajas venden en eleventa, como siempre: el instalador no cambia nada de eleventa.
Qué hacer en cada caso, [abajo](#si-algo-falla-en-la-mudanza).

- **Lo que se lleva:** una memoria USB con el instalador de una corrida de «Instalador de prueba» lanzada con «Run workflow» sobre
  un `main` que traiga esto ([de dónde sale](instalacion.md#antes-de-empezar)), **solo cuando esa corrida terminó entera en verde:**
  `instalador` (con todas las pruebas), `instalador-en-windows` y `mudanza-en-windows`. El artefacto se puede bajar en cuanto termina
  `instalador`, antes que los otros dos: no se da por bueno hasta que pasaron los tres. La corrida tarda cerca de una hora (primero
  corre todas las pruebas: el artefacto sale a los 40 a 60 minutos, y los otros dos trabajos tardan unos 10 más), así que se lanza
  con tiempo, entre semana. De instaladores, en la USB va solo ese `.exe`, y su número (`1.0.<n>`) es el de esa corrida. Si
  `mudanza-en-windows` no quedó en verde, ese día no hay mudanza con el instalador: se pospone o, si el dueño decide seguir, se hace
  el [plan B](#plan-b-a-mano). La USB, con espacio libre para la base (si no cabe, el instalador lo dice y la base no se saca); y
  el APK del celular. Para el plan B, además, las herramientas del mismo commit.
- **A la mano:** la clave de Firebird (la de `SYSDBA`) y el código de conexión de Control Print (en la principal: Control Print →
  Ajustes → Red). No viajan con la base: se escriben otra vez en la principal. El número de la caja principal en eleventa no hace
  falta: su casilla se deja vacía.

**Las reglas de ese día:**

- **Antes de abrir,** con el turno de ayer ya cortado en eleventa. Los pasos 1, 2 y 3 van seguidos: ninguno se deja para después.
- **Entre el paso 1 y el 3 no se hace el corte de la caja 2 en eleventa.** Lo que estuviera pendiente de llegar a eleventa, y lo que
  se cobre en la caja del POS mientras tanto, quedaría «por revisar»: habría que anotarlo a mano en eleventa.
- **Entre el paso 1 y el 3, la caja del POS de la caja 2 se queda cerrada.** Si llega un cliente, se cobra en el eleventa de esa
  caja. Si alguien la abre, dice «El servicio de esta PC no contesta: se vende con la copia de esta caja.»: cobra con su copia y lo
  sube sola al terminar el paso 3. No se pierde, pero hasta entonces no llega a eleventa.
- **La caja de la principal no se abre hasta el paso 4.** Sin la base, ofrecería crear una tienda nueva; con la base, pediría su
  alta, que va al final.
- **En la principal, ese día, la base siempre se trae:** en «La base de la tienda» va «Traer la base de otra PC (paquete de
  mudanza)». Nunca se sigue ahí con la primera opción, diga «Empezar sin base (tienda nueva)» o «La base de la tienda se queda en
  esta PC», mientras «Cómo quedó» no haya dicho «LA BASE DE … YA ESTÁ EN ESTA PC».
- **La memoria USB lleva la base completa de la tienda** (las ventas, los clientes y los usuarios, con las huellas de sus PIN): ese
  día no se presta ni se deja por ahí. **Siempre se expulsa antes de sacarla** (en la barra de tareas, «Quitar hardware de forma
  segura»): si no, el paquete puede quedar a medias. Al terminar bien el paso 2, el instalador borra la base de la USB; aun así,
  lo borrado de una USB se puede recuperar: después, la USB se queda con el dueño (lo dice el final del
  [paso 4](#4-las-altas-la-caja-de-la-principal-y-el-celular)).

**Al llegar:**

1. Un respaldo de eleventa con su propia función, como lo hace el dueño.
2. En la caja 2, la caja del POS cerrada: la venta, cobrada o en espera (los tickets en espera se guardan). Si el chip de arriba
   decía que algo sigue pendiente con eleventa, no estorba: viaja con la base y lo manda la principal. **Pero si el chip decía
   «Detenido desde el …», no se empieza la mudanza: se avisa.** Viajaría detenido, y la principal no mandaría nada hasta reanudarlo.
   Si se sabe que fue por restaurar eleventa, antes se reanuda en la caja 2, como en el paso 5 de
   [restaurar un respaldo de eleventa](#restaurar-un-respaldo-de-eleventa-fbk).
3. En la principal: 10 GB libres en `C:` (ahí van a vivir la base, sus respaldos y los de eleventa) y la misma hora que la caja 2
   (la caja compara la hora de cada venta con la del corte de eleventa).
4. Si esa semana se van a [juntar los datos del piloto](#juntar-los-datos-del-piloto) de la caja 2, antes del paso 1: después del
   paso 3 ese script ya no está en esa PC (sus registros de antes se quedan en `C:\ProgramData\PapeleriaPos\registros`).

### 1. En la caja 2: sacar la base

1. Conectar la memoria USB y abrir el instalador **desde la USB** (no una copia en el escritorio: el paquete queda junto a él). Si
   Windows dice «Windows protegió su PC»: «Más información» › «Ejecutar de todas formas». Después pide permiso de administrador.
2. **La bienvenida** dice «En esta PC ya está Papelería POS…». «Siguiente».
3. **«Qué es esta PC»:** viene elegida «Caja principal», lo que es hoy la caja 2 (tiene su propio servicio). Se deja así.
4. **«La base de la tienda»** (la página nueva) trae tres opciones, y viene elegida la primera, «La base de la tienda se queda en
   esta PC». Elegir la segunda, **«Mudar la base de esta PC a otra PC (sacar el paquete de mudanza)»**. En la casilla de la carpeta
   viene `mudanza`, en la USB (por ejemplo, `E:\mudanza`): se deja así. La nota de abajo empieza con «Al instalar, esta PC deja de
   atender…».
   - Si la carpeta que viene es de `C:`, el instalador no se abrió desde la USB: «Cancelar», y se abre desde la USB.
5. **Las demás páginas** (las impresoras, el lector, Control Print, eleventa y sus respaldos): «Siguiente» en cada una, sin cambiar
   nada. La clave y el código se dejan vacíos: se quedan los que tiene.
6. **«Listo para instalar»** dice «La base de la tienda: se MUDA a otra PC;» y, debajo, «el paquete queda en E:\mudanza y esta PC
   deja de atender.» «Instalar». Si la caja estaba abierta, pide cerrarla y «Reintentar».
7. **Mientras trabaja** dice «Sacando la base al paquete de mudanza (unos minutos): no quites la USB…». No se cierra la ventana ni
   se saca la USB.
8. **«Cómo quedó»** empieza con «LA BASE DE ESTA PC YA ESTÁ EN EL PAQUETE DE MUDANZA (E:\mudanza). Esta PC ya no atiende: su servicio
   quedó detenido a propósito.» Debajo dice qué sigue y trae los avisos de lo que viaja con la base: por ejemplo, «Hay N ventas que
   todavía no llegan a eleventa: viajan con la base y las manda la PC nueva, sin repetirse.», o que una caja tiene un turno abierto
   (se queda abierto). Se leen. Si uno dice que el puente con eleventa está detenido, o pide poner algo a mano en la PC nueva, se
   avisa antes del paso 2. Más abajo dice «El servicio: detenido a propósito por la mudanza de la base…»: es lo esperado.
9. **La última página** se llama «La base ya está en el paquete». «Abrir la caja para terminar» viene sin marcar: se deja así.
   «Finalizar».
10. Expulsar la USB y llevarla a la principal.

- **Si la página «La base de la tienda» no sale:** ese instalador no trae la mudanza (es de una corrida anterior). «Cancelar»: no
  cambió nada. Se consigue el instalador bueno o, si el dueño decide seguir ese día, el [plan B](#plan-b-a-mano).
- **Si «Cómo quedó» dice «No se sacó la base: …»,** dice por qué (por ejemplo, a la USB no le cabe la base) y cómo quedó la caja 2:
  - «Esta PC sigue trabajando como antes.»: se arregla lo que dijo y se repite este paso.
  - «OJO: el servicio de esta PC no quedó trabajando como antes…»: no se vende en la caja 2 (sí en su eleventa). Si el porqué dice
    que quedó la marca de la mudanza, se corre el instalador otra vez ahí y se elige «Cancelar la mudanza»
    ([abajo](#si-algo-falla-en-la-mudanza)). Si dice que el servicio no volvió a arrancar, se avisa.
- **Si dice «NO SE TERMINÓ DE INSTALAR: …»:** no cambió nada y la base no se sacó. Dice por qué: en la carpeta de la USB no se puede
  escribir, el servicio de la caja 2 no contesta, o falló la actualización
  ([como al actualizar](#actualizar-la-caja-2-del-piloto)). Se arregla y se repite este paso.
- **Si dice «NO VENDAS EN ESTA CAJA»:** la actualización no arrancó y no pudo regresar sola. No se vende en la caja 2 (sí en su
  eleventa) y se avisa. La base no se sacó.

### 2. En la principal: traer la base

1. Conectar la USB y abrir **el mismo instalador, desde la USB** (con el mismo aviso de Windows que en la caja 2). La bienvenida
   dice que instala Papelería POS en esta PC. «Siguiente».
2. **«Qué es esta PC»:** no viene nada elegido. Elegir **«Caja principal»** (no «La única caja»: no aceptaría a la caja 2 ni al
   celular). No tiene que salir el aviso «Ya hay una caja principal en la red»: el servicio de la caja 2 está detenido. Si sale,
   «No, volver» (viene elegido), cerrar el instalador y revisar el paso 1 en la caja 2.
3. **«La base de la tienda»:** viene elegida **«Traer la base de otra PC (paquete de mudanza)»**, con la carpeta `mudanza` de la USB.
   La nota dice de qué PC es el paquete y cuándo se sacó («La base de …, sacada el …»), la tienda, cuántos productos y ventas trae,
   la última venta, las cajas y cómo llega el puente. Revisar que sea el de la caja 2 y de hoy.
   - Si viene elegida «Empezar sin base (tienda nueva)», no encontró el paquete junto al instalador: elegir «Traer la base de otra
     PC (paquete de mudanza)» y, con «Buscar…», la carpeta `mudanza` de la USB.
   - Si la nota dice que ahí no hay un paquete, que le falta la base o que lo sacó una versión más nueva:
     [abajo](#si-algo-falla-en-la-mudanza), «El paquete no sirve».
4. **«Las impresoras de esta PC»:** el ticket, «Por la red, con su IP», con la IP de la POS-8360 (la que usa la caja 2). **La
   impresora que mide la caja, «Ninguna»:** Control Print sigue midiendo las colas de esa PC, y el POS le quitaría sus trabajos.
5. **«El lector de códigos»:** como viene, «Como teclado».
6. **«Control Print»:** viene como estaba en la caja 2, pasado a esta PC: «Sí», con `127.0.0.1`, porque Control Print está en esta
   misma PC (si trae otra IP, se cambia por `127.0.0.1`). Escribir su código de conexión: no viajó con la base. Si al dar
   «Siguiente» pregunta «Sin el código de conexión, Control Print no le contesta a la caja. ¿Seguir sin él?», es que quedó vacío:
   «No», y se escribe.
7. **«eleventa»:** viene como estaba en la caja 2, pasado a esta PC: «Sí», `127.0.0.1` (si trae otra IP, se cambia por `127.0.0.1`),
   la base de siempre y el cajero. «No» y la base vienen bloqueados: no se cambian aquí.
   - **El número de esta caja en eleventa se deja vacío.** La nota lo dice: «Si no lo sabes, déjalo vacío: no afecta a la otra caja;
     se pone después corriendo el instalador otra vez.» Cuando se ponga, nunca el 3, el de la caja 2 (con la caja 2 ya en
     `Eleventa:Cajas`, el instalador no lo acepta: «…el número de ESTA PC en eleventa es otro…»).
   - **Leer el principio de la nota,** que dice cómo llega el puente:
     - «El puente llega ESCRIBIENDO en …: lo que cobre «Caja 2» entra a eleventa como la caja 3.» Tiene que decir la base real
       (`PDVDATA.FDB`) y **la caja 3**, la de siempre de la caja 2. Si dice otra base u otro número, no se sigue: «Cancelar» (en la
       principal no cambió nada), se regresa la caja 2 con «Cancelar la mudanza» y se avisa.
     - «El puente llega SIN escribir: lo que se cobre en el POS no llega a eleventa hasta que tú lo prendas.» Se sigue.
   - **Si la página viene en «No»,** el puente estaba apagado en la caja 2 (la nota de «La base de la tienda» terminaba con «Allá no
     había puente con eleventa.»): se deja en «No» y se sigue. Llega apagado, como estaba.
   - Qué quiere decir cada caso, [abajo](#cómo-llega-el-puente-con-eleventa).
8. **«eleventa: respaldos y clave»:**
   - El `gbak.exe` de Firebird 2.0 **de esta PC.** Debajo tiene que decir «Es el de Firebird 2.0.…: sirve.» Si la casilla viene vacía
     o dice otra versión, se elige de la lista o con «Buscar…» el de la carpeta `bin` del Firebird 2.0 de la principal. Nunca el de
     2.5.
   - La carpeta de los respaldos, como viene.
   - **La clave de Firebird,** que no se ve al escribirla. Si al dar «Siguiente» pregunta «Sin la clave de Firebird, la caja no lee
     eleventa…» y «¿Seguir sin ella?», es que quedó vacía: «No», y se escribe. Con el puente llegando escribiendo, esa pregunta dice
     también que sin la clave no se le manda nada a eleventa.
9. **«Listo para instalar»** dice «La base de la tienda: se TRAE la de …», con el nombre de la PC de la caja 2 y la fecha y la hora
   del paquete. En eleventa dice «y le escribe cada venta (así llega el puente con la base que se trae).» o «sin escribirle (…)».
   «Instalar».
   - Primero revisa el paquete entero, sin cambiar nada («Revisando el paquete de mudanza antes de cambiar nada (puede tardar un
     minuto)…»). Si en vez de instalar regresa a una página con un mensaje, no cambió nada: dice qué falta (por ejemplo, «Con el
     puente escribiendo hace falta el gbak de Firebird 2.0 de esta PC…»). Se corrige ahí y «Instalar» otra vez.
   - Si el mensaje empieza con «El puente con eleventa de esta PC ya escribe (Eleventa:Escribir en servicio.json)», no se corrige
     ahí: la principal ya le escribe a eleventa con un puente suyo, y traer la base encima mandaría lo de la caja 2 como otra caja o
     a otra base. Ese día no debería pasar (la principal no tiene el servicio). Si pasa: «Cancelar» (no cambió nada) y se avisa. Se
     sigue solo cuando ese puente ya esté apagado en la principal, como dice [el instructivo](#regresar-o-terminar-el-piloto) («Para
     apagar el puente», revisando antes lo pendiente).
   - Si pregunta «Esta PC ya tiene una tienda. ¿Apartarla (no se borra) y traer la de …?»: la principal ya tiene una base del POS.
     Antes de esta mudanza no la tenía, así que solo puede ser de un intento anterior: se fue la luz a medio paso 2, o la base ya se
     había traído, la mudanza se canceló en la caja 2 y se sacó otra vez. Entonces, **«Sí»:** aparta esa base, sin borrarla, y trae
     la del paquete, que es la que está al día. Si no es eso, o no se sabe de dónde salió esa tienda, «No» (viene elegido) y se
     avisa.
10. **Mientras trabaja** dice «Trayendo la base del paquete de mudanza (varios minutos): no quites la USB…» y, después, «Revisando
    que todo conteste y dejando en la USB el aviso para terminar (un par de minutos): no quites la USB…». No se cierra la ventana ni
    se saca la USB.
11. **«Cómo quedó»** empieza con «LA BASE DE … YA ESTÁ EN ESTA PC. FALTA UN PASO: ve a … y corre este instalador (ya viene «Terminar
    la mudanza»); hasta entonces lo que cobre allá no llega aquí ni a eleventa.» Sigue con «La caja de esta PC y el celular se dan de
    alta DESPUÉS: en el alta de esta PC elige «Caja nueva», no «Caja 2».», cómo llegó el puente, los avisos, y si contestan el
    servicio, eleventa y Control Print.
    - Si eleventa o Control Print no contestan (la clave o el código mal escritos), se corrige antes de seguir: el instalador otra
      vez en la principal, con «La base de la tienda» como venga (la base ya está ahí: viene **«La base de la tienda se queda en
      esta PC»**; nunca «Mudar la base de esta PC a otra PC») y con la clave o el código bien escritos. En su última página,
      **«Abrir la caja para terminar» se deja sin marcar** (si viene marcada, se quita): el alta de esta caja va en el paso 4. Si en
      ese momento no se puede, se sigue y se corrige después, pero mientras `http://localhost:5080/api/eleventa` no diga
      `"bien": true`, la caja 2 no cobra con el POS: cobra en su eleventa (como dice
      [«Qué mirar»](#cómo-llega-el-puente-con-eleventa)). Si ya cobró algo con el POS, no se hace el corte de la caja 2 en eleventa
      hasta que `…/api/eleventa/envios` diga `"pendientes": 0`: lo de antes de un corte ya hecho queda «por revisar», para anotarlo a
      mano.
    - Si lo de eleventa dice que el puente está detenido, no es la clave: se sigue con el paso 3 y se avisa (ver
      [«Qué mirar»](#cómo-llega-el-puente-con-eleventa)).
    - Si dice que WebView2 no se pudo instalar (le hace falta internet), la mudanza sigue: solo la caja de la principal no abre
      hasta tenerlo, y su alta (paso 4) espera.
12. **La última página** se llama «La base ya está aquí: falta un paso». «Abrir la caja para terminar» viene sin marcar. **Se deja
    así:** el alta de esta caja va en el paso 4. «Finalizar».
13. Expulsar la USB y regresar con ella a la caja 2. El instalador ya borró de ella la base, y le dejó anotada la dirección de la
    principal para el paso 3. Si no la pudo borrar, «Cómo quedó» lo dijo («OJO: no se pudo quitar del paquete su base (…)»): antes
    de expulsarla, ese archivo se borra a mano, solo ese (lo demás de la carpeta `mudanza` hace falta para el paso 3).

- **Si «Cómo quedó» dice «La base ya está en esta PC, pero no quedó terminado: …»:** no se abre la caja. Se corre el instalador
  otra vez aquí, con la misma USB, «Caja principal» y «Traer la base de otra PC (paquete de mudanza)», para terminar. La base no se
  trae dos veces: solo termina lo que faltó. Si la primera vez ya quedó escrita la configuración del puente, tampoco se vuelve a
  poner: las páginas de Control Print y eleventa vienen como quedaron esa primera vez, como en cualquier actualización (la nota de
  eleventa ya no dice cómo llega el puente: dice cómo está en esta PC), y se dejan así. La caja 2 sigue detenida: no se pierde nada.
  **Pero la principal ya tiene la base** («No canceles la mudanza allá mientras esta PC tenga su base…»): desde aquí la mudanza ya
  no se cancela en la caja 2 sin antes desinstalar la principal con «Borrar también los datos»
  ([abajo](#si-algo-falla-en-la-mudanza), «Regresar…», en su orden). Si la principal no contesta en ese momento, el instalador de la
  caja 2 puede no notarlo, y cancelaría. Si el porqué dice que el servicio «avisa que la base no paso su revision», repetirlo no lo
  arregla: se regresa (también «Regresar…») y se avisa.
  - **Si dice que «no se pudo dejar en la USB el aviso de que ya se trajo»** y la USB sí estaba conectada, la USB quedó de solo
    lectura después del paso 1: se le quita el seguro (si tiene uno al costado) y se repite. Si de plano no deja escribir, también se
    regresa («Regresar…»; al cancelar con esa USB sale lo de «No se pudo borrar el paquete…», abajo) y, si se intenta otra vez,
    desde el paso 1 y con otra USB.
- **Si dice «No se trajo la base: …»:** la principal quedó con el programa, pero sin la base (no se abre su caja), y la caja 2 sigue
  detenida. Se arregla lo que dijo y se repite este paso con la misma USB. **Ojo al repetir:** en «La base de la tienda» ya no viene
  elegida «Traer la base de otra PC (paquete de mudanza)», sino la primera opción, que ahora dice «La base de la tienda se queda en
  esta PC»: hay que elegir «Traer…» a mano. La nota de abajo lo recuerda: «En … hay un paquete de mudanza, el de …: para poner aquí
  esa base, elige «Traer la base de otra PC».» Si el porqué dice que la base «pudo quedar a medio mover», o si ese día ya no se
  puede, [se regresa](#si-algo-falla-en-la-mudanza).
- **Si dice «NO SE TERMINÓ DE INSTALAR: …»:** en la principal no cambió nada (o el programa no quedó). Dice por qué: se arregla y se
  repite este paso.

### 3. En la caja 2: terminar la mudanza

Solo cuando «Cómo quedó» de la principal ya dijo «LA BASE DE … YA ESTÁ EN ESTA PC».

1. Conectar **la USB de la mudanza** y abrir el instalador desde ella. De la USB toma la dirección de la principal, y con ella
   comprueba que el paquete que se trajo allá es este; y si la principal ya no reconociera la llave de esta caja, la USB es la
   prueba de que la base sí se trajo allá.
2. **«Qué es esta PC»:** viene elegida «Otra caja» y lo demás apagado. Su nota dice «La base de esta PC se sacó para mudarla (…).
   En la página que sigue eliges terminar la mudanza o cancelarla.»
3. **«La base de la tienda»:** viene elegida **«Terminar la mudanza: esta PC queda como «Otra caja»»**. Se deja así.
4. **«Dónde está la caja principal»:** viene la IP de la principal, y debajo dice «Es la dirección que trae la USB de la mudanza.
   Contesta: …», con esa IP, el nombre de la tienda y la versión.
   - Si viene vacía: «Buscar en la red», o escribir la IP de la principal y «Probar». Aquí no se puede dejar vacía.
   - Si dice que no contestó, o al dar «Siguiente» pregunta «…contesta, pero: …» o «…no contestó…»: «No». Se revisa la IP, que la
     principal esté prendida y en la misma red, y que allá ya haya terminado el paso 2.
5. **Las impresoras y el lector:** como vienen, que es como estaban.
6. **«Listo para instalar»** dice «La base de la tienda: se TERMINA la mudanza» y, debajo, «(esta PC queda como Otra caja de …).»,
   con la IP de la principal. «Instalar». Mientras trabaja dice «Terminando la mudanza: esta PC queda como «Otra caja» (unos
   minutos)…».
7. **«Cómo quedó»** empieza con «ESTA PC YA ES «OTRA CAJA» DE …». Dice que la base de antes de esta PC quedó apartada (en
   `C:\ProgramData\PapeleriaPos\antes-de-mudar-<fecha>`; no se borró) y una de estas dos cosas:
   - «No pide alta ni PIN: ábrela; dirá «Subiendo N…»; espera a «Conectada a la principal» antes del corte.» Es lo normal.
   - «La principal ya no reconoce la llave de esta caja: al abrirla pedirá darla de alta otra vez; elige la MISMA caja de antes
     (Caja 2), no «Caja nueva».» Entonces, al abrirla: el usuario y el PIN del dueño y, en «¿Qué caja es esta PC (…)?», **«Caja 2»**
     (la de la serie B), aunque al lado diga «hoy la usa «…»: esa PC dejará de poder vender». Si la PC que nombra ahí es la
     principal, allá se eligió «Caja 2» por error: después, la caja de la principal se da de alta otra vez, como «Caja nueva».
8. **La última página** se llama «Esta PC ya es «Otra caja»», con «Abrir la caja para terminar» marcada. «Finalizar», y la caja se
   abre (o se abre después, con «Caja Papelería POS»). Se entra como siempre. Arriba dice «Subiendo N…» si cobró algo mientras
   tanto, y al final **«Conectada a la principal»**. Hasta verlo, no se hace el corte en eleventa.
9. Expulsar la USB.

- **Si «Cómo quedó» dice «NO SE TERMINÓ DE INSTALAR: …» y el porqué termina en «No se cambio nada.»:** en la caja 2 no cambió
  nada, sigue detenida, y este paso se puede repetir. Según lo que diga:
  - «La caja principal (…) no contesta…»: revisar la IP, que la principal esté prendida y en la misma red, y que allá ya haya
    terminado el instalador.
  - «La caja principal todavia no tiene la base: termina primero alla.»: falta el paso 2.
  - «Esa PC tiene OTRA tienda, no la de esta PC.»: esa IP no es la de la principal.
  - «El paquete de mudanza de … todavia trae la base de esta PC y no tiene el aviso de que ya se trajo…»: la USB dice que este
    paquete no se ha traído a la principal; la base que hay allá puede ser la de un intento anterior. Se lleva la USB a la principal
    y se hace ahí el paso 2 con este paquete («Traer la base de otra PC (paquete de mudanza)», elegida a mano si no viene elegida; si
    la base de este paquete ya estaba ahí, no la trae otra vez: solo deja en la USB el aviso que faltaba). Después, este paso otra
    vez. **Pero si además dice «Esa carpeta esta en esta PC, no en la USB…»,** lo que vio no es la USB, sino una copia del paquete en
    el disco de la caja 2 (el instalador se abrió desde una copia), y el aviso lo deja la principal en la USB: primero se repite este
    paso con el instalador de la USB (si el paso 2 ya se hizo, ahí está el aviso y termina). Solo si así también se niega, lo del
    paso 2: esa carpeta se copia a la USB si no se había copiado y, en la principal, con el instalador de la USB, «Traer la base de
    otra PC (paquete de mudanza)» (si ya tenía esa base, solo deja el aviso); después, este paso con ese mismo instalador.
  - «La caja principal (…) no reconoce la llave de esta caja…»: si el paso 2 ya terminó bien, conectar la USB de la mudanza y
    correr el instalador otra vez; si no, primero el paso 2.
  - «La caja se abrio en esta PC mientras se revisaba…»: cerrarla y correr el instalador otra vez.
- **Si «Cómo quedó» empieza con «No se terminó la mudanza: …la caja de esta PC ya apunta a la caja principal…»** (abajo dice «NO SE
  TERMINÓ DE INSTALAR: …», con «Windows no termino de quitar el servicio…» o «No se pudo apartar la base de esta PC…», y la última
  página avisa «Ojo: lo de la mudanza sí cambió»): **el paso 3 ya cambió la caja 2 y se quedó a medias. Ya no se cancela ni se
  regresa,** y la principal no se desinstala con «Borrar también los datos». Se cierra la ventana de Servicios, si está abierta (o
  se reinicia la PC), y se corre el instalador otra vez aquí, con «Terminar la mudanza», hasta que quede. Mientras, la caja del POS
  de esta PC sigue cerrada.
- **Si arriba sí dice «ESTA PC YA ES «OTRA CAJA» DE …» y abajo «NO SE TERMINÓ DE INSTALAR: La mudanza ya se termino…»:** la mudanza
  quedó y lo que falló fue lo de después (actualizar la caja). Se corre el instalador otra vez en la caja 2, sin cambiar nada.

### 4. Las altas: la caja de la principal y el celular

Después del paso 3, nunca antes: así un error en un alta no deja a la caja 2 sin su llave antes de conectarse.

1. **La caja de la principal:** abrir «Caja Papelería POS» en la principal. Pide el alta: el usuario y el PIN del dueño. En «¿Qué
   caja es esta PC (…)?» elegir **«Caja nueva»**, con el nombre «Caja principal» (propone otro: se cambia), y «Dar de alta». **Nunca
   «Caja 2»,** que sale en esa lista con «hoy la usa «…»: esa PC dejará de poder vender»: le quitaría su llave a la caja 2. En la
   principal no se vende con el POS: su caja es para Productos, reportes y Configuración. En Configuración › Cajas se ven las dos,
   cada una con su serie.
   - Si en lugar del alta ofrece crear una «Tienda nueva», la base no está en esa PC: no se llena nada, se cierra y se revisa el
     paso 2.
2. **El celular:** en el mismo Wi-Fi que la principal (no el de invitados), la app › buscar la caja principal (o su IP) › el usuario y
   el PIN del dueño › «Celular de Luis». Sale en Configuración › Cajas; ahí se le quita la llave si se pierde
   ([cómo se conecta](celular-como-caja.md)).

**Sale bien si:** la caja 2 dice arriba «Conectada a la principal»; en Configuración › Cajas están «Caja 2», «Caja principal» y el
celular; y Configuración › Bitácora dice «Se mudó aquí la base de …». Del puente, lo que sigue.

**La USB, al final:** en su carpeta `mudanza` quedan `mudanza.txt` y `traida.txt`, ya sin la base. Si ahí sigue un archivo
`pos-…-mudanza-….db`, se borra a mano ese mismo día: es la base completa de la tienda. Quedándose ahí, el instalador ya no la vuelve a
traer (en la principal, con su caja dada de alta, «Traer la base de otra PC» ya no viene elegida y la nota pide borrarla de la USB),
pero la USB la sigue llevando. La que viajó quedó como un respaldo más en la principal, y la de antes de la caja 2 sigue apartada en
esa PC: ese día no se borra. Lo que se borra de una USB se puede recuperar con un programa para eso: la USB de la mudanza se queda
con el dueño o, antes de prestarla o de usarla para otra cosa, se formatea con formato completo (sin «Formato rápido»). Y si en el
paso 1 el paquete quedó en una carpeta de la caja 2 y no en la USB («OJO: ese paquete quedó en el disco de esta PC…»), el paso 3,
con el instalador de la USB, borra esa copia de la caja 2 (su `mudanza.txt` y su base). Se revisa que en esa carpeta ya no quede un
`pos-…-mudanza-….db`: si no se dejó borrar, solo lo dice el detalle, y se borra a mano (ahí lo puede leer la cuenta de Windows de
todos los días).

### Cómo llega el puente con eleventa

El puente llega a la principal **como estaba en la caja 2:** el instalador no lo prende ni lo apaga. Lo dicen la página de eleventa
(paso 2) y «Cómo quedó».

- **Si llega escribiendo en la base real:** la caja 2 vende con el POS como siempre, desde que termina el paso 3 (con su eleventa
  abierto y su turno del día, como cada mañana). Lo que había quedado pendiente lo manda la principal, sin repetirlo. Antes de lo
  primero que le escribe, el servicio de la principal respalda eleventa con su `gbak`, como cada día: lo que se cobre mientras sale
  con el folio de la caja y se manda después.
  - **Ya no hay «ensayo» contra una copia después.** El ensayo cambia `Base` a una copia, y cambiar la base con el puente
    escribiendo lo detiene («Cambió la base de eleventa…»); reanudarlo ahí dejaría «por revisar» lo que ya se mandó. Lo nuevo de
    ese día (eleventa en `127.0.0.1`, el `gbak` de la principal y de qué caja de eleventa es cada caja) se comprueba con lo que
    sigue, sin cambiar la base.
  - **Qué mirar:** en la principal, en Edge, `http://localhost:5080/api/eleventa` dice `"bien": true`, y
    `http://localhost:5080/api/eleventa/envios` dice `"activo": true`, en `destino` `…PDVDATA.FDB, caja 3` (si se escribió el número
    de la principal, `cajas` con los dos) y `"problema": null`. La primera venta de la caja 2 sale con el folio de eleventa y, en el
    eleventa de la principal, aparece como de la caja 2, con el cajero de quien la cobró; en `…/api/eleventa/envios`, `pendientes`
    baja a 0. Si `bien` dice `false`, `activo` dice `false`, `problema` trae algo, `destino` dice otra caja, o a los pocos minutos la
    primera venta de la caja 2 no aparece en el eleventa de la principal (su reimpresión sigue con el folio de la caja; el chip de
    arriba dice por qué, por ejemplo «Detenido desde el …» o «No se manda nada a eleventa…»), no se vende con el POS (sí en eleventa)
    y se avisa con lo que diga. Lo ya cobrado no se pierde: espera en la bandeja, **siempre que no se haga el corte de la caja 2 en
    eleventa** hasta que `…/api/eleventa/envios` diga `"pendientes": 0` (lo de antes de un corte ya hecho queda «por revisar», para
    anotarlo a mano).
- **Si llega sin escribir:** el POS de la principal solo lee eleventa, y **lo que se cobre en el POS no llega a eleventa hasta que
  el dueño lo prenda** (lo cobrado antes de prenderlo ya no se manda después). La franja de la caja 2 lo dice («Esta caja no le
  manda a eleventa: vende en eleventa. Lo que se cobre aquí no llega allá.») y la caja 2 sigue vendiendo en eleventa. Prenderlo es el
  paso de siempre, [empezar a escribir en la base real](#empezar-a-escribir-en-la-base-real), ahora en la principal (ahí están el
  servicio y su `servicio.json`), cuando el dueño lo decida. Solo en este caso cabe antes un ensayo con las dos PC (el paso 10 del
  [plan B](#plan-b-a-mano)).
- **Si llega apagado** (la página de eleventa venía en «No» y así se dejó): el POS de la principal no lee ni le escribe a eleventa, y
  la caja 2 sigue vendiendo en eleventa, como antes de la mudanza. **Ojo:** así la franja de la caja 2 ya no avisa que no le manda a
  eleventa, y lo que se cobre en el POS no llega allá. Prenderlo después ya no es parte de la mudanza, y es en la principal: el
  instalador otra vez ahí, con eleventa en «Sí» (solo lee); `Cajas` a mano, como en el paso 9 del [plan B](#plan-b-a-mano); y,
  cuando el dueño lo decida, [empezar a escribir](#empezar-a-escribir-en-la-base-real).

**Qué medir ese día en la principal** (lo que faltaba saber): en el Administrador de tareas, la memoria y el procesador de
`PapeleriaPos.Servicio`, de Firebird y de eleventa con las dos cajas trabajando; lo que tarda cada cobro de la caja 2 por su Wi-Fi
(«Cobro con eleventa · … el cajero esperó» en el registro del servicio); y **al cerrar eleventa en la principal**, si su respaldo de
salida detiene el puente (el chip diría «Detenido»): anotar la hora y lo que diga.

**Lo que cambia para quien atiende la caja 2:** nada en la venta. Si se cae la red o se apaga la principal, la franja pasa a «sin
conexión», sigue cobrando con su copia y sube lo cobrado al volver; esos tickets salen con el folio de la caja y llegan a eleventa
después.

**Desde ese día,** lo que esta guía dice del servicio «en la caja 2» (la clave de Firebird, `servicio.json`, juntar los datos,
apagar el puente, restaurar un respaldo) se hace en la principal: ahí viven el servicio, su base, sus registros y sus respaldos. En
la caja 2 queda solo la caja. Y una versión nueva se pone con su instalador en las dos PC, primero en la principal (ahí, en «La base
de la tienda», como viene: «La base de la tienda se queda en esta PC»).

### El turno propio del POS en eleventa

Desde el 2026-11-28 ([por qué](migracion-eleventa.md#el-turno-propio-2026-11-28)): eleventa escribe sus acumulados desde su memoria
y borra del corte lo que el POS sume en su mismo turno. El POS pasa a escribir en **su propia caja de eleventa, en su propio turno**,
y su corte se hace en el POS. Un sábado o domingo, con el dueño, en la principal (ahí está el servicio). Antes de lo primero, que
el respaldo de eleventa del día ya esté hecho.

1. **Elegir la caja.** Una de eleventa que ninguna PC use: en la matriz, la 4, la que ya no usa ninguna PC. No la de un eleventa que se abre: con
   esa, el POS no escribe (lo dice el chip).
2. **Que no quede nada pendiente del modo anterior:** en `http://localhost:5080/api/eleventa/envios`, `"pendientes": 0`. Lo mejor es
   hacerlo sin turno abierto en el POS (después del corte de eleventa de ese día, o antes de abrir en la mañana).
3. **Cerrar el turno viejo de esa caja** (la 4 trae uno abierto desde agosto), en PowerShell, en la carpeta de las herramientas:

   ```
   .\PapeleriaPos.Herramientas.exe cerrar-turno-eleventa --servidor 127.0.0.1 --ruta "C:\...\PDVDATA.FDB" --usuario SYSDBA --caja 4
   ```

   Pide la clave de Firebird sin que se vea (nunca va en la línea). Enseña el turno abierto de esa caja (cuándo se abrió, de quién,
   cuántas ventas tiene) y pide escribir `CERRAR 4`. Si dice que a esa caja «entraron hoy en eleventa», no lo cierra: esa caja la
   está usando un eleventa, y hay que elegir otra. Si dice que no tiene turno abierto, no hay nada que hacer.
4. **`servicio.json`** (`C:\ProgramData\PapeleriaPos\servicio.json`, como administrador), dentro de `"Eleventa"`: `"Caja": 4` y
   `"TurnoPropio": true`. `"Cajas"`, si está, se quita (con turno propio no se usa: todas las cajas del POS escriben como la 4).
   Después, `Restart-Service PapeleriaPos`.
5. **Qué mirar al arrancar:** `…/api/eleventa/envios` dice `"activo": true`, `destino` con `caja 4` y `"problema": null`;
   `…/api/estado` dice `"pilotoEleventa": true` y `"turnoPropioEleventa": true`.
6. **Primer cobro,** en efectivo, en cualquier caja del POS: sale con el folio de eleventa. En eleventa (desde otra caja, en
   «Ventas del día» eligiendo la caja 4, o en el corte de esa caja) aparece el ticket, y la caja 4 tiene un turno nuevo,
   abierto a esa hora. El turno de la caja 1 (el del eleventa de la principal) no cambia: lo que ahí se venda en eleventa ya no
   borra nada del POS.
7. **El corte Z, en el POS** (Ctrl+S › el efectivo contado y el PIN): ya no dice «el corte se hace en eleventa». Con dos cajas del
   POS abiertas, el corte de la primera deja el turno de eleventa abierto (solo anota lo que faltó o sobró); el de la última lo
   cierra. En eleventa, en el historial de cortes de la caja 4, ese turno queda cerrado, con lo vendido por el POS y su
   efectivo al cierre. `…/api/eleventa/envios` vuelve a `"pendientes": 0`.
8. **Al día siguiente,** el primer cobro abre otro turno en la caja 4, solo.

**Si el chip «Eleventa» dice «En eleventa la caja 4 tiene un turno abierto que no es de esta caja…»:** el POS no le está
escribiendo nada a eleventa (sigue vendiendo; lo cobrado espera en la bandeja). O alguien abrió eleventa en esa caja, o quedó un
turno viejo: se cierra eleventa ahí, o el turno con el paso 3, y lo que esperaba entra solo. Si dice «…se usó hace poco…», a esa
caja entró un eleventa en los últimos 7 días: no es una caja libre; se avisa y se elige otra.

**Si dice «En eleventa la caja 4 es la del POS y alguien entró a eleventa ahí…»:** alguien abrió eleventa como esa caja con el
turno del POS abierto, y ese eleventa borraría del turno lo que cobra el POS. El POS deja de escribirle (sigue vendiendo; lo
cobrado espera) y tampoco cierra ese turno. No se quita solo: se cierra eleventa en esa caja, se avisa, y se pasa el POS a otra
caja libre o se regresa (abajo). Con la caja 4, que no es de ninguna PC, no debería pasar.

**Para regresar** (dejar de escribir en eleventa): [apagar el puente](#regresar-o-terminar-el-piloto), sin turno abierto en el POS y
con `"pendientes": 0`. `"Caja": 4` y `"TurnoPropio": true` se quedan como están: con `Escribir` en `false` no cambian nada (el turno
propio solo cuenta con `Escribir` prendido), y si alguien lo vuelve a prender, lo del POS va a la caja 4 y nunca al turno de un
eleventa abierto. Volver al turno compartido (`"TurnoPropio": false` con la caja de una PC) es justo lo que hacía que eleventa
borrara de su corte lo del POS. El turno que el puente haya dejado abierto en la caja 4 se cierra con el paso 3, **pero no el mismo
día en que el puente lo abrió:** al abrirlo, el puente deja esa hora en la caja, como eleventa al entrar, y el comando se niega con
«entraron hoy en eleventa». Aquí ese aviso no quiere decir que la use un eleventa: es el puente. Se cierra al día siguiente.

**Las cajas (la ventana) también se actualizan:** una caja con una versión de antes sigue diciendo «el corte se hace en eleventa» y
no ofrece el corte, aunque el servicio ya lo acepte.

### Si algo falla en la mudanza

Mientras se resuelve, las dos cajas venden en eleventa. Al avisar, se manda lo que dice «Cómo quedó»; abajo dice dónde quedó el
detalle (`C:\ProgramData\PapeleriaPos\instalador`).

- **Se fue la luz, o se cerró la ventana, a medio paso:** se corre otra vez el instalador en esa misma PC, con la misma USB.
  - **En el paso 1** (la caja 2): si «Qué es esta PC» viene con «Otra caja» y lo demás apagado, la base ya se había sacado, pero el
    paquete pudo quedar a medias: se elige «Cancelar la mudanza» y, ya cancelada, se hace otra vez el paso 1. Si viene «Caja
    principal», como siempre, se repite el paso 1 tal cual. Si la luz se fue justo al detener el servicio (quedó deshabilitado), el
    instalador lo nota y lo deja otra vez automático y en marcha antes de seguir (su registro dice «Una corrida anterior se corto
    mientras sacaba la base para la mudanza…»). Solo si aun así dice que «Papeleria POS» está deshabilitado: en Inicio ›
    «Servicios» › «Papeleria POS» › Propiedades, «Tipo de inicio: Automático» e «Iniciar», y el instalador otra vez.
  - **En el paso 2** (la principal): otra vez «Caja principal» y «Traer la base de otra PC (paquete de mudanza)» (se elige a mano si
    no viene elegida). Sigue donde se quedó: si la base ya había quedado puesta, no se trae dos veces. Si la luz se fue justo
    mientras la ponía, al dar «Instalar» pregunta «Esta PC ya tiene una tienda. ¿Apartarla (no se borra) y traer la de …?»:
    **«Sí»** (aparta la que quedó de ese intento y trae otra vez la del paquete). Si dice «El servicio de esta PC no contesta: no se
    sabe qué base tiene…», la luz pudo dejar deshabilitado el servicio de la principal: en Inicio › «Servicios» › «Papeleria POS» ›
    Propiedades, «Tipo de inicio: Automático» e «Iniciar», y el instalador otra vez. Solo si aun así no contesta (o si antes «Cómo
    quedó» ya había dicho que la base «pudo quedar a medio mover»: entonces el servicio no se arranca a mano), se regresa como dice
    abajo.
  - **En el paso 3** (la caja 2): se repite tal cual. Sigue donde se quedó.
- **Cancelar la mudanza,** siempre en la caja 2 y **solo si la principal no tiene la base** (si ya la tiene, antes lo de
  «Regresar…», más abajo). **Con la USB de la mudanza conectada, y el instalador abierto desde ella:** si la base ya se trajo a la
  principal, la USB lo dice, y con ella el instalador sabe a qué PC preguntarle si la base está viva allá. El instalador; en «Qué es
  esta PC» viene «Otra caja» y se deja así; en «La base de la tienda» se elige **«Cancelar la mudanza: esta PC vuelve a tener la
  base»**; lo demás, como viene.
  - **Si al dar «Siguiente» pregunta** «La USB de la mudanza dice que la base de esta PC ya se trajo a la otra PC (…). … ¿Allá ya
    se desinstaló Papelería POS con «Borrar también los datos»?» (o la misma pregunta con «…ya se puso en la otra PC (…), pero allá
    no quedó terminado…»): la principal ya tiene la base. **«No»** (viene elegido), y antes lo de «Regresar…». «Sí», solo cuando
    allá ya se desinstaló así.
  - **Si queda,** «Cómo quedó» dice «SE CANCELÓ LA MUDANZA: esta PC vuelve a trabajar con su base.» La caja 2 queda como estaba, y
    lo que su caja haya cobrado mientras tanto sube solo al abrirla. El paquete de la USB se borra solo; si no pudo (la USB no
    estaba conectada, o el paquete había quedado a medias), «Cómo quedó» pide borrar de ella la carpeta `mudanza`: ese paquete ya
    no sirve.
  - **Si se niega** («NO SE TERMINÓ DE INSTALAR: La base ya esta viva en …: no se cancelo…», o «…La USB de la mudanza dice que la
    base de esta PC ya se trajo a … y esa PC ahora no contesta: no se cancelo…», o «…ya se puso en …, pero no se termino, y esa PC
    ahora no contesta: no se cancelo…»): no cambió nada. La principal tiene la base: lo de «Regresar…», en su orden. **Apagar la
    principal no cuenta:** al prenderla volvería a trabajar con esa base.
  - **Si dice «…No se pudo revisar si la base ya esta viva en otra PC (…): no se cancelo…»** (por ejemplo, «Esta PC no está
    conectada a la red…»): no cambió nada. Se conecta la caja 2 a la red de la tienda (el cable o el Wi-Fi) y se repite.
  - **Si dice «…No se pudo borrar el paquete de mudanza de …: … no se cancelo…»:** la USB no deja escribir. Se le quita el seguro
    (si tiene uno al costado) y se repite. Si de plano no deja, se copia el instalador al escritorio de la caja 2, se quita la USB y
    se cancela desde esa copia; esa USB ya no se lleva a la principal: todavía trae el paquete completo. **Antes de cancelar así, la
    principal no tiene que tener la base:** con la USB así, el paso 2 no le pudo dejar el aviso (`puesta.txt` ni `traida.txt`), y
    sin él este instalador no lo notaría. Si en la principal ya se dio «Instalar» con esta USB, primero el paso 1 de «Regresar…»
    (desinstalarla con «Borrar también los datos»). Esa USB se queda con el dueño: trae la base completa. En cuanto deje escribir,
    se borra su carpeta `mudanza` y, antes de prestarla o de usarla para otra cosa, se formatea con formato completo (sin «Formato
    rápido»); y si nunca deja, se queda guardada con el dueño o se destruye (se rompe la memoria, no solo la carcasa) antes de
    tirarla: aunque no deje escribir, se lee entera.
  - **Si dice «…La caja de esta PC ya apunta a la caja principal (…): la mudanza se empezo a terminar…»:** el paso 3 ya había
    cambiado la caja 2. Ya no se cancela: se repite el paso 3 hasta que quede.
- **El paquete no sirve** (en la principal, la nota de «La base de la tienda» dice que ahí no hay un paquete, que le falta la base o
  que no mide lo que debe; o «Instalar» dice que no pasó su revisión): en la principal no cambió nada. Se cancela la mudanza en la
  caja 2 y se hace otra vez el paso 1. Si dice que lo sacó una versión más nueva, en la principal se abrió otro instalador: se usa
  el mismo de la caja 2. Si dice que la base «se dañó al copiarse (su SHA-256 no cuadra)», la copia de la USB salió mal (se sacó
  sin expulsarla, o la USB falla): el paso 1 se repite, mejor con **otra USB**. La revisión que cuenta es esta, la de la principal,
  que lee la base entera de la USB.
- **Dejarlo para otro día, cuando la principal todavía no tiene la base** (el paso 2 no se hizo, o dijo «No se trajo la base» sin
  lo de «a medio mover»): se cancela la mudanza en la caja 2. Si en la principal ya quedó el POS instalado, sin base, su caja no se
  abre (ofrecería crear una tienda nueva). Si va para otro fin de semana, lo más limpio es desinstalarlo ahí: Configuración ›
  Aplicaciones › «Papelería POS» › Desinstalar, con «Borrar también los datos» (eleventa y Control Print no se tocan).
- **Regresar cuando la principal ya tiene la base, o no se sabe** (el paso 2 dijo «LA BASE DE … YA ESTÁ EN ESTA PC», que no quedó
  terminado o que «pudo quedar a medio mover») **y el paso 3 todavía no cambió nada en la caja 2** (no se ha hecho, o todas las
  veces se detuvo diciendo «…No se cambio nada.»), **en este orden:**
  1. En la principal: Configuración › Aplicaciones › «Papelería POS» › Desinstalar, **con «Borrar también los datos»** (eleventa y
     Control Print no se tocan). Apagarla no basta.
  2. Después, en la caja 2: cancelar la mudanza, con la USB conectada. Si pregunta «…¿Allá ya se desinstaló Papelería POS con
     «Borrar también los datos»?», ahora sí: **«Sí»**. Si se va a intentar otra vez, desde el paso 1.
     - Solo si el paso 2 no había terminado bien, la USB todavía trae la base: entonces, en lugar de cancelar, se puede hacer otra
       vez el paso 2 desde el principio, con esa misma USB solo si deja escribir (si no deja, como cuando dijo «no se pudo dejar en
       la USB el aviso de que ya se trajo», se cancela como dice arriba, en «…No se pudo borrar el paquete…», y si se intenta otra
       vez, desde el paso 1 y con otra USB).

  **Nunca al revés:** quedarían dos PC con la misma base, las dos mandándole a eleventa. El instalador se niega a cancelar si ve la
  base viva en la principal («La base ya esta viva en …: no se cancelo…») y, con la USB conectada, si esta dice que la base ya se
  trajo (o que ya se puso allá, aunque no quedó terminado) y nadie le confirma que allá se desinstaló. Pero si la USB no lo dice
  (no está conectada, o el paso 2 no lo dejó anotado en ella) y en ese momento la principal no contesta por la red, no lo puede
  saber, y cancelaría. Por eso, si la principal tiene la base, aunque haya quedado a medias («…pero no quedó terminado…»), primero
  se desinstala allá.
- **Desde que el paso 3 cambia algo en la caja 2, la base de la tienda vive en la principal:** ahí ya no se desinstala con «Borrar
  también los datos». Se nota en que «Cómo quedó» empieza con «No se terminó la mudanza: …la caja de esta PC ya apunta a la caja
  principal…» o con «ESTA PC YA ES «OTRA CAJA» DE …». Un paso 3 que se quedó a medias se repite hasta que quede; ya no se cancela
  ni se regresa, aunque una corrida de después se detenga diciendo «…No se cambio nada.»
- **Lo que no se hace con la mudanza a medias en la caja 2:** desinstalarla (con «Borrar también los datos» se niega: su caja puede
  tener ventas sin subir), restaurarle un respaldo (`restaurar.ps1` se niega), arrancar a mano su servicio (no arranca mientras esté
  mudada) ni pasar al plan B.
- **Después de terminada,** para dejar de usar el POS: lo de siempre. En la principal, [apagar el
  puente](#regresar-o-terminar-el-piloto) (o desinstalar **sin** «Borrar también los datos»: la base del POS se queda en
  `C:\ProgramData\PapeleriaPos` de la principal; eleventa y Control Print no se tocan), y la caja 2 vende en eleventa. Regresar la
  base a la caja 2 sería otra mudanza, al revés: no se improvisa ese día.

### Plan B: a mano

Los pasos de antes, con PowerShell y el Bloc de notas, como administrador. **Solo si la mudanza con el instalador no se puede usar**
(la página «La base de la tienda» no sale, el paso 1 no logra sacar la base, o la corrida del instalador no tiene `mudanza-en-windows`
en verde) y el dueño decide seguir ese día. Aun así, el instalador tiene que venir de una corrida con `instalador` e
`instalador-en-windows` en verde: el plan B lo usa en la principal y para volver a instalar la caja 2.

- **De principio a fin, nunca como continuación de una mudanza a medias.** Si el instalador ya sacó la base de la caja 2, primero se
  regresa ([arriba](#si-algo-falla-en-la-mudanza)): el plan B empieza con la caja 2 trabajando como antes.
- **Con la caja del POS de la caja 2 cerrada,** desde el paso 2 hasta su alta en el paso 8 (se abre solo para el respaldo del paso
  4, sin vender): mientras, la caja 2 vende en eleventa. El paso 8 borra lo de esa caja: lo que tuviera por subir (ventas ya
  cobradas) y sus tickets en espera se perderían.

1. **Al llegar:** un respaldo de eleventa con su propia función y anotar, en eleventa, el número de cada caja (`CAJAS.ID`: en la matriz
   la caja 2 es la 3; el de la principal lo dice `importar-eleventa` o el `pdventa.ini` de esa PC) y el del cajero del dueño.
2. **La caja 2, sin nada pendiente.** Lo mejor es antes de abrir, con el turno de ayer ya cortado en eleventa. En la caja 2, en Edge,
   `http://localhost:5080/api/eleventa/envios` tiene que decir `"pendientes": 0` y `"porRevisar": 0`
   ([si no](#regresar-o-terminar-el-piloto), paso 1 de «Para apagar el puente»). Si la caja tiene un turno abierto, se deja así.
   **Y la caja del POS, sin nada suyo:** ningún ticket en espera y nada por subir (el chip de arriba). Se cierra, y ya no se vende
   en ella hasta el paso 8.
3. **Apagar el puente de la caja 2** (paso 3 de [«Para apagar el puente»](#regresar-o-terminar-el-piloto)): `Activo` y `Escribir` en
   `false` y `Restart-Service PapeleriaPos`. Desde aquí solo un servicio le escribe a eleventa.
4. **Llevarse la base de la caja 2:** en la caja, Configuración (`/`) › Respaldos › «Respaldar ahora». Copiar a la memoria USB ese
   respaldo (`C:\ProgramData\PapeleriaPos\respaldos\pos-<hoy>-….db`, el más nuevo) y, por si acaso, [los datos del
   piloto](#juntar-los-datos-del-piloto) y `servicio.json`.
5. **Instalar en la principal** con el instalador ([página por página](instalacion.md#página-por-página)):
   - «Qué es esta PC»: **«Caja principal»** (no «La única caja»: no aceptaría a la caja 2 ni al celular). Si avisa que ya contesta
     otra caja principal en la red, es la caja 2: «Sí, es otra tienda» (se quita en el paso 8).
   - «La base de la tienda»: **«Empezar sin base (tienda nueva)»**. Solo aquí: en el plan B la base se pone a mano, en el paso 6.
   - Las impresoras: el ticket por la IP de la POS-8360; **«La impresora que mide la caja», «Ninguna»** (Control Print sigue
     midiendo las colas de esa PC, y el POS le quitaría sus trabajos).
   - Control Print: «Sí», `127.0.0.1` y su código de conexión.
   - eleventa: «Sí», `127.0.0.1`, la base de siempre, **el número de la caja principal en eleventa** y el del cajero del dueño; el
     `gbak.exe` de Firebird 2.0 de esa PC y la clave de Firebird.
   - En la última página («Terminado»), **sin** «Abrir la caja para terminar»: primero la base.
6. **Poner la base de la caja 2 en la principal:** copiar el respaldo del paso 4 a `C:\ProgramData\PapeleriaPos\respaldos` y, en
   PowerShell como administrador:

   ```
   powershell -ExecutionPolicy Bypass -File "C:\Program Files\PapeleriaPos\Servicio\restaurar.ps1" -Respaldo pos-<el del paso 4>.db
   ```

   Al terminar, `http://localhost:5080/api/eleventa` dice `"bien": true` (lee el eleventa de esa PC) y
   `http://localhost:5080/api/eleventa/envios` dice `"activo": false`: todavía no le escribe.
7. **La caja de la principal:** abrir «Caja Papelería POS» en la principal. Pide el alta: el usuario y el PIN del dueño, y **una
   caja nueva** («Caja principal»; anotar su serie). No se vende en ella: es para Productos, reportes y Configuración. En
   Configuración › Cajas se ven las series: la de la caja 2 (la de siempre) y la nueva.
8. **La caja 2, como «Otra caja»:** en la caja 2, Configuración › Aplicaciones › «Papelería POS» › Desinstalar, **con «Borrar también
   los datos»** (su base ya está en la principal y en la USB; lo de eleventa de esa carpeta no se borra). Si «Papelería POS» no sale
   en esa lista, la caja 2 se instaló con los scripts: antes se corre ahí el instalador, sin cambiar nada, y ya sale. El instalador
   otra vez: «Otra caja», «Buscar en la red» (o la IP de la principal), el ticket y el lector como estaban. Al abrirla pide el alta:
   el usuario y el PIN del dueño, **eligiendo la caja 2 que ya existe**, para que siga con su serie y sus folios (aunque al lado diga
   «hoy la usa «…»: esa PC dejará de poder vender»: es esta misma PC).
9. **De qué caja de eleventa es cada una:** en la principal, en `C:\ProgramData\PapeleriaPos\servicio.json` (como administrador),
   dentro de `"Eleventa"`, con las series del paso 7 y los números del paso 1 (`"Caja"` se queda con el de la principal). La
   principal no lleva letra (2026-11-22): su clave es `"Principal"`:

   ```
   "Cajas": { "<serie de la caja 2>": { "Caja": 3 }, "Principal": { "Caja": <el de la principal> } }
   ```

10. **El ensayo, con las dos PC:** [contra una copia](#el-ensayo-contra-una-copia), igual que el de octubre pero con `servicio.json` en
    la principal y `Servidor` en `127.0.0.1`. Qué mirar: una venta de la caja 2 entra a la copia con `CAJA_ID` 3 y en el turno de la
    caja 2; `…/api/eleventa/envios` dice en `destino` las dos cajas (`cajas 1, 3`) y `"problema": null`; y con el eleventa de la
    principal abierto, su corte no cierra el turno de la caja 2.
11. **Escribir en la base real,** cuando el dueño lo decida: [como siempre](#empezar-a-escribir-en-la-base-real), en la principal.
12. **El celular:** como en el [paso 4](#4-las-altas-la-caja-de-la-principal-y-el-celular) de arriba.
13. **Qué medir ese día en la principal:** lo mismo de arriba.

**Para regresar del plan B:** en la principal, [apagar el puente](#regresar-o-terminar-el-piloto) (o desinstalar: eleventa y Control
Print no se tocan). La caja 2 vende en eleventa. La base del POS queda en `C:\ProgramData\PapeleriaPos` de la principal.

## Actualizar la caja 2 del piloto

Un arreglo para la caja 2 se pone con el paquete nuevo y `actualizar.ps1`, sin perder su base ni la configuración del puente
([cómo funciona](arquitectura.md#actualizaciones)). **Con el instalador** nuevo es lo mismo: usa `actualizar.ps1`, sus páginas
empiezan con lo que tiene la caja 2 y, si no se cambia nada, su `servicio.json` y su `caja.json` no se tocan
([cómo](instalacion.md#volver-a-correrlo-actualizar-o-cambiar-respuestas)), y con la misma cola no vuelve a prender «Conservar documentos
impresos»: la que se apagó después del ensayo se queda apagada. En la página de eleventa, déjalo como viene: si el
puente quedó apagado después del ensayo o de «Regresar», viene en «No» y así se queda (el instalador nunca lo vuelve a prender
por su cuenta). A mano, como sigue. **Solo un fin de semana y con el dueño.** La caja 2 deja de vender unos minutos: se hace en
un rato tranquilo y, mientras, se cobra en el eleventa que sigue abierto en esa caja.

- **Antes, el paquete:** en GitHub, Actions › «Instalador de prueba» › «Run workflow» con `main` (cerca de una hora: antes
  corre todas las pruebas). La corrida deja el artefacto `PapeleriaPos-Actualizacion-1.0.<número>`: un zip con
  `actualizar.ps1`, `servicio\` y `caja\`. Se lleva a la caja 2 en una memoria USB (o se baja ahí) y se descomprime en
  `C:\PapeleriaPos-paquete` (si ya hay una de antes, primero se borra esa carpeta).
- **En la caja 2:**
  1. En la caja: cobrar o dejar en espera la venta, salir y cerrar la ventana; los tickets en espera se guardan. Si se
     olvida, el script lo pide y espera a que se cierre. Si la caja no responde, con C la cierra a la fuerza: lo último que
     se escaneó en la venta que se atendía puede no regresar.
  2. Inicio › escribir «PowerShell» › «Ejecutar como administrador», y ahí:

     ```
     cd C:\PapeleriaPos-paquete
     powershell -ExecutionPolicy Bypass -File .\actualizar.ps1
     ```

  3. Dice la versión que hay y la que pone, respalda, cambia y espera a que el servicio conteste: unos minutos. No cerrar la
     ventana mientras tanto. Al final, si falta, abre en el firewall el puerto cifrado (5082) para la red local: lo dice una vez
     («Firewall: se abrio el 5082…»).
- **Sale bien si** dice «Actualizado de 1.0.x a 1.0.y» y «Ya se puede abrir la caja» (la primera vez, después, «Firewall: se abrio el
  5082…»). Después, en la caja:
  - entrar con la ficha y el PIN: Configuración › Acerca de dice la versión nueva, y regresan los tickets en espera;
  - con el puente prendido, la primera venta sale con el folio de eleventa (si la caja principal contesta) y arriba no hay avisos
    nuevos del puente: su configuración sigue. Con el puente apagado no se vende: la franja dice «Esta caja no le manda a eleventa».
- **Si dice «AVISO: no se pudo abrir en el firewall el puerto cifrado (5082)»:** la caja quedó actualizada y vende, pero las otras
  cajas y los celulares siguen sin cifrar (su franja lo dice) hasta abrirlo. Copiar en PowerShell como administrador la línea de
  `netsh` que da el aviso; si la PC tiene otro firewall (el de un antivirus), abrir ahí el TCP 5082 para la red local. Correr
  `actualizar.ps1` otra vez también lo intenta. Hay 7 días desde que se actualizó la caja principal: después, al equipo que no entró
  por la red cifrada se le quita y se da de alta otra vez.
- **Si dice que se regresó a la versión de antes:** la caja 2 quedó como estaba, con su base, y se sigue vendiendo. El arreglo
  no quedó: se trae `actualizar.log` (al final dice dónde está) para revisarlo entre semana.
- **Si dice que se abrió la caja o que algo tiene abierta una carpeta del programa** y regresó a la de antes: no se perdió nada. Antes de
  detener el servicio revisa la carpeta de la caja y, si está ocupada, espera hasta 30 s; el mensaje dice qué carpeta era y, si lo sabe,
  qué programa la tiene. Cerrar
  la caja, y las ventanas del Explorador, de Word o de PowerShell paradas en `C:\Program Files\PapeleriaPos`, y correr `actualizar.ps1` otra vez.
- **Si se cortó a la mitad** (se fue la luz, se cerró la ventana): correr `actualizar.ps1` otra vez con el mismo paquete, **sin
  `-Forzar`**: termina o regresa sola ([cómo](instalacion.md#si-algo-sale-mal)). Con un paquete anterior al #323, el servicio
  podía quedar deshabilitado: se regresa a mano como en el punto que sigue.
- **Si dice que no pudo regresar solo:** no vender en la caja 2 (sí en eleventa). Correr `actualizar.ps1` otra vez con el mismo
  paquete vuelve a intentar la vuelta atrás con el mismo respaldo y después actualiza; solo si ese respaldo ya no está termina
  con 2 («NO VENDAS EN ESTA CAJA») sin cambiar nada. Si no se pudo, avisar. (Si lo que dice es que regresar perdería ventas,
  no se pone nada a mano: se avisa a soporte.) Lo de antes está completo en la
  carpeta del respaldo que dice (`C:\ProgramData\PapeleriaPos\actualizaciones\<fecha>-<versión>`). Para regresarlo a mano,
  en PowerShell como administrador: `Stop-Service PapeleriaPos`; copiar lo de `base\` a `C:\ProgramData\PapeleriaPos`
  (antes, borrar ahí `pos.db-wal` y `pos.db-shm` si `base\` no los trae), `servicio\` a `C:\Program Files\PapeleriaPos\Servicio`
  y `caja\` a `C:\Program Files\PapeleriaPos\Caja`; y al final `Set-Service PapeleriaPos -StartupType Automatic` y
  `Start-Service PapeleriaPos`.
- **Lo que no cambia:** la base (`C:\ProgramData\PapeleriaPos\pos.db`), la configuración de esa PC con el puente
  (`servicio.json`, en la misma carpeta), la clave de eleventa y el código de Control Print (van solo en variables de entorno
  del servicio) y lo de la caja (su alta, su copia y los tickets en espera, en el perfil de la cuenta de Windows que la usa,
  `%LocalAppData%\PapeleriaPos\Caja`, o en `C:\ProgramData\PapeleriaPos\Caja` si todavía no se abre desde ella).
- **Otras veces:** con la misma versión no cambia nada (si falta el 5082 en el firewall, lo abre); si el servicio está habilitado y
  detenido, lo arranca, y si no contesta
  dice «NO VENDAS EN ESTA CAJA» (#347). Una anterior solo la pone con `-Forzar`. La primera vez, sin el
  servicio en esa PC, se instala con `servicio\instalar-servicio.ps1` y `caja\instalar-caja.ps1` del mismo paquete.

## Actualizar desde el POS (Configuración › Actualización)

Desde el #323, la caja solo ofrece instaladores de este repositorio armados a mano o por una etiqueta `prueba-*`, y en la tienda
solo de `main`: ya no aparecen los de los PR.

**Solo un fin de semana y con el dueño.** La primera vez que se usó en la tienda (2026-11-30, caja principal, de la 1.0.97 a la 1.0.101)
el instalador regresó solo a la 1.0.97: «no se pudieron poner los programas nuevos (El proceso no puede obtener acceso al archivo…)». La
caja abría el instalador con la carpeta de la caja como su carpeta actual, y mientras el instalador vivía Windows no dejaba cambiarle el
nombre. Desde el arreglo:

- la caja abre el instalador en la carpeta donde lo bajó, y Word y Edge en la temporal;
- el instalador abierto desde la carpeta del programa (por una caja de antes) avisa y no empieza: «Cierra la caja y abre el instalador
  desde el Explorador de archivos»;
- `actualizar.ps1` revisa que la carpeta de la caja se deje mover **antes** de detener el servicio (si está ocupada espera hasta 30 s); si
  no, no cambia nada, y el instalador dice qué carpeta, qué programa la tiene (si lo sabe) y qué hacer.

El arreglo está en la caja que abre el instalador. Una caja de antes (la 1.0.101, por ejemplo) lo vuelve a abrir mal. Por eso:

0. **La primera vez, desde el Explorador de archivos:** con la caja cerrada, correr el instalador de `main` posterior al arreglo
   (bajado de GitHub en esa PC o en una memoria USB). Termina con la versión nueva.
1. **Antes del paso 0, a propósito, desde la caja de antes:** Configuración › Actualización con esa caja vieja. El instalador debe decir que
   se abrió desde la caja, que no se cambió nada y que se abra desde el Explorador. Anota el texto exacto. La caja se cierra sola al abrir
   el instalador y nadie la vuelve a abrir: anota si quedó cerrada y **vuelve a abrir la caja a mano** antes de seguir.
2. **Ya con la versión nueva, desde el POS:** Configuración › Actualización busca, baja el instalador de la siguiente versión y lo abre con
   sus páginas. Revisa que digan lo de esta PC y sigue hasta «Instalar». La caja se cierra sola (con sus avisos si queda algo por mandar o
   imprimir).
   - **Sale bien si** termina con la versión nueva y vuelve a abrir la caja: Configuración › Acerca de dice la versión nueva y regresan
     los tickets en espera.
   - Abre `actualizar.log` de esa actualización (`C:\ProgramData\PapeleriaPos\actualizaciones\<fecha>-<versión>`) y anota si dice «esta
     ocupada: se espera…» y cuánto tardó en seguir. Así se sabe si la caja tarda en soltar su carpeta al cerrarse.
   - **Si no se actualiza:** no se perdió nada. La pantalla del instalador debe decir qué carpeta, qué programa la tiene (o que no se
     sabe) y qué hacer: anótalo tal cual. Cierra lo que diga (Word, una ventana del Explorador o de PowerShell en esa carpeta) y vuelve a
     correr el instalador **desde el Explorador de archivos** con la caja cerrada (el que bajó la caja está en `%TEMP%\PapeleriaPos-Prueba`:
     se escribe así en la barra del Explorador). Si no pasó de la revisión de la carpeta, el mensaje completo está en
     `C:\ProgramData\PapeleriaPos\actualizaciones\no-se-actualizo.log`; si ya había empezado, en el `actualizar.log` de esa actualización.
     Se trae el que sea para revisarlo entre semana.
3. **Con Word abierto:** la siguiente vez, antes de actualizar desde el POS, abre Word con «Juntar imágenes» (después del paso 0) y déjalo
   abierto. Debe actualizar igual: Word ya no se queda con la carpeta de la caja.
4. **Trámites:** en el panel de trámites, «Abrir en el navegador» debe seguir abriendo la página en Edge (ahora Edge se abre en la carpeta temporal).

**Lo que falta (para después):**

- Con la actualización en silencio (`/SILENT`, la que no enseña páginas), el aviso de «se abrió desde la caja» solo queda en el registro
  del instalador: en la pantalla no se ve nada.
- Si la revisión de la carpeta le cambia el nombre a la de la caja y después no la puede regresar, la siguiente corrida la recupera
  (Limpiar-Restos). Pero en una «Otra caja» sin servicio, el instalador podría verla como no instalada y ponerla desde cero.
- Solo se revisa la carpeta de la caja, no la del servicio.
- Una carpeta actual escrita en nombre corto (8.3, `PROGRA~1`) no se reconoce como la del programa.
- El límite de 10 s para saber quién tiene la carpeta no corta una sola lectura lenta de los módulos de un proceso.
- Pruebas que faltan:
  - el instalador con páginas abierto por una caja de antes, con el permiso de administrador;
  - un error que no es de carpeta ocupada sale sin esperar;
  - falla el segundo movimiento de `Reemplazar-Carpeta` (`.nuevo` a su lugar);
  - falla el regreso en la revisión de la carpeta;
  - el límite de 10 s.

## Cargar los mínimos y los departamentos nuevos

Desde el 2026-11-07 la caja 2 manda en los mínimos, los máximos y los departamentos ([la decisión](plan.md#2026-11-07-en-el-piloto-la-base-de-aquí-manda-en-los-mínimos-los-departamentos-y-la-unidad)):
así se cargan los del análisis. **Un fin de semana, con el dueño,** con la caja 2 ya actualizada a la versión que lo trae
([actualizar](#actualizar-la-caja-2-del-piloto)). Unos 10 minutos; la caja deja de vender solo mientras se aplica.

1. En la caja 2, Productos (F3) › «Productos en Excel» › «Importar de Excel…» y elegir el archivo que se le mandó al dueño.
2. **Revisar la vista previa.** Arriba dice, una vez, que en el piloto solo se toman el mínimo, el máximo, el departamento y la
   marca de lo que ya está aquí; lo demás del archivo se ignora. Debajo:
   - «Se dan de alta los departamentos …»: los del reparto nuevo;
   - en «Cambian», cada producto solo con «Departamento», «Mínimo» y «Máximo» (y «Marca», si el archivo la trae). Si uno dice
     «Precio», «Nombre» o «Se vende», no seguir: avisar;
   - «Ignorados»: un código que aquí no tiene nadie sale como producto nuevo que no se da de alta (se da de alta en eleventa).
     Unos pocos está bien; muchos, avisar;
   - si sale «Cambiaron después de exportar este Excel», es lo esperado con el archivo del análisis: no lo exportó esta caja, o la
     lectura cambió algo de esos productos después. Revisar que lo que haría sea lo mismo de arriba y elegir «Aplicarlos de todos
     modos».
3. **Ctrl+Enter** (o «Aplicar»). Sale «Listo: cambió … productos». Lo completo queda en Configuración › Bitácora, «Lo que cambió».
4. **Después de la siguiente lectura** (unos 5 minutos; el chip de eleventa dice la hora de la última):
   - un producto del archivo, en F3, sigue con su departamento, su mínimo y su máximo nuevos: la lectura ya no los cambia;
   - Productos › Departamentos tiene los nuevos con sus productos, y los de eleventa que quedaron con 0 productos activos se pueden
     desactivar (no pide a cuál pasar nada);
   - Inventario › Bajos en inventario lista lo que está en su mínimo nuevo o debajo, y el sugerido de compra pide lo mismo: lo
     urgente es lo que está en su mínimo o debajo, hasta su máximo por lo menos;
   - en eleventa no cambia nada: sus departamentos y sus mínimos siguen como estaban, y las ventas de la caja 2 le llegan con el
     departamento de allá.
5. **Si algo no quedó bien:** se corrige en F3, o se vuelve a importar un archivo con lo de antes (el de «Lo que cambió», en Excel).

## Restaurar un respaldo

Regresa la base de la caja principal a como estaba en uno de sus respaldos, como «Restaurar» en eleventa: después de un
apagón que la dañó ([abajo](#si-la-base-se-daña)) o si algo salió muy mal. Lo hace el dueño (o quien tenga «Configuración de
la tienda»), con su PIN otra vez ([cómo funciona](arquitectura.md#respaldos)). En el piloto, la caja 2 tiene su propio
servicio y su propia base: se restaura en ella y eleventa no se toca.

- **Qué se pierde:** todo lo que se vendió o se cambió después de ese respaldo: ventas, cortes, entradas y salidas, precios,
  inventario, clientes y usuarios. Los tickets que ya salieron siguen en papel, y en el corte de los turnos que estaban
  abiertos ese efectivo sale como sobrante. La base de ahora no se borra: queda completa en
  `C:\ProgramData\PapeleriaPos\antes-de-restaurar-<fecha>`, por si hay que rescatar algo (cuando ya no haga falta, se borra a
  mano).
- **Los respaldos que hay:** uno al prender la caja principal cada día (diario), uno con cada corte Z (en el piloto, al tomar el corte de eleventa), los de «Respaldar
  ahora» y el que hace la caja principal al volver con un respaldo restaurado («Al restaurar»), de los últimos 30 días, en
  `C:\ProgramData\PapeleriaPos\respaldos`.
- **Pasos:**
  1. En cualquier caja, entrar con la ficha y el PIN y abrir Configuración (`/`) › Respaldos › «Restaurar un respaldo» ›
     «Elegir respaldo…».
  2. La lista dice cuándo es cada uno, con su nombre (`pos-….db`), de qué es (diario, corte Z o «Respaldar ahora») y cuánto mide; el
     más reciente arriba. Si la base se dañó, uno dice «el de antes del apagón».
  3. «Restaurar este» (Tab y Enter, o con el ratón), leer lo que dice, escribir tu PIN y Enter. Primero dice «Revisando el
     respaldo…»: la caja principal lo revisa completo (con una base grande, unos segundos). Si no cabe en el disco, no pasa la
     revisión o lo hizo una versión más nueva del programa, lo dice y no se hace nada.
  4. La caja principal se reinicia sola: tarda unos segundos, a veces un par de minutos. Mientras, todas las cajas venden
     sin conexión, con la franja ámbar. La pantalla espera y al final dice «Se restauró el respaldo del …» y dónde quedó la
     base de antes (o, si no se pudo, por qué; la base se queda como estaba). Si dice «La caja principal ya volvió, pero no
     contestó cómo quedó la restauración», quien la pidió (o esta caja) se dio de alta después del respaldo: salir y entrar
     con otro usuario (o dar de alta la caja otra vez).
- **Después, en las cajas, solo:** cada caja nota la base nueva y baja su copia completa en su siguiente latido. Lo que vendió
  sin conexión sube a la base restaurada, una sola vez, en su turno; si su turno se abrió después del respaldo, se vuelve a dar
  de alta con el mismo número. Sus folios siguen después del último que imprimió: no se repiten (lo dice antes de volver a
  cobrar en línea).
- **Si una caja dice «Se restauró un respaldo de antes del turno de las …»:** en el respaldo sigue abierto el turno de antes de
  esa caja (su corte Z fue después del respaldo). Hacer otra vez el corte Z de ese turno, con lo que se contó en su corte (en el
  piloto no hace falta: lo cierra solo la lectura del corte de eleventa, en unos minutos). Después, el turno de la caja se da
  de alta solo y sube lo que se cobró en él; hasta entonces, no cobrar en el turno de antes.
- **Lo que queda «con error» en una caja:** lo que usa algo que se dio de alta después del respaldo (un producto, un cliente,
  un usuario o una caja nueva) no puede subir; la franja lo dice y se revisa con el encargado.
- **Revisar:** en «Ventas del día» ya no está lo de después del respaldo, y la bitácora dice «Restauró el respaldo del …» con
  quién lo pidió.
- **En el piloto (la caja 2):** lo que la caja 2 ya había mandado a eleventa no se manda otra vez: antes de mandarlo, se busca
  allá. Lo que se anotó a mano en eleventa después del respaldo vuelve a salir «por revisar»: revisarlo en eleventa antes de
  anotarlo otra vez.
- **Si no vuelve en unos minutos:** en la caja principal, Inicio › «Servicios» › «Papeleria POS» tiene que decir «En
  ejecución»; si no, «Iniciar». Si no arranca, el script de [abajo](#si-la-base-se-daña).
- **En la caja del navegador** (desarrollo, sin servicio de Windows) no se reinicia sola: la pantalla lo dice, y se restaura al
  volver a abrirla. Mientras, «Cancelar la restauración».

## Si la base se daña

En la tienda no hay no-break: un apagón a media escritura puede dañar la base de la caja principal. Al volver la luz, el
servicio la revisa (la revisión rápida de SQLite) y, si no pasa:
- la franja de las cajas dice «La base no pasó la revisión después de apagarse de golpe: avisa al dueño, hay que restaurar el
  respaldo de antes del apagón (pos-….db) en Configuración › Respaldos»;
- se sigue vendiendo, y la caja principal deja de hacer respaldos: saldrían dañados, y con los días la limpieza borraría los
  buenos.

**Qué hace el dueño:**
1. Restaurar el respaldo que dice la franja, como en [Restaurar un respaldo](#restaurar-un-respaldo): en la lista es el que
   dice «el de antes del apagón». Lo que se vendió desde ese respaldo hasta ahora se pierde de la base (los tickets impresos
   siguen): si se quiere, anotarlo aparte antes.
2. Al volver la caja principal, la franja ya no dice nada: la base restaurada pasó la revisión y los respaldos siguen solos.

**Si la dañada es la de la caja (`caja-local.db`):** al abrir, la caja la aparta sola como `caja-local.danada-FECHA.db`, sigue con una
nueva, rescata lo que se pueda leer de lo que faltaba por subir y la franja dice cuánto. La copia se vuelve a bajar sola. Hay que
avisar al dueño y guardar el archivo apartado: ahí sigue lo que no se pudo leer. Si algo no se pudo leer, la franja lo sigue diciendo al
volver a abrir, hasta que quien tiene «Configuración de la tienda» oprime «Ya lo revisé» en el chip «Eleventa». Si la caja se cerró a la
fuerza a medio rescate, se retoma al abrir. Después de un apagón, o de que la caja se cierre mal, se revisa al abrir.

**Si la franja dice «No se pudo revisar la base»:** no es que esté dañada. Mirar si el disco de esa PC está lleno o si otro programa la
tiene abierta; no hace falta restaurar. Se revisa otra vez la siguiente vez que no se detenga bien.

**Si la franja dice que el respaldo no sale o que la copia no pasó la revisión:** lo mismo en Configuración › Respaldos, con el
detalle. Se reintenta cada hora y el aviso se quita solo cuando sale uno. Si dice que la base puede estar dañada, no se borra ningún
respaldo mientras tanto: restaurar el más reciente que pase la revisión (lo que se vendió desde entonces se pierde de la base).

**Si ni siquiera arranca el servicio** (todas las cajas siguen sin conexión, también la de la caja principal, y en
Inicio › «Servicios» «Papeleria POS» no se queda «En ejecución»):
- **Primero el disco:** en el Explorador, cuánto queda libre en `C:`. Con el disco lleno, el servicio no puede abrir la base aunque esté
  sana: basta con liberar espacio (llevar a una USB respaldos viejos o `C:\ProgramData\PapeleriaPos\actualizaciones`). Windows lo vuelve
  a intentar cada minuto y arranca solo, sin perder nada; **no restaurar**. El Visor de eventos (Aplicación) dice «libera espacio».
- **Si hay espacio,** la base está tan dañada que no se puede abrir. Las cajas siguen vendiendo con su copia. En la caja principal:
1. Inicio › escribir «PowerShell» › «Ejecutar como administrador», y ahí:

   ```
   powershell -ExecutionPolicy Bypass -File "C:\Program Files\PapeleriaPos\Servicio\restaurar.ps1"
   ```

2. Enseña los respaldos, el más reciente primero (si la base tenía el aviso, dice cuál es el de antes del apagón): escribir su
   número y Enter, leer lo que se pierde y escribir SI.
3. Revisa que quepa en el disco (si no, lo dice y no hace nada: liberar espacio y correrlo otra vez). Detiene el servicio,
   aparta la base dañada (con su -wal, su -shm y sus marcas) en `C:\ProgramData\PapeleriaPos\antes-de-restaurar-<fecha>` sin
   borrarla, pone el respaldo, arranca el servicio y espera a que conteste. Al arrancar, el servicio revisa la base restaurada
   (y que el respaldo no sea de una versión más nueva del programa).
- **Sale bien si** termina con «Se restauro el respaldo …». Las cajas se ponen al día solas, como al restaurar desde la
  pantalla.
- **Si dice que el respaldo tampoco pasó la revisión,** correrlo otra vez y elegir el de antes. **Si dice «La base de antes
  regreso a su lugar»,** no pudo apartarla o poner el respaldo (un archivo ocupado, el disco lleno): todo quedó como estaba y el
  servicio también; correrlo otra vez. **Si dice que no pudo** y que la base de antes está en su carpeta, lo que pasó está en
  `restaurar.log`, junto a ella; para regresarla a mano, moverla (no copiarla).
- **Si los respaldos están en otra carpeta** (una USB): `restaurar.ps1 -Carpeta E:\respaldos`.

**Si una caja dice «La caja principal amaneció sin tienda»** (2026-10-31): el servicio arrancó con una base vacía, no con la de la
tienda (`pos.db` se movió, se borró o se cambió, por ejemplo al actualizar). La caja no ofrece crear otra tienda ni cambia su alta:
espera a que regrese la de siempre. Con la base vacía nadie puede entrar a la Configuración, así que no se restaura desde la caja: en la
caja principal, regresar `C:\ProgramData\PapeleriaPos\pos.db` (si se movió) o restaurar su respaldo con `restaurar.ps1`, como
arriba. Después, «Reintentar» en la caja. Una caja de otra PC dice «La caja principal no tiene tienda…», porque desde ahí no se sabe
si la caja principal se instaló otra vez a propósito: si fue así, se termina su instalación y después se da de alta esa caja otra vez;
si no, es lo mismo de arriba.

## Varias impresoras y Control Print en la caja principal

> **Control Print se desinstaló el 2026-11-30** (el dueño): lo de esta sección que lo lee o lo compara (sus costos, su cola, la cola
> «ControlPrint Lab POS») queda como historia. Lo de las impresoras sin Control Print (sus IP, sus contadores, la L5590) sigue valiendo
> ([transición](impresion.md#transición)).

Preparado el 2026-11-03 ([varias impresoras](impresion.md#varias-impresoras) y [reemplazar a Control
Print](impresion.md#reemplazar-a-control-print-en-la-caja-principal)). **En la caja principal no se instala ni se cambia nada** sin el
visto bueno del dueño: ahí solo se mira y se anota. Las lecturas por la red solo leen (GET de SNMP y la página de estado); se corren con
las herramientas de siempre (el `.exe` de «Herramientas para la tienda» en la caja 2, o `dotnet run` desde la PC de desarrollo). **El
`.exe` que ya está en la caja 2 no trae `diagnosticar-impresoras` ni `analizar-control-print`:** antes del fin de semana se arma otra
vez con esta rama ([cómo](impresion.md#en-la-caja-2)) y se lleva el nuevo. Lo que dejan son datos de la tienda (series, IP): no van al
repositorio.

**1. Las tres impresoras (30 min)**

1. De cada impresora de inyección (las dos WF-6590 y la L5590): su IP (la hoja de estado de red o su panel), si es fija (si el módem se
   la cambia, en el bloque de esa impresora de la Configuración sale en rojo «contesta otra impresora» y deja de leerla hasta corregir
   la IP; con Telegram en pausa no llega otro aviso) y su serie (la etiqueta). Con el dueño: cuál es la 1 (la que el POS ya lee en la caja 2: su IP está en Configuración › Impresoras e impresiones de la
   caja 2), cuál la 2 y cuál la 3, y cómo se les dice («WF-6590 de la entrada»).
2. Leerlas, solo leyendo:

   ```
   dotnet run --project src/PapeleriaPos.Herramientas -- diagnosticar-impresoras --ip <IP de una WF-6590> --ip <IP de la otra> --ip <IP de la L5590>
   ```

   (en la caja 2: `PapeleriaPos.Herramientas.exe diagnosticar-impresoras --ip …`). Deja `impresoras.md` en
   `~/.cache/impresoras-diagnostico/<fecha>/` (en Windows, `Documentos\TPV\impresoras-diagnostico`). **Anotar** de cada una: el modelo
   que dice ser, si da sus niveles, su contador, su serie, si el estado Epson «st» contesta (y si sus contadores de color y B/N suman
   el total) y si su página tiene la barra de la caja de mantenimiento. Las dos WF-6590 tienen que salir como la de Control Print.
3. **La L5590, lo que está por verificar:**
   - **Su caja de mantenimiento (la tiene: la C9344).** Epson no dice cuántas caras dura, y sin ese número no se cobra. Anotar:
     - si el diagnóstico de arriba dio la barra de su caja (entonces el POS ve su nivel y saca solo cuántas caras dura, como en la
       WF-6590);
     - qué dicen de la caja su panel y la utilidad de Epson en Windows (el estado de la impresora), y si es un número (un porcentaje) o
       solo un dibujo o un aviso;
     - si la caja puesta es con la que vino la impresora o ya se cambió alguna vez (y cuándo).

     Cuántas caras dura, sin inventarlo:
     - **Si la caja es la que traía la impresora** (nunca se ha cambiado): el contador de caras de la impresora de hoy se acerca a lo que
       dura una caja, un poco de menos porque todavía no se llena. Una sola lectura, sin esperar: el contador está en la Configuración, en
       el renglón «Leída a las … · contador N caras» de la L5590. El día que se cambie, el contador de ese día es lo que duró la caja
       entera, y se corrige.
     - **Si el panel o la utilidad dan un porcentaje:** anotar el porcentaje y el contador, y otra vez cuando haya subido al menos 5
       puntos: caras por caja = las caras entre las dos lecturas ÷ los puntos que subió × 100 (ejemplo inventado: 4,000 caras en
       8 puntos → 50,000 caras).
     - **Sin porcentaje y ya cambiada:** con la que sigue, el contador el día que se pone y el día que la impresora pide cambiarla.

     En el POS va en Configuración › Impresoras e impresiones › Costos, en el renglón «Caja de mantenimiento» de la L5590: su precio y
     cuántas caras dura (los dos, y Enter). Solo cuenta cuando ya están los precios de sus botellas. Un precio de $0.00 con caras deja a
     toda la L5590 cobrando como una WF-6590 («le falta un precio») hasta que se escribe el precio.
   - **Sus niveles y su contador por SNMP:** ya se vieron (el dueño, 2026-12-09: números en los suministros 1 a 4, el contador sube 1
     con una hoja de prueba); no hay que volver a verificarlos.
   - **Lo que cuestan sus botellas T544** (lo que paga el dueño), para escribirlo en Configuración › Impresoras e impresiones › Costos:
     mientras falten, lo que salga de la L5590 se cobra como en una WF-6590.
4. **Las colas de cada PC que imprime** (en cada una, en PowerShell, solo leer; en la caja principal solo con el visto bueno del
   dueño, y sin cambiar nada):

   ```
   Get-Printer | Format-Table Name,DriverName,PortName,Shared,KeepPrintedJobs
   Get-PrinterPort | Format-Table Name,PrinterHostAddress,Description
   Get-CimInstance Win32_Printer | Format-Table Name,RawOnly
   ```

   Anotar qué cola va a qué impresora (por la IP de su puerto; el puerto EpsonNet Print no siempre la dice). De la cola de la L5590: su
   driver («EPSON L5590 Series»), si `RawOnly` es `False` (Windows guarda el trabajo en EMF: se puede medir) y si conserva los
   documentos impresos.
5. **Medir lo que imprime la L5590** (con el visto bueno del dueño, en la caja 2). El agente del POS **no** solo lee la cola: borra de
   ella cada trabajo que ya midió (por eso la cola conserva los documentos). Solo hojas de prueba:
   1. En la Configuración de la caja 2, «Agregar una impresora»: la L5590, con su IP. Sale con su número (la 2 si la caja 2 tenía una).
   2. **En la caja 2, Configuración › Impresoras e impresiones › «Colas de esta PC»** (con la caja abierta, sin el Bloc de notas):
      - Con ↑ y ↓, la cola de la L5590. En «Es la impresora», el número que dio la Configuración (la 2, por ejemplo). La de los
        trámites no se toca: sigue siendo la de antes.
      - **«Activar «Conservar documentos impresos»»:** → en la cola abre su detalle, y ahí está el botón. Si Windows no lo deja con los
        derechos de la caja, sale «Hacerlo como administrador de Windows»: **el dueño escribe su contraseña de Windows en la ventana de Windows**. Ninguna sesión la pide
        ni la escribe, y no se guarda en ningún lado. Sin la contraseña, se cancela y no cambia nada.
      - **«Guardar las colas de esta PC».** Si la cola ya tenía documentos impresos, antes dice qué les pasa (los de las últimas 24
        horas llegan a F2): Enter guarda.
      - **Debe decir** «Guardado: la caja ya vigila estas colas, sin cerrarla.». La caja no se cierra.
   3. **Solo si «Colas de esta PC» no está** (una caja de antes), a mano:
      - **Respaldo y Bloc de notas:** cerrar la caja, **copiar `C:\ProgramData\PapeleriaPos\Caja\caja.json` a `caja.json.antes`**
        (para regresarlo tal cual) y abrir `caja.json` con el Bloc de notas.
      - **«Conservar documentos impresos»**, como administrador: `Set-Printer -Name "<cola>" -KeepPrintedJobs $true`.
      - **La lista:** `ColaImpresion` se queda igual. **Buscar `"ColasImpresion": null`** (la caja lo deja ahí al guardar, casi siempre en
        el último renglón) y cambiar ese renglón por este, con el número que dio la Configuración:

        ```json
        "ColasImpresion": [ { "Cola": "<cola de la L5590>", "Impresora": 2 } ]
        ```

      - **La coma:** casi siempre es el último renglón antes de la `}` final, y va **sin coma**. Solo lleva coma al final si abajo sigue
        otro ajuste. Si no hay ningún renglón `"ColasImpresion"`, se agrega antes de la `}` final, y el renglón de arriba debe terminar
        en coma. Una coma de más o de menos y la caja dice «La caja no pudo abrir.» y se cierra: se regresa `caja.json.antes` y se
        vuelve a intentar.
      - **Nunca dos `"ColasImpresion"`:** gana el de abajo (así pasó el 2026-12-09). Ahora la caja lo dice arriba, con el chip
        «caja.json con una llave repetida», y en Configuración › Acerca de › caja.json, con los dos renglones.
   4. Revisar que lo tomó: en su registro, `%LocalAppData%\PapeleriaPos\registros\caja-AAAA-MM-DD.log` de la cuenta de Windows con que
      se usa la caja, sale un «Agente de impresión:» por cada cola, y en el renglón de abajo:

      ```
      Vigilando «<cola de la L5590>» (driver EPSON L5590 Series, puerto <puerto>, conserva impresos: sí, EMF: sí). (impresora 2)
      ```

      - **« (impresora 2)» al final** dice que la tomó de la lista.
      - **Lo mismo se ve en «Colas de esta PC»,** en la columna «El agente» y en el detalle.
      - **Si solo sale el «Vigilando» de la cola de los trámites** (sin «(impresora …)»), la caja no leyó la lista: revisar en «Colas de
        esta PC» que esté elegida.
      - **Con «conserva impresos: no»,** falta «Conservar documentos impresos».
      - **Con «EMF: no»,** su driver no deja medir: se estima por páginas (anotarlo).
   5. Una hoja de prueba en la L5590 desde la caja 2: en F2 sale con el chip «L5590» y su precio; en la Configuración, su contador sube
      (o no, si no lo da). Marcarla «No vendida» al terminar.
   6. Para quitarlo:
      - **En «Colas de esta PC»:** la cola de la L5590 en «No se vigila» y «Guardar las colas de esta PC». En su detalle,
        «Quitar «Conservar documentos impresos»».
      - **A mano:** regresar `caja.json.antes` a `caja.json`, y `Set-Printer -Name "<cola>" -KeepPrintedJobs $false`.
      - **En los dos casos,** dar de baja la L5590 en la Configuración.
6. **Lo de las WF-6590 con el POS** (cuando se instale donde se imprime en ellas): en «Colas de esta PC» de cada PC, cada cola con el
   número de su impresora, y la IP de cada una en la Configuración. La de los trámites sigue siendo la de la 1.

**2. Control Print en la caja principal (30 min, solo mirando)**

- Con quien atiende: qué hace en Control Print en un día normal (cobrar, lotes, precio especial, no vendidas, copias del panel,
  cotizar, buscar), qué usa más y qué nunca. **Lo que no puede faltar el día que se quite**, para el plan
  ([hitos](impresion.md#los-hitos-en-orden)).
- Qué colas vigila Control Print y de qué PC le llegan trabajos (los datos del sábado también lo dicen).
- Qué colas de la WF-6590 hay en la caja principal. Control Print vigila **todas** las que tienen el driver de la WF-6590 (y borra lo
  que mide), menos las que se llaman «ControlPrint Lab…»: un ensayo del POS ahí irá en una cola nueva llamada «ControlPrint Lab POS»,
  con el visto bueno del dueño y otro día; hoy solo se anota si ya hay una así.
- Cómo ve el dueño quitarlo: cuándo (al vender con el POS en la caja principal, o antes) y qué pasa con su base y sus respaldos
  ([decisiones](impresion.md#decisiones-para-el-dueño-control-print)).

**3. Los datos de Control Print (el sábado)**

1. `recopilar-control-print` ([cómo](impresion.md#recopilar-los-datos-de-control-print)): el código de conexión lo escribe el dueño
   cuando sale «Código de conexión:».
2. Sobre esa carpeta, solo leyendo:

   ```
   dotnet run --project src/PapeleriaPos.Herramientas -- analizar-control-print
   ```

   (toma la recopilación más nueva; o `--carpeta <carpeta>`; con `--base <pos.db>` compara también con los costos del POS). Deja
   `analisis.md` junto a la recopilación. Leerlo con el dueño: cuánto se imprime por PC y cola, si se usan las copias del panel, las
   cotizaciones y el precio especial, cuántas no vendidas y por qué, y si el precio del módulo coincide con el de Control Print.

**4. Antes y después: celular, copias y escaneos (1 h a 1 h 30)**

Preparado el 2026-11-08 con la investigación del celular y el escáner: qué cambia en cada impresora cuando alguien imprime desde
su celular (Epson Smart Panel, iPrint o «Imprimir» de Android), saca una copia en el panel o escanea, comparado con una impresión
normal desde una PC. De eso sale si la tarjeta automática «Copias o celular» puede separar color y B/N en las tres, si IPP ve los
trabajos del celular y si hay un contador de copias o de escaneos ([decisiones](plan.md#2026-11-08-antes-y-después-en-las-impresoras)).
**Solo se lee:** la herramienta pregunta (SNMP Get/GetNext/GetBulk, IPP Get-Printer-Attributes y Get-Jobs, GET de eSCL y de Web
Config sin contraseña); no cambia ajustes ni manda nada a imprimir. Lo que se imprime lo manda quien prueba, con hojas de prueba.

**Antes de ir:** el `.exe` de las herramientas se arma otra vez **con este cambio** (el de antes no trae `--antes-y-despues`;
[cómo](impresion.md#en-la-caja-2)) y se lleva a la caja 2. En el celular de quien prueba: Epson Smart Panel, iPrint (si se usa en
la tienda) y un PDF de 2 páginas. Las IP de las tres impresoras salen del paso 1 de arriba. **No hay que anotar nada a mano:** la
herramienta guarda la hora y lo que escribas de cada acción.

1. En la caja 2, en una terminal (`cmd`), en la carpeta del `.exe`:

   ```
   PapeleriaPos.Herramientas.exe diagnosticar-impresoras --ip <IP de la WF-6590 1> --ip <IP de la WF-6590 2> --ip <IP de la L5590> --antes-y-despues --vigilar-ipp --vigilar-estado
   ```

   Con `--vigilar-estado` (2026-11-28) lee además cada segundo el contador, el estado y el panel de cada impresora, su «st» y su escáner
   (eSCL), y anota con su hora lo que cambia (`vigilancia-estado.txt` en cada acción): así se ve cuándo empieza y termina cada copia, para
   separar las copias y sus grupos aunque vayan seguidos. Las acciones para eso, en `Documentos/TPV/medir-copias-2026-11-28.md` (fuera del
   repositorio): una copia de 1 original, de 3 copias, 3 originales por el ADF, a color, dos copias seguidas y una copia seguida del celular.

   (desde la PC de desarrollo: `dotnet run --project src/PapeleriaPos.Herramientas -- diagnosticar-impresoras … --antes-y-despues
   --vigilar-ipp`). Primero toma una foto de cada una y dice qué contesta (SNMP, «st», IPP, eSCL, Web Config). Una que diga «no
   contestó» en todo: revisar su IP; las demás siguen igual.
2. Por cada acción de la lista, en este orden: escribe su nombre **tal como está en la lista** y Enter → espera «Listo: haz … ahora»
   → hazla → cuando la impresora termine (la hoja afuera o el escaneo guardado) Enter otra vez → espera a que diga lo que cambió (5 s
   de espera y la foto de después, como medio minuto). Cada foto lee **las tres**: así también se ve si algo se movió donde no se
   esperaba. Si algo sale mal (atasco, se mandó a otra impresora), haz la misma acción otra vez con «otra vez» al final del nombre.
3. Al terminar, escribe `salir` (o Ctrl+C: lo medido se guarda igual). Todo queda en
   `Documentos\TPV\impresoras-diagnostico\<fecha>-antes-y-despues\` (`resumen.md`, una carpeta por acción con las fotos tal cual y
   lo que cambió). Se lleva a casa para leerlo: son datos de la tienda (series, IP), no van al repositorio.

Las acciones, primero en la **WF-6590 1** (la que ya lee el POS), luego en la **L5590**, y en la **WF-6590 2** solo las marcadas con ★
(para confirmar que hace lo mismo que la 1). En el nombre va primero la impresora (`wf1`, `l5590`, `wf2`):

| # | Nombre que se escribe | Qué se hace |
|---|---|---|
| 1 ★ | `wf1 pc bn` | Desde la caja 2, una hoja de prueba B/N de 1 página (Word o el PDF) a esa impresora. Es la referencia: lo que ya mide el POS. En F2 o Control Print sale su tarjeta: marcarla «No vendida» |
| 2 ★ | `wf1 smart panel bn` | Desde el celular con **Epson Smart Panel**: el PDF de 2 páginas, 1 copia, B/N |
| 3 | `wf1 iprint bn` | Lo mismo con **Epson iPrint** (si no se usa en la tienda, se salta) |
| 4 | `wf1 android color 2 caras` | Desde el celular con **Compartir › Imprimir** (el servicio de impresión de Android, Mopria o Epson Print Enabler): el PDF a color y a dos caras si lo deja |
| 5 ★ | `wf1 copia bn panel` | Una copia B/N desde el panel (1 hoja en el cristal) |
| 6 | `wf1 copia color panel` | Una copia a color desde el panel |
| 7 | `wf1 escaneo cristal panel` | Un escaneo desde el panel, con la hoja en el cristal, a la memoria USB o a la PC (lo que se use en la tienda) |
| 8 | `wf1 escaneo smart panel` | Un escaneo desde Smart Panel al celular, con la hoja en el cristal |
| 9 | `wf1 escaneo adf 3 hojas` | Un escaneo de 3 hojas por el alimentador (ADF), desde el panel |
| 10 ★ | `wf1 charola con 20 hojas` | Dejar unas 20 hojas en la charola (contadas) y mandar 1 hoja B/N desde la caja 2: ¿cambia `prtInputCurrentLevel` (1.3.6.1.2.1.43.8.2.1.10) o solo dice -3? ([las hojas en la charola](impresion.md#las-hojas-en-la-charola)) |
| 11 ★ | `wf1 sin papel` | Sacar todas las hojas de la charola y mandar 1 hoja: Enter **cuando la impresora diga que no tiene papel** (sin cancelar en el panel). ¿El ST2 trae el error 0x06 en su campo 0x02? ¿Alguna bandeja dice 0? Después, volver a poner las hojas y dejar que salga |
| 12 | `wf1 alimentador sin papel` | Lo mismo con el alimentador trasero vacío y una hoja que vaya ahí (oficio, o «Alimentador trasero» en el driver), si la tienda lo usa |

(En la L5590 y la WF-6590 2, lo mismo con `l5590 …` y `wf2 …`; la 10 y la 11 también en la L5590, que solo tiene una bandeja.) Con el
POS en esa caja, después de la 11 el «!» de arriba debe decir «sin papel» (urgente) en esa impresora a la siguiente lectura (5 min o
«Leer ahora»), y al anotar el llenado (Alt+A, Enter en el aviso, «La llené», Enter) debe quitarse. La impresión desde la PC va primero a propósito: si sus contadores
suben como se espera, lo demás se lee contra ella. Los escaneos van al final para que una hoja impresa a medias no se confunda con
un escaneo.

**Lo que la herramienta no ve** (solo si da tiempo, sin cambiar nada): la «Hoja de historial de uso» desde el panel (WF-6590:
Configuración › Imprimir hoja de estado › Hoja de historial de uso; gasta una hoja: foto con el celular) y las páginas de
contadores de Web Config que piden la contraseña de administrador (solo si el dueño la da: captura de cada página y su dirección).

**En casa, con `resumen.md`:** arriba, qué contestó cada impresora (si dio su «st» con color y B/N, si tiene IPP y guarda
trabajos, si tiene eSCL); luego una tabla con lo que se movió en cada acción (caras, color, B/N, otros datos y trabajos de IPP) y,
por acción y por impresora, qué cambió y cuánto (primero los números: ahí aparece un contador de copias o de escaneos si lo hay).
Lo que decide cada resultado está en el [plan](plan.md#2026-11-08-antes-y-después-en-las-impresoras). Los nombres de documentos y de quien imprimió que dé IPP se
guardan enmascarados (las 3 primeras letras, la extensión y cuántas letras tenía).

**5. Las tarjetas «Copias o celular» (30 min, junto con el diagnóstico de antes y después del punto 4)**

Lo que cuentan las impresoras y nadie registró sale solo en F2 ([cómo](impresion.md#celular-y-copias-sin-registrar-las-tarjetas-copias-o-celular)).
**En el piloto no sale en ninguna** (las WF-6590 las comparte con Control Print y la L5590 viene sin ellas): aquí se confirma con datos
lo que las haría confiables, con hojas de prueba. Se hace a la par de las acciones del diagnóstico de antes y después (el modo nuevo de
`diagnosticar-impresoras`, que lee el contador y el ST2 antes y después de cada acción): con la hora de cada acción anotada.

1. **El contador de la L5590:** en el diagnóstico, que el contador suba con una hoja de prueba (1 cara) y, si da el ST2, que su color y su
   B/N sumen el total. Si sube bien, en la Configuración de la caja 2 se le pueden poner sus tarjetas **solo si ninguna otra PC imprime en
   ella sin el agente del POS** (preguntar al dueño qué PC le mandan; la caja principal hoy no tiene el agente): «Tarjetas «Copias o
   celular»» › «Ponerlas».
2. **Una prueba completa en la L5590** (solo si se pusieron en el paso 1), con la caja 2 en F2:
   1. Desde un celular con Epson Smart Panel, una hoja de prueba en B/N: a los 90 s más o menos sale «Copias o celular · 1 cara (B/N)»,
      con «Precio estimado», a la hora de la impresión.
   2. Una copia a color en el panel y, enseguida, otra: sale **una** tarjeta con las dos. Abrir «Partir o corregir», escribir 2 en
      «Copias del panel a color», 0 en las del celular y Enter: salen como «Copias del panel» y la tarjeta se quita.
   3. Una copia en B/N en el panel y, antes de que salga la tarjeta, anotarla en «Copias del panel»: no sale tarjeta.
   4. Una impresión normal desde la caja 2 en la L5590: sale en F2 como siempre y **no** como «Copias o celular».
   5. Marcar todo «No vendida» (hoja de prueba). En la Configuración, el renglón ««Copias o celular» hoy» cuadra con lo que se hizo.
3. **Cuánto tarda la tarjeta:** anotar cuánto pasa entre la última hoja y la tarjeta (debe ser 1.5 a 2 minutos con «Leer la impresora
   cada» en 1 minuto; con 5 minutos, hasta 6). Si la tienda la quiere antes, se baja «Cerrar la tarjeta tras».
4. **Las WF-6590, solo mirando** (están en Control Print): en el diagnóstico, que sus contadores de color y B/N suban como se espera con
   una copia del panel y con una impresión desde el celular. Eso es lo que las hará confiables el día que se quite Control Print.
5. **Para quitarlas** (si algo no cuadra): en la Configuración, «Quitarlas» en esa impresora. Las tarjetas que ya salieron se marcan «No
   vendida».

**Qué anotar:** la IP y la serie de cada impresora y su número en el POS; qué cola de cada PC va a cuál; lo que contestó la L5590
(niveles, contador, EMF, y de su caja de mantenimiento: lo que dicen su panel y la utilidad de Epson, y si es la de fábrica); el precio de sus botellas; lo que no puede faltar de Control Print; lo que dijo el
análisis de sus datos; y de las tarjetas «Copias o celular»: si el contador de la L5590 subió bien, qué PC imprimen en ella, cuánto tardó
cada tarjeta y si cuadró lo del día.

Después, [cotizar contra imprimir](#cotizar-contra-imprimir) (2026-11-08), con el agente del POS ya midiendo en la caja 2.

## Cotizar contra imprimir

Preparado el 2026-11-08 ([por qué cotizar daba menos](impresion.md#cotizar-por-qué-daba-menos-que-imprimir)). El dueño cotizó varios
documentos en Control Print, los imprimió y cotizar dio menos. Aquí se repite con el POS en la caja 2, en cada impresora, para saber
cuánto se aleja y poner la corrección de cada una. **Solo en la caja 2** (en la caja principal sigue Control Print), con el agente del
POS midiendo las colas de esa caja ([varias impresoras](#varias-impresoras-y-control-print-en-la-caja-principal), punto 5). Unas 30
hojas: van como no vendidas, motivo «Otro», nota «Prueba de cotizar».

**Los PDF de prueba** (en la memoria USB, armados entre semana en la PC de desarrollo con `scripts/pdf-de-prueba-cotizar.sh`, que deja
todos menos el formulario en `~/.cache/pdf-cotizar`; ninguno con datos de un cliente):

| PDF | Qué es | Qué se espera ver |
|---|---|---|
| `1-texto.pdf` | Dos hojas carta de texto corrido (Arial 11, como una tarea) | La diferencia del dibujo de las letras: la que más importa (es lo que más se imprime) |
| `2-mixto.pdf` | Una hoja con texto, una tabla con fondo gris y un logo a color | El gris y el color pequeño |
| `3-foto.pdf` | Una foto a color a toda la hoja, con margen | El color: el suavizado no pesa, el perfil de color sí |
| `4-lleno.pdf` | Una hoja negra completa y otra a color completa | La tinta máxima y lo que recorta el margen |
| `5-a4.pdf` | El texto de `1-texto.pdf` en tamaño A4 | Que la página se ajuste a la carta como al imprimirla |
| `6-formulario.pdf` | Un formulario de PDF llenado (campos con texto), si hay uno de prueba a la mano, sin datos reales | Si el motor de Windows dibuja los campos al cotizar (si no, lo cotizado sale muy por debajo) |
| `7-cmyk.pdf` | Texto negro y un recuadro en CMYK (exportado desde un programa de diseño) | El negro de CMYK con y sin perfil de color |

**En cada impresora** (la WF-6590 de la caja 2 y, si ya mide su cola, la L5590), con cada PDF:

1. En la caja 2, Ctrl+Q y el PDF. Anotar: qué impresora y qué opciones puso solo (arriba del precio dice «Con lo que más se imprime…»:
   la calidad y el papel deben ser los de la cola), el «Precio de lo medido» mientras mide y el precio final.
2. Abrir el mismo PDF **con el programa de siempre** (Edge o Acrobat, el que use la tienda) y anotar el ajuste del diálogo de imprimir
   («Ajustar», «Tamaño real» o «Reducir»), la calidad y el papel. Imprimirlo en esa impresora **sin cambiar nada**.
3. En F2: la tarjeta tiene que decir «Cotizado $X». Anotar el precio de la tarjeta, si dice «Se cobra lo cotizado» o enseña los dos, y
   «al imprimir salió $Y». Marcarla no vendida.
4. Al final, en Configuración › Impresoras e impresiones, en el bloque de cada impresora, «Corrección al cotizar»: cuántas
   cotizaciones se imprimieron igual, la diferencia promedio y, con 5 o más, la corrección sugerida. **No ponerla todavía:** se decide
   con el dueño al ver la tabla.
5. Repetir **uno** (`1-texto.pdf`) con «Tamaño real» si la tienda usa «Ajustar», o al revés: dice cuánto pesa el ajuste.

**Qué anotar** (una tabla por impresora): PDF, ajuste del programa, precio cotizado, precio impreso, diferencia en %, si F2 lo reconoció.
Y del análisis de Control Print del sábado (`analizar-control-print`, [lo de arriba](#varias-impresoras-y-control-print-en-la-caja-principal),
punto 3): «Lo cotizado contra lo impreso» (la corrección inicial que da su tinta) y «La calidad y el papel con que se imprime» (si la
tienda imprime en «Normal (colores vivos)» o en «Alta», esa era la causa principal en Control Print).

**Qué se decide con eso:** la corrección de cada impresora (la sugerida, o la del texto si casi todo es texto); si «Tamaño real» es lo
de la tienda, se nota en la corrección. Si un PDF se aleja mucho más que los otros (el formulario, el CMYK), se anota: es algo del motor
de PDF de Windows que la corrección no arregla.

## Cotizar con el cuadro del driver y medir el póster (2026-11-29)

[La propuesta](propuestas/cotizar-con-el-driver.md). En una caja de Windows con la cola de la WF-6590 en caja.json:

1. Cotizar un PDF (Ctrl+Q). «Papel» trae la lista de la Configuración; elige cartulina y el precio cambia.
2. «Opciones del driver…» abre las Preferencias de impresión de Epson. Elige doble cara y 4 páginas por hoja y da Aceptar: la pantalla
   dice «Del driver: …» y el precio cambia. Abre otra vez y da Cancelar: nada cambia. Anota si el cuadro tardó en abrir (en la caja 2).
3. **Medir el póster, sin imprimir:**
   `PapeleriaPos.Herramientas.exe diagnosticar-driver --cola "<la cola de la WF-6590>"`. Por cada opción, escribe su nombre, elígela en
   el cuadro (solo esa) y da Aceptar:
   - 2 por hoja;
   - 4 por hoja;
   - póster 2×2;
   - póster 3×3;
   - póster 2×1 y 4×4, si los trae;
   - doble cara;
   - cartulina;
   - calidad alta.

   «salir» termina. Trae la carpeta `<fecha>-driver` (son datos de la tienda: no van al repositorio). **Hecho el 2026-11-30.**

### El póster, cotizado y cobrado (2026-11-30)

[Lo medido](propuestas/cotizar-con-el-driver.md#el-póster-medido-2026-11-30). En la caja con la cola de la WF-6590, con un paquete de
este commit o posterior:

1. Cotizar un PDF de una página. «Opciones del driver…» → «Póster» 2×2 → Aceptar: dice «póster 2×2 (4 hojas por página)» y «4 caras
   en 4 hojas». En «Póster», elige «No»: vuelve a 1 hoja.
2. Imprime ese PDF con póster 2×2 (B/N, desde Edge o Acrobat). En F2, su tarjeta dice «Póster 2×2: cada página sale en 4 hojas.» y
   cobra 4 hojas. Si se cotizó así, se liga a lo cotizado.
3. Espera a que la verificación de hojas pase (unos minutos): la tarjeta no debe marcar caras de más.

**La revisión del PR #264, para el fin de semana** (en la cola de la WF-6590; anota qué cobra F2 y qué cuenta la impresora en cada una):

1. Cotizar un póster 2×2 de una página: «4 caras en 4 hojas».
2. Imprimirlo desde Edge o Acrobat, y otra vez desde Word: las dos cobran 4 hojas y la nota dice «Póster 2×2».
3. Repetir con 2×1, 3×3 y 4×4, y uno con 2 copias (2×2 × 2 = 8 hojas).
4. Póster con doble cara marcada: ¿salen las hojas a una cara? El POS cobra una cara por hoja; si salen a dos, avísame.
5. Un documento de 2 páginas en póster 2×2: 8 hojas.
6. Con el póster puesto en el cuadro, imprimir algo normal después (sin póster): que no se cobre como póster. En Cotizar, el siguiente PDF
   abre sin póster.
7. Póster desde otra caja (la caja 2) y en la L5590: en la L5590 no se lee (Cotizar avisa «solo se midió en la WF-6590»); anota cuántas
   hojas cobra.
8. Mirar las orillas de cada pedazo: si se enciman o hay líneas o márgenes de corte (no se cobra tinta de más por eso).
9. Si en el driver se quita algún pedazo del póster, la verificación dirá que faltaron caras: la nota lo explica.
10. Correr `diagnosticar-driver` en cada caja con la cola de la WF-6590 y traer las carpetas: si el driver de alguna es otra versión (no la
    0x0200, que se midió en una sola PC) o su parte privada no mide 3,704 bytes, el póster no se lee ahí hasta medirlo.
11. Un póster en una cola que no conserva los documentos (el trabajo sale «estimado»): anota cuántas hojas cobra F2 y qué páginas dice. No
    se ha medido qué cuentan `TotalPages` y `PagesPrinted` con póster; si cuentan páginas y no hojas, se cobraría de menos.
12. Un póster y luego P en F2 (otro papel): sigue en las mismas hojas.
13. En Cotizar, con un póster puesto, reabrir el cuadro del driver en el mismo PDF para cambiar otra cosa: el póster sigue.
14. Desde Word (el DEVMODE va dentro del documento): un póster 2×2 se cobra en 4 hojas.

## Marcar impresiones como servicio (2026-11-28)

**Desde el 2026-12-02 (#310, el dueño):** los servicios registrados (CURP, recibo y acta, los que tienen producto) marcados en F2 se
cobran **con su producto, en su propia línea**, como antes en eleventa; los demás servicios siguen en «Impresiones» y se marcan solo para
medir ([los servicios registrados](propuestas/servicios-en-las-impresiones.md#los-servicios-registrados-con-su-producto-2026-12-02)).

1. Imprime una CURP de prueba (un PDF que se llame `curp_….pdf`) desde la caja 2: en F2 sale con «¿CURP?».
2. Con el cursor en su tarjeta, **S**: el cuadro viene con «CURP» y el precio de su producto (si está en el catálogo). Enter guarda;
   la tarjeta dice «CURP» y su precio cambia. Revisa que la S no se vaya a la barra para buscar en la vista grande (F2 › Agrandar).
3. Cóbrala: el ticket trae un renglón con el producto de la CURP y lo que se cobró, aparte de «Impresiones», y en eleventa entra como
   ese producto, no como IMP. Si el producto no está en el catálogo (o, en el piloto, no está ligado a eleventa), F2 lo dice y va en
   «Impresiones»/IMP. Una impresión marcada con un servicio sin producto (la constancia, «Otro servicio») sigue en «Impresiones»/IMP.
4. **El historial de Control Print**, con el servicio del POS detenido:
   `PapeleriaPos.Herramientas.exe importar-historial-control-print --base <base del POS> --carpeta <recopilación>`. Dice cuántos trajo.
   Luego, Reportes › Impresiones por período › Excel: la hoja «Servicios reconocidos» trae lo de Control Print.

## F2 al instante, sus páginas y F12 desde F2 (2026-11-30, PR #282)

Con la cola grande (lo que haya por cobrar), en la caja principal y en la caja 2:

1. **Al instante:** abre F2, ciérralo y vuelve a abrirlo: no sale «Cargando…» (la primera vez después de abrir el POS, sí).
2. **La miniatura:** con F2 cerrado, imprime algo; espera el chip de arriba y abre F2: la tarjeta nueva trae su miniatura.
3. **Enter y Esc rápido, desde la caja 2:** abre F2, Enter y enseguida Esc. No debe entrar nada al ticket. Si tarda, debe decir
   «Confirmando la lista…».
4. **Sin red:** desconecta la caja 2 y abre F2: sale la lista de antes; Enter dice que no se pudo confirmar y no agrega nada.
5. **Las páginas:** elige dos o tres con Espacio: el pie suma sus páginas («… · 5 págs»).
6. **F12 desde F2:** con F2 abierto y algo elegido, escanea un producto, F12 y cobra. Revisa:
   - que F2 vuelva con lo elegido y el cursor donde estaba;
   - si al volver se ve el cambio que hay que entregar («Entrega de cambio»).
7. **F12 y Esc:** F12 desde F2, Esc en el cobro, otro cliente, F2: no sale lo elegido de antes.
8. **F2 dentro del cobro:** con el cursor en «Pagó con», F2 es vender sin ticket (no abre F2): que eso siga igual.
9. **Dos cajas, la misma tarjeta:** elígela en las dos y cóbrala en una; en la otra, al cobrar, no se cobra dos veces.
10. **«La lista cambió» con 100 tarjetas:** imprime algo con F2 cerrado y, al abrir, Enter enseguida: ¿se ve el aviso o queda
    abajo de la lista?

## El mínimo de páginas y «nunca baja» (2026-11-30, PR #283)

1. **El mínimo de páginas:** en Configuración › Impresoras, pon 10 en «Mínimo de páginas» (ya no está «A qué se cobra el mínimo»).
   Imprime 3 páginas de texto: F2 dice «Mínimo por página: 3 × $2.00.» y cobra $6; las mismas 3 a doble cara, también $6. Imprime 9 y
   10 páginas: 9 sale más caro que 10 (lo decidió el dueño; el cajero lo arregla con Ctrl+E). Imprime 4 páginas de texto y una foto:
   las 4 a $2 cada una más lo de la foto.
2. **Con más tinta no baja (curvas):** cotiza o imprime el mismo documento con un poco más de tinta donde la curva por tinta baja de
   golpe: el de más tinta no debe salir más barato; el detalle del margen dice «al precio de menos tinta» donde se emparejó.
3. **Nunca baja al cambiar de tramo (solo con el margen por tramos):** en la tabla de los tramos, la columna «Al cambiar de tramo» dice dónde cae cada cambio en pesos.
   Imprime dos trabajos casi iguales, uno a cada lado de un cambio de tramo (por ejemplo, el mismo documento con una página más, o con
   un poco más de tinta): el de más no debe salir más barato.
4. Revisa si algún cambio de tramo cae entre $15 y $50 (dice «cae entre $15 y $50»; la columna es aproximada): dile al dueño cuál.

## La bitácora de copias (2026-12-01, paso 1)

Donde el POS ya cobre (la bitácora compara con lo cobrado en el POS). En la sucursal 2, solo cuando el POS cobre ahí, la primera escritura
real que decide el dueño; mientras solo lea, la bitácora dice «Esta sucursal no cobra en el POS (solo lee y cobra en eleventa): no hay
copias cobradas que comparar. La bitácora sirve cuando el POS cobra.»:

1. **Configuración › Venta y cobro › Rastreo de copias**, con el teclado: Tab a la casilla, Espacio para encenderla. «Agregar un producto
   de copias», buscar el producto «Copia» por pieza (el de Alt+1), ↓ y Enter: el cursor vuelve a «Agregar». Otra vez «Agregar» y Esc: se
   cierra la búsqueda. Tab a «Quitar», Enter: el cursor pasa al siguiente «Quitar» (o a «Agregar»).
2. **Alt+1 a ese producto:** en Rápidos, que Alt+1 venda la «Copia» por pieza. Probar «5» y Alt+1: el ticket dice 5 piezas, con su precio y
   su mayoreo.
3. **Una mañana de prueba:** anotar a mano a qué hora se sacaron copias y cuántas. Luego, Reportes › Impresiones por período › Bitácora de
   copias: que «Caras copiadas» y «Copias cobradas» cuadren por hora (a doble cara, las caras son el doble).
4. **Lo impreso sin PC:** un acta desde el celular a doble cara: 2 caras en «Impreso sin PC», a la hora en que salió, y un ACTA en
   «Servicios».
5. **El corte del día:** el renglón «En toda la tienda hoy, hasta ahora: …» con los mismos números del reporte. El de un día pasado dice
   «(calculado ahora)»: no se guarda al cerrar.
6. **Excel:** la hoja «Bitácora de copias», con las horas, los días y lo cobrado por producto, servicio y cajero.
7. **Cómo leer:** abrir «Cómo leer esta tabla» con el teclado (Tab y Enter): los tres casos y los cuidados. En el Excel, la hoja «Cómo leer la
   bitácora».
8. **Posible sin cobrar:** sacar 3 copias sin cobrarlas: en esa hora, «≈ 3», con quien vendió al lado (quien solo tenía el turno abierto,
   con «(en turno)»). Con un IMP a mano en esa hora, dice que no se estima. Las primeras semanas dice «todavía sin historial (N de 7 días que se
   pudieron estimar…)»; después, lo normal, y una hora con más de lo usual dice «Fuera de lo normal».
9. **Sin lectura:** cerrar la caja principal una hora y media con copias en medio: la hora de la siguiente lectura dice «Incluye lo de las …,
   sin lectura» y «No se estima»; ni esa hora ni el día salen «Fuera de lo normal».
10. Apagar la casilla: la sección y el renglón del corte desaparecen.

## El ticket limpio y sus ajustes

Preparado el 2026-11-21 ([lo que cambió](fase-1-caja.md#limpio-y-configurable-dueño-2026-11-21)). En la caja 2, con la POS-8360 por
su IP, como dueño en Configuración › Ticket, **solo con el teclado** (Tab, Enter o Espacio, ← →), «Imprimir uno de prueba» después de
cada cambio, y al final todo como estaba (A, Normal, Normales, Sí en lo demás):

1. Como está (por omisión): tiene que salir igual que antes, salvo los nombres con mayúscula en cada palabra, sin «Incluye IVA» ni
   «(precios con IVA incluido)» y con «Ahorro por mayoreo» en lugar de «Mayoreo desde 12». Revisar los acentos y la ñ («Ñ», «Á»).
2. **Letra B:** que salga más chica y a 64 por renglón, sin que se corten los renglones del folio ni del total. Si la impresora no la
   tiene (sale igual o con otros signos), anotarlo: se quita la opción.
3. **Letra alta:** todo al doble de alto, sin cortar nada a la derecha.
4. **Renglones juntos y separados:** que no se encimen los renglones con la letra alta; anotar cuál se lee mejor.
5. Una venta de verdad (de la tienda, sin anotar al cliente) con un producto que llegó de eleventa en mayúsculas: cómo se lee su
   nombre. Anotar los que salgan raros (unidades, siglas, marcas): se ajustan las reglas.

## Primer fin de semana: conocer la tienda

Solo mirar y anotar. Lo único que se cambia es la configuración de los grabadores, por seguridad. Si el dueño lo
aprueba, también se deja el script de diagnóstico de red en las dos cajas (solo lee, arranca solo al iniciar sesión con
un acceso directo y no cambia la configuración de Windows) y se activa el registro Dhcp-Client de Windows, para que la
próxima caída quede registrada. La falla de red no se provoca a propósito ([por qué](notas.md#red-de-la-tienda)).

**Al llegar, antes de tocar nada:** respaldar la base de eleventa con su propia función de respaldo (nunca copiando el
archivo con eleventa abierto) y la configuración de Control Print, correr en cada PC el script que junta su
configuración y exportar el registro del Tenda (un reinicio lo borra).

1. **Red** (30 min):
   - fotos del cableado y de las etiquetas del módem y del Tenda (modelo, versión de hardware y firmware), en qué
     puerto del Tenda entra el cable de red que viene del módem, y si el servicio es de cable (coaxial) o de fibra;
   - el módem: si está en modo router o puente, y si su página de configuración abre desde la caja principal (y en
     qué dirección);
   - qué está conectado a dónde: el switch que ya hay (marca, modelo y puertos libres), qué equipos van al switch y
     cuáles directo al Tenda, y si hay algo en el módem o en su Wi-Fi;
   - en el Tenda: su dirección de internet (si es privada, el módem está en modo router), su red local, el rango del
     DHCP y sus reservas, cuánto dura cada concesión (el tiempo que le presta una dirección a cada equipo), si está en
     modo router o AP, la hora del reinicio programado y si el ahorro del Wi-Fi está activo; fotos de todas sus
     páginas de configuración y, si lo permite, un respaldo de su configuración en un archivo, fuera del repositorio;
   - si los clientes u otras personas se conectan al Wi-Fi del Tenda (la caja 2 va por ahí:
     [seguridad](notas.md#seguridad));
   - en cada PC, guardado en un archivo: `ipconfig /all`, las impresoras, sus puertos y sus drivers (`Get-Printer`,
     `Get-PrinterPort`, `Get-PrinterDriver`) y el perfil de red;
   - la hoja de estado de red de cada impresora, si cada una tiene IP fija, y cómo se le cambia la IP a la impresora
     de tickets y cuál es la suya de fábrica;
   - si hay un cable que pueda llegar hasta la caja 2, y si la caja 2 tiene Bluetooth
     ([para qué](arquitectura.md#la-red-de-la-matriz));
   - de cada caja, los registros del Visor de eventos para buscar las caídas pasadas
     ([cuáles](notas.md#red-de-la-tienda)), y si el registro Dhcp-Client está activado.
2. **Impresoras** (1 a 2 h):
   - lectura SNMP de las dos WF-6590 y de la L5590 (serie, contador y niveles; lo de la L5590 ya lo vio el dueño el 2026-12-09, aquí se
     guarda su diagnóstico, que también dice si su página da la barra de la caja de mantenimiento), con
     `diagnosticar-impresoras` ([cómo](#varias-impresoras-y-control-print-en-la-caja-principal));
   - dos tickets al mismo tiempo desde las dos cajas a la impresora de tickets, para ver si espera o rechaza; con la
     caja nueva, que el segundo diga «espera a la impresora» y salga solo después, una sola vez; si alguno dice «no
     salió» pero sí salió (no confirmó), «No imprimirlo» lo deja y sigue lo demás, sin que salga dos veces;
   - qué colas tiene cada PC y en qué PC corre Control Print;
   - para qué se usa cada impresora y cuánto se cobra en cada una, con el personal y en Control Print.
3. **Grabadores** (30 min): configurarlos por seguridad ([lista](camaras.md#configurar-el-grabador)), y anotar qué
   cámara ve cada caja y la puerta.
4. **Las PC de caja** (30 min, con un solo reinicio de cada una, en un rato sin venta):
   - que el procesador sea x86-64-v2, desde la USB de Ubuntu ([por qué](notas.md#hardware-de-la-tienda));
   - si en el BIOS encienden solas al volver la luz;
   - el horario de Windows Update;
   - el desfase del reloj de cada caja y del grabador, y de dónde toman la hora ([NTP](notas.md#código-y-pruebas)).
5. **Equipo y luz:** la lista del equipo con marca y modelo (no hay fecha de compra; propuesta, por aprobar: el dueño
   estima lo que vale hoy y los años que le quedan), una foto del recibo de CFE, y la potencia que dice la etiqueta de
   la enmicadora y cuántas horas pasa encendida al día (lo dice el personal).
6. **Para la próxima falla de red:** el script de diagnóstico corriendo en las dos cajas (si el dueño lo aprueba) y
   su ícono «Diagnóstico de red» en el escritorio de la caja 2; el cable de red que va del módem al puerto de internet
   del Tenda, marcado con cinta de color en las dos puntas; y la instrucción al personal
   ([abajo](#durante-una-falla-de-red)). Donde ya esté el POS, su bitácora de red se anota sola
   ([cómo se lee](#después-de-una-caída-la-bitácora-de-red)).

## Segundo fin de semana: arreglar la red

Solo con el visto bueno del dueño. Con lo que se anotó en el primero, aplicar el
[arreglo propuesto](arquitectura.md#la-red-de-la-matriz). Antes de empezar se fija una hora límite el domingo: si a esa
hora algo no funciona, se regresa todo.

- **Preparado entre semana:** la lista de todos los equipos con su dirección de hoy y la fija que tendrá (dentro de la
  misma red local, fuera del rango que reparte el Tenda), y dónde tienen configurada la red eleventa (la caja
  principal como servidor y las impresoras) y Control Print (su impresora): se cambia ahí también.
- **Al llegar, antes de tocar nada:** cerrar eleventa en las dos cajas, sin venta abierta; respaldar su base con su
  propia función de respaldo (o con el gbak de su Firebird) y revisar el tamaño y la fecha del respaldo; respaldar
  Control Print y las colas de impresión de cada PC (con `printbrm` si está; si no, el archivo del primer fin de
  semana y capturas); correr el script de configuración; tener a la mano las fotos y el respaldo de la configuración
  del Tenda, y la clave del Wi-Fi.
- **Hacer:**
  - el módem solo al puerto de internet del Tenda y nada más conectado a él;
  - todos los equipos de la tienda en el switch;
  - las IP fijas, dentro de la red local de hoy;
  - en cada cola de impresión, cambiar solo su puerto a «TCP/IP estándar» con la IP de la impresora, sin cambiarle el
    nombre; imprimir una página de prueba y, solo entonces, apagar el WSD en la impresora. Nunca borrar una cola:
    eleventa y Control Print la buscan por su nombre;
  - en el firewall de Windows de cada caja, permitir el ping y los puertos 3050 y 3309 (los que pide
    [eleventa](https://eleventa.com/aprender/conexion-multicaja) para que se comuniquen sus cajas) en todos los perfiles
    de red, solo desde la red local;
  - en el Tenda: UPnP e IPv6 apagados, concesiones largas y el reinicio diario de madrugada (anotar su hora: borra el
    registro). El firmware, al final y solo si sus notas para esa versión de hardware traen un arreglo de seguridad o
    de estabilidad, después del respaldo de su configuración;
  - la caja 2 por cable con IP fija, si hay un cable que llegue;
  - en las cajas, si hacía falta: encender solas al volver la luz y Windows Update fuera del horario de la tienda.

  Al terminar, abrir eleventa en las dos cajas y revisar que se conecten.
- **Probar:** vender en eleventa en las dos cajas, imprimir en las cuatro impresoras, revisar que Control Print cuente
  y ver el grabador. Después, con la tienda cerrada y eleventa cerrado, apagar el Tenda unos 20 minutos y, mientras
  tanto, reiniciar una caja y apagar y prender una Epson. Con eleventa abierto otra vez, la caja principal debe vender
  e imprimir, y la caja 2 también si va por cable: con eleventa, la caja 2 por Wi-Fi no puede vender mientras el router
  esté apagado (la contingencia es del POS nuevo). Al volver a prender el Tenda, ver las cámaras en DMSS desde un
  celular con datos, porque se apagó el UPnP. Esto comprueba el arreglo, no la causa: la prueba de verdad es la
  próxima caída real, con el script corriendo.
- **Con el POS en la caja 2 (el piloto):** con el puerto de la cola de la impresora de tickets ya en TCP/IP, el chip de
  arriba dice solo «Tickets» (antes, «Tickets · configúrala por IP»); mientras el Tenda está apagado, la franja de la
  caja 2 dice «Sin red local» o «Sin internet» según lo que vea, y su bitácora de red anota cuándo se perdió y cuándo
  volvió el router ([cómo se lee](#después-de-una-caída-la-bitácora-de-red)).
- **Si algo sale mal o se llega a la hora límite, regresar todo:** cada equipo a su dirección anotada (o a DHCP), la
  caja 2 de vuelta a su Wi-Fi (con la clave a la mano), cada cola de Windows a su puerto de antes, el WSD de las
  impresoras otra vez prendido, eleventa y Control Print a sus direcciones de antes, el Tenda a su configuración
  anotada, y los equipos a los puertos donde estaban. Después, revisar que las dos cajas vendan en eleventa, que las
  cuatro impresoras impriman y que Control Print cuente. Si el Tenda queda inservible, se vuelve a como estaba antes de
  él: el módem como router y Wi-Fi.

## Después, al dejar eleventa: las dos cajas con el POS

- **Al llegar, antes de tocar nada:** respaldar eleventa con su propia función y Control Print, y correr el script de
  configuración.
- **Las dos cajas reales,** sin tocar eleventa (el POS usa su propio puerto y su propia carpeta): instalar el servicio
  en la caja principal y la caja en las dos, dar de alta la caja 2, vender, imprimir el ticket (el cajón, cuando lo
  haya), probar la contingencia (quitar el cable de la caja principal, un cable flojo y la red lenta), volver y ver
  que todo sube, revisar los respaldos y usarlas desde una cuenta común de Windows.
- **Respaldo y vigilancia:** el respaldo cifrado en Backblaze B2, con una restauración de ensayo, la vigilancia de la
  caja principal en Healthchecks.io y NetBird para el soporte a distancia
  ([notas](notas.md#respaldo-fuera-de-la-tienda-y-aviso-de-apertura)).
- **Si se reinstala o se cambia la PC de la caja principal** (también al restaurar una copia en la de repuesto): su
  llave propia (`pos.llave`, junto a la base) no va en los respaldos, así que la nueva tiene otra. Cada caja deja de
  mandarle su llave, sigue vendiendo con su copia y su franja dice «La caja principal no probó ser la misma de
  siempre» con «Dar de alta otra vez» (sin nadie en la venta): el dueño la da de alta con su PIN, eligiendo la misma
  caja. Si se oprime por error, «Volver sin dar de alta» regresa.
- **El bot de Telegram de verdad.**
- **La impresión** con la cola de laboratorio y después con la real, sin quitar Control Print hasta el piloto.
- **Un día pico** (~120 tickets) con el simulador de cajas, contra la caja principal real
  ([cómo](#el-día-pico-en-la-caja-principal-real); se puede antes, con la base de prueba).

## El internet de respaldo con un celular

Cualquier fin de semana, unos 20 minutos, con la tienda tranquila y el visto bueno del dueño
([el análisis](arquitectura.md#la-red-de-la-matriz)). No se provoca la falla: desconectar el cable no la reproduce, solo
deja a la tienda sin internet, como en una caída.

1. Desconectar el cable marcado (el de red que va del módem al Tenda).
2. En el celular, compartir sus datos por cable USB y por su Wi-Fi a la vez; anotar si lo deja y si el plan lo permite.
3. El cable USB a la caja principal y el Wi-Fi del celular a la caja 2.
4. En cada caja: abrir una página de internet e imprimir una página de prueba en una Epson y un ticket de prueba. En
   la caja 2, ya en el Wi-Fi del celular: cobrar algo (sale con la copia de la caja), volver al Wi-Fi de la tienda y
   ver que lo cobrado suba solo y que el ticket salga con «Reintentar».
5. Si la caja 2 tiene Bluetooth: en el celular, compartir también por Bluetooth; en la caja 2, emparejarlo y, en
   Dispositivos e impresoras, clic derecho en el celular › «Conectar mediante» › «Punto de acceso», sin dejar el Wi-Fi
   de la tienda. Abrir una página, bajar un archivo de unos MB (anotar cuánto tarda) y ver que el POS siga conectado
   con la caja principal.
6. Si una caja no abre la página con el celular conectado: la métrica (en el análisis), que es un ajuste de Windows:
   solo con el visto bueno del dueño, y anotar cómo estaba.
7. Volver a conectar el cable marcado, desconectar el celular y ver que todo quede como antes.

Con lo que salga, se agrega a la instrucción de [abajo](#durante-una-falla-de-red) cómo conectar el celular.

## Durante una falla de red

Cualquier día. **Instrucción al personal:**

> Si solo se va el internet, la venta sigue: no desconectes nada. Si además la caja 2 no se conecta con la caja
> principal o no sale el ticket, primero junta esto, en no más de 3 minutos y sin apagar ni reiniciar el módem, el
> Tenda, el switch ni las computadoras:
>
> 1. Anota la hora y graba un video de 60 segundos de las luces del módem, del Tenda y del switch.
> 2. En un celular, abre la lista de redes Wi-Fi, toca la de la tienda y toma captura de lo que salga (si la red ni
>    aparece, toma captura de la lista).
> 3. En la caja 2, abre «Diagnóstico de red» y presiona «Se cayó la red».
>
> Después desconecta el cable marcado con cinta (el de red que va del módem al Tenda), presiona «Ya desconecté» y
> avísale al dueño. Nunca toques el cable redondo de Megacable. Cada hora, cuando la caja 2 no tenga una venta abierta,
> vuelve a conectar el cable marcado y presiona «Reconecté». Si en 2 minutos la caja 2 sigue conectada con la caja
> principal y un celular abre una página con el Wi-Fi de la tienda, ya regresó el internet; si no, desconéctalo otra
> vez. Al cerrar la tienda,
> déjalo conectado y anota la hora.

Lo que se junta después lo hace el dueño ([notas](notas.md#red-de-la-tienda)), y con eso la bitácora de red del POS
([abajo](#después-de-una-caída-la-bitácora-de-red)).

## Después de una caída: la bitácora de red

Donde está instalado el POS, la bitácora de red se anota sola, sin que nadie haga nada
([cómo funciona](arquitectura.md#la-red-de-la-matriz)). Para un vistazo, Configuración › Acerca de › Red enseña las
últimas caídas con desde, hasta y cuánto duraron (las de esa caja y las de la caja principal).

- **Dónde está** (se guardan 10 días: copiarla a la USB junto con lo demás antes de que pasen):
  - **cada caja:** `red-caja-AAAA-MM-DD.log`, en la carpeta del registro de la caja
    (`%LocalAppData%\PapeleriaPos\registros` de la cuenta de Windows con que se usa; en la caja de prueba,
    `C:\ProgramData\PapeleriaPos-Prueba\registros`);
  - **el servicio:** `red-servicio-AAAA-MM-DD.log`, en `C:\ProgramData\PapeleriaPos\registros` de la PC donde corre (la
    caja principal; durante el piloto corre en la caja 2, y la caja principal de eleventa no tiene POS: ahí sigue
    haciendo falta el script de diagnóstico).
- **Cómo se lee:** se abre con el Bloc de notas; cada línea empieza con la fecha y la hora de esa PC, y solo hay líneas
  cuando algo cambia (más un resumen cada 15 minutos):
  - «Empieza la bitácora de red … (la PC arrancó a las …)» es cuando se abrió la caja o arrancó el servicio; «Termina
    …», cuando se cerró bien. Un hueco sin líneas antes de un «Empieza» sin su «Termina» dice que la PC se apagó de
    golpe o se fue la luz;
  - «Se perdió «internet»» y «Volvió «internet» tras 2 h 5 min (se perdió a las 14:03:12)»: lo mismo para «la caja
    principal», «el router», «la impresora de tickets» y los equipos de `Red:Equipos` (en el piloto, también «la PC de
    eleventa», solo con ping). Se da por perdido con dos revisiones seguidas sin respuesta (unos 30 a 60 s después de
    que pasa). Un equipo que nunca contestó el ping (su firewall no lo deja) no cuenta como caído: lo dice una vez.
    Estas líneas, y las de «Empieza» y «Termina», se anotan siempre, aunque el archivo del día llegue a su tope;
  - «Se perdió «la caja principal»» dice también cómo estaba la red antes y lo que tardaron los últimos latidos. Que la
    red con la caja principal se ponga lenta y vuelva a estar buena (pasa seguido en un Wi-Fi regular) no lleva línea:
    el resumen dice cuántas veces;
  - «Esta PC: …», al empezar, y «Esta PC cambió de IP / de conexión / de Wi-Fi / de router»: cómo está conectada (cable
    o Wi-Fi; con el detalle del Wi-Fi prendido, también el nombre de su perfil de red y su señal: abajo), su IP y si se
    la dio el router (DHCP) o es fija, y el router con su MAC. Una IP 169.254 dice que el router no le dio dirección;
    «El router … cambió de MAC», que otro aparato contesta con la IP del router;
  - «El DNS del router no contesta»: el router está trabado (no contesta ni su propio nombre, `tendawifi.com`). Se
    anota la primera vez en cada 15 minutos; el resumen dice cuántas veces no contestó;
  - «Llega mucha difusión a esta PC: … paquetes por segundo»: posible tormenta de tráfico;
  - ««Caja 2» dejó de latir» / «volvió a latir» (en la del servicio): cuándo la caja principal dejó de saber de cada
    caja. También la primera vez en cada 15 minutos; si se repite, el resumen dice cuántas veces más;
  - «Se busca la caja principal en la red», «Contestó …, pero no probó …» y «La caja principal cambió de dirección»: la
    caja buscándola por si le cambió la IP;
  - «Esta caja recuerda la llave de su caja principal (…)»: una vez, al estrenar esta versión en una caja que ya estaba
    dada de alta (las que se dan de alta después ya la traen). Desde ahí solo se cambia a una caja principal que firme
    con esa llave;
  - «… no firma con la llave de su caja principal …» o «Contestaron …, y prueban ser cajas principales distintas …» (la
    franja dice «La caja principal no probó ser la misma de siempre» o «Hay dos cajas principales en la red: avisa al
    dueño»): en la red hay otra PC con el servicio y una copia de la base (la caja principal de antes, un respaldo
    abierto en una laptop), o se reinstaló o se cambió la PC de la caja principal. La caja no se cambia sola y sigue
    vendiendo con su copia: hay que apagar el servicio de la PC que sobra o, si se cambió la caja principal, dar de alta
    la caja otra vez ([abajo](#después-al-dejar-eleventa-las-dos-cajas-con-el-pos));
  - «Resumen de 15 min»: cuánto tardaron los latidos y el router (lo menos, lo más y la mitad), si hubo internet, la
    señal del Wi-Fi (con el detalle prendido), cuánta difusión y cuántos descartados llegaron, y lo que se repitió: «la
    red con la caja principal se puso lenta 12 veces», «el DNS del router no contestó 10 de 31 veces», ««Caja 2» dejó
    de latir 4 veces más».
- **El detalle del Wi-Fi** (el nombre del perfil de red y la señal) viene apagado: en Windows 11 24H2, leerlo podría
  sacar la pregunta del permiso de ubicación encima de la venta. Para diagnosticar las caídas se prende en la caja 2, un
  sábado o domingo fuera del horario de venta: cerrar la caja y abrir con el Bloc de notas
  `C:\ProgramData\PapeleriaPos\Caja\caja.json`. Si tiene el renglón `"Red": null`, cambiar `null` por
  `{ "DetalleWifi": true }`; si no lo tiene, agregar justo después de la primera llave, `{`, el renglón
  `"Red": { "DetalleWifi": true },` (con la coma). Guardar y abrir la caja: si no abre, el renglón quedó mal (revisar
  las comillas y la coma, o quitarlo). Esperar un par de minutos: si sale cualquier pregunta de Windows (la de la
  ubicación), contestar que no y apagarlo. Si no sale nada, la línea «Esta PC: …» de la bitácora de ese día ya trae el
  Wi-Fi y su señal. Para apagarlo, cambiar `true` por `false`.
- **Qué mirar después de la caída**, con las horas de la instrucción al personal (el video, «Se cayó la red», «Ya
  desconecté», «Reconecté») y la hora de Megacable:
  1. en la del servicio, si «el router» se perdió junto con «internet» o después (las causas 1 y 2 de
     [notas](notas.md#red-de-la-tienda)), y si volvió en cuanto se desconectó el cable del módem;
  2. en la de la caja 2, si se perdió «la caja principal» y «el router» con la señal del Wi-Fi buena (el Tenda dejó de
     dar Wi-Fi) o con la señal mala (con el detalle del Wi-Fi prendido), si la caja se quedó con una IP 169.254 (sin
     DHCP) y si el DNS del router se trabó;
  3. si las dos cajas lo anotaron a la misma hora (««Caja 2» dejó de latir» en la del servicio): con los equipos en el
     switch e IP fija, la caja principal no debería perder a la impresora de tickets (si la pierde, el arreglo no
     basta);
  4. si hubo mucha difusión o descartados en el resumen (la causa 3: una tormenta de tráfico);
  5. si cambió la IP o la MAC del router en medio, o algo seguía configurado por nombre o con WSD (lo dice al empezar).
