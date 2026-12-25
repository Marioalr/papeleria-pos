#!/usr/bin/env bash
# Actualiza el servidor central con respaldo previo, cambio atómico, verificación y rollback.
#
# Uso:
#   sudo ./actualizar-central.sh /ruta/a/carpeta-publicada-linux-arm64
set -euo pipefail

SERVICIO="papeleria-central.service"
LITESTREAM_SERVICIO="litestream.service"
USUARIO="papeleriapos"
GRUPO="papeleriapos"
DIR_APP="/opt/papeleriapos-central"
DIR_ANTERIOR="/opt/papeleriapos-central.anterior"
DIR_NUEVO="/opt/papeleriapos-central.nuevo"
DIR_DATOS="/var/lib/papeleriapos-central"
DIR_RESPALDOS="/var/backups/papeleriapos-central"
ARCHIVO_ENV="/etc/papeleriapos-central/central.env"

ORIGEN="${1:?Uso: sudo ./actualizar-central.sh /ruta/al/paquete-linux-arm64}"

if [[ "${EUID}" -ne 0 ]]; then
  echo "Ejecuta este guion con sudo o como root." >&2
  exit 1
fi

if [[ ! -f "${ORIGEN}/PapeleriaPos.Servicio" ]]; then
  echo "No se encontró PapeleriaPos.Servicio en ${ORIGEN}." >&2
  exit 1
fi

leer_valor_env() {
  local archivo="$1" clave_buscada="$2"
  local resultado="" linea clave valor
  [[ -f "${archivo}" ]] || return 0
  while IFS= read -r linea || [[ -n "${linea}" ]]; do
    linea="${linea%$'\r'}"
    [[ "${linea}" =~ ^[[:space:]]*(#|$) ]] && continue
    if [[ "${linea}" =~ ^[[:space:]]*export[[:space:]]+(.*)$ ]]; then
      linea="${BASH_REMATCH[1]}"
    fi
    [[ "${linea}" != *=* ]] && continue
    clave="${linea%%=*}"
    clave="${clave#"${clave%%[![:space:]]*}"}"
    clave="${clave%"${clave##*[![:space:]]}"}"
    [[ "${clave}" == "${clave_buscada}" ]] || continue
    valor="${linea#*=}"
    valor="${valor#"${valor%%[![:space:]]*}"}"
    valor="${valor%"${valor##*[![:space:]]}"}"
    if [[ "${valor}" =~ ^\"(.*)\"$ ]]; then
      valor="${BASH_REMATCH[1]}"
    elif [[ "${valor}" =~ ^\'(.*)\'$ ]]; then
      valor="${BASH_REMATCH[1]}"
    fi
    resultado="${valor}"
  done < "${archivo}"
  printf '%s' "${resultado}"
}

# Obtiene la primera URL http:// (o https:// si solo hay HTTPS) de Central__Urls para comprobar /api/central/estado.
url_salud() {
  local urls
  urls="$(leer_valor_env "${ARCHIVO_ENV}" "Central__Urls")"
  local primera_http="" primera_https="" u
  IFS=';' read -r -a lista <<< "${urls}"
  for u in "${lista[@]}"; do
    u="${u#"${u%%[![:space:]]*}"}"
    u="${u%"${u##*[![:space:]]}"}"
    if [[ "${u}" == http://* && -z "${primera_http}" ]]; then
      primera_http="${u%/}"
    elif [[ "${u}" == https://* && -z "${primera_https}" ]]; then
      primera_https="${u%/}"
    fi
  done
  local base="${primera_http:-${primera_https:-http://127.0.0.1:5080}}"
  echo "${base}/api/central/estado"
}

esperar_salud() {
  local url="$1"
  local -a curl_opts=(-sf --max-time 3)
  if [[ "${url}" == https://* ]]; then
    curl_opts+=(-k)
  fi
  for _ in $(seq 1 30); do
    if curl "${curl_opts[@]}" "${url}" | grep -q '"modo":"Central"'; then
      return 0
    fi
    sleep 1
  done
  return 1
}

URL_SALUD="$(url_salud)"
FECHA="$(date +%Y%m%d-%H%M%S)"
RESPALDO_DB="${DIR_RESPALDOS}/central-${FECHA}.db"

echo "==> 1. Preparando carpeta nueva (${DIR_NUEVO})"
rm -rf "${DIR_NUEVO}"
install -d -o root -g "${GRUPO}" -m 0750 "${DIR_NUEVO}"
cp -a "${ORIGEN}/." "${DIR_NUEVO}/"
chown -R root:"${GRUPO}" "${DIR_NUEVO}"
chmod 0755 "${DIR_NUEVO}/PapeleriaPos.Servicio"

echo "==> 2. Deteniendo ${SERVICIO}"
systemctl stop "${SERVICIO}"

echo "==> 3. Respaldando central.db en ${RESPALDO_DB}"
install -d -o "${USUARIO}" -g "${GRUPO}" -m 0700 "${DIR_RESPALDOS}"
if [[ -f "${DIR_DATOS}/central.db" ]]; then
  sqlite3 "${DIR_DATOS}/central.db" ".backup '${RESPALDO_DB}'"
  chown "${USUARIO}:${GRUPO}" "${RESPALDO_DB}"
  chmod 0600 "${RESPALDO_DB}"
  # Verifica integridad del respaldo antes de cambiar el binario.
  integridad="$(sqlite3 "${RESPALDO_DB}" 'PRAGMA integrity_check;')"
  if [[ "${integridad}" != "ok" ]]; then
    echo "ERROR: El respaldo no pasó integrity_check (${integridad}). Se cancela la actualización." >&2
    rm -rf "${DIR_NUEVO}"
    systemctl start "${SERVICIO}"
    exit 1
  fi
else
  echo "    No existe central.db todavía; se omite respaldo."
fi

echo "==> 4. Intercambiando binarios"
rm -rf "${DIR_ANTERIOR}"
if [[ -d "${DIR_APP}" ]]; then
  mv "${DIR_APP}" "${DIR_ANTERIOR}"
fi
mv "${DIR_NUEVO}" "${DIR_APP}"

echo "==> 5. Arrancando ${SERVICIO} y verificando ${URL_SALUD}"
if systemctl start "${SERVICIO}" && esperar_salud "${URL_SALUD}"; then
  echo "OK: central actualizado y respondiendo en ${URL_SALUD}."
  exit 0
fi

echo "ERROR: la nueva versión no respondió correctamente. Revirtiendo..." >&2
litestream_activo=false
if systemctl is-active --quiet "${LITESTREAM_SERVICIO}" 2>/dev/null; then
  litestream_activo=true
  systemctl stop "${LITESTREAM_SERVICIO}" || true
fi
systemctl stop "${SERVICIO}" || true
rm -rf "${DIR_APP}"
if [[ -d "${DIR_ANTERIOR}" ]]; then
  mv "${DIR_ANTERIOR}" "${DIR_APP}"
fi
if [[ -f "${RESPALDO_DB}" ]]; then
  cp -a "${RESPALDO_DB}" "${DIR_DATOS}/central.db"
  rm -f "${DIR_DATOS}/central.db-wal" "${DIR_DATOS}/central.db-shm"
  chown "${USUARIO}:${GRUPO}" "${DIR_DATOS}/central.db"
  chmod 0600 "${DIR_DATOS}/central.db"
fi
systemctl start "${SERVICIO}" || true
if [[ "${litestream_activo}" == "true" ]]; then
  systemctl start "${LITESTREAM_SERVICIO}" || true
fi
echo "Rollback ejecutado. Revisa: sudo journalctl -u ${SERVICIO} -n 80" >&2
exit 1
