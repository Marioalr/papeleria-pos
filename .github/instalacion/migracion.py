"""La migración pendiente de la prueba juntos de la migración con su respaldo y actualizar.ps1 (.github/workflows/instalacion.yml, trabajo
migracion-y-actualizar).

    python migracion.py quitar-ultima <pos.db>    quita de la historia de EF Core la última migración que tiene la base, sin deshacerla

Así la versión nueva la tiene pendiente y la vuelve a correr encima de lo que ya hizo: falla (una columna o una tabla que ya está), como una
migración que falla de verdad. Es un error de la migración misma (no uno pasajero): cuenta para «me rindo».
"""
import sqlite3
import sys


def main() -> int:
    que, ruta = sys.argv[1], sys.argv[2]
    if que != "quitar-ultima":
        print(f"No se que es {que}")
        return 2
    conexion = sqlite3.connect(ruta, timeout=30)
    try:
        fila = conexion.execute(
            'SELECT "MigrationId" FROM "__EFMigrationsHistory" ORDER BY "MigrationId" DESC LIMIT 1').fetchone()
        if not fila:
            print(f"La base {ruta} no tiene migraciones")
            return 1
        conexion.execute('DELETE FROM "__EFMigrationsHistory" WHERE "MigrationId" = ?', (fila[0],))
        conexion.commit()
        print(f"Quitada de la historia de {ruta}: {fila[0]} (queda pendiente, con lo que hizo todavia en la base)")
        return 0
    finally:
        conexion.close()


if __name__ == "__main__":
    sys.exit(main())
