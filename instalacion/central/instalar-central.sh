#!/usr/bin/env bash
# Instalación inicial (idempotente) del servidor central de Papelería POS en Ubuntu ARM64.
#
# Qué hace:
#   1. Crea el usuario de sistema papeleriapos y las carpetas con permisos restrictivos.
#   2. Instala utilidades básicas (openssl, curl, sqlite3, ufw, unattended-upgrades, tzdata y libicu).
#   3. Configura reglas base de ufw (sin abrir 5080 ni 5443 a internet; SSH y tráfico del central por NetBird).
#   4. Copia /etc/papeleriapos-central/central.env desde la plantilla si aún no existe.
#   5. Genera una CA raíz efímera, firma el certificado TLS (.pfx) para el panel y destruye la llave de la CA.
#   6. Copia el binario del central (si se pasa --paquete).
#   7. Instala guiones operativos en /opt/papeleriapos-central-scripts, /usr/local/bin/papeleria-central-ctl y papeleria-central.service.
#
# Uso:
#   sudo ./instalar-central.sh [--ip-netbird 100.x.y.z] [--paquete /ruta/al/central-linux-arm64] [--omitir-ufw]
#
# Es seguro volver a correrlo: no sobrescribe central.env, central.db ni un certificado existente.
set -euo pipefail

USUARIO="papeleriapos"
GRUPO="papeleriapos"
DIR_APP="/opt/papeleriapos-central"
DIR_SCRIPTS="/opt/papeleriapos-central-scripts"
DIR_DATOS="/var/lib/papeleriapos-central"
DIR_ETC="/etc/papeleriapos-central"
DIR_RESPALDOS="/var/backups/papeleriapos-central"
ARCHIVO_ENV="${DIR_ETC}/central.env"
ARCHIVO_PFX="${DIR_ETC}/central-panel.pfx"
ARCHIVO_CTL="/usr/local/bin/papeleria-central-ctl"
ARCHIVO_UNIDAD="/etc/systemd/system/papeleria-central.service"
DIR_SCRIPT="$(cd "$(dirname "$0")" && pwd)"

IP_NETBIRD=""
RUTA_PAQUETE=""
OMITIR_UFW=false

es_ipv4_valida() {
  local ip="$1"
  [[ "${ip}" =~ ^([0-9]{1,3}\.){3}[0-9]{1,3}$ ]] || return 1
  local IFS='.'
  local -a octetos
  read -r -a octetos <<< "${ip}"
  [[ "${#octetos[@]}" -eq 4 ]] || return 1
  local o
  for o in "${octetos[@]}"; do
    [[ "${o}" =~ ^(0|[1-9][0-9]{0,2})$ ]] || return 1
    (( o >= 0 && o <= 255 )) || return 1
  done
  return 0
}

validar_ip() {
  local ip="$1"
  [[ -n "${ip}" ]] || return 1
  [[ "${ip}" =~ ^[0-9A-Fa-f:.]+$ ]] || return 1
  if es_ipv4_valida "${ip}"; then
    return 0
  fi
  if command -v python3 >/dev/null 2>&1; then
    python3 -c 'import ipaddress, sys
try:
  ipaddress.ip_address(sys.argv[1])
except ValueError:
  sys.exit(1)' "${ip}"
    return $?
  fi
  [[ "${ip}" == *:*:* ]] || return 1
  [[ "${ip}" != *::*::* ]] || return 1
  return 0
}

reemplazar_literal() {
  local archivo="$1" buscar="$2" reemplazo="$3"
  local tmp linea
  tmp="$(mktemp)"
  while IFS= read -r linea || [[ -n "${linea}" ]]; do
    local salida="" resto="${linea}"
    while [[ "${resto}" == *"${buscar}"* ]]; do
      salida+="${resto%%"${buscar}"*}${reemplazo}"
      resto="${resto#*"${buscar}"}"
    done
    printf '%s\n' "${salida}${resto}" >> "${tmp}"
  done < "${archivo}"
  cat "${tmp}" > "${archivo}"
  rm -f "${tmp}"
}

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

if [[ -n "${IP_NETBIRD}" ]] && ! validar_ip "${IP_NETBIRD}"; then
  echo "La dirección --ip-netbird no es una IPv4 o IPv6 válida: ${IP_NETBIRD}" >&2
  exit 2
fi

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

echo "==> 2. Paquetes base, ICU/tzdata y actualizaciones automáticas"
export DEBIAN_FRONTEND=noninteractive
apt-get update -qq
apt-get install -y -qq openssl curl sqlite3 ufw unattended-upgrades tzdata >/dev/null
if ! ldconfig -p | grep -q 'libicuuc\.so'; then
  apt-get install -y -qq libicu-dev >/dev/null
fi
if ! ldconfig -p | grep -q 'libicuuc\.so'; then
  echo "ERROR: No se encontró libicuuc (requerida para cultura es-MX)." >&2
  exit 1
fi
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
    ufw delete allow 22/tcp >/dev/null 2>&1 || true
    echo "    Reglas aplicadas en wt0 (NetBird) y retirada la regla temporal de 22/tcp en ufw."
    echo "    IMPORTANTE: confirma en otra terminal que entras por SSH vía NetBird antes de cerrar el puerto 22 en la Security List de Oracle."
  else
    # Mientras se instala NetBird, permite SSH temporalmente para no quedar fuera.
    ufw allow 22/tcp comment "SSH temporal hasta activar NetBird" >/dev/null
    echo "    AVISO: no se detectó la interfaz wt0 de NetBird; se dejó abierto 22/tcp."
    echo "    Tras instalar NetBird, confirma SSH por NetBird y vuelve a correr este guion para restringir SSH y puertos a wt0."
  fi
  ufw --force enable >/dev/null
else
  echo "    Omitido por --omitir-ufw."
fi

echo "==> 4. Configuración (central.env)"
if [[ ! -f "${ARCHIVO_ENV}" ]]; then
  install -o "${USUARIO}" -g "${GRUPO}" -m 0600 "${DIR_SCRIPT}/central.env.plantilla" "${ARCHIVO_ENV}"
  if [[ -n "${IP_NETBIRD}" ]]; then
    ip_url="${IP_NETBIRD}"
    if [[ "${ip_url}" == *:* ]]; then
      ip_url="[${ip_url}]"
    fi
    reemplazar_literal "${ARCHIVO_ENV}" "REEMPLAZA_IP_NETBIRD" "${ip_url}"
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
  chmod 0700 "${tmp_dir}"
  trap 'rm -rf "${tmp_dir:-}"' EXIT

  cat > "${tmp_dir}/ca.cnf" <<EOF
[req]
default_bits = 2048
prompt = no
default_md = sha256
distinguished_name = dn
x509_extensions = v3_ca

[dn]
CN = PapeleriaPos Central CA

[v3_ca]
subjectKeyIdentifier = hash
authorityKeyIdentifier = keyid:always,issuer
basicConstraints = critical, CA:TRUE, pathlen:0
keyUsage = critical, keyCertSign, cRLSign
EOF

  cat > "${tmp_dir}/leaf.cnf" <<EOF
[req]
default_bits = 2048
prompt = no
default_md = sha256
distinguished_name = dn

[dn]
CN = PapeleriaPos Central
EOF

  cat > "${tmp_dir}/leaf-ext.cnf" <<EOF
[v3_leaf]
subjectKeyIdentifier = hash
authorityKeyIdentifier = keyid,issuer
basicConstraints = critical, CA:FALSE
keyUsage = critical, digitalSignature, keyEncipherment
extendedKeyUsage = serverAuth
subjectAltName = @alt

[alt]
IP.1 = ${ip_san}
EOF

  openssl genrsa -out "${tmp_dir}/ca.key" 2048 >/dev/null 2>&1
  openssl req -x509 -new -nodes -key "${tmp_dir}/ca.key" -sha256 -days 3650 \
    -out "${tmp_dir}/ca.crt" -config "${tmp_dir}/ca.cnf" -extensions v3_ca >/dev/null 2>&1

  openssl genrsa -out "${tmp_dir}/server.key" 2048 >/dev/null 2>&1
  openssl req -new -key "${tmp_dir}/server.key" \
    -out "${tmp_dir}/server.csr" -config "${tmp_dir}/leaf.cnf" >/dev/null 2>&1
  openssl x509 -req -in "${tmp_dir}/server.csr" \
    -CA "${tmp_dir}/ca.crt" -CAkey "${tmp_dir}/ca.key" -CAcreateserial \
    -out "${tmp_dir}/server.crt" -days 825 -sha256 \
    -extfile "${tmp_dir}/leaf-ext.cnf" -extensions v3_leaf >/dev/null 2>&1

  # Destruye de inmediato la llave privada de la CA efímera tras firmar el certificado del servidor.
  rm -f "${tmp_dir}/ca.key" "${tmp_dir}/ca.srl"

  openssl verify -CAfile "${tmp_dir}/ca.crt" "${tmp_dir}/server.crt" >/dev/null

  openssl pkcs12 -export \
    -out "${ARCHIVO_PFX}" \
    -inkey "${tmp_dir}/server.key" \
    -in "${tmp_dir}/server.crt" \
    -passout "pass:${clave_pfx}"

  chown "${USUARIO}:${GRUPO}" "${ARCHIVO_PFX}"
  chmod 0600 "${ARCHIVO_PFX}"
  install -o "${USUARIO}" -g "${GRUPO}" -m 0644 "${tmp_dir}/ca.crt" "${DIR_ETC}/central-panel.crt"

  huella_ca="$(openssl x509 -in "${DIR_ETC}/central-panel.crt" -noout -fingerprint -sha256)"
  rm -rf "${tmp_dir}"
  tmp_dir=""

  if grep -q '^Central__CertificadoClave=REEMPLAZA_CLAVE_DEL_PFX$' "${ARCHIVO_ENV}"; then
    reemplazar_literal "${ARCHIVO_ENV}" "Central__CertificadoClave=REEMPLAZA_CLAVE_DEL_PFX" "Central__CertificadoClave=${clave_pfx}"
  fi
  echo "    Generada CA efímera y certificado TLS para IP ${ip_san} en ${ARCHIVO_PFX} (llave de CA destruida)."
  echo "    Copia ${DIR_ETC}/central-panel.crt (CA raíz) solo a los equipos que abran el panel."
  echo "    Huella SHA-256 de la CA: ${huella_ca}"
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

echo "==> 7. Guiones operativos y unidad systemd"
install -d -o root -g root -m 0755 "${DIR_SCRIPTS}"
install -o root -g root -m 0755 "${DIR_SCRIPT}/actualizar-central.sh" "${DIR_SCRIPTS}/actualizar-central.sh"
install -o root -g root -m 0755 "${DIR_SCRIPT}/restaurar-central.sh" "${DIR_SCRIPTS}/restaurar-central.sh"
install -o root -g root -m 0755 "${DIR_SCRIPT}/vigilar-central.sh" "${DIR_SCRIPTS}/vigilar-central.sh"
install -o root -g root -m 0755 "${DIR_SCRIPT}/papeleria-central-ctl" "${ARCHIVO_CTL}"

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
