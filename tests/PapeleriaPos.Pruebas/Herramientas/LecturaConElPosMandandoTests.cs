using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Datos;
using PapeleriaPos.Eleventa;
using PapeleriaPos.Herramientas.Eleventa;
using PapeleriaPos.Herramientas.Importacion;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Avisos;
using PapeleriaPos.Nucleo.Catalogo;
using PapeleriaPos.Nucleo.Configuracion;
using PapeleriaPos.Nucleo.Importacion;
using PapeleriaPos.Nucleo.Ventas;
using PapeleriaPos.Pruebas.Datos;

namespace PapeleriaPos.Pruebas.Herramientas;

/// <summary>
/// La lectura de eleventa cuando el POS manda en el catálogo (central-catalogo-unico.md, decisión 4, paso A4): no pisa lo de aquí, lo
/// distinto vuelve a la bandeja (el puente le pone a eleventa lo de aquí) y se avisa, lo dado de alta allá se toma como alta normal, y los
/// departamentos se emparejan por nombre. Las existencias se siguen leyendo igual. Apagado, como siempre.
/// </summary>
public sealed class LecturaConElPosMandandoTests : IAsyncDisposable
{
    private BaseEnMemoria? _base;

    public async ValueTask DisposeAsync()
    {
        if (_base is not null)
            await _base.DisposeAsync();
    }

    private static FilaProducto Producto(int id, string codigo, string descripcion, double precio = 15, double costo = 10, int? departamento = 2,
        bool eliminado = false) =>
        new(id, codigo, descripcion, 'U', 1, costo, precio, 0, departamento, eliminado);

    private static DatosEleventa Datos(IEnumerable<FilaProducto> productos, IEnumerable<FilaExistencia>? existencias = null,
        IEnumerable<FilaDepartamento>? departamentos = null) => new()
    {
        Departamentos = departamentos?.ToList() ?? [new(2, "Papelería", true), new(5, "Escolar", true)],
        Productos = productos.ToList(),
        Existencias = existencias?.ToList() ?? [],
        Promociones = [],
    };

    /// <summary>Importada de eleventa, con el POS mandando y lo de hoy ya puesto en la bandeja y mandado (la marca ya avanzó).</summary>
    private async Task ImportadaAsync(DatosEleventa inicial, bool posManda = true)
    {
        _base = await BaseEnMemoria.CrearAsync();
        await using (var lote = _base.Contexto())
            await GuardadoLote.GuardarAsync(ImportadorEleventa.Importar(inicial), lote);
        await using var db = _base.Contexto();
        foreach (var sucursal in await db.Sucursales.ToListAsync())
            db.ConfiguracionesSucursal.Add(new ConfiguracionSucursal { SucursalId = sucursal.Id, ElPosMandaEnElCatalogo = posManda });
        await db.SaveChangesAsync();
        if (!posManda)
            return;
        await CatalogoParaEleventa.EncolarAsync(db, Ahora);
        foreach (var envio in await db.EnviosAEleventa.ToListAsync())
            envio.Estado = EstadoEnvioEleventa.Enviada;
        await db.SaveChangesAsync();
    }

    private DateTime Ahora => _base!.Reloj.GetUtcNow().UtcDateTime;

    private async Task<ResultadoSincronizacion> LeerAsync(DatosEleventa e)
    {
        await using var db = _base!.Contexto();
        return await SincronizacionEleventa.AplicarAsync(db, e, Ahora);
    }

    private static async Task<Variante> VarianteAsync(PosDbContext db, string codigo) =>
        await db.Variantes.Include(v => v.Producto).SingleAsync(v => v.Id == db.CodigosBarras.Where(c => c.Codigo == codigo).Select(c => c.Presentacion!.VarianteId).Single());

    private static async Task<long> MenudeoAsync(PosDbContext db, Guid variante) =>
        (await db.Precios.SingleAsync(p => p.VarianteId == variante && p.PresentacionId == null && p.SucursalId == null && p.CantidadMinima == Cantidad.Piezas(1)))
        .PrecioCentavos;

    private static Task<List<Guid>> EnLaBandejaAsync(PosDbContext db) =>
        db.EnviosAEleventa.Where(e => e.Tipo == TipoEnvioEleventa.Producto && e.Estado == EstadoEnvioEleventa.Pendiente).Select(e => e.VarianteId!.Value).ToListAsync();

    [Fact]
    public async Task Lo_cambiado_en_eleventa_no_se_toma_vuelve_a_la_bandeja_y_se_avisa()
    {
        await ImportadaAsync(Datos([Producto(1, "A1", "Goma blanca", precio: 8), Producto(2, "B2", "Lápiz", precio: 6)]));

        var r = await LeerAsync(Datos([Producto(1, "A1-N", "Goma blanca Pelikan", precio: 9.5, costo: 4.4, departamento: 5), Producto(2, "B2", "Lápiz", precio: 6)]));

        Assert.Equal((0, 0, 0), (r.Cambiados, r.Precios, r.Costos));
        Assert.Equal(1, r.Avisos[SincronizacionEleventa.AvisoCambiadoEnEleventa]);
        await using var db = _base!.Contexto();
        var goma = await VarianteAsync(db, "A1");
        Assert.Equal(("Goma blanca", 800L), (goma.Producto!.Nombre, await MenudeoAsync(db, goma.Id)));
        Assert.Equal([goma.Id], await EnLaBandejaAsync(db));
    }

    [Fact]
    public async Task Lo_cambiado_aqui_que_todavia_no_llega_alla_no_es_un_cambio_de_eleventa()
    {
        var datos = Datos([Producto(1, "A1", "Goma blanca", precio: 8)]);
        await ImportadaAsync(datos);
        await using (var db = _base!.Contexto())
        {
            var goma = await VarianteAsync(db, "A1");
            (await db.Precios.SingleAsync(p => p.VarianteId == goma.Id)).PrecioCentavos = 900;
            await db.SaveChangesAsync();
        }

        var r = await LeerAsync(datos);

        Assert.False(r.Avisos.ContainsKey(SincronizacionEleventa.AvisoCambiadoEnEleventa));
        await using var lectura = _base.Contexto();
        Assert.Equal(900L, await MenudeoAsync(lectura, (await VarianteAsync(lectura, "A1")).Id));
    }

    [Fact]
    public async Task Lo_eliminado_en_eleventa_sigue_aqui_y_vuelve_a_la_bandeja()
    {
        await ImportadaAsync(Datos([Producto(1, "A1", "Goma blanca"), Producto(2, "B2", "Lápiz")]));

        // Uno eliminado allá y otro que ya ni viene.
        var r = await LeerAsync(Datos([Producto(1, "A1-XYZ", "Goma blanca", eliminado: true)]));

        Assert.Equal(0, r.Desactivados);
        Assert.Equal(2, r.Avisos[SincronizacionEleventa.AvisoCambiadoEnEleventa]);
        await using var db = _base!.Contexto();
        Assert.True(await db.Variantes.AllAsync(v => v.Activa));
        Assert.Equal(2, (await EnLaBandejaAsync(db)).Count);
    }

    [Fact]
    public async Task Lo_dado_de_alta_en_eleventa_se_toma_aqui_y_se_avisa()
    {
        await ImportadaAsync(Datos([Producto(1, "A1", "Goma blanca")]));

        var r = await LeerAsync(Datos([Producto(1, "A1", "Goma blanca"), Producto(7, "7509876543210", "Folder carta", precio: 4.5, departamento: 5)],
            existencias: [new(7, 20)]));

        Assert.Equal(1, r.Nuevos);
        Assert.Equal(1, r.Avisos[SincronizacionEleventa.AvisoAdoptado]);
        await using var db = _base!.Contexto();
        var folder = await VarianteAsync(db, "7509876543210");
        Assert.Equal(("Folder carta", 450L), (folder.Producto!.Nombre, await MenudeoAsync(db, folder.Id)));
        // Su existencia llega como siempre: el inventario no cambia con el interruptor.
        Assert.Equal(Cantidad.Piezas(20), (await db.Existencias.SingleAsync(x => x.VarianteId == folder.Id)).Cantidad);
    }

    [Fact]
    public async Task Lo_dado_de_alta_alla_con_el_codigo_de_uno_de_aqui_es_el_mismo()
    {
        await ImportadaAsync(Datos([Producto(1, "A1", "Goma blanca")]));
        Guid lapiz;
        await using (var db = _base!.Contexto())
        {
            // Un alta de aquí que todavía no llega a eleventa.
            var departamento = await db.Departamentos.FirstAsync();
            var producto = new Producto { Nombre = "Lápiz bicolor", DepartamentoId = departamento.Id };
            var variante = new Variante { ProductoId = producto.Id };
            var pieza = new Presentacion { VarianteId = variante.Id, Nombre = "Pieza", EsBase = true };
            pieza.Codigos.Add(new CodigoBarras { Codigo = "LAP-BI" });
            db.AddRange(producto, variante, pieza, new Precio { VarianteId = variante.Id, PrecioCentavos = 850 });
            await db.SaveChangesAsync();
            lapiz = variante.Id;
        }

        var r = await LeerAsync(Datos([Producto(1, "A1", "Goma blanca"), Producto(8, "LAP-BI", "Lapiz bicolor", precio: 8)]));

        Assert.Equal(0, r.Nuevos);
        Assert.Equal(1, r.Avisos[SincronizacionEleventa.AvisoEmparejado]);
        await using var lectura = _base.Contexto();
        Assert.Equal(8, await CatalogoParaEleventa.ProductoDeEleventaAsync(lectura, lapiz));
        Assert.Equal(("Lápiz bicolor", 850L), ((await VarianteAsync(lectura, "LAP-BI")).Producto!.Nombre, await MenudeoAsync(lectura, lapiz)));
        Assert.Contains(lapiz, await EnLaBandejaAsync(lectura));
    }

    [Fact]
    public async Task El_departamento_que_faltaba_se_empareja_al_aparecer_alla()
    {
        await ImportadaAsync(Datos([Producto(1, "A1", "Goma blanca")]));
        Guid arte, sucursal;
        await using (var db = _base!.Contexto())
        {
            // Un departamento nuevo de aquí (2026-11-07), con la goma, y el aviso de que falta allá.
            var nuevo = new Departamento { Nombre = "Arte y manualidades" };
            db.Departamentos.Add(nuevo);
            var goma = await VarianteAsync(db, "A1");
            goma.Producto!.DepartamentoId = nuevo.Id;
            sucursal = (await db.Sucursales.FirstAsync()).Id;
            await new RegistroAvisos(db).PonerAsync(new AvisoNuevo(sucursal, ModulosDeAvisos.Eleventa.Clave,
                $"{CatalogoParaEleventa.ClaveDelDepartamento}{nuevo.Id}", NivelAviso.Atencion, "Falta en eleventa el departamento «Arte y manualidades»"));
            await db.SaveChangesAsync();
            foreach (var envio in await db.EnviosAEleventa.ToListAsync())
                envio.Estado = EstadoEnvioEleventa.Enviada;
            await CatalogoParaEleventa.EncolarAsync(db, Ahora);
            foreach (var envio in await db.EnviosAEleventa.ToListAsync())
                envio.Estado = EstadoEnvioEleventa.Enviada;
            await db.SaveChangesAsync();
            arte = nuevo.Id;
        }

        // Lo dieron de alta en eleventa, como pide el aviso.
        await LeerAsync(Datos([Producto(1, "A1", "Goma blanca")],
            departamentos: [new(2, "Papelería", true), new(5, "Escolar", true), new(14, "ARTE Y MANUALIDADES", true)]));

        await using var lectura = _base.Contexto();
        Assert.Equal("14", await lectura.MapeosImportacion.Where(m => m.Entidad == nameof(Departamento) && m.IdNuevo == arte).Select(m => m.IdOrigen).SingleAsync());
        Assert.Equal([(await VarianteAsync(lectura, "A1")).Id], await EnLaBandejaAsync(lectura));
        Assert.False(await lectura.Avisos.AnyAsync(a => a.RetiradoUtc == null));
    }

    [Fact]
    public async Task Apagado_la_lectura_toma_lo_de_eleventa_como_siempre()
    {
        await ImportadaAsync(Datos([Producto(1, "A1", "Goma blanca", precio: 8)]), posManda: false);

        var r = await LeerAsync(Datos([Producto(1, "A1", "Goma blanca Pelikan", precio: 9.5)]));

        Assert.Equal((1, 1), (r.Cambiados, r.Precios));
        Assert.False(r.Avisos.ContainsKey(SincronizacionEleventa.AvisoCambiadoEnEleventa));
        await using var db = _base!.Contexto();
        var goma = await VarianteAsync(db, "A1");
        Assert.Equal(("Goma blanca Pelikan", 950L), (goma.Producto!.Nombre, await MenudeoAsync(db, goma.Id)));
        Assert.Empty(await db.EnviosAEleventa.ToListAsync());
    }

    [Fact]
    public async Task Al_dejar_de_mandar_lo_pendiente_se_descarta_y_al_volver_entra_todo()
    {
        await ImportadaAsync(Datos([Producto(1, "A1", "Goma blanca"), Producto(2, "B2", "Lápiz")]));
        await using var db = _base!.Contexto();
        var goma = await VarianteAsync(db, "A1");
        (await db.Precios.SingleAsync(p => p.VarianteId == goma.Id)).PrecioCentavos = 1700;
        await db.SaveChangesAsync();
        Assert.Equal(1, await CatalogoParaEleventa.EncolarAsync(db, Ahora));

        await CatalogoParaEleventa.SoltarAsync(db);
        await db.SaveChangesAsync();

        Assert.Empty(await EnLaBandejaAsync(db));
        Assert.Equal(EstadoEnvioEleventa.Descartada, (await db.EnviosAEleventa.SingleAsync(e => e.VarianteId == goma.Id && e.Estado != EstadoEnvioEleventa.Enviada)).Estado);
        // Se prende otra vez: la primera pasada, con todo (los dos productos y los dos departamentos emparejados).
        Assert.Equal(4, await CatalogoParaEleventa.EncolarAsync(db, Ahora));
    }

    [Fact]
    public async Task Lo_que_quedo_por_revisar_no_se_vuelve_a_poner_ni_avisa_en_cada_lectura()
    {
        await ImportadaAsync(Datos([Producto(1, "A1", "Goma blanca", precio: 8)]));
        await using (var db = _base!.Contexto())
        {
            // El puente lo dejó por revisar (allá tiene otro código).
            db.EnviosAEleventa.Add(new EnvioAEleventa
            {
                Tipo = TipoEnvioEleventa.Producto, VarianteId = (await VarianteAsync(db, "A1")).Id, CreadoUtc = Ahora.AddMinutes(1), Estado = EstadoEnvioEleventa.PorRevisar,
            });
            await db.SaveChangesAsync();
        }
        var distinto = Datos([Producto(1, "A1", "Goma Pelikan", precio: 9)]);

        var primera = await LeerAsync(distinto);
        var segunda = await LeerAsync(distinto);

        Assert.False(primera.Avisos.ContainsKey(SincronizacionEleventa.AvisoCambiadoEnEleventa));
        Assert.False(segunda.Avisos.ContainsKey(SincronizacionEleventa.AvisoCambiadoEnEleventa));
        await using var lectura = _base.Contexto();
        Assert.Empty(await EnLaBandejaAsync(lectura));
        Assert.Equal(1, await lectura.EnviosAEleventa.CountAsync(e => e.Estado == EstadoEnvioEleventa.PorRevisar));
    }

    [Fact]
    public async Task El_mismo_codigo_con_otro_nombre_no_se_empareja_ni_se_toma()
    {
        await ImportadaAsync(Datos([Producto(1, "A1", "Goma blanca")]));
        await using (var db = _base!.Contexto())
        {
            var departamento = await db.Departamentos.FirstAsync();
            var producto = new Producto { Nombre = "Lápiz bicolor", DepartamentoId = departamento.Id };
            var variante = new Variante { ProductoId = producto.Id };
            var pieza = new Presentacion { VarianteId = variante.Id, Nombre = "Pieza", EsBase = true };
            pieza.Codigos.Add(new CodigoBarras { Codigo = "LAP-BI" });
            db.AddRange(producto, variante, pieza, new Precio { VarianteId = variante.Id, PrecioCentavos = 850 });
            await db.SaveChangesAsync();
        }

        var r = await LeerAsync(Datos([Producto(1, "A1", "Goma blanca"), Producto(8, "LAP-BI", "Cuaderno rayado", precio: 30)]));

        Assert.Equal(0, r.Nuevos);
        Assert.Equal(1, r.Avisos[SincronizacionEleventa.AvisoMismoCodigoOtroNombre]);
        await using var lectura = _base.Contexto();
        Assert.False(await lectura.MapeosImportacion.AnyAsync(m => m.Entidad == nameof(Variante) && m.IdOrigen == "8"));
        Assert.False(await lectura.Productos.AnyAsync(p => p.Nombre == "Cuaderno rayado"));
    }

    [Fact]
    public async Task El_ensayo_en_seco_dice_que_cambiaria_sin_escribir()
    {
        await ImportadaAsync(Datos([Producto(1, "A1", "Goma blanca", precio: 8), Producto(2, "B2", "Lápiz", precio: 6), Producto(3, "C3", "Regla", precio: 12)]));
        await using (var db = _base!.Contexto())
        {
            var departamento = await db.Departamentos.FirstAsync();
            var producto = new Producto { Nombre = "Tijeras", DepartamentoId = departamento.Id };
            var variante = new Variante { ProductoId = producto.Id };
            var pieza = new Presentacion { VarianteId = variante.Id, Nombre = "Pieza", EsBase = true };
            pieza.Codigos.Add(new CodigoBarras { Codigo = "TIJ-1" });
            db.AddRange(producto, variante, pieza, new Precio { VarianteId = variante.Id, PrecioCentavos = 2500 });
            (await db.Precios.SingleAsync(p => p.VarianteId == db.CodigosBarras.Where(c => c.Codigo == "A1").Select(c => c.Presentacion!.VarianteId).Single())).PrecioCentavos = 900;
            (await VarianteAsync(db, "C3")).Producto!.Activo = false;
            await db.SaveChangesAsync();
        }
        var alla = Datos([Producto(1, "A1", "Goma blanca", precio: 8), Producto(2, "B2-OTRO", "Lápiz", precio: 6), Producto(3, "C3", "Regla", precio: 12)]);
        int envios;
        await using (var db = _base.Contexto())
            envios = await db.EnviosAEleventa.CountAsync();

        await using var lectura = _base.Contexto();
        var r = await CatalogoParaEleventa.EnsayoAsync(lectura, alla);

        Assert.Equal((1, 1, 1, 1), (r.Altas, r.Cambios, r.Bajas, r.PorRevisar));
        Assert.Contains(r.Ejemplos, x => x.StartsWith("Alta: Tijeras", StringComparison.Ordinal));
        Assert.Contains(r.Ejemplos, x => x.StartsWith("Cambio: Goma blanca: precio $8.00 → $9.00", StringComparison.Ordinal));
        Assert.Contains(r.Ejemplos, x => x.Contains("B2-OTRO"));
        Assert.Equal(envios, await lectura.EnviosAEleventa.CountAsync());
    }

    [Fact]
    public async Task No_toma_promociones_ni_mayoreo_y_sigue_ajustando_las_existencias_de_lo_emparejado()
    {
        await ImportadaAsync(Datos([Producto(1, "A1", "Goma blanca", precio: 8)], existencias: [new(1, 5)]));
        int precios, mayoreos;
        await using (var db = _base!.Contexto())
            (precios, mayoreos) = (await db.Precios.CountAsync(), await db.MayoreoPorRevisar.CountAsync());

        // Allá le pusieron mayoreo (F11) y una promoción de 12, y vendieron: la existencia sí llega.
        var alla = new DatosEleventa
        {
            Departamentos = [new(2, "Papelería", true), new(5, "Escolar", true)],
            Productos = [new FilaProducto(1, "A1", "Goma blanca", 'U', 1, 10, 8, 6.5, 2, false)],
            Existencias = [new(1, 3)],
            Promociones = [new FilaPromocion("A1", 12, 6)],
        };
        var r = await LeerAsync(alla);

        Assert.False(r.Avisos.ContainsKey(SincronizacionEleventa.AvisoMayoreoCambiado));
        await using var lectura = _base.Contexto();
        var goma = await VarianteAsync(lectura, "A1");
        Assert.Equal((precios, mayoreos), (await lectura.Precios.CountAsync(), await lectura.MayoreoPorRevisar.CountAsync()));
        Assert.Equal(Cantidad.Piezas(3), (await lectura.Existencias.SingleAsync(x => x.VarianteId == goma.Id)).Cantidad);
    }

    [Fact]
    public async Task Desactivado_aqui_y_activo_alla_vuelve_a_la_bandeja_y_sigue_desactivado()
    {
        await ImportadaAsync(Datos([Producto(1, "A1", "Goma blanca")]));
        await using (var db = _base!.Contexto())
        {
            // Se desactivó aquí y su baja ya se mandó (allá alguien lo volvió a dar de alta, o no se pudo eliminar).
            (await VarianteAsync(db, "A1")).Producto!.Activo = false;
            await db.SaveChangesAsync();
            await CatalogoParaEleventa.EncolarAsync(db, Ahora);
            foreach (var envio in await db.EnviosAEleventa.ToListAsync())
                envio.Estado = EstadoEnvioEleventa.Enviada;
            await db.SaveChangesAsync();
        }

        var r = await LeerAsync(Datos([Producto(1, "A1", "Goma blanca")]));

        Assert.Equal(1, r.Avisos[SincronizacionEleventa.AvisoCambiadoEnEleventa]);
        await using var lectura = _base.Contexto();
        var goma = await VarianteAsync(lectura, "A1");
        Assert.False(goma.Producto!.Activo);
        Assert.Equal([goma.Id], await EnLaBandejaAsync(lectura));
    }

    [Fact]
    public async Task No_empareja_un_departamento_desactivado_en_eleventa()
    {
        await ImportadaAsync(Datos([Producto(1, "A1", "Goma blanca")]));
        Guid arte;
        await using (var db = _base!.Contexto())
        {
            var nuevo = new Departamento { Nombre = "Arte" };
            db.Departamentos.Add(nuevo);
            await db.SaveChangesAsync();
            arte = nuevo.Id;
        }

        await LeerAsync(Datos([Producto(1, "A1", "Goma blanca")],
            departamentos: [new(2, "Papelería", true), new(5, "Escolar", true), new(14, "Arte", false)]));

        await using var lectura = _base.Contexto();
        Assert.False(await lectura.MapeosImportacion.AnyAsync(m => m.Entidad == nameof(Departamento) && m.IdNuevo == arte));
    }

    [Fact]
    public async Task Con_dos_departamentos_de_alla_para_uno_de_aqui_compara_con_el_mismo_que_pone_el_puente()
    {
        await ImportadaAsync(Datos([Producto(1, "A1", "Goma blanca")]));
        await using (var db = _base!.Contexto())
        {
            // Papelería (el 2 de allá) también quedó emparejada con el 1: el puente usa el de número más bajo.
            var papeleria = await db.MapeosImportacion.SingleAsync(m => m.Entidad == nameof(Departamento) && m.IdOrigen == "2");
            db.MapeosImportacion.Add(new MapeoImportacion { Origen = "eleventa", Entidad = nameof(Departamento), IdOrigen = "1", IdNuevo = papeleria.IdNuevo });
            await db.SaveChangesAsync();
        }
        var departamentos = new List<FilaDepartamento> { new(1, "Papeleria", true), new(2, "Papelería", true), new(5, "Escolar", true) };

        // En el 1, como lo dejó el puente: no es un cambio de allá. En el 2: sí.
        var r = await LeerAsync(Datos([Producto(1, "A1", "Goma blanca", departamento: 1)], departamentos: departamentos));
        Assert.False(r.Avisos.ContainsKey(SincronizacionEleventa.AvisoCambiadoEnEleventa));
        r = await LeerAsync(Datos([Producto(1, "A1", "Goma blanca", departamento: 2)], departamentos: departamentos));
        Assert.Equal(1, r.Avisos[SincronizacionEleventa.AvisoCambiadoEnEleventa]);
    }

    [Fact]
    public async Task Con_el_mas_bajo_borrado_alla_compara_con_el_siguiente_activo()
    {
        await ImportadaAsync(Datos([Producto(1, "A1", "Goma blanca")]));
        await using (var db = _base!.Contexto())
        {
            // Papelería (el 2) también quedó emparejada con el 1, que allá se borró: el puente usa el 2.
            var papeleria = await db.MapeosImportacion.SingleAsync(m => m.Entidad == nameof(Departamento) && m.IdOrigen == "2");
            db.MapeosImportacion.Add(new MapeoImportacion { Origen = "eleventa", Entidad = nameof(Departamento), IdOrigen = "1", IdNuevo = papeleria.IdNuevo });
            await db.SaveChangesAsync();
        }
        var departamentos = new List<FilaDepartamento> { new(1, "Papeleria Eliminado 01/12/2026 10:00:00", false), new(2, "Papelería", true), new(5, "Escolar", true) };

        var r = await LeerAsync(Datos([Producto(1, "A1", "Goma blanca", departamento: 2)], departamentos: departamentos));

        Assert.False(r.Avisos.ContainsKey(SincronizacionEleventa.AvisoCambiadoEnEleventa));
    }

    [Fact]
    public async Task El_ensayo_cuenta_como_el_puente()
    {
        await ImportadaAsync(Datos([Producto(1, "A1", "Goma blanca")]));
        await using (var db = _base!.Contexto())
        {
            var papeleria = await db.Departamentos.SingleAsync(d => d.Nombre == "Papelería");
            var largo = new Departamento { Nombre = "Arte y manualidades escolares" };
            db.Departamentos.Add(largo);
            void Nuevo(string nombre, string? codigo, Guid departamento, UnidadBase unidad = UnidadBase.Pieza)
            {
                var producto = new Producto { Nombre = nombre, DepartamentoId = departamento };
                var variante = new Variante { ProductoId = producto.Id, UnidadBase = unidad };
                var pieza = new Presentacion { VarianteId = variante.Id, Nombre = "Pieza", EsBase = true };
                if (codigo is not null)
                    pieza.Codigos.Add(new CodigoBarras { Codigo = codigo });
                db.AddRange(producto, variante, pieza, new Precio { VarianteId = variante.Id, PrecioCentavos = 2500 });
            }
            Nuevo("Tijeras", null, papeleria.Id);
            Nuevo("Cinta", "CIN-1", largo.Id);
            Nuevo("Alcohol", "ALC-1", papeleria.Id, UnidadBase.Litro);
            // Renombrado aquí (allá sigue «Papelería»), y Escolar desactivado después de encender.
            papeleria.Nombre = "Papelería fina";
            (await db.Departamentos.SingleAsync(d => d.Nombre == "Escolar")).Activo = false;
            await db.SaveChangesAsync();
        }
        await using var lectura = _base.Contexto();

        // Sin «- Sin Departamento -» allá: la cinta (su departamento no cabe) no tiene dónde quedar.
        var sinElSuyo = await CatalogoParaEleventa.EnsayoAsync(lectura, Datos([Producto(1, "A1", "Goma blanca")]));
        Assert.Equal((0, 1, 1), (sinElSuyo.Altas, sinElSuyo.DepartamentosRenombrados, sinElSuyo.DepartamentosBorrados));
        // Las tijeras (sin código), el alcohol (alta por litro), el departamento largo y la cinta.
        Assert.Equal(4, sinElSuyo.PorRevisar);
        Assert.Contains(sinElSuyo.Ejemplos, x => x.Contains("Tijeras (sin código)"));
        Assert.Contains(sinElSuyo.Ejemplos, x => x.Contains("Cinta (sin «- Sin Departamento -»"));
        Assert.Contains(sinElSuyo.Ejemplos, x => x.Contains("Departamento renombrado: «Papelería» → «Papelería fina»"));

        // Con él, la cinta se da de alta (en el «- Sin Departamento -»).
        var conElSuyo = await CatalogoParaEleventa.EnsayoAsync(lectura, Datos([Producto(1, "A1", "Goma blanca")],
            departamentos: [new(1, "- Sin Departamento -", true), new(2, "Papelería", true), new(5, "Escolar", true)]));
        Assert.Equal((1, 3), (conElSuyo.Altas, conElSuyo.PorRevisar));
    }

    [Fact]
    public async Task No_empareja_un_departamento_desactivado_aqui()
    {
        await ImportadaAsync(Datos([Producto(1, "A1", "Goma blanca")]));
        Guid regalos;
        await using (var db = _base!.Contexto())
        {
            var nuevo = new Departamento { Nombre = "Regalos", Activo = false };
            db.Departamentos.Add(nuevo);
            await db.SaveChangesAsync();
            regalos = nuevo.Id;
        }

        await LeerAsync(Datos([Producto(1, "A1", "Goma blanca")],
            departamentos: [new(2, "Papelería", true), new(5, "Escolar", true), new(14, "Regalos", true)]));

        // Emparejado, cualquier cambio después lo borraría allá: no se empareja.
        await using var lectura = _base.Contexto();
        Assert.False(await lectura.MapeosImportacion.AnyAsync(m => m.Entidad == nameof(Departamento) && m.IdNuevo == regalos));
    }

    [Fact]
    public async Task El_ensayo_no_renombra_un_especial_usa_el_codigo_de_fabrica_y_el_sin_departamento_emparejado()
    {
        await ImportadaAsync(Datos([Producto(1, "A1", "Goma blanca")],
            departamentos: [new(2, "Papelería", true), new(5, "Escolar", true), new(9, "Productos Comunes", true)]));
        await using (var db = _base!.Contexto())
        {
            // «Productos Comunes» renombrado aquí; un producto con dos códigos (el de fábrica no es el primero por orden) en el «Sin departamento»
            // de aquí, emparejado con uno activo de allá que no se llama así (el 12).
            (await db.Departamentos.SingleAsync(d => d.Nombre == "Productos Comunes")).Nombre = "Varios";
            var sin = new Departamento { Nombre = "Sin departamento" };
            db.Departamentos.Add(sin);
            db.MapeosImportacion.Add(new MapeoImportacion { Origen = "eleventa", Entidad = nameof(Departamento), IdOrigen = "12", IdNuevo = sin.Id });
            var producto = new Producto { Nombre = "Tijeras", DepartamentoId = sin.Id };
            var variante = new Variante { ProductoId = producto.Id };
            var pieza = new Presentacion { VarianteId = variante.Id, Nombre = "Pieza", EsBase = true };
            pieza.Codigos.Add(new CodigoBarras { Codigo = "A-TIJ", Origen = OrigenCodigo.Interno });
            pieza.Codigos.Add(new CodigoBarras { Codigo = "7501234567895", Origen = OrigenCodigo.Fabrica });
            db.AddRange(producto, variante, pieza, new Precio { VarianteId = variante.Id, PrecioCentavos = 2500 });
            await db.SaveChangesAsync();
        }
        await using var lectura = _base.Contexto();

        // Allá no hay «- Sin Departamento -», pero el de aquí tiene su emparejado activo (el 12): las tijeras sí se dan de alta.
        var r = await CatalogoParaEleventa.EnsayoAsync(lectura, Datos([Producto(1, "A1", "Goma blanca")],
            departamentos: [new(2, "Papelería", true), new(5, "Escolar", true), new(9, "Productos Comunes", true), new(12, "General", true)]));

        Assert.Equal((1, 0, 1), (r.Altas, r.DepartamentosRenombrados, r.PorRevisar));
        Assert.Contains(r.Ejemplos, x => x == "Alta: Tijeras (7501234567895)");
        Assert.Contains(r.Ejemplos, x => x.Contains("«Productos Comunes» es un departamento especial"));
    }
}
