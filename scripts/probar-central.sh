#!/usr/bin/env bash
# El servidor central publicado para Linux, arrancado de verdad (docs/propuestas/central-subida-y-cuadre.md, «El modo central»): con
# «PapeleriaPos:Modo» en «Central» contesta su estado, no contesta nada de la tienda, no carga lo nativo del servicio (SkiaSharp, OnnxRuntime) ni el
# de SQLite, y deja su carpeta de datos vacía y en 0700. Los verbos de la tienda no hacen nada en él, y con «PapeleriaPos:Modo» mal escrito no
# arranca. Lo corre el flujo «Instalador de prueba» con la publicación linux-x64 (la de
# linux-arm64 no corre en su máquina); en Linux también se corre a mano:
#
#   dotnet publish src/PapeleriaPos.Servicio -c Release -r linux-x64 --self-contained -p:EnableWindowsTargeting=true -o /tmp/central
#   scripts/probar-central.sh /tmp/central
set -euo pipefail

publicado=${1:?Falta la carpeta publicada (la de dotnet publish -r linux-x64)}
puerto=${2:-5199}
pid=""
trabajo=$(mktemp -d)
datos="$trabajo/datos"
registro="$trabajo/central.log"
trap '[[ -n "$pid" ]] && kill "$pid" 2>/dev/null || true; rm -rf "$trabajo"' EXIT

# Los verbos de la tienda no hacen nada en el central (y no arrancan el servidor en su lugar); un «PapeleriaPos:Modo» mal escrito no arranca.
for verbo in pin-usuario mudanza-sacar; do
  codigo=0
  PapeleriaPos__Modo=Central Datos__Carpeta="$datos" timeout 20 "$publicado/PapeleriaPos.Servicio" "$verbo" >"$registro" 2>&1 || codigo=$?
  [[ $codigo == 2 ]] || { cat "$registro"; echo "mal: «$verbo» salió con $codigo en el central (se espera 2)"; exit 1; }
  grep -q 'es de la tienda' "$registro" || { cat "$registro"; echo "mal: «$verbo» no dijo que es de la tienda"; exit 1; }
done
echo "bien: pin-usuario y mudanza-sacar no hacen nada en el central"
if PapeleriaPos__Modo=Centrl Datos__Carpeta="$datos" timeout 20 "$publicado/PapeleriaPos.Servicio" >"$registro" 2>&1; then
  cat "$registro"; echo "mal: arrancó con «PapeleriaPos:Modo» mal escrito"; exit 1
fi
grep -q 'Centrl' "$registro" || { cat "$registro"; echo "mal: con «PapeleriaPos:Modo» mal escrito no dijo por qué"; exit 1; }
[[ ! -e "$datos" ]] || { ls -la "$datos"; echo "mal: con «PapeleriaPos:Modo» mal escrito dejó algo en la carpeta"; exit 1; }
echo "bien: con «PapeleriaPos:Modo» mal escrito no arranca"

PapeleriaPos__Modo=Central Datos__Carpeta="$datos" Central__Urls="http://127.0.0.1:$puerto" "$publicado/PapeleriaPos.Servicio" >"$registro" 2>&1 &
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
[[ "$(stat -c %a "$datos")" == 700 ]] || { stat -c %a "$datos"; echo "mal: la carpeta de datos no quedó en 0700"; exit 1; }
echo "bien: la carpeta de datos es solo del usuario (0700)"
