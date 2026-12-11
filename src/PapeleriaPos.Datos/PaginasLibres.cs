using System.Data.Common;
using Microsoft.EntityFrameworkCore;

namespace PapeleriaPos.Datos;

/// <summary>
/// Las páginas libres que dejó en la base una versión de antes de <see cref="BaseDeDatos.LoBorradoEnCeros"/> (auditoría 2, A6-14): lo que
/// se borraba o se reemplazaba (las miniaturas de lo impreso, la copia de antes de cada impresión cobrada) seguía en ellas, y pasaba a cada
/// respaldo. Desde ese ajuste, lo que se suelta queda en ceros; lo que ya estaba suelto se pone en ceros una vez con
/// <see cref="PonerEnCeros"/>. Sin VACUUM, que tendría la base tomada mientras reescribe todo el archivo y detendría la venta.
/// </summary>
public static class PaginasLibres
{
    /// <summary>La marca de que ya se pusieron en ceros (en <see cref="Secuencia"/>, que no sube).</summary>
    public const string EnCeros = "limpieza:paginas-libres";

    /// <summary>Una tabla de paso: se llena con ceros hasta ocupar las páginas libres y se quita.</summary>
    public const string Tabla = "__PaginasLibresEnCeros";

    /// <summary>Las páginas de cada escritura: cada una dura poco (aprox. 1 MB), y un cobro que llegue en medio solo espera esa.</summary>
    public const int PorVuelta = 256;

    /// <summary>
    /// Pone en ceros, una sola vez, las páginas libres que ya había: las ocupa con una tabla de paso llena de ceros, de
    /// <see cref="PorVuelta"/> en <see cref="PorVuelta"/>, y la quita con <see cref="BaseDeDatos.LoBorradoEnCeros"/>, que deja en ceros cada
    /// página que suelta. Se escribe dos veces lo que había libre, una sola vez en la vida de la base. El archivo crece a lo más unas páginas.
    /// Si se corta a la mitad, la siguiente vez sigue donde se quedó. Regresa cuántas páginas puso en ceros.
    /// </summary>
    public static long PonerEnCeros(PosDbContext db)
    {
        if (db.Secuencias.AsNoTracking().Any(s => s.Nombre == EnCeros))
            return 0;
        db.Database.OpenConnection();
        try
        {
            var conexion = db.Database.GetDbConnection();
            // Lo que cabe en cada página de desbordamiento: la página menos los 4 bytes del número de la siguiente. Si SQLite apartara bytes al
            // final de cada página (no con este SQLite), cada vuelta ocuparía una página de más: el archivo crecería un poco, nada más.
            var porPagina = Escalar(conexion, "PRAGMA page_size") - 4;
            Ejecutar(conexion, $"CREATE TABLE IF NOT EXISTS \"{Tabla}\" (\"Ceros\" BLOB NOT NULL);");
            long puestas = 0;
            // Cada vuelta ocupa al menos una página; el tope solo evita una vuelta sin fin si otro suelta páginas a la par (esas ya van en ceros).
            var vueltas = Escalar(conexion, "PRAGMA freelist_count") / PorVuelta + 64;
            for (long libres; (libres = Escalar(conexion, "PRAGMA freelist_count")) > 0 && vueltas-- > 0;)
            {
                var paginas = Math.Min(libres, PorVuelta);
                using var comando = conexion.CreateCommand();
                comando.CommandText = $"INSERT INTO \"{Tabla}\" (\"Ceros\") VALUES (zeroblob($bytes));";
                var bytes = comando.CreateParameter();
                bytes.ParameterName = "$bytes";
                bytes.Value = paginas * porPagina;
                comando.Parameters.Add(bytes);
                comando.ExecuteNonQuery();
                puestas += paginas;
            }
            // Se sueltan con lo borrado en ceros (la conexión ya lo trae): así cada página queda en ceros completa. Ocuparla no basta: la última
            // de cada vuelta solo se llena en parte y el resto de la página conserva lo de antes.
            // De un renglón a la vez, como al llenarla: cada escritura es corta.
            Ejecutar(conexion, BaseDeDatos.LoBorradoEnCeros);
            while (Ejecutar(conexion, $"DELETE FROM \"{Tabla}\" WHERE rowid = (SELECT min(rowid) FROM \"{Tabla}\");") > 0)
            {
            }
            Ejecutar(conexion, $"DROP TABLE IF EXISTS \"{Tabla}\";");
            db.Secuencias.Add(new Secuencia { Nombre = EnCeros, Valor = puestas });
            db.SaveChanges();
            return puestas;
        }
        finally
        {
            db.Database.CloseConnection();
        }
    }

    private static long Escalar(DbConnection conexion, string sql)
    {
        using var comando = conexion.CreateCommand();
        comando.CommandText = sql;
        return Convert.ToInt64(comando.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
    }

    private static int Ejecutar(DbConnection conexion, string sql)
    {
        using var comando = conexion.CreateCommand();
        comando.CommandText = sql;
        return comando.ExecuteNonQuery();
    }
}
