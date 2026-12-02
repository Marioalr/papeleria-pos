#!/usr/bin/env bash
# El servidor central publicado para Linux, arrancado de verdad (docs/propuestas/central-subida-y-cuadre.md, «El modo central»): con
# «PapeleriaPos:Modo» en «Central» contesta su estado, no contesta nada de la tienda, no carga lo nativo del servicio (SkiaSharp, OnnxRuntime), y
# deja en su carpeta de datos, en 0700, solo central.db. Los verbos de la tienda no hacen nada en él, y con «PapeleriaPos:Modo» mal escrito no
# arranca. Y recibe (paso 4): sin llave contesta 401 también desde la misma máquina; con un código de «central-codigo» una sucursal se enlaza,
# sube un lote y el mismo lote otra vez sale repetido; la llave y el código no quedan en el registro ni en central.db; central-avisos
# muestra la sucursal. Lo corre el flujo «Instalador de prueba» con la publicación linux-x64 (la de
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

# Solo las bibliotecas nativas (.so). La de SQLite sí (paso 4: central.db y las réplicas).
if grep -i -E '(skia|onnx)[^/]*\.so' "/proc/$pid/maps"; then echo "mal: cargó lo nativo del servicio"; exit 1; fi
echo "bien: no cargó lo nativo de SkiaSharp ni OnnxRuntime"

otros=$(ls -A "$datos" | grep -v -x -E 'central\.db(-wal|-shm)?' || true)
[[ -f "$datos/central.db" && -z "$otros" ]] || { ls -la "$datos"; echo "mal: en la carpeta de datos debe quedar solo central.db"; exit 1; }
echo "bien: en la carpeta de datos solo está central.db"
[[ "$(stat -c %a "$datos")" == 700 ]] || { stat -c %a "$datos"; echo "mal: la carpeta de datos no quedó en 0700"; exit 1; }
echo "bien: la carpeta de datos es solo del usuario (0700)"

# ── Paso 4: el central recibe ──
url="http://127.0.0.1:$puerto"
raiz=$(cd "$(dirname "$0")/.." && pwd)
# La estructura del lote: la última migración del POS (la del programa que se publicó, del mismo checkout).
estructura=$(cd "$raiz/src/PapeleriaPos.Datos/Migraciones" && ls 2*_*.cs | grep -v Designer | sort | tail -1)
estructura=${estructura%.cs}
sucursal=$(python3 -c 'import uuid; print(uuid.uuid4())')
epoca=$(python3 -c 'import uuid; print(uuid.uuid4())')
python3 - "$sucursal" "$epoca" "$estructura" "$trabajo/lote.json.gz" <<'PY'
import gzip, json, sys, uuid
sucursal, epoca, estructura, salida = sys.argv[1:]
lote = {"protocolo": 1, "sucursal": sucursal, "epoca": epoca, "estructura": estructura, "desde": 0, "hasta": 2,
        "tablas": [{"tabla": "Departamentos", "columnas": ["Id", "Nombre", "Version"],
                    "filas": [[str(uuid.uuid4()).upper(), "Papelería", 1], [str(uuid.uuid4()).upper(), "Regalos", 1]]}],
        "borrados": []}
with gzip.open(salida, "wb") as f:
    f.write(json.dumps(lote).encode())
PY
mandar() { # mandar <encabezado de la llave> → el código HTTP; el cuerpo queda en $trabajo/respuesta.json
  curl -s -o "$trabajo/respuesta.json" -w '%{http_code}' -X POST "$url/api/central/lotes" -H "$1" -H 'Content-Type: application/json' \
    -H 'Content-Encoding: gzip' --data-binary @"$trabajo/lote.json.gz"
}

for encabezado in 'X-Nada: 1' 'Authorization: Bearer no-es-de-nadie'; do
  codigo=$(mandar "$encabezado")
  [[ "$codigo" == 401 ]] || { echo "mal: un lote sin su llave, desde la misma máquina, contestó $codigo"; exit 1; }
done
echo "bien: sin llave, aun desde la misma máquina, 401"

# El código se genera en la máquina, con el programa (no hay ruta): se lee de su salida, sin mostrarlo.
salida=$(PapeleriaPos__Modo=Central Datos__Carpeta="$datos" "$publicado/PapeleriaPos.Servicio" central-codigo)
codigo_enlace=$(grep -o -E '[A-Z2-9]{4}-[A-Z2-9]{4}-[A-Z2-9]{4}' <<<"$salida" | head -1)
[[ -n "$codigo_enlace" ]] || { echo "mal: central-codigo no dio un código"; exit 1; }
echo "bien: central-codigo dio un código de un solo uso"
enlazar() {
  curl -s -o "$trabajo/enlace.json" -w '%{http_code}' -X POST "$url/api/central/enlace" -H 'Content-Type: application/json' \
    --data-binary "{\"protocolo\":1,\"codigo\":\"$1\",\"sucursal\":\"$sucursal\",\"nombre\":\"Matriz\"}"
}
codigo=$(enlazar "$codigo_enlace")
[[ "$codigo" == 200 ]] || { cat "$trabajo/enlace.json"; echo "mal: el enlace con el código contestó $codigo"; exit 1; }
llave=$(python3 -c 'import json,sys; print(json.load(open(sys.argv[1]))["llave"])' "$trabajo/enlace.json")
rm -f "$trabajo/enlace.json"
codigo=$(enlazar "$codigo_enlace")
[[ "$codigo" == 401 ]] || { echo "mal: el mismo código sirvió dos veces ($codigo)"; exit 1; }
echo "bien: la sucursal se enlazó y el código ya no sirve"

codigo=$(mandar "Authorization: Bearer $llave")
[[ "$codigo" == 200 ]] && grep -q '"resultado":"Aceptado","hasta":2' "$trabajo/respuesta.json" \
  || { cat "$trabajo/respuesta.json"; echo "mal: el lote con su llave contestó $codigo"; exit 1; }
codigo=$(mandar "Authorization: Bearer $llave")
[[ "$codigo" == 200 ]] && grep -q '"resultado":"Repetido","hasta":2' "$trabajo/respuesta.json" \
  || { cat "$trabajo/respuesta.json"; echo "mal: el mismo lote otra vez contestó $codigo"; exit 1; }
[[ -f "$datos/sucursales/$sucursal/replica.db" ]] || { ls -laR "$datos"; echo "mal: no quedó la réplica de la sucursal"; exit 1; }
echo "bien: el lote se aplicó en su réplica y el mismo otra vez salió repetido"

for secreto in "$llave" "$codigo_enlace" "${codigo_enlace//-/}"; do
  if grep -q -F -- "$secreto" "$registro" "$datos"/central.db*; then echo "mal: la llave o el código quedaron en el registro o en central.db"; exit 1; fi
done
echo "bien: ni la llave ni el código quedan en el registro ni en central.db"
[[ "$(stat -c %a "$datos")" == 700 ]] || { echo "mal: la carpeta de datos dejó de estar en 0700"; exit 1; }

# Cómo va cada sucursal, en la máquina del central: la que se enlazó, sin su llave.
avisos=$(PapeleriaPos__Modo=Central Datos__Carpeta="$datos" "$publicado/PapeleriaPos.Servicio" central-avisos)
grep -q "Matriz ($sucursal)" <<<"$avisos" || { echo "$avisos"; echo "mal: central-avisos no muestra la sucursal enlazada"; exit 1; }
if grep -q -F -- "$llave" <<<"$avisos"; then echo "mal: central-avisos muestra la llave"; exit 1; fi
echo "bien: central-avisos muestra la sucursal, sin su llave"
apartadas=$(PapeleriaPos__Modo=Central Datos__Carpeta="$datos" "$publicado/PapeleriaPos.Servicio" central-apartadas)
grep -q 'No hay réplicas apartadas' <<<"$apartadas" || { echo "$apartadas"; echo "mal: central-apartadas no dice que no hay"; exit 1; }
echo "bien: central-apartadas lista (ninguna todavía)"

# Y en la tienda, el verbo del central no hace nada (no arranca el servicio en su lugar).
codigo=0
Datos__Carpeta="$trabajo/tienda" timeout 20 "$publicado/PapeleriaPos.Servicio" central-codigo >"$trabajo/tienda.log" 2>&1 || codigo=$?
[[ $codigo == 2 ]] && grep -q 'son del servidor central' "$trabajo/tienda.log" \
  || { cat "$trabajo/tienda.log"; echo "mal: «central-codigo» en la tienda salió con $codigo"; exit 1; }
[[ ! -e "$trabajo/tienda" ]] || { echo "mal: «central-codigo» en la tienda dejó algo en su carpeta"; exit 1; }
echo "bien: central-codigo no hace nada en la tienda"
