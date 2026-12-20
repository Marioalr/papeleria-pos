#Requires -RunAsAdministrator
<#
    Actualiza el servicio y la caja de esta PC con este paquete, sin perder la base ni la configuración de la PC
    (docs/pruebas-en-tienda.md, «Actualizar la caja 2 del piloto»). Se corre como administrador desde la carpeta del paquete
    nuevo, la que tiene servicio\ y caja\:

        powershell -ExecutionPolicy Bypass -File .\actualizar.ps1
        powershell -ExecutionPolicy Bypass -File .\actualizar.ps1 -Forzar

    Lo que hace, en orden:
    1. Dice qué versión hay y cuál trae el paquete (la de cada .exe). No pone una anterior ni la misma sin -Forzar.
    2. Revisa antes de tocar nada: que el servicio conteste, que la base no tenga el aviso de dañada, que el appsettings.json del
       programa no traiga ajustes propios de esta PC (esos van en C:\ProgramData\PapeleriaPos\servicio.json) y que haya espacio.
    3. Pide cerrar la caja (la venta que se está atendiendo se perdería) y espera a que se cierre; a la fuerza solo si se
       confirma o con -Forzar. Después revisa que la carpeta de la caja se deje cambiar de nombre (si está ocupada, espera hasta
       30 s): si no, termina sin cambiar nada y dice qué carpeta, quién la tiene (si se sabe) y qué hacer.
    4. Detiene el servicio con calma (90 s; si no, a la fuerza) y lo deja deshabilitado mientras cambia: así Windows no lo vuelve
       a arrancar a la mitad.
    5. Respalda en C:\ProgramData\PapeleriaPos\actualizaciones\<fecha>-<versión de antes>: la base (pos.db con su -wal, su -shm,
       su -journal, sus marcas y lo que deja el servicio al migrarla), la carpeta del servicio y la de la caja. Se guardan las últimas 3.
    6. Cambia las carpetas del programa por las del paquete, en C:\Program Files\PapeleriaPos. Un servicio instalado en otra
       carpeta (como se hacía antes) queda ahí, y su carpeta de antes ya no se usa. servicio.json no se toca (si no hay, se pone
       la plantilla, sin ajustes).
    7. Arranca el servicio y espera a que http://localhost:5080/api/estado conteste con la versión nueva.
    8. Ya contestando, abre en el firewall el 5082 (la red cifrada de las cajas y los celulares) para la red local, si no estaba: la
       misma regla que pone instalar-servicio.ps1. Si no puede, lo dice con qué hacer; por eso no regresa ni cambia cómo termina.
       También al terminar una actualización cortada y con «ya está instalada».
    9. Si no contesta, se detiene solo o la revisión de la base al arrancar dice que está dañada, regresa solo a la versión de
       antes: las carpetas y también la base del respaldo (las migraciones pudieron cambiarla). Dice dónde quedó el registro.

    Termina con 0 si quedó (o no había nada que hacer y el servicio contesta; también si no pudo abrir el 5082: lo dice), con 1 si no se
    actualizó (una revisión, se canceló o regresó a la de antes) y con 2 si quedó algo que no se puede arreglar solo sin arriesgar la
    base: no pudo regresar, una nota de una actualización cortada que no se lee o no se entiende, una versión nueva que pudo vender y no
    arranca, una restauración hecha después de la nota, la base que no está en su lugar con el servicio sin contestar, la misma versión
    con el servicio habilitado sin contestar, o un error que no se esperaba con el servicio sin quedar (ya empezado el cambio, o tras un
    corte). Con 2, lo último que dice es «NO VENDAS EN ESTA CAJA», el porqué y qué hacer.
    La regla (revisión del #323): si esta corrida tocó el servicio, o retomó una actualización cortada, y al salir el servicio no queda en
    marcha y habilitado, termina con 2 y lo dice así, aunque por lo demás fuera a terminar con 0 o 1.

    A media mudanza no actualiza nada (termina con 1, sin cambiar nada): si junto a la base está la marca pos.db.mudada, la base de
    esta PC se sacó para mudarla a otra PC y su servicio quedó detenido y deshabilitado a propósito (instalar-pc.ps1, «Sacar»). Con
    la marca el servicio no arranca: la versión nueva no contestaría. La mudanza se termina o se cancela con el instalador, que
    después actualiza.

    Con la misma versión ya puesta no se cambia nada, pero «ya está instalada» no es «se puede vender» (revisión del #345, nota 7): con el
    servicio habilitado, tiene que contestar con esa versión. Detenido, se arranca (lo mismo hace después el instalador), salvo sin la base
    en su lugar; en marcha o arrancando, se le espera hasta 2 minutos. Si no contesta, termina con 2. Deshabilitado no se toca: lo dice su
    «Ojo», y el instalador dice NO VENDAS. Sin la base en su lugar (pos.db) y con el servicio sin contestar, no se actualiza: la versión
    nueva empezaría con una vacía (notas 5 y 6). Si en esta PC hay bases guardadas (los respaldos del servicio, los de las actualizaciones
    o lo que apartó una restauración), dice dónde y termina con 2, sin seguir ni con -Forzar y sin sugerirlo; sin ninguna, aquí nunca se
    vendió, y con -Forzar se sigue sin respaldarla.

    Si se corta a la mitad (se va la luz, se cierra la ventana), correrlo otra vez con el paquete (o el instalador, que lo corre) lo
    resuelve con el respaldo de esa vez (auditoría 2, A12-03). Desde antes de deshabilitar el servicio hasta que queda como debe, deja la
    nota C:\ProgramData\PapeleriaPos\actualizando.txt con la fase, el respaldo y las versiones. Si se corta justo al cambiarla (queda
    solo la nueva, actualizando.txt.nueva, entera), primero se termina de poner. Al correr otra vez:
      - si la nota no se puede leer (se intenta unas veces) o no se entiende, no se toca nada ni se arranca a ciegas: termina con 2 (con 1,
        si el servicio contesta);
      - si el servicio está habilitado y contesta, o ya es otra versión que la de antes y la nueva de esa vez, esa vez ya pasó (al
        prender, la versión nueva pudo quedar bien y vender): la nota se quita sin regresar nada. Menos con la base a medio apartar o a
        medio poner (una vuelta atrás que se cortó): ahí la nota siempre vale;
      - si después de la nota se restauró un respaldo (restaurar.ps1 deja antes-de-restaurar-<fecha>), la base la puso esa restauración:
        no se toca nada y termina con 2;
      - si no se alcanzó a cambiar ningún programa, el servicio vuelve a quedar como estaba (habilitado y en marcha) y se actualiza;
      - si el servicio nuevo ya estaba puesto (y solo entonces), primero se intenta terminarla, con cualquier paquete: se pone la caja si faltaba (con el
        mismo paquete), se habilita, se arranca y se espera a que conteste. Si contesta, quedó; con un paquete más nuevo, se sigue con él;
      - si no contesta, lo que se hace con la base lo dice lo que hay en el disco desde que empezó el cambio (el contrato con la migración
        del servicio, 1C), nunca que el servicio esté deshabilitado ni la edad de la nota:
          con la marca de su migración (pos.db.migrando), la versión nueva nunca terminó de migrar y nadie vendió con esa base: regresa
          los programas y la base. Lo mismo con su aviso de que se negó a migrar por el tope (pos.db.migracion-sin-empezar), de después
          de esa vez y más nuevo que todos sus respaldos de antes de migrar;
          sin la marca y con su respaldo de antes de migrar (pos-…-antes-de-migrar-….db) más nuevo, o con respaldos de siempre hechos
          después, pudo vender con esa base: no se le pone la de antes. Se deja como está y termina con 2 (NO VENDAS); correrlo otra vez
          lo revisa de nuevo. Sin la marca ni ese respaldo, lo mismo si la base ya traía la marca antes de empezar (está en su respaldo):
          la nueva pudo terminar de migrar con el respaldo de antes de migrar de esa otra vez, sin hacer otro, y no tenerlo no prueba nada;
          sin nada de eso, la base no se migró: regresa solo los programas y la base se queda como está, con lo que tenga;
      - lo que se detiene así no frena para siempre a un paquete más nuevo que la versión nueva de esa vez: con él se sigue hacia
        adelante (un respaldo de lo que hay, como siempre, y se actualiza), que tampoco pone una base vieja. La nota de esa vez se queda
        hasta que la reemplaza la de ese respaldo: si una revisión de antes de tocar nada lo detiene, correrlo otra vez decide lo mismo.
        La de ese respaldo dice que va hacia adelante (adelante=<la versión de esa vez>) y guarda el modo de arranque de antes de esa vez:
        si se corta antes de cambiar ningún programa, no se arranca el servicio que no quedó ni se quita la nota, y se decide igual.
        Con el mismo paquete o uno menor, termina con 2;
      - a media vuelta atrás (o una que no pudo), la termina con el mismo respaldo como se había decidido, y después actualiza.
    Nunca se escribe encima de la base que hay: se aparta en el respaldo de esa vez («base-que-habia»), una sola vez por actualización (la
    nota guarda dónde), y se dice dónde quedó. Si se corta a media vuelta atrás y lo que hay junto a la base cambió (lo que se alcanzó a
    copiar, u otra base que alguien puso), tampoco se borra: se aparta dentro de esa carpeta (a-medio-poner-1, -2…). Esa carpeta se guarda 30 días; después cuenta como cualquier respaldo de los 3 que se guardan.
    Si regresar falla por algo pasajero (una carpeta ocupada, la versión de antes que tarda en contestar), se intenta otra vez; si no pudo,
    termina con 2 y el servicio queda deshabilitado, y correrlo otra vez lo vuelve a intentar con el mismo respaldo.

    -Forzar           Pone una versión anterior o la misma, cierra la caja sin preguntar y sigue aunque no pase una revisión del
                      paso 2 (cada una dice qué pasa con -Forzar), menos sin la base en su lugar y con bases guardadas.
    -Puerto           El del servicio, si se cambió en servicio.json (Urls). Por omisión, 5080.
    -MinutosDeEspera  Lo más que se espera a que conteste la versión nueva (las migraciones de una base grande). Por omisión, 10.

    No lee ni escribe la clave de eleventa: va solo en la variable de entorno del servicio, y actualizar no cambia el servicio
    (solo la ruta de su programa, sin borrarlo).

    Los mensajes van sin acentos: así se leen igual en cualquier consola y en el registro de GitHub Actions.
#>
param(
    [switch]$Forzar,
    [int]$Puerto = 5080,
    [int]$MinutosDeEspera = 10
)

$ErrorActionPreference = 'Stop'
# Sin la barra de avance de Windows PowerShell en cada consulta a api/estado (la hace lenta).
$ProgressPreference = 'SilentlyContinue'

$nombre = 'PapeleriaPos'
$reglaCifrado = 'Papeleria POS - cajas cifrado'
$paquete = $PSScriptRoot
$datos = Join-Path $env:ProgramData 'PapeleriaPos'
$programa = Join-Path $env:ProgramFiles 'PapeleriaPos'
$carpetaServicio = Join-Path $programa 'Servicio'
$carpetaCaja = Join-Path $programa 'Caja'
$base = Join-Path $datos 'pos.db'
$configuracion = Join-Path $datos 'servicio.json'
$actualizaciones = Join-Path $datos 'actualizaciones'
$respaldosDelServicio = Join-Path $datos 'respaldos'
# Mientras se cambia el programa (ver arriba): si se queda, esa vez se cortó. Junto a la de la mudanza (mudanza-sacando.txt).
$notaDeActualizacion = Join-Path $datos 'actualizando.txt'
# La que la va a reemplazar, mientras se escribe (Escribir-Nota).
$notaNueva = "$notaDeActualizacion.nueva"
$estadoUrl = "http://localhost:$Puerto/api/estado"
# La base con su -wal y su -shm (o su -journal), y las marcas de la base contra apagones: se respaldan, se apartan y se regresan juntas,
# tal como estaban. Un diario viejo junto a otra base se aplicaría sobre ella al abrirla (el #326 también lo mueve con la base).
$archivosDeLaBase = @('pos.db', 'pos.db-wal', 'pos.db-shm', 'pos.db-journal', 'pos.db.en-uso', 'pos.db.danada')
# Lo que deja el servicio junto a la base al migrarla (MigracionConRespaldo, 1C): su marca mientras migra, la copia de su respaldo mientras
# la pone, la base a medio migrar que apartó, la cuenta de respaldos antes de migrar desde la última migración que terminó y el aviso de
# que se negó a hacer otro por el tope (sin empezar a migrar). Todo habla de
# la base que tiene al lado: se respalda, se aparta y se regresa con ella. Junto a otra base, la marca o la cuenta harían que la siguiente
# migración tomara por suyo un respaldo que no es de ella.
$deLaMigracion = @('pos.db.migrando', 'pos.db.regresando*', 'migracion-cortada', 'pos.db.respaldos-sin-migrar', 'pos.db.migracion-sin-empezar')
# El aviso del tope (acuerdo con 1C, tercera revisión del #323): el servicio lo escribe cada vez que se niega a hacer otro respaldo de antes
# de migrar, sin haber empezado a migrar, y lo quita al hacer uno nuevo y al terminar. Solo cuenta su fecha.
$migracionSinEmpezar = 'pos.db.migracion-sin-empezar'
# El respaldo que hace el servicio antes de migrar (pos-AAAA-MM-DD-antes-de-migrar-….db, Respaldos.AntesDeMigrar): es de la base de
# antes, la que hace falta para regresar a mano. No se aparta con los de la versión nueva.
$antesDeMigrar = 'antes-de-migrar'
$segundosParaDetener = 90
$conservar = 3
# Mientras se respalda: si se queda en la carpeta de una actualización, ese respaldo está a medias y no cuenta entre los que se guardan.
$marcaDeRespaldoAMedias = 'respaldo-a-medias.txt'
# Donde se aparta la base que había antes de poner la de un respaldo (en la carpeta de esa actualización, una vez por actualización).
$baseQueHabia = 'base-que-habia'
# Dentro de esa carpeta, lo que había junto a la base al retomar una vuelta atrás que ya la había apartado (Restaurar-Base).
$aMedioPoner = 'a-medio-poner'
# Lo que se guarda una carpeta con una base apartada sin contar entre las últimas $conservar; después cuenta como cualquier respaldo.
$diasDeBaseApartada = 30
# Las veces que se intenta regresar a lo de antes antes de rendirse: una carpeta ocupada o una versión que tarda en contestar pasan.
$intentosParaRegresar = 3
# Las veces que se intenta leer la nota (otro programa, como el antivirus, puede tenerla abierta un momento).
$intentosParaLeerLaNota = 5
# Lo que se espera a que conteste el servicio ya puesto, con la misma versión («ya está instalada»; lo mismo que espera el instalador).
$segundosParaContestar = 120
$fasesDeLaNota = @('respaldando', 'cambiando', 'regresando', 'regresado', 'no-regreso')
# Las de una vuelta atrás: llevan lo que se decidió de la base (conbase) y hasta dónde se llegó con ella.
$fasesDeRegreso = @('regresando', 'regresado', 'no-regreso')
# Hasta dónde se llegó al poner la base de un respaldo (Restaurar-Base); con los dos primeros, lo que hay junto a la base no es una base entera.
$estadosDeLaBase = @('apartando', 'poniendo', 'puesta')
$estadosAMedias = @('apartando', 'poniendo')
$utf8 = New-Object System.Text.UTF8Encoding $false

# ── El registro: en la consola y, en cuanto existe la carpeta de esta actualización, en su actualizar.log ──

$script:bitacora = $null
$script:pendiente = New-Object System.Collections.Generic.List[string]

function Escribir([string]$texto = '', [string]$color = '') {
    if ($color) { Write-Host $texto -ForegroundColor $color } else { Write-Host $texto }
    $linea = '{0:HH:mm:ss} {1}' -f (Get-Date), $texto
    if ($script:bitacora) { [IO.File]::AppendAllText($script:bitacora, $linea + "`r`n", $utf8) } else { $script:pendiente.Add($linea) }
}

# Sale sin haber cambiado nada (una revisión, o se canceló). Lo que dijo queda en actualizaciones\no-se-actualizo.log (el de la vez anterior
# se reemplaza): la carpeta de la actualización aún no existe y el instalador enseña solo los últimos 3 renglones. En una PC sin nada de
# Papelería POS no se crea nada.
function Terminar([string]$porque, [int]$codigo = 1) {
    if (-not $script:bitacora -and (Test-Path -LiteralPath $datos)) {
        try {
            New-Item -ItemType Directory -Force -Path $actualizaciones | Out-Null
            $registro = Join-Path $actualizaciones 'no-se-actualizo.log'
            [IO.File]::WriteAllLines($registro, $script:pendiente, $utf8)
            $script:bitacora = $registro
            Escribir "El registro: $registro."
        } catch { }
    }
    # Con 2, el porqué (NO VENDAS) va al final: es lo último que se lee.
    if ($codigo -lt 2) { Escribir $porque 'Red' }
    if ($script:yaSeRetomo) {
        # Lo que se habia cortado ya se termino o se regreso en esta corrida: eso si cambio.
        Escribir $script:yaSeRetomo
    } else {
        Escribir 'No se cambio nada.'
    }
    if ($codigo -ge 2) { Escribir $porque 'Red' } else { $codigo = Revisar-Al-Salir $codigo }
    # Con un final que ya dijo cómo quedó: Al-Interrumpirse (el finally) no agrega nada.
    $script:terminado = $true
    exit $codigo
}
$script:yaSeRetomo = $null

# Sale a propósito ya empezado el cambio: el servicio queda como lo dejó cada camino (ver el final del script).
$script:terminado = $false
function Salir([int]$codigo) {
    $codigo = Revisar-Al-Salir $codigo
    $script:terminado = $true
    exit $codigo
}

# La regla de cómo se sale (revisión del #323, tercera vuelta): si esta corrida tocó el servicio ($script:tocado: lo deshabilitó, o
# encontró la nota de una actualización que se cortó) y al salir no queda en marcha y habilitado, la salida es 2 y lo último que se lee
# es «NO VENDAS EN ESTA CAJA» con el porqué ($script:porQueNoVender, o el de siempre). Un servicio que ya estaba así y que no se tocó lo
# dice «Ya esta instalada» con su «Ojo», como antes.
$script:tocado = $false
$script:porQueNoVender = $null
function Como-Quedo-El-Servicio {
    $ahora = $null
    try { $ahora = Get-Service -Name $nombre -ErrorAction Stop } catch { return $null }
    $falta = @()
    if ($ahora.Status -ne 'Running') { $falta += 'detenido' }
    if ($ahora.StartType -eq 'Disabled') { $falta += 'deshabilitado' }
    if ($falta.Count -eq 0) { return $null }
    $falta -join ' y '
}
function Revisar-Al-Salir([int]$codigo) {
    if ($codigo -ge 2 -or -not $script:tocado) { return $codigo }
    $como = Como-Quedo-El-Servicio
    if (-not $como) { return $codigo }
    $porque = $script:porQueNoVender
    if (-not $porque) { $porque = 'al volver a correr el instalador (o actualizar.ps1 con este paquete) se termina lo que quedo a medias o se regresa con su respaldo' }
    Escribir "NO VENDAS EN ESTA CAJA: el servicio quedo $como; $porque." 'Red'
    2
}

function Mensaje([System.Management.Automation.ErrorRecord]$registro) {
    $ex = $registro.Exception
    while ($ex.InnerException) { $ex = $ex.InnerException }
    $ex.Message
}

# ── Versiones, carpetas y el servicio ──

function Leer-Version([string]$exe) {
    if (-not (Test-Path -LiteralPath $exe -PathType Leaf)) { return $null }
    $info = (Get-Item -LiteralPath $exe).VersionInfo
    # El .exe de .NET lleva la versión de su .dll; si no la trajera, se lee de ella.
    $dll = [IO.Path]::ChangeExtension($exe, '.dll')
    if (-not $info.ProductVersion -and (Test-Path -LiteralPath $dll -PathType Leaf)) { $info = (Get-Item -LiteralPath $dll).VersionInfo }
    $numero = New-Object System.Version -ArgumentList $info.FileMajorPart, $info.FileMinorPart, $info.FileBuildPart, $info.FilePrivatePart
    # «1.0.57+abc123…»: la parte de antes del + es la que dice api/estado.
    $texto = ''
    if ($info.ProductVersion) { $texto = ($info.ProductVersion -split '\+')[0].Trim() }
    if (-not $texto) { $texto = '{0}.{1}.{2}' -f $numero.Major, $numero.Minor, $numero.Build }
    [pscustomobject]@{ Numero = $numero; Texto = $texto }
}

function Texto($version) { if ($version) { $version.Texto } else { 'desconocida' } }

function Misma-Carpeta([string]$a, [string]$b) {
    [IO.Path]::GetFullPath($a).TrimEnd('\') -eq [IO.Path]::GetFullPath($b).TrimEnd('\')
}

function Servicio-Instalado {
    $cim = Get-CimInstance -ClassName Win32_Service -Filter "Name='$nombre'"
    if (-not $cim) { return $null }
    Servicio-De ([string]$cim.PathName) ([string]$cim.StartMode) ([string]$cim.State)
}

# El servicio con esa ruta (como la guarda Windows, con sus comillas), su modo de arranque y su estado.
function Servicio-De([string]$ruta, [string]$modo, [string]$estado) {
    if ($ruta -match '^\s*"([^"]+)"') { $exe = $Matches[1] } elseif ($ruta -match '^\s*(.+?\.exe)') { $exe = $Matches[1] } else { $exe = $ruta.Trim() }
    [pscustomobject]@{ Ruta = $ruta; Exe = $exe; Carpeta = (Split-Path -Parent $exe); Modo = $modo; Estado = $estado }
}

# ── El puerto cifrado en el firewall ──

# Si está la regla del firewall con ese nombre.
function Regla-Esta([string]$cual) {
    netsh advfirewall firewall show rule name="$cual" | Out-Null
    $esta = $LASTEXITCODE -eq 0
    $global:LASTEXITCODE = 0
    $esta
}

# El 5082 (TLS) para la red local, si falta y esta PC tiene el servicio (auditoria 2, 2G): la misma regla que instalar-servicio.ps1 e
# instalar-pc.ps1. Actualizado a mano con este script, nadie mas la abre, y sin ella las otras cajas y los celulares no entran por la red
# cifrada. Nunca detiene la actualizacion: si no se puede, lo dice con que hacer. Se queda aunque despues se regrese a una version sin
# TLS (ahi no escucha nada); se quita al desinstalar (instalar-servicio.ps1 -Quitar).
function Abrir-El-Cifrado {
    $antes = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    $dijo = ''
    try {
        if (-not (Servicio-Instalado) -or (Regla-Esta $reglaCifrado)) { return }
        $dijo = @(netsh advfirewall firewall add rule name="$reglaCifrado" dir=in action=allow protocol=TCP localport=5082 remoteip=localsubnet profile=any 2>&1 |
            ForEach-Object { "$_".Trim() } | Where-Object { $_ }) -join ' '
        if (Regla-Esta $reglaCifrado) {
            Escribir "Firewall: se abrio el 5082 para la red local, cifrado ($reglaCifrado)."
            Otro-Firewall
            return
        }
    } catch {
        $dijo = "$dijo $(Mensaje $_)".Trim()
    } finally {
        $ErrorActionPreference = $antes
        $global:LASTEXITCODE = 0
    }
    Escribir 'AVISO: no se pudo abrir en el firewall el puerto cifrado (5082): las otras cajas y los celulares no entran por la red cifrada hasta abrirlo.' 'Yellow'
    if ($dijo) { Escribir "  Lo que dijo netsh: $dijo" 'Yellow' }
    Escribir '  Para abrirlo, en PowerShell como administrador:' 'Yellow'
    Escribir "  netsh advfirewall firewall add rule name=`"$reglaCifrado`" dir=in action=allow protocol=TCP localport=5082 remoteip=localsubnet profile=any" 'Yellow'
    Otro-Firewall
}

# Otro firewall (el de un antivirus) puede mandar sobre el de Windows. Lo dice Windows Security, en Windows 10 y 11 (no en Windows Server):
# si no se puede saber, no se dice nada.
function Otro-Firewall {
    try {
        $otros = @(Get-CimInstance -Namespace 'root/SecurityCenter2' -ClassName FirewallProduct -ErrorAction Stop |
            ForEach-Object { "$($_.displayName)".Trim() } | Where-Object { $_ })
    } catch { return }
    if ($otros.Count -eq 0) { return }
    Escribir "Ojo: esta PC tiene otro firewall ($($otros -join ', ')). Abre ahi tambien el puerto TCP 5082 para la red local: hasta abrirlo, las otras cajas y los celulares no entran por la red cifrada." 'Yellow'
}

# ── La nota de la actualización en curso (actualizando.txt) ──

# Que la nueva (.nueva) se haya terminado de escribir: su último renglón es «completa=si» (Escribir-Nota).
function Nota-Completa([string]$ruta) {
    try {
        $renglones = @([IO.File]::ReadAllLines($ruta, [Text.Encoding]::UTF8) | Where-Object { $_.Trim() })
        return ($renglones.Count -gt 0 -and $renglones[-1].Trim() -eq 'completa=si')
    } catch { return $false }
}

# Escribir-Nota cambia la nota con [IO.File]::Replace, que en Windows son dos pasos: primero la de antes cambia de nombre
# (actualizando.txt~RF….TMP) y luego la nueva (.nueva) toma su lugar. Un corte entre los dos deja solo esas dos, sin actualizando.txt.
# La nueva ya estaba entera en el disco antes del primer paso: se termina de poner, como si el cambio hubiera acabado (es lo que esa
# corrida ya había decidido, y todavía no hacía nada de esa fase). Lo mismo con la primera nota, que se pone con [IO.File]::Move. Una
# .nueva sin «completa=si» se cortó mientras se escribía, antes de cambiar nada: no cuenta. Con la nota en su lugar, una .nueva nunca
# llegó a ponerse. Lo que sobra (esa .nueva, la de antes con el nombre de Windows) se borra. Devuelve qué leer: la nota, la nueva si no se
# pudo poner en su lugar (ni intentándolo unas veces), o nada.
function Acabar-De-Cambiar-La-Nota {
    if (-not (Test-Path -LiteralPath $notaDeActualizacion -PathType Leaf)) {
        if (-not (Test-Path -LiteralPath $notaNueva -PathType Leaf)) { return $null }
        if (-not (Nota-Completa $notaNueva)) {
            Remove-Item -LiteralPath $notaNueva -Force -ErrorAction SilentlyContinue
            return $null
        }
        # Otro programa (el antivirus) puede tenerla abierta un momento: se intenta unas veces, como al leerla (revisión del #345, nota 2).
        $falla = $null
        for ($intento = 1; $intento -le $intentosParaLeerLaNota; $intento++) {
            try { [IO.File]::Move($notaNueva, $notaDeActualizacion); $falla = $null; break }
            catch {
                $falla = Mensaje $_
                if ($intento -lt $intentosParaLeerLaNota) { Start-Sleep -Seconds 1 }
            }
        }
        if ($falla) {
            Escribir "  La nota $notaDeActualizacion se corto mientras se cambiaba, y la nueva no se pudo poner en su lugar ($intentosParaLeerLaNota veces: $falla): se lee de $notaNueva."
            return $notaNueva
        }
        Escribir "  La nota $notaDeActualizacion se corto mientras se cambiaba: se puso la nueva, que estaba entera."
    }
    Remove-Item -LiteralPath $notaNueva -Force -ErrorAction SilentlyContinue
    Quitar-Restos-Del-Cambio
    $notaDeActualizacion
}

# La de antes con el nombre que le pone Windows al cambiarla (Acabar-De-Cambiar-La-Nota): sobra en cuanto hay nota, o ya no hay.
function Quitar-Restos-Del-Cambio {
    Get-ChildItem -LiteralPath (Split-Path -Parent $notaDeActualizacion) -File -Force -Filter "$(Split-Path -Leaf $notaDeActualizacion)~RF*.TMP" -ErrorAction SilentlyContinue |
        Remove-Item -Force -ErrorAction SilentlyContinue
}

# Nada si no está. Si está: Claves («clave=valor»), cuándo se escribió y de dónde se leyó (Ruta: la nota, o la nueva si no se pudo poner en
# su lugar); si no se pudo leer ni intentándolo unas veces (otro programa la tiene, un error del disco), Falla dice por qué. «No se pudo
# leer» no es «no se entiende»: no se sabe qué dice.
function Leer-Nota {
    $ruta = Acabar-De-Cambiar-La-Nota
    if (-not $ruta) { return $null }
    $falla = $null
    for ($intento = 1; $intento -le $intentosParaLeerLaNota; $intento++) {
        try {
            $claves = @{}
            foreach ($renglon in [IO.File]::ReadAllLines($ruta, [Text.Encoding]::UTF8)) {
                $igual = $renglon.IndexOf('=')
                if ($renglon.StartsWith('#') -or $igual -le 0) { continue }
                $claves[$renglon.Substring(0, $igual).Trim()] = $renglon.Substring($igual + 1).Trim()
            }
            return [pscustomobject]@{ Claves = $claves; Escrita = (Get-Item -LiteralPath $ruta).LastWriteTime; Falla = $null; Ruta = $ruta }
        } catch {
            $falla = Mensaje $_
            if ($intento -lt $intentosParaLeerLaNota) { Start-Sleep -Seconds 2 }
        }
    }
    Escribir "  No se pudo leer $ruta ($intentosParaLeerLaNota veces): $falla"
    [pscustomobject]@{ Claves = @{}; Escrita = $null; Falla = $falla; Ruta = $ruta }
}

# Que diga lo que hace falta para retomarla: una fase que este script conoce y, ya pasado el respaldo, su carpeta, las versiones y la ruta
# del servicio. Lo que se decidió de la base en una vuelta atrás (conbase), si viene, «si» o «no»; hasta dónde se llegó con ella (base), si viene, apartando,
# poniendo o puesta; la versión de la que se seguía hacia adelante (adelante), si viene, una versión.
function Nota-Se-Entiende($nota) {
    $fase = [string]$nota['fase']
    if ($fase -notin $fasesDeLaNota) { return $false }
    if ($nota['conbase'] -and $nota['conbase'] -notin @('si', 'no')) { return $false }
    if ($nota['base'] -and $nota['base'] -notin $estadosDeLaBase) { return $false }
    if ($nota['adelante'] -and -not ($nota['adelante'] -as [version])) { return $false }
    if ($fase -eq 'respaldando') { return $true }
    [bool]($nota['respaldo'] -and $nota['anterior'] -and $nota['nueva'] -and $nota['ruta'])
}

# Con lo de esta actualización y esa fase. Primero a un archivo aparte (.nueva), ya en el disco y con «completa=si» al final, y luego en
# lugar de la nota: un corte a la mitad no deja una nota a medias. Si se corta mientras Windows la cambia, Leer-Nota la termina de poner.
# En una vuelta atrás, también lo que se decidió de la base (conbase) y, si se puso la de un respaldo, dónde se apartó la que había y hasta
# dónde se llegó («base»: apartando, poniendo, puesta; Restaurar-Base). Hacia adelante (Detener-O-Seguir), la versión de esa vez, que no
# quedó («adelante»).
function Escribir-Nota([string]$fase) {
    $arranco = ''
    if ($script:arranque) { $arranco = $script:arranque.ToString('o') }
    $desde = ''
    if ($script:inicioDelCambio) { $desde = $script:inicioDelCambio.ToString('o') }
    $lineas = @(
        '# Papeleria POS: actualizar.ps1 esta cambiando el programa de esta PC. Si esto se queda, esa vez se corto: al correrlo otra vez (o el instalador) se termina o se regresa con su respaldo.',
        "fase=$fase",
        "respaldo=$($script:respaldo)",
        "anterior=$($script:anterior)",
        "nueva=$nueva",
        "ruta=$($servicio.Ruta)",
        "modo=$($servicio.Modo)",
        "caja=$(if ($cajaInstalada) { 'si' } else { 'no' })",
        "danada=$(if ($yaDanada) { 'si' } else { 'no' })",
        "conservardanada=$(if ($script:conservarDanada) { 'si' } else { 'no' })",
        "desde=$desde",
        "arranco=$arranco",
        "conbase=$($script:conBase)",
        "apartada=$($script:apartada)",
        "base=$($script:estadoBase)",
        "adelante=$($script:adelanteDe)")
    if ($script:conListaDeRespaldos) { $lineas += "respaldos=$($script:respaldosDeAntes -join '|')" }
    $lineas += 'completa=si'
    $temporal = $notaNueva
    $bytes = $utf8.GetBytes(($lineas -join "`r`n") + "`r`n")
    $flujo = New-Object IO.FileStream -ArgumentList $temporal, ([IO.FileMode]::Create), ([IO.FileAccess]::Write), ([IO.FileShare]::None), 4096, ([IO.FileOptions]::WriteThrough)
    try { $flujo.Write($bytes, 0, $bytes.Length); $flujo.Flush($true) } finally { $flujo.Dispose() }
    # Sin copia de la de antes: [NullString], porque $null llegaría como texto vacío.
    if (Test-Path -LiteralPath $notaDeActualizacion) { [IO.File]::Replace($temporal, $notaDeActualizacion, [NullString]::Value) }
    else { [IO.File]::Move($temporal, $notaDeActualizacion) }
    $script:fase = $fase
}
$script:fase = $null

# Si no se pudo quitar (la nota o su nueva), se dice: la siguiente vez se ve que ya no vale (el servicio habilitado y contestando).
function Quitar-Nota {
    # La nueva primero: si se quedara sin la nota, la siguiente vez se pondría en su lugar (Acabar-De-Cambiar-La-Nota; revisión del #345,
    # nota 1).
    if (Test-Path -LiteralPath $notaNueva) {
        try { Remove-Item -LiteralPath $notaNueva -Force -ErrorAction Stop }
        catch { Escribir "  (No se pudo quitar ${notaNueva}: $(Mensaje $_). La siguiente vez se pone en lugar de la nota, y se ve que esa actualizacion ya termino.)" }
    }
    if (Test-Path -LiteralPath $notaDeActualizacion) {
        try { Remove-Item -LiteralPath $notaDeActualizacion -Force -ErrorAction Stop }
        catch { Escribir "  (No se pudo quitar la nota ${notaDeActualizacion}: $(Mensaje $_). La siguiente vez se ve que esa actualizacion ya termino.)" }
    }
    Quitar-Restos-Del-Cambio
    $script:fase = $null
}

# Las carpetas de los respaldos del servicio: «respaldos» junto a la base y, si servicio.json dice otra (Respaldos:Carpeta, una USB), esa;
# una relativa, junto a la base. Ahí deja también el suyo de antes de migrar (1C: primero en la de servicio.json). Si servicio.json no se
# pudo leer o su carpeta no está (la USB, quitada), $script:respaldosSinRevisar lo dice: lo que no se vio no prueba nada.
function Carpetas-De-Respaldos {
    $script:respaldosSinRevisar = $null
    $carpetas = @($respaldosDelServicio)
    if (Test-Path -LiteralPath $configuracion) {
        $ajustes = Leer-Ajustes $configuracion
        if ($null -eq $ajustes) { $script:respaldosSinRevisar = "no se pudo leer $configuracion para ver en que carpeta respalda el servicio" }
        elseif ([string]$ajustes['Respaldos:Carpeta']) {
            $otra = ([string]$ajustes['Respaldos:Carpeta']).Trim()
            if (-not [IO.Path]::IsPathRooted($otra)) { $otra = Join-Path $datos $otra }
            if (Test-Path -LiteralPath $otra -PathType Container) { $carpetas += $otra }
            else { $script:respaldosSinRevisar = "no esta la carpeta de respaldos de servicio.json ($otra)" }
        }
    }
    @($carpetas | Where-Object { Test-Path -LiteralPath $_ -PathType Container } | Select-Object -Unique)
}
$script:respaldosSinRevisar = $null

# Las bases guardadas en esta PC, la más nueva primero: los respaldos del servicio (pos-*.db, en sus carpetas), las de las actualizaciones
# (su respaldo, la que se apartó y lo que se apartó a medio poner) y la que apartó una restauración (antes-de-restaurar-*). Sin las vacías.
function Bases-Guardadas {
    $bases = @(foreach ($carpeta in (Carpetas-De-Respaldos)) { Get-ChildItem -LiteralPath $carpeta -File -Filter 'pos-*.db' -ErrorAction SilentlyContinue })
    if (Test-Path -LiteralPath $actualizaciones) { $bases += @(Get-ChildItem -LiteralPath $actualizaciones -Recurse -File -Filter 'pos.db' -ErrorAction SilentlyContinue) }
    foreach ($antes in @(Get-ChildItem -LiteralPath $datos -Directory -Filter 'antes-de-restaurar-*' -ErrorAction SilentlyContinue)) {
        $bases += @(Get-ChildItem -LiteralPath $antes.FullName -Recurse -File -Filter 'pos.db' -ErrorAction SilentlyContinue)
    }
    @($bases | Where-Object { $_.Length -gt 0 } | Sort-Object LastWriteTime -Descending)
}

# Los nombres de los respaldos que ya estaban antes de arrancar la versión nueva, para no depender solo de LastWriteTime si el reloj
# de la PC retrocede.
function Respaldos-Existentes {
    $nombres = @(@(foreach ($carpeta in (Carpetas-De-Respaldos)) {
        Get-ChildItem -LiteralPath $carpeta -File -Filter 'pos-*' | ForEach-Object { $_.Name }
    }) | Select-Object -Unique)
    if ($script:respaldosSinRevisar) {
        $script:respaldosDeAntes = @()
        $script:conListaDeRespaldos = $false
    } else {
        $script:respaldosDeAntes = $nombres
        $script:conListaDeRespaldos = $true
    }
}
$script:respaldosDeAntes = @()
$script:conListaDeRespaldos = $false

# Los respaldos de siempre (el del día, el de un corte, uno a mano) hechos después de $desde: solo los hace un servicio que ya arrancó y
# trabajó con la base. El de antes de migrar no cuenta: lo hace también una versión que no llega a arrancar.
function Respaldos-Despues([datetime]$desde, [switch]$SoloPorFecha) {
    @(foreach ($carpeta in (Carpetas-De-Respaldos)) {
        Get-ChildItem -LiteralPath $carpeta -File -Filter 'pos-*.db' | Where-Object {
            $_.Name -notlike "*-$antesDeMigrar-*" -and (
                (-not $SoloPorFecha -and $script:conListaDeRespaldos -and $script:respaldosDeAntes -notcontains $_.Name) -or
                $_.LastWriteTime -gt $desde
            )
        }
    })
}

# Los respaldos que hace el servicio antes de migrar (1C: pos-AAAA-MM-DD-antes-de-migrar-HHmmss[-N].db) después de $desde: la versión nueva
# llegó a migrar la base.
function Antes-De-Migrar-Despues([datetime]$desde) {
    @(foreach ($carpeta in (Carpetas-De-Respaldos)) {
        Get-ChildItem -LiteralPath $carpeta -File -Filter "pos-*-$antesDeMigrar-*.db" | Where-Object {
            ($script:conListaDeRespaldos -and $script:respaldosDeAntes -notcontains $_.Name) -or $_.LastWriteTime -ge $desde
        }
    })
}

function Nombres($archivos) { (@($archivos | Select-Object -First 3 | ForEach-Object Name) -join ', ') }

function Fecha-De([string]$texto) {
    if (-not $texto) { return $null }
    try { [datetime]::Parse($texto, [Globalization.CultureInfo]::InvariantCulture, [Globalization.DateTimeStyles]::RoundtripKind) } catch { $null }
}

function Tamano([string]$ruta) {
    if (-not (Test-Path -LiteralPath $ruta)) { return [long]0 }
    $item = Get-Item -LiteralPath $ruta -Force
    if (-not $item.PSIsContainer) { return [long]$item.Length }
    $suma = (Get-ChildItem -LiteralPath $ruta -Recurse -File -Force | Measure-Object -Property Length -Sum).Sum
    if ($suma) { [long]$suma } else { [long]0 }
}

function Borrar-Carpeta([string]$ruta) {
    for ($intento = 1; ; $intento++) {
        if (-not (Test-Path -LiteralPath $ruta)) { return }
        try { Remove-Item -LiteralPath $ruta -Recurse -Force; return }
        catch { if ($intento -ge 5) { throw }; Start-Sleep -Seconds 1 }
    }
}

function Copiar-Carpeta([string]$origen, [string]$destino) {
    [IO.Directory]::CreateDirectory($destino) | Out-Null
    Get-ChildItem -LiteralPath $origen -Force | Copy-Item -Destination $destino -Recurse -Force
}

# Lo que se espera a que se suelte una carpeta ocupada antes de cambiarle el nombre (Mover-Carpeta). Antes eran 5 s. Lo que tenía abierto
# algo de la caja (el antivirus, o un programa que la caja abrió) puede tardar unos segundos en soltarlo.
$SegundosParaSoltarUnaCarpeta = 30

# Los errores de Windows que dicen que algo tiene la carpeta (o un archivo de ella): acceso denegado (5), compartida (32) o bloqueada (33).
# Con otro error (la de destino ya existe, no está la de origen) no se espera.
function Esta-Ocupada([System.Management.Automation.ErrorRecord]$registro) {
    $ex = $registro.Exception
    while ($ex.InnerException) { $ex = $ex.InnerException }
    ($ex -is [System.UnauthorizedAccessException]) -or (($ex -is [System.IO.IOException]) -and (($ex.HResult -band 0xFFFF) -in @(5, 32, 33)))
}

# Los programas que corren desde esa carpeta o tienen cargado algo de ella, con el nombre que da Windows (su descripción) o el del .exe.
# Uno que solo la tiene como su carpeta actual (lo que pasó en la tienda el 2026-11-30, con el instalador abierto desde la caja) no sale:
# Windows no lo dice sin leer la memoria de cada proceso. A lo más 10 s.
function Quien-Tiene-La-Carpeta([string]$carpeta) {
    $dentro = $carpeta.TrimEnd('\') + '\'
    $limite = (Get-Date).AddSeconds(10)
    $nombres = foreach ($proceso in @(Get-Process -ErrorAction SilentlyContinue)) {
        if ((Get-Date) -gt $limite) { break }
        try {
            $rutas = @($proceso.Path) + @($proceso.Modules | ForEach-Object { $_.FileName })
            if (@($rutas | Where-Object { $_ -and $_.StartsWith($dentro, [StringComparison]::OrdinalIgnoreCase) }).Count -gt 0) {
                $descripcion = "$($proceso.Description)".Trim()
                if ($descripcion) { "$descripcion ($($proceso.ProcessName).exe)" } else { "$($proceso.ProcessName).exe" }
            }
        } catch { }
    }
    @($nombres | Sort-Object -Unique)
}

# Cambiar el nombre de una carpeta. Si está ocupada, se espera a que se suelte; si no se suelta, el error dice cuál es, quién la tiene (si
# se sabe) y qué hacer. Ese error es lo que llega a la pantalla del instalador (Regresar y Terminar lo dicen al final).
function Mover-Carpeta([string]$desde, [string]$hacia) {
    $limite = (Get-Date).AddSeconds($SegundosParaSoltarUnaCarpeta)
    for ($intento = 1; ; $intento++) {
        try { Move-Item -LiteralPath $desde -Destination $hacia -ErrorAction Stop; return }
        catch {
            $porque = Mensaje $_
            if (-not (Esta-Ocupada $_)) { throw "no se pudo cambiar de nombre la carpeta $desde ($porque)" }
            if ((Get-Date) -lt $limite) {
                # Va al registro (actualizar.log); el instalador ensena lo que dijo el script hasta que termina.
                if ($intento -eq 3) { Escribir "  La carpeta $desde esta ocupada: se espera hasta $SegundosParaSoltarUnaCarpeta s a que se suelte..." }
                Start-Sleep -Seconds 1
                continue
            }
            $quien = @(Quien-Tiene-La-Carpeta $desde)
            $quienLaTiene = if ($quien.Count -gt 0) { "La tiene: $($quien -join ', ')." } else {
                'No se sabe que programa: puede ser uno que la tiene como su carpeta actual, como el mismo instalador si se abrio desde la caja.' }
            throw ("la carpeta $desde siguio ocupada $SegundosParaSoltarUnaCarpeta s ($porque). $quienLaTiene " +
                'Cierra la caja y lo que tenga abierta esa carpeta (Word, el Explorador de archivos o una ventana de PowerShell en ella) y ' +
                'abre el instalador desde el Explorador de archivos')
        }
    }
}

# Antes de detener el servicio: que la carpeta de la caja se deje cambiar de nombre (y se regresa en seguida). Si no, no se cambia nada y
# las otras cajas y el celular siguen con su servicio. Se prueba con el nombre .anterior: si no se pudiera regresar, Limpiar-Restos la
# recupera la siguiente vez.
function Revisar-Que-Se-Mueve([string]$carpeta) {
    $anterior = "$carpeta.anterior"
    Borrar-Carpeta $anterior
    try { Mover-Carpeta $carpeta $anterior }
    catch { Terminar "No se puede poner la caja nueva: $(Mensaje $_)." }
    try { Mover-Carpeta $anterior $carpeta }
    catch {
        Escribir "La carpeta de la caja quedo como $anterior y no se pudo regresar a su lugar: $(Mensaje $_)." 'Red'
        # Con 1, no con 2: el servicio no se tocó y no hay nada que regresar a mano (instalar-pc.ps1 lee 2 como «no pudo regresar solo»).
        # Salvo que no quede funcionando (Revisar-Al-Salir).
        Escribir 'El servicio no se toco. Al volver a correr el instalador (o actualizar.ps1), la carpeta de la caja se recupera sola.' 'Red'
        Salir 1
    }
}

# Primero se copia aparte (.nuevo); después se cambian de nombre, que es un momento. Si algo tiene abierta la carpeta de antes,
# no se deja cambiar de nombre y no queda a medias.
# -Marca: el nombre en $script:cambiado, que se pone en cuanto la carpeta de antes dejó su lugar: si no se pudo, no hay nada que regresar.
function Reemplazar-Carpeta([string]$destino, [string]$origen, [string]$Marca = '') {
    $nueva = "$destino.nuevo"
    $anterior = "$destino.anterior"
    Borrar-Carpeta $nueva
    Borrar-Carpeta $anterior
    Copiar-Carpeta $origen $nueva
    if (Test-Path -LiteralPath $destino) {
        try { Mover-Carpeta $destino $anterior }
        catch { try { Borrar-Carpeta $nueva } catch { }; throw }
    }
    if ($Marca) { $script:cambiado[$Marca] = $true }
    try { Mover-Carpeta $nueva $destino }
    catch {
        # La de antes regresa a su lugar y la nueva se borra: que no queden restos. Lo demás lo hace quien llamó (Regresar).
        if (-not (Test-Path -LiteralPath $destino) -and (Test-Path -LiteralPath $anterior)) { try { Move-Item -LiteralPath $anterior -Destination $destino } catch { } }
        try { Borrar-Carpeta $nueva } catch { }
        throw
    }
    try { Borrar-Carpeta $anterior } catch { Escribir "  (No se pudo borrar $anterior; se borra la siguiente vez.)" }
}

# Si la ventana se cerró a media actualización: la carpeta de antes se recupera y lo que sobró se borra.
function Limpiar-Restos {
    foreach ($carpeta in @($carpetaServicio, $carpetaCaja)) {
        $anterior = "$carpeta.anterior"
        if (-not (Test-Path -LiteralPath $carpeta) -and (Test-Path -LiteralPath $anterior)) {
            Move-Item -LiteralPath $anterior -Destination $carpeta
            Escribir "Se recupero $carpeta de una actualizacion que no termino."
        }
        Borrar-Carpeta "$carpeta.nuevo"
        Borrar-Carpeta $anterior
    }
}

function Leer-Estado {
    $parametros = @{ Uri = $estadoUrl; TimeoutSec = 5; UseBasicParsing = $true }
    if ($PSVersionTable.PSVersion.Major -ge 6) { $parametros.NoProxy = $true }
    try { Invoke-RestMethod @parametros } catch { $null }
}

function Detener-Servicio {
    $servicioAhora = Get-Service -Name $nombre -ErrorAction SilentlyContinue
    if (-not $servicioAhora) { return }
    $idProceso = (Get-CimInstance -ClassName Win32_Service -Filter "Name='$nombre'").ProcessId
    if ($servicioAhora.Status -ne 'Stopped') {
        try { if ($servicioAhora.Status -ne 'StopPending') { $servicioAhora.Stop() } } catch { Escribir "  (No acepto detenerse: $(Mensaje $_))" }
        try {
            $servicioAhora.WaitForStatus('Stopped', (New-TimeSpan -Seconds $segundosParaDetener))
        } catch {
            Escribir "  No se detuvo en $segundosParaDetener s: se cierra a la fuerza (al arrancar se revisa la base)." 'Yellow'
            if ($idProceso -gt 0) { Stop-Process -Id $idProceso -Force -ErrorAction SilentlyContinue }
            $servicioAhora.WaitForStatus('Stopped', (New-TimeSpan -Seconds 30))
        }
    }
    # Windows lo da por detenido un poco antes de que termine su proceso, que todavía tiene abierta la base. Y sin proceso de verdad: si
    # sigue, no se toca la base.
    if ($idProceso -gt 0 -and (Get-Process -Id $idProceso -ErrorAction SilentlyContinue)) {
        Wait-Process -Id $idProceso -Timeout 30 -ErrorAction SilentlyContinue
        Stop-Process -Id $idProceso -Force -ErrorAction SilentlyContinue
        Wait-Process -Id $idProceso -Timeout 15 -ErrorAction SilentlyContinue
    }
    Revisar-Sin-Proceso ([int]$idProceso)
}

# Los procesos del servicio que siguen vivos: el que dice Windows ahora, el que se tomó al detenerlo ($conocido; Windows lo da por detenido
# aunque haya sobrevivido) y cualquier PapeleriaPos.Servicio.exe que corra desde su carpeta (la de antes o la de Archivos de programa; la
# de la prueba con una persona real va en otra).
function Procesos-Del-Servicio([int]$conocido = 0) {
    $ids = @()
    $id = [int](Get-CimInstance -ClassName Win32_Service -Filter "Name='$nombre'").ProcessId
    if ($id -gt 0) { $ids += $id }
    if ($conocido -gt 0 -and @(Get-Process -Id $conocido -ErrorAction SilentlyContinue | Where-Object { $_.ProcessName -eq 'PapeleriaPos.Servicio' }).Count -gt 0) {
        $ids += $conocido
    }
    $exes = @(@($servicio.Exe, (Join-Path $carpetaServicio 'PapeleriaPos.Servicio.exe')) | Where-Object { $_ } | ForEach-Object { [IO.Path]::GetFullPath($_) })
    foreach ($proceso in @(Get-CimInstance -ClassName Win32_Process -Filter "Name='PapeleriaPos.Servicio.exe'")) {
        if ($proceso.ExecutablePath -and $exes -contains [IO.Path]::GetFullPath($proceso.ExecutablePath)) { $ids += [int]$proceso.ProcessId }
    }
    @($ids | Select-Object -Unique)
}

# Que el servicio no tenga proceso (si lo tiene, se cierra a la fuerza); si en 30 s sigue, lanza el error: con él vivo no se toca la base.
function Revisar-Sin-Proceso([int]$conocido = 0) {
    $limite = (Get-Date).AddSeconds(30)
    while ($true) {
        $vivos = @(Procesos-Del-Servicio $conocido)
        if ($vivos.Count -eq 0) { return }
        if ((Get-Date) -gt $limite) { throw "el proceso del servicio ($($vivos -join ', ')) sigue abierto: no se toca la base" }
        foreach ($id in $vivos) { Stop-Process -Id $id -Force -ErrorAction SilentlyContinue }
        Start-Sleep -Seconds 1
    }
}

function Arrancar-Servicio {
    try { (Get-Service -Name $nombre).Start(); $null } catch { Mensaje $_ }
}

# Hasta que api/estado conteste con esa versión, o el servicio se detenga solo, o se acabe el tiempo.
function Esperar-Servicio([string]$version, [int]$segundos) {
    $limite = (Get-Date).AddSeconds($segundos)
    $ultimo = 'no contesto'
    while ($true) {
        $servicioAhora = Get-Service -Name $nombre -ErrorAction SilentlyContinue
        if (-not $servicioAhora -or $servicioAhora.Status -eq 'Stopped') {
            return [pscustomobject]@{ Bien = $false; Estado = $null; Porque = 'el servicio se detuvo solo' }
        }
        $estado = Leer-Estado
        if ($estado) {
            if ([string]$estado.version -eq $version) { return [pscustomobject]@{ Bien = $true; Estado = $estado; Porque = $null } }
            $ultimo = "contesta la version $($estado.version)"
        }
        if ((Get-Date) -gt $limite) { return [pscustomobject]@{ Bien = $false; Estado = $null; Porque = "en $segundos s $ultimo" } }
        Start-Sleep -Seconds 2
    }
}

function Cambiar-Ruta([string]$ruta) {
    $cim = Get-CimInstance -ClassName Win32_Service -Filter "Name='$nombre'"
    $resultado = Invoke-CimMethod -InputObject $cim -MethodName Change -Arguments @{ PathName = $ruta }
    if ($resultado.ReturnValue -ne 0) { throw "Windows no dejo cambiar la ruta del servicio (codigo $($resultado.ReturnValue))." }
}

function Modo-De-Arranque([string]$modo) { if ($modo -eq 'Manual') { 'Manual' } else { 'Automatic' } }

# Lo que dice Windows del servicio desde que se arrancó (el Visor de eventos): por qué no quedó.
function Mostrar-Eventos([datetime]$desde) {
    $vistos = @()
    try {
        $vistos += @(Get-WinEvent -FilterHashtable @{ LogName = 'Application'; StartTime = $desde } -MaxEvents 300 -ErrorAction Stop | Where-Object {
                $_.ProviderName -like 'PapeleriaPos*' -or (($_.ProviderName -eq '.NET Runtime' -or $_.ProviderName -eq 'Application Error') -and $_.Message -match 'PapeleriaPos') })
    } catch { }
    try {
        $vistos += @(Get-WinEvent -FilterHashtable @{ LogName = 'System'; ProviderName = 'Service Control Manager'; StartTime = $desde } -MaxEvents 100 -ErrorAction Stop |
            Where-Object { $_.Message -match 'Papeleria ?POS' })
    } catch { }
    if ($vistos.Count -eq 0) { Escribir '  (El Visor de eventos no tiene nada del servicio desde que se arranco.)'; return }
    Escribir 'Lo que dice Windows del servicio (Visor de eventos):'
    foreach ($evento in ($vistos | Sort-Object TimeCreated | Select-Object -Last 12)) {
        $lineas = @(([string]$evento.Message -split "`r?`n") | Where-Object { $_.Trim() } | Select-Object -First 8)
        # Por si algún mensaje trajera una cadena de conexión: nunca una clave en la consola ni en el registro.
        $texto = ($lineas -join ' | ') -replace '(?i)(password|pwd|clave)\s*=\s*[^;|\s]+', '$1=***'
        Escribir ('  [{0:HH:mm:ss}] {1}: {2}' -f $evento.TimeCreated, $evento.ProviderName, $texto)
    }
}

# ── La caja abierta ──

function Cajas-Abiertas {
    # Solo la de esta instalación: la de la prueba con una persona real (PapeleriaPos-Prueba) usa otra carpeta y otra base.
    @(Get-CimInstance -ClassName Win32_Process -Filter "Name='PapeleriaPos.Caja.exe'" | Where-Object {
            -not $_.ExecutablePath -or $_.ExecutablePath.StartsWith($carpetaCaja + '\', [StringComparison]::OrdinalIgnoreCase) })
}

function Cerrar-A-La-Fuerza {
    foreach ($proceso in (Cajas-Abiertas)) { Stop-Process -Id $proceso.ProcessId -Force -ErrorAction SilentlyContinue }
    $limite = (Get-Date).AddSeconds(15)
    while ((Cajas-Abiertas).Count -gt 0 -and (Get-Date) -lt $limite) { Start-Sleep -Milliseconds 500 }
}

function Puede-Preguntar {
    if ($Host.Name -ne 'ConsoleHost') { return $false }
    try { [void][Console]::KeyAvailable; $true } catch { $false }
}

# La caja guarda los tickets en espera en su base local cada vez que cambia el ticket que se atiende, y el que se atiende al
# salir: cerrarla bien no pierde nada. A la fuerza, el que se atiende regresa como estaba en su último cambio de ticket, sin lo
# último que se escaneó.
function Cerrar-Caja {
    if ((Cajas-Abiertas).Count -eq 0) { return }
    if ($Forzar) {
        Escribir 'La caja esta abierta: se cierra (-Forzar). La venta que se este atendiendo puede regresar sin lo ultimo que se escaneo.' 'Yellow'
        Cerrar-A-La-Fuerza
        return
    }
    $preguntar = Puede-Preguntar
    Escribir 'La caja esta abierta en esta PC. Cobra o deja en espera la venta que se este atendiendo, sal con tu usuario y cierra la' 'Yellow'
    Escribir 'caja: los tickets en espera se guardan y regresan al abrirla. En cuanto se cierre, esto sigue solo.' 'Yellow'
    if ($preguntar) { Escribir '(C: cerrarla a la fuerza. Esc: no actualizar.)' }
    $limite = (Get-Date).AddMinutes(30)
    while ((Cajas-Abiertas).Count -gt 0) {
        if ((Get-Date) -gt $limite) { Terminar 'La caja siguio abierta 30 minutos. Cierrala y vuelve a correr actualizar.ps1.' }
        if ($preguntar -and [Console]::KeyAvailable) {
            $tecla = [Console]::ReadKey($true)
            if ($tecla.Key -eq 'Escape') { Terminar 'Se cancelo: no se actualizo.' }
            if ($tecla.Key -eq 'C') {
                $respuesta = Read-Host 'Cerrarla a la fuerza puede perder lo ultimo que se escaneo en la venta que se esta atendiendo (los tickets en espera se guardan). Escribe SI para cerrarla'
                if ($respuesta -match '^\s*s[ií]\s*$') { Cerrar-A-La-Fuerza; break }
                Escribir 'Se sigue esperando a que se cierre.'
            }
        }
        Start-Sleep -Milliseconds 500
    }
    if ((Cajas-Abiertas).Count -gt 0) { Terminar 'La caja no se pudo cerrar.' }
    Escribir 'La caja ya esta cerrada.'
}

# ── Lo de esta PC que se perdería al cambiar el programa ──

function Ajustes([object]$valor, [string]$prefijo, [hashtable]$salida) {
    if ($null -eq $valor) { $salida[$prefijo] = ''; return }
    if ($valor -is [System.Management.Automation.PSCustomObject]) {
        foreach ($propiedad in $valor.PSObject.Properties) {
            $clave = $propiedad.Name
            if ($prefijo) { $clave = "${prefijo}:$($propiedad.Name)" }
            Ajustes $propiedad.Value $clave $salida
        }
        return
    }
    if ($valor -is [System.Array]) {
        for ($i = 0; $i -lt $valor.Count; $i++) { Ajustes $valor[$i] "${prefijo}:$i" $salida }
        return
    }
    $salida[$prefijo] = [string]$valor
}

# Sin los renglones de comentario // (los trae la plantilla de servicio.json, y ConvertFrom-Json de Windows PowerShell no los acepta), como
# restaurar.ps1. Nada si no se pudo leer.
function Leer-Ajustes([string]$archivo) {
    try {
        $texto = (@(Get-Content -LiteralPath $archivo -Encoding UTF8) | Where-Object { $_ -notmatch '^\s*//' }) -join "`n"
        $json = $texto | ConvertFrom-Json
    } catch { return $null }
    $salida = @{}
    Ajustes $json '' $salida
    $salida
}

# Si dos archivos son iguales, byte por byte. Con .NET y no con Get-FileHash: en Windows PowerShell 5.1 esa es una función de un módulo de
# script que no se carga si el instalador se abrió desde PowerShell 7 (hereda su PSModulePath; así lo corre el CI). Son archivos chicos.
function Mismo-Contenido([string]$uno, [string]$otro) {
    # Con -ceq: en Base64 una mayúscula y su minúscula son bytes distintos.
    [Convert]::ToBase64String([IO.File]::ReadAllBytes($uno)) -ceq [Convert]::ToBase64String([IO.File]::ReadAllBytes($otro))
}

# Los ajustes de appsettings*.json del programa instalado que el paquete no trae igual (solo los nombres: nunca un valor, que
# podría ser la clave de eleventa).
function Ajustes-Propios([string]$instalada, [string]$nueva) {
    $propios = @()
    foreach ($archivo in @(Get-ChildItem -LiteralPath $instalada -Filter 'appsettings*.json' -File -ErrorAction SilentlyContinue)) {
        $otro = Join-Path $nueva $archivo.Name
        if (-not (Test-Path -LiteralPath $otro)) { $propios += "$($archivo.Name) (el paquete no lo trae)"; continue }
        $antes = Leer-Ajustes $archivo.FullName
        $despues = Leer-Ajustes $otro
        if ($null -eq $antes -or $null -eq $despues) {
            if (-not (Mismo-Contenido $archivo.FullName $otro)) { $propios += "$($archivo.Name) (es distinto)" }
            continue
        }
        foreach ($clave in $antes.Keys) {
            if (-not $despues.ContainsKey($clave) -or $despues[$clave] -cne $antes[$clave]) { $propios += "$clave ($($archivo.Name))" }
        }
    }
    $propios
}

# ── Respaldo y vuelta atrás ──

# Que lo copiado ya esté en el disco y no solo en la memoria de Windows: si se va la luz en seguida, el respaldo no queda a medias (una
# vuelta atrás puede usarlo segundos después). Un archivo o todos los de una carpeta.
function Asentar([string]$ruta) {
    if (-not (Test-Path -LiteralPath $ruta)) { return }
    $archivos = @(Get-Item -LiteralPath $ruta -Force)
    if ($archivos[0].PSIsContainer) { $archivos = @(Get-ChildItem -LiteralPath $ruta -Recurse -File -Force) }
    foreach ($archivo in $archivos) {
        # Es la copia: si vino de solo lectura, se le quita para poder pedirle a Windows que la escriba.
        if ($archivo.IsReadOnly) { $archivo.IsReadOnly = $false }
        $flujo = New-Object IO.FileStream -ArgumentList $archivo.FullName, ([IO.FileMode]::Open), ([IO.FileAccess]::ReadWrite), ([IO.FileShare]::ReadWrite)
        try { $flujo.Flush($true) } finally { $flujo.Dispose() }
    }
}

# Lo copiado a las carpetas de los programas, que son muchos archivos: todo el disco de una vez (Write-VolumeCache), para no alargar el rato
# sin servicio asentándolos uno por uno. Si no se puede (sin el módulo Storage), uno por uno.
function Asentar-Disco([string[]]$rutas) {
    try {
        Write-VolumeCache -DriveLetter ([IO.Path]::GetPathRoot($datos)).Substring(0, 1) -ErrorAction Stop
        return
    } catch { }
    foreach ($ruta in $rutas) { Asentar $ruta }
}

function Respaldar-Base([string]$destino) {
    [IO.Directory]::CreateDirectory($destino) | Out-Null
    foreach ($archivo in $archivosDeLaBase) {
        $origen = Join-Path $datos $archivo
        if (Test-Path -LiteralPath $origen) {
            $copia = Join-Path $destino $archivo
            Copy-Item -LiteralPath $origen -Destination $destino -Force
            Asentar $copia
            if ((Get-Item -LiteralPath $origen).Length -ne (Get-Item -LiteralPath $copia).Length) { throw "La copia de $archivo no salio completa." }
        }
    }
    foreach ($item in (De-La-Migracion $datos)) {
        Copy-Item -LiteralPath $item.FullName -Destination $destino -Recurse -Force
        Asentar (Join-Path $destino $item.Name)
    }
}

# Lo de la migración que hay en una carpeta ($deLaMigracion).
function De-La-Migracion([string]$carpeta) {
    if (-not (Test-Path -LiteralPath $carpeta)) { return @() }
    @(Get-ChildItem -LiteralPath $carpeta -Force | Where-Object { $archivo = $_.Name; @($deLaMigracion | Where-Object { $archivo -like $_ }).Count -gt 0 })
}

# La base que hay junto a pos.db, con su -wal, sus marcas y lo de la migración; pos.db al final.
function Lo-De-La-Base {
    @(@($archivosDeLaBase | Where-Object { $_ -ne 'pos.db' } | ForEach-Object { Join-Path $datos $_ }) + @(De-La-Migracion $datos | ForEach-Object { $_.FullName }) +
        @(Join-Path $datos 'pos.db') | Where-Object { Test-Path -LiteralPath $_ })
}

# Pone la base de un respaldo tal como estaba (revisión del #323). La que hay nunca se sobrescribe: se aparta en el respaldo de esa vez
# ($baseQueHabia), una sola vez por actualización, y la nota guarda dónde y hasta dónde se llegó ($script:estadoBase: apartando, poniendo,
# puesta). Primero se mueve lo de alrededor y al final pos.db; después se copia lo del respaldo y se asienta en el disco antes de que nada
# la abra. Si se corta (o se intenta otra vez), sigue donde iba: termina de apartar en la misma carpeta, o, ya apartada, aparta también lo
# que haya junto a la base (lo que se alcanzó a copiar, u otra base que alguien puso después del corte: nunca se borra), dentro de esa
# carpeta y con otro número ($aMedioPoner-1, -2…), y lo copia otra vez. Ya puesta, no se vuelve a tocar: lo que escriba después la versión
# de antes se queda.
function Restaurar-Base([string]$desde) {
    if ($script:estadoBase -eq 'puesta') { return }
    if (-not $script:apartada) {
        $aparte = Join-Path $script:respaldo $baseQueHabia
        for ($otra = 2; (Test-Path -LiteralPath $aparte); $otra++) { $aparte = Join-Path $script:respaldo "$baseQueHabia-$otra" }
        $script:apartada = $aparte
        $script:estadoBase = 'apartando'
        Anotar-La-Base
    }
    $junto = @(Lo-De-La-Base)
    if ($script:estadoBase -eq 'apartando') {
        if ($junto.Count -gt 0) {
            [IO.Directory]::CreateDirectory($script:apartada) | Out-Null
            foreach ($ruta in $junto) { Move-Item -LiteralPath $ruta -Destination $script:apartada -Force }
        }
        $script:estadoBase = 'poniendo'
        Anotar-La-Base
        Decir-Apartada
    } elseif ($junto.Count -gt 0) {
        $otra = 1
        do { $destino = Join-Path $script:apartada "$aMedioPoner-$otra"; $otra++ } while (Test-Path -LiteralPath $destino)
        [IO.Directory]::CreateDirectory($destino) | Out-Null
        foreach ($ruta in $junto) { Move-Item -LiteralPath $ruta -Destination $destino -Force }
        Escribir "  Lo que habia junto a la base al retomar (lo que se alcanzo a poner, u otra que se puso despues) se aparto en $destino."
    }
    foreach ($archivo in $archivosDeLaBase) {
        $guardado = Join-Path $desde $archivo
        if (Test-Path -LiteralPath $guardado) {
            $copia = Join-Path $datos $archivo
            Copy-Item -LiteralPath $guardado -Destination $copia -Force
            Asentar $copia
        }
    }
    foreach ($item in (De-La-Migracion $desde)) {
        Copy-Item -LiteralPath $item.FullName -Destination $datos -Recurse -Force
        Asentar (Join-Path $datos $item.Name)
    }
    if ($script:conservarDanada -and $script:apartada) {
        $danadaApartada = Join-Path $script:apartada 'pos.db.danada'
        $danadaJunto = Join-Path $datos 'pos.db.danada'
        if ((Test-Path -LiteralPath $danadaApartada) -and -not (Test-Path -LiteralPath $danadaJunto)) {
            Copy-Item -LiteralPath $danadaApartada -Destination $danadaJunto -Force
            Asentar $danadaJunto
        }
    }
    $script:estadoBase = 'puesta'
    Anotar-La-Base
}
$script:apartada = $null
$script:estadoBase = $null
$script:apartadaDicha = $false
$script:conservarDanada = $false

# Hasta dónde se llegó con la base, en la nota. Si no se pudo escribir, se sigue (en esta corrida se sabe); se dice.
function Anotar-La-Base {
    try { Escribir-Nota $script:fase } catch { Escribir "  (No se pudo anotar en $notaDeActualizacion hasta donde se llego con la base: $(Mensaje $_))" }
}

# Dónde quedó la base que había, una vez por corrida, también al retomar (instalar-pc.ps1 lo lee de aquí: «base-apartada»).
function Decir-Apartada {
    if ($script:apartadaDicha -or -not $script:apartada -or -not (Test-Path -LiteralPath $script:apartada)) { return }
    if (@(Get-ChildItem -LiteralPath $script:apartada -Force).Count -eq 0) { return }
    $script:apartadaDicha = $true
    Escribir "  La base que habia se aparto en $($script:apartada) (no se borra: se guarda $diasDeBaseApartada dias)."
}

# Los respaldos diarios que alcanzó a hacer la versión nueva son de su base, ya migrada: se apartan para que el de hoy lo vuelva a
# hacer la de antes. El de antes de migrar se queda a la vista: es de la base de antes.
function Apartar-Respaldos-Nuevos([datetime]$desde) {
    $nuevos = @(foreach ($carpeta in (Carpetas-De-Respaldos)) {
        Get-ChildItem -LiteralPath $carpeta -File -Filter 'pos-*' | Where-Object {
            $_.Name -notlike "*-$antesDeMigrar-*" -and (
                ($script:conListaDeRespaldos -and $script:respaldosDeAntes -notcontains $_.Name) -or
                $_.LastWriteTime -ge $desde
            )
        }
    })
    if ($nuevos.Count -eq 0) { return }
    $aparte = Join-Path $script:respaldo 'respaldos-de-la-version-nueva'
    [IO.Directory]::CreateDirectory($aparte) | Out-Null
    foreach ($archivo in $nuevos) { Move-Item -LiteralPath $archivo.FullName -Destination $aparte -Force }
    Escribir "  Los respaldos diarios que hizo la version nueva se apartaron en $aparte."
}

# Se guardan los últimos $conservar respaldos completos. Uno a medias (se cortó mientras se respaldaba) no sirve ni cuenta. Uno con una base
# apartada ($baseQueHabia) se guarda además $diasDeBaseApartada días desde que se apartó (cuenta entre los últimos); después, como los demás.
function Limpiar-Actualizaciones {
    if (-not (Test-Path -LiteralPath $actualizaciones)) { return }
    $todas = @(Get-ChildItem -LiteralPath $actualizaciones -Directory | Where-Object { $_.Name -match '^\d{4}-\d{2}-\d{2}_' } | Sort-Object Name -Descending)
    $completos = 0
    $hace = (Get-Date).AddDays(-$diasDeBaseApartada)
    foreach ($una in $todas) {
        if ($script:respaldo -and (Misma-Carpeta $una.FullName $script:respaldo)) { $completos++; continue }
        $apartadaReciente = @(Get-ChildItem -LiteralPath $una.FullName -Directory -Filter "$baseQueHabia*" -ErrorAction SilentlyContinue |
                Where-Object { $_.CreationTime -gt $hace }).Count -gt 0
        $aMedias = Test-Path -LiteralPath (Join-Path $una.FullName $marcaDeRespaldoAMedias)
        if ($apartadaReciente) { if (-not $aMedias) { $completos++ }; continue }
        if (-not $aMedias) { $completos++; if ($completos -le $conservar) { continue } }
        $que = if ($aMedias) { 'un respaldo a medias' } else { 'el respaldo de una actualizacion vieja' }
        try { Borrar-Carpeta $una.FullName; Escribir "  Se borro ${que}: $($una.Name)." }
        catch { Escribir "  No se pudo borrar $($una.FullName): $(Mensaje $_)" }
    }
}

function Poner-Configuracion {
    if (Test-Path -LiteralPath $configuracion) { return }
    $plantilla = Join-Path $paquete 'servicio\plantilla-servicio.json'
    if (-not (Test-Path -LiteralPath $plantilla)) { return }
    [IO.Directory]::CreateDirectory($datos) | Out-Null
    Copy-Item -LiteralPath $plantilla -Destination $configuracion
    Escribir "  No habia configuracion de esta PC: se puso la plantilla, sin ajustes ($configuracion)."
}

# Con el servicio nuevo puesto (al actualizar, y al terminar una que se cortó): servicio.json si no hay, y los permisos de la carpeta de
# datos. La base, los respaldos y el pedido de restaurar, solo para el sistema y los administradores (como instalar-servicio.ps1); Caja se
# queda con su permiso propio. Si los permisos no se pudieron, se dice y se sigue: no impide actualizar.
function Preparar-Datos {
    Poner-Configuracion
    icacls $datos /inheritance:r /grant:r '*S-1-5-18:(OI)(CI)F' '*S-1-5-32-544:(OI)(CI)F' '*S-1-5-32-545:(RX)' | Out-Null
    if ($LASTEXITCODE -ne 0) { Escribir "  No se pudieron cerrar los permisos de $datos (icacls: $LASTEXITCODE)." }
}

# Pone otra vez lo de antes con el respaldo, solo lo que se alcanzó a cambiar: el programa del servicio (y su ruta), la caja y, si se decidió
# ($script:conBase: en esta corrida, si la versión nueva llegó a arrancar; al retomar una cortada, lo que dice el disco), la base. El
# servicio queda detenido y deshabilitado. Si algo no se pudo, lanza el error.
function Poner-Lo-De-Antes {
    if (-not $script:respaldo -or -not (Test-Path -LiteralPath $script:respaldo)) { throw "no esta el respaldo de esa vez ($($script:respaldo))" }
    $ponerBase = $servicio -and $script:conBase -eq 'si' -and $script:estadoBase -ne 'puesta'
    if ($ponerBase -and -not (Test-Path -LiteralPath (Join-Path $script:respaldo 'base'))) { throw "el respaldo de esa vez no trae la base ($($script:respaldo))" }
    if ($servicio) {
        Set-Service -Name $nombre -StartupType Disabled
        Detener-Servicio
        if ($script:cambiado.Ruta) {
            # Como se hacía antes: su carpeta no se tocó; vuelve a apuntar ahí.
            Cambiar-Ruta $servicio.Ruta
        }
        if ($script:cambiado.Servicio) {
            $guardado = Join-Path $script:respaldo 'servicio'
            if (-not (Misma-Carpeta $servicio.Carpeta $carpetaServicio)) { Borrar-Carpeta $carpetaServicio }
            elseif (Test-Path -LiteralPath $guardado) { Reemplazar-Carpeta $carpetaServicio $guardado }
            else { Escribir '  (No habia programa del servicio antes: se queda el nuevo.)' }
        }
        if ($ponerBase) {
            # Las migraciones de la versión nueva pudieron cambiar la base. Sin el proceso del servicio (Windows pudo intentar arrancarlo).
            Revisar-Sin-Proceso
            Apartar-Respaldos-Nuevos $script:inicioDelCambio
            Restaurar-Base (Join-Path $script:respaldo 'base')
        }
    }
    if ($script:cambiado.Caja) { Reemplazar-Carpeta $carpetaCaja (Join-Path $script:respaldo 'caja') }
}

# Lo de antes no se pudo poner solo, ni intentándolo otra vez: el servicio, detenido y deshabilitado, y la nota lo dice («no-regreso»).
# Correr esto otra vez lo vuelve a intentar con el mismo respaldo. Termina el script con 2.
function No-Pudo-Regresar([string]$falla, [string]$porque) {
    Escribir "No se pudo regresar solo: $falla" 'Red'
    if ($servicio) {
        # Que nada toque la base hasta regresarla.
        try { Set-Service -Name $nombre -StartupType Disabled; Detener-Servicio } catch { }
        try { Escribir-Nota 'no-regreso' } catch { }
        Escribir 'El servicio quedo detenido y deshabilitado, para que nada toque la base. Al volver a correr el instalador (o actualizar.ps1 con este paquete) se intenta otra vez con el mismo respaldo.' 'Red'
    }
    if ($script:respaldo -and (Test-Path -LiteralPath $script:respaldo)) {
        Escribir "Lo de antes esta completo en $($script:respaldo): base\, servicio\ y caja\. Para regresarlo a mano: docs/pruebas-en-tienda.md, 'Actualizar la caja 2 del piloto'." 'Red'
    }
    Escribir "El registro de lo que paso: $($script:bitacora)"
    Escribir "NO VENDAS EN ESTA CAJA: la version nueva no quedo porque $porque, y no se pudo regresar sola a la de antes ($falla). Vuelve a correr el instalador (o actualizar.ps1 con este paquete): se intenta otra vez con el mismo respaldo." 'Red'
    Salir 2
}

# Ya con lo de antes puesto: la nota lo dice («regresado»: no se vuelve a poner) antes de habilitarlo, y se espera a que conteste. Si no,
# lanza el error.
function Arrancar-La-De-Antes {
    if (-not $servicio) { return }
    try { Escribir-Nota 'regresado' } catch { Escribir "  (No se pudo dejar la nota ${notaDeActualizacion}: $(Mensaje $_))" }
    Set-Service -Name $nombre -StartupType (Modo-De-Arranque $servicio.Modo)
    $servicioAhora = Get-Service -Name $nombre
    if ($servicioAhora.Status -eq 'StopPending') { try { $servicioAhora.WaitForStatus('Stopped', (New-TimeSpan -Seconds 30)) } catch { } }
    if ((Get-Service -Name $nombre).Status -eq 'Stopped') {
        $fallo = Arrancar-Servicio
        if ($fallo) { throw "la version de antes tampoco arranco: $fallo" }
    }
    if ($versionServicio) {
        $resultado = Esperar-Servicio $versionServicio.Texto 300
        if (-not $resultado.Bien) { throw "la version de antes tampoco contesto: $($resultado.Porque)" }
    }
}

# Pone lo de antes con el respaldo y arranca esa versión. Poner lo de antes es lo mismo cada vez: si algo pasajero lo impide (una carpeta
# ocupada, la versión de antes que tarda en contestar), se intenta otra vez. Si no pudo, No-Pudo-Regresar (termina con 2).
function Volver-A-Lo-De-Antes([string]$porque) {
    # Si al retomar ya se había apartado la base que había, se dice dónde (instalar-pc.ps1 lo enseña).
    Decir-Apartada
    for ($intento = 1; ; $intento++) {
        # Si esto también se corta, la siguiente vez regresa otra vez con el mismo respaldo.
        if ($servicio) { try { Escribir-Nota 'regresando' } catch { Escribir "  (No se pudo dejar la nota ${notaDeActualizacion}: $(Mensaje $_))" } }
        try {
            Poner-Lo-De-Antes
            Arrancar-La-De-Antes
            return
        } catch {
            $falla = Mensaje $_
            if ($intento -ge $intentosParaRegresar) { No-Pudo-Regresar $falla $porque }
            Escribir "  No se pudo regresar ($falla): se intenta otra vez ($($intento + 1) de $intentosParaRegresar)..." 'Yellow'
            Start-Sleep -Seconds 15
        }
    }
}

# Regresa a lo de antes con el respaldo (Volver-A-Lo-De-Antes) y lo arranca. Termina el script.
function Regresar([string]$porque) {
    Escribir "La version nueva no quedo: $porque." 'Yellow'
    if ($script:arranque) { Mostrar-Eventos $script:arranque }
    Escribir "Se regresa a la version $($script:anterior) con el respaldo..." 'Yellow'
    Volver-A-Lo-De-Antes $porque
    Quitar-Nota
    Limpiar-Actualizaciones
    # El instalador enseña solo los últimos 3 renglones (instalar-pc.ps1, Lo-Que-Dijo): el porqué va al final.
    Escribir "El registro: $($script:bitacora) (y en el Visor de eventos de Windows: Registros de Windows, Aplicacion)."
    Escribir "Se regreso a la version $($script:anterior): el servicio contesta, $(Lo-Que-Quedo). Ya se puede abrir la caja." 'Yellow'
    Escribir "La version nueva no quedo porque $porque."
    Salir 1
}

function Lo-Que-Regresa { if ($script:conBase -eq 'si') { 'los programas y la base' } else { 'los programas; la base se queda como esta' } }

function Lo-Que-Quedo {
    if ($script:conBase -eq 'si') { 'y la base y la caja son las de antes de actualizar' }
    else { 'los programas son los de antes y la base se quedo como estaba (la version nueva no la migro)' }
}

# ── 7. y 8.: arrancar la versión nueva y revisar que conteste (al actualizar, y al terminar una actualización que se cortó) ──

function No-Contesto([string]$porque) { [pscustomobject]@{ Bien = $false; Porque = $porque } }

# Si no queda, dice por qué; quien llama decide qué sigue (Regresar al actualizar, Regresar-La-Cortada al retomar).
function Arrancar-Y-Revisar {
    Escribir "Arrancando el servicio y esperando a que conteste con la version $nueva..."
    $script:arranque = Get-Date
    # Antes de habilitarlo: desde aquí la base pudo migrarse, y una vuelta atrás de esta corrida (que lo ve todo el rato) la regresa también.
    $script:conBase = 'si'
    try { Escribir-Nota 'cambiando' } catch { return (No-Contesto "no se pudo dejar la nota ${notaDeActualizacion} ($(Mensaje $_))") }
    Set-Service -Name $nombre -StartupType (Modo-De-Arranque $servicio.Modo)
    $servicioAhora = Get-Service -Name $nombre
    # Al terminar una que se cortó, Windows pudo haberlo arrancado ya: se le espera, no se arranca encima.
    if ($servicioAhora.Status -eq 'StopPending') { try { $servicioAhora.WaitForStatus('Stopped', (New-TimeSpan -Seconds 30)) } catch { } }
    if ((Get-Service -Name $nombre).Status -eq 'Stopped') {
        $fallo = Arrancar-Servicio
        if ($fallo) { return (No-Contesto "Windows no lo pudo arrancar ($fallo)") }
    }
    $resultado = Esperar-Servicio $nueva ($MinutosDeEspera * 60)
    if (-not $resultado.Bien) { return (No-Contesto "no contesto con la version $nueva ($($resultado.Porque))") }
    if ($resultado.Estado.avisoBase -and -not $yaDanada) {
        $script:conservarDanada = $true
        return (No-Contesto "la revision de la base al arrancar aviso: $($resultado.Estado.avisoBase)")
    }
    [pscustomobject]@{ Bien = $true; Porque = $null }
}

# ── Una actualización que se cortó: qué hacer con la base si la versión nueva no queda ──

function Decision([string]$que, [string]$porque) { [pscustomobject]@{ Que = $que; Porque = $porque } }

# Al retomar una actualización que se cortó, el tiempo pasó sin que nadie viera: la versión nueva pudo arrancar al prender y vender. Lo que
# se hace con la base lo dice solo lo que hay en el disco desde que empezó el cambio ($desde), sin leer la base (el contrato con 1C: la
# marca de su migración y los nombres de sus respaldos):
#   'detener'  hay respaldos de siempre hechos después (un servicio trabajó con esa base), o su respaldo de antes de migrar sin la marca
#              (terminó de migrar), o no se pudo revisar dónde los deja, o antes de esa vez no había base o estaba vacía (la que hay la
#              hizo la nueva), o la base ya traía la marca antes de esa vez (su respaldo la trae: la nueva pudo terminar de migrar con el
#              respaldo de antes de migrar de esa otra vez, sin hacer otro, así que no tenerlo no prueba nada): pudo vender con ella; nunca
#              se le pone la de antes;
#   'base'     la marca de su migración (pos.db.migrando): nunca terminó de migrar y nadie vendió con esa base; los programas y la base.
#              Lo mismo con su aviso de que se negó a migrar por el tope (pos.db.migracion-sin-empezar) de después de esa vez y más nuevo
#              que todos sus respaldos de antes de migrar, si se pudieron revisar todos: si una migración hubiera empezado después, habría
#              hecho antes un respaldo más nuevo (un aviso que no se pudo borrar nunca da «base»);
#   'no'       nada de eso: la base no se migró; solo los programas, y la base se queda como está, con lo que tenga.
# Que el servicio esté deshabilitado no prueba nada (pudo deshabilitarse a mano, o un restaurar.ps1 que se cortó), ni la edad de la nota.
function Que-Pasa-Con-La-Base([datetime]$desde) {
    if ((Get-Date) -lt $desde) {
        return (Decision 'detener' 'el reloj de la PC retrocedio desde que empezo la actualizacion: no se puede saber si la version nueva trabajo con la base')
    }
    $normales = @(Respaldos-Despues $desde)
    if ($normales.Count -gt 0) {
        return (Decision 'detener' "despues de esa vez un servicio hizo respaldos ($(Nombres $normales)): trabajo con la base que hay y pudo vender con ella")
    }
    $baseGuardada = $null
    if ($script:respaldo) { $baseGuardada = Get-Item -LiteralPath (Join-Path $script:respaldo 'base\pos.db') -ErrorAction SilentlyContinue }
    $baseViva = Get-Item -LiteralPath $base -ErrorAction SilentlyContinue
    if ($script:conRespaldo -and $baseViva -and $baseViva.Length -gt 0) {
        if (-not $baseGuardada) {
            return (Decision 'detener' 'antes de esa vez no habia base (su respaldo no la trae): la que hay la hizo la version nueva, y pudo vender con ella')
        }
        # Una base vacía no tiene ninguna migración, y la nueva la migra sin hacer respaldo de antes de migrar.
        if ($baseGuardada.Length -eq 0) {
            return (Decision 'detener' 'antes de esa vez la base estaba vacia (asi esta en su respaldo): la que hay la hizo la version nueva, sin respaldo de antes de migrar, y pudo vender con ella')
        }
    }
    if (Test-Path -LiteralPath (Join-Path $datos 'pos.db.migrando')) {
        return (Decision 'base' 'la version nueva no termino de migrar la base (esta su marca, pos.db.migrando): nadie vendio con ella')
    }
    $antes = @(Antes-De-Migrar-Despues $desde)
    $sinEmpezar = Get-Item -LiteralPath (Join-Path $datos $migracionSinEmpezar) -ErrorAction SilentlyContinue
    if ($sinEmpezar -and -not $script:respaldosSinRevisar -and $sinEmpezar.LastWriteTime -ge $desde -and
        @($antes | Where-Object { $_.LastWriteTime -ge $sinEmpezar.LastWriteTime }).Count -eq 0) {
        return (Decision 'base' "la version nueva no llego a empezar a migrar (se nego a hacer otro respaldo de antes de migrar: esta $migracionSinEmpezar, mas nuevo que sus respaldos de antes de migrar): nadie vendio con ella")
    }
    if ($antes.Count -gt 0) {
        return (Decision 'detener' "la version nueva ya habia migrado la base (su respaldo de antes de migrar: $(Nombres $antes)) y pudo vender con ella")
    }
    # La marca viaja con la base: si su respaldo de esa vez la trae, la base ya venía de una migración sin terminar. La nueva pudo terminarla
    # con el respaldo de antes de migrar de esa otra vez (más viejo que la nota), sin hacer otro: que no haya uno más nuevo no prueba nada.
    if ($script:respaldo -and (Test-Path -LiteralPath (Join-Path $script:respaldo 'base\pos.db.migrando'))) {
        return (Decision 'detener' 'la base ya traia la marca de una migracion sin terminar de antes de esa vez (esta en su respaldo): la version nueva pudo terminarla sin hacer otro respaldo, y pudo vender con ella')
    }
    if ($script:respaldosSinRevisar) {
        return (Decision 'detener' "no se puede saber si la version nueva migro la base: $($script:respaldosSinRevisar)")
    }
    Decision 'no' 'la version nueva no migro la base (no dejo su respaldo de antes de migrar): se queda como esta, con lo que tenga'
}

# Lo que pudo vender con la base que hay no se arriesga: no se pone la de antes. Se deja como está (el servicio y la base, sin tocar) y la
# nota se queda: correrlo otra vez lo revisa de nuevo (si la versión nueva ya arranca, quedó). Termina con 2.
function Detenerse-Sin-Regresar([string]$porque, [string]$porQueNo, [string]$deEsaVez) {
    Escribir "Se detiene sin regresar: $porque." 'Yellow'
    if ($script:arranque) { Mostrar-Eventos $script:arranque }
    Escribir "No se le pone la base de antes: $porQueNo. Ponerla perderia lo que se vendio con la que hay." 'Red'
    $respaldoDeAntes = ''
    if (Respaldo-Completo) { $respaldoDeAntes = " El respaldo de antes de actualizar esta en $($script:respaldo): es de antes de esas ventas, no lo pongas a mano." }
    Escribir "Se deja como esta, sin tocar la base, y la nota se queda: al volver a correr el instalador (o actualizar.ps1) se revisa otra vez, y con un paquete de una version mayor que la $deEsaVez se sigue hacia adelante.$respaldoDeAntes" 'Red'
    Escribir "El registro: $($script:bitacora)"
    Escribir "NO VENDAS EN ESTA CAJA: $porque, y regresar sola a la version de antes perderia ventas. Avisa a soporte." 'Red'
    Salir 2
}

# «Detener» deja la base como está para no poner una vieja encima de ventas. Con un paquete de versión mayor que la nueva de esa vez,
# seguir hacia adelante tampoco la pone: se actualiza como siempre, con un respaldo nuevo de lo que hay (revisión del #323, tercera
# vuelta). Con el mismo paquete o uno menor, Detenerse-Sin-Regresar (termina con 2); también con la base a medio apartar o a medio poner,
# que no es una base entera para respaldar. Si sigue, regresa a quien llamó, que regresa al script.
# La nota de esa vez se queda en el disco hasta que la reemplaza la de este respaldo (Escribir-Nota 'respaldando'): si lo detiene una
# revisión de antes de tocar nada (la base dañada, ajustes propios, el espacio, la caja abierta), correrlo otra vez decide lo mismo, con
# este paquete o con el de esa vez. Sin fase: esta corrida ya no la retoma (Al-Interrumpirse y Fallo-Inesperado no la toman por suya,
# salvo para decir NO VENDAS: el servicio de esa vez sigue sin quedar). La versión de esa vez es la nueva de su nota o, si esa ya iba hacia
# adelante (Retomar-Sin-Cambios), la que dice («adelante»): la nota del respaldo nuevo la guarda, con el modo de arranque de antes de esa vez.
function Detener-O-Seguir([string]$porque, [string]$porQueNo, [string]$deEsaVezTexto = $script:nueva) {
    $delPaquete = Leer-Version $nuevoServicio
    $deEsaVez = $null
    try { $deEsaVez = [version]$deEsaVezTexto } catch { }
    $mayor = $false
    if ($delPaquete -and $deEsaVez) {
        # Las dos con tres partes: 1.0.4.0 contra 1.0.3 compararía la cuarta (0 contra -1) aunque fueran la misma.
        $numero = $delPaquete.Numero
        $delPaqueteCorta = New-Object System.Version -ArgumentList $numero.Major, $numero.Minor, $numero.Build
        $parteDeEsaVez = [Math]::Max($deEsaVez.Build, 0)
        $deEsaVezCorta = New-Object System.Version -ArgumentList $deEsaVez.Major, $deEsaVez.Minor, $parteDeEsaVez
        $mayor = $delPaqueteCorta -gt $deEsaVezCorta
    }
    if (-not $mayor -or $script:estadoBase -in $estadosAMedias) { Detenerse-Sin-Regresar $porque $porQueNo $deEsaVezTexto }
    Escribir "No se le pone la base de antes: $porQueNo." 'Yellow'
    Escribir "Este paquete es de una version mayor ($($delPaquete.Texto)) que la de esa vez ($deEsaVezTexto): se sigue hacia adelante, con un respaldo nuevo de lo que hay." 'Yellow'
    $script:fase = $null
    $script:yaSeRetomo = "Lo que se habia cortado no se regreso (pudo vender con la base que hay), y su nota se queda hasta que empiece el respaldo de este paquete. El servicio sigue sin quedar; esta actualizacion no se hizo."
    $script:porQueNoVender = "quedo la nota de la actualizacion de $($script:anterior) a $($script:nueva), que se corto: al volver a correr el instalador (o actualizar.ps1) con este paquete se revisa otra vez y, ya resuelto lo que lo detuvo, se sigue hacia adelante"
    $script:siguiendoAdelante = $true
    # El de ahora es el que dejó el corte (deshabilitado); el de antes de esa vez viene en su nota (revisión del #342, O2).
    $modoDeAntes = $script:servicio.Modo
    Reiniciar-Para-Actualizar
    if ($script:servicio -and $modoDeAntes) { $script:servicio.Modo = $modoDeAntes }
    $script:adelanteDe = $deEsaVezTexto
}
$script:siguiendoAdelante = $false
# Hacia adelante: la versión de esa vez, que no quedó (va en la nota, «adelante»). Al retomar, la de su nota.
$script:adelanteDe = $null

# Hacia adelante, mientras se respalda: por qué no vender (Al-Interrumpirse, y Actualizar si no se pudo respaldar).
function Por-Que-No-Vender-Adelante {
    "la $($script:adelanteDe) no quedo y esta actualizacion hacia adelante no se hizo: al volver a correr el instalador (o actualizar.ps1) con un paquete de una version mayor que la $($script:adelanteDe) se sigue hacia adelante; si no lo hay, avisa a soporte"
}

# Se intentó terminar una actualización cortada y la versión nueva no quedó: lo de la base, con Que-Pasa-Con-La-Base. Con el mismo paquete
# termina aquí (con 1, como Regresar); con otro, de vuelta en la de antes se sigue con él.
function Regresar-La-Cortada([string]$porque) {
    $decision = Que-Pasa-Con-La-Base $script:inicioDelCambio
    if ($decision.Que -eq 'detener') { Detener-O-Seguir "la version $nueva no quedo ($porque)" $decision.Porque; return }
    $script:conBase = if ($decision.Que -eq 'base') { 'si' } else { 'no' }
    Escribir "  Lo de la base: $($decision.Porque)."
    if (-not $script:conRespaldo) { No-Pudo-Regresar "no esta el respaldo de esa vez ($($script:respaldo))" $porque }
    if ($script:mismoPaquete) { Regresar $porque }
    Escribir "La version nueva no quedo: $porque." 'Yellow'
    if ($script:arranque) { Mostrar-Eventos $script:arranque }
    Escribir "Se regresa a la version $($script:anterior) con el respaldo ($(Lo-Que-Regresa)), y despues se sigue con este paquete..." 'Yellow'
    Volver-A-Lo-De-Antes $porque
    Quitar-Nota
    Ya-Se-Regreso
}

# Ctrl+C, ya empezado el cambio. Mientras se respaldaba no se había cambiado nada: el servicio vuelve a quedar como estaba. Después no se
# habilita aquí (un programa nuevo arrancaría sobre la base de antes, o uno viejo sobre la migrada): se queda como esté y la nota también, y
# se dice; al correrlo otra vez, se termina o se regresa con su respaldo. Hacia adelante (Detener-O-Seguir) no se había cambiado nada, pero el
# servicio de esa vez sigue sin quedar: no se habilita ni se arranca, y se dice NO VENDAS (revisión del #342, O2 y O3).
function Al-Interrumpirse {
    if ($script:terminado -or -not $servicio) { return }
    if (-not $script:fase) {
        if ($script:siguiendoAdelante -and $script:porQueNoVender) {
            $como = Como-Quedo-El-Servicio
            if ($como) { Escribir "NO VENDAS EN ESTA CAJA: se interrumpio, y el servicio quedo $como; $($script:porQueNoVender)." 'Red' }
        }
        return
    }
    if ($script:fase -eq 'respaldando' -and $script:adelanteDe) {
        # La nota se queda (adelante): al correrlo otra vez se decide igual.
        Escribir "NO VENDAS EN ESTA CAJA: se interrumpio mientras se respaldaba (no se cambio ningun programa), y el servicio sigue sin quedar; $(Por-Que-No-Vender-Adelante)." 'Red'
        return
    }
    if ($script:fase -eq 'respaldando') {
        $falla = $null
        try {
            Set-Service -Name $nombre -StartupType (Modo-De-Arranque $servicio.Modo)
            if ((Get-Service -Name $nombre).Status -eq 'Stopped') { $falla = Arrancar-Servicio }
        } catch { $falla = Mensaje $_ }
        $como = Como-Quedo-El-Servicio
        if (-not $como) {
            Quitar-Nota
            Escribir 'Se interrumpio mientras se respaldaba: no se cambio nada y el servicio sigue con la version de antes.' 'Red'
            return
        }
        # La nota se queda («respaldando»): al correrlo otra vez, el servicio vuelve a quedar como estaba y se actualiza.
        if ($falla) { Escribir "  $falla" 'Red' }
        Escribir "NO VENDAS EN ESTA CAJA: se interrumpio mientras se respaldaba (no se cambio ningun programa), pero el servicio quedo $como. Vuelve a correr el instalador (o actualizar.ps1): lo deja como estaba y actualiza." 'Red'
        return
    }
    Escribir 'Se interrumpio a la mitad: NO VENDAS EN ESTA CAJA hasta volver a correr el instalador (o actualizar.ps1 con este paquete), que termina lo que quedo a medias o regresa con su respaldo.' 'Red'
    if (Respaldo-Completo) { Escribir "Lo de antes esta en $($script:respaldo)." 'Red' }
}

# Que el respaldo de esta corrida esté y esté completo: hacia adelante, antes de terminar el respaldo nuevo, su carpeta está a medias
# ($marcaDeRespaldoAMedias) y no es «lo de antes» (revisión del #342, O4).
function Respaldo-Completo {
    [bool]($script:respaldo -and (Test-Path -LiteralPath $script:respaldo) -and -not (Test-Path -LiteralPath (Join-Path $script:respaldo $marcaDeRespaldoAMedias)))
}

# Un error que no se esperaba (revisión del #323). Antes de la nota, o mientras se respaldaba, no se cambió nada: termina con 1 (y el servicio
# vuelve a quedar como estaba). Ya empezado el cambio (o al retomar uno cortado), el servicio puede estar deshabilitado y los programas a
# medias: no es «lo de antes sigue como estaba», es NO VENDAS y termina con 2; la nota se queda y correrlo otra vez lo resuelve.
function Fallo-Inesperado([System.Management.Automation.ErrorRecord]$registro) {
    Escribir "Fallo algo que no se esperaba: $(Mensaje $registro)" 'Red'
    if ($script:fase -eq 'respaldando') {
        # Si el servicio no se pudo volver a dejar funcionando, Al-Interrumpirse ya dijo NO VENDAS: con 2.
        Al-Interrumpirse
        $script:terminado = $true
        if (Como-Quedo-El-Servicio) { exit 2 }
        exit 1
    }
    $deshabilitado = $false
    try { $deshabilitado = (Get-Service -Name $nombre -ErrorAction Stop).StartType -eq 'Disabled' } catch { }
    $script:terminado = $true
    if (-not $script:fase -and -not $deshabilitado) { Escribir 'No se cambio nada.'; exit (Revisar-Al-Salir 1) }
    if (Respaldo-Completo) { Escribir "Lo de antes esta completo en $($script:respaldo)." 'Red' }
    if ($script:bitacora) { Escribir "El registro: $($script:bitacora)" }
    if (-not $script:fase -and $script:porQueNoVender) {
        # Sin fase y deshabilitado, con su porqué: hacia adelante, antes del respaldo nuevo (el servicio de esa vez no quedó).
        Escribir "NO VENDAS EN ESTA CAJA: el servicio quedo $(Como-Quedo-El-Servicio); $($script:porQueNoVender)." 'Red'
    } else {
        Escribir 'NO VENDAS EN ESTA CAJA hasta volver a correr el instalador (o actualizar.ps1 con este paquete): el servicio quedo a medias, y al correrlo otra vez se termina lo que quedo o se regresa con su respaldo.' 'Red'
    }
    exit 2
}

# ── Una actualización que se cortó (la nota) ──

# Lo de esa vez, para terminarla o regresar con su respaldo: su respaldo y su registro, las versiones, el servicio como estaba antes de
# empezar (su ruta y su modo), lo que se alcanzó a cambiar y, en una vuelta atrás, lo que se decidió de la base y hasta dónde se llegó.
function Retomar-La-Cortada($nota, [datetime]$escrita) {
    $script:retomando = $true
    $script:respaldo = [string]$nota['respaldo']
    $hayCarpeta = $script:respaldo -and (Test-Path -LiteralPath $script:respaldo)
    $script:conRespaldo = $hayCarpeta -and -not (Test-Path -LiteralPath (Join-Path $script:respaldo $marcaDeRespaldoAMedias))
    if ($hayCarpeta) { $script:bitacora = Join-Path $script:respaldo 'actualizar.log' }
    else {
        # Sin la carpeta de esa vez, el registro va aparte.
        [IO.Directory]::CreateDirectory($actualizaciones) | Out-Null
        $script:bitacora = Join-Path $actualizaciones ('retomada-{0}.log' -f (Get-Date -Format 'yyyy-MM-dd_HH.mm.ss'))
    }
    foreach ($linea in $script:pendiente) { [IO.File]::AppendAllText($script:bitacora, $linea + "`r`n", $utf8) }
    $script:anterior = [string]$nota['anterior']
    $script:nueva = [string]$nota['nueva']
    # Para Al-Interrumpirse y Fallo-Inesperado: la de esa vez, hasta que esta corrida escriba la suya.
    $script:fase = [string]$nota['fase']
    # Desde cuándo pudo correr la versión nueva (después del respaldo). Una nota sin «desde»: su carpeta, o la nota.
    $script:inicioDelCambio = Fecha-De $nota['desde']
    if (-not $script:inicioDelCambio) { $script:inicioDelCambio = if ($hayCarpeta) { (Get-Item -LiteralPath $script:respaldo).CreationTime } else { $escrita } }
    $script:arranque = Fecha-De $nota['arranco']
    $script:yaDanada = $nota['danada'] -eq 'si'
    $script:conservarDanada = $nota['conservardanada'] -eq 'si'
    $script:conListaDeRespaldos = $nota.ContainsKey('respaldos')
    $script:respaldosDeAntes = if ($script:conListaDeRespaldos -and $nota['respaldos']) { @($nota['respaldos'] -split '\|' | Where-Object { $_ }) } else { @() }
    # Lo que se decidió de la base solo vale en una vuelta atrás; en «cambiando» se decide otra vez con lo que hay en el disco.
    $script:conBase = $null
    if ($script:fase -in $fasesDeRegreso -and $nota['conbase']) { $script:conBase = [string]$nota['conbase'] }
    $script:apartada = $null
    if ($nota['apartada']) { $script:apartada = [string]$nota['apartada'] }
    $script:estadoBase = $null
    if ($nota['base']) { $script:estadoBase = [string]$nota['base'] }
    # Si esa vez ya iba hacia adelante (Detener-O-Seguir): la versión de la que se seguía, que no quedó.
    $script:adelanteDe = $null
    if ($nota['adelante']) { $script:adelanteDe = [string]$nota['adelante'] }
    $ahora = $script:servicio
    if ($nota['ruta']) { $script:servicio = Servicio-De $nota['ruta'] $nota['modo'] $ahora.Estado }
    $script:versionServicio = $null
    $servicioGuardado = $null
    $cajaGuardada = $null
    if ($hayCarpeta) {
        $script:versionServicio = Leer-Version (Join-Path $script:respaldo 'servicio\PapeleriaPos.Servicio.exe')
        $servicioGuardado = $script:versionServicio
        $cajaGuardada = Leer-Version (Join-Path $script:respaldo 'caja\PapeleriaPos.Caja.exe')
    }
    # Cada programa solo si de verdad se cambió (otra versión que la del respaldo): si no, ni se toca su carpeta, que puede estar ocupada.
    $servicioAhora = Leer-Version $ahora.Exe
    $cajaAhora = $null
    if ($cajaInstalada) { $cajaAhora = Leer-Version (Join-Path $carpetaCaja 'PapeleriaPos.Caja.exe') }
    $script:cambiado = @{
        Servicio = [bool]$servicioGuardado -and -not ($servicioAhora -and $servicioAhora.Numero -eq $servicioGuardado.Numero)
        Ruta     = [bool]$nota['ruta'] -and $ahora.Ruta -ne $nota['ruta']
        Caja     = $cajaInstalada -and [bool]$cajaGuardada -and -not ($cajaAhora -and $cajaAhora.Numero -eq $cajaGuardada.Numero)
    }
}
$script:retomando = $false
$script:conRespaldo = $false
$script:mismoPaquete = $false
$script:conBase = $null

# Ya resuelta la de esa vez (terminada o regresada), lo que sigue es una actualización de siempre, con su respaldo y su registro.
function Reiniciar-Para-Actualizar {
    $script:bitacora = $null
    $script:respaldo = $null
    $script:arranque = $null
    $script:inicioDelCambio = $null
    $script:conBase = $null
    $script:apartada = $null
    $script:estadoBase = $null
    $script:apartadaDicha = $false
    $script:conservarDanada = $false
    $script:respaldosDeAntes = @()
    $script:conListaDeRespaldos = $false
    $script:retomando = $false
    $script:adelanteDe = $null
    $script:servicio = Servicio-Instalado
}

function Ya-Se-Regreso {
    $conSuBase = if ($script:conBase -eq 'si') { ' con su base' } else { '; la base se quedo como estaba' }
    $script:yaSeRetomo = "Lo que se habia cortado ya quedo como antes: la $($script:anterior) con su respaldo$conSuBase. El servicio contesta; esta actualizacion no se hizo."
    Escribir "Se regreso la actualizacion que se habia cortado: ya esta como antes de esa vez (la $($script:anterior)$conSuBase), y el servicio contesta. Se actualiza." 'Yellow'
    Reiniciar-Para-Actualizar
}

# Sin cambiar ningún programa (se cortó mientras se respaldaba, o antes de poner el primero): es como antes de empezar, con el servicio
# deshabilitado. Vuelve a quedar como estaba y se actualiza como siempre (con un respaldo nuevo, igual al de esa vez). Salvo si esa vez ya
# iba hacia adelante (su nota lo dice): el servicio que hay es el que no quedó, deshabilitado a propósito. No se arranca ni se quita la
# nota, y se decide como entonces con este paquete (Detener-O-Seguir; revisión del #342, O2).
function Retomar-Sin-Cambios {
    if ($script:adelanteDe) {
        Escribir "Una actualizacion hacia adelante (de $($script:anterior) a $($script:nueva)) se corto sin haber cambiado ningun programa: el servicio no se arranca (la $($script:adelanteDe) no quedo)." 'Yellow'
        Detener-O-Seguir "una actualizacion hacia adelante, de $($script:anterior) a $($script:nueva), se corto sin haber cambiado ningun programa, y la $($script:adelanteDe) no quedo" "la $($script:adelanteDe) no quedo y pudo vender con la base que hay" $script:adelanteDe
        return
    }
    Escribir 'Una actualizacion anterior se corto antes de cambiar los programas: el servicio vuelve a quedar como estaba, y se actualiza otra vez.' 'Yellow'
    Set-Service -Name $nombre -StartupType (Modo-De-Arranque $script:servicio.Modo)
    if ((Get-Service -Name $nombre).Status -eq 'Stopped') {
        $fallo = Arrancar-Servicio
        $instalado = Leer-Version (Servicio-Instalado).Exe
        if ($fallo) { Escribir "  Windows no lo pudo arrancar: $fallo" 'Yellow' }
        elseif ($instalado) { [void](Esperar-Servicio $instalado.Texto 120) }
    }
    Quitar-Nota
    Reiniciar-Para-Actualizar
}

# El servicio nuevo de esa vez ya estaba puesto: se termina (con cualquier paquete; revisión del #323: nunca regresar antes de intentarlo).
# Falta la caja si no se alcanzó (con el mismo paquete), lo de la carpeta de datos y los pasos 7 y 8. Si contesta, quedó: con el mismo
# paquete termina aquí; con otro, se sigue con él. Si no, Regresar-La-Cortada.
function Terminar-La-Cortada {
    if ($servicio) { Preparar-Datos }
    $resultado = $null
    if ($script:mismoPaquete -and $cajaInstalada) {
        $cajaAhora = Leer-Version (Join-Path $carpetaCaja 'PapeleriaPos.Caja.exe')
        $cajaDelPaquete = Leer-Version $nuevaCaja
        if (-not $cajaAhora -or $cajaAhora.Numero -ne $cajaDelPaquete.Numero) {
            Escribir 'Poniendo la caja nueva (no se habia alcanzado)...'
            try { Reemplazar-Carpeta $carpetaCaja (Join-Path $paquete 'caja') 'Caja' }
            catch { $resultado = No-Contesto "no se pudo poner la caja nueva ($(Mensaje $_))" }
        }
    }
    if (-not $resultado) { $resultado = Arrancar-Y-Revisar }
    if (-not $resultado.Bien) { Regresar-La-Cortada $resultado.Porque; return }
    Quitar-Nota
    # El instalador busca «Se termino la actualizacion que se habia cortado» en todo lo que dijo (instalar-pc.ps1).
    $termino = "Se termino la actualizacion que se habia cortado, de $($script:anterior) a ${nueva}: el servicio se volvio a habilitar y contesta."
    if (-not $script:mismoPaquete) {
        Escribir $termino 'Green'
        $script:yaSeRetomo = "Lo que se habia cortado ya se termino: la $nueva contesta. Esta actualizacion no se hizo."
        Reiniciar-Para-Actualizar
        return
    }
    Limpiar-Actualizaciones
    Escribir ''
    if ($script:respaldo -and (Test-Path -LiteralPath $script:respaldo)) { Escribir "El respaldo de antes (la base, el servicio y la caja) quedo en $($script:respaldo)." }
    if ($cajaInstalada) { Escribir 'Ya se puede abrir la caja.' }
    Escribir $termino 'Green'
    Abrir-El-Cifrado
    Salir 0
}

# Antes de lo demás, si quedó la nota de una actualización que se cortó: si todavía vale y qué falta (ver arriba). Termina el script, o
# regresa para seguir con una actualización de siempre: sin la nota o, hacia adelante (Detener-O-Seguir), con la de esa vez hasta que la
# reemplace la de su respaldo.
function Retomar-Si-Se-Corto {
    $lectura = Leer-Nota
    if (-not $lectura) { return }
    # Desde aquí, el servicio como quedó esa vez es cosa de esta corrida (Revisar-Al-Salir).
    $script:tocado = $true
    $nota = $lectura.Claves
    $fase = [string]$nota['fase']
    $deEsaVez = 'de una actualizacion que no termino'
    if ($nota['anterior'] -and $nota['nueva']) { $deEsaVez = "de la actualizacion de $($nota['anterior']) a $($nota['nueva'])" }
    if (-not $servicio) {
        Escribir "Quedo la nota $deEsaVez, pero en esta PC ya no esta el servicio: no hay nada que retomar."
        Quitar-Nota
        return
    }
    $deshabilitado = $servicio.Modo -eq 'Disabled'
    # Si está habilitado y contesta, esa vez ya terminó (al prender, la versión pudo quedar bien y vender). Si está arrancando, se le espera.
    $contesta = $null
    if (-not $deshabilitado) {
        $contesta = Leer-Estado
        if (-not $contesta -and $servicio.Estado -in @('Running', 'Start Pending')) {
            for ($intento = 1; $intento -le 30 -and -not $contesta; $intento++) { Start-Sleep -Seconds 2; $contesta = Leer-Estado }
        }
    }
    if ($lectura.Falla) {
        # No se sabe qué dice: no se toca nada.
        if ($contesta) { Terminar "No se pudo leer la nota $($lectura.Ruta) ($($lectura.Falla)): no se actualizo. El servicio contesta con la $($contesta.version): se puede vender. Vuelve a correrlo." }
        Terminar "NO VENDAS EN ESTA CAJA: quedo la nota $($lectura.Ruta) de una actualizacion que no termino, y no se pudo leer ($($lectura.Falla)): no se sabe en que quedo, y no se toca nada. Vuelve a correr el instalador; si sigue igual, avisa a soporte." 2
    }
    if (-not (Nota-Se-Entiende $nota)) {
        # Vacía, o de otra versión de este script: no dice qué se alcanzó a cambiar. Nunca se arranca a ciegas: los programas y la base
        # pueden no ser de la misma versión.
        [IO.Directory]::CreateDirectory($actualizaciones) | Out-Null
        $copia = Join-Path $actualizaciones ('nota-que-no-se-entendio-{0}.txt' -f (Get-Date -Format 'yyyy-MM-dd_HH.mm.ss'))
        # La que se leyó: la nota, o su nueva si no se pudo poner en su lugar (revisión del #345, nota 3).
        try { Copy-Item -LiteralPath $lectura.Ruta -Destination $copia -Force } catch { $copia = '(no se pudo copiar)' }
        if ($contesta) {
            Escribir "Quedo una nota de actualizacion que no se entiende (fase '$fase'; copia en $copia), pero el servicio esta habilitado y contesta con la $($contesta.version): no se retoma nada y se sigue como siempre." 'Yellow'
            Quitar-Nota
            return
        }
        Terminar ("NO VENDAS EN ESTA CAJA: quedo una nota de actualizacion que no se entiende (fase '{0}'; copia en {1}): no se sabe si el programa y la base son de la misma version, y no se arranca nada a ciegas. Avisa a soporte; si ya se reviso que si, borra {2} y vuelve a correrlo." -f $fase, $copia, $lectura.Ruta) 2
    }
    # Con la base a medio apartar o a medio poner (una vuelta atrás que se cortó), lo que hay junto a la base no es una base entera: la nota
    # siempre vale, y solo esa vuelta atrás sabe terminarla (revisión del #323, tercera vuelta). Nada de «esa vez ya pasó».
    $baseAMedio = [string]$nota['base'] -in $estadosAMedias
    if ($contesta -and -not $baseAMedio) {
        Escribir "Quedo la nota $deEsaVez, pero el servicio esta habilitado y contesta con la $($contesta.version): esa vez ya termino y no se regresa nada. Se sigue como siempre." 'Yellow'
        Quitar-Nota
        return
    }
    # Una restauración después de esa vez (deja la base que había en antes-de-restaurar-<fecha>): la base que hay la puso restaurar.ps1, y
    # ni terminar ni regresar esa actualización le toca. No se toca nada y la nota se queda: con el servicio otra vez funcionando (como lo
    # deja restaurar.ps1 al terminar), la siguiente vez ya no vale.
    $restauraciones = @(Get-ChildItem -LiteralPath $datos -Directory -Filter 'antes-de-restaurar-*' -ErrorAction SilentlyContinue |
            Where-Object { $_.CreationTime -gt $lectura.Escrita })
    if ($restauraciones.Count -gt 0) {
        Terminar ("NO VENDAS EN ESTA CAJA: quedo la nota {0}, y despues se restauro un respaldo ({1}): la base que hay la puso esa restauracion, y no se le pone otra ni se arranca a ciegas. Terminala como dice restaurar.ps1 (su registro); con el servicio otra vez funcionando, al volver a correr esto la nota ya no cuenta." -f $deEsaVez, (Nombres $restauraciones)) 2
    }
    if ($fase -eq 'no-regreso' -and -not $deshabilitado -and -not $baseAMedio) {
        Escribir "Una vuelta atras anterior ($deEsaVez) no pudo terminar, pero el servicio ya se volvio a habilitar a mano: se sigue como siempre." 'Yellow'
        Quitar-Nota
        return
    }
    # Lo instalado ya no es de esa vez (ni lo de antes ni lo nuevo): otra actualización pasó después.
    $instalado = Leer-Version $servicio.Exe
    if (-not $baseAMedio -and $instalado -and $nota['nueva'] -and $instalado.Texto -ne $nota['anterior'] -and $instalado.Texto -ne $nota['nueva']) {
        Escribir "Quedo la nota $deEsaVez, pero el servicio ya es la $($instalado.Texto): esa vez ya paso y no se regresa nada. Se sigue como siempre." 'Yellow'
        Quitar-Nota
        return
    }

    # Vale: qué se retoma.
    Retomar-La-Cortada $nota $lectura.Escrita
    $script:mismoPaquete = (Leer-Version $nuevoServicio).Texto -eq $script:nueva
    if ($fase -eq 'respaldando') { Retomar-Sin-Cambios; return }
    if ($fase -eq 'cambiando') {
        if ($instalado -and $instalado.Texto -eq $script:nueva) {
            Escribir "La actualizacion de $($script:anterior) a $($script:nueva) se habia cortado a la mitad (se fue la luz o se cerro), con el servicio nuevo ya puesto: se termina ahora." 'Yellow'
            if (-not $script:conRespaldo) { Escribir "  Ojo: no esta su respaldo ($($script:respaldo)): si no contesta, no se puede regresar solo." 'Yellow' }
            # Como el paso 3; si se cancela, no se cambia nada y la nota se queda.
            if ($cajaInstalada) { Cerrar-Caja }
            Terminar-La-Cortada
            return
        }
        # El servicio nuevo no se alcanzó a poner: lo de la base, con lo que hay en el disco.
        $decision = Que-Pasa-Con-La-Base $script:inicioDelCambio
        if ($decision.Que -eq 'detener') { Detener-O-Seguir "la actualizacion de $($script:anterior) a $($script:nueva) se habia cortado a la mitad" $decision.Porque; return }
        $script:conBase = if ($decision.Que -eq 'base') { 'si' } else { 'no' }
        if (-not ($script:cambiado.Servicio -or $script:cambiado.Ruta -or $script:cambiado.Caja -or $script:conBase -eq 'si')) { Retomar-Sin-Cambios; return }
        if (-not $script:conRespaldo) {
            if ($script:conBase -eq 'no' -and -not $script:cambiado.Servicio -and -not $script:cambiado.Ruta) {
                Escribir "  Ojo: no esta su respaldo ($($script:respaldo)): solo se habia cambiado la caja, y la de este paquete la reemplaza al actualizar." 'Yellow'
                Retomar-Sin-Cambios
                return
            }
            Terminar ("NO VENDAS EN ESTA CAJA: una actualizacion anterior (de {0} a {1}) se corto a la mitad y no esta su respaldo ({2}): no se puede terminar ni regresar sola. Para regresarla: docs/pruebas-en-tienda.md, 'Actualizar la caja 2 del piloto'." -f $script:anterior, $script:nueva, $script:respaldo) 2
        }
        Escribir "La actualizacion de $($script:anterior) a $($script:nueva) se habia cortado a la mitad (se fue la luz o se cerro): primero se regresa a la $($script:anterior) con su respaldo ($(Lo-Que-Regresa)), y despues se actualiza otra vez." 'Yellow'
        Escribir "  Lo de la base: $($decision.Porque)."
    } else {
        # A media vuelta atrás, o una que no pudo: como se había decidido (conbase), con el mismo respaldo.
        if (-not $script:conRespaldo) {
            Terminar ("NO VENDAS EN ESTA CAJA: una actualizacion anterior (de {0} a {1}) se corto a media vuelta atras y no esta su respaldo ({2}): no se puede regresar sola. Para regresarla: docs/pruebas-en-tienda.md, 'Actualizar la caja 2 del piloto'." -f $script:anterior, $script:nueva, $script:respaldo) 2
        }
        if (-not $script:conBase) {
            # Una nota sin lo que se decidió de la base: con lo que hay en el disco.
            $decision = Que-Pasa-Con-La-Base $script:inicioDelCambio
            if ($decision.Que -eq 'detener') { Detener-O-Seguir "la vuelta atras de la actualizacion de $($script:anterior) a $($script:nueva) no termino" $decision.Porque; return }
            $script:conBase = if ($decision.Que -eq 'base') { 'si' } else { 'no' }
        } elseif ($script:conBase -eq 'si' -and $script:estadoBase -ne 'puesta') {
            if ($lectura.Escrita -and (Get-Date) -lt $lectura.Escrita) {
                Detener-O-Seguir "la vuelta atras de la actualizacion de $($script:anterior) a $($script:nueva) no termino" 'el reloj de la PC retrocedio desde el ultimo paso de la vuelta atras'
                return
            }
            # Este script deja el servicio deshabilitado toda la vuelta atrás: un respaldo de siempre de después de su último paso es de un
            # servicio que alguien arrancó a mano, y pudo vender con la base que había.
            $despues = @(Respaldos-Despues $lectura.Escrita -SoloPorFecha)
            if ($despues.Count -gt 0) {
                Detener-O-Seguir "la vuelta atras de la actualizacion de $($script:anterior) a $($script:nueva) no termino" "despues de cortarse, un servicio hizo respaldos ($(Nombres $despues)): alguien lo arranco y pudo vender con la base que hay"
                return
            }
        }
        if ($fase -eq 'regresado') {
            Escribir "La vuelta atras de la actualizacion de $($script:anterior) a $($script:nueva) ya habia puesto lo de antes con su respaldo: falta arrancar la $($script:anterior), y despues se actualiza otra vez." 'Yellow'
        } elseif ($fase -eq 'no-regreso') {
            Escribir "La actualizacion de $($script:anterior) a $($script:nueva) no quedo y la vuelta atras no pudo terminar: se intenta otra vez con su respaldo ($(Lo-Que-Regresa)), y despues se actualiza otra vez." 'Yellow'
        } else {
            Escribir "La actualizacion de $($script:anterior) a $($script:nueva) se habia cortado a media vuelta atras (se fue la luz o se cerro): primero se regresa a la $($script:anterior) con su respaldo ($(Lo-Que-Regresa)), y despues se actualiza otra vez." 'Yellow'
        }
    }
    if ($cajaInstalada) { Cerrar-Caja }
    $porque = 'se habia cortado a la mitad y no se pudo regresar con su respaldo'
    if ($fase -eq 'regresado' -and -not ($script:cambiado.Servicio -or $script:cambiado.Ruta -or $script:cambiado.Caja)) {
        # Lo de antes ya está: solo arrancarla. Si no contesta, se pone otra vez (es lo mismo; la base ya puesta no se vuelve a tocar).
        Decir-Apartada
        try { Arrancar-La-De-Antes } catch { Escribir "  $(Mensaje $_): se pone otra vez lo de antes." 'Yellow'; Volver-A-Lo-De-Antes $porque }
    } else {
        Volver-A-Lo-De-Antes $porque
    }
    Quitar-Nota
    Ya-Se-Regreso
}

# Sin pos.db en su lugar (revisión del #345, notas 5 y 6). Si el servicio contesta, usa otra base (ConnectionStrings:Pos): esa se actualiza a
# mano, y con -Forzar se sigue sin respaldarla. Si no contesta, NO VENDAS y termina con 2: la versión nueva (o la misma, al arrancarla)
# empezaría con una base vacía, y es justo donde alguien sin soporte intentaría arreglarlo. Con bases guardadas en esta PC (Bases-Guardadas)
# no se sigue ni con -Forzar, ni se sugiere: se dice dónde están. Sin ninguna, aquí nunca se vendió: con -Forzar se sigue sin respaldarla.
# Detenido no se sabe si usa otra base: los dos mensajes lo mencionan.
function Sin-La-Base {
    $ahora = Get-Service -Name $nombre -ErrorAction SilentlyContinue
    if ($ahora -and $ahora.Status -eq 'Running' -and (Leer-Estado)) {
        if (-not $Forzar) { Terminar "No esta la base en ${base}, pero el servicio contesta: usa otra base (ConnectionStrings:Pos), y esa se actualiza a mano." }
        Escribir "No esta la base en ${base} y el servicio contesta (usa otra base): se sigue sin respaldarla (-Forzar)." 'Yellow'
        return
    }
    $guardadas = @(Bases-Guardadas)
    if ($guardadas.Count -gt 0) {
        Escribir "No esta la base en ${base}, y en esta PC hay $($guardadas.Count) guardadas (la mas nueva primero):" 'Red'
        foreach ($una in ($guardadas | Select-Object -First 5)) { Escribir ('  {0} ({1:yyyy-MM-dd HH:mm})' -f $una.FullName, $una.LastWriteTime) }
        Terminar ("NO VENDAS EN ESTA CAJA: no esta la base en {0} y el servicio no contesta. La mas nueva de las guardadas es {1}. No se actualiza ni se arranca: empezaria con una base vacia. No sigas sin soporte: avisa a soporte para poner la que corresponde (o, si este servicio usa otra base, ConnectionStrings:Pos, para actualizarlo a mano)." -f $base, $guardadas[0].FullName) 2
    }
    if (-not $Forzar) {
        Terminar "NO VENDAS EN ESTA CAJA: no esta la base en ${base}, el servicio no contesta y en esta PC no hay ninguna guardada. Si el servicio nunca ha arrancado (en esta caja nunca se ha vendido), no hay nada que respaldar: actualizar.ps1 -Forzar. Si usa otra base (ConnectionStrings:Pos), se actualiza a mano. Si no, avisa a soporte." 2
    }
    Escribir "No esta la base en ${base} ni hay ninguna guardada: se sigue sin respaldarla (-Forzar)." 'Yellow'
}

# «Ya está instalada» no es «se puede vender» (revisión del #345, nota 7): con el servicio habilitado, tiene que contestar con esa versión. En
# marcha o arrancando, se le espera; detenido, se arranca (lo mismo hace después el instalador: así, volver a correrlo sigue arrancándolo),
# salvo sin la base en su lugar (Sin-La-Base: crearía una vacía). Si no contesta, también en marcha, termina con 2 y NO VENDAS. Deshabilitado
# no se toca: así lo deja a propósito un script que no pudo terminar (o una mudanza a medias), y el instalador ya dice NO VENDAS.
function Revisar-Que-Contesta([string]$version) {
    $ahora = Get-Service -Name $nombre -ErrorAction SilentlyContinue
    if (-not $ahora -or $ahora.StartType -eq 'Disabled') { return }
    $porque = $null
    if ($ahora.Status -eq 'Stopped') {
        if (-not (Test-Path -LiteralPath $base)) { Sin-La-Base }
        Escribir 'El servicio esta detenido: se arranca y se espera a que conteste...'
        $fallo = Arrancar-Servicio
        if ($fallo) { $porque = "Windows no lo pudo arrancar: $fallo" }
    }
    if (-not $porque) {
        $resultado = Esperar-Servicio $version $segundosParaContestar
        if ($resultado.Bien) { return }
        $porque = $resultado.Porque
    }
    $queHacer = 'Vuelve a correr el instalador; si sigue igual, avisa a soporte.'
    if ((Get-Service -Name $nombre).Status -ne 'Stopped') {
        $queHacer = 'Puede estar preparando la base: espera unos minutos y vuelve a correr el instalador; si sigue igual, avisa a soporte. Si se cambio su puerto (Urls en servicio.json), pasalo con -Puerto.'
    }
    Terminar ("NO VENDAS EN ESTA CAJA: ya esta instalada la {0}, pero el servicio no contesta en {1} ({2}). {3}" -f $version, $estadoUrl, $porque, $queHacer) 2
}

# ══ 1. Qué hay y qué trae el paquete ══

if ([Environment]::Is64BitOperatingSystem -and -not [Environment]::Is64BitProcess) {
    Terminar 'Esta es la ventana de PowerShell de 32 bits (x86): abre Windows PowerShell (sin x86) como administrador.'
}
if ($PSVersionTable.PSVersion.Major -lt 6) { [System.Net.WebRequest]::DefaultWebProxy = New-Object System.Net.WebProxy }
# A media mudanza (instalar-pc.ps1, «Sacar»): la base de esta PC ya viaja en su paquete y su servicio quedó detenido y deshabilitado a
# propósito. Con la marca el servicio no arranca: la versión nueva «no contestaría» y esto terminaría regresando a la de antes, o sin
# poder regresar. Antes de tocar nada (ni los restos de una actualización que no terminó).
if (Test-Path -LiteralPath (Join-Path $datos 'pos.db.mudada')) {
    Terminar 'La base de esta PC se saco para mudarla a otra PC: aqui no se actualiza nada; corre el instalador y elige «Terminar la mudanza» o «Cancelar la mudanza». El instalador actualiza despues.'
}
# Que esta ventana no tenga abierta ninguna carpeta del programa (no se dejaría cambiar).
Set-Location -LiteralPath $paquete
[IO.Directory]::SetCurrentDirectory($paquete)

$nuevoServicio = Join-Path $paquete 'servicio\PapeleriaPos.Servicio.exe'
$nuevaCaja = Join-Path $paquete 'caja\PapeleriaPos.Caja.exe'
if (-not (Test-Path -LiteralPath $nuevoServicio) -or -not (Test-Path -LiteralPath $nuevaCaja)) {
    Terminar "Esta carpeta no es un paquete completo: falta servicio\PapeleriaPos.Servicio.exe o caja\PapeleriaPos.Caja.exe ($paquete)."
}
# Sin la marca de «descargado de internet»: Windows no pregunta al abrir la caja.
Get-ChildItem -LiteralPath $paquete -Recurse -File -Force | Unblock-File -ErrorAction SilentlyContinue

Escribir "Papeleria POS: actualizar esta PC con el paquete de $paquete"
Limpiar-Restos
$servicio = Servicio-Instalado
$cajaInstalada = Test-Path -LiteralPath (Join-Path $carpetaCaja 'PapeleriaPos.Caja.exe')
if (-not $servicio -and -not $cajaInstalada) {
    Terminar 'En esta PC no esta instalado el servicio ni la caja. La primera vez se instalan con servicio\instalar-servicio.ps1 y caja\instalar-caja.ps1.'
}

# ── Una actualización anterior que se cortó (su nota): se termina o se regresa (Retomar-Si-Se-Corto). Y lo de antes de tocar nada ──
# En el mismo try, hasta la caja cerrada (revisión del #342, O1): un error que no se esperaba en este tramo, hacia adelante o con el servicio
# como lo dejó un corte, también dice cómo quedó y, si no queda funcionando, NO VENDAS con 2 (Fallo-Inesperado). Si llega al final, sigue
# Actualizar; si se interrumpe (Ctrl+C), Al-Interrumpirse dice cómo quedó.
$script:revisado = $false
try {
    Retomar-Si-Se-Corto

    $versionNuevaServicio = Leer-Version $nuevoServicio
    $versionNuevaCaja = Leer-Version $nuevaCaja
    $versionServicio = $null
    $versionCaja = $null
    if ($servicio) { $versionServicio = Leer-Version $servicio.Exe }
    if ($cajaInstalada) { $versionCaja = Leer-Version (Join-Path $carpetaCaja 'PapeleriaPos.Caja.exe') }
    if ($servicio) { Escribir ('  Servicio: {0} -> {1}   ({2})' -f (Texto $versionServicio), $versionNuevaServicio.Texto, $servicio.Carpeta) }
    else { Escribir '  Servicio: no esta instalado en esta PC (solo se actualiza la caja).' }
    if ($cajaInstalada) { Escribir ('  Caja:     {0} -> {1}' -f (Texto $versionCaja), $versionNuevaCaja.Texto) }
    else { Escribir '  Caja:     no esta instalada en esta PC (solo se actualiza el servicio).' }

    $anteriores = @()
    $todasIguales = $true
    foreach ($parte in @(
            @{ Que = 'el servicio'; Hay = [bool]$servicio; Antes = $versionServicio; Despues = $versionNuevaServicio },
            @{ Que = 'la caja'; Hay = $cajaInstalada; Antes = $versionCaja; Despues = $versionNuevaCaja })) {
        if (-not $parte.Hay) { continue }
        if (-not $parte.Antes -or $parte.Despues.Numero -ne $parte.Antes.Numero) { $todasIguales = $false }
        if ($parte.Antes -and $parte.Despues.Numero -lt $parte.Antes.Numero) {
            $anteriores += '{0} ({1} -> {2})' -f $parte.Que, $parte.Antes.Texto, $parte.Despues.Texto
        }
    }
    if ($anteriores.Count -gt 0 -and -not $Forzar) {
        Terminar ('El paquete trae una version anterior a la instalada: {0}. Para regresar a ella a proposito: actualizar.ps1 -Forzar.' -f ($anteriores -join ' y '))
    }
    if ($todasIguales -and -not $Forzar) {
        # Antes de decirlo: habilitado, el servicio tiene que contestar (si no, termina con 2).
        if ($servicio -and $versionServicio) { Revisar-Que-Contesta $versionServicio.Texto }
        Escribir 'Ya esta instalada esta version: no hay nada que actualizar (para volver a ponerla: actualizar.ps1 -Forzar).' 'Green'
        $ahora = $null
        if ($servicio) { $ahora = Get-Service -Name $nombre -ErrorAction SilentlyContinue }
        if ($ahora -and $ahora.StartType -eq 'Disabled') {
            if (Test-Path -LiteralPath $base) { Escribir ('Ojo: el servicio esta {0} ({1}). Para volver a ponerlo y arrancarlo: actualizar.ps1 -Forzar.' -f $ahora.Status, $ahora.StartType) 'Yellow' }
            else { Escribir ('Ojo: el servicio esta {0} ({1}) y no esta la base en {2}: no lo habilites sin soporte.' -f $ahora.Status, $ahora.StartType, $base) 'Yellow' }
        }
        $script:porQueNoVender = 'habilitalo y arrancalo en Servicios (Papeleria POS, Automatico), o vuelve a ponerlo con actualizar.ps1 -Forzar'
        Abrir-El-Cifrado
        Salir 0
    }
    if ($anteriores.Count -gt 0) { Escribir ('Se pone una version anterior: {0} (-Forzar).' -f ($anteriores -join ' y ')) 'Yellow' }

    $script:anterior = Texto $versionServicio
    $nueva = $versionNuevaServicio.Texto
    if (-not $servicio) { $script:anterior = Texto $versionCaja; $nueva = $versionNuevaCaja.Texto }

    # ══ 2. Antes de tocar nada ══

    $yaDanada = $false
    if ($servicio) {
        if (-not (Test-Path -LiteralPath $servicio.Exe)) {
            if (-not $Forzar) { Terminar "El servicio esta registrado, pero su programa no esta en $($servicio.Exe). Reinstalalo con servicio\instalar-servicio.ps1 -Quitar y luego servicio\instalar-servicio.ps1; con -Forzar se pone este encima." }
            Escribir "El programa del servicio no estaba en $($servicio.Exe): se pone el del paquete (-Forzar)." 'Yellow'
        }
        if (-not (Test-Path -LiteralPath $base)) { Sin-La-Base }
        if (Test-Path -LiteralPath (Join-Path $datos 'pos.db.danada')) {
            $yaDanada = $true
            if (-not $Forzar) { Terminar 'La base tiene el aviso de danada (pos.db.danada): primero se restaura un respaldo sano (lo dice la franja de la caja). Actualizar no lo arregla; con -Forzar se actualiza igual.' }
        }
        if ($servicio.Estado -eq 'Running') {
            $estadoAntes = $null
            for ($intento = 1; $intento -le 8 -and -not $estadoAntes; $intento++) {
                $estadoAntes = Leer-Estado
                if (-not $estadoAntes) { Start-Sleep -Seconds 2 }
            }
            if (-not $estadoAntes -and $script:siguiendoAdelante) {
                Escribir "El servicio de la actualizacion que se corto no contesta (ya se sabe): se sigue." 'Yellow'
            } elseif (-not $estadoAntes) {
                if (-not $Forzar) { Terminar "El servicio esta en marcha pero no contesta en $estadoUrl. Si se cambio su puerto (Urls en servicio.json), pasalo con -Puerto; con -Forzar se actualiza igual (y si algo sale mal, no se podra saber si la version de antes quedo bien)." }
                Escribir "El servicio no contesta en $estadoUrl; se sigue (-Forzar)." 'Yellow'
            } elseif ($estadoAntes.avisoBase) {
                $yaDanada = $true
                if (-not $Forzar) { Terminar "El servicio ya avisa: $($estadoAntes.avisoBase) Actualizar no lo arregla; con -Forzar se actualiza igual." }
            }
        }
        if (Test-Path -LiteralPath $servicio.Carpeta) {
            $propios = @(Ajustes-Propios $servicio.Carpeta (Join-Path $paquete 'servicio'))
            if ($propios.Count -gt 0) {
                $lista = ($propios | Select-Object -First 12) -join ', '
                if (-not $Forzar) {
                    Terminar ("El appsettings del programa instalado trae ajustes que el del paquete no trae igual: {0}. Lo de esta PC va en {1}, que actualizar no toca (la clave de eleventa no: va solo en la variable de entorno Eleventa__Clave del servicio). Pasalos ahi (como administrador) y vuelve a correr actualizar.ps1. Con -Forzar se actualiza sin ellos; el appsettings de antes queda en el respaldo." -f $lista, $configuracion)
                }
                Escribir "Se actualiza sin los ajustes propios del appsettings de antes (-Forzar): $lista." 'Yellow'
            }
        }
    }

    $necesario = [long]0
    if ($servicio) {
        $deLaBase = [long]0
        foreach ($archivo in $archivosDeLaBase) { $deLaBase += Tamano (Join-Path $datos $archivo) }
        foreach ($item in (De-La-Migracion $datos)) { $deLaBase += Tamano $item.FullName }
        # Tres copias de la base: su respaldo de esta vez, el que hace la versión nueva antes de migrarla (1C) y la que se pone si regresa (la
        # que hay se aparta, no se borra: revisión del #323).
        $necesario += 3 * $deLaBase
        $necesario += (Tamano $servicio.Carpeta) + (Tamano (Join-Path $paquete 'servicio'))
    }
    if ($cajaInstalada) { $necesario += (Tamano $carpetaCaja) + (Tamano (Join-Path $paquete 'caja')) }
    $libre = (New-Object System.IO.DriveInfo ([IO.Path]::GetPathRoot($datos))).AvailableFreeSpace
    if ($libre -lt $necesario + 500MB) {
        Terminar ('No hay espacio en el disco para el respaldo (y para regresar, si hiciera falta): hacen falta unos {0:N0} MB y hay {1:N0} MB libres.' -f (($necesario + 500MB) / 1MB), ($libre / 1MB))
    }

    # ══ 3. La caja ══

    if ($cajaInstalada) {
        Cerrar-Caja
        Revisar-Que-Se-Mueve $carpetaCaja
    }
    $script:revisado = $true
} catch {
    Fallo-Inesperado $_
} finally {
    if (-not $script:revisado) { Al-Interrumpirse }
}

# ══ 4. a 8.: del respaldo a revisar que contesta (en una función: si se interrumpe a la mitad, el final del script lo atiende) ══

function Actualizar {
    # ── 4. y 5. Detener el servicio y respaldar ──

    $sello = Get-Date -Format 'yyyy-MM-dd_HH.mm.ss'
    $etiqueta = $script:anterior -replace '[^0-9A-Za-z.\-]', '_'
    $script:respaldo = Join-Path $actualizaciones ('{0}-{1}' -f $sello, $etiqueta)
    for ($n = 2; Test-Path -LiteralPath $script:respaldo; $n++) { $script:respaldo = Join-Path $actualizaciones ('{0}-{1}-{2}' -f $sello, $etiqueta, $n) }
    [IO.Directory]::CreateDirectory($script:respaldo) | Out-Null
    # Hasta que el respaldo esté completo (y en el disco): si se corta antes, ese respaldo no sirve ni cuenta entre los que se guardan.
    $aMedias = Join-Path $script:respaldo $marcaDeRespaldoAMedias
    [IO.File]::WriteAllText($aMedias, "Respaldo a medias: se corto mientras se respaldaba.`r`n", $utf8)
    $script:bitacora = Join-Path $script:respaldo 'actualizar.log'
    [IO.File]::WriteAllLines($script:bitacora, $script:pendiente, $utf8)
    Escribir "El respaldo y el registro de esta actualizacion van en $($script:respaldo)."

    try {
        if ($servicio) {
            Escribir 'Deteniendo el servicio...'
            # Desde aquí, cómo queda el servicio lo dice este script: la nota de que se cortó a la mitad sacar la base para la mudanza
            # (instalar-pc.ps1, que con ella lo volvería a habilitar al correr otra vez) ya no vale.
            Remove-Item -LiteralPath (Join-Path $datos 'mudanza-sacando.txt') -Force -ErrorAction SilentlyContinue
            # Antes de deshabilitarlo: si se corta desde aquí, la siguiente vez sabe por qué quedó deshabilitado.
            $script:tocado = $true
            Escribir-Nota 'respaldando'
            # Si se siguió hacia adelante, esta nota reemplazó a la de la que se cortó (Detener-O-Seguir): su porqué ya no vale.
            $script:porQueNoVender = $null
            Set-Service -Name $nombre -StartupType Disabled
            Detener-Servicio
            Escribir 'Respaldando la base y el servicio...'
            Respaldar-Base (Join-Path $script:respaldo 'base')
            if (Test-Path -LiteralPath $servicio.Carpeta) { Copiar-Carpeta $servicio.Carpeta (Join-Path $script:respaldo 'servicio') }
        }
        if ($cajaInstalada) {
            Escribir 'Respaldando la caja...'
            Copiar-Carpeta $carpetaCaja (Join-Path $script:respaldo 'caja')
        }
        # Los programas, de una vez (la base ya se asentó archivo por archivo).
        Asentar-Disco @((Join-Path $script:respaldo 'servicio'), (Join-Path $script:respaldo 'caja'))
        Remove-Item -LiteralPath $aMedias -Force
    } catch {
        Escribir "No se pudo respaldar: $(Mensaje $_)" 'Red'
        if ($servicio -and $script:adelanteDe) {
            # Hacia adelante no se habilita ni se arranca: el servicio de esa vez no quedó. La nota de este respaldo se queda (adelante): al
            # correrlo otra vez se decide igual (revisión del #342, O2).
            Escribir 'No se cambio ningun programa, y el servicio sigue sin quedar: no se arranca.' 'Red'
            $script:porQueNoVender = Por-Que-No-Vender-Adelante
            Salir 1
        }
        if ($servicio) {
            # Cada cosa por su lado: si no se pudo habilitar o arrancar, se dice, y la nota se queda («respaldando»): al correrlo otra
            # vez, el servicio vuelve a quedar como estaba. Si quedó funcionando, se quita: no se cambió nada.
            try { Set-Service -Name $nombre -StartupType (Modo-De-Arranque $servicio.Modo) }
            catch { Escribir "No se pudo volver a habilitar el servicio: $(Mensaje $_)." 'Red' }
            $fallo = Arrancar-Servicio
            if ($fallo) { Escribir "  Windows no lo pudo arrancar: $fallo" 'Red' }
            if (-not (Como-Quedo-El-Servicio)) { Quitar-Nota }
        }
        Escribir 'No se cambio nada: los programas y la base siguen como estaban.' 'Red'
        $script:porQueNoVender = 'no se cambio ningun programa, pero no se pudo volver a dejar funcionando. Habilitalo y arrancalo en Servicios (Papeleria POS, Automatico), o vuelve a correr el instalador (o actualizar.ps1), que lo deja como estaba y actualiza'
        Salir 1
    }

    # ── 6., 7. y 8. Cambiar, arrancar y revisar ──

    $script:inicioDelCambio = Get-Date
    $script:arranque = $null
    # Lo de la base en una vuelta atrás: hasta que la versión nueva arranca, no se toca (Arrancar-Y-Revisar).
    $script:conBase = 'no'
    $script:apartada = $null
    $script:estadoBase = $null
    $script:apartadaDicha = $false
    $script:conservarDanada = $false
    # Lo que ya se cambió: es lo único que regresa la vuelta atrás.
    $script:cambiado = @{ Servicio = $false; Ruta = $false; Caja = $false }
    # El respaldo ya está completo: desde aquí, un corte se termina o se regresa con él.
    if ($servicio) {
        Respaldos-Existentes
        try { Escribir-Nota 'cambiando' }
        catch { Regresar "no se pudo dejar la nota ${notaDeActualizacion} ($(Mensaje $_))" }
    }
    try {
        # Respaldar tarda: alguien pudo abrirla mientras. Se regresa antes de cambiar nada, y basta con cerrarla y correr esto otra vez.
        if ($cajaInstalada -and (Cajas-Abiertas).Count -gt 0) { throw 'se abrio la caja mientras se respaldaba: cierrala y vuelve a correr actualizar.ps1' }
        if ($servicio) {
            Escribir 'Poniendo el servicio nuevo...'
            Reemplazar-Carpeta $carpetaServicio (Join-Path $paquete 'servicio') 'Servicio'
            if (-not (Misma-Carpeta $servicio.Carpeta $carpetaServicio)) {
                # Con la ruta entre comillas (Archivos de programa lleva espacio). Sin borrar el servicio: se queda todo lo demás,
                # como su variable de entorno con la clave de eleventa.
                $script:cambiado.Ruta = $true
                Cambiar-Ruta ('"{0}"' -f (Join-Path $carpetaServicio 'PapeleriaPos.Servicio.exe'))
            }
            Preparar-Datos
        }
        if ($cajaInstalada) {
            Escribir 'Poniendo la caja nueva...'
            Reemplazar-Carpeta $carpetaCaja (Join-Path $paquete 'caja') 'Caja'
        }
    } catch {
        Regresar "no se pudieron poner los programas nuevos ($(Mensaje $_))"
    }

    if ($servicio) {
        $resultado = Arrancar-Y-Revisar
        if (-not $resultado.Bien) { Regresar $resultado.Porque }
    }

    Escribir ''
    Escribir "Actualizado de $($script:anterior) a $nueva." 'Green'
    if ($script:cambiado.Ruta) { Escribir "El servicio estaba en $($servicio.Carpeta): ahora va en $carpetaServicio. La carpeta de antes ya no se usa (se puede borrar)." }
    Escribir "El respaldo de antes (la base, el servicio y la caja) quedo en $($script:respaldo)."
    if ($cajaInstalada) { Escribir 'Ya se puede abrir la caja.' }
    Quitar-Nota
    Limpiar-Actualizaciones
    Abrir-El-Cifrado
    Salir 0
}

try {
    Actualizar
} catch {
    Fallo-Inesperado $_
} finally {
    Al-Interrumpirse
}
