using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Datos;
using PapeleriaPos.Eleventa;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Catalogo;
using PapeleriaPos.Nucleo.Configuracion;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Ventas;
using PapeleriaPos.Pruebas.Eleventa;
using PapeleriaPos.Servicio;
using Microsoft.Extensions.DependencyInjection;
using static PapeleriaPos.Pruebas.Servicio.PilotoDePrueba;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// El catálogo mandado a eleventa, de punta a punta (central-catalogo-unico.md, paso A3), con un eleventa de verdad (el Firebird de
/// prueba) y la bandeja de verdad: con el POS mandando en el catálogo, un alta en F3 llega a eleventa, su venta ya no va como artículo
/// común, un cambio de precio llega y una baja también. Con el interruptor apagado, nada del catálogo va a eleventa. Los datos son
/// inventados.
/// </summary>
public sealed class CatalogoMandadoAEleventaTests
{
    /// <param name="guardaResuelta">
    /// La opción de la PC prendida y nada pendiente para encender (<see cref="RequisitosDelCatalogo"/>): para probar el camino de la bandeja.
    /// Sin ella, como de fábrica.
    /// </param>
    private static async Task<(EleventaDePrueba E, ServicioDePrueba Servicio, Caja Caja)> TiendaAsync(bool posManda, bool guardaResuelta = true)
    {
        var (e, _) = await EleventaAsync();
        await e.EjecutarAsync("INSERT INTO DEPARTAMENTOS (ID, NOMBRE) VALUES (2, '- Sin Departamento -')");
        var servicio = await ServicioDePrueba.CrearAsync(s =>
        {
            if (guardaResuelta)
                s.AddSingleton(new RequisitosDelCatalogo([]));
        }, [.. Ajustes(e.Servidor), ("Eleventa:CatalogoDesdeElPos", guardaResuelta ? "true" : "false")]);
        var caja = await AbrirAsync(servicio, await MapearAsync(servicio));
        await using var db = servicio.Base();
        if (await db.ConfiguracionesSucursal.SingleOrDefaultAsync(x => x.SucursalId == caja.Datos.SucursalId) is { } ya)
            ya.ElPosMandaEnElCatalogo = posManda;
        else
            db.ConfiguracionesSucursal.Add(new ConfiguracionSucursal { SucursalId = caja.Datos.SucursalId, ElPosMandaEnElCatalogo = posManda });
        // La primera pasada (todo el catálogo sembrado, unas 1,400 variantes) ya se hizo: lo prueba CatalogoParaEleventaTests. Aquí solo lo nuevo.
        var version = await db.Secuencias.Where(x => x.Nombre == Secuencia.Catalogo).Select(x => x.Valor).SingleAsync();
        db.Secuencias.AddRange(new Secuencia { Nombre = CatalogoParaEleventa.Hasta, Valor = version },
            new Secuencia { Nombre = CatalogoParaEleventa.CostosHasta, Valor = DateTime.UtcNow.Ticks },
            new Secuencia { Nombre = CatalogoParaEleventa.Encendido, Valor = DateTime.UtcNow.Ticks },
            new Secuencia { Nombre = CatalogoParaEleventa.DepartamentosHasta, Valor = DateTime.UtcNow.Ticks });
        await db.SaveChangesAsync();
        return (e, servicio, caja);
    }

    private static async Task<FichaProductoDto> AltaAsync(Caja c, string codigo, string nombre, long precio, Guid? enDepartamento = null)
    {
        var departamento = enDepartamento ?? (await c.Http.GetFromJsonAsync<OpcionesCatalogoDto>("api/catalogo/opciones"))!.Departamentos[0].Id;
        return await Leer<FichaProductoDto>(await c.Http.PostAsJsonAsync("api/catalogo/productos", new SolicitudGuardarProducto(c.Encargado.UsuarioId,
            c.Datos.SucursalId, new FichaProductoDto(null, nombre, departamento, null, TipoProducto.Mercancia, Impuesto.Iva16, null, true, false,
            [
                new VarianteFichaDto(null, "", UnidadBase.Pieza, true, [new PresentacionFichaDto(null, "Pieza", 1000, true, [new CodigoFichaDto(codigo)])],
                    [new PrecioFichaDto(null, 1000, precio)]),
            ]))));
    }

    private static Task<HttpResponseMessage> GuardarAsync(Caja c, FichaProductoDto ficha) =>
        c.Http.PostAsJsonAsync("api/catalogo/productos", new SolicitudGuardarProducto(c.Encargado.UsuarioId, c.Datos.SucursalId, ficha));

    private static async Task<Dictionary<string, object?>?> EnEleventaAsync(EleventaDePrueba e, string codigo) =>
        (await e.FilasAsync("SELECT * FROM PRODUCTOS WHERE CODIGO = @c", ("c", codigo))).SingleOrDefault();

    [FactConFirebird]
    public async Task Con_el_pos_mandando_el_alta_el_cambio_y_la_baja_llegan_a_eleventa()
    {
        var (e, servicio, c) = await TiendaAsync(posManda: true);
        await using var _ = e;
        await using var __ = servicio;

        var lapiz = await AltaAsync(c, "LAP-NUEVO", "Lápiz bicolor", 850);
        var fila = await EnEleventaDespuesAsync(c, () => EnEleventaAsync(e, "LAP-NUEVO"), f => f is not null);
        var envios = await MandarAsync(c);

        Assert.Equal(("Lápiz bicolor", 8.5), ((string)fila["DESCRIPCION"]!, Convert.ToDouble(fila["PFINAL"])));
        var id = Convert.ToInt32(fila["ID"]);
        Assert.Equal(id, await LeerIdAsync(servicio, lapiz.Variantes[0].Id!.Value));
        Assert.DoesNotContain(envios.PorAtender, x => x.Tipo == TipoEnvioEleventa.Producto && x.Descripcion.Contains("Lápiz bicolor"));

        // Su venta ya va con su producto, no como artículo común.
        await Leer<TicketDto>(await c.Http.PostAsJsonAsync("api/ventas", new SolicitudCobro(c.Datos.Id, c.Turno.Id, c.Sesion.UsuarioId,
            [new LineaSolicitada(lapiz.Variantes[0].Id!.Value, null, 2000)], [new CobroSolicitado(FormaPago.Efectivo, 10000)])));
        await EnEleventaDespuesAsync(c, () => e.ValorAsync("SELECT COUNT(*) FROM VENTATICKETS_ARTICULOS WHERE PRODUCTO_NOMBRE LIKE 'L%pi%bicolor%'"),
            n => Convert.ToInt32(n) > 0);
        Assert.Equal(1, Convert.ToInt32(await e.ValorAsync("SELECT COUNT(*) FROM VENTATICKETS_ARTICULOS WHERE PRODUCTO_CODIGO = 'LAP-NUEVO'")));

        // El precio y el nombre cambian aquí. Llega el precio; el nombre no: eleventa conserva el suyo (terminar el puente, sección 1), y
        // aquí la variante lo guarda aparte.
        var ficha = await Leer<FichaProductoDto>(await c.Http.GetAsync(
            $"api/catalogo/productos/{lapiz.Id}?sucursalId={c.Datos.SucursalId}&usuarioId={c.Encargado.UsuarioId}"));
        await Leer<FichaProductoDto>(await GuardarAsync(c, ficha with
        {
            Nombre = "Lápiz bicolor rojo/azul", Variantes = [ficha.Variantes[0] with { Precios = [new PrecioFichaDto(null, 1000, 900)] }],
        }));
        fila = await EnEleventaDespuesAsync(c, () => EnEleventaAsync(e, "LAP-NUEVO"), f => f is not null && Convert.ToDouble(f["PFINAL"]) == 9d);
        Assert.Equal(("Lápiz bicolor", 9d, 8.5), ((string)fila!["DESCRIPCION"]!, Convert.ToDouble(fila["PFINAL"]), Convert.ToDouble(fila["PVENTA_ANTERIOR"])));
        Assert.Equal("Lápiz bicolor", (await Leer<FichaProductoDto>(await c.Http.GetAsync(
            $"api/catalogo/productos/{lapiz.Id}?sucursalId={c.Datos.SucursalId}&usuarioId={c.Encargado.UsuarioId}"))).Variantes[0].NombreEnEleventa);

        // Se deja de vender. Con existencia allá (se vendieron dos: −2), eleventa no lo elimina y el puente tampoco: queda por revisar.
        ficha = await Leer<FichaProductoDto>(await c.Http.GetAsync(
            $"api/catalogo/productos/{lapiz.Id}?sucursalId={c.Datos.SucursalId}&usuarioId={c.Encargado.UsuarioId}"));
        var inactivo = await Leer<FichaProductoDto>(await GuardarAsync(c, ficha with { Activo = false }));
        var porRevisar = await EnEleventaDespuesAsync(c, async () => (await EnviosAsync(c)).PorAtender,
            x => x.Any(p => p.Tipo == TipoEnvioEleventa.Producto && p.Estado == EstadoEnvioEleventa.PorRevisar && p.Error!.Contains("Ajústala a 0")));
        Assert.Contains(porRevisar, p => p.Error?.Contains("Ajústala a 0") == true);
        Assert.NotNull(await EnEleventaAsync(e, "LAP-NUEVO"));

        // Ya ajustada a 0 en eleventa, la siguiente vez que se manda (aquí, otro cambio del POS) se elimina como lo hace eleventa.
        await e.EjecutarAsync("UPDATE INVENTARIO_BALANCES SET CANTIDAD_ACTUAL = 0 WHERE PRODUCTO_ID = @id", ("id", id));
        await Leer<FichaProductoDto>(await GuardarAsync(c, inactivo with { Nombre = "Lápiz bicolor (ya no)" }));
        Assert.Null(await EnEleventaDespuesAsync(c, () => EnEleventaAsync(e, "LAP-NUEVO"), f => f is null));
        Assert.NotNull(await e.ValorAsync("SELECT ELIMINADO_EN FROM PRODUCTOS WHERE ID = @id", ("id", id)));
    }

    [FactConFirebird]
    public async Task Con_el_interruptor_apagado_nada_del_catalogo_va_a_eleventa()
    {
        var (e, servicio, c) = await TiendaAsync(posManda: false);
        await using var _ = e;
        await using var __ = servicio;
        var antes = Convert.ToInt32(await e.ValorAsync("SELECT COUNT(*) FROM PRODUCTOS"));

        var lapiz = await AltaAsync(c, "LAP-APAGADO", "Lápiz sin mandar", 850);
        await Leer<TicketDto>(await c.Http.PostAsJsonAsync("api/ventas", new SolicitudCobro(c.Datos.Id, c.Turno.Id, c.Sesion.UsuarioId,
            [new LineaSolicitada(lapiz.Variantes[0].Id!.Value, null, 1000)], [new CobroSolicitado(FormaPago.Efectivo, 10000)])));
        // La venta llega (la vuelta ya pasó, y con ella la parte del catálogo, que no puso nada).
        await EnEleventaDespuesAsync(c, () => e.ValorAsync("SELECT COUNT(*) FROM VENTATICKETS_ARTICULOS WHERE PRODUCTO_NOMBRE = 'Lápiz sin mandar'"),
            n => Convert.ToInt32(n) > 0);

        Assert.Equal(antes, Convert.ToInt32(await e.ValorAsync("SELECT COUNT(*) FROM PRODUCTOS")));
        Assert.Null(await LeerIdAsync(servicio, lapiz.Variantes[0].Id!.Value));
        await using var db = servicio.Base();
        Assert.False(await db.EnviosAEleventa.AnyAsync(x => x.Tipo == TipoEnvioEleventa.Producto));
        // La venta fue como siempre: como artículo común.
        Assert.Equal(0, Convert.ToInt32(await e.ValorAsync("SELECT COUNT(*) FROM VENTATICKETS_ARTICULOS WHERE PRODUCTO_CODIGO = 'LAP-APAGADO'")));
        Assert.Equal(1, Convert.ToInt32(await e.ValorAsync("SELECT COUNT(*) FROM VENTATICKETS_ARTICULOS WHERE PRODUCTO_NOMBRE = 'Lápiz sin mandar'")));
    }

    /// <summary>
    /// Pide la vuelta de la bandeja hasta que en eleventa se vea lo esperado, hasta tres minutos: cada paso (alta, cambio, baja) pasa por
    /// una vuelta y una conexión al Firebird de prueba, y con las dos suites a la vez el minuto de <see cref="EsperarAsync"/> no alcanzaba.
    /// </summary>
    private static async Task<T> EnEleventaDespuesAsync<T>(Caja c, Func<Task<T>> leer, Func<T, bool> listo)
    {
        var limite = DateTime.UtcNow.AddMinutes(3);
        while (true)
        {
            await c.Http.PostAsync("api/eleventa/enviar", null);
            await Task.Delay(200);
            var valor = await leer();
            if (listo(valor) || DateTime.UtcNow > limite)
                return valor;
            await Task.Delay(100);
        }
    }

    [FactConFirebird]
    public async Task Con_la_guarda_de_fabrica_nada_del_catalogo_va_aunque_el_pos_mande()
    {
        var (e, servicio, c) = await TiendaAsync(posManda: true, guardaResuelta: false);
        await using var _ = e;
        await using var __ = servicio;

        var lapiz = await AltaAsync(c, "LAP-GUARDA", "Lápiz con guarda", 850);
        await Leer<TicketDto>(await c.Http.PostAsJsonAsync("api/ventas", new SolicitudCobro(c.Datos.Id, c.Turno.Id, c.Sesion.UsuarioId,
            [new LineaSolicitada(lapiz.Variantes[0].Id!.Value, null, 1000)], [new CobroSolicitado(FormaPago.Efectivo, 10000)])));
        await EnEleventaDespuesAsync(c, () => e.ValorAsync("SELECT COUNT(*) FROM VENTATICKETS_ARTICULOS WHERE PRODUCTO_NOMBRE = 'Lápiz con guarda'"),
            n => Convert.ToInt32(n) > 0);

        Assert.Null(await EnEleventaAsync(e, "LAP-GUARDA"));
        await using var db = servicio.Base();
        Assert.False(await db.EnviosAEleventa.AnyAsync(x => x.Tipo == TipoEnvioEleventa.Producto));
    }

    [FactConFirebird]
    public async Task El_departamento_se_crea_se_renombra_y_se_borra_despues_de_sus_productos()
    {
        var (e, servicio, c) = await TiendaAsync(posManda: true);
        await using var _ = e;
        await using var __ = servicio;
        var arte = await Leer<DepartamentosDto>(await c.Http.PostAsJsonAsync("api/catalogo/departamentos",
            new SolicitudDepartamento(c.Encargado.UsuarioId, c.Datos.SucursalId, "Arte")));
        var arteId = arte.Departamentos.Single(d => d.Nombre == "Arte").Id;
        var lapiz = await AltaAsync(c, "LAP-ARTE", "Lápiz de arte", 850, arteId);

        // El alta crea el departamento allá, como eleventa, y lo empareja.
        var fila = await EnEleventaDespuesAsync(c, () => EnEleventaAsync(e, "LAP-ARTE"), f => f is not null);
        var deptoAlla = Convert.ToInt32(fila!["DEPT"]);
        Assert.Equal("Arte", await e.ValorAsync("SELECT NOMBRE FROM DEPARTAMENTOS WHERE ID = @id", ("id", deptoAlla)));

        // Se renombra aquí: allá también.
        await Leer<DepartamentosDto>(await c.Http.PutAsJsonAsync($"api/catalogo/departamentos/{arteId}/nombre",
            new SolicitudDepartamento(c.Encargado.UsuarioId, c.Datos.SucursalId, "Arte fino")));
        await EnEleventaDespuesAsync(c, () => e.ValorAsync("SELECT NOMBRE FROM DEPARTAMENTOS WHERE ID = @id", ("id", deptoAlla)), n => (string?)n == "Arte fino");

        // Se desactiva aquí, pasando su producto a otro: el producto cambia allá antes de que el departamento se borre.
        var otro = (await Leer<DepartamentosDto>(await c.Http.PostAsJsonAsync("api/catalogo/departamentos",
            new SolicitudDepartamento(c.Encargado.UsuarioId, c.Datos.SucursalId, "Pinceles")))).Departamentos.Single(d => d.Nombre == "Pinceles").Id;
        await Leer<DepartamentosDto>(await c.Http.PostAsJsonAsync($"api/catalogo/departamentos/{arteId}/desactivar",
            new SolicitudDesactivarDepartamento(c.Encargado.UsuarioId, c.Datos.SucursalId, otro)));
        var borrado = await EnEleventaDespuesAsync(c, async () => (await e.FilasAsync("SELECT NOMBRE, ACTIVO FROM DEPARTAMENTOS WHERE ID = @id", ("id", deptoAlla))).Single(),
            f => ((string)f["ACTIVO"]!).Trim() == "0");
        Assert.StartsWith("Arte fino Eliminado ", (string)borrado["NOMBRE"]!);
        Assert.Equal("Pinceles", await e.ValorAsync("SELECT d.NOMBRE FROM PRODUCTOS p JOIN DEPARTAMENTOS d ON d.ID = p.DEPT WHERE p.CODIGO = 'LAP-ARTE'"));
        Assert.NotNull(lapiz.Id);
    }

    [FactConFirebird]
    public async Task La_baja_espera_a_la_venta_en_pantalla_y_con_otro_codigo_alla_queda_por_revisar()
    {
        var (e, servicio, c) = await TiendaAsync(posManda: true);
        await using var _ = e;
        await using var __ = servicio;
        var goma = await AltaAsync(c, "GOMA-PANT", "Goma en pantalla", 500);
        var cinta = await AltaAsync(c, "CINTA-1", "Cinta", 1500);
        await EnEleventaDespuesAsync(c, () => EnEleventaAsync(e, "CINTA-1"), f => f is not null);
        await EnEleventaDespuesAsync(c, () => EnEleventaAsync(e, "GOMA-PANT"), f => f is not null);
        // La caja 4 de eleventa tiene la goma en su venta en pantalla; y a la cinta le cambiaron el código allá.
        var turno = Convert.ToInt32(await e.ValorAsync("SELECT FIRST 1 ID FROM VENTATICKETS WHERE ESTA_ABIERTO = 't' ORDER BY ID DESC"));
        await e.EjecutarAsync("INSERT INTO VENTATICKETS_ARTICULOS (ID, TICKET_ID, PRODUCTO_CODIGO, PRODUCTO_NOMBRE, CANTIDAD) VALUES (9001, @t, 'GOMA-PANT', 'Goma', 1)",
            ("t", turno));
        await e.EjecutarAsync("UPDATE PRODUCTOS SET CODIGO = 'CINTA-OTRO' WHERE CODIGO = 'CINTA-1'");

        await Leer<FichaProductoDto>(await GuardarAsync(c, (await FichaAsync(c, goma)) with { Activo = false }));
        await Leer<FichaProductoDto>(await GuardarAsync(c, (await FichaAsync(c, cinta)) with { Nombre = "Cinta canela" }));
        // De la base y por variante: la lista de la bandeja en la API se corta en 100.
        var (gomaId, cintaId) = (goma.Variantes[0].Id!.Value, cinta.Variantes[0].Id!.Value);
        var envios = await EnEleventaDespuesAsync(c, async () =>
        {
            await using var db = servicio.Base();
            return await db.EnviosAEleventa.AsNoTracking().Where(x => x.VarianteId == gomaId || x.VarianteId == cintaId).ToListAsync();
        }, x => x.Any(p => p.VarianteId == cintaId && p.Estado == EstadoEnvioEleventa.PorRevisar)
            && x.Any(p => p.VarianteId == gomaId && p.Estado == EstadoEnvioEleventa.Pendiente && p.Error?.Contains("pantalla") == true));

        Assert.Contains(envios, p => p.VarianteId == cintaId && p.Estado == EstadoEnvioEleventa.PorRevisar && p.Error!.Contains("CINTA-OTRO"));
        Assert.Equal("Cinta", ((string)(await EnEleventaAsync(e, "CINTA-OTRO"))!["DESCRIPCION"]!).Trim());
        Assert.NotNull(await EnEleventaAsync(e, "GOMA-PANT"));

        // La caja cobró: la baja entra en la siguiente vuelta.
        await e.EjecutarAsync("DELETE FROM VENTATICKETS_ARTICULOS WHERE ID = 9001");
        Assert.Null(await EnEleventaDespuesAsync(c, () => EnEleventaAsync(e, "GOMA-PANT"), f => f is null));
    }

    [FactConFirebird]
    public async Task Del_catalogo_van_cincuenta_por_vuelta()
    {
        var (e, servicio, c) = await TiendaAsync(posManda: true);
        await using var _ = e;
        await using var __ = servicio;
        // Sesenta del catálogo sembrado en la bandeja a la vez (como la primera pasada, en chico). Solo altas, de lo que eleventa todavía no
        // tiene: un alta va antes que lo demás de la bandeja, así lo que quede de los sesenta va al principio de la siguiente vuelta. Un cambio
        // a lo que eleventa ya tiene va al final a propósito (VueltaAsync; central-catalogo-unico.md, paso A3): quedaría detrás de toda la
        // primera pasada del catálogo sembrado (unos doscientos), y con carga no cabía en la espera (59 de 60, 2026-12-06).
        var sesenta = new List<Guid>();
        await using (var db = servicio.Base())
        {
            var variantes = await db.Variantes.Where(v => v.JuntadaEnId == null && db.Productos.Any(p => p.Id == v.ProductoId && p.Tipo == TipoProducto.Mercancia)
                    && !db.MapeosImportacion.Any(m => m.Origen == SincronizacionEleventa.Origen && m.Entidad == nameof(Variante) && m.IdNuevo == v.Id))
                .OrderBy(v => v.Id).Take(60).Select(v => v.Id).ToListAsync();
            Assert.Equal(60, variantes.Count);
            foreach (var v in variantes)
            {
                var envio = new EnvioAEleventa { Tipo = TipoEnvioEleventa.Producto, VarianteId = v, CreadoUtc = DateTime.UtcNow };
                db.EnviosAEleventa.Add(envio);
                sesenta.Add(envio.Id);
            }
            await db.SaveChangesAsync();
        }
        // De esos sesenta (al entrar, un departamento emparejado pone a sus demás productos en la bandeja: esos no cuentan).
        async Task<int> AtendidosAsync()
        {
            await using var db = servicio.Base();
            return await db.EnviosAEleventa.CountAsync(x => sesenta.Contains(x.Id)
                && (x.Estado != EstadoEnvioEleventa.Pendiente || x.Intentos > 0 || x.Error != null));
        }

        // Una vuelta (solo la pide la prueba): cincuenta, y lo demás espera a la siguiente. Mientras avance, con el último intento completo
        // (un intento lento ya no parece el fin de la vuelta); y un momento después, que la vuelta no haya tomado más.
        Assert.Equal(HttpStatusCode.Accepted, (await c.Http.PostAsync("api/eleventa/enviar", null)).StatusCode);
        await MientrasAvanceAsync(servicio, c, sesenta, AtendidosAsync, EnvioVentasEleventa.CatalogoPorVuelta, pedirVueltas: false);
        var ahora = await SinIntentoAMediasAsync(servicio.Fabrica.Services, AtendidosAsync);
        await Task.Delay(1500);
        Assert.Equal((EnvioVentasEleventa.CatalogoPorVuelta, EnvioVentasEleventa.CatalogoPorVuelta), (ahora, await AtendidosAsync()));
        // Lo demás, en las vueltas que pide la prueba; también mientras avance.
        Assert.Equal(60, await MientrasAvanceAsync(servicio, c, sesenta, AtendidosAsync, 60, pedirVueltas: true));
    }

    /// <summary>
    /// Espera a que lo atendido de la prueba llegue a <paramref name="meta"/> y, si se dice, pide la vuelta de la bandeja mientras. Sin un tope
    /// fijo: con carga, cada intento tarda lo que tarde. Falla solo si la bandeja deja de avanzar, si en <see cref="SinAvanzar"/> no atiende
    /// ni un renglón más (de la prueba o no), y entonces dice cómo quedó.
    /// </summary>
    private static async Task<int> MientrasAvanceAsync(ServicioDePrueba servicio, Caja c, IReadOnlyCollection<Guid> deLaPrueba,
        Func<Task<int>> atendidos, int meta, bool pedirVueltas)
    {
        var sinAvanzar = SinAvanzar(servicio);
        var (antes, desde) = (-1, DateTime.UtcNow);
        while (true)
        {
            if (pedirVueltas)
                await c.Http.PostAsync("api/eleventa/enviar", null);
            await Task.Delay(300);
            var ahora = await atendidos();
            if (ahora >= meta)
                return ahora;
            var avance = await AtendidosEnLaBandejaAsync(servicio);
            if (avance != antes)
                (antes, desde) = (avance, DateTime.UtcNow);
            else if (DateTime.UtcNow - desde > sinAvanzar)
            {
                var bandeja = await ComoQuedoLaBandejaAsync(servicio, deLaPrueba);
                Assert.Fail(string.Create(CultureInfo.InvariantCulture,
                    $"Se quedó en {ahora} de {meta}: en {sinAvanzar.TotalMinutes:0.#} min la bandeja no atendió ni un renglón más.\n{bandeja}"));
            }
        }
    }

    /// <summary>
    /// Lo atendido de toda la bandeja: con al menos un intento, con error o ya no pendiente. Solo crece, y no más que los renglones que hay: aunque
    /// se reintente lo mismo vuelta tras vuelta, la espera termina.
    /// </summary>
    private static async Task<int> AtendidosEnLaBandejaAsync(ServicioDePrueba servicio)
    {
        await using var db = servicio.Base();
        return await db.EnviosAEleventa.CountAsync(x => x.Estado != EstadoEnvioEleventa.Pendiente || x.Intentos > 0 || x.Error != null);
    }

    /// <summary>
    /// Lo más que la bandeja puede pasar trabajando sin empezar otro intento del catálogo (un intento cuenta desde que empieza): un intento
    /// que se da por vencido (<see cref="OpcionesEleventa.EsperaMaxima"/>, dos minutos en las pruebas) se toma como falla de red, y
    /// entonces el catálogo espera <see cref="EnvioVentasEleventa.SinRedPor"/> (un minuto). Más un minuto de holgura.
    /// </summary>
    private static TimeSpan SinAvanzar(ServicioDePrueba servicio) =>
        servicio.Fabrica.Services.GetRequiredService<OpcionesEleventa>().EsperaMaxima + EnvioVentasEleventa.SinRedPor + TimeSpan.FromMinutes(1);

    /// <summary>
    /// Cada renglón de la bandeja que sigue pendiente o que tuvo error, primero los de la prueba y los pendientes, y si es un cambio a lo que
    /// eleventa ya tiene (va al final de la vuelta): que una falla diga qué la atrasó.
    /// </summary>
    private static async Task<string> ComoQuedoLaBandejaAsync(ServicioDePrueba servicio, IReadOnlyCollection<Guid> deLaPrueba)
    {
        await using var db = servicio.Base();
        var renglones = await db.EnviosAEleventa.AsNoTracking()
            .Where(x => x.Estado == EstadoEnvioEleventa.Pendiente || x.Error != null).ToListAsync();
        var cambios = (await db.MapeosImportacion.AsNoTracking().Where(m => m.Origen == SincronizacionEleventa.Origen && m.Entidad == nameof(Variante))
            .Select(m => m.IdNuevo).ToListAsync()).ToHashSet();
        renglones = [.. renglones.OrderBy(x => !deLaPrueba.Contains(x.Id)).ThenBy(x => x.Estado != EstadoEnvioEleventa.Pendiente).ThenBy(x => x.CreadoUtc)];
        var lineas = renglones.Take(100).Select(x => string.Create(CultureInfo.InvariantCulture,
            $"{(deLaPrueba.Contains(x.Id) ? "de la prueba" : "otro")}, {x.Tipo}{(x.VarianteId is { } v && cambios.Contains(v) ? " (cambio)" : "")}: {x.Estado}, intentos {x.Intentos}, el último {x.UltimoIntentoUtc:HH:mm:ss}, error: {x.Error ?? "-"}"));
        return string.Create(CultureInfo.InvariantCulture, $"La bandeja a las {DateTime.UtcNow:HH:mm:ss} (UTC), {renglones.Count} pendientes o con error:\n")
            + string.Join('\n', lineas) + (renglones.Count > 100 ? string.Create(CultureInfo.InvariantCulture, $"\n… y {renglones.Count - 100} más") : "");
    }

    [FactConFirebird]
    public async Task Lo_que_eleventa_rechaza_queda_por_revisar_al_quinto_rechazo_sin_atorar_la_bandeja()
    {
        var (e, servicio, c) = await TiendaAsync(posManda: true);
        await using var _ = e;
        await using var __ = servicio;
        // Una restricción de la base que el puente no conoce: eleventa rechaza ese código (no es la red ni un choque).
        await e.EjecutarAsync("ALTER TABLE PRODUCTOS ADD CONSTRAINT CK_DE_LA_PRUEBA CHECK (CODIGO <> 'RECHAZO-1')");
        var malo = (await AltaAsync(c, "RECHAZO-1", "Lo que eleventa rechaza", 850)).Variantes[0].Id!.Value;
        async Task<EnvioAEleventa?> EnvioAsync()
        {
            await using var db = servicio.Base();
            return await db.EnviosAEleventa.AsNoTracking().Where(x => x.VarianteId == malo).OrderByDescending(x => x.CreadoUtc).FirstOrDefaultAsync();
        }

        // Una vuelta, un rechazo. Pendiente, aunque lleve tres o más, no es lo que detiene la bandeja: no se da por atorado.
        // Cada vez, la vuelta que pide la prueba y su intento completo. Se para con lo que dice el renglón, no con las veces que se pidió: la
        // vuelta con la que arranca el servicio, si se atrasara hasta después del alta, sería un intento que la prueba no pidió.
        EnvioAEleventa? envio = null;
        for (var vueltas = 0; envio is not { Rechazos: >= EnvioVentasEleventa.RechazosDelCatalogo - 1 } && vueltas < EnvioVentasEleventa.RechazosDelCatalogo; vueltas++)
        {
            var antes = envio?.Intentos ?? 0;
            Assert.Equal(HttpStatusCode.Accepted, (await c.Http.PostAsync("api/eleventa/enviar", null)).StatusCode);
            envio = await EsperarElIntentoCompletoAsync(servicio, EnvioAsync, x => x?.Intentos > antes);
        }
        // Cuatro rechazos, uno por intento, guardados en su renglón, y sigue pendiente.
        Assert.Equal((EstadoEnvioEleventa.Pendiente, EnvioVentasEleventa.RechazosDelCatalogo - 1, EnvioVentasEleventa.RechazosDelCatalogo - 1),
            (envio!.Estado, envio.Intentos, envio.Rechazos));
        Assert.Null((await c.Http.GetFromJsonAsync<PuenteEleventaDto>("api/eleventa/pantalla"))!.Atorado);

        // Al quinto rechazo, por revisar, con lo que dijo eleventa.
        envio = await EnEleventaDespuesAsync(c, EnvioAsync, x => x?.Estado == EstadoEnvioEleventa.PorRevisar);
        Assert.Equal((EstadoEnvioEleventa.PorRevisar, EnvioVentasEleventa.RechazosDelCatalogo), (envio!.Estado, envio.Intentos));
        Assert.Null(await EnEleventaAsync(e, "RECHAZO-1"));
    }

    [FactConFirebird]
    public async Task Los_rechazos_de_antes_de_reiniciar_el_servicio_cuentan()
    {
        var (e, servicio, c) = await TiendaAsync(posManda: true);
        await using var _ = e;
        await using var __ = servicio;
        await e.EjecutarAsync("ALTER TABLE PRODUCTOS ADD CONSTRAINT CK_DE_LA_PRUEBA CHECK (CODIGO <> 'RECHAZO-2')");
        var malo = (await AltaAsync(c, "RECHAZO-2", "Lo que eleventa ya rechazó", 850)).Variantes[0].Id!.Value;
        // Ya en la bandeja, con cuatro rechazos de antes de que se reiniciara el servicio (este servicio no los vio).
        await using (var db = servicio.Base())
        {
            db.EnviosAEleventa.Add(new EnvioAEleventa
            {
                Tipo = TipoEnvioEleventa.Producto, VarianteId = malo, CreadoUtc = DateTime.UtcNow, Rechazos = EnvioVentasEleventa.RechazosDelCatalogo - 1,
            });
            await db.SaveChangesAsync();
        }

        // Un rechazo más, el primer intento de este servicio: por revisar.
        var envio = await EnEleventaDespuesAsync(c, async () =>
        {
            await using var db = servicio.Base();
            return await db.EnviosAEleventa.AsNoTracking().SingleAsync(x => x.VarianteId == malo);
        }, x => x.Estado == EstadoEnvioEleventa.PorRevisar);
        Assert.Equal((EstadoEnvioEleventa.PorRevisar, 1, EnvioVentasEleventa.RechazosDelCatalogo), (envio.Estado, envio.Intentos, envio.Rechazos));
    }

    [FactConFirebird]
    public async Task El_borrado_de_un_departamento_espera_aunque_lo_pendiente_sea_de_otro()
    {
        var (e, servicio, c) = await TiendaAsync(posManda: true);
        await using var _ = e;
        await using var __ = servicio;
        var arteId = (await Leer<DepartamentosDto>(await c.Http.PostAsJsonAsync("api/catalogo/departamentos",
            new SolicitudDepartamento(c.Encargado.UsuarioId, c.Datos.SucursalId, "Arte")))).Departamentos.Single(d => d.Nombre == "Arte").Id;
        await AltaAsync(c, "LAP-ARTE", "Lápiz de arte", 850, arteId);
        var goma = await AltaAsync(c, "GOMA-PANT", "Goma en pantalla", 500);
        var deptoAlla = Convert.ToInt32((await EnEleventaDespuesAsync(c, () => EnEleventaAsync(e, "LAP-ARTE"), f => f is not null))!["DEPT"]);
        await EnEleventaDespuesAsync(c, () => EnEleventaAsync(e, "GOMA-PANT"), f => f is not null);
        // La goma (de otro departamento) se da de baja, pero está en la venta en pantalla de una caja de eleventa: espera.
        var turno = Convert.ToInt32(await e.ValorAsync("SELECT FIRST 1 ID FROM VENTATICKETS WHERE ESTA_ABIERTO = 't' ORDER BY ID DESC"));
        await e.EjecutarAsync("INSERT INTO VENTATICKETS_ARTICULOS (ID, TICKET_ID, PRODUCTO_CODIGO, PRODUCTO_NOMBRE, CANTIDAD) VALUES (9001, @t, 'GOMA-PANT', 'Goma', 1)",
            ("t", turno));
        await Leer<FichaProductoDto>(await GuardarAsync(c, (await FichaAsync(c, goma)) with { Activo = false }));

        // Se desactiva Arte, pasando su lápiz a otro: el borrado espera mientras haya un producto pendiente, aunque sea la goma.
        var otro = (await Leer<DepartamentosDto>(await c.Http.PostAsJsonAsync("api/catalogo/departamentos",
            new SolicitudDepartamento(c.Encargado.UsuarioId, c.Datos.SucursalId, "Pinceles")))).Departamentos.Single(d => d.Nombre == "Pinceles").Id;
        await Leer<DepartamentosDto>(await c.Http.PostAsJsonAsync($"api/catalogo/departamentos/{arteId}/desactivar",
            new SolicitudDesactivarDepartamento(c.Encargado.UsuarioId, c.Datos.SucursalId, otro)));
        var espera = await EnEleventaDespuesAsync(c, async () =>
        {
            await using var db = servicio.Base();
            return await db.EnviosAEleventa.AsNoTracking().Where(x => x.Tipo == TipoEnvioEleventa.Departamento && x.DepartamentoId == arteId)
                .OrderByDescending(x => x.CreadoUtc).FirstOrDefaultAsync();
        }, x => x?.Error == CatalogoParaEleventa.BorradoEspera);
        Assert.Equal((EstadoEnvioEleventa.Pendiente, CatalogoParaEleventa.BorradoEspera), (espera!.Estado, espera.Error));
        Assert.Equal("1", ((string)(await e.FilasAsync("SELECT ACTIVO FROM DEPARTAMENTOS WHERE ID = @id", ("id", deptoAlla))).Single()["ACTIVO"]!).Trim());

        // La caja cobró: la goma se da de baja y el departamento se borra.
        await e.EjecutarAsync("DELETE FROM VENTATICKETS_ARTICULOS WHERE ID = 9001");
        await EnEleventaDespuesAsync(c, async () => ((string)(await e.FilasAsync("SELECT ACTIVO FROM DEPARTAMENTOS WHERE ID = @id", ("id", deptoAlla))).Single()["ACTIVO"]!)
            .Trim(), a => a == "0");
        Assert.Null(await EnEleventaAsync(e, "GOMA-PANT"));
    }

    private static async Task<FichaProductoDto> FichaAsync(Caja c, FichaProductoDto producto) =>
        await Leer<FichaProductoDto>(await c.Http.GetAsync($"api/catalogo/productos/{producto.Id}?sucursalId={c.Datos.SucursalId}&usuarioId={c.Encargado.UsuarioId}"));

    private static async Task<int?> LeerIdAsync(ServicioDePrueba servicio, Guid variante)
    {
        await using var db = servicio.Base();
        return await CatalogoParaEleventa.ProductoDeEleventaAsync(db, variante);
    }
}
