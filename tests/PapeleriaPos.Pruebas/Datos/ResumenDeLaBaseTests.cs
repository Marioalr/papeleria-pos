using System.Diagnostics;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Conventions;
using PapeleriaPos.Datos;
using PapeleriaPos.Datos.Central;
using PapeleriaPos.Herramientas;
using PapeleriaPos.Herramientas.Ficticios;
using PapeleriaPos.Herramientas.Importacion;
using PapeleriaPos.Impresiones;
using PapeleriaPos.Nucleo.Catalogo;
using PapeleriaPos.Nucleo.Central;
using PapeleriaPos.Nucleo.Turnos;
using PapeleriaPos.Nucleo.Usuarios;
using PapeleriaPos.Nucleo.Ventas;
using Xunit.Abstractions;

namespace PapeleriaPos.Pruebas.Datos;

/// <summary>
/// El resumen de una base para el cuadre (docs/propuestas/central-cuadre.md, paso 6a): qué tablas y columnas entran sale del modelo; el
/// orden de las filas no cambia la suma y cambiar, quitar o agregar una fila sí; lo que no sube no cuenta; los tramos reparten las
/// filas de una tabla; todo sale de una sola lectura que no detiene a quien escribe; y la tienda y una réplica llenada con lotes de
/// verdad dan lo mismo. Al final, la medición con el año ficticio. Sin datos reales: todo es inventado o del generador.
/// </summary>
public sealed class ResumenDeLaBaseTests(ITestOutputHelper salida) : IAsyncLifetime
{
    private BaseEnMemoria _base = null!;
    private readonly CatalogoMinimo _catalogo = new();

    public async Task InitializeAsync()
    {
        _base = await BaseEnMemoria.CrearAsync();
        await using var db = _base.Contexto();
        _catalogo.Agregar(db);
        await IdentidadDeLaInstalacion.FijarAsync(db, _catalogo.Matriz.Id);
        // Un valor de cada tipo que guarda SQLite: bytes (una foto), un real (el factor de una impresora), enteros, textos y nulos.
        Variado(db, _catalogo.Matriz.Id, _catalogo.Azul.Id);
        db.Sinonimos.AddRange(new Sinonimo { Palabra = "boligrafo", Equivale = "pluma" }, new Sinonimo { Palabra = "lapicero", Equivale = "pluma" },
            new Sinonimo { Palabra = "libreta", Equivale = "cuaderno" });
        await db.SaveChangesAsync();
    }

    public async Task DisposeAsync() => await _base.DisposeAsync();

    /// <summary>Un cajero con PIN, una caja con su llave, una impresora con un real y una foto con bytes.</summary>
    private static void Variado(PosDbContext db, Guid sucursal, Guid variante)
    {
        var cajero = new Usuario { Nombre = "Cajero de prueba", NombreUsuario = "cajero-cuadre", Rol = Rol.Cajero, SucursalId = sucursal };
        cajero.EstablecerPin("1111");
        db.Usuarios.Add(cajero);
        var caja = new Caja { SucursalId = sucursal, Nombre = "Caja del cuadre", Serie = "Q" };
        caja.DarDeAlta("equipo-de-prueba", new DateTime(2026, 12, 1, 15, 0, 0, DateTimeKind.Utc), TipoEquipo.Caja);
        db.Cajas.Add(caja);
        db.Add(new Impresora { SucursalId = sucursal, Numero = 9, Nombre = "Impresora de prueba", FactorCotizacion = 1.25 });
        db.FotosProducto.Add(new FotoProducto { VarianteId = variante, Datos = [0xFF, 0xD8, 0xFF, 0x00, 0x01], Huella = "00aa11bb22cc33dd", Ancho = 1, Alto = 1 });
    }

    private async Task<LecturaDelCuadre> LeerAsync(params string[] conTramos)
    {
        await using var db = _base.Contexto();
        return (await ResumenDeLaBase.DeLaTiendaAsync(db, conTramos))!;
    }

    private async Task SqlAsync(string sql)
    {
        await using var db = _base.Contexto();
        await db.Database.ExecuteSqlRawAsync(sql);
    }

    private static TablaDelResumen Tabla(LecturaDelCuadre lectura, string nombre) => lectura.Tablas.Single(t => t.Tabla == nombre);

    /// <summary>Las tablas que no coinciden entre dos lecturas: por sus filas o por su suma.</summary>
    private static List<string> Distintas(LecturaDelCuadre una, LecturaDelCuadre otra)
    {
        Assert.Equal(una.Tablas.Select(t => t.Tabla), otra.Tablas.Select(t => t.Tabla));
        return una.Tablas.Zip(otra.Tablas).Where(par => (par.First.Filas, par.First.Suma) != (par.Second.Filas, par.Second.Suma))
            .Select(par => par.First.Tabla).ToList();
    }

    /// <summary>Una lectura completa como texto: de quién es, su instante y cada tabla con sus columnas, sus filas y su suma.</summary>
    private static string Texto(LecturaDelCuadre lectura) => JsonSerializer.Serialize(lectura, ContratoDelCuadre.Json);

    /// <summary>Un Guid como lo guarda la base.</summary>
    private static string Id(Guid id) => id.ToString().ToUpperInvariant();

    [Fact]
    public async Task Las_tablas_y_sus_columnas_salen_del_modelo()
    {
        await using var db = _base.Contexto();
        var delModelo = db.Model.GetEntityTypes().Where(e => LoQueSubeAlCentral.Viaja(e.ClrType)).ToDictionary(e => e.GetTableName()!, StringComparer.Ordinal);

        // Cada entidad que viaja, y solo esas, por nombre: una tabla nueva entra sola.
        Assert.Equal(LoQueSubeAlCentral.Viajan.Count, ResumenDeLaBase.Tablas.Count);
        Assert.Equal(delModelo.Keys.Order(StringComparer.Ordinal), ResumenDeLaBase.Tablas.Select(t => t.Nombre));
        foreach (var tabla in ResumenDeLaBase.Tablas)
        {
            var entidad = delModelo[tabla.Nombre];
            // La llave, en el orden del modelo (el de PorSubir.Llave).
            Assert.Equal(entidad.FindPrimaryKey()!.Properties.Select(p => p.GetColumnName()), tabla.Llave);
            // Las columnas, por nombre: la llave y lo que sube.
            Assert.Equal(tabla.Columnas.Order(StringComparer.Ordinal), tabla.Columnas);
            Assert.All(tabla.Llave, c => Assert.Contains(c, tabla.Columnas));
            foreach (var propiedad in entidad.GetProperties())
            {
                var entra = tabla.Llave.Contains(propiedad.GetColumnName()) || LoQueSubeAlCentral.Sube(entidad.ClrType, propiedad.Name);
                Assert.True(entra == tabla.Columnas.Contains(propiedad.GetColumnName()), $"{tabla.Nombre}.{propiedad.GetColumnName()}");
            }
        }
        // Lo que nunca sube no entra: ni el PIN, ni la llave de la caja, ni la miniatura.
        Assert.DoesNotContain("PinHash", ResumenDeLaBase.Tablas.Single(t => t.Nombre == "Usuarios").Columnas);
        Assert.DoesNotContain("LlaveHuella", ResumenDeLaBase.Tablas.Single(t => t.Nombre == "Cajas").Columnas);
        Assert.DoesNotContain("Miniatura", ResumenDeLaBase.Tablas.Single(t => t.Nombre == "TrabajosImpresion").Columnas);

        // La lectura trae cada una, en ese orden y con esas columnas; las vacías, con cero filas y la suma en ceros.
        var lectura = await LeerAsync();
        Assert.Equal(ResumenDeLaBase.Tablas.Select(t => (t.Nombre, string.Join(",", t.Columnas))),
            lectura.Tablas.Select(t => (t.Tabla, string.Join(",", t.Columnas))));
        Assert.Equal((0L, SumaDelCuadre.Cero), (Tabla(lectura, "Ventas").Filas, Tabla(lectura, "Ventas").Suma));
        Assert.Equal(3, Tabla(lectura, "Sinonimos").Filas);
        Assert.Empty(lectura.Tramos);
        Assert.Equal((_catalogo.Matriz.Id, 0L, CentralDePrueba.Estructura), (lectura.Sucursal, lectura.Hasta, lectura.Estructura));
    }

    [Fact]
    public void Una_tabla_que_comparten_dos_tipos_que_viajan_se_dice_por_su_nombre()
    {
        // Hoy ninguna tabla que sube la comparten dos tipos. Si un día pasa (una jerarquía en una sola tabla, o una tabla partida
        // entre dos tipos), el cuadre no la resume a medias ni truena sin decir por qué: dice cuál tabla y cuáles tipos.
        var modelo = new ModelBuilder(SqliteConventionSetBuilder.Build());
        modelo.Entity<Sinonimo>().ToTable("Compartida");
        modelo.Entity<Marca>().ToTable("Compartida");
        modelo.Entity<Departamento>();

        var error = Assert.Throws<InvalidOperationException>(() => ResumenDeLaBase.DeUnModelo(modelo.FinalizeModel()));

        Assert.StartsWith("El cuadre no puede resumir la tabla «Compartida»: la comparten 2 tipos del modelo que viajan (Marca, Sinonimo)",
            error.Message, StringComparison.Ordinal);

        // Con cada tipo en su tabla, salen las tres, por nombre.
        var bien = new ModelBuilder(SqliteConventionSetBuilder.Build());
        bien.Entity<Sinonimo>();
        bien.Entity<Marca>();
        bien.Entity<Departamento>();
        Assert.Equal(["Departamento", "Marca", "Sinonimo"], ResumenDeLaBase.DeUnModelo(bien.FinalizeModel()).Select(t => t.Nombre));
    }

    [Fact]
    public async Task La_suma_de_una_tabla_es_la_de_las_huellas_de_sus_filas()
    {
        // Las mismas filas, leídas aparte con SQL y pasadas por la forma fija: la suma de la tabla es la suma de esas huellas.
        var tabla = ResumenDeLaBase.Tablas.Single(t => t.Nombre == "Sinonimos");
        var esperada = SumaDelCuadre.Cero;
        await using (var db = _base.Contexto())
        {
            var conexion = (SqliteConnection)db.Database.GetDbConnection();
            await using var leer = conexion.CreateCommand();
            leer.CommandText = "SELECT \"Activo\", \"Equivale\", \"Id\", \"ModificadoUtc\", \"Palabra\", \"Version\" FROM \"Sinonimos\"";
            await using var lector = await leer.ExecuteReaderAsync();
            while (await lector.ReadAsync())
                esperada += FormaFija.HuellaDe(Enumerable.Range(0, lector.FieldCount).Select(i => ValorDeFila.DeSqlite(lector.GetValue(i))));
        }

        Assert.Equal(["Activo", "Equivale", "Id", "ModificadoUtc", "Palabra", "Version"], tabla.Columnas);
        Assert.Equal(esperada, Tabla(await LeerAsync(), "Sinonimos").Suma);
        Assert.NotEqual(SumaDelCuadre.Cero, esperada);
    }

    [Fact]
    public async Task El_orden_de_las_filas_no_cambia_la_suma()
    {
        async Task<List<string>> ComoEstanGuardadasAsync()
        {
            await using var db = _base.Contexto();
            return await db.Database.SqlQueryRaw<string>("SELECT \"Palabra\" AS \"Value\" FROM \"Sinonimos\" ORDER BY rowid").ToListAsync();
        }
        var antes = await LeerAsync("Sinonimos");
        var guardadas = await ComoEstanGuardadasAsync();
        Assert.Equal(3, guardadas.Count);

        // Las mismas filas, guardadas al revés de como estaban. Cómo estaban no se sabe de antemano: EF las guarda por su Id, que es
        // al azar; por eso se voltea el orden que tengan, sea cual sea.
        await SqlAsync("CREATE TEMP TABLE \"Copia\" AS SELECT * FROM \"Sinonimos\" ORDER BY rowid; DELETE FROM \"Sinonimos\"; "
            + "INSERT INTO \"Sinonimos\" SELECT * FROM \"Copia\" ORDER BY rowid DESC; DROP TABLE \"Copia\";");

        Assert.Equal(Enumerable.Reverse(guardadas), await ComoEstanGuardadasAsync());
        Assert.Equal(Texto(antes), Texto(await LeerAsync("Sinonimos")));
    }

    [Fact]
    public async Task Cambiar_quitar_o_agregar_una_fila_cambia_la_suma_aunque_el_conteo_quede_igual()
    {
        var antes = await LeerAsync();

        // Cambiar un valor: las mismas filas, otra suma. Y solo en esa tabla.
        await SqlAsync("UPDATE \"Sinonimos\" SET \"Equivale\" = 'boli' WHERE \"Palabra\" = 'boligrafo'");
        var cambiada = await LeerAsync();
        Assert.Equal(["Sinonimos"], Distintas(antes, cambiada));
        Assert.Equal(Tabla(antes, "Sinonimos").Filas, Tabla(cambiada, "Sinonimos").Filas);

        // Dejarlo como estaba regresa la suma: no guarda memoria de lo que pasó, solo dice cómo está.
        await SqlAsync("UPDATE \"Sinonimos\" SET \"Equivale\" = 'pluma' WHERE \"Palabra\" = 'boligrafo'");
        Assert.Empty(Distintas(antes, await LeerAsync()));

        // Quitar una y agregar otra: el conteo queda igual y la suma no.
        await SqlAsync("DELETE FROM \"Sinonimos\" WHERE \"Palabra\" = 'libreta'");
        var conUnaMenos = await LeerAsync();
        Assert.Equal(2, Tabla(conUnaMenos, "Sinonimos").Filas);
        Assert.NotEqual(Tabla(antes, "Sinonimos").Suma, Tabla(conUnaMenos, "Sinonimos").Suma);
        await using (var db = _base.Contexto())
        {
            db.Sinonimos.Add(new Sinonimo { Palabra = "cuadernillo", Equivale = "cuaderno" });
            await db.SaveChangesAsync();
        }
        var conOtra = await LeerAsync();
        Assert.Equal(3, Tabla(conOtra, "Sinonimos").Filas);
        Assert.Equal(["Sinonimos"], Distintas(antes, conOtra));
        Assert.NotEqual(Tabla(conUnaMenos, "Sinonimos").Suma, Tabla(conOtra, "Sinonimos").Suma);

        // Un nulo no es un texto vacío: la suma ve cada valor como lo guarda la base.
        var conNulo = await LeerAsync();
        await SqlAsync("UPDATE \"Impresoras\" SET \"Host\" = '' WHERE \"Host\" IS NULL");
        Assert.Equal(["Impresoras"], Distintas(conNulo, await LeerAsync()));
    }

    [Fact]
    public async Task Una_columna_que_no_sube_no_cambia_la_suma()
    {
        var antes = await LeerAsync();
        Assert.Equal(1, Tabla(antes, "Usuarios").Filas);
        Assert.Equal(1, Tabla(antes, "Cajas").Filas);

        // El PIN, sus intentos y la llave de la caja se quedan en la tienda: en la réplica van vacíos y aun así cuadra.
        await SqlAsync("UPDATE \"Usuarios\" SET \"PinHash\" = '', \"IntentosFallidos\" = 3; UPDATE \"Cajas\" SET \"LlaveHuella\" = NULL;");
        Assert.Equal(Texto(antes), Texto(await LeerAsync()));

        // Lo que sí sube, sí cuenta.
        await SqlAsync("UPDATE \"Usuarios\" SET \"Nombre\" = 'Otro nombre'; UPDATE \"Cajas\" SET \"Nombre\" = 'Otra caja';");
        Assert.Equal(["Cajas", "Usuarios"], Distintas(antes, await LeerAsync()));
    }

    [Fact]
    public async Task Los_tramos_reparten_las_filas_de_una_tabla_y_suman_lo_mismo()
    {
        var marcada = new Sinonimo { Palabra = "la-marcada", Equivale = "pluma" };
        await using (var db = _base.Contexto())
        {
            db.Sinonimos.Add(marcada);
            db.Sinonimos.AddRange(Enumerable.Range(0, 700).Select(i => new Sinonimo { Palabra = $"palabra-{i}", Equivale = "pluma" }));
            await db.SaveChangesAsync();
        }

        // Un nombre que no es de una tabla que sube (o que no es de ninguna) no hace nada: no llega a ninguna consulta.
        var lectura = await LeerAsync("Sinonimos", "Secuencias", "Sinonimos\"; DROP TABLE \"Sinonimos");
        var tramos = Assert.Single(lectura.Tramos);
        Assert.Equal("Sinonimos", tramos.Tabla);
        Assert.Equal(ContratoDelCuadre.Tramos, tramos.Tramos.Count);
        var tabla = Tabla(lectura, "Sinonimos");
        Assert.Equal(704, tabla.Filas);
        Assert.Equal(tabla.Filas, tramos.Tramos.Sum(t => t.Filas));
        Assert.Equal(tabla.Suma, tramos.Tramos.Aggregate(SumaDelCuadre.Cero, (suma, t) => suma + t.Suma));
        // Con 704 filas hay de todo: tramos con varias filas y, de los vacíos, la suma en ceros.
        Assert.Contains(tramos.Tramos, t => t.Filas > 1);
        Assert.All(tramos.Tramos.Where(t => t.Filas == 0), t => Assert.Equal(SumaDelCuadre.Cero, t.Suma));
        // Pedir tramos no cambia el resumen.
        Assert.Equal(Texto(await LeerAsync()), Texto(lectura with { Tramos = [] }));

        // Una fila cae en el tramo de su llave, y cambiarla cambia ese tramo y ningún otro.
        var suTramo = FormaFija.TramoDe([ValorDeFila.Texto(Id(marcada.Id))]);
        await SqlAsync($"UPDATE \"Sinonimos\" SET \"Equivale\" = 'otra' WHERE \"Id\" = '{Id(marcada.Id)}'");
        var despues = Assert.Single((await LeerAsync("Sinonimos")).Tramos).Tramos;
        var cambiados = Enumerable.Range(0, ContratoDelCuadre.Tramos).Where(i => tramos.Tramos[i] != despues[i]).ToList();
        Assert.Equal([suTramo], cambiados);
        Assert.Equal(tramos.Tramos[suTramo].Filas, despues[suTramo].Filas);

        // Quitarla deja ese tramo con una fila menos; lo demás, igual.
        await SqlAsync($"DELETE FROM \"Sinonimos\" WHERE \"Id\" = '{Id(marcada.Id)}'");
        var sinElla = Assert.Single((await LeerAsync("Sinonimos")).Tramos).Tramos;
        Assert.Equal([suTramo], Enumerable.Range(0, ContratoDelCuadre.Tramos).Where(i => tramos.Tramos[i] != sinElla[i]));
        Assert.Equal(tramos.Tramos[suTramo].Filas - 1, sinElla[suTramo].Filas);
    }

    [Fact]
    public async Task Una_llave_de_dos_columnas_cae_en_su_tramo()
    {
        // Existencias tiene la llave (SucursalId, VarianteId): el tramo sale de las dos, en ese orden.
        await SqlAsync($"INSERT INTO \"Existencias\" (\"SucursalId\", \"VarianteId\", \"Cantidad\", \"CostoCentavos\", \"Version\") "
            + $"VALUES ('{Id(_catalogo.Matriz.Id)}', '{Id(_catalogo.Azul.Id)}', 5000, 250, 1)");
        Assert.Equal(["SucursalId", "VarianteId"], ResumenDeLaBase.Tablas.Single(t => t.Nombre == "Existencias").Llave);

        var tramos = Assert.Single((await LeerAsync("Existencias")).Tramos).Tramos;

        var suTramo = FormaFija.TramoDe([ValorDeFila.Texto(Id(_catalogo.Matriz.Id)), ValorDeFila.Texto(Id(_catalogo.Azul.Id))]);
        Assert.Equal([suTramo], Enumerable.Range(0, ContratoDelCuadre.Tramos).Where(i => tramos[i].Filas > 0));
    }

    [Fact]
    public async Task Sin_sucursal_o_con_algo_por_subir_no_hay_resumen()
    {
        // Una base que todavía no dice de qué sucursal es.
        await using (var sinSucursal = await BaseEnMemoria.CrearAsync())
        await using (var db = sinSucursal.Contexto())
            Assert.Null(await ResumenDeLaBase.DeLaTiendaAsync(db));

        await using var central = await CentralDePrueba.CrearAsync();
        Guid epoca;
        await using (var db = _base.Contexto())
        {
            await central.EnlazarAsync(_catalogo.Matriz.Id);
            await BandejaDelCentral.EncenderAsync(db);
            (epoca, _) = await BandejaDelCentral.EmpezarSubidaCompletaAsync(db);
            // Todo marcado y nada confirmado: primero se sube.
            Assert.Null(await ResumenDeLaBase.DeLaTiendaAsync(db));
            // A media subida tampoco.
            var primero = (await LotesDeLaTienda.ArmarAsync(db, filas: 3))!;
            var respuesta = Assert.IsType<RespuestaDelLote>((await central.RecibirAsync(_catalogo.Matriz.Id, primero)).Respuesta);
            await LotesDeLaTienda.AlConfirmarAsync(db, primero.Epoca, respuesta.Hasta);
            Assert.Null(await ResumenDeLaBase.DeLaTiendaAsync(db));
            await central.SubirLoMarcadoAsync(db);
        }

        // Al día: el resumen lleva su época y el cambio hasta donde confirmó el central, que es donde va la réplica.
        var alDia = await LeerAsync();
        Assert.Equal((epoca, await central.HastaAsync(_catalogo.Matriz.Id)), (alDia.Epoca, alDia.Hasta));
        Assert.True(alDia.Hasta > 0);

        // Una fila cambia: hay algo por subir y no hay resumen hasta que suba. Leer el resumen no marca nada.
        await SqlAsync("UPDATE \"Sinonimos\" SET \"Equivale\" = 'boli' WHERE \"Palabra\" = 'boligrafo'");
        await using (var db = _base.Contexto())
        {
            Assert.Null(await ResumenDeLaBase.DeLaTiendaAsync(db));
            Assert.Equal(1, await db.PorSubir.CountAsync());
            await central.SubirLoMarcadoAsync(db);
            Assert.Equal(0, await db.PorSubir.CountAsync());
        }
        var despues = await LeerAsync();
        Assert.True(despues.Hasta > alDia.Hasta);
        Assert.Equal(["Sinonimos"], Distintas(alDia, despues));
        await using (var db = _base.Contexto())
            Assert.Equal(0, await db.PorSubir.CountAsync());
    }

    [Fact]
    public async Task Lo_que_se_escribe_a_media_lectura_no_entra_y_no_espera()
    {
        // Una base en un archivo, como la de la tienda: dos conexiones a la vez.
        var ruta = Path.Combine(Path.GetTempPath(), $"pos-cuadre-{Guid.NewGuid():N}.db");
        PosDbContext Base() => new(BaseDeDatos.Opciones(ArchivosDePrueba.Cadena(ruta)));
        try
        {
            var catalogo = new CatalogoMinimo();
            await using (var db = Base())
            {
                await BaseDeDatos.PrepararAsync(db);
                catalogo.Agregar(db);
                await IdentidadDeLaInstalacion.FijarAsync(db, catalogo.Matriz.Id);
                db.Sinonimos.Add(new Sinonimo { Palabra = "boligrafo", Equivale = "pluma" });
                await db.SaveChangesAsync();
            }

            // Después de leer la primera tabla, otra conexión guarda una fila en una tabla que todavía no se lee.
            var primera = ResumenDeLaBase.Tablas[0].Nombre;
            Assert.True(string.CompareOrdinal(primera, "Sinonimos") < 0);
            var escritas = 0;
            (string? Nombre, int Id, ThreadPriority Prioridad) hilo = default;
            LecturaDelCuadre lectura;
            await using (var db = Base())
                lectura = (await ResumenDeLaBase.DeLaTiendaAsync(db, alLeerTabla: tabla =>
                {
                    hilo = (Thread.CurrentThread.Name, Environment.CurrentManagedThreadId, Thread.CurrentThread.Priority);
                    if (tabla != primera)
                        return;
                    using var otra = Base();
                    otra.Sinonimos.Add(new Sinonimo { Palabra = "lapicero", Equivale = "pluma" });
                    escritas += otra.SaveChanges();
                }))!;

            // Se guardó sin esperar a que terminara la lectura (si la lectura tuviera el candado, aquí habría fallado por ocupada)…
            Assert.Equal(1, escritas);
            // …y no entró: la lectura ve la base como estaba al empezar.
            Assert.Equal(1, Tabla(lectura, "Sinonimos").Filas);
            // El cálculo corrió en su propio hilo, de prioridad baja, no en el de quien lo pidió.
            Assert.Equal(("Cuadre", ThreadPriority.BelowNormal), (hilo.Nombre, hilo.Prioridad));
            Assert.NotEqual(Environment.CurrentManagedThreadId, hilo.Id);
            await using (var db = Base())
                Assert.Equal(2, Tabla((await ResumenDeLaBase.DeLaTiendaAsync(db))!, "Sinonimos").Filas);
        }
        finally
        {
            ArchivosDePrueba.BorrarBase(ruta);
        }
    }

    [Fact]
    public async Task Una_lectura_que_se_cancela_o_falla_lo_dice_y_suelta_la_base()
    {
        using var cancelar = new CancellationTokenSource();
        await using (var db = _base.Contexto())
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                ResumenDeLaBase.DeLaTiendaAsync(db, ct: cancelar.Token, alLeerTabla: _ => cancelar.Cancel()));
        await using (var db = _base.Contexto())
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                ResumenDeLaBase.DeLaTiendaAsync(db, alLeerTabla: _ => throw new InvalidOperationException("a media lectura")));

        // La lectura se soltó: se puede escribir y volver a leer.
        await SqlAsync("UPDATE \"Sinonimos\" SET \"Equivale\" = 'boli' WHERE \"Palabra\" = 'boligrafo'");
        Assert.Equal(3, Tabla(await LeerAsync(), "Sinonimos").Filas);
    }

    private static async Task<LecturaDelCuadre> DeLaReplicaAsync(CentralDePrueba central, Guid sucursal, params string[] conTramos)
    {
        await using var replica = await central.Replicas.AbrirAsync(sucursal, CancellationToken.None);
        return await ResumenDeLaBase.DeLaReplicaAsync(replica, conTramos);
    }

    [Fact]
    public async Task La_tienda_y_su_replica_llenada_con_lotes_dan_el_mismo_resumen()
    {
        // Una papelería ficticia con un mes de historial, sus usuarios y su caja, más un valor de cada tipo.
        await using var tienda = await BaseEnMemoria.CrearAsync();
        await using var central = await CentralDePrueba.CrearAsync();
        Guid sucursal;
        await using (var db = tienda.Contexto())
        {
            await GuardadoLote.GuardarAsync(GeneradorFicticios.Generar(new OpcionesFicticios { Dias = 30 }), db);
            await PreparacionCaja.PrepararAsync(db);
            sucursal = await IdentidadDeLaInstalacion.SucursalRequeridaAsync(db);
            Variado(db, sucursal, await db.Variantes.Select(v => v.Id).FirstAsync());
            db.Sinonimos.AddRange(Enumerable.Range(0, 300).Select(i => new Sinonimo { Palabra = $"palabra-{i}", Equivale = "pluma" }));
            await db.SaveChangesAsync();

            await central.EnlazarAsync(sucursal);
            await BandejaDelCentral.EncenderAsync(db);
            await BandejaDelCentral.EmpezarSubidaCompletaAsync(db);
            Assert.True(await central.SubirLoMarcadoAsync(db) > 1);
        }
        async Task<LecturaDelCuadre> DeLaTiendaAsync(params string[] conTramos)
        {
            await using var db = tienda.Contexto();
            return (await ResumenDeLaBase.DeLaTiendaAsync(db, conTramos))!;
        }

        // Iguales campo por campo: la sucursal, la época, el cambio, la estructura y las filas y la suma de cada tabla que sube.
        var enLaTienda = await DeLaTiendaAsync("Sinonimos");
        var enElCentral = await DeLaReplicaAsync(central, sucursal, "Sinonimos");
        Assert.Empty(Distintas(enLaTienda, enElCentral));
        Assert.Equal(Texto(enLaTienda), Texto(enElCentral));
        // Y no por vacías: hay filas de las cinco clases de valor (el factor de la impresora es un real; la foto, bytes).
        var conFilas = enLaTienda.Tablas.Where(t => t.Filas > 0).Select(t => t.Tabla).ToList();
        Assert.Superset(new HashSet<string> { "Variantes", "Precios", "Existencias", "VentasHistoricas", "VentasHistoricasLineas", "Usuarios",
            "Cajas", "Impresoras", "FotosProducto", "Sinonimos" }, conFilas.ToHashSet());
        Assert.True(enLaTienda.Tablas.Sum(t => t.Filas) > 3000);
        // La réplica no tiene el PIN ni la llave de la caja, y cuadra: no entran en la suma.
        Assert.Equal("", await central.LeerAsync(sucursal, "SELECT group_concat(\"PinHash\", '') FROM \"Usuarios\""));
        Assert.Equal(0L, await central.LeerAsync(sucursal, "SELECT count(*) FROM \"Cajas\" WHERE \"LlaveHuella\" IS NOT NULL"));

        // La tienda sigue: cambia una fila, borra otra y agrega una. Sube, y otra vez iguales.
        await using (var db = tienda.Contexto())
        {
            await db.Database.ExecuteSqlRawAsync("UPDATE \"Sinonimos\" SET \"Equivale\" = 'boli' WHERE \"Palabra\" = 'palabra-1'; "
                + "DELETE FROM \"Sinonimos\" WHERE \"Palabra\" = 'palabra-2';");
            db.Sinonimos.Add(new Sinonimo { Palabra = "palabra-nueva", Equivale = "pluma" });
            await db.SaveChangesAsync();
            Assert.Null(await ResumenDeLaBase.DeLaTiendaAsync(db));
            await central.SubirLoMarcadoAsync(db);
        }
        var despues = await DeLaTiendaAsync("Sinonimos");
        Assert.Equal(["Sinonimos"], Distintas(enLaTienda, despues));
        Assert.Equal(Texto(despues), Texto(await DeLaReplicaAsync(central, sucursal, "Sinonimos")));

        // Ahora la réplica se altera por fuera (lo que el cuadre tiene que encontrar): una fila cambiada, una que falta y una que
        // sobra en una tabla, con el mismo conteo; y una cambiada en otra.
        await using (var replica = await central.Replicas.AbrirAsync(sucursal, CancellationToken.None))
        await using (var alterar = replica.CreateCommand())
        {
            alterar.CommandText = "UPDATE \"Sinonimos\" SET \"Equivale\" = 'alterada' WHERE \"Palabra\" = 'palabra-10'; "
                + "INSERT INTO \"Sinonimos\" (\"Id\", \"Palabra\", \"Equivale\", \"Activo\", \"Version\", \"ModificadoUtc\") "
                + "SELECT 'DE-MAS', 'de-mas', \"Equivale\", \"Activo\", \"Version\", \"ModificadoUtc\" FROM \"Sinonimos\" WHERE \"Palabra\" = 'palabra-11'; "
                + "DELETE FROM \"Sinonimos\" WHERE \"Palabra\" = 'palabra-11'; "
                + "UPDATE \"Departamentos\" SET \"Nombre\" = \"Nombre\" || ' (alterado)' WHERE rowid = (SELECT min(rowid) FROM \"Departamentos\");";
            await alterar.ExecuteNonQueryAsync();
        }
        var alterada = await DeLaReplicaAsync(central, sucursal, "Sinonimos");
        // Esas dos tablas y ninguna más, aunque la primera tiene las mismas filas.
        Assert.Equal(["Departamentos", "Sinonimos"], Distintas(despues, alterada));
        Assert.Equal(Tabla(despues, "Sinonimos").Filas, Tabla(alterada, "Sinonimos").Filas);
        // Los tramos dicen dónde: a lo más tres de los 256 (el de cada fila tocada).
        var (deLaTienda, delCentral) = (Assert.Single(despues.Tramos).Tramos, Assert.Single(alterada.Tramos).Tramos);
        var tramosDistintos = Enumerable.Range(0, ContratoDelCuadre.Tramos).Where(i => deLaTienda[i] != delCentral[i]).ToList();
        Assert.InRange(tramosDistintos.Count, 1, 3);
        Assert.Contains(FormaFija.TramoDe([ValorDeFila.Texto("DE-MAS")]), tramosDistintos);
    }

    [Fact]
    public async Task El_resumen_mas_grande_cabe_en_los_limites_de_la_peticion()
    {
        // Todas las tablas del modelo, los tramos de 16 tablas llenos y con sumas que no se dejan comprimir, y 8 días con 60 partidas.
        var azar = new Random(6);
        SumaDelCuadre Suma() => new((ulong)azar.NextInt64(long.MinValue, long.MaxValue), (ulong)azar.NextInt64(long.MinValue, long.MaxValue));
        var tablas = ResumenDeLaBase.Tablas.Select(t => new TablaDelResumen(t.Nombre, t.Columnas, azar.NextInt64(1_000_000_000), Suma())).ToList();
        var tramos = ResumenDeLaBase.Tablas.OrderByDescending(t => t.Nombre.Length).Take(ContratoDelCuadre.TablasConTramosMaximas)
            .Select(t => new TramosDeUnaTabla(t.Nombre,
                Enumerable.Range(0, ContratoDelCuadre.Tramos).Select(_ => new TramoDelCuadre(azar.NextInt64(10_000_000), Suma())).ToList()))
            .ToList();
        var dias = Enumerable.Range(0, 8).Select(d => new DiaDelCuadre(new DateOnly(2026, 12, 1).AddDays(d),
            Enumerable.Range(0, 60).ToDictionary(p => $"partida.de.prueba.numero.{p}", _ => azar.NextInt64(100_000_000_000)))).ToList();
        var resumen = new ResumenDelCuadre(ContratoDelCuadre.Cuadre, Guid.NewGuid(), Guid.NewGuid(), CentralDePrueba.Estructura, "1.0.9999",
            long.MaxValue, new DateTime(2026, 12, 4, 2, 10, 11, 123, DateTimeKind.Utc), true, tablas, dias, tramos);

        var json = JsonSerializer.SerializeToUtf8Bytes(resumen, ContratoDelCuadre.Json);
        var comprimido = ContratoDelCuadre.Comprimir(resumen);
        salida.WriteLine($"El resumen más grande: {json.Length:N0} bytes; con gzip, {comprimido.Length:N0} "
            + $"(límites: {ContratoDelCuadre.BytesSinComprimirMaximos:N0} y {ContratoDelCuadre.BytesComprimidosMaximos:N0}).");

        Assert.True(json.Length < ContratoDelCuadre.BytesSinComprimirMaximos / 2, $"{json.Length:N0} bytes sin comprimir");
        Assert.True(comprimido.Length < ContratoDelCuadre.BytesComprimidosMaximos * 3 / 4, $"{comprimido.Length:N0} bytes con gzip");
        // Va y vuelve entero.
        var leido = JsonSerializer.Deserialize<ResumenDelCuadre>(json, ContratoDelCuadre.Json)!;
        Assert.Equal(json, JsonSerializer.SerializeToUtf8Bytes(leido, ContratoDelCuadre.Json));
    }

    /// <summary>
    /// La medición del diseño («Lo medido»), dentro de la suite: el año ficticio de siempre (el generador, con su semilla) en una base, y
    /// el resumen completo de ida y vuelta. El tope es holgado a propósito (la suite corre con carga y en máquinas lentas): lo que
    /// cuida es que nadie vuelva la lectura una consulta por fila. Los tiempos quedan en la salida de la prueba.
    /// </summary>
    [Fact]
    public async Task El_resumen_de_un_anio_ficticio_tarda_poco()
    {
        await using var tienda = await BaseEnMemoria.CrearAsync();
        await using (var db = tienda.Contexto())
        {
            await GuardadoLote.GuardarAsync(GeneradorFicticios.Generar(), db);
            await PreparacionCaja.PrepararAsync(db);
        }
        async Task<(LecturaDelCuadre Lectura, TimeSpan Tardo)> MedirAsync(params string[] conTramos)
        {
            await using var db = tienda.Contexto();
            var reloj = Stopwatch.StartNew();
            var lectura = (await ResumenDeLaBase.DeLaTiendaAsync(db, conTramos))!;
            return (lectura, reloj.Elapsed);
        }

        var (primera, tardoLaPrimera) = await MedirAsync();
        var (segunda, tardo) = await MedirAsync();
        // Los tramos de las 16 tablas con más filas: lo más que lleva una petición.
        var grandes = primera.Tablas.OrderByDescending(t => t.Filas).Take(ContratoDelCuadre.TablasConTramosMaximas).Select(t => t.Tabla).ToArray();
        var (conTramos, tardoConTramos) = await MedirAsync(grandes);

        var filas = primera.Tablas.Sum(t => t.Filas);
        var resumen = new ResumenDelCuadre(ContratoDelCuadre.Cuadre, primera.Sucursal, primera.Epoca, primera.Estructura, "0.0.0-local", primera.Hasta,
            new DateTime(2026, 12, 4, 2, 10, 11, DateTimeKind.Utc), false, conTramos.Tablas, null, conTramos.Tramos);
        var sinTramos = resumen with { Tramos = null };
        salida.WriteLine($"Año ficticio: {filas:N0} filas en {primera.Tablas.Count} tablas ({primera.Tablas.Count(t => t.Filas > 0)} con filas; "
            + $"la más grande, {primera.Tablas.Max(t => t.Filas):N0}).");
        salida.WriteLine($"El resumen completo: {tardoLaPrimera.TotalMilliseconds:N0} ms la primera vez y {tardo.TotalMilliseconds:N0} ms la segunda "
            + $"({tardo.TotalMilliseconds * 1000 / filas:N2} microsegundos por fila); con los tramos de {grandes.Length} tablas, {tardoConTramos.TotalMilliseconds:N0} ms.");
        salida.WriteLine($"Lo que pesa: {JsonSerializer.SerializeToUtf8Bytes(sinTramos, ContratoDelCuadre.Json).Length:N0} bytes "
            + $"({ContratoDelCuadre.Comprimir(sinTramos).Length:N0} con gzip); con los tramos, "
            + $"{JsonSerializer.SerializeToUtf8Bytes(resumen, ContratoDelCuadre.Json).Length:N0} ({ContratoDelCuadre.Comprimir(resumen).Length:N0} con gzip).");

        Assert.True(filas > 60_000, $"{filas:N0} filas");
        // Dos lecturas de la misma base dan lo mismo, con tramos o sin ellos.
        Assert.Equal(Texto(primera), Texto(segunda));
        Assert.Empty(Distintas(primera, conTramos));
        Assert.Equal(grandes.Order(StringComparer.Ordinal), conTramos.Tramos.Select(t => t.Tabla));
        Assert.All(conTramos.Tramos, t => Assert.Equal(Tabla(conTramos, t.Tabla).Suma, t.Tramos.Aggregate(SumaDelCuadre.Cero, (suma, tramo) => suma + tramo.Suma)));
        // En la PC de desarrollo son décimas de segundo; el tope es de 20 segundos por lectura.
        Assert.True(tardo < TimeSpan.FromSeconds(20), $"El resumen tardó {tardo.TotalSeconds:N1} s");
        Assert.True(tardoConTramos < TimeSpan.FromSeconds(20), $"El resumen con tramos tardó {tardoConTramos.TotalSeconds:N1} s");
        Assert.True(ContratoDelCuadre.Comprimir(resumen).Length < ContratoDelCuadre.BytesComprimidosMaximos);
    }
}
