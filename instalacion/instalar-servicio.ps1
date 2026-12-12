#Requires -RunAsAdministrator
<#
    Instala el servicio de Papeleria POS en la caja principal (y, durante el piloto, en la caja 2). Se corre como administrador
    desde la carpeta servicio\ del paquete (donde esta PapeleriaPos.Servicio.exe; instalacion/armar-paquete.ps1):

        powershell -ExecutionPolicy Bypass -File .\instalar-servicio.ps1
        powershell -ExecutionPolicy Bypass -File .\instalar-servicio.ps1 -SinBuscarEnLaRed
        powershell -ExecutionPolicy Bypass -File .\instalar-servicio.ps1 -Quitar

    - Copia el servicio a C:\Program Files\PapeleriaPos\Servicio y lo registra desde ahí, como la caja: ahí las cuentas comunes de
      Windows no pueden cambiar el programa, que corre como sistema.
    - El servicio arranca con Windows, aunque nadie inicie sesion, y se reinicia solo si falla.
    - La base queda en C:\ProgramData\PapeleriaPos\pos.db y los respaldos en C:\ProgramData\PapeleriaPos\respaldos, en el mismo disco.
      Para una copia fuera de ese disco (una carpeta que suba Google Drive, una USB que se queda conectada, otra PC),
      Respaldos:SegundaCarpeta en servicio.json (una carpeta que ya exista: el servicio nunca la crea): le copia cada respaldo en cuanto
      sale, y la franja de las cajas avisa si no pudo. El ejemplo está en la plantilla (plantilla-servicio.json).
    - La configuración de esta PC va en C:\ProgramData\PapeleriaPos\servicio.json: si no hay, se pone la plantilla (sin ajustes);
      nunca encima de una que ya esté. Actualizar no la toca (docs/pruebas-en-tienda.md, «Actualizar la caja 2 del piloto»).
    - Deja C:\ProgramData\PapeleriaPos solo para el sistema y los administradores, y C:\ProgramData\PapeleriaPos\Caja con escritura para los usuarios: la caja de esta PC se usa desde un usuario
      común (docs/plan.md, instalación y usuarios de Windows). Para las demás cajas, instalar-caja.ps1.
    - Abre el firewall solo para la red local: el puerto 5080 (las cajas), el 5082 (las cajas, cifrado) y el 5081 (buscar el
      servicio en la red). Con -SinBuscarEnLaRed, solo el 5080 y el 5082: «La única caja» (docs/instalacion.md), donde los
      celulares se conectan pero otra caja no.
      Lo usa el instalador (instalar-pc.ps1); a mano sirve igual.
    - Si ya está instalado, no hace nada: una versión nueva se pone con actualizar.ps1 del paquete, que respalda la base y
      regresa sola si algo sale mal.
    - Con -Quitar: detiene y quita el servicio, sus reglas del firewall y C:\Program Files\PapeleriaPos\Servicio. La base, los
      respaldos y servicio.json se quedan en C:\ProgramData\PapeleriaPos.
#>
param([switch]$Quitar, [switch]$SinBuscarEnLaRed)

$ErrorActionPreference = 'Stop'
$nombre = 'PapeleriaPos'
$reglaCajas = 'Papeleria POS - cajas'
$reglaBuscar = 'Papeleria POS - buscar en la red'
$reglaCifrado = 'Papeleria POS - cajas cifrado'
$destino = Join-Path $env:ProgramFiles 'PapeleriaPos\Servicio'
$datos = Join-Path $env:ProgramData 'PapeleriaPos'
$configuracion = Join-Path $datos 'servicio.json'

# Si esta la regla del firewall con ese nombre.
function Regla-Esta([string]$cual) {
    netsh advfirewall firewall show rule name="$cual" | Out-Null
    $esta = $LASTEXITCODE -eq 0
    $global:LASTEXITCODE = 0
    $esta
}

# El 5082 (TLS) para la red local, si falta: la misma regla que actualizar.ps1 e instalar-pc.ps1. Si no se puede, lo dice con que hacer y
# sigue (auditoria 2, 2G): el servicio queda instalado y las cajas siguen por el 5080 hasta abrirlo.
function Abrir-El-Cifrado {
    $antes = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    $dijo = ''
    try {
        if (Regla-Esta $reglaCifrado) { return }
        $dijo = @(netsh advfirewall firewall add rule name="$reglaCifrado" dir=in action=allow protocol=TCP localport=5082 remoteip=localsubnet profile=any 2>&1 |
            ForEach-Object { "$_".Trim() } | Where-Object { $_ }) -join ' '
        if (Regla-Esta $reglaCifrado) { return }
    } catch {
        $dijo = "$dijo $($_.Exception.Message)".Trim()
    } finally {
        $ErrorActionPreference = $antes
        $global:LASTEXITCODE = 0
    }
    Write-Host 'AVISO: no se pudo abrir en el firewall el puerto cifrado (5082). El servicio quedo instalado, pero las otras cajas y los celulares no entran por la red cifrada hasta abrirlo.' -ForegroundColor Yellow
    if ($dijo) { Write-Host "  Lo que dijo netsh: $dijo" -ForegroundColor Yellow }
    Write-Host '  Para abrirlo, en PowerShell como administrador:' -ForegroundColor Yellow
    Write-Host "  netsh advfirewall firewall add rule name=`"$reglaCifrado`" dir=in action=allow protocol=TCP localport=5082 remoteip=localsubnet profile=any" -ForegroundColor Yellow
}

if ([Environment]::Is64BitOperatingSystem -and -not [Environment]::Is64BitProcess) {
    throw 'Esta es la ventana de PowerShell de 32 bits (x86): abre Windows PowerShell (sin x86) como administrador.'
}

if ($Quitar) {
    if (Get-Service $nombre -ErrorAction SilentlyContinue) {
        Stop-Service $nombre -ErrorAction SilentlyContinue
        sc.exe delete $nombre | Out-Null
    }
    netsh advfirewall firewall delete rule name="$reglaCajas" | Out-Null
    netsh advfirewall firewall delete rule name="$reglaBuscar" | Out-Null
    netsh advfirewall firewall delete rule name="$reglaCifrado" | Out-Null
    # Que esta ventana no tenga abierta la carpeta que se borra (si se corrio desde ahi).
    Set-Location -LiteralPath $env:SystemRoot
    [IO.Directory]::SetCurrentDirectory($env:SystemRoot)
    if (Test-Path -LiteralPath $destino) {
        # El proceso del servicio termina un poco despues de que Windows lo da por detenido.
        for ($intento = 1; ; $intento++) {
            try { Remove-Item -LiteralPath $destino -Recurse -Force; break }
            catch { if ($intento -ge 10) { throw }; Start-Sleep -Seconds 1 }
        }
    }
    Write-Host 'Servicio quitado. La base, los respaldos y servicio.json se quedan en C:\ProgramData\PapeleriaPos.'
    # Bien, aunque netsh no haya encontrado alguna regla que quitar.
    exit 0
}

$origen = $PSScriptRoot
if (-not (Test-Path -LiteralPath (Join-Path $origen 'PapeleriaPos.Servicio.exe'))) {
    throw "No se encontro PapeleriaPos.Servicio.exe en $origen. Corre este script desde la carpeta servicio del paquete."
}
if (Get-Service $nombre -ErrorAction SilentlyContinue) {
    throw "El servicio $nombre ya esta instalado. Para ponerle una version nueva, corre actualizar.ps1 del paquete (respalda la base y regresa sola si algo sale mal). Para reinstalarlo, primero corre este script con -Quitar."
}

# El programa, en Archivos de programa (salvo que ya se este corriendo desde ahi).
if ([IO.Path]::GetFullPath($origen).TrimEnd('\') -ne $destino) {
    if (Test-Path -LiteralPath $destino) { Remove-Item -LiteralPath $destino -Recurse -Force }
    [IO.Directory]::CreateDirectory($destino) | Out-Null
    Get-ChildItem -LiteralPath $origen -Force | Copy-Item -Destination $destino -Recurse -Force
}
# Sin la marca de «descargado de internet».
Get-ChildItem -LiteralPath $destino -Recurse -File -Force | Unblock-File -ErrorAction SilentlyContinue
$exe = Join-Path $destino 'PapeleriaPos.Servicio.exe'

# La configuración de esta PC: la plantilla, si no hay una (nunca encima).
[IO.Directory]::CreateDirectory($datos) | Out-Null
# La base, los respaldos, el gbak y el pedido de restaurar: solo el sistema (el servicio) y los administradores. Los usuarios comunes
# solo ven qué hay en esta carpeta (la caja revisa si existe servicio.json); su carpeta, Caja, tiene su propio permiso, abajo.
# S-1-5-18 es el sistema; S-1-5-32-544, Administradores; S-1-5-32-545, Usuarios (se llaman distinto según el idioma de Windows).
icacls $datos /inheritance:r /grant:r '*S-1-5-18:(OI)(CI)F' '*S-1-5-32-544:(OI)(CI)F' '*S-1-5-32-545:(RX)' | Out-Null
$plantilla = Join-Path $destino 'plantilla-servicio.json'
if (Test-Path -LiteralPath $configuracion) {
    Write-Host "Configuracion de esta PC: se queda la que ya estaba ($configuracion)."
} elseif (Test-Path -LiteralPath $plantilla) {
    Copy-Item -LiteralPath $plantilla -Destination $configuracion
    Write-Host "Configuracion de esta PC: $configuracion (sin ajustes; ahi va, por ejemplo, el puente con eleventa)."
}

New-Service -Name $nombre -BinaryPathName "`"$exe`"" -DisplayName 'Papeleria POS' -StartupType Automatic `
    -Description 'Servicio de la sucursal: base de datos y API para las cajas.' | Out-Null
# Si se cae: reinicia a los 5 s, otra vez a los 5 s y luego al minuto; el contador vuelve a cero cada dia. Restaurar un
# respaldo desde la caja también las usa: el servicio se detiene y sale con 1, y Windows lo vuelve a arrancar ya con el respaldo.
sc.exe failure $nombre reset= 86400 actions= restart/5000/restart/5000/restart/60000 | Out-Null
# Y también cuando se detiene con un error (auditoría 2, A3-03): si un trabajo de fondo truena, el servicio se detiene con el código 1, y
# sin esto Windows solo lo reiniciaría si el proceso se cae (la casilla «Habilitar acciones para las detenciones con errores»).
sc.exe failureflag $nombre 1 | Out-Null

netsh advfirewall firewall add rule name="$reglaCajas" dir=in action=allow protocol=TCP localport=5080 remoteip=localsubnet profile=any | Out-Null
# La red de la tienda cifrada (TLS con el certificado propio del servicio; docs/propuestas/sesion-y-tls.md), solo la red local, como el 5080.
Abrir-El-Cifrado
if ($SinBuscarEnLaRed) {
    # «La única caja»: nadie la busca en la red (la de una instalación de antes, si quedó, se quita).
    netsh advfirewall firewall delete rule name="$reglaBuscar" | Out-Null
} else {
    netsh advfirewall firewall add rule name="$reglaBuscar" dir=in action=allow protocol=UDP localport=5081 remoteip=localsubnet profile=any | Out-Null
}

# La carpeta de la caja: los usuarios comunes escriben su configuración y su copia para trabajar sin conexión.
# S-1-5-32-545 es el grupo Usuarios (se llama distinto según el idioma de Windows).
$carpetaCaja = Join-Path $env:ProgramData 'PapeleriaPos\Caja'
New-Item -ItemType Directory -Force -Path $carpetaCaja | Out-Null
icacls $carpetaCaja /grant '*S-1-5-32-545:(OI)(CI)M' | Out-Null

# Reinstalar con la base de antes (se desinstalo sin borrar los datos): el servicio la migra al arrancar, y actualizar.ps1 no pasa por aqui.
# Una copia, como la de actualizar, en la misma carpeta (su limpieza la borra con el tiempo). Si no se puede, se dice y se sigue.
if (Test-Path -LiteralPath (Join-Path $datos 'pos.db')) {
    $copia = Join-Path $datos ('actualizaciones\{0}-antes-de-instalar\base' -f (Get-Date -Format 'yyyy-MM-dd_HH.mm.ss'))
    try {
        [IO.Directory]::CreateDirectory($copia) | Out-Null
        foreach ($archivo in @('pos.db', 'pos.db-wal', 'pos.db-shm')) {
            $origenBase = Join-Path $datos $archivo
            if (Test-Path -LiteralPath $origenBase) { Copy-Item -LiteralPath $origenBase -Destination $copia -Force -ErrorAction Stop }
        }
        Write-Host "La base que ya estaba: copia en $copia, antes de arrancar con esta version."
    } catch {
        Write-Host "No se pudo copiar la base antes de arrancar: $($_.Exception.Message)"
    }
}

Start-Service $nombre
Write-Host "Servicio instalado en $destino y en marcha. Las cajas lo encuentran en http://$(hostname):5080 o con 'Buscar en la red'."
exit 0
