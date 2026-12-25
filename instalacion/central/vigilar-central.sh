#!/usr/bin/env bash
# Comprueba la salud local del central y reporta a Healthchecks.io.
# Sugerencia para el crontab de root (sudo crontab -e), cada 5 minutos:
#   */5 * * * * /opt/papeleriapos-central-scripts/vigilar-central.sh >/dev/null 2>&1
set -euo pipefail

SERVICIO="papeleria-central.service"
ARCHIVO_ENV="/etc/papeleriapos-central/central.env"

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

url_salud() {
  local urls="$1"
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

if [[ -f "${ARCHIVO_ENV}" ]]; then
  # Lee únicamente las claves necesarias sin ejecutar código arbitrario.
  HEALTHCHECKS_URL="$(leer_valor_env "${ARCHIVO_ENV}" "HEALTHCHECKS_URL")"
  CENTRAL_URLS="$(leer_valor_env "${ARCHIVO_ENV}" "Central__Urls")"
else
  HEALTHCHECKS_URL=""
  CENTRAL_URLS=""
fi

if [[ -z "${HEALTHCHECKS_URL}" || "${HEALTHCHECKS_URL}" == *"REEMPLAZA_UUID_DEL_CHECK"* ]]; then
  echo "HEALTHCHECKS_URL no está configurada en ${ARCHIVO_ENV}." >&2
  exit 1
fi

URL_SALUD="$(url_salud "${CENTRAL_URLS}")"
CURL_SALUD_OPTS=(-sf --max-time 5)
if [[ "${URL_SALUD}" == https://* ]]; then
  CURL_SALUD_OPTS+=(-k)
fi

if systemctl is-active --quiet "${SERVICIO}" \
   && curl "${CURL_SALUD_OPTS[@]}" "${URL_SALUD}" | grep -q '"modo":"Central"'; then
  curl -fsS --max-time 10 --retry 3 "${HEALTHCHECKS_URL%/}" >/dev/null
else
  curl -fsS --max-time 10 --retry 3 "${HEALTHCHECKS_URL%/}/fail" >/dev/null || true
  exit 1
fi
