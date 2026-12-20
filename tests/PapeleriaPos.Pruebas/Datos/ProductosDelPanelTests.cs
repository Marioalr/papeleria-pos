using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using PapeleriaPos.Datos;
using PapeleriaPos.Datos.Central;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Catalogo;
using PapeleriaPos.Nucleo.Central;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Inventario;
using PapeleriaPos.Pruebas.Servicio;

namespace PapeleriaPos.Pruebas.Datos;

/// <summary>
/// Pruebas de datos de P5 Producto (docs/propuestas/central-panel.md, §1, §2, §5 y §6):
/// coincidencia con <see cref="RegistroCatalogo"/> sobre la base original, búsqueda por nombre y código con tope,
/// sin registrar lo buscado, costos/margen/proveedores solo con <c>VerCostosYGanancia</c> y lectura estricta de solo lectura.
/// </summary>
public sealed class ProductosDelPanelTests : IDisposable
{
    private readonly string _carpeta = Path.Combine(Path.GetTempPath(), $"pos-prod-panel-{Guid.NewGuid():N}");
    private readonly RelojDePrueba _reloj = new(new DateTime(2026, 12, 19, 16, 42, 0, DateTimeKind.Utc));
    private readonly RegistroEnMemoria _registro = new();

    public ProductosDelPanelTests() => Directory.CreateDirectory(_carpeta);

    public void Dispose() => ArchivosDePrueba.BorrarCarpeta(_carpeta);

    private async Task<(Guid SucursalId, Guid ProductoId, Guid VarianteId, Guid Epoca, ReplicasDelCentral Replicas, ProductosDelPanel Panel, string RutaOriginal)>
        PrepararConProductoAsync(int extras = 0)
    {
        await CentralDbContext.PrepararAsync(_carpeta);
        var rutaOriginal = Path.Combine(_carpeta, "tienda-original.db");
        var cadenaOriginal = ReplicasDelCentral.Cadena(rutaOriginal);
        var sucursalId = Guid.NewGuid();
        var epoca = Guid.NewGuid();

        var depto = new Departamento { Nombre = "Papelería" };
        var marca = new Marca { Nombre = "Norma" };
        var proveedor = new Proveedor { Nombre = "Distribuidora Alfa" };
        var producto = new Producto
        {
            Nombre = "Cuaderno profesional",
            Departamento = depto,
            Marca = marca,
            Tipo = TipoProducto.Mercancia,
            Impuesto = Impuesto.Iva16,
            Activo = true,
        };
        var variante = new Variante
        {
            Producto = producto,
            Descripcion = "Cuadro chico 100 hojas",
            UnidadBase = UnidadBase.Pieza,
            Activa = true,
        };
        var presentacion = new Presentacion
        {
            Variante = variante,
            Nombre = "Pieza",
            Factor = Cantidad.Unidades(1),
            EsBase = true,
        };
        var codigo = new CodigoBarras
        {
            Presentacion = presentacion,
            Codigo = "7501234567890",
        };
        var precioMenudeo = new Precio
        {
            Variante = variante,
            CantidadMinima = Cantidad.Unidades(1),
            PrecioCentavos = 4500, // $45.00
        };
        var existencia = new Existencia
        {
            SucursalId = sucursalId,
            VarianteId = variante.Id,
            Cantidad = Cantidad.Unidades(12),
            CostoCentavos = 12 * 2850, // promedio: $28.50
        };
        var provVar = new ProveedorVariante
        {
            Proveedor = proveedor,
            VarianteId = variante.Id,
            CodigoProveedor = "ALFA-CUAD-01",
            UltimoCostoCentavos = 2900, // $29.00
            UltimaCompraUtc = _reloj.AhoraUtc.AddDays(-3),
        };
        var mov1 = new MovimientoInventario
        {
            SucursalId = sucursalId,
            VarianteId = variante.Id,
            Tipo = TipoMovimiento.Compra,
            Cantidad = Cantidad.Unidades(15),
            CostoCentavos = 15 * 2850,
            Motivo = "Entrada inicial",
            FechaUtc = _reloj.AhoraUtc.AddDays(-2),
        };
        var mov2 = new MovimientoInventario
        {
            SucursalId = sucursalId,
            VarianteId = variante.Id,
            Tipo = TipoMovimiento.Venta,
            Cantidad = Cantidad.Unidades(-3),
            CostoCentavos = -3 * 2850,
            Motivo = "Mostrador",
            FechaUtc = _reloj.AhoraUtc.AddHours(-2),
        };

        await using (var db = new PosDbContext(BaseDeDatos.Opciones(cadenaOriginal)))
        {
            await db.Database.MigrateAsync();
            db.Departamentos.Add(depto);
            db.Marcas.Add(marca);
            db.Proveedores.Add(proveedor);
            db.Productos.Add(producto);
            db.Variantes.Add(variante);
            db.Presentaciones.Add(presentacion);
            db.CodigosBarras.Add(codigo);
            db.Precios.Add(precioMenudeo);
            db.Existencias.Add(existencia);
            db.ProveedoresVariantes.Add(provVar);
            db.MovimientosInventario.AddRange(mov1, mov2);

            for (var i = 1; i <= extras; i++)
            {
                var pExtra = new Producto
                {
                    Nombre = $"Pluma tinta azul {i:D3}",
                    Departamento = depto,
                    Tipo = TipoProducto.Mercancia,
                    Impuesto = Impuesto.Iva16,
                    Activo = true,
                };
                var vExtra = new Variante
                {
                    Producto = pExtra,
                    Descripcion = "Única",
                    UnidadBase = UnidadBase.Pieza,
                    Activa = true,
                };
                var prExtra = new Presentacion
                {
                    Variante = vExtra,
                    Nombre = "Pieza",
                    Factor = Cantidad.Unidades(1),
                    EsBase = true,
                };
                db.Productos.Add(pExtra);
                db.Variantes.Add(vExtra);
                db.Presentaciones.Add(prExtra);
                db.CodigosBarras.Add(new CodigoBarras { Presentacion = prExtra, Codigo = $"750999{i:D6}" });
                db.Precios.Add(new Precio { Variante = vExtra, CantidadMinima = Cantidad.Unidades(1), PrecioCentavos = 1000 + i });
                db.Existencias.Add(new Existencia { SucursalId = sucursalId, VarianteId = vExtra.Id, Cantidad = Cantidad.Unidades(5) });
            }

            await db.SaveChangesAsync();
        }

        // Enlazar la sucursal y crear una réplica idéntica con __Recibido.
        var enlace = new EnlaceDeSucursales(_carpeta, _reloj);
        Assert.IsType<ResultadoDelEnlace.Enlazada>(
            await enlace.EnlazarAsync((await enlace.GenerarCodigoAsync()).Codigo, sucursalId, "Sucursal 2"));

        var replicas = new ReplicasDelCentral(_carpeta, _reloj);
        var rutaReplica = replicas.RutaDe(sucursalId);
        Directory.CreateDirectory(Path.GetDirectoryName(rutaReplica)!);
        await using (var origen = new SqliteConnection(cadenaOriginal))
        {
            await origen.OpenAsync();
            await using var cmd = origen.CreateCommand();
            cmd.CommandText = $"VACUUM INTO '{rutaReplica.Replace("'", "''")}'";
            await cmd.ExecuteNonQueryAsync();
        }
        await using (var rep = new SqliteConnection(ReplicasDelCentral.Cadena(rutaReplica)))
        {
            await rep.OpenAsync();
            await using var cmd = rep.CreateCommand();
            cmd.CommandText = $"""
                CREATE TABLE IF NOT EXISTS "{ReplicasDelCentral.TablaRecibido}" (
                    "Id" INTEGER PRIMARY KEY,
                    "Sucursal" TEXT NOT NULL,
                    "Epoca" TEXT NOT NULL,
                    "Hasta" INTEGER NOT NULL,
                    "RecibidoUtc" TEXT NULL
                );
                INSERT OR REPLACE INTO "{ReplicasDelCentral.TablaRecibido}" ("Id", "Sucursal", "Epoca", "Hasta", "RecibidoUtc")
                VALUES (1, $sucursal, $epoca, 10, $recibido);
                """;
            cmd.Parameters.AddWithValue("$sucursal", sucursalId.ToString("D"));
            cmd.Parameters.AddWithValue("$epoca", epoca.ToString("D"));
            cmd.Parameters.AddWithValue("$recibido", _reloj.AhoraUtc.AddMinutes(-2).ToString("O"));
            await cmd.ExecuteNonQueryAsync();
        }

        var lectura = new LecturaDeReplicas(replicas);
        var logger = LoggerFactory.Create(b => b.AddProvider(_registro)).CreateLogger<ProductosDelPanel>();
        var panel = new ProductosDelPanel(lectura, logger);
        return (sucursalId, producto.Id, variante.Id, epoca, replicas, panel, rutaOriginal);
    }

    private async Task<PaseDelPanel> CrearPaseAsync(Guid sucursalId, bool verCostos)
    {
        var cuentas = new CuentasDelPanel(_carpeta, _reloj);
        var emitida = await cuentas.CrearCuentaAsync($"cuenta-{Guid.NewGuid():N}"[..16]);
        Assert.IsType<ResultadoCambioContrasena.Cambiada>(
            await cuentas.EstablecerContrasenaConTemporalAsync(emitida.Nombre, emitida.Temporal, "ClaveSegura#123"));
        await cuentas.EstablecerPermisosAsync(emitida.Nombre, sucursalId, verSucursal: true, verCostosYGanancia: verCostos);
        return (await cuentas.ArmarPaseAsync(emitida.CuentaId, sucursalId))!;
    }

    [Fact]
    public async Task Buscar_y_ficha_coinciden_con_RegistroCatalogo_sin_registrar_lo_buscado()
    {
        var (sucursalId, productoId, varianteId, _, _, panel, rutaOriginal) = await PrepararConProductoAsync();
        var paseConCostos = await CrearPaseAsync(sucursalId, verCostos: true);

        const string TextoSecreto = "cuaderno profesional secreto";
        var resNombre = await panel.BuscarAsync(paseConCostos, "cuaderno");
        Assert.NotNull(resNombre);
        var item = Assert.Single(resNombre.Productos);
        Assert.Equal(productoId, item.ProductoId);
        Assert.Equal("Cuaderno profesional", item.Nombre);
        Assert.Equal("7501234567890", item.Codigo);
        Assert.Equal(4500, item.PrecioCentavos);
        Assert.Equal(12m, item.Existencia);

        var resCodigo = await panel.BuscarAsync(paseConCostos, "7501234567890");
        Assert.NotNull(resCodigo);
        Assert.Equal(productoId, Assert.Single(resCodigo.Productos).ProductoId);

        _ = await panel.BuscarAsync(paseConCostos, TextoSecreto);
        var mensajes = string.Join("\n", _registro.Textos);
        Assert.DoesNotContain(TextoSecreto, mensajes, StringComparison.OrdinalIgnoreCase);

        // Comparar contra RegistroCatalogo sobre la base original.
        await using var dbOriginal = new PosDbContext(BaseDeDatos.Opciones(ReplicasDelCentral.Cadena(rutaOriginal)));
        var catalogoOriginal = new RegistroCatalogo(dbOriginal);
        var fichaOriginal = await catalogoOriginal.FichaAsync(productoId, sucursalId, conCostos: true);
        var movOriginal = await catalogoOriginal.UltimosMovimientosAsync(varianteId, sucursalId, ProductosDelPanel.MaximoMovimientos);

        var fichaPanel = await panel.FichaAsync(paseConCostos, productoId);
        Assert.NotNull(fichaPanel);
        Assert.True(fichaPanel.ConCostos);
        Assert.Equal(fichaOriginal!.Nombre, fichaPanel.Nombre);
        Assert.Equal("Papelería", fichaPanel.Departamento);
        var vPanel = Assert.Single(fichaPanel.Variantes);
        var vOrig = Assert.Single(fichaOriginal.Variantes);
        Assert.Equal(vOrig.Existencia, vPanel.Existencia);
        Assert.Equal(vOrig.CostoPromedioCentavos, vPanel.CostoPromedioCentavos);
        Assert.Equal(Margen.Calcular(4500, 2850m), vPanel.MargenCentesimas);
        Assert.Single(vPanel.Proveedores);
        Assert.Equal("Distribuidora Alfa", vPanel.Proveedores[0].Proveedor);
        Assert.Equal(2900, vPanel.Proveedores[0].UltimoCostoCentavos);
        Assert.Equal(movOriginal.Count, vPanel.Movimientos.Count);
        Assert.Equal(movOriginal[0].Cantidad, vPanel.Movimientos[0].Cantidad);
        Assert.Equal(movOriginal[0].Existencia, vPanel.Movimientos[0].Existencia);
    }

    [Fact]
    public async Task Sin_permiso_de_costos_no_salen_costos_margen_ni_proveedores()
    {
        var (sucursalId, productoId, _, _, _, panel, _) = await PrepararConProductoAsync();
        var paseSinCostos = await CrearPaseAsync(sucursalId, verCostos: false);

        var ficha = await panel.FichaAsync(paseSinCostos, productoId);
        Assert.NotNull(ficha);
        Assert.False(ficha.ConCostos);
        var v = Assert.Single(ficha.Variantes);
        Assert.Equal(12m, v.Existencia);
        Assert.Null(v.CostoPromedioCentavos);
        Assert.Null(v.UltimoCostoCentavos);
        Assert.Null(v.MargenCentesimas);
        Assert.Empty(v.Proveedores);
    }

    [Fact]
    public async Task Buscar_respeta_el_tope_de_50_por_pagina_y_pagina_correctamente()
    {
        var (sucursalId, _, _, _, _, panel, _) = await PrepararConProductoAsync(extras: 55);
        var pase = await CrearPaseAsync(sucursalId, verCostos: false);

        var p1 = await panel.BuscarAsync(pase, "Pluma", pagina: 1, porPagina: 100);
        Assert.NotNull(p1);
        Assert.Equal(50, p1.PorPagina);
        Assert.Equal(50, p1.Productos.Count);
        Assert.True(p1.HayMas);
        Assert.False(p1.Truncado);

        var p2 = await panel.BuscarAsync(pase, "Pluma", pagina: 2, porPagina: 50);
        Assert.NotNull(p2);
        Assert.Equal(5, p2.Productos.Count);
        Assert.False(p2.HayMas);
        Assert.Empty(p1.Productos.Select(x => x.ProductoId).Intersect(p2.Productos.Select(x => x.ProductoId)));
    }

    [Fact]
    public async Task Leer_no_modifica_la_replica_byte_por_byte_y_producto_inexistente_devuelve_null()
    {
        var (sucursalId, productoId, _, _, replicas, panel, _) = await PrepararConProductoAsync();
        var pase = await CrearPaseAsync(sucursalId, verCostos: true);
        var ruta = replicas.RutaDe(sucursalId);
        var antes = await File.ReadAllBytesAsync(ruta);

        Assert.NotNull(await panel.BuscarAsync(pase, "cuaderno"));
        Assert.NotNull(await panel.FichaAsync(pase, productoId));
        Assert.Null(await panel.FichaAsync(pase, Guid.NewGuid()));

        var despues = await File.ReadAllBytesAsync(ruta);
        Assert.Equal(antes, despues);
    }
}
