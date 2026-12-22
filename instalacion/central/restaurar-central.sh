#!/usr/bin/env bash
# Restaura central.db desde un respaldo local o desde Litestream/Backblaze B2,
# verifica su integridad con SQLite antes de arrancar el servicio y conserva la
# base anterior apartada por seguridad.
#
# Uso:
#   sudo ./restaurar-central.sh --archivo /ruta/a/central-respaldo.db
#   sudo ./restaurar-central.sh --litestream [--config /etc/papeleriapos-central/litestream.yml]
set -euo pipefail

SERVICIO="papeleria-central.service"
USUARIO="papeleriapos"
GRUPO="papeleriapos"
DIR_DATOS="/var/lib/papeleriapos-central"
BASE_ACTUAL="${DIR_DATOS}/central.db"
MODO=""
ARCHIVO=""
CONFIG_LITESTREAM="/etc/papeleriapos-central/litestream.yml"

while [[ $# -gt 0 ]]; do
  case "$1" in
    --archivo)
      MODO="archivo"
      ARCHIVO="${2:?Falta la ruta del archivo de respaldo}"
      shift 2
      ;;
    --litestream)
      MODO="litestream"
      shift
      ;;
    --config)
      CONFIG_LITESTREAM="${2:?Falta la ruta de litestream.yml}"
      shift 2
      ;;
    -h|--help)
      sed -n '2,8p' "$0"
      exit 0
      ;;
    *)
      echo "Opción desconocida: $1" >&2
      exit 2
      ;;
  esac
done

if [[ "${EUID}" -ne 0 ]]; then
  echo "Ejecuta este guion con sudo o como root." >&2
  exit 1
fi

if [[ -z "${MODO}" ]]; then
  echo "Indica --archivo <ruta> o --litestream." >&2
  exit 2
fi

TMP_DIR="$(mktemp -d)"
trap 'rm -rf "${TMP_DIR}"' EXIT
BASE_CANDIDATA="${TMP_DIR}/central.db"

if [[ "${MODO}" == "archivo" ]]; then
  if [[ ! -f "${ARCHIVO}" ]]; then
    echo "No existe el archivo ${ARCHIVO}." >&2
    exit 1
  fi
  echo "==> Copiando respaldo local ${ARCHIVO}"
  cp -a "${ARCHIVO}" "${BASE_CANDIDATA}"
else
  if ! command -v litestream >/dev/null 2>&1; then
    echo "No se encontró el binario 'litestream' en PATH." >&2
    exit 1
  fi
  if [[ ! -f "${CONFIG_LITESTREAM}" ]]; then
    echo "No existe ${CONFIG_LITESTREAM}." >&2
    exit 1
  fi
  echo "==> Restaurando desde Litestream/B2 usando ${CONFIG_LITESTREAM}"
  litestream restore -config "${CONFIG_LITESTREAM}" -o "${BASE_CANDIDATA}" "${BASE_ACTUAL}"
fi

echo "==> Verificando integridad de la base restaurada"
integridad="$(sqlite3 "${BASE_CANDIDATA}" 'PRAGMA integrity_check;')"
if [[ "${integridad}" != "ok" ]]; then
  echo "ERROR: la base restaurada NO pasó PRAGMA integrity_check (${integridad}). No se tocó ${BASE_ACTUAL}." >&2
  exit 1
fi
echo "    integrity_check: ok"

echo "==> Deteniendo ${SERVICIO}"
systemctl stop "${SERVICIO}" || true

FECHA="$(date +%Y%m%d-%H%M%S)"
if [[ -f "${BASE_ACTUAL}" ]]; then
  APARTADA="${DIR_DATOS}/central.db.antes-restaurar-${FECHA}"
  mv "${BASE_ACTUAL}" "${APARTADA}"
  rm -f "${BASE_ACTUAL}-wal" "${BASE_ACTUAL}-shm"
  echo "    Base anterior apartada en ${APARTADA}"
fi

echo "==> Instalando base verificada"
install -o "${USUARIO}" -g "${GRUPO}" -m 0600 "${BASE_CANDIDATA}" "${BASE_ACTUAL}"
install -d -o "${USUARIO}" -g "${GRUPO}" -m 0700 "${DIR_DATOS}"

echo "==> Arrancando ${SERVICIO}"
systemctl start "${SERVICIO}"
systemctl --no-pager --full status "${SERVICIO}" || true
echo "Restauración completada."
