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
       sus marcas y lo que deja el servicio al migrarla), la carpeta del servicio y la de la caja. Se guardan las últimas 3.
    6. Cambia las carpetas del programa por las del paquete, en C:\Program Files\PapeleriaPos. Un servicio instalado en otra
       carpeta (como se hacía antes) queda ahí, y su carpeta de antes ya no se usa. servicio.json no se toca (si no hay, se pone
       la plantilla, sin ajustes).
    7. Arranca el servicio y espera a que http://localhost:5080/api/estado conteste con la versión nueva.
    8. Si no contesta, se detiene solo o la revisión de la base al arrancar dice que está dañada, regresa solo a la versión de
       antes: las carpetas y también la base del respaldo (las migraciones pudieron cambiarla). Dice dónde quedó el registro.

    Termina con 0 si quedó (o no había nada que hacer), con 1 si no se actualizó (una revisión, se canceló o regresó a la de
    antes) y con 2 si tampoco pudo regresar solo: entonces lo de antes está completo en el respaldo. También con 2, sin cambiar nada,
    si una vez anterior no pudo regresar sola y el servicio sigue deshabilitado (abajo).

    A media mudanza no actualiza nada (termina con 1, sin cambiar nada): si junto a la base está la marca pos.db.mudada, la base de
    esta PC se sacó para mudarla a otra PC y su servicio quedó detenido y deshabilitado a propósito (instalar-pc.ps1, «Sacar»). Con
    la marca el servicio no arranca: la versión nueva no contestaría. La mudanza se termina o se cancela con el instalador, que
    después actualiza.

    Si se corta a la mitad (se va la luz, se cierra la ventana), correrlo otra vez con el paquete (o el instalador, que lo corre) lo
    resuelve con el respaldo de esa vez (auditoría 2, A12-03). Desde antes de deshabilitar el servicio hasta que queda como debe, deja la
    nota C:\ProgramData\PapeleriaPos\actualizando.txt con la fase, el respaldo y las versiones. Con ella, al correr otra vez:
      - si no se alcanzó a cambiar ningún programa, el servicio vuelve a quedar como estaba (habilitado y en marcha) y se actualiza;
      - si los programas nuevos ya estaban puestos, se termina: se habilita, se arranca y se espera a que conteste. Si no contesta,
        regresa a la versión de antes con el respaldo de esa vez, el programa y la base juntos (termina con 1);
      - si quedó a medias de otra forma (un programa nuevo y otro no, o a media vuelta atrás), primero pone lo de antes con ese respaldo
        (los programas y la base) y después actualiza como siempre;
      - si la vuelta atrás no pudo y dejó el servicio deshabilitado a propósito, no cambia nada y termina con 2, hasta que se regrese
        a mano (o con -Forzar).
    Regresar al programa de antes siempre va con la base de antes: nunca un programa viejo sobre una base ya migrada. Un corte durante
    la migración del primer arranque es otro caso: la nota se queda hasta que la versión nueva contesta, así que correrlo otra vez
    espera a que conteste y, si no, regresa con el respaldo de esa vez.

    -Forzar           Pone una versión anterior o la misma, cierra la caja sin preguntar y sigue aunque no pase una revisión del
                      paso 2 (cada una dice qué pasa con -Forzar).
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
$estadoUrl = "http://localhost:$Puerto/api/estado"
# La base con su -wal y su -shm, y las marcas de la base contra apagones: se respaldan y se regresan juntas, tal como estaban.
$archivosDeLaBase = @('pos.db', 'pos.db-wal', 'pos.db-shm', 'pos.db.en-uso', 'pos.db.danada')
# Lo que deja el servicio al migrar la base (MigracionConRespaldo): su marca, la copia de su respaldo mientras la pone y la base a medio
# migrar que apartó. También va y viene con la base; al regresar, lo de la versión nueva se aparta en el respaldo de esa vez.
$deLaMigracion = @('pos.db.migrando', 'pos.db.regresando*', 'migracion-cortada')
# El respaldo que hace el servicio antes de migrar (pos-AAAA-MM-DD-antes-de-migrar-….db, Respaldos.AntesDeMigrar): es de la base de
# antes, la que hace falta para regresar a mano. No se aparta con los de la versión nueva.
$antesDeMigrar = 'antes-de-migrar'
$segundosParaDetener = 90
$conservar = 3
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
    Escribir $porque 'Red'
    Escribir 'No se cambio nada.'
    exit $codigo
}

# Sale a propósito ya empezado el cambio: el servicio queda como lo dejó cada camino (ver el final del script).
$script:terminado = $false
function Salir([int]$codigo) {
    $script:terminado = $true
    exit $codigo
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

# ── La nota de la actualización en curso (actualizando.txt) ──

# «clave=valor»; nada si no está o no se pudo leer.
function Leer-Nota {
    if (-not (Test-Path -LiteralPath $notaDeActualizacion -PathType Leaf)) { return $null }
    try {
        $claves = @{}
        foreach ($renglon in [IO.File]::ReadAllLines($notaDeActualizacion, [Text.Encoding]::UTF8)) {
            $igual = $renglon.IndexOf('=')
            if ($renglon.StartsWith('#') -or $igual -le 0) { continue }
            $claves[$renglon.Substring(0, $igual).Trim()] = $renglon.Substring($igual + 1).Trim()
        }
        $claves
    } catch {
        Escribir "  No se pudo leer ${notaDeActualizacion}: $(Mensaje $_)"
        $null
    }
}

# Con lo de esta actualización y esa fase. Primero a un archivo aparte, ya en el disco, y luego en lugar de la nota: un corte a la mitad no
# deja una nota a medias.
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
        "desde=$desde",
        "arranco=$arranco")
    $temporal = "$notaDeActualizacion.nueva"
    $bytes = $utf8.GetBytes(($lineas -join "`r`n") + "`r`n")
    $flujo = New-Object IO.FileStream -ArgumentList $temporal, ([IO.FileMode]::Create), ([IO.FileAccess]::Write), ([IO.FileShare]::None), 4096, ([IO.FileOptions]::WriteThrough)
    try { $flujo.Write($bytes, 0, $bytes.Length); $flujo.Flush($true) } finally { $flujo.Dispose() }
    # Sin copia de la de antes: [NullString], porque $null llegaría como texto vacío.
    if (Test-Path -LiteralPath $notaDeActualizacion) { [IO.File]::Replace($temporal, $notaDeActualizacion, [NullString]::Value) }
    else { [IO.File]::Move($temporal, $notaDeActualizacion) }
}

function Quitar-Nota {
    Remove-Item -LiteralPath $notaDeActualizacion -Force -ErrorAction SilentlyContinue
    Remove-Item -LiteralPath "$notaDeActualizacion.nueva" -Force -ErrorAction SilentlyContinue
}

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
        Escribir 'El servicio no se toco. Al volver a correr el instalador (o actualizar.ps1), la carpeta de la caja se recupera sola.' 'Red'
        exit 1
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
    # Windows lo da por detenido un poco antes de que termine su proceso, que todavía tiene abierta la base.
    if ($idProceso -gt 0 -and (Get-Process -Id $idProceso -ErrorAction SilentlyContinue)) {
        Wait-Process -Id $idProceso -Timeout 30 -ErrorAction SilentlyContinue
        Stop-Process -Id $idProceso -Force -ErrorAction SilentlyContinue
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

function Leer-Ajustes([string]$archivo) {
    try { $json = Get-Content -LiteralPath $archivo -Raw -Encoding UTF8 | ConvertFrom-Json } catch { return $null }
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

function Respaldar-Base([string]$destino) {
    [IO.Directory]::CreateDirectory($destino) | Out-Null
    foreach ($archivo in $archivosDeLaBase) {
        $origen = Join-Path $datos $archivo
        if (Test-Path -LiteralPath $origen) {
            Copy-Item -LiteralPath $origen -Destination $destino -Force
            if ((Get-Item -LiteralPath $origen).Length -ne (Get-Item -LiteralPath (Join-Path $destino $archivo)).Length) { throw "La copia de $archivo no salio completa." }
        }
    }
    foreach ($item in (De-La-Migracion $datos)) { Copy-Item -LiteralPath $item.FullName -Destination $destino -Recurse -Force }
}

# Lo de la migración que hay en una carpeta ($deLaMigracion).
function De-La-Migracion([string]$carpeta) {
    if (-not (Test-Path -LiteralPath $carpeta)) { return @() }
    @(Get-ChildItem -LiteralPath $carpeta -Force | Where-Object { $nombre = $_.Name; @($deLaMigracion | Where-Object { $nombre -like $_ }).Count -gt 0 })
}

# Tal como estaba: lo que no estaba en el respaldo (un -wal de la versión nueva, una marca) se quita antes, y lo que dejó la versión nueva
# al migrar se aparta en el respaldo de esa vez.
function Restaurar-Base([string]$desde) {
    foreach ($archivo in $archivosDeLaBase) {
        $actual = Join-Path $datos $archivo
        if ($archivo -ne 'pos.db' -and (Test-Path -LiteralPath $actual)) { Remove-Item -LiteralPath $actual -Force }
    }
    $deLaNueva = @(De-La-Migracion $datos)
    if ($deLaNueva.Count -gt 0) {
        $aparte = Join-Path $script:respaldo 'migracion-de-la-version-nueva'
        $otra = 1
        while (Test-Path -LiteralPath $aparte) { $otra++; $aparte = Join-Path $script:respaldo "migracion-de-la-version-nueva-$otra" }
        [IO.Directory]::CreateDirectory($aparte) | Out-Null
        foreach ($item in $deLaNueva) { Move-Item -LiteralPath $item.FullName -Destination $aparte -Force }
        Escribir "  Lo que dejo la version nueva al migrar la base se aparto en $aparte."
    }
    foreach ($archivo in $archivosDeLaBase) {
        $guardado = Join-Path $desde $archivo
        if (Test-Path -LiteralPath $guardado) { Copy-Item -LiteralPath $guardado -Destination (Join-Path $datos $archivo) -Force }
    }
    foreach ($item in (De-La-Migracion $desde)) { Copy-Item -LiteralPath $item.FullName -Destination $datos -Recurse -Force }
}

# Los respaldos diarios que alcanzó a hacer la versión nueva son de su base, ya migrada: se apartan para que el de hoy lo vuelva a
# hacer la de antes. El de antes de migrar se queda a la vista: es de la base de antes.
function Apartar-Respaldos-Nuevos([datetime]$desde) {
    if (-not (Test-Path -LiteralPath $respaldosDelServicio)) { return }
    $nuevos = @(Get-ChildItem -LiteralPath $respaldosDelServicio -File -Filter 'pos-*' |
        Where-Object { $_.LastWriteTime -ge $desde -and $_.Name -notlike "*-$antesDeMigrar-*" })
    if ($nuevos.Count -eq 0) { return }
    $aparte = Join-Path $script:respaldo 'respaldos-de-la-version-nueva'
    [IO.Directory]::CreateDirectory($aparte) | Out-Null
    foreach ($archivo in $nuevos) { Move-Item -LiteralPath $archivo.FullName -Destination $aparte -Force }
    Escribir "  Los respaldos diarios que hizo la version nueva se apartaron en $aparte."
}

function Limpiar-Actualizaciones {
    if (-not (Test-Path -LiteralPath $actualizaciones)) { return }
    $todas = @(Get-ChildItem -LiteralPath $actualizaciones -Directory | Where-Object { $_.Name -match '^\d{4}-\d{2}-\d{2}_' } | Sort-Object Name -Descending)
    foreach ($vieja in @($todas | Select-Object -Skip $conservar)) {
        try { Borrar-Carpeta $vieja.FullName; Escribir "  Se borro el respaldo de una actualizacion vieja: $($vieja.Name)." }
        catch { Escribir "  No se pudo borrar $($vieja.FullName): $(Mensaje $_)" }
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

# Pone otra vez lo de antes con el respaldo, solo lo que se alcanzó a cambiar: el programa del servicio (y su ruta), la caja y, si la
# versión nueva llegó a arrancar, la base: el programa de antes siempre con su base. El servicio queda detenido y deshabilitado. Si algo no
# se pudo, lanza el error.
function Poner-Lo-De-Antes {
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
        if ($script:arranque) {
            # Las migraciones de la versión nueva pudieron cambiar la base.
            Apartar-Respaldos-Nuevos $script:inicioDelCambio
            Restaurar-Base (Join-Path $script:respaldo 'base')
        }
    }
    if ($script:cambiado.Caja) { Reemplazar-Carpeta $carpetaCaja (Join-Path $script:respaldo 'caja') }
}

# Lo de antes no se pudo poner solo: el servicio, detenido y deshabilitado, y la nota lo dice. Termina el script con 2.
function No-Pudo-Regresar([string]$falla, [string]$porque) {
    Escribir "No se pudo regresar solo: $falla" 'Red'
    if ($servicio) {
        # Que nada toque la base hasta regresarla a mano.
        try { Set-Service -Name $nombre -StartupType Disabled; Detener-Servicio } catch { }
        # Con la nota así, correr esto otra vez no lo arranca: dice que se regrese a mano.
        try { Escribir-Nota 'no-regreso' } catch { }
        Escribir 'El servicio quedo detenido y deshabilitado, para que nada toque la base hasta regresarla a mano.' 'Red'
    }
    Escribir "Lo de antes esta completo en $($script:respaldo): base\, servicio\ y caja\. Para regresarlo a mano: docs/pruebas-en-tienda.md, 'Actualizar la caja 2 del piloto'." 'Red'
    Escribir "El registro de lo que paso: $($script:bitacora)"
    Escribir "La version nueva no quedo porque $porque."
    Salir 2
}

# Regresa a lo de antes con el respaldo (Poner-Lo-De-Antes) y lo arranca. Termina el script.
function Regresar([string]$porque) {
    Escribir "La version nueva no quedo: $porque." 'Yellow'
    if ($script:arranque) { Mostrar-Eventos $script:arranque }
    Escribir "Se regresa a la version $($script:anterior) con el respaldo..." 'Yellow'
    # Si esto también se corta, la siguiente vez regresa otra vez con el mismo respaldo.
    if ($servicio) { try { Escribir-Nota 'regresando' } catch { Escribir "  (No se pudo dejar la nota ${notaDeActualizacion}: $(Mensaje $_))" } }
    try {
        Poner-Lo-De-Antes
        if ($servicio) {
            Set-Service -Name $nombre -StartupType (Modo-De-Arranque $servicio.Modo)
            $fallo = Arrancar-Servicio
            if (-not $fallo -and $versionServicio) {
                $resultado = Esperar-Servicio $versionServicio.Texto 300
                if (-not $resultado.Bien) { $fallo = $resultado.Porque }
            }
            if ($fallo) { throw "la version de antes tampoco contesto: $fallo" }
        }
    } catch {
        No-Pudo-Regresar (Mensaje $_) $porque
    }
    Quitar-Nota
    Limpiar-Actualizaciones
    # El instalador enseña solo los últimos 3 renglones (instalar-pc.ps1, Lo-Que-Dijo): el porqué va al final.
    Escribir "El registro: $($script:bitacora) (y en el Visor de eventos de Windows: Registros de Windows, Aplicacion)."
    Escribir "Se regreso a la version $($script:anterior): el servicio contesta, y la base y la caja son las de antes de actualizar. Ya se puede abrir la caja." 'Yellow'
    Escribir "La version nueva no quedo porque $porque."
    Salir 1
}

# ── 7. y 8.: arrancar la versión nueva y revisar que conteste (al actualizar, y al terminar una actualización que se cortó) ──

function Arrancar-Y-Revisar {
    Escribir "Arrancando el servicio y esperando a que conteste con la version $nueva..."
    $script:arranque = Get-Date
    # Antes de habilitarlo: desde aquí la base pudo migrarse, y una vuelta atrás la regresa.
    try { Escribir-Nota 'cambiando' } catch { Regresar "no se pudo dejar la nota ${notaDeActualizacion} ($(Mensaje $_))" }
    Set-Service -Name $nombre -StartupType (Modo-De-Arranque $servicio.Modo)
    $servicioAhora = Get-Service -Name $nombre
    # Al terminar una que se cortó, Windows pudo haberlo arrancado ya: se le espera, no se arranca encima.
    if ($servicioAhora.Status -eq 'StopPending') { try { $servicioAhora.WaitForStatus('Stopped', (New-TimeSpan -Seconds 30)) } catch { } }
    if ((Get-Service -Name $nombre).Status -eq 'Stopped') {
        $fallo = Arrancar-Servicio
        if ($fallo) { Regresar "Windows no lo pudo arrancar ($fallo)" }
    }
    $resultado = Esperar-Servicio $nueva ($MinutosDeEspera * 60)
    if (-not $resultado.Bien) {
        Regresar "no contesto con la version $nueva ($($resultado.Porque))"
    }
    if ($resultado.Estado.avisoBase -and -not $yaDanada) {
        Regresar "la revision de la base al arrancar aviso: $($resultado.Estado.avisoBase)"
    }
}

# Ctrl+C o un error que no se esperaba, ya empezado el cambio: el servicio no se queda deshabilitado sin decirlo. La nota se queda: al
# correrlo otra vez, se termina o se regresa con su respaldo.
function Al-Interrumpirse {
    if ($script:terminado -or -not $servicio) { return }
    try { Set-Service -Name $nombre -StartupType (Modo-De-Arranque $servicio.Modo) } catch { }
    Escribir 'Se interrumpio a la mitad. Vuelve a correr actualizar.ps1 con este paquete (o el instalador): termina lo que quedo a medias, o regresa con su respaldo.' 'Red'
    if ($script:respaldo) { Escribir "Lo de antes esta en $($script:respaldo)." 'Red' }
}

# ── Una actualización que se cortó (la nota) ──

# Lo de esa vez, para terminarla o regresar con su respaldo: su respaldo y su registro, las versiones, el servicio como estaba antes de
# empezar (su ruta y su modo) y lo que se alcanzó a cambiar.
function Retomar-La-Cortada($nota) {
    $script:respaldo = $nota['respaldo']
    $script:bitacora = Join-Path $script:respaldo 'actualizar.log'
    foreach ($linea in $script:pendiente) { [IO.File]::AppendAllText($script:bitacora, $linea + "`r`n", $utf8) }
    $script:anterior = $nota['anterior']
    $script:inicioDelCambio = Fecha-De $nota['desde']
    $script:arranque = Fecha-De $nota['arranco']
    $script:yaDanada = $nota['danada'] -eq 'si'
    $ahora = $script:servicio
    $script:servicio = Servicio-De $nota['ruta'] $nota['modo'] $ahora.Estado
    $script:versionServicio = Leer-Version (Join-Path $script:respaldo 'servicio\PapeleriaPos.Servicio.exe')
    $script:cambiado = @{
        Servicio = Test-Path -LiteralPath (Join-Path $script:respaldo 'servicio')
        Ruta     = $ahora.Ruta -ne $nota['ruta']
        Caja     = $cajaInstalada -and (Test-Path -LiteralPath (Join-Path $script:respaldo 'caja'))
    }
}

# Los programas nuevos ya estaban puestos: falta lo de los pasos 7 y 8.
function Terminar-La-Cortada {
    Arrancar-Y-Revisar
    Quitar-Nota
    Limpiar-Actualizaciones
    Escribir ''
    Escribir "El respaldo de antes (la base, el servicio y la caja) quedo en $($script:respaldo)."
    if ($cajaInstalada) { Escribir 'Ya se puede abrir la caja.' }
    # El instalador enseña los últimos 3 renglones (y busca «se habia cortado a la mitad» en todos).
    Escribir "Se termino la actualizacion que se habia cortado, de $($script:anterior) a ${nueva}: el servicio se volvio a habilitar y contesta." 'Green'
    Salir 0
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

# Una actualización anterior que se cortó (su nota): qué se retoma. Lo de cada fase, arriba; aquí, lo que ya no vale.
$script:cortada = $null
$nota = Leer-Nota
if ($nota) {
    $fase = [string]$nota['fase']
    # Una restauración después de esa vez (deja la base de antes en antes-de-restaurar-<fecha>) que dejó el servicio deshabilitado: es
    # restaurar.ps1 con la base a medio mover, y arrancarlo abriría una base a medias. Eso se arregla como dice restaurar.ps1, no aquí.
    $escrita = (Get-Item -LiteralPath $notaDeActualizacion).LastWriteTime
    $restauradaDespues = @(Get-ChildItem -LiteralPath $datos -Directory -Filter 'antes-de-restaurar-*' -ErrorAction SilentlyContinue |
            Where-Object { $_.CreationTime -gt $escrita }).Count -gt 0
    if (-not $servicio) {
        Escribir 'Quedo la nota de una actualizacion que no termino, pero en esta PC ya no esta el servicio: no hay nada que retomar.'
        Quitar-Nota
    } elseif ($restauradaDespues -and $servicio.Modo -eq 'Disabled') {
        Escribir 'Quedo la nota de una actualizacion que no termino, pero despues una restauracion dejo el servicio deshabilitado (restaurar.ps1): no se retoma.' 'Yellow'
        Quitar-Nota
    } elseif ($fase -eq 'no-regreso') {
        if ($servicio.Modo -ne 'Disabled') {
            Escribir 'Una actualizacion anterior no pudo regresar sola, pero el servicio ya se volvio a habilitar: se sigue como siempre.'
            Quitar-Nota
        } elseif (-not $Forzar) {
            Terminar ("NO VENDAS EN ESTA CAJA: una actualizacion anterior (de {0} a {1}) no pudo regresar sola y dejo el servicio deshabilitado a proposito, para que nada toque la base hasta regresarla a mano. Lo de antes esta completo en {2}: base\, servicio\ y caja\. Para regresarlo: docs/pruebas-en-tienda.md, 'Actualizar la caja 2 del piloto' (con -Forzar se actualiza encima)." -f $nota['anterior'], $nota['nueva'], $nota['respaldo']) 2
        } else {
            Escribir 'Una actualizacion anterior no pudo regresar sola y dejo el servicio deshabilitado: se actualiza encima (-Forzar).' 'Yellow'
            $servicio.Modo = $nota['modo']
            Quitar-Nota
        }
    } elseif ($fase -in @('respaldando', 'cambiando', 'regresando')) {
        $script:cortada = $nota
    } else {
        Escribir "Quedo una nota de actualizacion que no se entiende (fase '$fase'): no se retoma." 'Yellow'
        Quitar-Nota
    }
}

if ($script:cortada) {
    $nota = $script:cortada
    $respaldoCortado = [string]$nota['respaldo']
    $conRespaldo = $nota['fase'] -ne 'respaldando' -and $respaldoCortado -and (Test-Path -LiteralPath $respaldoCortado)
    if ($nota['fase'] -ne 'respaldando' -and -not $conRespaldo) {
        Terminar ("NO VENDAS EN ESTA CAJA: una actualizacion anterior (de {0} a {1}) se corto a la mitad y no esta su respaldo ({2}): no se puede terminar ni regresar sola. Para regresarla: docs/pruebas-en-tienda.md, 'Actualizar la caja 2 del piloto'." -f $nota['anterior'], $nota['nueva'], $respaldoCortado) 2
    }
    # Qué se alcanzó a cambiar: lo instalado contra lo de antes (el respaldo de esa vez) y contra lo nuevo (el paquete).
    $ahoraServicio = Leer-Version $servicio.Exe
    $ahoraCaja = $null
    if ($cajaInstalada) { $ahoraCaja = Leer-Version (Join-Path $carpetaCaja 'PapeleriaPos.Caja.exe') }
    $paqueteServicio = Leer-Version $nuevoServicio
    $paqueteCaja = Leer-Version $nuevaCaja
    $comoAntes = $true
    if ($conRespaldo) {
        $antesServicio = Leer-Version (Join-Path $respaldoCortado 'servicio\PapeleriaPos.Servicio.exe')
        $antesCaja = Leer-Version (Join-Path $respaldoCortado 'caja\PapeleriaPos.Caja.exe')
        if ($antesServicio -and (-not $ahoraServicio -or $ahoraServicio.Numero -ne $antesServicio.Numero)) { $comoAntes = $false }
        if ($cajaInstalada -and $antesCaja -and (-not $ahoraCaja -or $ahoraCaja.Numero -ne $antesCaja.Numero)) { $comoAntes = $false }
        if ($servicio.Ruta -ne $nota['ruta']) { $comoAntes = $false }
    }
    $yaPuesto = $conRespaldo -and $nota['fase'] -eq 'cambiando' -and $paqueteServicio.Texto -eq $nota['nueva'] -and
        $ahoraServicio -and $ahoraServicio.Numero -eq $paqueteServicio.Numero -and
        (-not $cajaInstalada -or ($ahoraCaja -and $ahoraCaja.Numero -eq $paqueteCaja.Numero))
    if ($yaPuesto) {
        # A12-03: con los programas nuevos ya puestos, se termina con el respaldo de esa vez (si no contesta, regresa con él).
        $nueva = $paqueteServicio.Texto
        Retomar-La-Cortada $nota
        Escribir "La actualizacion de $($script:anterior) a $nueva se habia cortado a la mitad (se fue la luz o se cerro), con los programas nuevos ya puestos: se termina ahora." 'Yellow'
        # Como el paso 3; si se cancela, no se cambia nada y la nota se queda.
        if ($cajaInstalada) { Cerrar-Caja }
        try { Terminar-La-Cortada } finally { Al-Interrumpirse }
    }
    if ($comoAntes) {
        # No se alcanzó a cambiar ningún programa: es como antes de empezar, con el servicio deshabilitado. Vuelve a quedar como estaba y
        # se actualiza como siempre (con un respaldo nuevo, igual al de esa vez).
        Escribir 'Una actualizacion anterior se corto antes de cambiar los programas: el servicio vuelve a quedar como estaba, y se actualiza otra vez.' 'Yellow'
        Set-Service -Name $nombre -StartupType (Modo-De-Arranque $nota['modo'])
        if ((Get-Service -Name $nombre).Status -eq 'Stopped') {
            $fallo = Arrancar-Servicio
            if ($fallo) { Escribir "  Windows no lo pudo arrancar: $fallo" 'Yellow' }
            elseif ($ahoraServicio) { [void](Esperar-Servicio $ahoraServicio.Texto 120) }
        }
    } else {
        # A medias de otra forma (un programa nuevo y otro no, otro paquete, o a media vuelta atrás): primero lo de antes con el respaldo de
        # esa vez, los programas y la base juntos; después, una actualización de siempre (con su respaldo y su registro).
        $nueva = $nota['nueva']
        Retomar-La-Cortada $nota
        Escribir "La actualizacion de $($script:anterior) a $nueva se habia cortado a la mitad (se fue la luz o se cerro): primero se regresa a la $($script:anterior) con su respaldo, los programas y la base, y despues se actualiza otra vez." 'Yellow'
        if ($cajaInstalada) { Cerrar-Caja }
        try { Escribir-Nota 'regresando' } catch { Escribir "  (No se pudo dejar la nota ${notaDeActualizacion}: $(Mensaje $_))" }
        try { Poner-Lo-De-Antes } catch { No-Pudo-Regresar (Mensaje $_) 'se habia cortado a la mitad y no se pudo regresar con su respaldo' }
        Set-Service -Name $nombre -StartupType (Modo-De-Arranque $servicio.Modo)
        Quitar-Nota
        Escribir "Ya esta como antes de esa vez (la $($script:anterior), con su base): se actualiza." 'Yellow'
        $script:bitacora = $null
        $script:respaldo = $null
        $script:arranque = $null
    }
    $servicio = Servicio-Instalado
    Quitar-Nota
}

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
    Escribir 'Ya esta instalada esta version: no hay nada que actualizar (para volver a ponerla: actualizar.ps1 -Forzar).' 'Green'
    if ($servicio -and ($servicio.Estado -ne 'Running' -or $servicio.Modo -eq 'Disabled')) {
        Escribir ('Ojo: el servicio esta {0} ({1}). Para volver a ponerlo y arrancarlo: actualizar.ps1 -Forzar.' -f $servicio.Estado, $servicio.Modo) 'Yellow'
    }
    exit 0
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
    if (-not (Test-Path -LiteralPath $base)) {
        if (-not $Forzar) { Terminar "No esta la base en ${base}: no habria que regresar si algo sale mal. Si el servicio nunca ha arrancado, no hay nada que respaldar: actualizar.ps1 -Forzar. Si usa otra base (ConnectionStrings:Pos), se actualiza a mano." }
        Escribir "No esta la base en ${base}: se sigue sin respaldarla (-Forzar)." 'Yellow'
    }
    if (Test-Path -LiteralPath (Join-Path $datos 'pos.db.danada')) {
        $yaDanada = $true
        if (-not $Forzar) { Terminar 'La base tiene el aviso de danada (pos.db.danada): primero se restaura el respaldo de antes del apagon (lo dice la franja de la caja). Actualizar no lo arregla; con -Forzar se actualiza igual.' }
    }
    if ($servicio.Estado -eq 'Running') {
        $estadoAntes = $null
        for ($intento = 1; $intento -le 8 -and -not $estadoAntes; $intento++) {
            $estadoAntes = Leer-Estado
            if (-not $estadoAntes) { Start-Sleep -Seconds 2 }
        }
        if (-not $estadoAntes) {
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
    foreach ($archivo in $archivosDeLaBase) { $necesario += Tamano (Join-Path $datos $archivo) }
    foreach ($item in (De-La-Migracion $datos)) { $necesario += Tamano $item.FullName }
    $necesario += (Tamano $servicio.Carpeta) + (Tamano (Join-Path $paquete 'servicio'))
}
if ($cajaInstalada) { $necesario += (Tamano $carpetaCaja) + (Tamano (Join-Path $paquete 'caja')) }
$libre = (New-Object System.IO.DriveInfo ([IO.Path]::GetPathRoot($datos))).AvailableFreeSpace
if ($libre -lt $necesario + 500MB) {
    Terminar ('No hay espacio en el disco para el respaldo: hacen falta unos {0:N0} MB y hay {1:N0} MB libres.' -f (($necesario + 500MB) / 1MB), ($libre / 1MB))
}

# ══ 3. La caja ══

if ($cajaInstalada) {
    Cerrar-Caja
    Revisar-Que-Se-Mueve $carpetaCaja
}

# ══ 4. a 8.: del respaldo a revisar que contesta (en una función: si se interrumpe a la mitad, el final del script lo atiende) ══

function Actualizar {
    # ── 4. y 5. Detener el servicio y respaldar ──

    $sello = Get-Date -Format 'yyyy-MM-dd_HH.mm.ss'
    $etiqueta = $script:anterior -replace '[^0-9A-Za-z.\-]', '_'
    $script:respaldo = Join-Path $actualizaciones ('{0}-{1}' -f $sello, $etiqueta)
    for ($n = 2; Test-Path -LiteralPath $script:respaldo; $n++) { $script:respaldo = Join-Path $actualizaciones ('{0}-{1}-{2}' -f $sello, $etiqueta, $n) }
    [IO.Directory]::CreateDirectory($script:respaldo) | Out-Null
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
            Escribir-Nota 'respaldando'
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
    } catch {
        Escribir "No se pudo respaldar: $(Mensaje $_)" 'Red'
        if ($servicio) {
            try { Set-Service -Name $nombre -StartupType (Modo-De-Arranque $servicio.Modo); [void](Arrancar-Servicio); Quitar-Nota } catch { }
        }
        Escribir 'No se cambio nada: el servicio sigue con la version de antes.' 'Red'
        Salir 1
    }

    # ── 6., 7. y 8. Cambiar, arrancar y revisar ──

    $script:inicioDelCambio = Get-Date
    $script:arranque = $null
    # Lo que ya se cambió: es lo único que regresa la vuelta atrás.
    $script:cambiado = @{ Servicio = $false; Ruta = $false; Caja = $false }
    # El respaldo ya está completo: desde aquí, un corte se termina o se regresa con él.
    if ($servicio) {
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
            Poner-Configuracion
            # Para la que ya estaba instalada: la base, los respaldos y el pedido de restaurar, solo para el sistema y los administradores
            # (como instalar-servicio.ps1). Caja se queda con su permiso propio. Si no se pudo, se dice y se sigue: no impide actualizar.
            icacls $datos /inheritance:r /grant:r '*S-1-5-18:(OI)(CI)F' '*S-1-5-32-544:(OI)(CI)F' '*S-1-5-32-545:(RX)' | Out-Null
            if ($LASTEXITCODE -ne 0) { Escribir "  No se pudieron cerrar los permisos de $datos (icacls: $LASTEXITCODE)." }
        }
        if ($cajaInstalada) {
            Escribir 'Poniendo la caja nueva...'
            Reemplazar-Carpeta $carpetaCaja (Join-Path $paquete 'caja') 'Caja'
        }
    } catch {
        Regresar "no se pudieron poner los programas nuevos ($(Mensaje $_))"
    }

    if ($servicio) { Arrancar-Y-Revisar }

    Escribir ''
    Escribir "Actualizado de $($script:anterior) a $nueva." 'Green'
    if ($script:cambiado.Ruta) { Escribir "El servicio estaba en $($servicio.Carpeta): ahora va en $carpetaServicio. La carpeta de antes ya no se usa (se puede borrar)." }
    Escribir "El respaldo de antes (la base, el servicio y la caja) quedo en $($script:respaldo)."
    if ($cajaInstalada) { Escribir 'Ya se puede abrir la caja.' }
    Quitar-Nota
    Limpiar-Actualizaciones
    Salir 0
}

try {
    Actualizar
} finally {
    Al-Interrumpirse
}
