#!/usr/bin/env bash
# Instalación inicial (idempotente) del servidor central de Papelería POS en Ubuntu ARM64.
#
# Qué hace:
#   1. Crea el usuario de sistema papeleriapos y las carpetas con permisos restrictivos.
#   2. Instala utilidades básicas (openssl, curl, sqlite3, ufw, unattended-upgrades) y activa parches automáticos.
#   3. Configura reglas base de ufw (sin abrir 5080 ni 5443 a internet; SSH y tráfico del central por NetBird).
#   4. Copia /etc/papeleriapos-central/central.env desde la plantilla si aún no existe.
#   5. Genera un certificado TLS autofirmado (.pfx) si no existe uno propio (cubre la IP de NetBird o 127.0.0.1).
#   6. Instala y habilita la unidad systemd papeleria-central.service.
#
# Uso:
#   sudo ./instalar-central.sh [--ip-netbird 100.x.y.z] [--paquete /ruta/al/central-linux-arm64] [--omitir-ufw]
#
# Es seguro volver a correrlo: no sobrescribe central.env, central.db ni un certificado existente.
set -euo pipefail

USUARIO="papeleriapos"
GRUPO="papeleriapos"
DIR_APP="/opt/papeleriapos-central"
DIR_DATOS="/var/lib/papeleriapos-central"
DIR_ETC="/etc/papeleriapos-central"
DIR_RESPALDOS="/var/backups/papeleriapos-central"
ARCHIVO_ENV="${DIR_ETC}/central.env"
ARCHIVO_PFX="${DIR_ETC}/central-panel.pfx"
ARCHIVO_UNIDAD="/etc/systemd/system/papeleria-central.service"
DIR_SCRIPT="$(cd "$(dirname "$0")" && pwd)"

IP_NETBIRD=""
RUTA_PAQUETE=""
OMITIR_UFW=false

while [[ $# -gt 0 ]]; do
  case "$1" in
    --ip-netbird)
      IP_NETBIRD="${2:?Falta el valor de --ip-netbird}"
      shift 2
      ;;
    --paquete)
      RUTA_PAQUETE="${2:?Falta el valor de --paquete}"
      shift 2
      ;;
    --omitir-ufw)
      OMITIR_UFW=true
      shift
      ;;
    -h|--help)
      sed -n '2,18p' "$0"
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

echo "==> 1. Usuario y carpetas"
if ! id -u "${USUARIO}" >/dev/null 2>&1; then
  useradd --system --no-create-home --shell /usr/sbin/nologin "${USUARIO}"
fi

install -d -o root -g "${GRUPO}" -m 0750 "${DIR_APP}"
install -d -o "${USUARIO}" -g "${GRUPO}" -m 0700 "${DIR_DATOS}"
install -d -o "${USUARIO}" -g "${GRUPO}" -m 0700 "${DIR_ETC}"
install -d -o "${USUARIO}" -g "${GRUPO}" -m 0700 "${DIR_RESPALDOS}"

echo "==> 2. Paquetes base y actualizaciones automáticas"
export DEBIAN_FRONTEND=noninteractive
apt-get update -qq
apt-get install -y -qq openssl curl sqlite3 ufw unattended-upgrades >/dev/null
systemctl enable --now unattended-upgrades >/dev/null 2>&1 || true

echo "==> 3. Cortafuegos base (ufw)"
if [[ "${OMITIR_UFW}" == "false" ]]; then
  ufw default deny incoming >/dev/null
  ufw default allow outgoing >/dev/null
  if ip link show wt0 >/dev/null 2>&1; then
    # Interfaz típica de NetBird (wt0): permite SSH y los puertos del central solo por la red privada.
    ufw allow in on wt0 to any port 22 proto tcp comment "SSH por NetBird" >/dev/null
    ufw allow in on wt0 to any port 5080 proto tcp comment "Central API lotes por NetBird" >/dev/null
    ufw allow in on wt0 to any port 5443 proto tcp comment "Central Panel HTTPS por NetBird" >/dev/null
    echo "    Reglas aplicadas en wt0 (NetBird)."
    echo "    Verifica que tienes acceso SSH por NetBird antes de cerrar el 22 público."
  else
    # Mientras se instala NetBird, permite SSH temporalmente para no quedar fuera.
    ufw allow 22/tcp comment "SSH temporal hasta activar NetBird" >/dev/null
    echo "    AVISO: no se detectó la interfaz wt0 de NetBird; se dejó abierto 22/tcp."
    echo "    Tras instalar NetBird, vuelve a correr este guion para restringir SSH y puertos a wt0."
  fi
  ufw --force enable >/dev/null
else
  echo "    Omitido por --omitir-ufw."
fi

echo "==> 4. Configuración (central.env)"
if [[ ! -f "${ARCHIVO_ENV}" ]]; then
  install -o "${USUARIO}" -g "${GRUPO}" -m 0600 "${DIR_SCRIPT}/central.env.plantilla" "${ARCHIVO_ENV}"
  if [[ -n "${IP_NETBIRD}" ]]; then
    sed -i "s/REEMPLAZA_IP_NETBIRD/${IP_NETBIRD}/g" "${ARCHIVO_ENV}"
  fi
  echo "    Creado ${ARCHIVO_ENV} desde la plantilla."
else
  echo "    ${ARCHIVO_ENV} ya existe; no se modifica."
fi

echo "==> 5. Certificado TLS (.pfx) para el panel"
if [[ ! -f "${ARCHIVO_PFX}" ]]; then
  ip_san="${IP_NETBIRD:-127.0.0.1}"
  clave_pfx="$(openssl rand -base64 24 | tr -d '\n/+=')"
  tmp_dir="$(mktemp -d)"
  trap 'rm -rf "${tmp_dir}"' EXIT

  cat > "${tmp_dir}/openssl.cnf" <<EOF
[req]
default_bits = 2048
prompt = no
default_md = sha256
distinguished_name = dn
x509_extensions = ext

[dn]
CN = PapeleriaPos Central

[ext]
basicConstraints = CA:FALSE
keyUsage = critical, digitalSignature, keyEncipherment
extendedKeyUsage = serverAuth
subjectAltName = @alt

[alt]
IP.1 = ${ip_san}
EOF

  openssl req -x509 -nodes -newkey rsa:2048 -days 825 \
    -keyout "${tmp_dir}/server.key" \
    -out "${tmp_dir}/server.crt" \
    -config "${tmp_dir}/openssl.cnf" >/dev/null 2>&1

  openssl pkcs12 -export \
    -out "${ARCHIVO_PFX}" \
    -inkey "${tmp_dir}/server.key" \
    -in "${tmp_dir}/server.crt" \
    -passout "pass:${clave_pfx}"

  chown "${USUARIO}:${GRUPO}" "${ARCHIVO_PFX}"
  chmod 0600 "${ARCHIVO_PFX}"
  cp "${tmp_dir}/server.crt" "${DIR_ETC}/central-panel.crt"
  chown "${USUARIO}:${GRUPO}" "${DIR_ETC}/central-panel.crt"
  chmod 0644 "${DIR_ETC}/central-panel.crt"

  if grep -q '^Central__CertificadoClave=REEMPLAZA_CLAVE_DEL_PFX$' "${ARCHIVO_ENV}"; then
    sed -i "s|^Central__CertificadoClave=.*|Central__CertificadoClave=${clave_pfx}|" "${ARCHIVO_ENV}"
  fi
  echo "    Generado certificado autofirmado para IP ${ip_san} en ${ARCHIVO_PFX}."
  echo "    Copia ${DIR_ETC}/central-panel.crt solo a los equipos que abran el panel."
else
  echo "    ${ARCHIVO_PFX} ya existe; no se modifica."
fi

echo "==> 6. Binario del central (opcional en primera corrida)"
if [[ -n "${RUTA_PAQUETE}" ]]; then
  if [[ ! -f "${RUTA_PAQUETE}/PapeleriaPos.Servicio" ]]; then
    echo "No se encontró PapeleriaPos.Servicio en ${RUTA_PAQUETE}" >&2
    exit 1
  fi
  cp -a "${RUTA_PAQUETE}/." "${DIR_APP}/"
  chown -R root:"${GRUPO}" "${DIR_APP}"
  chmod 0755 "${DIR_APP}/PapeleriaPos.Servicio"
  echo "    Binario copiado a ${DIR_APP}."
fi

echo "==> 7. Unidad systemd"
install -o root -g root -m 0644 "${DIR_SCRIPT}/papeleria-central.service" "${ARCHIVO_UNIDAD}"
systemctl daemon-reload
systemctl enable papeleria-central.service >/dev/null

echo ""
echo "Listo. Pasos siguientes:"
echo "  1. Revisa y completa ${ARCHIVO_ENV} (especialmente Central__Urls y HEALTHCHECKS_URL)."
if [[ ! -f "${DIR_APP}/PapeleriaPos.Servicio" ]]; then
  echo "  2. Despliega PapeleriaPos-Central-linux-arm64-* en ${DIR_APP} (o usa --paquete)."
fi
echo "  3. Arranca el servicio: sudo systemctl restart papeleria-central.service"
echo "  4. Revisa el estado:    sudo systemctl status papeleria-central.service"
echo "  5. Configura Litestream usando ${DIR_SCRIPT}/litestream.yml.plantilla"
