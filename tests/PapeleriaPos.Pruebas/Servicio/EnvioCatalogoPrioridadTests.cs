using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Datos;
using PapeleriaPos.Eleventa;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Catalogo;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Ventas;
using PapeleriaPos.Pruebas.Datos;
using PapeleriaPos.Servicio;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// Nota baja del #362 (<see cref="EnvioVentasEleventa"/>): cuando la primera pasada dejó miles de productos ya existentes en la bandeja,
/// una edición real hecha en el POS (por ejemplo un cambio de precio sobre un producto de esa cola o sobre otro ya mapeado) se adelanta a
/// los renglones de la primera pasada que nadie tocó, manteniendo siempre primero los productos nuevos y después las ventas.
/// </summary>
public sealed class EnvioCatalogoPrioridadTests : IDisposable
{
    private readonly string _carpeta = Directory.CreateTempSubdirectory("pos-prioridad-catalogo-").FullName;

    public void Dispose() => ArchivosDePrueba.BorrarCarpeta(_carpeta);

    [Fact]
    public async Task Ediciones_reales_en_el_POS_se_adelantan_a_renglones_sin_tocar_de_la_primera_pasada()
    {
        var reloj = new RelojDePrueba(new DateTime(2026, 12, 10, 14, 0, 0, DateTimeKind.Utc));
        var ruta = Path.Combine(_carpeta, "pos.db");
        await BasePlantilla.CopiarAAsync(ruta);

        PosDbContext Abrir() => new(BaseDeDatos.Opciones($"Data Source={ruta};Pooling=False"))
        {
            Reloj = reloj,
            Interruptor = new InterruptorDePrueba(),
        };

        var variantes = new List<Guid>();
        Guid nuevaVarianteId;
        await using (var db = Abrir())
        {
            await BaseDeDatos.PrepararAsync(db);
            var depto = new Departamento { Nombre = "Papelería" };
            db.Departamentos.Add(depto);
            for (var i = 1; i <= 62; i++)
            {
                var prod = new Producto { Nombre = $"Artículo {i:000}", DepartamentoId = depto.Id, Tipo = TipoProducto.Mercancia };
                var var_ = new Variante { ProductoId = prod.Id };
                var pres = new Presentacion { VarianteId = var_.Id, Nombre = "Pieza", EsBase = true, Factor = Cantidad.Unidades(1) };
                var precio = new Precio { VarianteId = var_.Id, CantidadMinima = Cantidad.Unidades(1), PrecioCentavos = 1000 };
                db.Productos.Add(prod);
                db.Variantes.Add(var_);
                db.Presentaciones.Add(pres);
                db.Precios.Add(precio);
                db.MapeosImportacion.Add(new PapeleriaPos.Nucleo.Importacion.MapeoImportacion
                {
                    Origen = SincronizacionEleventa.Origen,
                    Entidad = nameof(Variante),
                    IdOrigen = (1000 + i).ToString(),
                    IdNuevo = var_.Id,
                });
                variantes.Add(var_.Id);
            }
            var nuevoProd = new Producto { Nombre = "Artículo nuevo sin mapear", DepartamentoId = depto.Id, Tipo = TipoProducto.Mercancia };
            var nuevaVar = new Variante { ProductoId = nuevoProd.Id };
            nuevaVarianteId = nuevaVar.Id;
            db.Productos.Add(nuevoProd);
            db.Variantes.Add(nuevaVar);
            using (db.SinEncolarElCatalogo())
                await db.SaveChangesAsync();
        }

        // 1 hora después: primera pasada encola 60 variantes existentes en bruto (sin editarlas).
        reloj.Avanzar(TimeSpan.FromHours(1));
        var primeraPasada = variantes.Take(60).ToList();
        var editadaYaEnCola = variantes[58];
        var editadaNueva = variantes[61];
        await using (var db = Abrir())
        {
            await BandejaDelCatalogo.PonerAsync(db, primeraPasada, reloj.GetUtcNow().UtcDateTime);
            await db.SaveChangesAsync();
        }

        // 5 minutos después: el usuario cambia el precio en el POS de una variante que ya esperaba en primera pasada y de otra que no estaba,
        // además entra un alta nueva (sin mapear en eleventa).
        reloj.Avanzar(TimeSpan.FromMinutes(5));
        await using (var db = Abrir())
        {
            var p1 = await db.Precios.SingleAsync(p => p.VarianteId == editadaYaEnCola && p.SucursalId == null);
            p1.PrecioCentavos = 1550;
            var p2 = await db.Precios.SingleAsync(p => p.VarianteId == editadaNueva && p.SucursalId == null);
            p2.PrecioCentavos = 2200;
            await BandejaDelCatalogo.PonerAsync(db, [nuevaVarianteId], reloj.GetUtcNow().UtcDateTime);
            await db.SaveChangesAsync();
        }

        await using var lectura = Abrir();
        var orden = await EnvioVentasEleventa.OrdenarPendientesAsync(lectura);

        // 1) Primero el producto nuevo (alta), 2) luego las dos ediciones reales del POS, 3) al final los 59 renglones sin tocar de primera pasada.
        Assert.Equal(nuevaVarianteId, orden[0].VarianteId);
        var siguientesDos = orden.Skip(1).Take(2).Select(e => e.VarianteId!.Value).ToHashSet();
        Assert.Equal([editadaYaEnCola, editadaNueva], siguientesDos);
        Assert.Equal(62, orden.Count);
    }
}
