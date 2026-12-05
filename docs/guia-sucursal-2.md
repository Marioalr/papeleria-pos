# Guía de la sucursal 2: el POS junto a eleventa en una sola PC

Los pasos en la tienda para la sucursal 2, donde hay **una sola PC**: ahí están eleventa, su base Firebird y el POS completo
(el servicio y la caja), y el POS lee y escribe en la base de eleventa **de esa misma PC**. Eleventa sigue siendo el oficial y
sigue abierto: si algo falla, se vende ahí en el momento.

Es la misma guía del piloto ([pruebas en la tienda](pruebas-en-tienda.md#el-piloto-alfa-en-la-caja-2)) vuelta a escribir para una
PC. Donde aquella dice «la caja principal» o «la caja 2», aquí es **esta PC**, y la IP de eleventa es `127.0.0.1`.

- **Cuándo:** solo sábado y domingo, con el dueño. Entre semana no se toca esa PC ni se le llama desde fuera.
- **Decidido por el dueño (2026-11-21):** en la sucursal se cobra solo efectivo, y la PC se instala como **«Caja principal»**
  para poder dar de alta el celular («La única caja» rechaza el alta de otros equipos).
- **Ensayado antes en la PC de desarrollo (2026-11-21)** contra una copia de la base de la sucursal: leer, vender en la misma caja
  y el mismo turno que eleventa, cancelar, devolver, el respaldo, el corte y un número de caja equivocado. No se ha visto con
  el eleventa de verdad, con su Firebird 2.0.1 ni con el instalador en esa PC: eso es lo que prueban estas visitas.
- **El turno propio (dueño, 2026-11-28):** el POS escribe en **su propia caja de eleventa y su propio turno**
  (`Eleventa:TurnoPropio`), nunca en el turno del eleventa abierto en esta PC. Eleventa escribe los acumulados de su turno
  desde su memoria: compartiendo el turno, cada venta de eleventa borra de su corte lo que sumó el POS, y no tiene arreglo
  ([por qué](migracion-eleventa.md#el-turno-propio-2026-11-28)). El corte del POS se hace en el POS. Los pasos 3, 5 y 6 ya
  van así; lo hecho el 22 de noviembre (abajo) fue con el modo de antes, el turno compartido, y solo contra copias.

## Dónde va (2026-11-22)

**Hechos los pasos 1 a 4. Sigue el [paso 5](#5-la-primera-escritura-en-la-base-real): la primera escritura en la base real,**
que el dueño decidió para ese mismo día, más tarde. Quien retome empieza por leer `…/api/eleventa` y `…/api/eleventa/envios`.

**Al 2026-12-03:** el paso 5 no se hizo ese día y sigue pendiente: la primera escritura real la decide el dueño («aún no»,
2026-12-02). Cuando se haga, va con el turno propio, y antes se repite el ensayo del paso 3 con él.

**Desde el 2026-12-04:** el dueño decidió que primero va el central y después el cambio en la sucursal 2 (sus palabras, en el
[plan](plan.md#decisiones-vigentes), «El orden: el central, la sucursal 2 y la matriz»).

**Cómo quedó la PC:**

- El instalador 1.0.63 (commit `757dc19`) y las herramientas 1.0.4, del mismo commit. La PC tenía un POS de una prueba del día
  anterior: se desinstaló con «Borrar también los datos» y se instaló de cero, como «Caja principal».
- Lo del paso 1 se cumple: Firebird 2.0 como servicio y contestando en el 3050, el `gbak.exe` y el `isql.exe` de eleventa en
  `FirebirdSQL20\bin`, Windows de 64 bits con disco de sobra, el lector como teclado, el ticket por una cola de Windows, sin
  cajón, y el respaldo de eleventa al salir prendido en su carpeta de siempre.
- La base del POS salió de `importar-eleventa` contra la copia. `Eleventa:Caja` y `Eleventa:Cajero` ya están en `servicio.json`.
- **El puente quedó leyendo la base real, con `Escribir` en `false`:** `…/api/eleventa` dice `"bien": true` con `origen`
  `…PDVDATA.FDB`; `…/api/eleventa/envios`, `"activo": false`, `"problema": null` y `"enviadas": 0`. No se vende en el POS.
- Junto a la base real quedaron las dos copias, `PDVDATA-ENSAYO.FDB` y `PDVDATA-ENSAYO-2.FDB` (no se borran). Otro ensayo
  usaría `PDVDATA-ENSAYO-3.FDB`. Los dos .zip de `juntar-datos-piloto.ps1` están en
  `C:\ProgramData\PapeleriaPos\datos-del-piloto`.

**Lo que se ensayó contra las copias** (dos ensayos, cada uno regresado con su respaldo del punto de partida):

- Ventas en efectivo, una con precio por cantidad, una con descuento (Ctrl+D), una con artículo común, una entrada y una
  salida: folios seguidos después del último de eleventa, y el turno, el corte, los departamentos y las existencias sumaron lo
  vendido.
- Devolver parte de una venta y cancelar otra: todas las comprobaciones de `observar-eleventa` salieron iguales.
- Cerrar eleventa con el servicio prendido: su respaldo de salida salió completo, y al abrirlo otra vez la lectura siguió bien.
- Después de cada ensayo, a la base real no había llegado nada (visto en eleventa y, la segunda vez, en la copia nueva).

**Lo que faltaba ver ese día:** el corte con el puente prendido, cerrar eleventa mientras se escribe, la reimpresión (no se
confirmó) y qué pasa si eleventa no contesta. Con el turno propio, el corte del POS y una reimpresión se ensayan contra la copia
(3.6); cerrar eleventa con el puente prendido es el 5.9; y «eleventa que no contesta» se ensayó en la PC de desarrollo.

**Lo que se detectó ese día, por corregir:**

- **`servicio.json` trae arriba un ejemplo comentado de `"Eleventa"`,** y los cambios de `Base` y de `Cajero` se hicieron ahí
  la primera vez: el servicio siguió leyendo la base real. Los pasos 2.5 y 3.4 deben decir que es la sección sin `//`, o el
  ejemplo debe salir de un `servicio.json` que ya tiene la sección de verdad.
- **«Respaldar ahora» del paso 3.1 se hizo en eleventa** en vez de en la caja del POS: el paso debe decir en qué programa va
  cada cosa. El respaldo a mano de eleventa cierra eleventa; hay que abrirlo otra vez y revisar su turno.
- **La guía supone una PC sin POS.** Si ya tiene uno de una prueba, antes se desinstala con «Borrar también los datos».
- **La impresora que mide quedó puesta** (la guía pide ninguna): su cola conserva lo impreso mientras la caja no esté abierta.
  Se quita corriendo el instalador otra vez.
- **Los usuarios se ven con el nombre completo de eleventa, no con su usuario:** un cajero salió con un nombre que la tienda
  no reconocía y pareció que faltaba uno y sobraba otro.
- **Un precio por cantidad llegó a eleventa como `PORCENTAJE_DESCUENTO`, sin `USA_MAYOREO`.** Falta que la tienda diga si en
  eleventa ese producto baja por promoción o por mayoreo.
- **`observar-eleventa` pide «Haz algo en eleventa»** y compara con «la caja 2», cuando en el ensayo las cosas se hacen en la
  caja del POS de esta PC.
- **Al restaurar un respaldo desde la caja, la caja siguió abierta.** Falta ver si debe cerrarse o volver a pedir el PIN.
- **El contador de tickets de la base real avanzó sin tickets nuevos** entre la copia de la mañana y la del mediodía, con
  eleventa cerrado y abierto en medio. No cambió los folios; falta saber por qué.
- **El segundo `gbak -c` sobre una copia que ya existe se niega** («already exists»): es lo esperado, y nunca se usa `-REP`.
- Windows dice «Firebird 2.0.1» y su `gbak.exe` dice 2.0.3.
- Sin administrador no se leen `servicio.json`, los registros ni los respaldos; lo que contesta el servicio sí.

## Lo que nunca se hace

- Escribir en `PDVDATA.FDB` antes del [paso 5](#5-la-primera-escritura-en-la-base-real), restaurar encima de ella, o borrar o
  renombrar algo en su carpeta.
- Usar el `gbak` de Firebird 2.5: su restauración deja la base en un formato que el Firebird 2.0 de eleventa ya no abre.
- Anotar la clave de Firebird. La escribe el dueño cada vez, y la ventana donde se escribió se cierra al terminar.
- Dar por buena una base sin leer su nombre en pantalla. **La copia del ensayo y la base real viven en el mismo Firebird:**
  antes de cada paso se lee `origen` o `destino` y se comprueba cuál es.

## Lo que se lleva

Se prepara entre semana ([de dónde sale](instalacion.md#antes-de-empezar)):

- La memoria USB con el instalador de una corrida de «Instalador de prueba» **entera en verde**, y solo ese `.exe`.
- `PapeleriaPos.Herramientas.exe`, del flujo «Herramientas para la tienda», **del mismo commit** que el instalador.
- Espacio libre en la memoria para los datos que se juntan al final.

## 1. Conocer la PC, sin instalar nada

Solo mirar y anotar. Antes de todo, **un respaldo de eleventa con su propia función**, como lo hace el dueño.

| Qué | Cómo se ve | Sirve si |
|---|---|---|
| La carpeta de eleventa | `C:\Program Files (x86)\AbarrotesMultiCaja`, con `db\PDVDATA.FDB` y `pdventa.ini` | Existe. Si la carpeta es otra, se anota la ruta completa de `PDVDATA.FDB` |
| Firebird como servicio | En PowerShell: `Get-Service *firebird*` | Sale un servicio «Running» |
| Firebird contesta por la red | `Test-NetConnection 127.0.0.1 -Port 3050` | `TcpTestSucceeded : True` |
| El `gbak` de Firebird 2.0 | `Get-ChildItem "C:\Program Files*" -Recurse -Filter gbak.exe -ErrorAction SilentlyContinue` y, con su ruta, `& "<ruta>\gbak.exe" -z` | Dice una versión 2.0 (`WI-V2.0…`) |
| Windows y disco | Configuración › Sistema › Acerca de; el Explorador | 64 bits y 10 GB libres |
| El lector | En eleventa, su configuración del lector | Se anota: como teclado, o el puerto COM y su velocidad |
| La impresora de tickets | Configuración › Impresoras | Se anota el nombre de la cola o su IP (no hay cajón: visto el 2026-11-22) |
| El respaldo de eleventa al salir | En eleventa, Configuración › Mantenimiento | Se anota si está prendido y a qué carpeta |

**Si Firebird no sale como servicio o no contesta en el 3050, aquí se detiene todo.** El puente solo se conecta por la red,
aunque sea dentro de la misma PC; con un Firebird embebido no hay puente, y se avisa antes de instalar nada.

**El número de la caja de eleventa en esta PC.** La base de la sucursal salió de la de la matriz y trae las cajas de la
matriz; esta PC es otra, así que hay que leer con cuál abre. Con eleventa abierto y su turno del día, en PowerShell, con el
`isql.exe` que está junto al `gbak.exe` (solo lee):

```
$env:ISC_USER = "SYSDBA"
$c = Read-Host "Clave de Firebird" -AsSecureString
```

La escribe el dueño (no se ve), Enter, y luego:

```
$env:ISC_PASSWORD = [Runtime.InteropServices.Marshal]::PtrToStringBSTR([Runtime.InteropServices.Marshal]::SecureStringToBSTR($c))
& "<ruta>\isql.exe" "127.0.0.1:C:\Program Files (x86)\AbarrotesMultiCaja\db\PDVDATA.FDB"
```

Adentro:

```
SELECT ID, NOMBRE, ULTIMO_INGRESO FROM CAJAS;
SELECT ID, ID_CAJA, ID_CAJERO, INICIO_EN FROM TURNOS WHERE TERMINO_EN IS NULL;
QUIT;
```

La caja de esta PC es la del turno abierto de hoy (`ID_CAJA`), que coincide con el `ULTIMO_INGRESO` de hoy en `CAJAS`. **Se
anotan ese número y el `ID_CAJERO`.** Se cierra la ventana: tiene la clave en sus variables.

## 2. Instalar y dejarlo leyendo

`Escribir` queda apagado todo este paso. **No se vende en el POS.**

1. **Las herramientas:** en PowerShell como administrador, `mkdir C:\PapeleriaPos-paquete` y copiar ahí
   `PapeleriaPos.Herramientas.exe`.
2. **El instalador** ([sus páginas](instalacion.md)):

   | Página | Qué se contesta |
   |---|---|
   | Qué es esta PC | **«Caja principal»** |
   | La base de la tienda | Como viene: «Empezar sin base (tienda nueva)» |
   | Las impresoras | La de tickets: su cola de Windows o su IP. La que mide: ninguna |
   | El lector | Como se anotó. Con puerto COM, solo uno de los dos programas lo tiene a la vez |
   | Control Print | «No» |
   | eleventa | «Sí». Servidor `127.0.0.1`; la base, la ruta que se anotó; **el número de esta caja, el que se anotó**; el cajero, vacío |
   | eleventa: respaldos y clave | El `gbak.exe` 2.0 de esta PC, la carpeta de siempre y la clave (la escribe el dueño) |

   Al final, «Abrir la caja para terminar» se deja **sin marcar**. Es normal que «Cómo quedó» diga que eleventa todavía no se lee
   porque no hay tienda.
3. **La copia de la base,** con eleventa abierto y su turno del día (la copia lleva ese turno, que el ensayo necesita). En una
   ventana de PowerShell como administrador, en tres bloques; cada uno se pega cuando el anterior terminó:

   ```
   $gbak = "<ruta>\gbak.exe"
   $base = "C:\Program Files (x86)\AbarrotesMultiCaja\db"
   $env:ISC_USER = "SYSDBA"
   $c = Read-Host "Clave de Firebird" -AsSecureString
   ```

   ```
   $env:ISC_PASSWORD = [Runtime.InteropServices.Marshal]::PtrToStringBSTR([Runtime.InteropServices.Marshal]::SecureStringToBSTR($c))
   mkdir C:\ProgramData\PapeleriaPos\ensayo
   & $gbak -b -g -v "127.0.0.1:$base\PDVDATA.FDB" C:\ProgramData\PapeleriaPos\ensayo\pdvdata-ensayo.fbk
   $LASTEXITCODE
   ```

   ```
   & $gbak -c -v C:\ProgramData\PapeleriaPos\ensayo\pdvdata-ensayo.fbk "127.0.0.1:$base\PDVDATA-ENSAYO.FDB"
   $LASTEXITCODE
   ```

   - El segundo respalda la base real solo leyendo. El tercero crea un archivo **nuevo** junto a ella; si ya existe, se niega.
     Cada uno termina bien si `$LASTEXITCODE` dice `0`. El tercero se pega solo si el segundo dijo `0`.
   - **Revisar dos veces que la ruta del tercero termine en `PDVDATA-ENSAYO.FDB`.**
   - Si el tercero se corta, no se borra nada: se repite con `PDVDATA-ENSAYO-2.FDB` y se usa ese nombre en adelante.
4. **La base del POS, de esa copia, con el dueño,** en la misma ventana:

   ```
   cd C:\PapeleriaPos-paquete
   mkdir base
   .\PapeleriaPos.Herramientas.exe importar-eleventa --servidor 127.0.0.1 --ruta "$base\PDVDATA-ENSAYO.FDB" --usuario SYSDBA --salida "base\pos-$(Get-Date -Format yyyy-MM-dd)-importada.db" --duenio <su usuario o su número en eleventa>
   powershell -ExecutionPolicy Bypass -File "C:\Program Files\PapeleriaPos\Servicio\restaurar.ps1" -Carpeta C:\PapeleriaPos-paquete\base -Respaldo 1 -Si
   ```

   - Pide la clave y el PIN del dueño (4 cifras, dos veces). Trae el catálogo, las existencias, las ventas y los usuarios de
     eleventa: el dueño con todos los permisos y su PIN, los demás sin PIN.
   - Al final dice **el número del dueño en eleventa: anotarlo.** Una ruta que termina en `PDVDATA.FDB` no la acepta.
   - Si `restaurar.ps1` no dice «Se restauro el respaldo…», no se sigue
     ([qué significa cada código](pruebas-en-tienda.md#instalar-la-caja-2-para-el-piloto), paso 5).
   - Si salió bien: `Remove-Item -Recurse C:\PapeleriaPos-paquete\base`, y **se cierra esta ventana** (tiene la clave).
5. **El cajero:** en `C:\ProgramData\PapeleriaPos\servicio.json`, con el Bloc de notas como administrador, debajo del renglón de
   `"Caja"` se agrega `"Cajero": <el número del dueño>,`. Guardar y, en PowerShell como administrador,
   `Restart-Service PapeleriaPos`.
6. **La caja y los PIN:** abrir «Caja Papelería POS». Pide el usuario y el PIN del dueño y pregunta qué caja es esta PC:
   «Caja nueva», nombre `Caja 1`, «Dar de alta» (en esta PC es la caja principal: no pide letra, sus tickets salen sin letra,
   `000001`; 2026-11-22). Después, en Configuración › Usuarios y permisos, el dueño le pone su
   PIN a cada quien. La tienda sale con el nombre «Matriz»: así la deja la importación (pendiente de arreglar).

**Sale bien si,** en Edge:

- `http://localhost:5080/api/eleventa` dice `"bien": true` y en `origen` `127.0.0.1` con `…PDVDATA.FDB`;
- `http://localhost:5080/api/eleventa/envios` dice `"activo": false` y `"problema": null`;
- el precio y la existencia de cinco productos son los mismos en eleventa y en F3.

**Lo que se mira ese día, con eleventa vendiendo normal:**

- En el Administrador de tareas, la memoria y el procesador de `PapeleriaPos.Servicio`, de Firebird y de eleventa.
- Si eleventa se siente más lento cada 5 minutos, cuando el servicio lee.
- **Cerrar eleventa una vez con el servicio prendido:** qué hace su respaldo de salida, cuánto tarda y si al abrirlo otra vez
  `…/api/eleventa` sigue diciendo `"bien": true`. Se anota la hora y lo que diga.

**El celular,** si se va a probar: se da de alta desde la app (Ajustes › La conexión), con el celular en el Wi-Fi de la sucursal.

## 3. El ensayo contra la copia

Las ventas del ensayo son de prueba y van a la copia, `PDVDATA-ENSAYO-3.FDB`, nunca a la real. Se hace **con un solo usuario, el del dueño,**
con eleventa abierto con su turno del día y **con el turno propio**: el POS escribe en otra caja de eleventa, la «caja libre», y su
corte se hace en el POS ([la opción](pruebas-en-tienda.md#el-turno-propio-del-pos-en-eleventa)).

1. **El punto de partida, en papel:** en la caja, Configuración › Respaldos › «Respaldar ahora» y **el nombre exacto** del
   respaldo; en eleventa, **el folio del último ticket.**
2. **La copia, de hoy:** las que ya hay son de otro día (ver «Dónde va»), así que se hace otra como en el paso 2.3, con
   eleventa abierto y su turno del día, pero con el nombre **`PDVDATA-ENSAYO-3.FDB`** en el tercer bloque y en su revisión.
   Es el nombre que usa todo este paso (3.3, 3.4, 3.7 y 3.9). Si ese archivo ya existe, el tercer bloque se niega: entonces
   va `PDVDATA-ENSAYO-4.FDB`, y ese nombre en todos esos lugares.
3. **La caja libre, en la copia.** Una caja de eleventa que ninguna PC abra: **nunca la de esta PC** (la que se anotó en el
   paso 1). La base trae las cajas de la matriz, así que se elige otra de ellas. En PowerShell como administrador:

   ```
   cd C:\PapeleriaPos-paquete
   .\PapeleriaPos.Herramientas.exe cerrar-turno-eleventa --servidor 127.0.0.1 --ruta "C:\Program Files (x86)\AbarrotesMultiCaja\db\PDVDATA-ENSAYO-3.FDB" --usuario SYSDBA --caja <número>
   ```

   - **Revisar dos veces que la ruta termine en `PDVDATA-ENSAYO-3.FDB`.** Este comando acepta cualquier base, también
     `PDVDATA.FDB`: lo único que lo deja en la copia es la ruta escrita.
   - Pide la clave de Firebird sin que se vea. Enseña el turno abierto de esa caja en la copia: si lo hay y es viejo, pide
     escribir `CERRAR <número>` y lo cierra **en la copia**. Si dice que no tiene turno abierto, no hay nada que hacer.
   - Si dice que a esa caja «entraron hoy en eleventa», es la de esta PC (la copia es de hoy y trae su entrada): se elige otra.
   - **Se anota el número de la caja libre.**
4. **Apuntar a la copia, en tres cambios** (`servicio.json`, como administrador, cada uno con su `Restart-Service PapeleriaPos`):
   1. Solo `Base`, con `…\\PDVDATA-ENSAYO-3.FDB`. `…/api/eleventa` dice en `origen` `…PDVDATA-ENSAYO-3.FDB` y `"bien": true`;
      `…/api/eleventa/envios`, `"activo": false`. Si `origen` dice otra cosa, no se sigue.
   2. `"Caja"` con la caja libre y `"TurnoPropio": true`; si existe `"Cajas"`, se quita. `Escribir` sigue en `false`.
   3. `Escribir` en `true`. `…/api/eleventa/envios` dice `"activo": true` y en `destino` **`…PDVDATA-ENSAYO-3.FDB`** con la
      caja libre; `…/api/estado`, `"turnoPropioEleventa": true`. **Si `destino` dice `PDVDATA.FDB`, `Escribir` otra vez en
      `false` y reiniciar antes de cualquier venta.**
   4. El número de caja: uno o dos minutos después (la primera lectura), `…/api/eleventa` no trae en `avisos` «Eleventa no
      tiene la caja…». Si lo trae, el número está mal: `Escribir` en `false`, se corrige `Caja` y se empieza este paso otra vez.
      (El aviso viene desde el PR #194; con una versión de antes, una caja que no existe solo se nota porque todo espera con
      «Abre la caja en eleventa».) Si la caja libre en realidad la usa alguien, esto todavía no lo dice: se ve con el primer
      cobro (3.6).
5. **Esperar el respaldo del día:** `Get-ChildItem C:\ProgramData\PapeleriaPos\respaldos-eleventa\*ENSAYO*` enseña un `.fbk` de
   hoy (un `.tmp` es que sigue).
6. **Qué probar,** cada cosa una vez:
   - abrir el turno en el POS y una venta en efectivo: el ticket sale con el folio de eleventa, sin esperar; en la copia, la
     caja libre tiene un turno nuevo, abierto a esa hora, con ese ticket, y el turno de la caja de esta PC no cambia. **Si en
     vez de eso arriba sale el chip «Eleventa · 1 por mandar»,** se abre: si su panel dice «…tiene un turno abierto que no es
     de esta caja…» o «…se usó hace poco…», esa caja no está libre. `Escribir` en `false`, se elige otra con el 3.3 y se
     sigue desde el 3.4.2. Esa venta es de prueba: si se queda en la bandeja, se olvida al regresar (3.9.4);
   - una con un artículo común, una con mayoreo y una con descuento (Ctrl+D; el renglón, el total y el ticket dicen su
     porcentaje);
   - desde el PR de «Precio y descuento» (2026-11-22): una con un precio más alto (Ctrl+E, «Que quede en» más que lo que se
     cobra; lo autoriza el dueño) y, como dueño, una con F2 en el cobro (sin ticket); F1 en el cobro vende e imprime, y no
     abre nada más;
   - cancelar una venta y devolver parte de otra; una entrada (F7) y una salida (F8);
   - el lector y la impresora (dos tickets seguidos y una reimpresión; no hay cajón). Con lector por puerto COM hay que
     cerrar eleventa para que la caja lo tenga, y al terminar abrirlo otra vez
     ([cómo](pruebas-en-tienda.md#el-lector-de-la-caja-2-por-puerto-com-piloto-alfa));
   - varios tickets de 1 a 10 artículos, como en un día normal, para los tiempos;
   - **el corte del POS, en el POS** (Ctrl+S, el efectivo contado y el PIN): en la copia, el turno de la caja libre queda
     cerrado con su efectivo al cierre. Con el turno compartido esto no se podía ensayar contra una copia.

   No se puede probar aquí «eleventa que no contesta» (la regla de firewall de la otra guía no detiene una conexión dentro
   de la misma PC): se ensayó en la PC de desarrollo.
7. **Compararlo,** en otra ventana, a la par del 6 (después de cada cosa se escribe qué fue y Enter; «fin» termina):

   ```
   cd C:\PapeleriaPos-paquete
   .\PapeleriaPos.Herramientas.exe observar-eleventa --servidor 127.0.0.1 --ruta "C:\Program Files (x86)\AbarrotesMultiCaja\db\PDVDATA-ENSAYO-3.FDB" --usuario SYSDBA
   ```

8. **Juntar los datos** ([cómo](pruebas-en-tienda.md#juntar-los-datos-del-piloto)).
9. **Regresar,** en este orden, cada cambio con su reinicio y su revisión:
   1. Cerrar la caja.
   2. `Activo` y `Escribir` en `false`, **sin tocar `Base`.** `…/api/eleventa/envios` dice `"activo": false`, `"destino": null` y
      `"problema": null`.
   3. Solo entonces, `Base` otra vez con `…\\PDVDATA.FDB`, con los dos todavía en `false`. **`"Caja"` se queda con la caja
      libre y `"TurnoPropio"` en `true`:** con `Escribir` apagado no cambian nada, y si alguien lo prende antes del paso 5, lo
      del POS va a la caja libre y nunca al turno del eleventa de esta PC. `…/api/eleventa/envios` sigue en `"activo": false` y
      `"problema": null`.
   4. En la caja, Configuración › Respaldos › «Restaurar un respaldo»: **el que se anotó en el 1,** no el más reciente. Así el POS
      olvida las ventas del ensayo; si no, al ver la base real creería que eleventa se restauró y detendría el puente.
   5. `…/api/eleventa/envios` dice `"pendientes": 0`, `"porRevisar": 0` y `"enviadas": 0`. Si quedó un turno abierto del ensayo,
      se corta como dice el [7.4 de la otra guía](pruebas-en-tienda.md#el-ensayo-contra-una-copia).
   6. **Que a la base real no llegó nada:** en eleventa, después del folio anotado solo hay ventas de la tienda.
   7. `Remove-Item -Recurse -Force C:\ProgramData\PapeleriaPos\ensayo`. La copia `PDVDATA-ENSAYO-3.FDB` no se borra: está junto a
      la base real y ahí un error costaría la base.
   8. Para dejarlo leyendo hasta el paso 5: `Activo` en `true` (`Escribir` sigue en `false`) y reiniciar. `…/api/eleventa` dice
      en `origen` `…PDVDATA.FDB` y `"bien": true`. **No se vende en el POS** mientras `Escribir` esté apagado.

## 4. Antes de escribir en la real

Se decide con el dueño, con lo que salió del ensayo:

- lo de la copia cuadró con lo que deja eleventa (`observar-eleventa`);
- a la base real no llegó nada;
- se sabe qué hace el respaldo de salida de eleventa con el servicio prendido;
- el turno propio salió como se esperaba: un turno nuevo en la caja libre, que el corte del POS cerró;
- el lector y la impresora sirven en los dos programas.

## 5. La primera escritura en la base real

Con el dueño presente, en un rato tranquilo, y **con el turno propio**: el POS escribe en la caja libre, en un turno que abre y
cierra el puente, y el eleventa de esta PC sigue en su caja, con su turno y su corte, como siempre. Nunca en el turno del eleventa
de esta PC: cada venta de eleventa borraría de su corte lo que sumó el POS
([por qué](migracion-eleventa.md#el-turno-propio-2026-11-28)).

1. **Su respaldo:** uno de eleventa con su propia función.
2. **Sin turno abierto en el POS** y con `…/api/eleventa/envios` en `"pendientes": 0`: entrar con el dueño; si no pide abrir
   turno, el corte del [paso 2 de la otra guía](pruebas-en-tienda.md#empezar-a-escribir-en-la-base-real), y «Volver» sin
   abrirlo.
3. **La caja libre, en la base real:** el comando del paso 3.3 con `--ruta "C:\Program Files (x86)\AbarrotesMultiCaja\db\PDVDATA.FDB"`
   y la caja libre del ensayo. Si tiene un turno viejo abierto, `CERRAR <número>`. Si dice que a esa caja «entraron hoy en
   eleventa», la usa un eleventa: se elige otra.
   - **`CERRAR <número>` aquí escribe en la base real,** y puede ser la primera vez: antes de prender `Escribir` y antes del
     respaldo de eleventa que hace el servicio (el 5.5). Va después del respaldo del 5.1, así que se puede, pero entra en el
     visto bueno del dueño para la primera escritura en la real, que al 2026-12-03 sigue en «aún no» (dueño, 2026-12-02). Si
     la caja no tiene turno abierto, no se escribe nada.
4. **`servicio.json`, en dos cambios,** cada uno con `Restart-Service PapeleriaPos`:
   1. `"Caja"` con la caja libre y `"TurnoPropio": true` (sin `"Cajas"`; ya quedaron así en el 3.9.3, se revisa); `Activo` en
      `true` y `Escribir` todavía en `false`. `…/api/eleventa` dice en `origen` `…PDVDATA.FDB` y `"bien": true`.
   2. `Escribir` en `true`. `…/api/eleventa/envios` dice `"activo": true`, en `destino` **`…PDVDATA.FDB`** con la caja libre, y
      `"problema": null`; `…/api/estado`, `"turnoPropioEleventa": true`.
5. **Esperar el respaldo del día:** `eleventa-AAAA-MM-DD-PDVDATA.fbk` en `C:\ProgramData\PapeleriaPos\respaldos-eleventa`.
6. **Un cobro en el POS,** en efectivo, con el turno del POS abierto. En eleventa se revisa: el folio, el cajero, la existencia,
   y que la caja libre tiene un turno nuevo, abierto a esa hora, con esa venta. El turno del eleventa de esta PC no cambia.
7. **Una venta en eleventa y otra en el POS, alternadas, tres veces:** los folios van seguidos sin repetirse; a los 5 minutos
   la existencia es la misma en los dos; y cada turno conserva lo suyo (el de esta PC, lo vendido en eleventa; el de la caja
   libre, lo del POS).
8. **Los cortes, cada uno en su programa:** el del POS, en el POS (Ctrl+S, el efectivo contado y el PIN), con
   `…/api/eleventa/envios` en `"pendientes": 0`: cierra el turno de la caja libre en eleventa. El de eleventa, en eleventa,
   solo con lo vendido allá.
9. **Cerrar eleventa con el puente prendido** y abrirlo otra vez: `…/api/eleventa` sigue en `"bien": true` y el chip de la caja no
   dice «Detenido». Si lo dice, se anota la hora y lo que diga, y se vende en eleventa.

**Si arriba sale el chip «Eleventa · N por mandar»** y su panel (se abre con el chip) dice «…tiene un turno abierto que no es
de esta caja…», «…se usó hace poco…» o «…alguien entró a eleventa ahí…», el POS deja de escribirle (sigue vendiendo; lo
cobrado espera en la bandeja). Qué hacer en cada caso: [la otra guía](pruebas-en-tienda.md#el-turno-propio-del-pos-en-eleventa).
**Nunca se abre eleventa como la caja libre.**

## 6. Cada día del piloto

1. Abrir eleventa en la caja de esta PC, con su turno, como siempre: sigue siendo el oficial y, si algo falla, se vende ahí.
2. Abrir la caja del POS, abrir su turno y vender ahí. Solo efectivo. El primer cobro abre el turno del POS en la caja libre.
3. Si el chip de arriba dice algo del puente, tocarlo y leerlo.
4. Antes del corte: el chip sin pendientes. **El corte del POS, en el POS;** el de eleventa, en eleventa, solo con lo vendido
   allá.
5. En cada visita: [juntar los datos](pruebas-en-tienda.md#juntar-los-datos-del-piloto) y traer el .zip.

Lo que diga «por revisar» no pasa solo a eleventa: se anota a mano allá y se marca «Ya lo anoté en eleventa».

## 7. Regresar

- **En el momento:** se vende en eleventa, que está abierto al lado. No se cambia ninguna configuración. Lo pendiente del POS se
  queda en su bandeja y se manda cuando eleventa conteste.
- **Para apagar el puente:** sin turno abierto en el POS, `…/api/eleventa/envios` con `"pendientes": 0` y `"porRevisar": 0`;
  juntar los datos; `Activo` y `Escribir` en `false` y `Restart-Service PapeleriaPos`. Desde ahí no se vende en el POS
  ([el detalle](pruebas-en-tienda.md#regresar-o-terminar-el-piloto)). `"Caja"` se queda con la caja libre y `"TurnoPropio"`
  en `true`, como en el 3.9.3. Si el puente dejó un turno abierto en la caja libre, se cierra con el comando del paso 3.3
  sobre `PDVDATA.FDB`, **pero no el mismo día en que el puente lo abrió:** al abrirlo, el puente deja esa hora en la caja,
  como eleventa al entrar, y el comando se niega con «entraron hoy en eleventa». Aquí ese aviso no quiere decir que sea la
  caja de esta PC: es el puente. Se cierra al día siguiente; mientras, nunca se abre eleventa como la caja libre.
- **Si eleventa se dañara:** [restaurar un respaldo de eleventa](pruebas-en-tienda.md#restaurar-un-respaldo-de-eleventa-fbk),
  con el dueño.
- **Quitar el POS:** Configuración › Aplicaciones › «Papelería POS» › Desinstalar. No toca nada de eleventa.
