#!/usr/bin/env bash
# Comprueba la salud local del central y reporta a Healthchecks.io.
# Sugerencia para cron (cada 5 minutos):
#   */5 * * * * /opt/papeleriapos-central-scripts/vigilar-central.sh >/dev/null 2>&1
set -euo pipefail

SERVICIO="papeleria-central.service"
ARCHIVO_ENV="/etc/papeleriapos-central/central.env"

if [[ -f "${ARCHIVO_ENV}" ]]; then
  # Lee únicamente las claves necesarias sin ejecutar código arbitrario.
  HEALTHCHECKS_URL="$(grep -E '^HEALTHCHECKS_URL=' "${ARCHIVO_ENV}" | head -n1 | cut -d= -f2- || true)"
  CENTRAL_URLS="$(grep -E '^Central__Urls=' "${ARCHIVO_ENV}" | head -n1 | cut -d= -f2- || true)"
else
  HEALTHCHECKS_URL=""
  CENTRAL_URLS=""
fi

if [[ -z "${HEALTHCHECKS_URL}" || "${HEALTHCHECKS_URL}" == *"REEMPLAZA_UUID_DEL_CHECK"* ]]; then
  echo "HEALTHCHECKS_URL no está configurada en ${ARCHIVO_ENV}." >&2
  exit 1
fi

primera_http=""
IFS=';' read -r -a lista <<< "${CENTRAL_URLS}"
for u in "${lista[@]}"; do
  if [[ "${u}" == http://* ]]; then
    primera_http="${u%/}"
    break
  fi
done
URL_SALUD="${primera_http:-http://127.0.0.1:5080}/api/central/estado"

if systemctl is-active --quiet "${SERVICIO}" \
   && curl -sf --max-time 5 "${URL_SALUD}" | grep -q '"modo":"Central"'; then
  curl -fsS --max-time 10 --retry 3 "${HEALTHCHECKS_URL}" >/dev/null
else
  curl -fsS --max-time 10 --retry 3 "${HEALTHCHECKS_URL}/fail" >/dev/null || true
  exit 1
fi
