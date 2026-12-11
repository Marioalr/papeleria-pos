using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Datos;
using PapeleriaPos.Datos.Importacion;
using PapeleriaPos.Eleventa;
using PapeleriaPos.Herramientas.Eleventa;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Catalogo;
using PapeleriaPos.Nucleo.Configuracion;
using PapeleriaPos.Nucleo.Importacion;
using PapeleriaPos.Nucleo.Ventas;
using PapeleriaPos.Pruebas.Datos;

namespace PapeleriaPos.Pruebas.Herramientas;

/// <summary>
/// El nombre propio en el POS (terminar el puente, docs/propuestas/puente-terminacion.md, sección 1): la lectura guarda siempre cómo se
/// llama cada variante en eleventa, en los dos modos, y el nombre de aquí lo sigue solo mientras aquí no se renombre. Si cambia en los
/// dos lados, gana el del POS (respuesta del dueño, 2026-12-04). Los ejemplos son inventados.
/// </summary>
public sealed class NombreEnEleventaTests : IAsyncDisposable
{
    private BaseEnMemoria? _base;

    public async ValueTask DisposeAsync()
    {
        if (_base is not null)
            await _base.DisposeAsync();
    }

    private static FilaProducto Producto(int id, string codigo, string descripcion, double precio = 15, int? departamento = 2) =>
        new(id, codigo, descripcion, 'U', 1, 10, precio, 0, departamento, false);

    private static DatosEleventa Datos(params FilaProducto[] productos) => new()
    {
        Departamentos = [new(2, "Papelería", true), new(5, "Escolar", true)],
        Productos = productos.ToList(),
        Existencias = [],
        Promociones = [],
    };

    /// <summary>Importada de eleventa (con o sin el POS mandando en el catálogo): el punto de partida de cada lectura.</summary>
    private async Task ImportadaAsync(DatosEleventa inicial, bool posManda = false)
    {
        _base = await BaseEnMemoria.CrearAsync();
        await using (var lote = _base.Contexto())
            await GuardadoLote.GuardarAsync(ImportadorEleventa.Importar(inicial), lote);
        if (!posManda)
            return;
        await using var db = _base.Contexto();
        foreach (var sucursal in await db.Sucursales.ToListAsync())
            db.ConfiguracionesSucursal.Add(new ConfiguracionSucursal { SucursalId = sucursal.Id, ElPosMandaEnElCatalogo = true });
        await db.SaveChangesAsync();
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

    private static async Task<long> VersionAsync(PosDbContext db) =>
        await db.Secuencias.Where(s => s.Nombre == Secuencia.Catalogo).Select(s => s.Valor).SingleOrDefaultAsync();

    /// <summary>Renombra el producto aquí, como la ficha (sin pasar por la lectura).</summary>
    private async Task RenombrarAsync(string codigo, string nombre)
    {
        await using var db = _base!.Contexto();
        (await VarianteAsync(db, codigo)).Producto!.Nombre = nombre;
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task La_primera_lectura_llena_el_nombre_en_eleventa_sin_contarlo_como_cambio_ni_subir_la_version()
    {
        await ImportadaAsync(Datos(Producto(1, "A1", "Goma blanca"), Producto(2, "B2", "Lápiz HB")));
        long antes;
        await using (var db = _base!.Contexto())
            antes = await VersionAsync(db);

        var r = await LeerAsync(Datos(Producto(1, "A1", "Goma blanca"), Producto(2, "B2", "Lápiz HB")));

        await using var lectura = _base!.Contexto();
        Assert.Equal("Goma blanca", (await VarianteAsync(lectura, "A1")).NombreEnEleventa);
        Assert.Equal("Lápiz HB", (await VarianteAsync(lectura, "B2")).NombreEnEleventa);
        // Llenarlo no es un cambio de eleventa, y no va en la copia de las cajas: la versión no sube.
        Assert.Equal(0, r.Cambiados);
        Assert.Equal(antes, await VersionAsync(lectura));
    }

    [Fact]
    public async Task Mientras_aqui_no_se_renombre_el_nombre_sigue_al_de_eleventa()
    {
        await ImportadaAsync(Datos(Producto(1, "A1", "Goma blanca")));
        await LeerAsync(Datos(Producto(1, "A1", "Goma blanca")));

        // La depuración de nombres sigue llegando: lo corregido en eleventa llega aquí.
        var r = await LeerAsync(Datos(Producto(1, "A1", "  Goma blanca Pelikan ")));

        await using var db = _base!.Contexto();
        var goma = await VarianteAsync(db, "A1");
        Assert.Equal(("Goma blanca Pelikan", "Goma blanca Pelikan"), (goma.Producto!.Nombre, goma.NombreEnEleventa));
        Assert.Equal(1, r.Cambiados);
    }

    [Fact]
    public async Task Recien_migrada_sin_el_nombre_de_eleventa_cuenta_como_no_renombrada_y_lo_sigue()
    {
        await ImportadaAsync(Datos(Producto(1, "A1", "Goma blanca")));

        // La primera lectura después de la migración: el de eleventa ya es otro y aquí no hay ninguno guardado.
        var r = await LeerAsync(Datos(Producto(1, "A1", "Goma blanca Pelikan")));

        await using var db = _base!.Contexto();
        var goma = await VarianteAsync(db, "A1");
        Assert.Equal(("Goma blanca Pelikan", "Goma blanca Pelikan"), (goma.Producto!.Nombre, goma.NombreEnEleventa));
        Assert.Equal(1, r.Cambiados);
    }

    [Fact]
    public async Task Renombrado_aqui_se_queda_el_del_pos_y_solo_se_guarda_el_de_eleventa()
    {
        await ImportadaAsync(Datos(Producto(1, "A1", "GOMA BCA")));
        await LeerAsync(Datos(Producto(1, "A1", "GOMA BCA")));
        await RenombrarAsync("A1", "Goma blanca");

        // Cambia en los dos lados: gana el del POS (respuesta del dueño).
        var r = await LeerAsync(Datos(Producto(1, "A1", "GOMA BCA PELIKAN")));

        await using var db = _base!.Contexto();
        var goma = await VarianteAsync(db, "A1");
        Assert.Equal(("Goma blanca", "GOMA BCA PELIKAN"), (goma.Producto!.Nombre, goma.NombreEnEleventa));
        Assert.Equal(1, r.Cambiados);
        // Y la siguiente lectura sin cambios allá no hace nada.
        Assert.False((await LeerAsync(Datos(Producto(1, "A1", "GOMA BCA PELIKAN")))).HuboCambios);
    }

    [Fact]
    public async Task Los_espacios_de_mas_no_cuentan_como_renombrado()
    {
        await ImportadaAsync(Datos(Producto(1, "A1", "GOMA  BCA")));
        await LeerAsync(Datos(Producto(1, "A1", "GOMA  BCA")));
        await RenombrarAsync("A1", " GOMA BCA ");

        await LeerAsync(Datos(Producto(1, "A1", "GOMA BCA PELIKAN")));

        await using var db = _base!.Contexto();
        Assert.Equal("GOMA BCA PELIKAN", (await VarianteAsync(db, "A1")).Producto!.Nombre);
    }

    [Fact]
    public async Task Con_varias_variantes_solo_se_guarda_el_de_eleventa_de_cada_una()
    {
        await ImportadaAsync(Datos(Producto(1, "A1", "Cuaderno raya"), Producto(2, "B2", "Cuaderno cuadro")));
        await LeerAsync(Datos(Producto(1, "A1", "Cuaderno raya"), Producto(2, "B2", "Cuaderno cuadro")));
        // Agrupadas aquí: «Cuaderno» con «Raya» y «Cuadro».
        await using (var db = _base!.Contexto())
        {
            var raya = await VarianteAsync(db, "A1");
            var cuadro = await VarianteAsync(db, "B2");
            (raya.Producto!.Nombre, raya.Descripcion) = ("Cuaderno", "Raya");
            (cuadro.ProductoId, cuadro.Descripcion) = (raya.ProductoId, "Cuadro");
            cuadro.Producto!.Activo = false;
            await db.SaveChangesAsync();
        }

        var r = await LeerAsync(Datos(Producto(1, "A1", "CUAD RAYA"), Producto(2, "B2", "Cuaderno cuadro")));

        await using var lectura = _base!.Contexto();
        var conRaya = await VarianteAsync(lectura, "A1");
        Assert.Equal(("Cuaderno", "Raya", "CUAD RAYA"), (conRaya.Producto!.Nombre, conRaya.Descripcion, conRaya.NombreEnEleventa));
        Assert.Equal("Cuaderno cuadro", (await VarianteAsync(lectura, "B2")).NombreEnEleventa);
        // Ya no hay nada que avisar: el nombre de eleventa de cada una queda guardado.
        Assert.Equal(1, r.Cambiados);
        Assert.Empty(r.Avisos);
    }

    [Fact]
    public async Task Con_dos_productos_de_eleventa_en_una_variante_manda_el_de_numero_menor()
    {
        await ImportadaAsync(Datos(Producto(5, "A1", "Goma blanca"), Producto(9, "Z9", "Goma blanca vieja")));
        // La depuración juntó el 9 con el 5: el mapeo del 9 apunta a la misma variante.
        await using (var db = _base!.Contexto())
        {
            var goma = await VarianteAsync(db, "A1");
            var vieja = await db.MapeosImportacion.SingleAsync(m => m.Entidad == nameof(Variante) && m.IdOrigen == "9");
            vieja.IdNuevo = goma.Id;
            await db.SaveChangesAsync();
        }

        await LeerAsync(Datos(Producto(5, "A1", "Goma blanca"), Producto(9, "Z9", "Goma blanca vieja")));
        var otra = await LeerAsync(Datos(Producto(5, "A1", "Goma blanca"), Producto(9, "Z9", "Goma blanca vieja")));

        await using var lectura = _base!.Contexto();
        var conGoma = await VarianteAsync(lectura, "A1");
        Assert.Equal(("Goma blanca", "Goma blanca"), (conGoma.Producto!.Nombre, conGoma.NombreEnEleventa));
        // No va y viene entre los dos nombres.
        Assert.Equal(0, otra.Cambiados);
    }

    [Fact]
    public async Task Un_producto_nuevo_de_eleventa_llega_con_su_nombre_en_eleventa()
    {
        await ImportadaAsync(Datos(Producto(1, "A1", "Goma blanca")));

        await LeerAsync(Datos(Producto(1, "A1", "Goma blanca"), Producto(2, "B2", "Folder carta")));

        await using var db = _base!.Contexto();
        var folder = await VarianteAsync(db, "B2");
        Assert.Equal(("Folder carta", "Folder carta"), (folder.Producto!.Nombre, folder.NombreEnEleventa));
    }

    [Fact]
    public async Task Con_el_pos_mandando_se_guarda_el_de_eleventa_sin_tomarlo_ni_volverlo_a_mandar()
    {
        await ImportadaAsync(Datos(Producto(1, "A1", "Goma blanca")), posManda: true);
        await LeerAsync(Datos(Producto(1, "A1", "Goma blanca")));

        var r = await LeerAsync(Datos(Producto(1, "A1", "GOMA BCA")));

        await using var db = _base!.Contexto();
        var goma = await VarianteAsync(db, "A1");
        Assert.Equal(("Goma blanca", "GOMA BCA"), (goma.Producto!.Nombre, goma.NombreEnEleventa));
        // El nombre ya no baja a eleventa: no es «cambiado allá» ni vuelve a la bandeja.
        Assert.False(r.Avisos.ContainsKey(SincronizacionEleventa.AvisoCambiadoEnEleventa));
        Assert.Empty(await db.EnviosAEleventa.Where(e => e.Tipo == TipoEnvioEleventa.Producto && e.Estado == EstadoEnvioEleventa.Pendiente).ToListAsync());
    }

    [Fact]
    public async Task Una_lectura_que_solo_cambia_el_nombre_de_eleventa_sube_al_central_sin_mover_la_copia_ni_encolar_nada()
    {
        await ImportadaAsync(Datos(Producto(1, "A1", "Goma blanca")), posManda: true);
        await LeerAsync(Datos(Producto(1, "A1", "Goma blanca")));
        Guid variante;
        long version;
        await using (var db = _base!.Contexto())
        {
            await BandejaDelCentral.AplicarAsync(db, encendida: true);
            variante = (await VarianteAsync(db, "A1")).Id;
            version = await VersionAsync(db);
            db.PorSubir.RemoveRange(await db.PorSubir.ToListAsync());
            await db.SaveChangesAsync();
        }

        await LeerAsync(Datos(Producto(1, "A1", "GOMA BCA")));

        await using var lectura = _base!.Contexto();
        // Sube al central (como el mapeo): la columna es de las que suben, y la fila de la variante queda marcada.
        Assert.True(LoQueSubeAlCentral.Sube(typeof(Variante), nameof(Variante.NombreEnEleventa)));
        Assert.Contains(await lectura.PorSubir.Select(m => new { m.Tabla, m.Llave }).ToListAsync(),
            m => m.Tabla == "Variantes" && m.Llave == $"[\"{variante.ToString().ToUpperInvariant()}\"]");
        // No va en la copia de las cajas: la versión no sube.
        Assert.Equal(version, await VersionAsync(lectura));
        // Y no encola nada a eleventa: ni la lectura ni la bandeja por versión.
        Assert.Equal(0, await CatalogoParaEleventa.EncolarAsync(lectura, Ahora));
        Assert.False(await lectura.EnviosAEleventa.AnyAsync(e => e.Tipo == TipoEnvioEleventa.Producto && e.Estado == EstadoEnvioEleventa.Pendiente));
    }

    [Fact]
    public void Renombrado_aqui_se_compara_sin_espacios_de_mas_y_sin_nombre_guardado_no_cuenta()
    {
        Assert.False(NombresConEleventa.RenombradoAqui("Goma blanca", null));
        Assert.False(NombresConEleventa.RenombradoAqui("Goma blanca", "  "));
        Assert.False(NombresConEleventa.RenombradoAqui(" Goma  blanca ", "Goma blanca"));
        Assert.True(NombresConEleventa.RenombradoAqui("Goma Blanca", "Goma blanca"));
        Assert.Equal("Goma blanca (en eleventa: GOMA BCA)", NombresConEleventa.ConElDeEleventa("Goma blanca", "GOMA BCA "));
        Assert.Equal("Goma blanca", NombresConEleventa.ConElDeEleventa("Goma blanca", null));
        Assert.Equal("Cuaderno Raya", NombresConEleventa.DeAqui(" Cuaderno ", " Raya "));
        Assert.Equal("Cuaderno", NombresConEleventa.DeAqui("Cuaderno", ""));
    }
}
