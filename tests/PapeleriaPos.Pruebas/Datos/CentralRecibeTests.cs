using System.Text;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Datos;
using PapeleriaPos.Datos.Central;
using PapeleriaPos.Nucleo.Central;

namespace PapeleriaPos.Pruebas.Datos;

/// <summary>
/// El central recibe (docs/propuestas/central-subida-y-cuadre.md, paso 4): el aplicador y el receptor, sin la parte web. Cada lote en
/// orden por (sucursal, época, cambio) y en una transacción de su réplica; repetido, hueco, fuera de orden, encimado, época nueva,
/// columna de más, tabla desconocida, estructura más nueva, dos sucursales a la vez, un corte a la mitad y el disco lleno. Sin datos
/// reales: departamentos y marcas inventados.
/// </summary>
public sealed class CentralRecibeTests
{
    private static readonly string[] ColumnasDepto = ["Id", "Nombre", "Version"];

    private static string Id(Guid id) => id.ToString().ToUpperInvariant();

    private static IReadOnlyList<ValorDeFila> Depto(Guid id, string nombre, long version = 1) =>
        [ValorDeFila.Texto(Id(id)), ValorDeFila.Texto(nombre), ValorDeFila.Entero(version)];

    private static TablaDelLote Deptos(params IReadOnlyList<ValorDeFila>[] filas) => new("Departamentos", ColumnasDepto, filas);

    private static LoteDeSubida Lote(Guid sucursal, Guid epoca, long desde, long hasta, IReadOnlyList<TablaDelLote>? tablas = null,
        IReadOnlyList<BorradoDelLote>? borrados = null, string? estructura = null) =>
        new(ContratoDeSubida.Protocolo, sucursal, epoca, estructura ?? CentralDePrueba.Estructura, desde, hasta, tablas ?? [], borrados ?? []);

    private static RespuestaDelLote Respuesta(RecepcionDelLote recepcion) => Assert.IsType<RespuestaDelLote>(recepcion.Respuesta);

    private static async Task<string?> NombreAsync(CentralDePrueba central, Guid sucursal, Guid depto) =>
        (string?)await central.LeerAsync(sucursal, $"SELECT \"Nombre\" FROM \"Departamentos\" WHERE \"Id\" = '{Id(depto)}'");

    [Fact]
    public async Task Aplica_las_filas_tal_cual_y_los_borrados()
    {
        await using var central = await CentralDePrueba.CrearAsync();
        var sucursal = await central.SucursalAsync();
        var epoca = Guid.NewGuid();
        var (papeleria, regalos) = (Guid.NewGuid(), Guid.NewGuid());

        var primero = await central.RecibirAsync(sucursal, Lote(sucursal, epoca, 0, 2, [Deptos(Depto(papeleria, "Papelería", 3), Depto(regalos, "Regalos"))]));
        Assert.Equal((200, new RespuestaDelLote(ResultadoDelLote.Aceptado, 2)), (primero.Http, Respuesta(primero)));
        Assert.Equal("Papelería", await NombreAsync(central, sucursal, papeleria));
        // Con su tipo de SQLite y su versión de la tienda, sin la del central.
        Assert.Equal("integer", await central.LeerAsync(sucursal, $"SELECT typeof(\"Version\") FROM \"Departamentos\" WHERE \"Id\" = '{Id(papeleria)}'"));
        Assert.Equal(3L, await central.LeerAsync(sucursal, $"SELECT \"Version\" FROM \"Departamentos\" WHERE \"Id\" = '{Id(papeleria)}'"));

        var segundo = await central.RecibirAsync(sucursal, Lote(sucursal, epoca, 2, 7, [Deptos(Depto(papeleria, "Papelería y oficina", 4))],
            [new BorradoDelLote("Departamentos", [ValorDeFila.Texto(Id(regalos))])]));
        Assert.Equal(new RespuestaDelLote(ResultadoDelLote.Aceptado, 7), Respuesta(segundo));
        Assert.Equal("Papelería y oficina", await NombreAsync(central, sucursal, papeleria));
        Assert.Null(await NombreAsync(central, sucursal, regalos));
        Assert.Equal(7, await central.HastaAsync(sucursal));
        Assert.Equal(Id(epoca).ToLowerInvariant(), await central.LeerAsync(sucursal, "SELECT \"Epoca\" FROM \"__Recibido\""));
        Assert.Contains(central.Registro.Textos, t => t.Contains("aplicado: 2 filas y borrados, de 2 a 7", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Un_lote_repetido_no_se_vuelve_a_aplicar()
    {
        await using var central = await CentralDePrueba.CrearAsync();
        var sucursal = await central.SucursalAsync();
        var (epoca, depto) = (Guid.NewGuid(), Guid.NewGuid());
        var lote = Lote(sucursal, epoca, 0, 2, [Deptos(Depto(depto, "Papelería"))]);
        Assert.Equal(ResultadoDelLote.Aceptado, Respuesta(await central.RecibirAsync(sucursal, lote)).Resultado);
        // Si se volviera a aplicar, pisaría esto.
        await central.LeerAsync(sucursal, $"UPDATE \"Departamentos\" SET \"Nombre\" = 'Tocado' WHERE \"Id\" = '{Id(depto)}'");

        for (var vez = 0; vez < 2; vez++)
        {
            var repetido = await central.RecibirAsync(sucursal, lote);
            Assert.Equal((200, new RespuestaDelLote(ResultadoDelLote.Repetido, 2)), (repetido.Http, Respuesta(repetido)));
        }
        Assert.Equal("Tocado", await NombreAsync(central, sucursal, depto));
        // Uno más viejo que ya quedó cubierto, igual.
        Assert.Equal(ResultadoDelLote.Repetido, Respuesta(await central.RecibirAsync(sucursal, Lote(sucursal, epoca, 0, 1, [Deptos(Depto(depto, "Viejo"))]))).Resultado);
        Assert.Equal("Tocado", await NombreAsync(central, sucursal, depto));
    }

    [Fact]
    public async Task Un_hueco_no_se_aplica_y_dice_desde_donde()
    {
        await using var central = await CentralDePrueba.CrearAsync();
        var sucursal = await central.SucursalAsync();
        var epoca = Guid.NewGuid();
        await central.RecibirAsync(sucursal, Lote(sucursal, epoca, 0, 2, [Deptos(Depto(Guid.NewGuid(), "Papelería"))]));
        var depto = Guid.NewGuid();

        var hueco = await central.RecibirAsync(sucursal, Lote(sucursal, epoca, 5, 9, [Deptos(Depto(depto, "Regalos"))]));

        Assert.Equal(409, hueco.Http);
        Assert.Equal((ResultadoDelLote.Hueco, 2L), (Respuesta(hueco).Resultado, Respuesta(hueco).Hasta));
        Assert.Null(await NombreAsync(central, sucursal, depto));
        Assert.Equal(2, await central.HastaAsync(sucursal));
    }

    [Fact]
    public async Task Fuera_de_orden_espera_al_que_falta()
    {
        await using var central = await CentralDePrueba.CrearAsync();
        var sucursal = await central.SucursalAsync();
        var (epoca, primero, segundo) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var antes = Lote(sucursal, epoca, 0, 3, [Deptos(Depto(primero, "Papelería"))]);
        var despues = Lote(sucursal, epoca, 3, 6, [Deptos(Depto(segundo, "Regalos"))]);

        // Llega primero el segundo: no se aplica ni se guarda.
        var adelantado = await central.RecibirAsync(sucursal, despues);
        Assert.Equal((409, ResultadoDelLote.Hueco, 0L), (adelantado.Http, Respuesta(adelantado).Resultado, Respuesta(adelantado).Hasta));
        Assert.False(File.Exists(central.Replicas.RutaDe(sucursal)));
        Assert.Equal(ResultadoDelLote.Aceptado, Respuesta(await central.RecibirAsync(sucursal, antes)).Resultado);
        Assert.Equal(new RespuestaDelLote(ResultadoDelLote.Aceptado, 6), Respuesta(await central.RecibirAsync(sucursal, despues)));
        Assert.Equal("Regalos", await NombreAsync(central, sucursal, segundo));
    }

    [Fact]
    public async Task Un_lote_que_se_encima_se_aplica_entero()
    {
        // Se perdió la respuesta del primero y la tienda volvió a armar desde lo último confirmado, con el estado de ahora.
        await using var central = await CentralDePrueba.CrearAsync();
        var sucursal = await central.SucursalAsync();
        var (epoca, depto, otro) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        await central.RecibirAsync(sucursal, Lote(sucursal, epoca, 0, 4, [Deptos(Depto(depto, "Papelería"))]));

        var encimado = await central.RecibirAsync(sucursal, Lote(sucursal, epoca, 0, 9, [Deptos(Depto(depto, "Papelería 2", 2), Depto(otro, "Regalos"))]));

        Assert.Equal(new RespuestaDelLote(ResultadoDelLote.Aceptado, 9), Respuesta(encimado));
        Assert.Equal(("Papelería 2", "Regalos"), (await NombreAsync(central, sucursal, depto), await NombreAsync(central, sucursal, otro)));
    }

    [Fact]
    public async Task Una_epoca_nueva_aparta_la_replica_de_antes_sin_mezclar_ni_borrar()
    {
        await using var central = await CentralDePrueba.CrearAsync();
        var sucursal = await central.SucursalAsync();
        var (vieja, nueva, deAntes, deAhora) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        await central.RecibirAsync(sucursal, Lote(sucursal, vieja, 0, 5, [Deptos(Depto(deAntes, "De antes"))]));

        // Una época nueva que no empieza en 0 es un hueco: no aparta nada.
        var aMedias = await central.RecibirAsync(sucursal, Lote(sucursal, nueva, 3, 4, [Deptos(Depto(deAhora, "De ahora"))]));
        Assert.Equal((409, ResultadoDelLote.Hueco, 0L), (aMedias.Http, Respuesta(aMedias).Resultado, Respuesta(aMedias).Hasta));
        Assert.Equal("De antes", await NombreAsync(central, sucursal, deAntes));

        var empieza = await central.RecibirAsync(sucursal, Lote(sucursal, nueva, 0, 2, [Deptos(Depto(deAhora, "De ahora"))]));

        Assert.Equal(new RespuestaDelLote(ResultadoDelLote.Aceptado, 2), Respuesta(empieza));
        Assert.Null(await NombreAsync(central, sucursal, deAntes));
        Assert.Equal("De ahora", await NombreAsync(central, sucursal, deAhora));
        await using (var db = central.Base())
        {
            var apartada = await db.EpocasApartadas.SingleAsync();
            Assert.Equal((vieja, sucursal), (apartada.Epoca, apartada.SucursalId));
            Assert.Equal(nueva, (await db.Sucursales.SingleAsync()).Epoca);
            // La de antes queda entera en su carpeta.
            var ruta = Path.Combine(central.Carpeta, apartada.Carpeta!, ReplicasDelCentral.Archivo);
            Assert.Equal("De antes", await central.LeerAsync(sucursal, $"SELECT \"Nombre\" FROM \"Departamentos\" WHERE \"Id\" = '{Id(deAntes)}'", ruta));
            Assert.Equal(5L, await central.LeerAsync(sucursal, "SELECT \"Hasta\" FROM \"__Recibido\"", ruta));
            // Y queda el aviso para el dueño.
            Assert.Contains("empezó una época nueva", (await db.Avisos.SingleAsync()).Texto, StringComparison.Ordinal);
        }

        // Lo que llegue tarde de la época apartada se rechaza.
        var tarde = await central.RecibirAsync(sucursal, Lote(sucursal, vieja, 5, 6, [Deptos(Depto(Guid.NewGuid(), "Tarde"))]));
        Assert.Equal((422, ResultadoDelLote.Rechazado), (tarde.Http, Respuesta(tarde).Resultado));
        Assert.Contains("época ya apartada", Respuesta(tarde).Motivo, StringComparison.Ordinal);
        Assert.Equal(2, await central.HastaAsync(sucursal));
    }

    [Fact]
    public async Task Una_columna_de_mas_se_descarta_y_queda_en_el_registro_sin_su_valor()
    {
        await using var central = await CentralDePrueba.CrearAsync();
        var sucursal = await central.SucursalAsync();
        var trabajo = Guid.NewGuid();
        // Una tienda vieja o alterada manda el nombre del documento (no sube nunca), una columna que no existe y una tabla que no viaja.
        var lote = Lote(sucursal, Guid.NewGuid(), 0, 3,
        [
            new TablaDelLote("TrabajosImpresion", ["Id", "Documento", "Inventada", "Hojas", "NumeroDelDia"],
                [[ValorDeFila.Texto(Id(trabajo)), ValorDeFila.Texto("Contrato de un cliente.pdf"), ValorDeFila.Entero(1), ValorDeFila.Entero(4), ValorDeFila.Entero(7)]]),
            new TablaDelLote("Avisos", ["Id"], [[ValorDeFila.Texto(Id(Guid.NewGuid()))]]),
        ]);

        Assert.Equal(new RespuestaDelLote(ResultadoDelLote.Aceptado, 3), Respuesta(await central.RecibirAsync(sucursal, lote)));

        Assert.Equal(4L, await central.LeerAsync(sucursal, $"SELECT \"Hojas\" FROM \"TrabajosImpresion\" WHERE \"Id\" = '{Id(trabajo)}'"));
        Assert.Equal("", await central.LeerAsync(sucursal, $"SELECT \"Documento\" FROM \"TrabajosImpresion\" WHERE \"Id\" = '{Id(trabajo)}'"));
        Assert.Equal(0L, await central.LeerAsync(sucursal, "SELECT count(*) FROM \"Avisos\""));
        var lineas = central.Registro.Textos.ToList();
        Assert.Contains(lineas, l => l.Contains("«TrabajosImpresion»", StringComparison.Ordinal) && l.Contains("«Documento», «Inventada»", StringComparison.Ordinal));
        Assert.Contains(lineas, l => l.Contains("«Avisos»", StringComparison.Ordinal) && l.Contains("la tabla no viaja", StringComparison.Ordinal));
        Assert.DoesNotContain(lineas, l => l.Contains("Contrato de un cliente", StringComparison.Ordinal));
        // Y en el archivo de la réplica, tampoco.
        await central.LeerAsync(sucursal, "PRAGMA wal_checkpoint(TRUNCATE)");
        Assert.DoesNotContain("Contrato de un cliente", Encoding.UTF8.GetString(await File.ReadAllBytesAsync(central.Replicas.RutaDe(sucursal))), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Una_tabla_que_no_conoce_espera_sin_aplicar_ni_guardar_nada()
    {
        await using var central = await CentralDePrueba.CrearAsync();
        var sucursal = await central.SucursalAsync();
        var (epoca, depto) = (Guid.NewGuid(), Guid.NewGuid());
        await central.RecibirAsync(sucursal, Lote(sucursal, epoca, 0, 2, [Deptos(Depto(Guid.NewGuid(), "Papelería"))]));
        var lote = Lote(sucursal, epoca, 2, 5, [Deptos(Depto(depto, "Regalos")), new TablaDelLote("TablaDelFuturo", ["Id"], [[ValorDeFila.Entero(1)]])]);

        for (var vez = 0; vez < 2; vez++)
        {
            var recepcion = await central.RecibirAsync(sucursal, lote);
            Assert.Equal((202, ResultadoDelLote.Cuarentena, 2L), (recepcion.Http, Respuesta(recepcion).Resultado, Respuesta(recepcion).Hasta));
            Assert.Contains("«TablaDelFuturo»", Respuesta(recepcion).Motivo, StringComparison.Ordinal);
        }

        // Nada del lote se aplicó ni se guardó: la tienda no borra sus marcas y lo vuelve a mandar. Queda que la sucursal espera.
        Assert.Null(await NombreAsync(central, sucursal, depto));
        Assert.Equal(2, await central.HastaAsync(sucursal));
        Assert.Equal([ReplicasDelCentral.Archivo], Directory.EnumerateFileSystemEntries(central.Replicas.CarpetaDe(sucursal)).Select(Path.GetFileName)
            .Where(a => !a!.EndsWith("-wal", StringComparison.Ordinal) && !a.EndsWith("-shm", StringComparison.Ordinal)));
        await using (var db = central.Base())
        {
            var esperando = await db.Sucursales.SingleAsync();
            Assert.Equal(central.Reloj.AhoraUtc, esperando.EsperaDesdeUtc);
            Assert.Contains("«TablaDelFuturo»", esperando.EsperaMotivo, StringComparison.Ordinal);
        }
        Assert.Contains(central.Registro.Textos, t => t.Contains("espera a que se actualice el central", StringComparison.Ordinal));

        // Con un lote que sí entra, ya no espera.
        Assert.Equal(ResultadoDelLote.Aceptado, Respuesta(await central.RecibirAsync(sucursal, Lote(sucursal, epoca, 2, 5, [Deptos(Depto(depto, "Regalos"))]))).Resultado);
        await using (var db = central.Base())
            Assert.Equal((null, null), ((await db.Sucursales.SingleAsync()).EsperaDesdeUtc, (await db.Sucursales.SingleAsync()).EsperaMotivo));
    }

    [Fact]
    public async Task Una_estructura_o_un_protocolo_mas_nuevos_esperan_y_entran_al_actualizar_el_central()
    {
        await using var central = await CentralDePrueba.CrearAsync();
        var sucursal = await central.SucursalAsync();
        var (epoca, depto) = (Guid.NewGuid(), Guid.NewGuid());
        const string DelFuturo = "29991231000000_DelFuturo";
        var lote = Lote(sucursal, epoca, 0, 4, [Deptos(Depto(depto, "Papelería"))], estructura: DelFuturo);

        var nueva = await central.RecibirAsync(sucursal, lote);
        Assert.Equal((202, ResultadoDelLote.Cuarentena, 0L), (nueva.Http, Respuesta(nueva).Resultado, Respuesta(nueva).Hasta));
        Assert.Contains(DelFuturo, Respuesta(nueva).Motivo, StringComparison.Ordinal);
        // De un protocolo más nuevo solo se lee la cabecera; lo demás puede ser otra cosa.
        var protocolo2 = await central.Receptor.RecibirAsync(sucursal, Comprimir(
            $"{{\"protocolo\":2,\"sucursal\":\"{sucursal}\",\"epoca\":\"{epoca}\",\"estructura\":\"{DelFuturo}\",\"desde\":4,\"hasta\":6,\"tablas\":{{\"otra\":\"forma\"}}}}"));
        Assert.Equal((202, ResultadoDelLote.Cuarentena), (protocolo2.Http, Respuesta(protocolo2).Resultado));
        Assert.False(File.Exists(central.Replicas.RutaDe(sucursal)));

        // El central ya actualizado: la tienda manda lo mismo otra vez y entra.
        var actualizado = central.ReceptorCon(new OpcionesDelReceptor { ConoceLaEstructura = _ => true });
        Assert.Equal(new RespuestaDelLote(ResultadoDelLote.Aceptado, 4), Respuesta(await actualizado.RecibirAsync(sucursal, ContratoDeSubida.Comprimir(lote))));
        Assert.Equal("Papelería", await NombreAsync(central, sucursal, depto));
        await using var db = central.Base();
        Assert.Null((await db.Sucursales.SingleAsync()).EsperaDesdeUtc);
    }

    [Fact]
    public async Task Una_tienda_mas_vieja_que_la_estructura_minima_se_rechaza_para_que_se_actualice()
    {
        await using var central = await CentralDePrueba.CrearAsync();
        var sucursal = await central.SucursalAsync();
        var vieja = new PosDbContext(BaseDeDatos.Opciones("Data Source=:memory:")).Database.GetMigrations()
            .Last(m => string.CompareOrdinal(m, ContratoDeSubida.EstructuraMinima) < 0);
        var depto = Guid.NewGuid();

        var recepcion = await central.RecibirAsync(sucursal, Lote(sucursal, Guid.NewGuid(), 0, 2, [Deptos(Depto(depto, "Papelería"))], estructura: vieja));

        Assert.Equal((422, ResultadoDelLote.Rechazado), (recepcion.Http, Respuesta(recepcion).Resultado));
        Assert.Contains("actualiza la tienda", Respuesta(recepcion).Motivo, StringComparison.Ordinal);
        Assert.False(File.Exists(central.Replicas.RutaDe(sucursal)));
        // Con la mínima, sí.
        Assert.Equal(ResultadoDelLote.Aceptado, Respuesta(await central.RecibirAsync(sucursal,
            Lote(sucursal, Guid.NewGuid(), 0, 2, [Deptos(Depto(depto, "Papelería"))], estructura: ContratoDeSubida.EstructuraMinima))).Resultado);
    }

    [Fact]
    public async Task Las_replicas_apartadas_no_se_borran_y_con_muchas_o_poco_disco_se_avisa()
    {
        var libre = long.MaxValue;
        await using var central = await CentralDePrueba.CrearAsync(new OpcionesDelReceptor { EspacioLibre = () => libre });
        var sucursal = await central.SucursalAsync();

        // Cinco épocas (cada subida completa empieza una): cuatro réplicas apartadas.
        for (var i = 0; i < 5; i++)
            await central.RecibirAsync(sucursal, Lote(sucursal, Guid.NewGuid(), 0, 1, [Deptos(Depto(Guid.NewGuid(), $"Época {i}"))]));

        Assert.Equal(4, Directory.GetDirectories(Path.Combine(central.Replicas.CarpetaDe(sucursal), ReplicasDelCentral.CarpetaApartadas)).Length);
        await using (var db = central.Base())
        {
            var avisos = await db.Avisos.OrderBy(a => a.Id).Select(a => a.Texto).ToListAsync();
            Assert.Equal(4, avisos.Count(a => a.Contains("empezó una época nueva", StringComparison.Ordinal)));
            Assert.Single(avisos, a => a.Contains("4 réplicas apartadas", StringComparison.Ordinal));
        }

        libre = 100L * 1024 * 1024;
        await central.RecibirAsync(sucursal, Lote(sucursal, Guid.NewGuid(), 0, 1, [Deptos(Depto(Guid.NewGuid(), "Otra"))]));
        await using (var db = central.Base())
            Assert.Contains(await db.Avisos.Select(a => a.Texto).ToListAsync(), a => a.Contains("Quedan 100 MB libres", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Volver_a_poner_una_fila_madre_no_borra_ni_toca_a_sus_hijas()
    {
        await using var central = await CentralDePrueba.CrearAsync();
        var sucursal = await central.SucursalAsync();
        var (epoca, depto, producto) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var productos = new TablaDelLote("Productos", ["Id", "Nombre", "DepartamentoId"],
            [[ValorDeFila.Texto(Id(producto)), ValorDeFila.Texto("Lápiz"), ValorDeFila.Texto(Id(depto))]]);
        await central.RecibirAsync(sucursal, Lote(sucursal, epoca, 0, 2, [Deptos(Depto(depto, "Papelería")), productos]));

        // La madre otra vez, cambiada; y un borrado de la madre en otro lote no se lleva a la hija (si la tienda la borró, llega su borrado).
        Assert.Equal(ResultadoDelLote.Aceptado, Respuesta(await central.RecibirAsync(sucursal, Lote(sucursal, epoca, 2, 3, [Deptos(Depto(depto, "Papelería y oficina", 2))]))).Resultado);
        Assert.Equal(("Lápiz", Id(depto)), ((string?)await central.LeerAsync(sucursal, $"SELECT \"Nombre\" FROM \"Productos\" WHERE \"Id\" = '{Id(producto)}'"),
            (string?)await central.LeerAsync(sucursal, $"SELECT \"DepartamentoId\" FROM \"Productos\" WHERE \"Id\" = '{Id(producto)}'")));
        await central.RecibirAsync(sucursal, Lote(sucursal, epoca, 3, 4, borrados: [new BorradoDelLote("Departamentos", [ValorDeFila.Texto(Id(depto))])]));
        Assert.Equal(1L, await central.LeerAsync(sucursal, $"SELECT count(*) FROM \"Productos\" WHERE \"Id\" = '{Id(producto)}'"));

        // La conexión con que se aplica va sin referencias, y la réplica, sin disparadores.
        await using var conexion = await central.Replicas.AbrirAsync(sucursal, CancellationToken.None);
        await using var comando = conexion.CreateCommand();
        comando.CommandText = "PRAGMA foreign_keys";
        Assert.Equal(0L, await comando.ExecuteScalarAsync());
        Assert.Equal(0L, await ReplicasDelCentral.DisparadoresAsync(conexion));
    }

    [Fact]
    public async Task Una_fila_que_choca_en_un_valor_unico_se_quita_y_queda_en_el_registro_y_en_la_cuenta()
    {
        await using var central = await CentralDePrueba.CrearAsync();
        var sucursal = await central.SucursalAsync();
        var (epoca, viejo, nuevo) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        const string Codigo = "7501234567890";
        TablaDelLote Codigos(Guid id) => new("CodigosBarras", ["Id", "Codigo", "PresentacionId"],
            [[ValorDeFila.Texto(Id(id)), ValorDeFila.Texto(Codigo), ValorDeFila.Texto(Id(Guid.NewGuid()))]]);
        await central.RecibirAsync(sucursal, Lote(sucursal, epoca, 0, 1, [Codigos(viejo)]));

        // El código pasó a otra presentación; el cambio de la fila vieja todavía no llega.
        var recepcion = await central.RecibirAsync(sucursal, Lote(sucursal, epoca, 1, 2, [Codigos(nuevo)]));

        Assert.Equal(new RespuestaDelLote(ResultadoDelLote.Aceptado, 2), Respuesta(recepcion));
        Assert.Equal(Id(nuevo), await central.LeerAsync(sucursal, $"SELECT \"Id\" FROM \"CodigosBarras\" WHERE \"Codigo\" = '{Codigo}'"));
        Assert.Equal(1L, await central.LeerAsync(sucursal, "SELECT count(*) FROM \"CodigosBarras\""));
        var linea = Assert.Single(central.Registro.Textos, t => t.Contains("se quitó de la réplica", StringComparison.Ordinal));
        Assert.Contains("«CodigosBarras»", linea, StringComparison.Ordinal);
        Assert.Contains(Id(viejo), linea, StringComparison.Ordinal);
        Assert.DoesNotContain(Codigo, linea, StringComparison.Ordinal);
        await using var db = central.Base();
        Assert.Equal(1, (await db.Sucursales.SingleAsync()).FilasQuitadasPorChoque);
    }

    [Fact]
    public void Un_indice_unico_con_una_columna_que_no_sube_la_deja_nula()
    {
        // Lo que no sube queda vacío al agregar la fila: si fuera «» en un índice único, la segunda fila chocaría con la primera (hoy pasa
        // con la huella de la llave de cada caja, que es nula).
        var modelo = new PosDbContext(BaseDeDatos.Opciones("Data Source=:memory:")).Model;
        var malas = modelo.GetEntityTypes().Where(e => LoQueSubeAlCentral.Viaja(e.ClrType))
            .SelectMany(e => e.GetIndexes().Where(i => i.IsUnique).SelectMany(i => i.Properties)
                .Where(p => !LoQueSubeAlCentral.Sube(e.ClrType, p.Name) && !p.IsNullable).Select(p => $"{e.GetTableName()}.{p.GetColumnName()}"))
            .ToList();
        Assert.True(malas.Count == 0, "Columnas de un índice único que no suben y no pueden ser nulas: " + string.Join(", ", malas));
    }

    [Fact]
    public async Task Dos_sucursales_a_la_vez_y_cada_una_en_su_replica()
    {
        await using var central = await CentralDePrueba.CrearAsync();
        var (matriz, sucursal2) = (await central.SucursalAsync(), await central.SucursalAsync());
        var (epocaMatriz, epocaSucursal2) = (Guid.NewGuid(), Guid.NewGuid());

        async Task SubirAsync(Guid sucursal, Guid epoca, string quien)
        {
            for (var i = 0; i < 5; i++)
                Assert.Equal(ResultadoDelLote.Aceptado, Respuesta(await central.RecibirAsync(sucursal,
                    Lote(sucursal, epoca, i * 10, i * 10 + 10, [Deptos(Depto(Guid.NewGuid(), $"{quien} {i}"))]))).Resultado);
        }
        await Task.WhenAll(SubirAsync(matriz, epocaMatriz, "Matriz"), SubirAsync(sucursal2, epocaSucursal2, "Sucursal 2"));

        Assert.Equal((5L, 5L), ((long)(await central.LeerAsync(matriz, "SELECT count(*) FROM \"Departamentos\" WHERE \"Nombre\" LIKE 'Matriz %'"))!,
            (long)(await central.LeerAsync(sucursal2, "SELECT count(*) FROM \"Departamentos\" WHERE \"Nombre\" LIKE 'Sucursal 2 %'"))!));
        Assert.Equal(0L, await central.LeerAsync(matriz, "SELECT count(*) FROM \"Departamentos\" WHERE \"Nombre\" LIKE 'Sucursal 2 %'"));

        // El mismo lote dos veces a la par, de una misma sucursal: uno se aplica y el otro ya estaba.
        var lote = Lote(matriz, epocaMatriz, 50, 60, [Deptos(Depto(Guid.NewGuid(), "A la par"))]);
        var resultados = await Task.WhenAll(central.RecibirAsync(matriz, lote), central.RecibirAsync(matriz, lote));
        Assert.Equal([ResultadoDelLote.Aceptado, ResultadoDelLote.Repetido], resultados.Select(r => Respuesta(r).Resultado).Order());

        // Con la llave de una, el lote de la otra no entra.
        var ajeno = await central.RecibirAsync(sucursal2, Lote(matriz, epocaMatriz, 60, 61, [Deptos(Depto(Guid.NewGuid(), "Ajeno"))]));
        Assert.Equal(403, ajeno.Http);
        Assert.IsType<ErrorDelCentral>(ajeno.Respuesta);
        Assert.Equal(60, await central.HastaAsync(matriz));
    }

    [Fact]
    public async Task Un_corte_a_la_mitad_del_lote_no_deja_nada_y_se_vuelve_a_mandar()
    {
        await using var central = await CentralDePrueba.CrearAsync(new OpcionesDelReceptor
        {
            AlAplicarFila = n =>
            {
                if (n == 3)
                    throw new IOException("Se fue la luz a media escritura.");
            },
        });
        var sucursal = await central.SucursalAsync();
        var epoca = Guid.NewGuid();
        await central.ReceptorCon(null).RecibirAsync(sucursal, ContratoDeSubida.Comprimir(Lote(sucursal, epoca, 0, 1, [Deptos(Depto(Guid.NewGuid(), "Antes"))])));
        var deptos = Enumerable.Range(0, 5).Select(_ => Guid.NewGuid()).ToList();
        var lote = Lote(sucursal, epoca, 1, 6, [Deptos([.. deptos.Select(d => Depto(d, "Del lote"))])]);

        await Assert.ThrowsAsync<IOException>(() => central.RecibirAsync(sucursal, lote));

        Assert.Equal(0L, await central.LeerAsync(sucursal, "SELECT count(*) FROM \"Departamentos\" WHERE \"Nombre\" = 'Del lote'"));
        Assert.Equal(1, await central.HastaAsync(sucursal));
        Assert.Equal(new RespuestaDelLote(ResultadoDelLote.Aceptado, 6), Respuesta(await central.ReceptorCon(null).RecibirAsync(sucursal, ContratoDeSubida.Comprimir(lote))));
        Assert.Equal(5L, await central.LeerAsync(sucursal, "SELECT count(*) FROM \"Departamentos\" WHERE \"Nombre\" = 'Del lote'"));

        // Cortado en el camino (la mitad del cuerpo): no se lee y no toca nada.
        var cuerpo = ContratoDeSubida.Comprimir(Lote(sucursal, epoca, 6, 7, [Deptos(Depto(Guid.NewGuid(), "Cortado"))]));
        var cortado = await central.Receptor.RecibirAsync(sucursal, cuerpo[..(cuerpo.Length / 2)]);
        Assert.Equal((400, ResultadoDelLote.Rechazado), (cortado.Http, Respuesta(cortado).Resultado));
        Assert.Equal(6, await central.HastaAsync(sucursal));
    }

    [Fact]
    public async Task Con_el_disco_lleno_no_aplica_nada_y_pide_reintentar()
    {
        await using var central = await CentralDePrueba.CrearAsync(new OpcionesDelReceptor
        {
            // El tope de páginas en lo que ya tiene: SQLite contesta «database or disk is full», como con el disco lleno.
            AlAbrirLaReplica = conexion =>
            {
                using var tope = conexion.CreateCommand();
                tope.CommandText = "PRAGMA page_count";
                var paginas = (long)tope.ExecuteScalar()!;
                tope.CommandText = $"PRAGMA max_page_count = {paginas}";
                tope.ExecuteNonQuery();
            },
        });
        var sucursal = await central.SucursalAsync();
        var epoca = Guid.NewGuid();
        var grande = Lote(sucursal, epoca, 0, 300,
            [Deptos([.. Enumerable.Range(0, 300).Select(i => Depto(Guid.NewGuid(), new string('x', 2000) + i))])]);

        var lleno = await central.RecibirAsync(sucursal, grande);

        Assert.Equal(503, lleno.Http);
        Assert.Equal(TimeSpan.FromMinutes(5), lleno.ReintentarEn);
        Assert.Contains("espacio", Assert.IsType<ErrorDelCentral>(lleno.Respuesta).Motivo, StringComparison.Ordinal);
        Assert.Equal(0, await central.HastaAsync(sucursal));
        Assert.Equal(0L, await central.LeerAsync(sucursal, "SELECT count(*) FROM \"Departamentos\""));
        // Con espacio otra vez, entra entero.
        Assert.Equal(new RespuestaDelLote(ResultadoDelLote.Aceptado, 300), Respuesta(await central.ReceptorCon(null).RecibirAsync(sucursal, ContratoDeSubida.Comprimir(grande))));
    }

    [Fact]
    public async Task Cada_tabla_que_viaja_acepta_una_fila_con_solo_su_llave_y_EF_la_lee()
    {
        // Lo que no sube (el PIN, la miniatura) y lo que una tienda más vieja no manda queda con su valor vacío, y la réplica se puede
        // leer con el PosDbContext de siempre (el panel de la 6.3).
        await using var central = await CentralDePrueba.CrearAsync();
        var sucursal = await central.SucursalAsync();
        var modelo = new PosDbContext(BaseDeDatos.Opciones("Data Source=:memory:")).Model;
        var entidades = modelo.GetEntityTypes().Where(e => LoQueSubeAlCentral.Viaja(e.ClrType)).ToList();
        var llaves = new Dictionary<Type, object[]>();
        var tablas = new List<TablaDelLote>();
        foreach (var entidad in entidades)
        {
            var propiedades = entidad.FindPrimaryKey()!.Properties;
            var valores = propiedades.Select(p => p.ClrType == typeof(Guid) ? (object)Guid.NewGuid() : p.ClrType == typeof(int) ? 1 : p.ClrType == typeof(long) ? 1L : "A").ToArray();
            llaves[entidad.ClrType] = valores;
            tablas.Add(new TablaDelLote(entidad.GetTableName()!, [.. propiedades.Select(p => p.GetColumnName())],
                [[.. valores.Select(v => v switch
                {
                    Guid guid => ValorDeFila.Texto(Id(guid)),
                    int entero => ValorDeFila.Entero(entero),
                    long largo => ValorDeFila.Entero(largo),
                    _ => ValorDeFila.Texto((string)v),
                })]]));
        }

        var recepcion = await central.RecibirAsync(sucursal, Lote(sucursal, Guid.NewGuid(), 0, tablas.Count, tablas));

        Assert.Equal(new RespuestaDelLote(ResultadoDelLote.Aceptado, tablas.Count), Respuesta(recepcion));
        await using var db = new PosDbContext(BaseDeDatos.Opciones(ReplicasDelCentral.Cadena(central.Replicas.RutaDe(sucursal))));
        foreach (var entidad in entidades)
            Assert.True(db.Find(entidad.ClrType, llaves[entidad.ClrType]) is not null, $"No se lee «{entidad.GetTableName()}» de la réplica.");
        Assert.Equal("", (await db.Usuarios.SingleAsync()).PinHash);
    }

    [Fact]
    public async Task La_replica_no_lleva_disparadores_ni_lo_que_la_tienda_hace_al_preparar_su_base()
    {
        // Aunque la réplica nueva fuera una copia con la bandeja puesta (una base de tienda), al abrirla se le quita.
        await using var central = await CentralDePrueba.CrearAsync(migrarNueva: async (ruta, ct) =>
        {
            await CentralDePrueba.CopiarPlantillaAsync(ruta, ct);
            await using var db = new PosDbContext(BaseDeDatos.Opciones(ReplicasDelCentral.Cadena(ruta)));
            await BandejaDelCentral.AplicarAsync(db, encendida: true, ct);
        });
        var sucursal = await central.SucursalAsync();
        // Que se abra en otra corrida del central, no en la que la creó.
        await central.RecibirAsync(sucursal, Lote(sucursal, Guid.NewGuid(), 0, 0));
        Assert.True(await central.LeerAsync(sucursal, "SELECT count(*) FROM sqlite_master WHERE type = 'trigger'") is > 0L);
        var otraCorrida = new ReplicasDelCentral(central.Carpeta, CentralDePrueba.CopiarPlantillaAsync);
        await (await otraCorrida.AbrirAsync(sucursal, CancellationToken.None)).DisposeAsync();

        var epoca = (Guid)(await central.Base().Sucursales.SingleAsync()).Epoca!;
        await new ReceptorDeLotes(central.Carpeta, otraCorrida, central.Reloj, Microsoft.Extensions.Logging.Abstractions.NullLogger<ReceptorDeLotes>.Instance)
            .RecibirAsync(sucursal, ContratoDeSubida.Comprimir(Lote(sucursal, epoca, 0, 1, [Deptos(Depto(Guid.NewGuid(), "Papelería"))])));

        Assert.Equal(0L, await central.LeerAsync(sucursal, "SELECT count(*) FROM sqlite_master WHERE type = 'trigger'"));
        Assert.Equal(0L, await central.LeerAsync(sucursal, $"SELECT count(*) FROM \"{BandejaDelCentral.Tabla}\""));
        // Ni la identidad de una tienda ni los permisos de fábrica: solo lo que suba.
        Assert.Equal(0L, await central.LeerAsync(sucursal, "SELECT count(*) FROM \"Instalacion\""));
        Assert.Equal(0L, await central.LeerAsync(sucursal, "SELECT count(*) FROM \"PermisosUsuario\""));
    }

    private static byte[] Comprimir(string json)
    {
        using var salida = new MemoryStream();
        using (var gzip = new System.IO.Compression.GZipStream(salida, System.IO.Compression.CompressionLevel.Fastest, leaveOpen: true))
            gzip.Write(Encoding.UTF8.GetBytes(json));
        return salida.ToArray();
    }
}
