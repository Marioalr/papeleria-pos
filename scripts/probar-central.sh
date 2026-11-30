#!/usr/bin/env bash
# El servidor central publicado para Linux, arrancado de verdad (docs/propuestas/central-subida-y-cuadre.md, «El modo central»): con
# «Modo» en «Central» contesta su estado, no contesta nada de la tienda, no carga lo nativo del servicio (SkiaSharp, OnnxRuntime) ni el
# de SQLite, y no deja nada en su carpeta de datos. Lo corre el flujo «Instalador de prueba» con la publicación linux-x64 (la de
# linux-arm64 no corre en su máquina); en Linux también se corre a mano:
#
#   dotnet publish src/PapeleriaPos.Servicio -c Release -r linux-x64 --self-contained -p:EnableWindowsTargeting=true -o /tmp/central
#   scripts/probar-central.sh /tmp/central
set -euo pipefail

publicado=${1:?Falta la carpeta publicada (la de dotnet publish -r linux-x64)}
puerto=${2:-5199}
datos=$(mktemp -d)
registro="$datos.log"
trap 'kill "$pid" 2>/dev/null || true; rm -rf "$datos"' EXIT

Modo=Central Datos__Carpeta="$datos" Central__Urls="http://127.0.0.1:$puerto" "$publicado/PapeleriaPos.Servicio" >"$registro" 2>&1 &
pid=$!

estado=""
for _ in $(seq 1 60); do
  if estado=$(curl -sf "http://127.0.0.1:$puerto/api/central/estado"); then break; fi
  if ! kill -0 "$pid" 2>/dev/null; then cat "$registro"; echo "mal: el central no arrancó"; exit 1; fi
  sleep 0.5
done
cat "$registro"
[[ "$estado" == *'"modo":"Central"'* ]] || { echo "mal: no contestó su estado ($estado)"; exit 1; }
echo "bien: contesta su estado: $estado"

for ruta in / /api/estado /api/cajas; do
  codigo=$(curl -s -o /dev/null -w '%{http_code}' "http://127.0.0.1:$puerto$ruta")
  [[ "$codigo" == 404 ]] || { echo "mal: $ruta contestó $codigo (en el central no existe)"; exit 1; }
done
echo "bien: nada de la tienda (/, /api/estado, /api/cajas: 404)"

# Solo las bibliotecas nativas (.so): las de .NET de SQLite sí se cargan (las nombra Program.cs), pero no abren ninguna base.
if grep -i -E '(skia|onnx|sqlite)[^/]*\.so' "/proc/$pid/maps"; then echo "mal: cargó lo nativo del servicio"; exit 1; fi
echo "bien: no cargó lo nativo de SkiaSharp, OnnxRuntime ni SQLite"

if [[ -n "$(ls -A "$datos")" ]]; then ls -la "$datos"; echo "mal: dejó algo en su carpeta de datos"; exit 1; fi
echo "bien: la carpeta de datos sigue vacía"
