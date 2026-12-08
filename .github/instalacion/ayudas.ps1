<#
    Lo que comparten los pasos de .github/workflows/instalacion.yml (la prueba de los scripts de instalacion/ en Windows): correr
    los scripts como en la tienda y revisar lo que dejan. Cada paso la carga al empezar:

        . .github\instalacion\ayudas.ps1
#>
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

$Ayudas = $PSScriptRoot
$Paquetes = Join-Path $env:GITHUB_WORKSPACE 'paquetes'
$ProgramaQueTermina = Join-Path $Paquetes 'programa-que-termina.exe'
$Datos = Join-Path $env:ProgramData 'PapeleriaPos'
$Base = Join-Path $Datos 'pos.db'
$ServicioJson = Join-Path $Datos 'servicio.json'
$Actualizaciones = Join-Path $Datos 'actualizaciones'
# La deja actualizar.ps1 mientras cambia el programa: si se queda, esa vez se cortó.
$NotaDeActualizacion = Join-Path $Datos 'actualizando.txt'
$Programa = Join-Path $env:ProgramFiles 'PapeleriaPos'
$ExeServicio = Join-Path $Programa 'Servicio\PapeleriaPos.Servicio.exe'
$ExeCaja = Join-Path $Programa 'Caja\PapeleriaPos.Caja.exe'
$EstadoUrl = 'http://localhost:5080/api/estado'
# Entre pasos (cada uno es otra ventana de PowerShell): la huella de servicio.json y el primer respaldo.
$HuellaServicioJson = Join-Path $env:RUNNER_TEMP 'servicio-json.sha256'
$PrimerRespaldo = Join-Path $env:RUNNER_TEMP 'primer-respaldo.txt'
# Y cuándo empezó el trabajo, antes de instalar nada (lo anota el paso que arma los paquetes): para leer todo lo que escribió el servicio.
$InicioDelTrabajo = Join-Path $env:RUNNER_TEMP 'inicio-del-trabajo.txt'

# Un script como en la tienda: otra ventana de Windows PowerShell con -ExecutionPolicy Bypass. Enseña todo lo que escribió y
# devuelve su código de salida y su texto.
function Correr([string]$script, [string[]]$argumentos = @()) {
    Write-Host ">>> $script $($argumentos -join ' ')" -ForegroundColor Cyan
    $antes = $ErrorActionPreference
    # Lo que escribe en la salida de errores no detiene este paso: se revisa el código.
    $ErrorActionPreference = 'Continue'
    try {
        $salida = @(& powershell.exe -NoProfile -ExecutionPolicy Bypass -File $script @argumentos 2>&1 | ForEach-Object { "$_" })
        $codigo = $LASTEXITCODE
    } finally {
        $ErrorActionPreference = $antes
    }
    foreach ($linea in $salida) { Write-Host "    $linea" }
    Write-Host "<<< salio con el codigo $codigo" -ForegroundColor Cyan
    # GitHub termina cada paso con el último código de salida: uno que se esperaba distinto de 0 no tumba el paso.
    $global:LASTEXITCODE = 0
    [pscustomobject]@{ Codigo = $codigo; Texto = ($salida -join "`n") }
}

# Como Correr, pero leyendo lo que escribe mientras corre: en cuanto dice $Cuando, corre $Accion (una vez). Para ocupar o soltar una carpeta
# justo en ese momento de actualizar.ps1.
function Correr-Y-Al-Ver([string]$script, [string[]]$argumentos, [string]$Cuando, [scriptblock]$Accion) {
    $salida = Join-Path $env:RUNNER_TEMP ('salida-{0}.txt' -f [guid]::NewGuid())
    $errores = "$salida.err"
    Write-Host ">>> $script $($argumentos -join ' ') (al ver «$Cuando», lo de este paso)" -ForegroundColor Cyan
    $proceso = Start-Process -FilePath powershell.exe -ArgumentList (@('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "`"$script`"") + $argumentos) `
        -RedirectStandardOutput $salida -RedirectStandardError $errores -NoNewWindow -PassThru
    # En Windows PowerShell, sin pedir antes su Handle, ExitCode sale vacío al terminar.
    $null = $proceso.Handle
    $vio = $false
    while (-not $proceso.HasExited) {
        if (-not $vio -and ((Get-Content -LiteralPath $salida -Raw -ErrorAction SilentlyContinue) -match [regex]::Escape($Cuando))) {
            & $Accion
            $vio = $true
        }
        Start-Sleep -Milliseconds 300
    }
    $proceso.WaitForExit()
    $lineas = @(Get-Content -LiteralPath $salida -ErrorAction SilentlyContinue) + @(Get-Content -LiteralPath $errores -ErrorAction SilentlyContinue)
    foreach ($linea in $lineas) { Write-Host "    $linea" }
    Write-Host "<<< salio con el codigo $($proceso.ExitCode) (vio «$Cuando»: $vio)" -ForegroundColor Cyan
    [pscustomobject]@{ Codigo = $proceso.ExitCode; Texto = ($lineas -join "`n"); Vio = $vio }
}

# Como Correr-Y-Al-Ver, pero en cuanto dice $Cuando lo corta como un apagón: su proceso termina ahí, sin hacer nada más (ni su finally).
# Antes, en cuanto dice $AlVer, corre $Accion (una vez): para ocupar una carpeta en ese momento y que espere ahí. Lo que un apagón le haría
# al servicio (detenerlo) lo hace quien llama.
function Cortar-Al-Ver([string]$script, [string[]]$argumentos, [string]$Cuando, [string]$AlVer = '', [scriptblock]$Accion = $null) {
    $salida = Join-Path $env:RUNNER_TEMP ('salida-{0}.txt' -f [guid]::NewGuid())
    $errores = "$salida.err"
    Write-Host ">>> $script $($argumentos -join ' ') (se corta al ver «$Cuando»)" -ForegroundColor Cyan
    $proceso = Start-Process -FilePath powershell.exe -ArgumentList (@('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "`"$script`"") + $argumentos) `
        -RedirectStandardOutput $salida -RedirectStandardError $errores -NoNewWindow -PassThru
    $null = $proceso.Handle
    $hizo = -not $AlVer
    $vio = $false
    while (-not $proceso.HasExited) {
        $texto = Get-Content -LiteralPath $salida -Raw -ErrorAction SilentlyContinue
        if (-not $hizo -and $texto -match [regex]::Escape($AlVer)) {
            & $Accion
            $hizo = $true
        }
        if ($texto -match [regex]::Escape($Cuando)) {
            Stop-Process -Id $proceso.Id -Force
            $vio = $true
            break
        }
        Start-Sleep -Milliseconds 100
    }
    $proceso.WaitForExit()
    $lineas = @(Get-Content -LiteralPath $salida -ErrorAction SilentlyContinue) + @(Get-Content -LiteralPath $errores -ErrorAction SilentlyContinue)
    foreach ($linea in $lineas) { Write-Host "    $linea" }
    Write-Host "<<< se corto: $vio" -ForegroundColor Cyan
    [pscustomobject]@{ Texto = ($lineas -join "`n"); Vio = $vio }
}

# Lo que el instalador enseña de lo que dijo actualizar.ps1: sus últimos 3 renglones con algo (instalar-pc.ps1, Lo-Que-Dijo).
function Lo-Que-Ensena-El-Instalador($corrida) {
    $lineas = @(($corrida.Texto -split "`r?`n") | Where-Object { $_ -and $_.Trim() -and $_ -notmatch '^\s*(Esperando|Reiniciando)' } | ForEach-Object { $_.Trim() })
    ($lineas | Select-Object -Last 3) -join ' '
}

# Un programa que se queda con esa carpeta como su carpeta actual (como el instalador abierto desde una caja de antes), hasta cerrarlo.
function Ocupar-Carpeta([string]$carpeta, [string]$exe = $ProgramaQueTermina) {
    $proceso = Start-Process -FilePath $exe -ArgumentList '600' -WorkingDirectory $carpeta -PassThru -WindowStyle Hidden
    $null = $proceso.Handle
    $proceso
}

function Que([bool]$condicion, [string]$que) {
    if ($condicion) {
        Write-Host "  bien: $que" -ForegroundColor Green
        return
    }
    Write-Host "::error::No se cumple: $que"
    throw "No se cumple: $que"
}

function Estado {
    try { Invoke-RestMethod -Uri $EstadoUrl -UseBasicParsing -TimeoutSec 10 } catch { $null }
}

# Hasta que api/estado conteste con esa versión; nada si no contesta a tiempo.
function Esperar-Version([string]$version, [int]$segundos = 120) {
    $limite = (Get-Date).AddSeconds($segundos)
    do {
        $estado = Estado
        if ($estado -and [string]$estado.version -eq $version) { return $estado }
        Start-Sleep -Seconds 2
    } while ((Get-Date) -lt $limite)
    Write-Host "api/estado no contesto con la $version en $segundos s (lo ultimo: $(if ($estado) { $estado | ConvertTo-Json -Compress } else { 'no contesto' }))."
    $null
}

# Como la lee actualizar.ps1: la del .exe y, si no trae, la de su .dll.
function Version-De([string]$exe) {
    $dice = [string](Get-Item -LiteralPath $exe).VersionInfo.ProductVersion
    $dll = [IO.Path]::ChangeExtension($exe, '.dll')
    if (-not $dice -and (Test-Path -LiteralPath $dll)) { $dice = [string](Get-Item -LiteralPath $dll).VersionInfo.ProductVersion }
    ($dice -split '\+')[0]
}

# Lo que escribió el servicio en su registro desde $desde: todos sus archivos (servicio-AAAA-MM-DD.log, uno por día, con la fecha de
# Windows; en el runner, UTC), en orden, no solo el de hoy. Un trabajo que cruza la medianoche deja lo de antes en el del día anterior
# (pasó en el #346: empezó a las 23:40 y este paso corrió a las 00:00). Con Get-Content: el servicio lo tiene abierto mientras escribe.
# Con -Nombre 'red-servicio', su bitácora de red (red-servicio-AAAA-MM-DD.log), igual.
function Registro-Del-Servicio([string]$carpeta, [datetime]$desde, [string]$Nombre = 'servicio') {
    $archivos = @(Get-ChildItem -LiteralPath $carpeta -File -Filter "$Nombre-*.log" -ErrorAction SilentlyContinue |
            Where-Object { $_.LastWriteTime -ge $desde } | Sort-Object Name)
    $texto = @(foreach ($archivo in $archivos) { Get-Content -LiteralPath $archivo.FullName -Raw -Encoding UTF8 }) -join "`n"
    [pscustomobject]@{ Archivos = $archivos; Texto = $texto }
}

# Cuándo empezó el trabajo ($InicioDelTrabajo), para Registro-Del-Servicio.
function Inicio-Del-Trabajo {
    [datetime]::Parse((Get-Content -LiteralPath $InicioDelTrabajo -Raw).Trim(), [Globalization.CultureInfo]::InvariantCulture, [Globalization.DateTimeStyles]::RoundtripKind)
}

function Ruta-Del-Servicio { [string](Get-CimInstance -ClassName Win32_Service -Filter "Name='PapeleriaPos'").PathName }

function Respaldos { @(Get-ChildItem -LiteralPath $Actualizaciones -Directory -ErrorAction SilentlyContinue | Sort-Object Name) }

# Los respaldos que hay ahora y no estaban antes ($antes: sus nombres). Que se borre uno viejo no cuenta: al terminar bien, actualizar.ps1
# poda los que pasan de los que se guardan, así que contarlos no dice si hizo uno nuevo.
function Respaldos-Nuevos([string[]]$antes) { @(Respaldos | Where-Object { $antes -notcontains $_.Name }) }

# La nota tras un corte, como la lee actualizar.ps1 (Leer-Nota): actualizando.txt o, si el corte la dejó a medio cambiar, la nueva
# entera (actualizando.txt.nueva, con «completa=si» al final). Su texto, o $null.
function Nota-Tras-El-Corte {
    if (Test-Path -LiteralPath $NotaDeActualizacion) { return [IO.File]::ReadAllText($NotaDeActualizacion) }
    $nueva = "$NotaDeActualizacion.nueva"
    if (Test-Path -LiteralPath $nueva) {
        $texto = [IO.File]::ReadAllText($nueva)
        if ($texto -match '(?:^|\n)completa=si\s*$') { Write-Host '    (el corte dejo la nota a medio cambiar: se lee la nueva)'; return $texto }
    }
    $null
}

# La marca en la base (marca.py): «poner» o «revisar», con su texto (sin él, la de siempre). Verdadero si salió bien.
function Marca([string]$que, [string]$texto) { Marca-En-Esa-Base $Base $que $texto }

# Lo mismo en otra base: una que se apartó, o un respaldo. (No se llama Marca-En: mudanza.ps1 ya tiene una con otros parámetros.)
function Marca-En-Esa-Base([string]$base, [string]$que, [string]$texto) {
    $argumentos = @((Join-Path $Ayudas 'marca.py'), $que, $base)
    if ($texto) { $argumentos += $texto }
    # Lo que escribe marca.py va a la pantalla, no a lo que devuelve la función (si no, devolvería ese texto y el booleano).
    & python @argumentos | ForEach-Object { Write-Host "    $_" }
    $bien = $LASTEXITCODE -eq 0
    $global:LASTEXITCODE = 0
    $bien
}

# Una llamada a la API del servicio, en JSON. Sin llave desde esta PC solo pasa lo de los scripts (SeguridadCajas.SinLlaveDesdeEstaPc);
# para lo demás, la llave de una caja dada de alta (Api 'alta?tipo=caja'). Lo que se hace a nombre de alguien (un usuarioId) lleva su
# sesión (auditoría 2, 2G): la de Entrar, con la misma llave con que se entró.
function Api([string]$ruta, $cuerpo = $null, [string]$llave = '', [string]$sesion = '') {
    $parametros = @{ Uri = "http://localhost:5080/api/$ruta"; UseBasicParsing = $true; TimeoutSec = 30; Headers = @{} }
    if ($llave) { $parametros.Headers['X-Caja-Llave'] = $llave }
    if ($sesion) { $parametros.Headers['X-Sesion'] = $sesion }
    if ($null -ne $cuerpo) {
        $parametros.Method = 'Post'
        $parametros.ContentType = 'application/json; charset=utf-8'
        $parametros.Body = [Text.Encoding]::UTF8.GetBytes(($cuerpo | ConvertTo-Json -Compress))
    }
    Invoke-RestMethod @parametros
}

# Entrar con el usuario y el PIN desde esta PC (con la llave de una caja, si se da): lo que contesta el servicio (usuarioId…) y su sesión,
# que el servicio manda en la cabecera X-Sesion (auditoría 2, 2G). Quien administra entra con su PIN de 6 cifras.
function Entrar([string]$usuario, [string]$pin, [string]$llave = '') {
    $parametros = @{ Uri = 'http://localhost:5080/api/sesion'; UseBasicParsing = $true; TimeoutSec = 30; Method = 'Post'; Headers = @{}
        ContentType = 'application/json; charset=utf-8'; Body = [Text.Encoding]::UTF8.GetBytes((@{ usuario = $usuario; pin = $pin } | ConvertTo-Json -Compress)) }
    if ($llave) { $parametros.Headers['X-Caja-Llave'] = $llave }
    $respuesta = Invoke-WebRequest @parametros
    $quien = $respuesta.Content | ConvertFrom-Json
    $quien | Add-Member -NotePropertyName xSesion -NotePropertyValue ([string](@($respuesta.Headers['X-Sesion'])[0])) -Force
    $quien
}

function Proceso-Del-Servicio { [int](Get-CimInstance -ClassName Win32_Service -Filter "Name='PapeleriaPos'").ProcessId }

# Lo que un apagón le hace al servicio a media actualización: deshabilitado y sin correr. Primero se deshabilita, y su proceso termina de
# golpe, como en el apagón, aunque todavía esté arrancando (un servicio que arranca no se deja detener). Dice si quedó así antes de un minuto.
# Mientras termina su proceso, el servicio no tiene acciones de recuperación. Con las del instalador, Windows deja pendiente volver a
# arrancarlo (a los 5 s, a los 5 s o al minuto), y deshabilitarlo no lo quita: si la prueba lo habilita antes, Windows lo arranca a media
# prueba. Se espera a que Windows anote qué hizo con esa caída, y al final, aunque algo falle, se le ponen otra vez las del instalador.
function Como-Tras-Un-Apagon {
    Set-Service -Name PapeleriaPos -StartupType Disabled
    $codigoDeAntes = $global:LASTEXITCODE
    $recuperacion = $null
    $quedo = $false
    $regresada = $true
    try {
        $mato = $null
        $detenido = $false
        $sinQuitar = $false
        $limite = (Get-Date).AddSeconds(60)
        do {
            $proceso = Proceso-Del-Servicio
            if ($proceso -gt 0) {
                if ($null -eq $recuperacion) {
                    $recuperacion = Recuperacion-De-Windows
                    # Sin acciones: actions= "" tal cual (--%), porque Windows PowerShell 5.1 no le pasa a un programa un argumento vacío.
                    sc.exe --% failure PapeleriaPos reset= 86400 actions= "" | Out-Null
                    if ((Recuperacion-De-Windows) -match 'RESTART') { $sinQuitar = $true; break }
                }
                $desde = Get-Date
                try {
                    Stop-Process -Id $proceso -Force -ErrorAction Stop
                    if (-not $mato) { $mato = $desde }
                } catch { }
                Wait-Process -Id $proceso -Timeout 15 -ErrorAction SilentlyContinue
            }
            if ((Get-Service -Name PapeleriaPos).Status -eq 'Stopped' -and (Proceso-Del-Servicio) -eq 0) { $detenido = $true; break }
            Start-Sleep -Seconds 1
        } while ((Get-Date) -lt $limite)
        if ($sinQuitar) {
            Write-Host "No se le pudieron quitar las acciones de recuperacion al servicio:`n$(Recuperacion-De-Windows)"
        } elseif (-not $detenido) {
            Write-Host "El servicio no quedo detenido: $((Get-Service -Name PapeleriaPos).Status), proceso $(Proceso-Del-Servicio)."
        } else {
            $quedo = (-not $mato) -or (Caida-Sin-Arranque-Pendiente $mato)
        }
    } finally {
        if ($null -ne $recuperacion) { $regresada = Recuperacion-Del-Instalador $recuperacion }
        $global:LASTEXITCODE = $codigoDeAntes
    }
    $quedo -and $regresada
}

# Las acciones de recuperación del servicio como las dice Windows (sc.exe qfailure), para comparar.
function Recuperacion-De-Windows { (@(& sc.exe qfailure PapeleriaPos) | Where-Object { "$_".Trim() }) -join "`n" }

# Le pone al servicio las acciones de recuperación de instalar-servicio.ps1 (las que se prueban), tomadas de ahí mismo, y dice si quedaron
# como estaban antes de quitarlas.
function Recuperacion-Del-Instalador([string]$antes) {
    $instalador = Get-Content -LiteralPath (Join-Path $env:GITHUB_WORKSPACE 'instalacion\instalar-servicio.ps1') -Raw -Encoding UTF8
    if (-not ($instalador -match 'sc\.exe failure \$nombre reset= (\d+) actions= (\S+)')) {
        Write-Host 'No se encontraron las acciones de recuperacion en instalar-servicio.ps1.'
        return $false
    }
    $reinicio = $Matches[1]
    $acciones = $Matches[2]
    & sc.exe failure PapeleriaPos reset= $reinicio actions= $acciones | Out-Null
    $despues = Recuperacion-De-Windows
    if ($despues -ne $antes) {
        Write-Host "Las acciones de recuperacion del servicio no quedaron como estaban. Antes:`n$antes`nDespues:`n$despues"
        return $false
    }
    $true
}

# Lo que Windows anotó (Visor de eventos, Sistema) del servicio desde que se terminó su proceso: 7034, se cayó y no se hace nada; 7000, no
# llegó a arrancar; 7031, se cayó y queda pendiente volver a arrancarlo. Lo anota al ver que el proceso terminó, con las acciones que tiene
# en ese momento: se espera a que lo anote antes de regresarle las del instalador. Si en 30 s no anota nada, no contó una caída y no queda
# nada pendiente. Dice si no quedó nada pendiente.
function Caida-Sin-Arranque-Pendiente([datetime]$desde) {
    $nombres = @('PapeleriaPos', (Get-Service -Name PapeleriaPos).DisplayName)
    $limite = (Get-Date).AddSeconds(30)
    do {
        $avisos = @(Get-WinEvent -FilterHashtable @{ LogName = 'System'; ProviderName = 'Service Control Manager'; Id = 7000, 7031, 7034; StartTime = $desde } -ErrorAction SilentlyContinue |
            Where-Object { $nombres -contains [string]$_.Properties[0].Value })
        $pendiente = @($avisos | Where-Object { $_.Id -eq 7031 })
        if ($pendiente.Count -gt 0) {
            Write-Host "Windows quedo de volver a arrancar el servicio: $($pendiente[0].Message)"
            return $false
        }
        if ($avisos.Count -gt 0) {
            Write-Host "    Windows anoto la caida del servicio sin volver a arrancarlo ($((@($avisos | ForEach-Object { $_.Id }) | Sort-Object -Unique) -join ', '))."
            return $true
        }
        Start-Sleep -Milliseconds 250
    } while ((Get-Date) -lt $limite)
    $otros = @(Get-WinEvent -FilterHashtable @{ LogName = 'System'; ProviderName = 'Service Control Manager'; StartTime = $desde } -ErrorAction SilentlyContinue |
        Where-Object { $_.Message -match [regex]::Escape($nombres[1]) } | ForEach-Object { $_.Id })
    Write-Host "    Windows no anoto una caida del servicio en 30 s (ni 7000, ni 7031, ni 7034): no queda nada pendiente. Lo que anoto: $(if ($otros.Count) { $otros -join ', ' } else { 'nada' })."
    $true
}

function Carpetas-De-Antes { @(Get-ChildItem -LiteralPath $Datos -Directory -Filter 'antes-de-restaurar-*' -ErrorAction SilentlyContinue) }

function Huella-De-ServicioJson { (Get-FileHash -LiteralPath $ServicioJson -Algorithm SHA256).Hash }

# Una caja abierta de mentiras: un proceso que se llama como la caja y corre desde su carpeta de Archivos de programa (la tiene
# abierta, como la de verdad). Termina sola a los $segundos.
function Abrir-Caja-De-Mentiras([int]$segundos) {
    $carpeta = Join-Path $Programa 'Caja\de-mentiras'
    New-Item -ItemType Directory -Force -Path $carpeta | Out-Null
    $exe = Join-Path $carpeta 'PapeleriaPos.Caja.exe'
    Copy-Item -LiteralPath $ProgramaQueTermina -Destination $exe -Force
    $proceso = Start-Process -FilePath $exe -ArgumentList "$segundos" -PassThru -WindowStyle Hidden
    # En Windows PowerShell, sin pedir antes su Handle, ExitCode sale vacío al terminar.
    $null = $proceso.Handle
    $proceso
}

# Si está la regla del firewall de las cajas que pone instalar-servicio.ps1.
function Regla-Del-Firewall {
    netsh advfirewall firewall show rule name='Papeleria POS - cajas' | Out-Null
    $esta = $LASTEXITCODE -eq 0
    $global:LASTEXITCODE = 0
    $esta
}

# La del puerto cifrado (5082, TLS; docs/propuestas/sesion-y-tls.md): va y se quita junto con la del 5080.
function Regla-Cifrada {
    netsh advfirewall firewall show rule name='Papeleria POS - cajas cifrado' | Out-Null
    $esta = $LASTEXITCODE -eq 0
    $global:LASTEXITCODE = 0
    $esta
}

# Que la regla del 5082 sea una sola y como la ponen los scripts: entrada, permitir, habilitada, cualquier perfil, TCP 5082, solo la red local.
function Regla-Cifrada-Como-Debe {
    $reglas = @(Get-NetFirewallRule -DisplayName 'Papeleria POS - cajas cifrado' -ErrorAction SilentlyContinue)
    if ($reglas.Count -ne 1) { Write-Host "  Reglas del 5082: $($reglas.Count)"; return $false }
    $regla = $reglas[0]
    $puertos = $regla | Get-NetFirewallPortFilter
    $desde = $regla | Get-NetFirewallAddressFilter
    Write-Host "  La regla del 5082: $($regla.Direction), $($regla.Action), habilitada $($regla.Enabled), perfil $($regla.Profile), $($puertos.Protocol) $($puertos.LocalPort), desde $($desde.RemoteAddress)"
    "$($regla.Direction)" -eq 'Inbound' -and "$($regla.Action)" -eq 'Allow' -and "$($regla.Enabled)" -eq 'True' -and "$($regla.Profile)" -eq 'Any' -and
        "$($puertos.Protocol)" -eq 'TCP' -and "$($puertos.LocalPort)" -eq '5082' -and "$($desde.RemoteAddress)" -eq 'LocalSubnet'
}

# Corre $Accion con un netsh que no puede, primero en PATH (para el aviso de los scripts): «show rule» dice que no está y «add rule» falla
# con un mensaje. Solo para esa corrida: al terminar, PATH regresa como estaba.
function Con-Netsh-Que-No-Puede([scriptblock]$Accion) {
    $carpeta = Join-Path $env:RUNNER_TEMP ('netsh-que-no-puede-{0}' -f [guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Force -Path $carpeta | Out-Null
    $cmd = "@echo off`r`nif /i ""%3""==""add"" (`r`n  echo Prueba: el firewall no dejo agregar la regla.`r`n  exit /b 1`r`n)`r`n" +
        "echo No rules match the specified criteria.`r`nexit /b 1`r`n"
    [IO.File]::WriteAllText((Join-Path $carpeta 'netsh.cmd'), $cmd, [Text.Encoding]::ASCII)
    $antes = $env:PATH
    $env:PATH = "$carpeta;$antes"
    try {
        Write-Host "  netsh ahora es: $((Get-Command netsh).Source)"
        & $Accion
    } finally {
        $env:PATH = $antes
        Remove-Item -LiteralPath $carpeta -Recurse -Force -ErrorAction SilentlyContinue
    }
}

function Esperar-Sin-Servicio {
    $limite = (Get-Date).AddSeconds(60)
    while ((Get-Service -Name PapeleriaPos -ErrorAction SilentlyContinue) -and (Get-Date) -lt $limite) { Start-Sleep -Seconds 1 }
    -not (Get-Service -Name PapeleriaPos -ErrorAction SilentlyContinue)
}

# El archivo abierto solo por esta prueba (nadie más lo tiene abierto), o nada si en $segundos no se pudo. Windows da por detenido
# al servicio un poco antes de que termine su proceso, que todavía tiene abierta la base (restaurar.ps1 y actualizar.ps1 también lo
# esperan). Quien lo pide lo cierra.
function Abrir-En-Exclusiva([string]$archivo, [int]$segundos = 30) {
    $limite = (Get-Date).AddSeconds($segundos)
    while ($true) {
        try {
            return [IO.File]::Open($archivo, 'Open', 'ReadWrite', 'None')
        } catch {
            if ((Get-Date) -ge $limite) {
                Write-Host "En $segundos s no se pudo abrir $archivo en exclusiva: $($_.Exception.GetBaseException().Message)"
                return $null
            }
            Start-Sleep -Milliseconds 250
        }
    }
}
