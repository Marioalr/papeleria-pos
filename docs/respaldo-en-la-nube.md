# La copia de los respaldos en la nube (Google Drive)

Cada día, la caja principal sube a Google Drive una copia de la base, **cerrada con un código**. Si la caja principal se roba, se quema o se le muere
el disco, con esa copia y la hoja del código se recupera la tienda hasta el último día cerrado.

- No se instala nada en la caja: lo hace el mismo programa.
- No cuesta: cabe en los 15 GB gratis de una cuenta de Google. No hay que comprar nada.
- Se deja listo **una sola vez** (unos 30 minutos). Después no hay que hacer nada; si algo falla, las cajas lo dicen.

Lo que se necesita:

- Una computadora con navegador (puede ser la de la casa) para los pasos 1 y 2.
- Un celular.
- La caja principal, con una cuenta de administrador de Windows, para el paso 3.
- Una impresora, para la hoja del código.

**Con dos sucursales:** una sola cuenta (paso 1) y un solo proyecto (paso 2) sirven para las dos. El paso 3 se hace en la caja principal de cada
sucursal, con el mismo cliente: cada una sube a su propia carpeta de Drive, con el nombre de su sucursal, y saca **su propia hoja**. La hoja de
una sucursal no abre las copias de la otra: hay una hoja por caja principal, y en cada una dice de qué sucursal es.

## 1. Una cuenta de Google solo para los respaldos

Se recomienda una cuenta **nueva y gratis**, que no se use para nada más:

- Si alguien llegara a sacar el permiso de la caja, solo vería las copias, no el correo ni las fotos de nadie.
- Los 15 GB gratis quedan enteros para las copias.

Cómo:

1. Entra a https://accounts.google.com/signup y escoge «Para mi uso personal».
2. Ponle una contraseña larga que no uses en otro lado, y tu número de celular para recuperarla.
3. Anota la cuenta y la contraseña donde guardas las demás. **No** la dejes abierta en las computadoras de la tienda.

No contrates ningún plan: lo gratis alcanza.

## 2. El proyecto en Google Cloud (modo «Personal»)

Esto le da permiso al programa para guardar **solo sus propias copias** en esa cuenta (el permiso `drive.file`: no ve nada más de la cuenta).
Hazlo con la cuenta de los respaldos abierta en el navegador.

1. Abre https://console.cloud.google.com/auth/overview/personal (la página del modo «Personal»). Si es la primera vez en Google Cloud, acepta las
   condiciones.
2. Deja que cree un proyecto nuevo (Google le pone un nombre como `personal-mode-app`; está bien).
3. En «Tipo de aplicación» escoge **«App de escritorio» («Desktop app»)**. Ponle de nombre `PapeleriaPos`. **No** marques la casilla de «AI-powered
   agent». Acepta las condiciones y dale «Continuar».
4. Sale el **ID de cliente** y el **secreto del cliente**. Dale **«Descargar JSON»** ahora: el secreto completo ya no se vuelve a mostrar. Ese
   archivo (`client_secret_….json`) se lleva a la caja principal en una USB y se borra al terminar el paso 3; con dos sucursales, al terminarlo
   en la caja principal de la segunda. Si no se puede descargar, copia el ID y el secreto en papel. No los publiques ni los mandes por WhatsApp
   o correo.
5. Enciende la API de Google Drive en ese mismo proyecto: abre https://console.cloud.google.com/flows/enableapi?apiid=drive.googleapis.com,
   revisa que arriba diga el proyecto del paso 2 y dale «Habilitar».
6. **Opcional, para autorizar desde el celular:** en https://console.cloud.google.com/auth/clients dale «Crear cliente». Si en el tipo aparece
   **«TVs y dispositivos de entrada limitada» («TVs and Limited Input devices»)**, crea uno llamado `PapeleriaPos celular`, descarga su JSON y
   úsalo en el paso 3 en lugar del del paso 4. Si ese tipo no aparece, no pasa nada: se usa el de escritorio.

Del modo «Personal», según Google: solo la cuenta que creó el proyecto puede autorizar, no pide verificación, no muestra el aviso de «app no
verificada» y el permiso no caduca a los 7 días. Ese modo no se puede cambiar después; si algún día hiciera falta otro, se hace otro proyecto.

## 3. Conectar la caja principal (una vez)

En la caja principal, fuera del horario de venta:

1. Abre PowerShell **como administrador** (clic derecho en Inicio › «Terminal (administrador)» o «Windows PowerShell (administrador)»).
2. Escribe, con el archivo JSON del paso 2 (por ejemplo, en la USB `E:`):

   ```powershell
   & "C:\Program Files\PapeleriaPos\Servicio\PapeleriaPos.Servicio.exe" nube-conectar --json "E:\client_secret_….json"
   ```

   Si lo trajiste en papel, en lugar de `--json` pon `--cliente "<ID de cliente>"`: el programa pide el secreto y no se ve al escribirlo. El
   secreto nunca va en la línea de la orden (se quedaría en el historial de PowerShell).
3. Según el cliente:
   - **Con el de «TVs y dispositivos de entrada limitada»:** sale un código y la dirección `google.com/device`. En tu celular entra a esa
     dirección **con la cuenta de los respaldos**, escribe el código y dale «Permitir».
   - **Con el de escritorio:** se abre el navegador de la caja. Entra **con la cuenta de los respaldos** y dale «Permitir». Cuando diga «Listo»,
     **cierra la sesión de Google en ese navegador** (y cierra el navegador): la cuenta no debe quedar abierta en la tienda.
4. Al terminar dice «Listo» y muestra el **código de recuperación** (8 grupos de 6 cifras). En el Escritorio queda
   `hoja-de-recuperacion-AAAA-MM-DD.html`: ábrelo, **imprímelo dos veces** y luego **borra el archivo** (y vacía la papelera de reciclaje).
   Si usaste `--json`, borra también ese archivo de la USB (y de la caja, si lo copiaste): el secreto ya quedó guardado en la caja. Con dos
   sucursales, de la caja bórralo ya, pero en la USB guárdalo hasta conectar la caja principal de la segunda y bórralo al terminar ahí.
5. En menos de una hora sube la primera copia, si ya hay un respaldo de un día cerrado. Para verla: en drive.google.com, con la cuenta de los
   respaldos, la carpeta **«Respaldos PapeleriaPos - (el nombre de la sucursal)»** tiene `pos-AAAA-MM-DD.db.cifrado`. El nombre de la sucursal
   sale de la base de esa caja, y también viene en la hoja.

Si dice que no se puede escribir en la carpeta de la base, PowerShell no se abrió como administrador: ciérralo y vuelve a empezar desde el paso
3.1 (todavía no se autorizó nada).

Si dice que Drive no dejó crear la carpeta, falta el paso 2.5 (la API de Drive) o se escogió otro proyecto: corrígelo y vuelve a correr el paso 3.

## 4. La hoja del código de recuperación

**Sin la hoja, las copias de la nube no se pueden abrir.** La caja guarda el código cerrado con Windows, pero si la caja se pierde, la hoja es lo
único que las abre.

- Una copia en tu casa y otra con alguien de confianza. **Nunca** en la tienda.
- No le tomes foto ni la mandes por WhatsApp o correo.
- Quien tenga la hoja **y** entre a la cuenta de los respaldos puede abrir las copias: cuídala como una llave.
- Si la pierdes (con la caja bien): quien te da soporte borra la conexión de la caja (`C:\ProgramData\PapeleriaPos\nube.json`) y vuelves a
  hacer el paso 3. Sale un código nuevo, otra hoja y otra carpeta en Drive con el mismo nombre. Las copias que ya estaban arriba siguen
  abriéndose solo con la hoja vieja; las nuevas, con la nueva.
- Volver a conectar (por ejemplo, si Google quitó el permiso) **no** cambia el código: sirve la misma hoja.
- Para volver a conectar hace falta otra vez el secreto del cliente, y el JSON ya se borró: en https://console.cloud.google.com/auth/clients
  abre el cliente que usaste (`PapeleriaPos` o `PapeleriaPos celular`) y dale «Add Secret» («Agregar secreto»). Con su ID y ese secreto nuevo
  usa `--cliente` en el paso 3.2 (el programa lo pide sin que se vea). Google deja hasta dos secretos por cliente; el viejo se puede desactivar
  después.

## 5. El simulacro: probar que la hoja sirve

Hazlo una vez, unos días después de conectar, y luego una vez al año (así también entras a la cuenta y Google no la da por abandonada: puede
borrar una cuenta gratis que pasa 2 años sin usarse).

1. En otra computadora que tenga el programa, entra a drive.google.com con la cuenta de los respaldos y descarga la copia más reciente de la carpeta
   de la sucursal que dice la hoja («Respaldos PapeleriaPos - …»).
2. Abre PowerShell como administrador y escribe:

   ```powershell
   & "C:\Program Files\PapeleriaPos\Servicio\PapeleriaPos.Servicio.exe" abrir-copia "<la copia descargada>"
   ```

3. Escribe el código de la hoja cuando lo pida. Debe decir «Listo… Revisada (su SHA-256 cuadra)» y dejar `pos-….db` junto a la copia.
4. Como es un simulacro, **no la restaures**: borra la base que salió y la copia descargada (tienen todo lo de la tienda) y cierra la sesión de
   Google en esa computadora.

Si un grupo del código está mal escrito, el programa dice cuál («El grupo 3 no está bien escrito»).

## 6. Lo que pasa cada día, solo

- La copia que sube es **la última del día**, ya cerrado: dos horas después del cierre de la tienda (Configuración › Tienda) o, si la caja se
  apagó antes, a la mañana siguiente. Si se juntaron varios días sin internet, sube solo la más reciente. Las copias de rescate (de una base
  dañada) nunca suben.
- Sin internet, lo vuelve a intentar cada cuarto de hora. Si se corta a la mitad, sigue desde donde se quedó.
- Sube con freno (512 KB por segundo de fábrica, en pedazos de 1 MB) para no estorbar a la caja. Como la caja principal se apaga en la noche, la
  copia del día casi siempre sube a la mañana siguiente, con la tienda abierta: con el freno, cada 100 MB de copia tardan unos 3 o 4 minutos.
- Si el reloj de la caja principal estuvo adelantado (copias «del futuro»), al corregirlo vuelve a subir la última copia de un día cerrado, una
  vez, y sigue como siempre.
- Allá se guardan las copias de los **últimos 30 días** y **una por mes** de los últimos 12 meses; las más viejas se borran para siempre (no pasan
  por la papelera de Drive, que gastaría espacio).
- Las cajas avisan en la franja de arriba:
  - «La copia a la nube no sube desde el …»: hay copias esperando y la última que subió (o la conexión, si nunca subió ninguna) es de hace 3
    días o más. Casi siempre es el internet de la caja principal.
  - «Google ya no deja subir la copia a la nube…»: alguien quitó el permiso o se cambió el proyecto. Vuelve a hacer el paso 3.
  - «La cuenta de Google de los respaldos se llenó…»: revisa en drive.google.com que en esa cuenta no haya otras cosas.

Se puede cambiar en `servicio.json` de la caja principal (quien da soporte): `Nube:Dias` (30), `Nube:Meses` (12), `Nube:AvisarALosDias` (3) y
`Nube:MaximoKBps` (512; 0 es sin freno).

## 7. Si se pierde la caja principal

1. En la computadora nueva, instala el programa como caja principal.
2. Descarga de Drive la copia más reciente (paso 5.1) y ábrela con la hoja (paso 5.2 y 5.3).
3. Restáurala como cualquier respaldo, como administrador:

   ```powershell
   powershell -ExecutionPolicy Bypass -File "C:\Program Files\PapeleriaPos\Servicio\restaurar.ps1" -Carpeta "<la carpeta donde quedó la base>"
   ```

4. Vuelve a conectar la nube en la computadora nueva (paso 3, con el mismo cliente y un secreto nuevo, como en el paso 4). Como es otra
   computadora, sale **un código nuevo y otra hoja**: guarda las dos hojas, la vieja abre las copias de antes. En Drive sale otra carpeta con el
   mismo nombre para las copias nuevas; la de antes se queda como está (ya no se limpia sola: bórrala a mano cuando ya no la necesites).

Lo que no se recupera es lo hecho después de la última copia que subió: normalmente, lo del día en que se perdió la caja.
