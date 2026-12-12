using PapeleriaPos.Datos;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Turnos;

namespace PapeleriaPos.Pruebas.Datos;

public sealed class RespaldosTests : IDisposable
{
    private readonly string _carpeta = Path.Combine(Path.GetTempPath(), $"pos-respaldos-{Guid.NewGuid():N}");

    public void Dispose() => ArchivosDePrueba.BorrarCarpeta(_carpeta);

    /// <summary>
    /// Una copia como las deja el servicio: escrita el día de su nombre, a la hora de su etiqueta (la del día, a las 8). La limpieza ordena
    /// por la hora en que se escribió cada una (revisión del #326).
    /// </summary>
    private string Copia(string nombre, int bytes = 0)
    {
        Directory.CreateDirectory(_carpeta);
        var ruta = Path.Combine(_carpeta, nombre);
        File.WriteAllBytes(ruta, new byte[bytes]);
        var partes = System.Text.RegularExpressions.Regex.Match(nombre, @"^pos-(\d{4})-(\d{2})-(\d{2})(?:-.*-(\d{2})(\d{2}))?\.db$");
        var hora = partes.Groups[4].Success ? int.Parse(partes.Groups[4].Value) : 8;
        var minuto = partes.Groups[5].Success ? int.Parse(partes.Groups[5].Value) : 0;
        File.SetLastWriteTimeUtc(ruta, new DateTime(int.Parse(partes.Groups[1].Value), int.Parse(partes.Groups[2].Value), int.Parse(partes.Groups[3].Value),
            hora, minuto, 0, DateTimeKind.Utc));
        return ruta;
    }

    private string[] Quedan() => Directory.GetFiles(_carpeta).Select(a => Path.GetFileName(a)!).Order(StringComparer.Ordinal).ToArray();

    [Fact]
    public async Task La_copia_es_una_base_completa_que_se_puede_abrir()
    {
        Directory.CreateDirectory(_carpeta);
        var original = $"Data Source={Path.Combine(_carpeta, "pos.db")};Pooling=False";
        await using (var db = new PosDbContext(BaseDeDatos.Opciones(original)))
        {
            await BaseDeDatos.PrepararAsync(db);
            db.Sucursales.Add(new PapeleriaPos.Nucleo.Catalogo.Sucursal { Clave = "M", Nombre = "Matriz" });
            await db.SaveChangesAsync();
        }

        var ruta = Respaldos.Hacer(original, Path.Combine(_carpeta, "respaldos"), new DateTime(2026, 10, 4, 21, 30, 0), "z-2130");

        Assert.EndsWith("pos-2026-10-04-z-2130.db", ruta);
        Assert.False(File.Exists(ruta + ".tmp"));
        await using var copia = new PosDbContext(BaseDeDatos.Opciones($"Data Source={ruta};Pooling=False"));
        Assert.Equal("Matriz", copia.Sucursales.Single().Nombre);
    }

    [Fact]
    public void Se_quedan_los_ultimos_30_dias()
    {
        Directory.CreateDirectory(_carpeta);
        foreach (var nombre in new[] { "pos-2026-09-03.db", "pos-2026-09-04.db", "pos-2026-09-05-z-2100.db", "pos-2026-10-01.db", "pos-2026-10-02.db", "pos-2026-10-03.db", "pos-2026-10-04.db" })
            Copia(nombre);
        File.WriteAllText(Path.Combine(_carpeta, "otro.db"), "");

        var borradas = Respaldos.Limpiar(_carpeta, new DateOnly(2026, 10, 4), dias: 30);

        Assert.Equal(2, borradas);
        Assert.Equal(["otro.db", "pos-2026-09-05-z-2100.db", "pos-2026-10-01.db", "pos-2026-10-02.db", "pos-2026-10-03.db", "pos-2026-10-04.db"],
            Directory.GetFiles(_carpeta).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        Assert.True(Respaldos.HayDelDia(_carpeta, new DateOnly(2026, 10, 4)));
        Assert.False(Respaldos.HayDelDia(_carpeta, new DateOnly(2026, 9, 5)));
    }

    /// <summary>Auditoría del 2026-11-04: con la fecha de la PC adelantada (la pila del reloj), la limpieza borraría todos los respaldos buenos.</summary>
    [Fact]
    public void Con_la_fecha_adelantada_se_quedan_los_cinco_mas_recientes()
    {
        Directory.CreateDirectory(_carpeta);
        foreach (var dia in Enumerable.Range(1, 7))
            Copia($"pos-2026-10-0{dia}.db");

        var borradas = Respaldos.Limpiar(_carpeta, new DateOnly(2027, 10, 4), dias: 30);

        Assert.Equal(2, borradas);
        Assert.Equal(["pos-2026-10-03.db", "pos-2026-10-04.db", "pos-2026-10-05.db", "pos-2026-10-06.db", "pos-2026-10-07.db"],
            Directory.GetFiles(_carpeta).Select(Path.GetFileName).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void El_respaldo_de_antes_de_migrar_tiene_su_tipo()
    {
        Assert.Equal(TipoRespaldo.AntesDeMigrar, Respaldos.TipoDe("pos-2026-12-03-antes-de-migrar-093015.db"));
        Assert.Equal(TipoRespaldo.AntesDeMigrar, Respaldos.TipoDe("pos-2026-12-03-antes-de-migrar-093015-2.db"));
        Assert.Equal("Antes de actualizar", RespaldoGuardadoDto.Nombre(TipoRespaldo.AntesDeMigrar));
        Assert.Equal(TipoRespaldo.Otro, Respaldos.TipoDe("pos-2026-12-03-antes-de-migrar.db"));
    }

    /// <summary>
    /// Auditoría 2, A12-09 a: con la diaria y una por cada corte Z se juntaban unas 150 copias completas en 30 días. De hace más de siete
    /// días se queda una por día: la última que se escribió (la del último corte).
    /// </summary>
    [Fact]
    public void Despues_de_siete_dias_se_queda_una_por_dia()
    {
        var hoy = new DateOnly(2026, 10, 30);
        for (var dia = new DateOnly(2026, 10, 1); dia <= hoy; dia = dia.AddDays(1))
        {
            foreach (var etiqueta in new[] { "", "-z-1500", "-z-2100" })
                Copia($"pos-{dia:yyyy-MM-dd}{etiqueta}.db");
        }

        var borradas = Respaldos.Limpiar(_carpeta, hoy, dias: 30);

        var quedan = Quedan();
        // Los últimos siete días, completos; del 1 al 23, solo la del corte de la noche.
        Assert.Equal(21, quedan.Count(n => string.CompareOrdinal(n, "pos-2026-10-24") >= 0));
        Assert.Equal(Enumerable.Range(1, 23).Select(d => $"pos-2026-10-{d:00}-z-2100.db"), quedan.Where(n => string.CompareOrdinal(n, "pos-2026-10-24") < 0));
        Assert.Equal(90 - 44, borradas);
    }

    /// <summary>
    /// Revisión del #326 (B4): bajo el tope, primero se van las de más de una por día (de la más vieja a la más nueva) y solo después días
    /// enteros. Antes se iban primero los días más viejos, con la última semana todavía con todas sus copias.
    /// </summary>
    [Fact]
    public void Bajo_el_tope_primero_se_van_las_de_mas_de_una_por_dia_y_despues_dias_enteros()
    {
        var hoy = new DateOnly(2026, 10, 30);
        for (var dia = new DateOnly(2026, 10, 17); dia <= hoy; dia = dia.AddDays(1))
        {
            foreach (var etiqueta in new[] { "", "-z-1500", "-z-2100" })
                Copia($"pos-{dia:yyyy-MM-dd}{etiqueta}.db", 100);
        }

        // De los 7 días viejos, una cada uno (7); de los últimos 7, las 21: 28 copias. Caben 20.
        var limpieza = Respaldos.Podar(_carpeta, hoy, dias: 30, tope: 2000);

        var quedan = Quedan();
        Assert.Equal(20, quedan.Length);
        // No se fue ningún día entero: todos siguen con al menos la de la noche.
        Assert.All(Enumerable.Range(17, 14), dia => Assert.Contains($"pos-2026-10-{dia}-z-2100.db", quedan));
        // Las de más se fueron de la más vieja a la más nueva; hoy, completo.
        Assert.Contains("pos-2026-10-30.db", quedan);
        Assert.DoesNotContain("pos-2026-10-24.db", quedan);
        Assert.Equal(8, limpieza.PorElTope);
        Assert.Equal(new DateOnly(2026, 10, 17), limpieza.DesdeCuando);

        // Con un tope más chico, ya sin copias de más, se van los días más viejos.
        limpieza = Respaldos.Podar(_carpeta, hoy, dias: 30, tope: 1000);

        Assert.Equal(10, Quedan().Length);
        Assert.DoesNotContain("pos-2026-10-17-z-2100.db", Quedan());
        Assert.True(limpieza.DesdeCuando > new DateOnly(2026, 10, 17));
    }

    /// <summary>
    /// Revisión del #326 (B5): con el reloj de la PC atrasado (la pila), la copia nueva tiene el nombre y la hora más viejos de la carpeta.
    /// Con la carpeta en el tope, se iba en la misma limpieza que la siguió. La recién hecha nunca se borra.
    /// </summary>
    [Fact]
    public void La_recien_hecha_nunca_se_borra_aunque_el_reloj_este_atrasado()
    {
        foreach (var dia in Enumerable.Range(20, 10))
            Copia($"pos-2026-10-{dia}.db", 100);
        // El reloj se fue a enero: «hoy» es el 1 de enero y la copia nueva es de ese día.
        var nueva = Copia("pos-2026-01-01-ahora-1200.db", 100);

        Respaldos.Podar(_carpeta, new DateOnly(2026, 1, 1), dias: 30, tope: 500, recienHecha: nueva);

        Assert.True(File.Exists(nueva));
        // Las cinco más recientes por hora, y la nueva: el tope no se alcanza, pero no se borra lo que no se debe.
        Assert.Equal(["pos-2026-01-01-ahora-1200.db", "pos-2026-10-25.db", "pos-2026-10-26.db", "pos-2026-10-27.db", "pos-2026-10-28.db", "pos-2026-10-29.db"], Quedan());
    }

    /// <summary>Con el tope, se van las más viejas hasta que quepan; las cinco más recientes se quedan siempre.</summary>
    [Fact]
    public void Con_el_tope_se_van_las_mas_viejas_y_se_quedan_las_cinco_mas_recientes()
    {
        foreach (var dia in Enumerable.Range(21, 10))
            Copia($"pos-2026-10-{dia}.db", 1000);

        Assert.Equal(3, Respaldos.Podar(_carpeta, new DateOnly(2026, 10, 30), dias: 30, tope: 7500).Borradas);
        Assert.Equal(Enumerable.Range(24, 7).Select(d => $"pos-2026-10-{d}.db"), Quedan());

        Assert.Equal(2, Respaldos.Podar(_carpeta, new DateOnly(2026, 10, 30), dias: 30, tope: 10).Borradas);
        Assert.Equal(Enumerable.Range(26, 5).Select(d => $"pos-2026-10-{d}.db"), Quedan());
    }

    /// <summary>
    /// Revisión del #329 (5): la limpieza cuenta los días enteros que se lleva el tope. Quitar una copia de más de un día que sigue teniendo
    /// otra no es perder un día.
    /// </summary>
    [Fact]
    public void El_tope_cuenta_los_dias_enteros_que_se_lleva()
    {
        Copia("pos-2026-10-24-z-0900.db", 1000);
        Copia("pos-2026-10-24-z-2100.db", 1000);
        foreach (var dia in Enumerable.Range(25, 5))
            Copia($"pos-2026-10-{dia}.db", 1000);

        var unaDeMas = Respaldos.Podar(_carpeta, new DateOnly(2026, 10, 30), dias: 30, tope: 6000);
        Assert.Equal((1, 1, 0), (unaDeMas.Borradas, unaDeMas.PorElTope, unaDeMas.DiasPorElTope));

        var unDia = Respaldos.Podar(_carpeta, new DateOnly(2026, 10, 30), dias: 30, tope: 5000);
        Assert.Equal((1, 1, 1), (unDia.Borradas, unDia.PorElTope, unDia.DiasPorElTope));
        Assert.Equal(new DateOnly(2026, 10, 25), unDia.DesdeCuando);
    }

    /// <summary>
    /// Revisión del #329 (12): varios respaldos seguidos con el reloj atrasado (todos con nombre de hace más de los días de historia): cada
    /// limpieza se queda con los más recientes, y nunca sin ninguno.
    /// </summary>
    [Fact]
    public void Varios_respaldos_seguidos_con_el_reloj_atrasado_se_quedan_los_mas_recientes()
    {
        var hoy = new DateOnly(2026, 12, 3);
        foreach (var vez in Enumerable.Range(10, 8))
        {
            var nueva = Copia($"pos-2026-10-01-ahora-{vez:00}00.db", 100);
            Respaldos.Podar(_carpeta, hoy, dias: 30, recienHecha: nueva);
            Assert.True(File.Exists(nueva));
        }

        Assert.Equal(Enumerable.Range(13, 5).Select(vez => $"pos-2026-10-01-ahora-{vez:00}00.db"), Quedan());
    }

    /// <summary>
    /// Revisión del #329 (12): al poner el nombre bueno se reintenta un momento (un antivirus o el programa de la nube con el archivo abierto).
    /// Aquí, donde va el respaldo hay una carpeta que se quita al segundo.
    /// </summary>
    [Fact]
    public async Task El_nombre_bueno_se_reintenta_un_momento()
    {
        Directory.CreateDirectory(_carpeta);
        var temporal = Path.Combine(_carpeta, "pos-2026-12-03.db.tmp");
        var destino = Path.Combine(_carpeta, "pos-2026-12-03.db");
        File.WriteAllText(temporal, "respaldo");
        Directory.CreateDirectory(destino);
        var quitar = Task.Run(async () =>
        {
            await Task.Delay(TimeSpan.FromSeconds(1.2));
            Directory.Delete(destino);
        });

        Respaldos.Renombrar(temporal, destino);
        await quitar;

        Assert.Equal("respaldo", File.ReadAllText(destino));
        Assert.False(File.Exists(temporal));
    }

    /// <summary>
    /// Una copia que falla (aquí, el origen no es una base) no deja su temporal (revisión del PR #133): con el nombre por minuto de
    /// «Respaldar ahora» nadie lo volvía a borrar.
    /// </summary>
    [Fact]
    public void Una_copia_que_falla_no_deja_su_temporal()
    {
        Directory.CreateDirectory(_carpeta);
        var origen = Path.Combine(_carpeta, "no-es-base.sqlite");
        File.WriteAllBytes(origen, Enumerable.Repeat((byte)0x42, 8192).ToArray());
        var respaldos = Path.Combine(_carpeta, "respaldos");

        Assert.ThrowsAny<Microsoft.Data.Sqlite.SqliteException>(() =>
            Respaldos.Hacer($"Data Source={origen};Pooling=False", respaldos, new DateTime(2026, 10, 22, 15, 30, 0), "ahora-1530"));

        Assert.Empty(Directory.GetFiles(respaldos));
    }

    /// <summary>La limpieza también corre cuando la copia de hoy falla: con todos viejos, los más recientes se quedan.</summary>
    [Fact]
    public void Si_todos_son_viejos_se_quedan_los_mas_recientes()
    {
        Directory.CreateDirectory(_carpeta);
        foreach (var nombre in new[] { "pos-2020-01-01.db", "pos-2020-01-07-z-2100.db", "pos-2020-01-02.db", "pos-2020-01-03.db", "pos-2020-01-04.db", "pos-2020-01-05.db", "pos-2020-01-06.db" })
            Copia(nombre);

        Assert.Equal(2, Respaldos.Limpiar(_carpeta, new DateOnly(2026, 10, 4), dias: 30));

        Assert.Equal(["pos-2020-01-03.db", "pos-2020-01-04.db", "pos-2020-01-05.db", "pos-2020-01-06.db", "pos-2020-01-07-z-2100.db"],
            Directory.GetFiles(_carpeta).Select(Path.GetFileName).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// Los temporales que se quedaron de otro día (una copia que se cortó: un apagón a media copia) los borra la limpieza; el de
    /// hoy no, por si se está escribiendo.
    /// </summary>
    [Fact]
    public void La_limpieza_borra_los_temporales_que_se_quedaron_de_otro_dia()
    {
        Directory.CreateDirectory(_carpeta);
        foreach (var nombre in new[] { "pos-2026-10-20-ahora-1530.db.tmp", "pos-2026-10-20-ahora-1530.db.tmp-journal", "pos-2026-10-21.db.tmp",
                     "pos-2026-10-22-ahora-0910.db.tmp", "pos-2026-10-21.db" })
            File.WriteAllText(Path.Combine(_carpeta, nombre), "");

        Assert.Equal(0, Respaldos.Limpiar(_carpeta, new DateOnly(2026, 10, 22), dias: 30));

        Assert.Equal(["pos-2026-10-21.db", "pos-2026-10-22-ahora-0910.db.tmp"], Directory.GetFiles(_carpeta).Select(Path.GetFileName).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void La_ultima_copia_es_la_mas_reciente_aunque_sea_de_un_corte()
    {
        Assert.Null(Respaldos.Ultima(_carpeta));
        Directory.CreateDirectory(_carpeta);
        foreach (var (nombre, hora) in new[] { ("pos-2026-10-11.db", 9), ("pos-2026-10-11-z-2105.db", 21), ("pos-2026-10-12.db", 8), ("otro.db", 23) })
        {
            var ruta = Path.Combine(_carpeta, nombre);
            File.WriteAllText(ruta, "");
            File.SetLastWriteTimeUtc(ruta, new DateTime(2026, 10, nombre.Contains("10-12") ? 12 : 11, hora, 0, 0, DateTimeKind.Utc));
        }

        Assert.Equal("pos-2026-10-12.db", Path.GetFileName(Respaldos.Ultima(_carpeta)));
    }

    [Fact]
    public void La_llave_de_la_caja_solo_se_guarda_como_huella()
    {
        var caja = new Caja { Nombre = "Caja 2", Serie = "B" };

        var llave = caja.DarDeAlta("PC-CAJA2", new DateTime(2026, 10, 4, 18, 0, 0, DateTimeKind.Utc), TipoEquipo.Caja);
        var huella = caja.LlaveHuella;
        var otra = caja.DarDeAlta("PC-NUEVA", new DateTime(2026, 10, 5, 18, 0, 0, DateTimeKind.Utc), TipoEquipo.Caja);

        Assert.Equal(LlaveCaja.Huella(llave, TipoEquipo.Caja), huella);
        Assert.DoesNotContain(llave, huella!);
        Assert.NotEqual(llave, otra);
        Assert.Equal("PC-NUEVA", caja.Equipo);
        caja.QuitarEquipo();
        Assert.False(caja.TieneEquipo);
        Assert.Null(caja.Equipo);
    }

    // ── Cuarta revisión del #329: poner un respaldo con el nombre de otro ──

    private (string Temporal, string Destino) DosDelMismoNombre()
    {
        Directory.CreateDirectory(_carpeta);
        var destino = Path.Combine(_carpeta, "pos-2026-12-03-z-2100.db");
        File.WriteAllText(destino, "el de antes");
        var temporal = destino + ".tmp";
        File.WriteAllText(temporal, "el nuevo");
        return (temporal, destino);
    }

    /// <summary>
    /// Revisión del #329, cuarta vuelta (1): el reemplazo de siempre va primero, de una vez. Antes, cada respaldo con el nombre de otro apartaba
    /// el de antes y luego ponía el nuevo, y un corte en medio dejaba sin ninguno con el nombre bueno.
    /// </summary>
    [Fact]
    public void Poner_reemplaza_de_una_vez_sin_apartar()
    {
        var (temporal, destino) = DosDelMismoNombre();
        var movidas = new List<(string De, string A)>();

        Respaldos.Poner(temporal, destino, (de, a, encima) =>
        {
            movidas.Add((de, a));
            File.Move(de, a, encima);
        });

        Assert.Equal([(temporal, destino)], movidas);
        Assert.Equal("el nuevo", File.ReadAllText(destino));
        Assert.Equal([Path.GetFileName(destino)], Quedan());
    }

    /// <summary>Revisión del #329, cuarta vuelta (1): si no se deja reemplazar (en Windows, abierto por la copia), se aparta el de antes y se pone el nuevo.</summary>
    [Fact]
    public void Si_no_se_deja_reemplazar_se_aparta_el_de_antes_y_se_pone_el_nuevo()
    {
        var (temporal, destino) = DosDelMismoNombre();
        var primera = true;

        Respaldos.Poner(temporal, destino, (de, a, encima) =>
        {
            if (primera && de == temporal)
            {
                primera = false;
                throw new IOException("Lo tiene abierto la copia a la segunda carpeta.");
            }
            File.Move(de, a, encima);
        });

        Assert.Equal("el nuevo", File.ReadAllText(destino));
        Assert.Equal([Path.GetFileName(destino)], Quedan());
    }

    /// <summary>Revisión del #329, cuarta vuelta (1): si después de apartarlo el nuevo no se puede poner, el de antes regresa a su nombre.</summary>
    [Fact]
    public void Si_el_nuevo_no_se_puede_poner_el_de_antes_regresa_a_su_nombre()
    {
        var (temporal, destino) = DosDelMismoNombre();

        Assert.Throws<IOException>(() => Respaldos.Poner(temporal, destino, (de, a, encima) =>
        {
            if (de == temporal)
                throw new IOException("Ocupado.");
            File.Move(de, a, encima);
        }));

        Assert.Equal("el de antes", File.ReadAllText(destino));
        Assert.DoesNotContain(Quedan(), nombre => nombre.Contains("apartado", StringComparison.Ordinal));
    }

    /// <summary>
    /// Revisión del #329, cuarta vuelta (1): si tampoco puede regresar, el de antes se queda apartado (nunca se lista ni se restaura así) y la
    /// siguiente revisión (al arrancar, cada hora, en cada limpieza) lo regresa a su nombre.
    /// </summary>
    [Fact]
    public void Si_tampoco_regresa_lo_recupera_la_siguiente_revision()
    {
        var (temporal, destino) = DosDelMismoNombre();

        Assert.Throws<IOException>(() => Respaldos.Poner(temporal, destino, (de, a, encima) =>
        {
            if (de == temporal || de.Contains("apartado", StringComparison.Ordinal))
                throw new IOException("Ocupado.");
            File.Move(de, a, encima);
        }));
        Assert.False(File.Exists(destino));
        Assert.Empty(Respaldos.Listar(_carpeta));

        Assert.Equal(1, Respaldos.RecuperarApartados(_carpeta));

        Assert.Equal("el de antes", File.ReadAllText(destino));
    }

    /// <summary>
    /// Revisión del #329, cuarta vuelta (1): un corte entre apartar el de antes y poner el nuevo deja el apartado sin su nombre. La limpieza de
    /// temporales lo borraba al día siguiente; ahora primero le regresa su nombre.
    /// </summary>
    [Fact]
    public void Un_apartado_sin_su_nombre_no_lo_borra_la_limpieza_y_vuelve_a_su_nombre()
    {
        Directory.CreateDirectory(_carpeta);
        var destino = Path.Combine(_carpeta, "pos-2026-10-24-z-2100.db");
        File.WriteAllText(destino + ".tmp-apartado-0123456789abcdef", "el de antes");
        // Y el de otro que sí tiene su nombre: ese apartado es el viejo, y se va como cualquier temporal de otro día.
        File.WriteAllText(Path.Combine(_carpeta, "pos-2026-10-25.db"), "el bueno");
        File.WriteAllText(Path.Combine(_carpeta, "pos-2026-10-25.db.tmp-apartado-fedcba9876543210"), "el viejo");

        Respaldos.Podar(_carpeta, new DateOnly(2026, 10, 30), dias: 30);

        Assert.Equal("el de antes", File.ReadAllText(destino));
        Assert.Equal(["pos-2026-10-24-z-2100.db", "pos-2026-10-25.db"], Quedan());
    }
}
