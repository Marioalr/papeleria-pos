@echo off
rem Recopilar los datos de Control Print (docs/impresion.md, «Recopilar los datos de Control Print»), SOLO LEYENDO: no cobra,
rem no cambia ni borra nada en Control Print. Pide el código de conexión (Control Print, Ajustes, Red, en la caja principal)
rem sin que se vea: se escribe cuando salga «Código de conexión:», no antes. Lo recopilado queda en
rem Documentos\TPV\control-print-datos\<fecha>: son datos reales, no van al repositorio.
rem
rem En la caja 2 (sin el SDK de .NET) va junto a PapeleriaPos.Herramientas.exe, el de un solo archivo; en una PC con el
rem repositorio y el SDK, corre las herramientas con dotnet run. Control Print se busca en CONTROLPRINT_SERVIDOR o, si no
rem está, en PRINCIPAL. Con CONTROLPRINT_HUELLA tiene que presentar el certificado con esa huella: así lo que conteste antes de
rem pedir el código ya es el Control Print de verdad; sin ella, el código comprueba que es él antes de mandarle nada
rem (docs/impresion.md). La huella no va en el repositorio. Lo que se escriba después se pasa tal cual: --miniaturas,
rem --desde AAAA-MM-DD, --servidor <IP>…
rem Ctrl+C lo detiene; al volver a correrlo el mismo día, sigue donde se quedó.
setlocal
chcp 65001 >nul

set "SERVIDOR=%CONTROLPRINT_SERVIDOR%"
if "%SERVIDOR%"=="" set "SERVIDOR=PRINCIPAL"
set "CONHUELLA="
if not "%CONTROLPRINT_HUELLA%"=="" set "CONHUELLA=--huella %CONTROLPRINT_HUELLA%"

if not exist "%~dp0PapeleriaPos.Herramientas.exe" goto :conElSdk
"%~dp0PapeleriaPos.Herramientas.exe" recopilar-control-print --servidor "%SERVIDOR%" %CONHUELLA% %*
goto :fin

:conElSdk
dotnet run --project "%~dp0..\src\PapeleriaPos.Herramientas" -- recopilar-control-print --servidor "%SERVIDOR%" %CONHUELLA% %*

:fin
echo.
pause
