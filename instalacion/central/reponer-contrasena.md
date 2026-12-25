# Reponer una contraseña del panel del central

El panel no tiene «olvidé mi contraseña» por correo. Todas las cuentas se administran desde la consola del servidor central con el verbo `central-cuenta`.

> **Requisito:** acceso SSH por NetBird al servidor central con permisos `sudo`.

## Forma corta para invocar `central-cuenta`

```bash
alias cc='sudo -u papeleriapos /usr/local/bin/papeleria-central-ctl central-cuenta'
```

> `/usr/local/bin/papeleria-central-ctl` (instalado por `instalar-central.sh`) lee `/etc/papeleriapos-central/central.env` directamente como `papeleriapos`, respeta comillas/espacios y evita exponer secretos en `/proc/<pid>/cmdline`.

## Pasos para reponer una contraseña olvidada

1. **Ver las cuentas existentes** (si no recuerdas el nombre exacto):
   ```bash
   cc
   ```
2. **Emitir una contraseña de un solo uso** (la anterior deja de servir de inmediato):
   ```bash
   cc --reiniciar <nombre>
   ```
   - La consola muestra la contraseña temporal **una sola vez**.
   - Vence en **72 horas** y solo sirve para que la persona elija su contraseña propia (mínimo 10 caracteres).
3. **Opcional: cerrar cualquier sesión abierta** de esa cuenta:
   ```bash
   cc --cerrar-sesion <nombre>
   ```
4. **Entrega la contraseña temporal** a la persona por un canal privado. Al entrar en `https://<IP_NETBIRD>:5443/entrar`, el panel la llevará a `/contrasena` para definir la suya (lo cual cierra las demás sesiones activas).

## Otros comandos útiles de `central-cuenta`

| Qué necesitas | Comando |
|---|---|
| Crear una cuenta nueva (permisos en «No») | `cc --crear <nombre>` |
| Dar o quitar acceso a una sucursal | `cc --permiso <nombre> --sucursal <id o nombre> --ver puede\|no` |
| Dar o quitar acceso a costos y ganancia | `cc --permiso <nombre> --sucursal <id o nombre> --costos puede\|no` |
| Apagar una cuenta (bloquea el acceso) | `cc --apagar <nombre>` |
| Encender una cuenta apagada | `cc --encender <nombre>` |
| Ver el rastro de entradas (últimos 90 días) | `cc --rastro [<nombre>]` |

> Si alguien pierde o le roban un celular: corre `cc --apagar <nombre>`, `cc --cerrar-sesion <nombre>` y quita el aparato de NetBird.
