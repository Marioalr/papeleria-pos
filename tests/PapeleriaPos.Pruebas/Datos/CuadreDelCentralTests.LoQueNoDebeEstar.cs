using System.Text;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Datos;
using PapeleriaPos.Datos.Central;
using PapeleriaPos.Impresiones;
using PapeleriaPos.Nucleo.Central;
using PapeleriaPos.Nucleo.Inventario;
using PapeleriaPos.Nucleo.Turnos;
using PapeleriaPos.Nucleo.Usuarios;
using PapeleriaPos.Pruebas.Servicio;

namespace PapeleriaPos.Pruebas.Datos;

/// <summary>
/// Lo que no debe estar en el central y las referencias (docs/propuestas/central-cuadre.md, paso 6f):
/// una réplica sembrada con una copia de la base de la tienda se vacía al prepararla (con <c>secure_delete</c> y aviso sin valores);
/// la comprobación diaria del cuadre vuelve a revisar que sigan vacías; y cada cuadre revisa las referencias entre tablas y columnas
/// que suben (<c>PRAGMA foreign_key_check</c>).
/// </summary>
public sealed partial class CuadreDelCentralTests
{
    private static byte[] BytesInventados(int semilla, int largo)
    {
        var bytes = new byte[largo];
        new Random(semilla).NextBytes(bytes);
        return bytes;
    }

    private static int PedazosEn(string archivo, byte[] buscado)
    {
        var contenido = File.ReadAllBytes(archivo);
        var encontrados = 0;
        for (var i = 0; i + 64 <= buscado.Length; i += 64)
            if (contenido.AsSpan().IndexOf(buscado.AsSpan(i, 64)) >= 0)
                encontrados++;
        return encontrados;
    }

    private static async Task SinWalAsync(string ruta)
    {
        await using var conexion = new SqliteConnection(ReplicasDelCentral.Cadena(ruta));
        await conexion.OpenAsync();
        await using var wal = conexion.CreateCommand();
        wal.CommandText = "PRAGMA wal_checkpoint(TRUNCATE);";
        await wal.ExecuteNonQueryAsync();
    }

    [Fact]
    public async Task Al_preparar_una_replica_que_viene_con_disparadores_vacia_lo_que_no_sube_y_las_paginas_libres()
    {
        var miniatura = BytesInventados(4242, 20_000);
        var contenidoCompra = BytesInventados(9999, 10_000);
        const string PinSecreta = "9482";
        const string LlaveSecreta = "llave-secreta-caja-prueba-unica";
        const string DocImpresion = "DocumentoSecretoCliente_CURP.pdf";
        const string DocHistorial = "HistorialSecreto_CURP.pdf";
        const string DocCobrado = "CobradoSecreto_CURP.pdf";
        const string DocCotizacion = "CotizacionSecreta_CURP.pdf";

        // Sembramos una base como copia de una tienda (con disparadores puestos y datos que no suben).
        var sucursal = await _central.SucursalAsync();
        var ruta = _central.Replicas.RutaDe(sucursal);
        Directory.CreateDirectory(Path.GetDirectoryName(ruta)!);
        await BasePlantilla.CopiarAAsync(ruta);

        string pinHash;
        await using (var db = new PosDbContext(BaseDeDatos.Opciones(ReplicasDelCentral.Cadena(ruta))))
        {
            await BandejaDelCentral.EncenderAsync(db);
            await db.Database.ExecuteSqlRawAsync("PRAGMA foreign_keys = OFF;");
            var usuario = new Usuario { Nombre = "Cajero", NombreUsuario = "cajero-copia", SucursalId = sucursal };
            usuario.EstablecerPin(PinSecreta);
            pinHash = usuario.PinHash;
            db.Usuarios.Add(usuario);
            db.Cajas.Add(new Caja { SucursalId = sucursal, Nombre = "Caja 1", Serie = "" });
            var compra = new Compra { SucursalId = sucursal, ProveedorId = Guid.NewGuid(), RecibioId = usuario.Id, AbiertaUtc = _central.Reloj.AhoraUtc };
            db.Compras.Add(compra);
            db.ComprasDocumentos.Add(new CompraDocumento
            {
                CompraId = compra.Id, Nombre = "factura.pdf", Tipo = TipoDocumentoProveedor.Pdf, Contenido = contenidoCompra,
                UsuarioId = usuario.Id, CargadoUtc = _central.Reloj.AhoraUtc,
            });
            db.Set<TrabajoImpresion>().Add(new TrabajoImpresion
            {
                SucursalId = sucursal, CajaId = Guid.NewGuid(), Pc = "PC-1", Cola = "Cola", Documento = DocImpresion,
                Tamano = "Carta", TipoPapel = "Bond", Calidad = "Normal", DetalleJson = "[]", Caras = 1,
                ImpresoUtc = _central.Reloj.AhoraUtc, Miniatura = miniatura,
            });
            db.Set<TrabajoHistorialControlPrint>().Add(new TrabajoHistorialControlPrint
            {
                SucursalId = sucursal, TrabajoId = 10, DetectadoUtc = _central.Reloj.AhoraUtc, Documento = DocHistorial,
                Pc = "PC-1", Estado = "Impreso", Cobro = "Cobrado", Tamano = "Carta", TipoPapel = "Bond", Copias = 1, Paginas = 1, Hojas = 1, Caras = 1,
            });
            db.Set<TrabajoControlPrintCobrado>().Add(new TrabajoControlPrintCobrado
            {
                SucursalId = sucursal, TrabajoId = 11, DetectadoUtc = _central.Reloj.AhoraUtc, VentaId = Guid.NewGuid(),
                Documento = DocCobrado, Pc = "PC-1", CobradoUtc = _central.Reloj.AhoraUtc, CobradoEnControlPrintUtc = _central.Reloj.AhoraUtc,
            });
            db.Set<CotizacionImpresion>().Add(new CotizacionImpresion
            {
                SucursalId = sucursal, Documento = DocCotizacion, CreadaUtc = _central.Reloj.AhoraUtc,
                ModificadaUtc = _central.Reloj.AhoraUtc, VenceUtc = _central.Reloj.AhoraUtc.AddDays(15),
                Tamano = "Carta", TipoPapel = "Bond", Calidad = "Normal", Copias = 1, Paginas = 1, PaginasDocumento = 1,
                PaginasPorHoja = 1, Hojas = 1, Caras = 1,
            });
            await db.SaveChangesAsync();
            await db.Database.ExecuteSqlRawAsync(
                "UPDATE \"Usuarios\" SET \"IntentosFallidos\" = 4, \"BloqueadoHastaUtc\" = '2026-12-10T00:00:00Z'; "
                + $"UPDATE \"Cajas\" SET \"LlaveHuella\" = '{LlaveSecreta}';");
        }
        await SinWalAsync(ruta);
        foreach (var compania in new[] { "-wal", "-shm" })
            if (File.Exists(ruta + compania))
                File.Delete(ruta + compania);

        // Antes de preparar: los secretos están físicamente en el archivo y hay disparadores.
        Assert.True(PedazosEn(ruta, miniatura) > 250);
        Assert.True(PedazosEn(ruta, contenidoCompra) > 100);
        var antesTexto = Encoding.UTF8.GetString(await File.ReadAllBytesAsync(ruta));
        Assert.Contains(pinHash, antesTexto, StringComparison.Ordinal);
        Assert.Contains(LlaveSecreta, antesTexto, StringComparison.Ordinal);
        Assert.Contains(DocImpresion, antesTexto, StringComparison.Ordinal);

        // También probamos PrepararAsync directo en otra copia para comprobar su lista devuelta.
        var copiaDirecta = ruta + ".directa";
        File.Copy(ruta, copiaDirecta);
        var vaciadasDirectas = await ReplicasDelCentral.PrepararAsync(copiaDirecta, CancellationToken.None);
        Assert.Equal(10, vaciadasDirectas.Count);
        ArchivosDePrueba.BorrarBase(copiaDirecta);

        // Al arrancar el central (PrepararLasQueHayAsync): quita disparadores, vacía con secure_delete y deja aviso sin contenido.
        var problemas = await new ReplicasDelCentral(_central.Carpeta, _central.Reloj, CentralDePrueba.CopiarPlantillaAsync).PrepararLasQueHayAsync();
        Assert.Empty(problemas);

        await using (var db = new PosDbContext(BaseDeDatos.Opciones(ReplicasDelCentral.Cadena(ruta))))
        {
            await using var conexion = (SqliteConnection)db.Database.GetDbConnection();
            await conexion.OpenAsync();
            Assert.Equal(0L, await ReplicasDelCentral.DisparadoresAsync(conexion));
            Assert.Equal(0, await db.PorSubir.CountAsync());
            var usuario = await db.Usuarios.AsNoTracking().SingleAsync();
            Assert.Equal("", usuario.PinHash);
            Assert.Equal(0, usuario.IntentosFallidos);
            Assert.Null(usuario.BloqueadoHastaUtc);
            Assert.Null((await db.Cajas.AsNoTracking().SingleAsync()).LlaveHuella);
            var trabajo = await db.Set<TrabajoImpresion>().AsNoTracking().SingleAsync();
            Assert.Null(trabajo.Miniatura);
            Assert.Equal("", trabajo.Documento);
            Assert.Equal("", (await db.Set<TrabajoHistorialControlPrint>().AsNoTracking().SingleAsync()).Documento);
            Assert.Equal("", (await db.Set<TrabajoControlPrintCobrado>().AsNoTracking().SingleAsync()).Documento);
            Assert.Equal("", (await db.Set<CotizacionImpresion>().AsNoTracking().SingleAsync()).Documento);
            Assert.Empty((await db.ComprasDocumentos.AsNoTracking().SingleAsync()).Contenido);
        }

        // En el archivo (y en sus páginas libres): nada del contenido.
        await SinWalAsync(ruta);
        Assert.Equal(0, PedazosEn(ruta, miniatura));
        Assert.Equal(0, PedazosEn(ruta, contenidoCompra));
        var despuesTexto = Encoding.UTF8.GetString(await File.ReadAllBytesAsync(ruta));
        foreach (var secreto in new[] { pinHash, LlaveSecreta, DocImpresion, DocHistorial, DocCobrado, DocCotizacion })
            Assert.DoesNotContain(secreto, despuesTexto, StringComparison.Ordinal);

        // El aviso en central.db nombra tabla y columna, nunca los valores.
        var aviso = Assert.Single(await AvisosAsync());
        Assert.Equal(sucursal, aviso.SucursalId);
        foreach (var columna in new[]
        {
            "Usuarios.PinHash", "Usuarios.IntentosFallidos", "Usuarios.BloqueadoHastaUtc",
            "Cajas.LlaveHuella", "TrabajosImpresion.Miniatura", "TrabajosImpresion.Documento",
            "HistorialControlPrint.Documento", "TrabajosControlPrintCobrados.Documento",
            "CotizacionesImpresion.Documento", "ComprasDocumentos.Contenido",
        })
            Assert.Contains(columna, aviso.Texto, StringComparison.Ordinal);
        foreach (var secreto in new[] { pinHash, PinSecreta, LlaveSecreta, DocImpresion, DocHistorial, DocCobrado, DocCotizacion })
            Assert.DoesNotContain(secreto, aviso.Texto, StringComparison.Ordinal);
    }

    [Fact]
    public async Task La_comprobacion_diaria_del_cuadre_vacia_lo_que_no_debe_estar_y_avisa()
    {
        var miniatura = BytesInventados(7373, 16_000);
        const string PinSecreta = "hash-pin-filtrado-prueba";
        const string LlaveSecreta = "llave-filtrada-prueba";
        const string DocSecreta = "DocumentoFiltrado_CURP.pdf";

        // Agregamos filas que viajan en la tienda y subimos por lotes: sus columnas que no suben nacen vacías.
        var usuarioId = Guid.NewGuid();
        var cajaId = Guid.NewGuid();
        var trabajoId = Guid.NewGuid();
        await using (var db = _tienda.Contexto())
        {
            var u = new Usuario { Id = usuarioId, Nombre = "Ana", NombreUsuario = "ana-prueba", SucursalId = Sucursal };
            u.EstablecerPin("1234");
            db.Usuarios.Add(u);
            db.Cajas.Add(new Caja { Id = cajaId, SucursalId = Sucursal, Nombre = "Principal", Serie = "" });
            db.Set<TrabajoImpresion>().Add(new TrabajoImpresion
            {
                Id = trabajoId, SucursalId = Sucursal, CajaId = cajaId, Pc = "PC", Cola = "Cola",
                Documento = "NoViaja.pdf", Tamano = "Carta", TipoPapel = "Bond", Calidad = "Normal",
                DetalleJson = "[]", Caras = 1, ImpresoUtc = _central.Reloj.AhoraUtc, Miniatura = miniatura,
            });
            await db.SaveChangesAsync();
            Assert.True(await _central.SubirLoMarcadoAsync(db) > 0);
        }

        // Primer cuadre del día 1: todo vacío -> cuadra y sin avisos.
        Assert.Equal(ResultadoDelCuadre.Cuadra, (await CuadrarAsync(await ResumenAsync())).Resultado);
        Assert.Empty(await AvisosAsync());

        // Se filtran datos que no suben en la réplica durante el día 1.
        var ruta = _central.Replicas.RutaDe(Sucursal);
        await using (var replica = await _central.Replicas.AbrirAsync(Sucursal, CancellationToken.None))
        {
            await using var cmd = replica.CreateCommand();
            cmd.CommandText = "UPDATE \"Usuarios\" SET \"PinHash\" = $pin, \"IntentosFallidos\" = 2 WHERE \"Id\" = $u; "
                + "UPDATE \"Cajas\" SET \"LlaveHuella\" = $llave WHERE \"Id\" = $c; "
                + "UPDATE \"TrabajosImpresion\" SET \"Documento\" = $doc, \"Miniatura\" = $min WHERE \"Id\" = $t;";
            cmd.Parameters.AddWithValue("$pin", PinSecreta);
            cmd.Parameters.AddWithValue("$u", usuarioId.ToString().ToUpperInvariant());
            cmd.Parameters.AddWithValue("$llave", LlaveSecreta);
            cmd.Parameters.AddWithValue("$c", cajaId.ToString().ToUpperInvariant());
            cmd.Parameters.AddWithValue("$doc", DocSecreta);
            cmd.Parameters.AddWithValue("$min", miniatura);
            cmd.Parameters.AddWithValue("$t", trabajoId.ToString().ToUpperInvariant());
            await cmd.ExecuteNonQueryAsync();
        }
        await SinWalAsync(ruta);
        Assert.True(PedazosEn(ruta, miniatura) > 200);

        // Segundo cuadre del mismo día 1: la comprobación corre una vez por día.
        Assert.Equal(ResultadoDelCuadre.Cuadra, (await CuadrarAsync(await ResumenAsync())).Resultado);
        Assert.Empty(await AvisosAsync());

        // Al día siguiente, primer cuadre del día 2: detecta, vacía con secure_delete y deja aviso (solo tabla y columna).
        _central.Reloj.Avanzar(TimeSpan.FromDays(1));
        Assert.Equal(ResultadoDelCuadre.Cuadra, (await CuadrarAsync(await ResumenAsync())).Resultado);

        Assert.Equal(0, PedazosEn(ruta, miniatura));
        var archivoTexto = Encoding.UTF8.GetString(await File.ReadAllBytesAsync(ruta));
        foreach (var secreto in new[] { PinSecreta, LlaveSecreta, DocSecreta })
            Assert.DoesNotContain(secreto, archivoTexto, StringComparison.Ordinal);

        var aviso = Assert.Single(await AvisosAsync());
        Assert.Contains("comprobación diaria", aviso.Texto, StringComparison.Ordinal);
        foreach (var columna in new[] { "Usuarios.PinHash", "Usuarios.IntentosFallidos", "Cajas.LlaveHuella", "TrabajosImpresion.Miniatura", "TrabajosImpresion.Documento" })
            Assert.Contains(columna, aviso.Texto, StringComparison.Ordinal);
        foreach (var secreto in new[] { PinSecreta, LlaveSecreta, DocSecreta })
            Assert.DoesNotContain(secreto, aviso.Texto, StringComparison.Ordinal);
        Assert.All(_central.Registro.Textos, l =>
        {
            Assert.DoesNotContain(PinSecreta, l, StringComparison.Ordinal);
            Assert.DoesNotContain(LlaveSecreta, l, StringComparison.Ordinal);
            Assert.DoesNotContain(DocSecreta, l, StringComparison.Ordinal);
        });

        // Otro cuadre ese mismo día 2 no vuelve a escribir en la réplica.
        await using var testigo = new SqliteConnection(ReplicasDelCentral.Cadena(ruta));
        await testigo.OpenAsync();
        await using var leerVersion = testigo.CreateCommand();
        leerVersion.CommandText = "PRAGMA data_version";
        var antes = (long)(await leerVersion.ExecuteScalarAsync())!;
        Assert.Equal(ResultadoDelCuadre.Cuadra, (await CuadrarAsync(await ResumenAsync())).Resultado);
        Assert.Equal(antes, (long)(await leerVersion.ExecuteScalarAsync())!);
    }

    [Fact]
    public async Task El_cuadre_revisa_las_referencias_entre_tablas_que_suben_y_avisa_cuando_coinciden()
    {
        var deptoFaltante = Guid.NewGuid();
        var productoSuelto = Guid.NewGuid();

        // En la tienda (con FK apagadas, como un dato viejo) hay un producto que apunta a un departamento que no existe, y sube al central.
        await using (var db = _tienda.Contexto())
        {
            await db.Database.ExecuteSqlRawAsync("PRAGMA foreign_keys = OFF;");
            await db.Database.ExecuteSqlAsync($"""
                INSERT INTO "Productos" ("Id", "DepartamentoId", "Nombre", "Tipo", "Impuesto", "Activo", "PorCompletar", "Version", "ModificadoUtc")
                VALUES ({productoSuelto.ToString().ToUpperInvariant()}, {deptoFaltante.ToString().ToUpperInvariant()}, 'Producto suelto', 0, 0, 1, 0, 1, '2026-12-04T00:00:00Z')
                """);
            Assert.True(await _central.SubirLoMarcadoAsync(db) > 0);
        }

        // En una tabla que NO viaja (EnviosAEleventa), ponemos una fila con FK rota en la réplica: no se debe contar.
        await AlterarLaReplicaAsync(
            $"INSERT INTO \"EnviosAEleventa\" (\"Id\", \"Tipo\", \"Estado\", \"VentaId\", \"CreadoUtc\", \"Intentos\", \"Rechazos\", \"FolioRepetido\") "
            + $"VALUES ('{Guid.NewGuid().ToString().ToUpperInvariant()}', 'Venta', 'Pendiente', '{Guid.NewGuid().ToString().ToUpperInvariant()}', '2026-12-04T00:00:00Z', 0, 0, 0)");

        // Las tablas coinciden: el cuadre contesta «cuadra» y avisa de la referencia suelta en el central.
        var respuesta = await CuadrarAsync(await ResumenAsync());
        Assert.Equal(ResultadoDelCuadre.Cuadra, respuesta.Resultado);

        var aviso = Assert.Single(await AvisosAsync(), a => a.Motivo == CuadreDelCentral.AvisoReferenciasSueltas);
        Assert.Equal((Sucursal, (DateTime?)null), (aviso.SucursalId, aviso.ResueltoUtc));
        Assert.Contains("Productos → Departamentos: 1", aviso.Texto, StringComparison.Ordinal);
        Assert.DoesNotContain("EnviosAEleventa", aviso.Texto, StringComparison.Ordinal);
        Assert.DoesNotContain(productoSuelto.ToString(), aviso.Texto, StringComparison.OrdinalIgnoreCase);

        // Cuando llega el departamento que faltaba, el siguiente cuadre resuelve el aviso.
        await CambiarYSubirAsync(
            $"INSERT INTO \"Departamentos\" (\"Id\", \"Nombre\", \"Activo\", \"MargenMinimoCentesimas\", \"Version\", \"ModificadoUtc\") "
            + $"VALUES ('{deptoFaltante.ToString().ToUpperInvariant()}', 'Departamento repuesto', 1, 0, 1, '2026-12-04T00:00:00Z')");
        Assert.Equal(ResultadoDelCuadre.Cuadra, (await CuadrarAsync(await ResumenAsync())).Resultado);
        Assert.NotNull(Assert.Single(await AvisosAsync(), a => a.Motivo == CuadreDelCentral.AvisoReferenciasSueltas).ResueltoUtc);
    }
}
