<#
    Lo que comparten los pasos del trabajo migracion-y-actualizar de .github/workflows/instalacion.yml: la migración con su respaldo
    (MigracionConRespaldo, del servicio) y la vuelta atrás de actualizar.ps1, juntas y con el servicio de verdad. Cada paso la carga
    después de ayudas.ps1:

        . .github\instalacion\ayudas.ps1
        . .github\instalacion\migracion.ps1

    Cada paso corta una actualización del 1.0.1 al 1.0.2 justo al ir a arrancar el servicio nuevo (los programas nuevos ya están puestos y
    la nota se queda), le deja a la base una migración pendiente que falla, arranca el servicio 1.0.2 hasta que se detiene solo en uno de
    sus estados, y vuelve a correr actualizar.ps1 como lo dice el registro del servicio.
#>

$MarcaDeLaMigracion = Join-Path $Datos 'pos.db.migrando'
$RespaldosJuntoALaBase = Join-Path $Datos 'respaldos'
$Registros = Join-Path $Datos 'registros'
# Lo que deja la migración junto a la base: con la vuelta atrás se aparta con la base que había.
$DeLaMigracion = @('pos.db.migrando', 'migracion-cortada', 'pos.db.respaldos-sin-migrar', 'pos.db.migracion-sin-empezar')
# Como lo pone instalar-servicio.ps1 (sc.exe failure): lo que se le regresa a Windows antes de volver a correr actualizar.ps1.
$RecuperacionDeLaTienda = 'restart/5000/restart/5000/restart/60000'

# Lo que dice el registro del servicio en cada estado en que se detiene (MigracionConRespaldo): aquí, y no en el .yml, por los acentos.
$LoQueDice = @{
    'se-rindio'    = 'no lo vuelve a intentar'
    'ilegible'     = 'la base no se pudo leer para saber si es la suya'
    'sin-respaldo' = 'ya no está su respaldo de antes de migrar'
    'sin-base'     = 'y quedó la marca de una migración'
    'tope'         = 'Hoy ya se hicieron 3 respaldos de antes de migrar'
}

# El día de hoy en México, como el servicio (HoraMexico): la cuenta del tope es por ese día.
function Hoy-En-Mexico {
    [TimeZoneInfo]::ConvertTimeBySystemTimeZoneId([DateTime]::UtcNow, 'Central Standard Time (Mexico)')
}

# Mientras se prepara cada estado, Windows no lo vuelve a arrancar solo: cada arranque lo da la prueba, uno por uno, y se ve en qué quedó.
function Sin-Recuperacion {
    & sc.exe failure PapeleriaPos reset= 86400 actions= restart/3600000 | Out-Null
    $global:LASTEXITCODE = 0
}

function Con-Recuperacion-De-La-Tienda {
    & sc.exe failure PapeleriaPos reset= 86400 actions= $RecuperacionDeLaTienda | Out-Null
    $global:LASTEXITCODE = 0
}

# El registro del servicio (registros\servicio-AAAA-MM-DD.log), todo junto. Cada paso mira solo lo que se escribió desde su corte.
function Todo-El-Registro-Del-Servicio {
    (@(Get-ChildItem -LiteralPath $Registros -File -Filter 'servicio-*.log' -ErrorAction SilentlyContinue | Sort-Object Name) |
        ForEach-Object { Get-Content -LiteralPath $_.FullName -Raw -Encoding UTF8 }) -join "`n"
}

# Misma firma que ayudas.ps1 para no taparla; sin argumentos (pasos de migración que todavía lo llaman sin ellos) devuelve todo el texto.
function Registro-Del-Servicio([string]$carpeta, [datetime]$desde, [string]$Nombre = 'servicio') {
    if (-not $PSBoundParameters.ContainsKey('carpeta')) { return (Todo-El-Registro-Del-Servicio) }
    $archivos = @(Get-ChildItem -LiteralPath $carpeta -File -Filter "$Nombre-*.log" -ErrorAction SilentlyContinue |
            Where-Object { $_.LastWriteTime -ge $desde } | Sort-Object Name)
    $texto = @(foreach ($archivo in $archivos) { Get-Content -LiteralPath $archivo.FullName -Raw -Encoding UTF8 }) -join "`n"
    [pscustomobject]@{ Archivos = $archivos; Texto = $texto }
}

# La marca de la migración, leída, o nada.
function Leer-Marca {
    if (-not (Test-Path -LiteralPath $MarcaDeLaMigracion)) { return $null }
    Get-Content -LiteralPath $MarcaDeLaMigracion -Raw -Encoding UTF8 | ConvertFrom-Json
}

# Un arranque del servicio, hasta que se detiene solo (la migración que falla no lo deja quedar). Dice si se detuvo a tiempo.
function Un-Arranque([int]$segundos = 180) {
    Set-Service -Name PapeleriaPos -StartupType Automatic
    try { Start-Service -Name PapeleriaPos -ErrorAction Stop } catch { Write-Host "    Start-Service: $($_.Exception.Message)" }
    $limite = (Get-Date).AddSeconds($segundos)
    do {
        Start-Sleep -Seconds 1
        if ((Get-Service -Name PapeleriaPos).Status -eq 'Stopped' -and (Proceso-Del-Servicio) -eq 0) { return $true }
    } while ((Get-Date) -lt $limite)
    Write-Host "El servicio no se detuvo solo en $segundos s: $((Get-Service -Name PapeleriaPos).Status)."
    $false
}

# El corte: la actualización al 1.0.2 se corta al ir a arrancar el servicio nuevo, como un apagón. Los programas nuevos ya están, la nota se
# queda, y la base es todavía la del 1.0.1 (la que respaldó el instalador). Devuelve la carpeta del respaldo de esa vez.
function Cortar-La-Actualizacion {
    Que ($null -ne (Esperar-Version '1.0.1' 120)) 'en la 1.0.1'
    Que (Marca revisar) 'con su base (la marca de antes de actualizar)'
    $script:corteUtc = [DateTime]::UtcNow
    $script:registroDelCorte = (Todo-El-Registro-Del-Servicio).Length
    $r = Cortar-Al-Ver (Join-Path $Paquetes 'v2\actualizar.ps1') @() 'Arrancando el servicio'
    Que $r.Vio 'se corto al ir a arrancar el servicio 1.0.2'
    # Como-Tras-Un-Apagon le quita un momento las acciones de recuperación, termina el proceso si alcanzó a arrancar el 1.0.2 y vuelve a
    # poner las del instalador para que Windows no deje pendiente arrancarlo solo; luego Sin-Recuperacion las quita mientras se prepara.
    Write-Host "    Al cortar, el servicio: $((Get-Service -Name PapeleriaPos).Status), proceso $(Proceso-Del-Servicio)."
    Que (Como-Tras-Un-Apagon) 'el servicio quedo detenido'
    Que ((Version-De $ExeServicio) -eq '1.0.2' -and $null -ne (Nota-Tras-El-Corte)) 'con el servicio 1.0.2 ya puesto y la nota'
    Sin-Recuperacion
    $script:registroAntes = (Todo-El-Registro-Del-Servicio).Length
    (Respaldos)[-1].FullName
}

# Una migración pendiente que falla (migracion.py), y lo que la versión nueva habría escrito en la base: con eso se ve después cuál base quedó.
function Dejar-Una-Migracion-Que-Falla {
    & python (Join-Path $Ayudas 'migracion.py') quitar-ultima $Base | ForEach-Object { Write-Host "    $_" }
    Que ($LASTEXITCODE -eq 0) 'la base tiene una migracion pendiente que va a fallar'
    $global:LASTEXITCODE = 0
    Que (Marca poner 'de la version nueva') 'y algo escrito por la version nueva'
}

# Como lo deja Windows: automático y detenido, con su recuperación de siempre. Y el registro dice que volver a correr el instalador regresa.
function Como-Lo-Deja-Windows([string]$estado) {
    Que (Como-Tras-Un-Apagon) 'detenido'
    Set-Service -Name PapeleriaPos -StartupType Automatic
    Con-Recuperacion-De-La-Tienda
    $registro = (Todo-El-Registro-Del-Servicio).Substring($script:registroAntes)
    $queDijo = $LoQueDice[$estado]
    Que ($registro -match [regex]::Escape($queDijo)) "el registro del servicio dice por que se detuvo ($estado)"
    Que ($registro -match [regex]::Escape('vuelve a correrlo, como administrador: con la actualización a medias, regresa')) 'y que volver a correr el instalador regresa la version de antes con su base'
}

# Una línea por archivo o carpeta, con sus horas en UTC (como el registro del CI y el Visor de eventos en el CI).
function Listar-Con-Horas([string]$carpeta, [switch]$Todo) {
    if (-not (Test-Path -LiteralPath $carpeta)) { Write-Host "    (no esta $carpeta)"; return }
    $parametros = @{ LiteralPath = $carpeta; Force = $true; ErrorAction = 'Continue' }
    if ($Todo) { $parametros.Recurse = $true }
    foreach ($item in @(Get-ChildItem @parametros | Sort-Object FullName)) {
        $largo = if ($item.PSIsContainer) { '<carpeta>' } else { $item.Length }
        Write-Host ('    {0}  {1}  creado {2:HH:mm:ss.fff}  escrito {3:HH:mm:ss.fff}' -f $item.FullName, $largo, $item.CreationTimeUtc, $item.LastWriteTimeUtc)
    }
}

# Si después de la vuelta atrás quedó junto a la base algo de la migración (en el CI del #339 quedó una vez migracion-cortada): de cuándo es,
# si actualizar.ps1 lo apartó (en base-que-habia) o venía en su copia de la base, y qué arrancó desde el corte y cuándo. Con eso se sabe si
# no lo apartó o si un arranque lo volvió a hacer después. Nunca detiene el paso: lo revisa quien llama.
function Contar-Lo-Que-Quedo([string]$corte, [datetime]$corrioUtc, [datetime]$terminoUtc) {
    $antes = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        Write-Host ('  Quedo junto a la base algo de la migracion. Horas en UTC: el corte empezo {0:HH:mm:ss.fff}; actualizar.ps1 corrio otra vez de {1:HH:mm:ss.fff} a {2:HH:mm:ss.fff}.' -f $script:corteUtc, $corrioUtc, $terminoUtc)
        foreach ($uno in $DeLaMigracion) {
            $ruta = Join-Path $Datos $uno
            if (-not (Test-Path -LiteralPath $ruta)) { continue }
            $item = Get-Item -LiteralPath $ruta -Force
            Write-Host ('  {0}: creado {1:HH:mm:ss.fff}, escrito {2:HH:mm:ss.fff}' -f $uno, $item.CreationTimeUtc, $item.LastWriteTimeUtc)
            if ($item.PSIsContainer) { Listar-Con-Horas $ruta -Todo }
        }
        foreach ($parte in @(Get-ChildItem -LiteralPath $corte -Directory -Force -ErrorAction SilentlyContinue | Where-Object { $_.Name -eq 'base' -or $_.Name -like 'base-que-habia*' })) {
            Write-Host "  En $($parte.FullName):"
            Listar-Con-Horas $parte.FullName -Todo
        }
        Write-Host '  Junto a la base:'
        Listar-Con-Horas $Datos
        Write-Host '  El registro del servicio desde el corte:'
        foreach ($linea in ((Todo-El-Registro-Del-Servicio).Substring($script:registroDelCorte) -split "`r?`n")) { Write-Host "    $linea" }
        Write-Host '  Lo que dijo Windows del servicio desde el corte (UTC):'
        $desde = $script:corteUtc.ToLocalTime()
        $eventos = @(Get-WinEvent -FilterHashtable @{ LogName = 'System'; ProviderName = 'Service Control Manager'; StartTime = $desde } -ErrorAction SilentlyContinue |
                Where-Object { $_.Message -match 'Papeleria' }) +
            @(Get-WinEvent -FilterHashtable @{ LogName = 'Application'; StartTime = $desde } -ErrorAction SilentlyContinue |
                Where-Object { $_.ProviderName -like 'PapeleriaPos*' -or $_.Message -match 'PapeleriaPos' })
        foreach ($evento in @($eventos | Sort-Object TimeCreated)) {
            $mensaje = [string]$evento.Message -replace '\s+', ' '
            if ($mensaje.Length -gt 400) { $mensaje = $mensaje.Substring(0, 400) + '...' }
            Write-Host ('    [{0:HH:mm:ss.fff}] {1} {2}: {3}' -f $evento.TimeCreated.ToUniversalTime(), $evento.ProviderName, $evento.Id, $mensaje)
        }
    } catch {
        Write-Host "  (no se pudo juntar todo: $($_.Exception.Message))"
    } finally {
        $ErrorActionPreference = $antes
    }
}

# Lo que tiene un archivo o una carpeta (sus archivos, con su tamaño y su hora de escritura, que copiar y mover conservan): para saber si lo
# que quedó junto a la base es lo de la copia, y no otro del mismo tamaño hecho después.
function Lo-Que-Tiene([string]$ruta) {
    if (-not (Test-Path -LiteralPath $ruta)) { return '' }
    $item = Get-Item -LiteralPath $ruta -Force
    if (-not $item.PSIsContainer) { return '{0}:{1}' -f $item.Length, $item.LastWriteTimeUtc.Ticks }
    (@(Get-ChildItem -LiteralPath $ruta -Recurse -File -Force | ForEach-Object { '{0}:{1}:{2}' -f $_.FullName.Substring($item.FullName.Length), $_.Length, $_.LastWriteTimeUtc.Ticks }) | Sort-Object) -join '|'
}

# Lo que promete el registro: volver a correr actualizar.ps1 (el mismo paquete) regresa la versión de antes con la base de antes de actualizar.
# Lo que estaba se aparta con lo de la migración, y el respaldo de antes de migrar se queda a la vista. Al final se limpia, para el paso que sigue.
# Lo de la migración junto a la base queda como antes de actualizar: lo que traía la copia de la base de esa actualización, y nada más. (En el CI
# del #339, el primer arranque de la instalación dejó migracion-cortada: su copia la trajo y la vuelta atrás la regresó, como debe.)
function Volver-A-Correrlo-Regresa([string]$corte, [string]$porQueLaBase, [bool]$laQueHabiaSeLee = $true) {
    $habia = @($DeLaMigracion | Where-Object { Test-Path -LiteralPath (Join-Path $Datos $_) })
    $corrioUtc = [DateTime]::UtcNow
    $r = Correr (Join-Path $Paquetes 'v2\actualizar.ps1')
    $terminoUtc = [DateTime]::UtcNow
    Que ($r.Codigo -eq 1) 'al correrlo otra vez termino con 1: la version nueva no quedo'
    Que ($r.Texto -match 'se habia cortado a la mitad' -and $r.Texto -match 'Se regreso a la version 1\.0\.1') 'retomo la cortada y regreso a la 1.0.1'
    Que ($r.Texto -match [regex]::Escape($porQueLaBase)) "con la base, porque $porQueLaBase"
    Que ($null -ne (Esperar-Version '1.0.1' 120)) 'api/estado contesta con la 1.0.1'
    Que ((Version-De $ExeServicio) -eq '1.0.1' -and (Get-Service -Name PapeleriaPos).StartType -eq 'Automatic') 'el programa del servicio es otra vez el 1.0.1, automatico'
    Que ((Marca revisar) -and -not (Marca revisar 'de la version nueva')) 'con la base de antes de actualizar'
    Que (-not (Test-Path -LiteralPath $NotaDeActualizacion)) 'sin la nota'
    $copia = Join-Path $corte 'base'
    $aparte = Join-Path $corte 'base-que-habia'
    $comoAntes = @($DeLaMigracion | Where-Object { (Lo-Que-Tiene (Join-Path $Datos $_)) -ne (Lo-Que-Tiene (Join-Path $copia $_)) }).Count -eq 0
    $apartado = @($habia | Where-Object { -not (Test-Path -LiteralPath (Join-Path $aparte $_)) }).Count -eq 0
    if (-not $comoAntes -or -not $apartado) { Contar-Lo-Que-Quedo $corte $corrioUtc $terminoUtc }
    foreach ($uno in $DeLaMigracion) {
        if (Test-Path -LiteralPath (Join-Path $copia $uno)) {
            Que ((Lo-Que-Tiene (Join-Path $Datos $uno)) -eq (Lo-Que-Tiene (Join-Path $copia $uno))) "$uno junto a la base, el de antes de actualizar (venia en su copia)"
        } else {
            Que (-not (Test-Path -LiteralPath (Join-Path $Datos $uno))) "sin $uno junto a la base"
        }
    }
    foreach ($uno in $habia) { Que (Test-Path -LiteralPath (Join-Path $aparte $uno)) "$uno se aparto con la base que habia" }
    Que (Test-Path -LiteralPath (Join-Path $aparte 'pos.db')) 'la base que habia se aparto, no se sobrescribio'
    if ($laQueHabiaSeLee) { Que (Marca-En-Esa-Base (Join-Path $aparte 'pos.db') revisar 'de la version nueva') 'y es la de la version nueva' }
    # Lo que haría quien lo revisa: para que el paso que sigue empiece igual.
    Remove-Item -LiteralPath $aparte -Recurse -Force
    Get-ChildItem -LiteralPath $RespaldosJuntoALaBase -File -Filter 'pos-*-antes-de-migrar-*.db' -ErrorAction SilentlyContinue | Remove-Item -Force
    $r
}
