# Hoja de administración del servidor central

Referencia rápida de 1 página para operar el central en Oracle Cloud (Ubuntu ARM64).

> Para ejecutar comandos de consola del central (`central-*`), usa `/usr/local/bin/papeleria-central-ctl` (instalado por `instalar-central.sh`), que lee `/etc/papeleriapos-central/central.env` como el usuario `papeleriapos` sin exponer secretos en la línea de órdenes:
> ```bash
> sudo -u papeleriapos /usr/local/bin/papeleria-central-ctl <verbo>
> ```

## Operación diaria

| Tarea | Comando |
|---|---|
| Ver estado | `sudo systemctl status papeleria-central.service` |
| Arrancar | `sudo systemctl start papeleria-central.service` |
| Detener | `sudo systemctl stop papeleria-central.service` |
| Reiniciar | `sudo systemctl restart papeleria-central.service` |
| Ver registros recientes | `sudo journalctl -u papeleria-central.service -n 100 --no-pager` |
| Seguir registros en vivo | `sudo journalctl -u papeleria-central.service -f` |
| Comprobar salud (HTTP local/NetBird) | `curl -sf http://<IP_NETBIRD>:5080/api/central/estado` |

## Verbos de consola del central

| Verbo | Qué hace |
|---|---|
| `central-codigo` | Genera código de un solo uso para enlazar una sucursal |
| `central-codigo --reenlazar <sucursal>` | Cambia la llave de una sucursal ya enlazada |
| `central-avisos` | Muestra el estado de cada sucursal y los últimos 50 avisos |
| `central-apartadas` | Lista (o borra a mano con confirmación) réplicas apartadas |
| `central-cuadre` | Resumen de cuadre por sucursal (sin importes) |
| `central-cuenta` | Lista cuentas, permisos por sucursal y estado de contraseña |

## Actualizar y respaldar

- **Actualizar versión:** descarga `PapeleriaPos-Central-linux-arm64-*` y corre:
  ```bash
  sudo /opt/papeleriapos-central-scripts/actualizar-central.sh /ruta/al/central-linux-arm64
  ```
  El guion respalda `central.db`, verifica `PRAGMA integrity_check`, intercambia el binario y revierte solo si `/api/central/estado` no responde.
- **Respaldo continuo:** Litestream replica `central.db` a Backblaze B2 según `/etc/papeleriapos-central/litestream.yml`.
- **Restaurar:**
  ```bash
  sudo /opt/papeleriapos-central-scripts/restaurar-central.sh --litestream
  # o desde un respaldo local:
  sudo /opt/papeleriapos-central-scripts/restaurar-central.sh --archivo /var/backups/papeleriapos-central/central-YYYYMMDD-HHMMSS.db
  ```

## Si el central se cae

1. **Las tiendas siguen vendiendo normal:** ninguna venta pasa por el central. Cada sucursal guarda sus cambios en su bandeja y los sube cuando el central vuelva.
2. Revisa `sudo systemctl status papeleria-central.service` y `sudo journalctl -u papeleria-central.service -n 80`.
3. Comprueba que NetBird esté arriba (`netbird status`) y que `/var/lib/papeleriapos-central` tenga espacio en disco (`df -h`) y permisos `0700` del usuario `papeleriapos`.
4. Si no levanta tras una actualización, `actualizar-central.sh` revierte solo; si el problema persiste en `central.db`, usa `restaurar-central.sh`.
5. Si la VM completa falló o Oracle la cerró, levanta una VM nueva (Oracle o Vultr CDMX), corre `instalar-central.sh` y restaura desde Backblaze B2 con `restaurar-central.sh --litestream`.
