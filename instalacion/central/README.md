# Instalación del servidor central (Oracle Cloud Always Free PAYG)

Guía paso a paso para levantar el servidor central de Papelería POS en **Oracle Cloud Always Free en modo Pay-As-You-Go (PAYG)** (`mx-queretaro-1`, ARM64 `VM.Standard.A1.Flex`), siguiendo [servidor-remoto.md](../../docs/servidor-remoto.md) y [central-panel.md](../../docs/propuestas/central-panel.md).

> **Seguridad:** los archivos de esta carpeta usan solo marcadores de posición. Nunca subas IPs reales, contraseñas, certificados `.pfx`, llaves B2 ni UUIDs de Healthchecks.io al repositorio.

## Contenido

| Archivo | Para qué sirve |
|---|---|
| `instalar-central.sh` | Instalación inicial idempotente en Ubuntu ARM64 |
| `papeleria-central-ctl` | Envoltorio seguro (`/usr/local/bin/papeleria-central-ctl`) para correr verbos de consola como `papeleriapos` |
| `central.env.plantilla` | Plantilla de variables de entorno (`/etc/papeleriapos-central/central.env`) |
| `papeleria-central.service` | Unidad `systemd` endurecida |
| `actualizar-central.sh` | Actualización con respaldo de `central.db`, verificación y rollback |
| `litestream.yml.plantilla` | Plantilla de réplica continua de `central.db` → Backblaze B2 |
| `vigilar-central.sh` | Latido hacia Healthchecks.io previa revisión de salud local |
| `restaurar-central.sh` | Restauración desde respaldo local o Litestream/B2 con `PRAGMA integrity_check` |
| `hoja-administracion.md` | Hoja de 1 página para operar el central |
| `reponer-contrasena.md` | Hoja de 1 página para reponer contraseñas del panel con `central-cuenta` |

## 1. Crear cuenta en Oracle Cloud y alerta obligatoria

1. Crea tu cuenta en Oracle Cloud eligiendo como región principal **`mx-queretaro-1` (Querétaro)**.
2. Pasa la cuenta a **Pay-As-You-Go (PAYG)** con tarjeta física internacional (evita el apagado por inactividad; dentro de los límites Always Free el costo es **$0 MXN/mes**).
3. **Obligatorio antes de crear la VM:** en *Billing & Cost Management → Budgets*, crea una alerta de presupuesto en **$1 USD** con tu correo para detectar de inmediato cualquier recurso pagado por error.
4. Crea una instancia **`VM.Standard.A1.Flex`** (ARM64) con:
   - Imagen: **Ubuntu LTS** (22.04 o 24.04 ARM64).
   - Forma dentro del pool gratis: p. ej. 2 OCPUs y 4–8 GB de RAM, disco de arranque de 50–100 GB.
   - Si aparece **`Out of host capacity`** en `mx-queretaro-1`, reintenta en otro horario o con 2 OCPUs / 4 GB. Si persiste, el plan B documentado es Vultr CDMX.
5. En la *Security List* de Oracle **no abras** los puertos `5080` ni `5443` a `0.0.0.0/0`. Solo SSH temporal durante la instalación inicial; después todo pasa por NetBird.

## 2. Servicios externos gratuitos ($0/mes)

1. **NetBird:** instala NetBird en la VM y en la laptop/celular de administración, e incorpora los equipos a tu red privada. Anota la IP de NetBird de la VM (rango `100.x.y.z`).
2. **Backblaze B2:** crea un bucket privado (≤10 GB gratis), con **llave de aplicación sin permiso de borrado** y bloqueo de objetos de 14–30 días.
3. **Healthchecks.io:** crea un check (p. ej. periodo 5 min, gracia 10 min) con aviso por correo y guarda su URL de ping (`https://hc-ping.com/...`).

## 3. Instalar el central y desplegar el binario

1. Descarga el artefacto `PapeleriaPos-Central-linux-arm64-1.0.<corrida>` desde GitHub Actions (*Instalador de prueba* → trabajo `central-linux`) y súbelo a la VM.
   - La hoja de estilos del panel (`panel.css`) va **incrustada dentro del ensamblado** (`PapeleriaPos.Servicio.dll`), por lo que quitar `wwwroot` en el paquete no afecta al panel.
2. En la VM, ejecuta:
   ```bash
   sudo ./instalar-central.sh --ip-netbird <IP_NETBIRD> --paquete /ruta/al/central-linux-arm64
   ```
   El guion instala `tzdata` y `libicu`, copia los guiones operativos a `/opt/papeleriapos-central-scripts` y deja `/usr/local/bin/papeleria-central-ctl` listo para los verbos de consola.
3. Si instalaste NetBird después de la primera corrida, **primero confirma en otra terminal que entras por SSH vía NetBird**; luego vuelve a correr `sudo ./instalar-central.sh` para que `ufw` restrinja SSH, `5080` y `5443` a la interfaz `wt0` y retire la regla temporal `22/tcp`, y por último cierra el puerto `22` público en la *Security List* de Oracle.
4. Edita `/etc/papeleriapos-central/central.env` y completa:
   - `Central__Urls=http://<IP_NETBIRD>:5080;https://<IP_NETBIRD>:5443`
   - `HEALTHCHECKS_URL=https://hc-ping.com/<UUID>`
   - Mantén `Central__Panel=false` hasta que el certificado TLS esté instalado en los equipos autorizados; cuando lo enciendas (`true`), el central exige al menos una dirección `https://` y no arranca si falta.
5. Arranca y comprueba:
   ```bash
   sudo systemctl restart papeleria-central.service
   curl -sf http://<IP_NETBIRD>:5080/api/central/estado
   ```
6. Configura **Litestream** copiando `litestream.yml.plantilla` a `/etc/papeleriapos-central/litestream.yml` (0600) con tus credenciales B2 en `/etc/papeleriapos-central/litestream.env` (0600).
7. Programa `vigilar-central.sh` en el `crontab` de `root` (`sudo crontab -e`) cada 5 minutos:
   ```cron
   */5 * * * * /opt/papeleriapos-central-scripts/vigilar-central.sh >/dev/null 2>&1
   ```

## 4. Verificar el panel y ensayar recuperación

1. `instalar-central.sh` genera una **CA raíz efímera** (`/etc/papeleriapos-central/central-panel.crt`, `CA:TRUE`), firma con ella el certificado del servidor (`central-panel.pfx`) y destruye de inmediato la llave privada de la CA. Con `Central__Panel=true`, instala `central-panel.crt` en los equipos autorizados (almacén de CA raíz de confianza) verificando la huella SHA-256 impresa por el instalador.
2. Crea una cuenta de prueba con `central-cuenta --crear <nombre>` (ver [reponer-contrasena.md](reponer-contrasena.md)).
3. Abre `https://<IP_NETBIRD>:5443/entrar` desde NetBird y verifica que `/entrar` y `/` responden por HTTPS. Confirma también que por `http://<IP_NETBIRD>:5080/entrar` responde `404`.
4. **Ensayo de restauración (con datos ficticios):** ejecuta `/opt/papeleriapos-central-scripts/restaurar-central.sh --litestream` o `--archivo <respaldo>` en la VM de ensayo y confirma que `PRAGMA integrity_check` devuelve `ok` y el servicio levanta limpio.
