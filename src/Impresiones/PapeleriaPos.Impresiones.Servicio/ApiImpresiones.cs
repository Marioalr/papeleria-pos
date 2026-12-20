using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Datos;
using PapeleriaPos.Impresiones.Contratos;
using PapeleriaPos.Impresiones.Datos;
using PapeleriaPos.Impresiones.Medicion;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Control;

namespace PapeleriaPos.Impresiones.Servicio;

/// <summary>
/// Impresiones (entrega 5): lo que mandan los agentes, lo que falta cobrar, las no vendidas, cotizar un PDF, las copias
/// del panel y las impresoras de la sucursal (niveles, contador y calibración de cada una; varias desde el 2026-11-03).
/// </summary>
public static class ApiImpresiones
{
    /// <summary>
    /// Las rutas del módulo, sobre el grupo que le da el servicio:
    /// <c>app.MapGroup("/api").ConErrores().SoloSuCaja().MapearApiImpresiones()</c>. Lo que vale para toda la API (los
    /// errores para el cajero, que una caja solo opere la suya) lo pone el servicio, no el módulo. Lo que es del POS (los
    /// permisos de cada usuario, los nombres) sale de su base.
    /// </summary>
    public static RouteGroupBuilder MapearApiImpresiones(this RouteGroupBuilder api)
    {
        // El agente de la caja manda cada trabajo impreso; el servicio le pone costo y precio y lo suma al lote que se
        // verifica con el contador de la impresora.
        // En la caja 2 (con Control Print configurado, 2026-10-25) el precio sale de los costos de Control Print, leídos de su
        // servidor (de memoria mientras estén al día; si no contesta, los de antes).
        // De qué impresora es lo dice la caja (su número, 2026-11-03); sin decirlo, de la primera. Con Control Print, sus costos son los
        // de la sucursal, con lo propio de la impresora encima (la L5590 no está en Control Print).
        api.MapPost("/impresiones", async (TrabajoMedidoDto t, PosDbContext db, VigilanciaImpresora vigilancia, ControlPrintEnElServicio controlPrint) =>
        {
            var nuevo = await db.Set<TrabajoImpresion>().FindAsync(t.Id) is null;
            var costos = nuevo && controlPrint.Cola.Configurado ? (await controlPrint.Cola.CostosAsync())?.Costos : null;
            var trabajo = await ImpresionesDelPos.Registro(db).RegistrarAsync(t, costos);
            if (nuevo)
                await vigilancia.TrabajoRegistradoAsync(trabajo);
            return new { trabajo.Id, trabajo.PrecioCentavos };
        });

        // Lo que falta cobrar en la sucursal, de todas las PC y sus impresoras (con más de una, cada tarjeta dice de cuál). El costo solo
        // va a quien tiene «Ver costos, utilidad y margen». Con «todas» (la vista grande de F2, 2026-11-26), sin el tope de las más nuevas.
        api.MapGet("/sucursales/{sucursalId:guid}/impresiones/por-cobrar", async (Guid sucursalId, Guid usuarioId, bool? todas, PosDbContext db,
            ImpresionesEnElCelular enElCelular, HttpContext http) =>
        {
            var registro = ImpresionesDelPos.Registro(db);
            var trabajos = await registro.PorCobrarAsync(sucursalId, todas: todas == true);
            var costos = await registro.CostosPorImpresoraAsync(sucursalId);
            var veCosto = await VeCostoAsync(db, usuarioId);
            var nombres = await NombresAsync(db, trabajos);
            var impresoras = await ImpresionesDelPos.Impresora(db).NombresAsync(sucursalId);
            var servicios = await ServiciosAsync(db, trabajos, ProductosDe(http));
            // Las que lleva un ticket de un celular salen marcadas (2026-11-28): solo avisa, se pueden elegir igual.
            return enElCelular.Marcar(trabajos.Select(t => PorCobrar(t, nombres, veCosto, costos, impresoras, servicios)));
        });

        // Marcar como servicio (2026-11-28; docs/propuestas/servicios-en-las-impresiones.md): una o varias impresiones por cobrar, con lo que se
        // cobró. Solo para medir: se siguen cobrando en «Impresiones». Regresa cómo quedaron.
        // Nunca debajo de lo que cuesta imprimirlas, como Ctrl+E (dueño, 2026-12-03, D5: «recomendado»; auditoría 2, A8-02), y con su renglón
        // en la bitácora, sin el costo y sin pedir ningún permiso: lo hace cualquier cajero, como hasta hoy. Se guarda junto con el servicio.
        // Solo lo cobrado debajo de su precio de impresión es para revisar (y se avisa como Ctrl+E): una CURP a su precio de servicio es rutina.
        api.MapPost("/sucursales/{sucursalId:guid}/impresiones/servicio", async (Guid sucursalId, SolicitudServicioImpresion s, PosDbContext db,
            HttpContext http) =>
        {
            var marcadas = await ImpresionesDelPos.Servicios(db).MarcarAsync(sucursalId, s,
                (trabajos, antes) => new ServicioControl(db).Registrar(sucursalId, trabajos[0].CajaId, s.UsuarioId, AccionControlada.CambiarPrecio,
                    ParaRevisar.ServicioMarcado(ApiPrecioDeImpresiones.Detalle(trabajos, antes, s.CobradoCentavos),
                        ServiciosReconocidos.PorClave(s.Clave)?.Nombre ?? s.Clave, debajoDeSuPrecio: s.CobradoCentavos < antes),
                    s.CobradoCentavos));
            return await PorCobrarDeAsync(db, sucursalId, s.UsuarioId, marcadas, ProductosDe(http));
        });

        // Quitar el servicio: sus impresiones vuelven a su precio.
        api.MapPost("/sucursales/{sucursalId:guid}/impresiones/servicio/{servicioId:guid}/quitar", async (Guid sucursalId, Guid servicioId, PosDbContext db) =>
        {
            await ImpresionesDelPos.Servicios(db).QuitarAsync(sucursalId, servicioId);
            return Results.NoContent();
        });

        // La miniatura de una impresión por cobrar (PNG), cuando F2 la va a mostrar (revisión de #155): la lista ya no las trae todas.
        api.MapGet("/impresiones/{id:guid}/miniatura", async (Guid id, PosDbContext db) =>
            await ImpresionesDelPos.Registro(db).MiniaturaAsync(id) is { Length: > 0 } png ? Results.Bytes(png, "image/png") : Results.NoContent());

        // El desglose de una impresión (→ en F2, 2026-12-02), como el de Control Print: con qué salió para cualquiera; del costo al precio, solo
        // para quien tiene «Ver costos, utilidad y margen».
        api.MapGet("/impresiones/{id:guid}/desglose", async (Guid id, Guid usuarioId, PosDbContext db) =>
            await ImpresionesDelPos.Registro(db).DesgloseAsync(id, await VeCostoAsync(db, usuarioId)) is { } desglose
                ? Results.Ok(desglose) : Results.NotFound());

        // ── Control Print, solo leyendo (las tarjetas de su cola en F2, 2026-10-25) ──

        // Su cola por cobrar, sin lo que ya se cobró en esta caja. Con la versión que ya tiene la caja, nada (204): no se vuelve a
        // pintar. El costo, como el de las demás, solo a quien tiene «Ver costos, utilidad y margen».
        api.MapGet("/sucursales/{sucursalId:guid}/impresiones/control-print", async (Guid sucursalId, Guid usuarioId, long? version, PosDbContext db,
            ControlPrintEnElServicio controlPrint, ImpresionesEnElCelular enElCelular) =>
        {
            var cola = enElCelular.Marcar(await controlPrint.ParaLaCajaAsync(db, sucursalId, await VeCostoAsync(db, usuarioId)));
            return version == cola.Version ? Results.NoContent() : Results.Ok(cola);
        });

        // Cuántas faltan por cobrar (las de la sucursal y las de Control Print) y si Control Print contesta, sin las listas: el chip de
        // arriba y F2, que con esto sabe si tiene que volver a leer. También lo cobrado aquí y en Control Print (2026-10-29), para el chip.
        api.MapGet("/sucursales/{sucursalId:guid}/impresiones/por-cobrar/cuantas", async (Guid sucursalId, PosDbContext db, ControlPrintEnElServicio controlPrint,
            ImpresionesEnElCelular enElCelular) =>
            await ResumenAsync(db, sucursalId, controlPrint, enElCelular));

        // La miniatura de una tarjeta de Control Print (PNG), cuando la caja la va a mostrar: se guarda en memoria del servicio.
        api.MapGet("/impresiones/control-print/{id:long}/miniatura", async (long id, ControlPrintEnElServicio controlPrint) =>
            await controlPrint.Cola.MiniaturaAsync(id) is { } png ? Results.Bytes(png, "image/png") : Results.NoContent());

        // Cómo ve este servicio a Control Print (sin el código): lo lee poner-codigo-controlprint.ps1 después de poner el código.
        api.MapGet("/controlprint", (ControlPrintEnElServicio controlPrint, PosDbContext db) => controlPrint.EstadoParaVerAsync(db));

        // Cualquier cajero, sin autorización (pocas reglas), pero con su renglón en la bitácora y en «Para revisar hoy» (auditoría 2, A9-52):
        // una impresión que no se cobró ya no desaparece sin rastro. Va como merma (lo que costó imprimirla se perdió), con ese costo como monto
        // (lo ve quien ve los costos) y lo que no se cobró en el texto. Se guarda junto con la marca.
        api.MapPost("/impresiones/{id:guid}/no-vendida", async (Guid id, SolicitudNoVendida s, PosDbContext db) =>
        {
            if (await db.Set<TrabajoImpresion>().FindAsync(id) is { Cobro: EstadoCobroImpresion.PorCobrar } trabajo)
                new ServicioControl(db).Registrar(trabajo.SucursalId, trabajo.CajaId, s.UsuarioId, AccionControlada.Merma,
                    ParaRevisar.NoVendida(TrabajoImpresion.NombreEnTexto(trabajo.NumeroDelDia), TextosDeImpresionesPorPeriodo.Motivo(s.Motivo).ToLowerInvariant(),
                        trabajo.PrecioCentavos, s.Nota),
                    trabajo.CostoCentavos);
            await ImpresionesDelPos.Registro(db).NoVendidaAsync(id, s);
            return Results.NoContent();
        });

        // El papel de una impresión (2026-11-29): los de la lista, y cambiarlo (se vuelve a calcular su precio). Para cualquier cajero, como «no
        // vendida»; el costo de lo que regresa, solo con el permiso.
        api.MapGet("/sucursales/{sucursalId:guid}/impresiones/papeles", (Guid sucursalId, PosDbContext db) =>
            ImpresionesDelPos.Registro(db).PapelesAsync(sucursalId));
        // Lo que P ofrece para esa impresión: con departamentos de papel, sus productos; sin ellos (el dueño, 2026-12-02: «limitar la tecla P»), solo
        // los productos de los papeles de la Configuración de su impresora, nunca todo el catálogo.
        api.MapGet("/impresiones/{id:guid}/papeles-del-inventario", async (Guid id, PosDbContext db) =>
        {
            var catalogo = new RegistroCatalogo(db);
            return await catalogo.HayDepartamentoDePapelAsync()
                ? await catalogo.PapelesAsync()
                : await catalogo.PapelesDeLaConfiguracionAsync(await ImpresionesDelPos.Registro(db).ProductosDePapelAsync(id));
        });
        // El papel es uno del inventario (2026-11-30): de los departamentos de papel o, si todavía no hay, uno de los papeles de la Configuración.
        api.MapPost("/impresiones/{id:guid}/papel", async (Guid id, SolicitudPapelImpresion s, PosDbContext db) =>
        {
            var registro = ImpresionesDelPos.Registro(db);
            var catalogo = new RegistroCatalogo(db);
            if (s.VarianteId != Guid.Empty && !await catalogo.HayDepartamentoDePapelAsync()
                && !(await registro.ProductosDePapelAsync(id)).Contains(s.VarianteId))
                throw new ArgumentException(SinDepartamentoDePapel);
            // Sin producto: vuelve al papel de la Configuración (revisión del PR #258).
            var trabajo = s.VarianteId == Guid.Empty
                ? await registro.VolverAlPapelDeLaConfiguracionAsync(id)
                : await registro.CambiarPapelAsync(id, await catalogo.PapelAsync(s.VarianteId)
                    ?? throw new ArgumentException("Ese producto no es un papel del inventario (o ya no está activo)."));
            return PorCobrar(trabajo, await NombresAsync(db, [trabajo]), await VeCostoAsync(db, s.UsuarioId), await registro.CostosDelTrabajoAsync(trabajo),
                await ImpresionesDelPos.Impresora(db).NombresAsync(trabajo.SucursalId));
        });

        // Con un atasco o una cancelación que contó la impresora: se cobra solo lo que salió.
        api.MapPost("/impresiones/{id:guid}/solo-lo-que-salio", async (Guid id, SolicitudSoloLoQueSalio s, PosDbContext db) =>
        {
            var registro = ImpresionesDelPos.Registro(db);
            var trabajo = await registro.SoloLoQueSalioAsync(id);
            return PorCobrar(trabajo, await NombresAsync(db, [trabajo]), await VeCostoAsync(db, s.UsuarioId), await registro.CostosDelTrabajoAsync(trabajo),
                await ImpresionesDelPos.Impresora(db).NombresAsync(trabajo.SucursalId));
        });

        // Cambiar el precio a mano (2026-11-29): Ctrl+E en F2.
        api.MapearPrecioDeImpresiones();

        // ── Las tarjetas «Copias o celular» (2026-11-08): lo que contó una impresora y nadie registró ──

        // Partirla (cuántas fueron copias del panel y cuántas se cobran como del celular) o corregir cuántas se cobran. Regresa lo que queda
        // por cobrar de ella: las copias nuevas y la tarjeta, si sigue.
        api.MapPost("/impresiones/{id:guid}/contador/partir", async (Guid id, SolicitudPartirTarjeta s, PosDbContext db) =>
        {
            var quedan = await new TarjetasDelContador(db, ImpresionesDelPos.Pos(db)).PartirAsync(id, s);
            if (quedan.Count == 0)
                return [];
            var sucursalId = quedan[0].SucursalId;
            var nombres = await NombresAsync(db, quedan);
            var veCosto = await VeCostoAsync(db, s.UsuarioId);
            var costos = await ImpresionesDelPos.Registro(db).CostosPorImpresoraAsync(sucursalId);
            var impresoras = await ImpresionesDelPos.Impresora(db).NombresAsync(sucursalId);
            return quedan.Select(t => PorCobrar(t, nombres, veCosto, costos, impresoras)).ToList();
        });

        // Las copias del panel registradas hoy, para «Ya se cobró como copias».
        api.MapGet("/impresiones/{id:guid}/contador/copias", async (Guid id, PosDbContext db) =>
        {
            var copias = await new TarjetasDelContador(db, ImpresionesDelPos.Pos(db)).CopiasParaLigarAsync(id);
            var impresoras = copias.Count == 0 ? (_ => null) : await ImpresionesDelPos.Impresora(db).NombresAsync(copias[0].SucursalId);
            return copias.Select(c => new CopiasParaLigarDto(c.Id, c.Documento, HoraMexico.ALocal(c.ImpresoUtc), c.Caras, c.CarasColor, c.PrecioCentavos,
                c.Cobro, impresoras(c.ImpresoraId))).ToList();
        });

        // «Ya se cobró como copias»: la tarjeta se junta con esas copias y deja de estar por cobrar.
        api.MapPost("/impresiones/{id:guid}/contador/ligar", async (Guid id, SolicitudLigarTarjeta s, PosDbContext db) =>
        {
            await new TarjetasDelContador(db, ImpresionesDelPos.Pos(db)).LigarAsync(id, s);
            return Results.NoContent();
        });

        // El desglose de la línea "Impresiones": todo lo que se imprimió en un día y cómo se cobró, para quien tiene «Ver reportes de
        // ventas» (auditoría 2, A9-09; al migrar, solo el dueño); el costo, con «Ver costos, utilidad y margen».
        api.MapGet("/sucursales/{sucursalId:guid}/impresiones", async (Guid sucursalId, DateOnly fecha, Guid usuarioId, PosDbContext db) =>
        {
            var control = new ServicioControl(db);
            if (!await control.PuedeAsync(usuarioId, AccionControlada.VerReportes))
                throw new PermisoRequerido(AccionControlada.VerReportes, NivelPermiso.NoPermitido,
                    $"El desglose de las impresiones lo ve quien tiene el permiso «{Permisos.Nombre(AccionControlada.VerReportes)}»: "
                    + $"{Permisos.Nombres(await control.QuienesPuedenAsync(sucursalId, AccionControlada.VerReportes))}.");
            var veCosto = await VeCostoAsync(db, usuarioId);
            var trabajos = await ImpresionesDelPos.Registro(db).DelDiaAsync(sucursalId, fecha);
            var nombres = await NombresAsync(db, trabajos);
            var impresoras = await ImpresionesDelPos.Impresora(db).NombresAsync(sucursalId);
            return trabajos.Select(t => new ImpresionDelDiaDto(t.Id, t.Tipo, t.Documento, t.Pc, HoraMexico.ALocal(t.ImpresoUtc), t.Caras,
                t.CarasContadas, t.Color, t.PrecioCentavos, t.Cobro, t.MotivoNoVendida, t.AtendioId is { } a ? nombres.GetValueOrDefault(a) : null,
                veCosto ? RegistroImpresiones.Costo(t) : null, impresoras(t.ImpresoraId))).ToList();
        });

        // ── Cotizar y copias ─────────────────────────────────────────────────

        // Con qué se cotiza: los tipos de papel, y (2026-11-08) con qué se imprime de verdad en cada impresora y dónde imprime la caja que
        // pregunta: cotizar empieza con eso.
        api.MapGet("/sucursales/{sucursalId:guid}/impresiones/opciones", async (Guid sucursalId, Guid? cajaId, PosDbContext db) =>
        {
            var opciones = await ImpresionesDelPos.Registro(db).OpcionesAsync(sucursalId);
            var (habituales, deLaCaja) = await ImpresionesDelPos.Cotizaciones(db).HabitualesAsync(sucursalId, cajaId);
            return opciones with { Habituales = habituales, ImpresoraDeLaCaja = deLaCaja };
        });

        // La caja midió el PDF; aquí se le pone precio con los costos de la impresora donde se imprimiría, igual que al imprimirlo: en la caja
        // 2, con los de Control Print (2026-11-08: antes se cotizaba con los guardados y se imprimía con los leídos). Con su Id y el documento,
        // se guarda. El costo, para quien lo ve.
        api.MapPost("/impresiones/cotizar", async (SolicitudCotizacion s, PosDbContext db, ControlPrintEnElServicio controlPrint) =>
        {
            var costos = controlPrint.Cola.Configurado ? (await controlPrint.Cola.CostosAsync())?.Costos : null;
            return await ImpresionesDelPos.Registro(db).CotizarAsync(s, s.UsuarioId is { } u && await VeCostoAsync(db, u), deLaSucursal: costos);
        });

        // Las cotizaciones guardadas de la sucursal de los últimos 15 días (2026-11-08), sin costos.
        api.MapGet("/sucursales/{sucursalId:guid}/impresiones/cotizaciones", (Guid sucursalId, PosDbContext db) =>
            ImpresionesDelPos.Cotizaciones(db).RecientesAsync(sucursalId));

        // Una impresión cotizada: se cobra lo cotizado o lo que calculó la impresión (lo elige el cajero en F2).
        api.MapPost("/impresiones/{id:guid}/cotizado", async (Guid id, SolicitudCobroCotizado s, PosDbContext db) =>
        {
            var trabajo = await ImpresionesDelPos.Cotizaciones(db).CobrarLoCotizadoAsync(id, s.LoCotizado);
            var registro = ImpresionesDelPos.Registro(db);
            return PorCobrar(trabajo, await NombresAsync(db, [trabajo]), await VeCostoAsync(db, s.UsuarioId), await registro.CostosDelTrabajoAsync(trabajo),
                await ImpresionesDelPos.Impresora(db).NombresAsync(trabajo.SucursalId));
        });

        api.MapPost("/impresiones/copias/precio", async (SolicitudPrecioCopias s, PosDbContext db) =>
        {
            var (costo, descripcion) = await ImpresionesDelPos.Registro(db).CalcularCopiasAsync(s.SucursalId, s.Cantidad, s.Color, s.Tamano, s.Duplex,
                s.Impresora);
            return new PrecioCopiasDto((long)Math.Round(costo.Price * 100, MidpointRounding.AwayFromZero), descripcion);
        });

        api.MapPost("/impresiones/copias", async (SolicitudCopias s, PosDbContext db) =>
        {
            var registro = ImpresionesDelPos.Registro(db);
            var trabajo = await registro.RegistrarCopiasAsync(s);
            return PorCobrar(trabajo, await NombresAsync(db, [trabajo]), false, await registro.CostosDelTrabajoAsync(trabajo),
                await ImpresionesDelPos.Impresora(db).NombresAsync(trabajo.SucursalId));
        });

        // ── El papel en las charolas (2026-11-28) ─────────────────────────────

        // Cómo está el papel de cada impresora activa: para «Anotar el papel» del «!» de la caja. Lo ve cualquiera (no es dinero).
        api.MapGet("/sucursales/{sucursalId:guid}/impresoras/papel", async (Guid sucursalId, PosDbContext db, VigilanciaImpresora vigilancia) =>
        {
            var lista = new List<PapelImpresoraDto>();
            foreach (var impresora in await ImpresionesDelPos.Impresora(db).ImpresorasAsync(sucursalId))
                lista.Add(await PapelAsync(db, impresora, vigilancia));
            return lista;
        });

        // Se llenó una charola: cuántas hojas se pusieron (o «la llené»). Cualquiera que atiende lo anota; el aviso se quita o se cambia al momento.
        api.MapPost("/sucursales/{sucursalId:guid}/impresoras/{numero:int}/papel", async (Guid sucursalId, int numero, SolicitudLlenadoPapel s,
            PosDbContext db, VigilanciaImpresora vigilancia) =>
        {
            if (await ImpresionesDelPos.Impresora(db).ImpresoraAsync(sucursalId, numero) is not { Activa: true } impresora)
                throw new InvalidOperationException($"No hay una impresora {numero} en la sucursal.");
            var (_, error) = await ImpresionesDelPos.Papel(db).AnotarAsync(impresora, s.Charola, s.Hojas, s.Llena, s.Tamano,
                s.UsuarioId == Guid.Empty ? null : s.UsuarioId);
            if (error is null)
                vigilancia.Llenada(impresora.Id);
            return error is not null ? throw new InvalidOperationException(error) : await PapelAsync(db, impresora, vigilancia);
        });

        // ── Las impresoras (varias por sucursal desde el 2026-11-03) ─────────

        // Todas las de la sucursal, con cómo está cada una (también las dadas de baja: la Configuración las enseña aparte). Como la de
        // antes, las ve quien abre «Impresoras e impresiones»; cambiarlas pide «Configurar la impresora».
        api.MapGet("/sucursales/{sucursalId:guid}/impresoras", async (Guid sucursalId, PosDbContext db, VigilanciaImpresora vigilancia) =>
        {
            var servicio = ImpresionesDelPos.Impresora(db);
            var lista = new List<ImpresoraDto>();
            foreach (var impresora in await servicio.ImpresorasAsync(sucursalId, tambienDeBaja: true))
                lista.Add(await servicio.DtoAsync(impresora, vigilancia.Error(impresora.Id), vigilancia.OtraSerie(impresora.Id)));
            return lista;
        });

        // Una impresora nueva (la segunda WF-6590, la L5590): quien entró con «Configurar la impresora». Con su IP, se lee al momento.
        api.MapPost("/sucursales/{sucursalId:guid}/impresoras", async (Guid sucursalId, SolicitudNuevaImpresora s, PosDbContext db,
            VigilanciaImpresora vigilancia) =>
        {
            var control = new ServicioControl(db);
            await control.ExigirDeLaSesionAsync(s.UsuarioId, sucursalId, null, AccionControlada.ConfigurarImpresora);
            if (!await db.Sucursales.AnyAsync(x => x.Id == sucursalId))
                throw new InvalidOperationException("La sucursal no existe.");
            var servicio = ImpresionesDelPos.Impresora(db);
            var impresora = await servicio.AgregarAsync(sucursalId, s.Nombre, s.Perfil, s.Host, guardar: false);
            control.Registrar(sucursalId, null, s.UsuarioId, AccionControlada.ConfigurarImpresora,
                $"Agregó la impresora {impresora.Numero}, «{impresora.Nombre}» ({PerfilesImpresora.De(impresora.Perfil).NombreCorto})");
            await db.SaveChangesAsync();
            var error = impresora.Host is null ? null : await vigilancia.LeerAhoraAsync(impresora.Id);
            return await servicio.DtoAsync(impresora, error, vigilancia.OtraSerie(impresora.Id));
        });

        // «Colas de esta PC» (2026-12-09): lo que se cambió en el caja.json de una caja, solo para la bitácora. Con «Configurar la impresora»,
        // revisado aquí y no en la caja; el texto se arma con los campos y con un tope, sin nombres de documentos.
        api.MapPost("/sucursales/{sucursalId:guid}/impresoras/colas-de-caja", async (Guid sucursalId, SolicitudColaDeCaja s, PosDbContext db) =>
        {
            var control = new ServicioControl(db);
            await control.ExigirDeLaSesionAsync(s.UsuarioId, sucursalId, null, AccionControlada.ConfigurarImpresora);
            var caja = await db.Cajas.AsNoTracking().FirstOrDefaultAsync(c => c.Id == s.CajaId && c.SucursalId == sucursalId)
                ?? throw new InvalidOperationException("La caja no es de esta sucursal.");
            control.Registrar(sucursalId, caja.Id, s.UsuarioId, AccionControlada.ConfigurarImpresora, TextoDeColaDeCaja(caja.Nombre, s));
            await db.SaveChangesAsync();
            return Results.NoContent();
        });

        // Cómo se lee, su nombre, o darla de baja (o de alta otra vez): quien entró con «Configurar la impresora», sin volver a escribir su
        // PIN (se guarda solo, como lo demás de la Configuración). Al cambiar cómo se lee, se lee al momento.
        api.MapPut("/sucursales/{sucursalId:guid}/impresoras/{numero:int}", async (Guid sucursalId, int numero, SolicitudCambioImpresora s,
            PosDbContext db, VigilanciaImpresora vigilancia) =>
        {
            var control = new ServicioControl(db);
            await control.ExigirDeLaSesionAsync(s.UsuarioId, sucursalId, null, AccionControlada.ConfigurarImpresora);
            var servicio = ImpresionesDelPos.Impresora(db);
            var impresora = await ImpresoraAsync(db, sucursalId, numero);
            var antes = (impresora.Nombre, impresora.Activa, impresora.FactorCotizacion);
            var contadorAntes = AjustesDelContador.De(impresora);
            await servicio.CambiarAsync(impresora, s.Configuracion, s.Nombre, s.Activa, guardar: false, contador: s.Contador, factorCotizacion: s.FactorCotizacion);
            if (s.Contador is not null && AjustesDelContador.De(impresora) is var contador && contador != contadorAntes with { DesdeUtc = contador.DesdeUtc })
                control.Registrar(sucursalId, null, s.UsuarioId, AccionControlada.ConfigurarImpresora,
                    contador.Activas != contadorAntes.Activas
                        ? $"{(contador.Activas ? "Puso" : "Quitó")} las tarjetas «Copias o celular» de la impresora {impresora.Numero}, «{impresora.Nombre}»"
                        : $"Cambió las tarjetas «Copias o celular» de la impresora {impresora.Numero}: tinta {contador.CoberturaBN:0.#} % B/N y "
                          + $"{contador.CoberturaColor:0.#} % color por cara, pausa de {contador.PausaSegundos} s");
            if (Math.Abs(antes.FactorCotizacion - impresora.FactorCotizacion) > 0.001)
                control.Registrar(sucursalId, null, s.UsuarioId, AccionControlada.ConfigurarImpresora,
                    $"Cambió la corrección de cotizar de la impresora {impresora.Numero}: {antes.FactorCotizacion:0.00} → {impresora.FactorCotizacion:0.00}");
            if (antes.Nombre != impresora.Nombre)
                control.Registrar(sucursalId, null, s.UsuarioId, AccionControlada.ConfigurarImpresora,
                    $"Cambió el nombre de la impresora {impresora.Numero}: «{antes.Nombre}» → «{impresora.Nombre}»");
            if (antes.Activa != impresora.Activa)
                control.Registrar(sucursalId, null, s.UsuarioId, AccionControlada.ConfigurarImpresora,
                    $"{(impresora.Activa ? "Volvió a dar de alta" : "Dio de baja")} la impresora {impresora.Numero}, «{impresora.Nombre}»");
            await db.SaveChangesAsync();
            var error = s.Configuracion is not null && impresora.Host is not null && impresora.Activa ? await vigilancia.LeerAhoraAsync(impresora.Id)
                : vigilancia.Error(impresora.Id);
            return await servicio.DtoAsync(impresora, error, vigilancia.OtraSerie(impresora.Id));
        });

        api.MapPost("/sucursales/{sucursalId:guid}/impresoras/{numero:int}/leer", async (Guid sucursalId, int numero, PosDbContext db,
            VigilanciaImpresora vigilancia) =>
        {
            var impresora = await ImpresoraAsync(db, sucursalId, numero);
            var error = await vigilancia.LeerAhoraAsync(impresora.Id);
            return await ImpresionesDelPos.Impresora(db).DtoAsync(impresora, error, vigilancia.OtraSerie(impresora.Id));
        });

        api.MapGet("/sucursales/{sucursalId:guid}/impresoras/{numero:int}/calibracion", async (Guid sucursalId, int numero, PosDbContext db) =>
            await ImpresionesDelPos.Impresora(db).CalibracionAsync(await ImpresoraAsync(db, sucursalId, numero)));

        // Aplica la calibración de esa impresora quien entró a la caja con «Configurar la impresora», sin volver a escribir su PIN.
        api.MapPost("/sucursales/{sucursalId:guid}/impresoras/{numero:int}/calibracion", async (Guid sucursalId, int numero, SolicitudCalibracion s,
            PosDbContext db, ControlPrintEnElServicio controlPrint) =>
        {
            await new ServicioControl(db).ExigirDeLaSesionAsync(s.UsuarioId, sucursalId, null, AccionControlada.ConfigurarImpresora);
            var impresora = await ImpresoraAsync(db, sucursalId, numero);
            SinControlPrint(impresora, controlPrint);
            return await ImpresionesDelPos.Impresora(db).AplicarCalibracionAsync(impresora);
        });

        // Reinicia la ventana de medición de calibración desde ahora (auditoría 2, A8-04): conserva los factores que ya estaban aplicados.
        api.MapPost("/sucursales/{sucursalId:guid}/impresoras/{numero:int}/calibracion/reiniciar", async (Guid sucursalId, int numero,
            SolicitudCalibracion s, PosDbContext db, ControlPrintEnElServicio controlPrint) =>
        {
            var control = new ServicioControl(db);
            await control.ExigirDeLaSesionAsync(s.UsuarioId, sucursalId, null, AccionControlada.ConfigurarImpresora);
            var impresora = await ImpresoraAsync(db, sucursalId, numero);
            SinControlPrint(impresora, controlPrint);
            control.Registrar(sucursalId, null, s.UsuarioId, AccionControlada.ConfigurarImpresora,
                $"Reinició la medición de calibración de «{impresora.Nombre}»");
            return await ImpresionesDelPos.Impresora(db).ReiniciarCalibracionAsync(impresora);
        });

        // La calibración escrita a mano (2026-11-28, el dueño: para no esperar a que se junten los datos; por ejemplo, la que midió Control
        // Print): quien entró con «Configurar la impresora». Con Control Print, la 1 se calibra allá. Lo que se puso va a la bitácora.
        api.MapPut("/sucursales/{sucursalId:guid}/impresoras/{numero:int}/calibracion", async (Guid sucursalId, int numero, SolicitudCalibracionAMano s,
            PosDbContext db, ControlPrintEnElServicio controlPrint) =>
        {
            var control = new ServicioControl(db);
            await control.ExigirDeLaSesionAsync(s.UsuarioId, sucursalId, null, AccionControlada.ConfigurarImpresora);
            var impresora = await ImpresoraAsync(db, sucursalId, numero);
            SinControlPrint(impresora, controlPrint);
            var mx = System.Globalization.CultureInfo.InvariantCulture;
            control.Registrar(sucursalId, null, s.UsuarioId, AccionControlada.ConfigurarImpresora,
                $"Puso a mano la calibración de la tinta de «{impresora.Nombre}»: negro ×{s.K.ToString("0.###", mx)}, cian ×{s.C.ToString("0.###", mx)}, "
                + $"magenta ×{s.M.ToString("0.###", mx)}, amarillo ×{s.Y.ToString("0.###", mx)}"
                + (s.PaginasPorCaja is { } p ? $", caja de mantenimiento {p} caras" : ""));
            return await ImpresionesDelPos.Impresora(db).PonerCalibracionAsync(impresora, s.K, s.C, s.M, s.Y, s.PaginasPorCaja);
        });

        // Los consumibles propios de una impresora (la tinta de la L5590): como los costos de la sucursal, los ve quien tiene «Ver costos,
        // utilidad y margen» y los cambia quien además tiene «Configurar la impresora». Con Control Print también se cambian aquí: allá
        // no están. Qué cambió, sin los montos, a la bitácora; lo de antes, al historial.
        api.MapPut("/sucursales/{sucursalId:guid}/impresoras/{numero:int}/consumibles", async (Guid sucursalId, int numero,
            SolicitudConsumiblesImpresora s, PosDbContext db, ControlPrintEnElServicio controlPrint) =>
        {
            var control = new ServicioControl(db);
            await control.ExigirDeLaSesionAsync(s.UsuarioId, sucursalId, null, AccionControlada.ConfigurarImpresora);
            await control.ExigirParaVerAsync(s.UsuarioId, sucursalId, AccionControlada.VerUtilidad);
            var impresora = await ImpresoraAsync(db, sucursalId, numero);
            var cambios = await ImpresionesDelPos.Impresora(db).GuardarConsumiblesAsync(impresora, s, guardar: false);
            if (cambios.Count > 0)
            {
                // En el mismo guardado que los consumibles: qué cambió, sin los montos (la bitácora la lee también quien no ve los costos).
                control.Registrar(sucursalId, null, s.UsuarioId, AccionControlada.ConfigurarImpresora,
                    $"Cambió los costos de las impresiones: {CostosEnLaConfiguracion.Lista(cambios)}");
                await db.SaveChangesAsync();
            }
            return await EstadoCostosAsync(db, sucursalId, s.UsuarioId, controlPrint);
        });

        // Los márgenes propios de una impresora con sus propios consumibles (2026-11-08: cada impresora con su configuración de márgenes),
        // como sus consumibles: los cambia quien tiene «Configurar la impresora» y además ve los costos; con Control Print también (allá no
        // está). Sin márgenes, vuelve a los de la sucursal.
        api.MapPut("/sucursales/{sucursalId:guid}/impresoras/{numero:int}/margenes", async (Guid sucursalId, int numero,
            SolicitudMargenesImpresora s, PosDbContext db, ControlPrintEnElServicio controlPrint) =>
        {
            var control = new ServicioControl(db);
            await control.ExigirDeLaSesionAsync(s.UsuarioId, sucursalId, null, AccionControlada.ConfigurarImpresora);
            await control.ExigirParaVerAsync(s.UsuarioId, sucursalId, AccionControlada.VerUtilidad);
            var impresora = await ImpresoraAsync(db, sucursalId, numero);
            var deLaSucursal = await ImpresionesDelPos.Registro(db).CostosAsync(sucursalId);
            var cambios = await ImpresionesDelPos.Impresora(db).GuardarMargenesAsync(impresora, s, deLaSucursal, guardar: false);
            if (cambios.Count > 0)
            {
                control.Registrar(sucursalId, null, s.UsuarioId, AccionControlada.ConfigurarImpresora,
                    $"Cambió los costos de las impresiones: {CostosEnLaConfiguracion.Lista(cambios)}");
                await db.SaveChangesAsync();
            }
            return await EstadoCostosAsync(db, sucursalId, s.UsuarioId, controlPrint);
        });

        // Las curvas del margen, antes de usarlas (2026-11-08): el probador y la comparación con lo impreso. Son costos y márgenes: solo
        // para quien tiene «Ver costos, utilidad y margen», revisado aquí. No cambian nada.
        api.MapPost("/sucursales/{sucursalId:guid}/impresiones/curvas/probar", async (Guid sucursalId, SolicitudProbarCurvas s, PosDbContext db) =>
        {
            await new ServicioControl(db).ExigirParaVerAsync(s.UsuarioId, sucursalId, AccionControlada.VerUtilidad);
            return await ImpresionesDelPos.Registro(db).ProbarCurvasAsync(sucursalId, s);
        });

        api.MapPost("/sucursales/{sucursalId:guid}/impresiones/curvas/comparar", async (Guid sucursalId, SolicitudCompararCurvas s, PosDbContext db) =>
        {
            await new ServicioControl(db).ExigirParaVerAsync(s.UsuarioId, sucursalId, AccionControlada.VerUtilidad);
            return await ImpresionesDelPos.Registro(db).CompararCurvasAsync(sucursalId, s);
        });

        // ── La impresora de antes: la primera de la sucursal (una caja de antes sigue igual) ──

        api.MapGet("/sucursales/{sucursalId:guid}/impresora", async (Guid sucursalId, PosDbContext db, VigilanciaImpresora vigilancia) =>
        {
            var servicio = ImpresionesDelPos.Impresora(db);
            var primera = await servicio.PrimeraAsync(sucursalId);
            return await servicio.EstadoAsync(sucursalId, primera is null ? null : vigilancia.Error(primera.Id),
                primera is null ? null : vigilancia.OtraSerie(primera.Id));
        });

        // Cambia cómo se lee la primera impresora quien entró a la caja con «Configurar la impresora», sin volver a escribir su PIN.
        api.MapPut("/sucursales/{sucursalId:guid}/impresora", async (Guid sucursalId, SolicitudConfiguracionImpresora s, PosDbContext db,
            VigilanciaImpresora vigilancia) =>
        {
            await new ServicioControl(db).ExigirDeLaSesionAsync(s.UsuarioId, sucursalId, null, AccionControlada.ConfigurarImpresora);
            var servicio = ImpresionesDelPos.Impresora(db);
            var impresora = await servicio.GuardarConfiguracionAsync(sucursalId, s.Configuracion);
            var error = impresora.Host is null ? null : await vigilancia.LeerAhoraAsync(impresora.Id);
            return await servicio.EstadoAsync(impresora, error, vigilancia.OtraSerie(impresora.Id));
        });

        api.MapPost("/sucursales/{sucursalId:guid}/impresora/leer", async (Guid sucursalId, PosDbContext db, VigilanciaImpresora vigilancia) =>
        {
            var servicio = ImpresionesDelPos.Impresora(db);
            if (await servicio.PrimeraAsync(sucursalId) is not { } impresora)
                return await servicio.EstadoAsync(sucursalId, "Escribe la IP de la impresora.");
            return await servicio.EstadoAsync(impresora, await vigilancia.LeerAhoraAsync(impresora.Id), vigilancia.OtraSerie(impresora.Id));
        });

        // Sin impresoras todavía, la de una WF-6590 sin lecturas (sin darla de alta: es una consulta).
        api.MapGet("/sucursales/{sucursalId:guid}/impresora/calibracion", async (Guid sucursalId, PosDbContext db) =>
        {
            var servicio = ImpresionesDelPos.Impresora(db);
            return await servicio.CalibracionAsync(await servicio.PrimeraAsync(sucursalId)
                ?? new Impresora { SucursalId = sucursalId, Numero = 1, Nombre = PerfilesImpresora.WF6590.NombreCorto, Perfil = PerfilImpresora.WF6590 });
        });

        // Aplica la calibración de la primera quien entró a la caja con «Configurar la impresora», sin volver a escribir su PIN.
        api.MapPost("/sucursales/{sucursalId:guid}/impresora/calibracion", async (Guid sucursalId, SolicitudCalibracion s, PosDbContext db,
            ControlPrintEnElServicio controlPrint) =>
        {
            await new ServicioControl(db).ExigirDeLaSesionAsync(s.UsuarioId, sucursalId, null, AccionControlada.ConfigurarImpresora);
            var servicio = ImpresionesDelPos.Impresora(db);
            var impresora = (await servicio.PrimeraAsync(sucursalId, crear: true))!;
            SinControlPrint(impresora, controlPrint);
            return await servicio.AplicarCalibracionAsync(impresora);
        });

        api.MapPost("/sucursales/{sucursalId:guid}/impresora/calibracion/reiniciar", async (Guid sucursalId, SolicitudCalibracion s,
            PosDbContext db, ControlPrintEnElServicio controlPrint) =>
        {
            var control = new ServicioControl(db);
            await control.ExigirDeLaSesionAsync(s.UsuarioId, sucursalId, null, AccionControlada.ConfigurarImpresora);
            var servicio = ImpresionesDelPos.Impresora(db);
            var impresora = (await servicio.PrimeraAsync(sucursalId, crear: true))!;
            SinControlPrint(impresora, controlPrint);
            control.Registrar(sucursalId, null, s.UsuarioId, AccionControlada.ConfigurarImpresora,
                $"Reinició la medición de calibración de «{impresora.Nombre}»");
            return await servicio.ReiniciarCalibracionAsync(impresora);
        });

        // ── Los costos (Configuración › Impresoras e impresiones, 2026-10-31) ──

        // Son del negocio: los ve solo quien tiene «Ver costos, utilidad y margen», revisado aquí y no solo en la pantalla. Con Control
        // Print vienen de allá, con cuándo se leyeron.
        api.MapGet("/sucursales/{sucursalId:guid}/impresiones/costos", async (Guid sucursalId, Guid usuarioId, PosDbContext db,
            ControlPrintEnElServicio controlPrint) =>
        {
            await new ServicioControl(db).ExigirParaVerAsync(usuarioId, sucursalId, AccionControlada.VerUtilidad);
            return await EstadoCostosAsync(db, sucursalId, usuarioId, controlPrint);
        });

        // Los cambia quien entró a la caja con «Configurar la impresora» y que también los ve, sin volver a escribir su PIN (lo que se
        // escribe se guarda solo, como lo demás de la Configuración, un renglón a la vez). Los de antes se quedan en su historial y qué
        // cambió, sin los montos, en la bitácora. Con Control Print no: se cambian allá.
        api.MapPut("/sucursales/{sucursalId:guid}/impresiones/costos", async (Guid sucursalId, SolicitudCostosImpresion s, PosDbContext db,
            ControlPrintEnElServicio controlPrint) =>
        {
            var control = new ServicioControl(db);
            await control.ExigirDeLaSesionAsync(s.UsuarioId, sucursalId, null, AccionControlada.ConfigurarImpresora);
            await control.ExigirParaVerAsync(s.UsuarioId, sucursalId, AccionControlada.VerUtilidad);
            if (controlPrint.Cola.Configurado)
                throw new InvalidOperationException(CostosEnLaConfiguracion.VienenDeControlPrint);
            if (!await db.Sucursales.AnyAsync(x => x.Id == sucursalId))
                throw new InvalidOperationException("La sucursal no existe.");
            var registro = ImpresionesDelPos.Registro(db);
            var antes = await registro.CostosAsync(sucursalId);
            var despues = CostosEnLaConfiguracion.Aplicar(antes, s.Costos ?? throw new ArgumentException("Faltan los costos."));
            if (CostosEnLaConfiguracion.Cambios(antes, despues) is { Count: > 0 } cambios)
            {
                // En el mismo guardado que los costos (el mismo contexto). Qué cambió, sin los montos: la bitácora la lee también quien no
                // ve los costos (revisión del 2026-10-31); lo de antes, con sus montos, queda en el historial de los costos.
                control.Registrar(sucursalId, null, s.UsuarioId, AccionControlada.ConfigurarImpresora,
                    $"Cambió los costos de las impresiones: {CostosEnLaConfiguracion.Lista(cambios)}");
                await registro.GuardarCostosAsync(sucursalId, despues, origen: "Configuración");
            }
            return await EstadoCostosAsync(db, sucursalId, s.UsuarioId, controlPrint);
        });

        return api;
    }

    /// <summary>Los costos de la sucursal como los ve la Configuración: de dónde vienen, desde cuándo y lo que falta.</summary>
    private static async Task<EstadoCostosImpresionDto> EstadoCostosAsync(PosDbContext db, Guid sucursalId, Guid usuarioId, ControlPrintEnElServicio controlPrint)
    {
        var costos = await ImpresionesDelPos.Registro(db).CostosAsync(sucursalId);
        var guardados = await db.Set<ConfiguracionImpresion>().AsNoTracking().Where(c => c.SucursalId == sucursalId)
            .Select(c => (DateTime?)c.ModificadoUtc).FirstOrDefaultAsync();
        var deControlPrint = controlPrint.Cola.Configurado;
        var estado = controlPrint.Cola.Estado;
        var leidos = deControlPrint ? controlPrint.Cola.UltimosCostos?.LeidosUtc : null;
        var aviso = !deControlPrint ? null
            : estado.AvisoCostos ?? (estado.Contesta == false ? "Control Print no contesta: se cobra con los últimos costos que dio." : null);
        var puede = !deControlPrint && await new ServicioControl(db).PuedeAsync(usuarioId, AccionControlada.ConfigurarImpresora);
        // Los consumibles propios de cada impresora (la L5590) van aparte, y lo que les falta también se dice arriba (2026-11-03).
        var impresoras = ImpresionesDelPos.Impresora(db);
        var propios = await impresoras.ConsumiblesPropiosAsync(sucursalId);
        // Lo que cuesta de tinta una hoja llena de negro en cada impresora, con lo suyo y su calibración (2026-12-07): solo para verlo.
        var hojasLlenas = new List<HojaLlenaDto>();
        foreach (var impresora in await impresoras.ImpresorasAsync(sucursalId))
            hojasLlenas.Add(new HojaLlenaDto(impresora.Numero, impresora.Nombre,
                (long)Math.Round(CostCalculator.FullBlackLetterSheetInk(await impresoras.CostosAsync(impresora, costos)) * 100m, MidpointRounding.AwayFromZero)));
        return new EstadoCostosImpresionDto(CostosEnLaConfiguracion.De(costos), deControlPrint, leidos is { } l ? HoraMexico.ALocal(l.UtcDateTime) : null,
            guardados is { } g && g != default ? HoraMexico.ALocal(g) : null, aviso,
            [.. CostosEnLaConfiguracion.Faltan(costos), .. propios.SelectMany(p => p.Faltan)], puede, propios, hojasLlenas);
    }

    /// <summary>
    /// Lo que se anota de «Colas de esta PC» (2026-12-09): con los campos y un tope (el nombre de la cola, a lo más 80; el renglón, a lo
    /// más 300), nunca con texto libre de la caja ni con nombres de documentos.
    /// </summary>
    internal static string TextoDeColaDeCaja(string caja, SolicitudColaDeCaja s)
    {
        static string Corto(string texto, int tope) => (texto = texto.Replace('\n', ' ').Replace('\r', ' ').Trim()).Length <= tope ? texto : texto[..(tope - 1)] + "…";
        static string Numero(int? n) => n is { } x ? $"la impresora {x}" : "no se vigila";
        var cola = $"«{Corto(s.Cola, 80)}» en «{Corto(caja, 40)}»";
        var texto = s.Accion switch
        {
            AccionColaDeCaja.Vigilar => $"Colas de esta PC: {cola} pasa de «{Numero(s.Antes)}» a «{Numero(s.Despues)}»",
            AccionColaDeCaja.Conservar => $"Colas de esta PC: «Conservar documentos impresos» en {cola}: {(s.Quedo ? "se activó" : "no se activó")}",
            AccionColaDeCaja.QuitarConservar => $"Colas de esta PC: «Conservar documentos impresos» en {cola}: {(s.Quedo ? "se quitó" : "no se quitó")}",
            AccionColaDeCaja.BorrarImpresos => $"Colas de esta PC: se borraron {Math.Max(0, s.Borrados)} documentos impresos de {cola}"
                + (s.Quedaron > 0 ? $"; {s.Quedaron} no los dejó borrar Windows" : ""),
            _ => $"Colas de esta PC: {cola}",
        };
        return Corto(texto, 300);
    }

    /// <summary>La impresora con ese número en la sucursal; si no hay, un error para el cajero.</summary>
    private static async Task<Impresora> ImpresoraAsync(PosDbContext db, Guid sucursalId, int numero) =>
        await ImpresionesDelPos.Impresora(db).ImpresoraAsync(sucursalId, numero)
        ?? throw new InvalidOperationException($"La sucursal no tiene la impresora {numero}.");

    /// <summary>El costo, la ganancia y el margen de las impresiones: solo con «Ver costos, utilidad y margen» (al migrar, el dueño).</summary>
    internal static Task<bool> VeCostoAsync(PosDbContext db, Guid usuarioId) =>
        new ServicioControl(db).PuedeAsync(usuarioId, AccionControlada.VerUtilidad);

    internal static async Task<Dictionary<Guid, string>> NombresAsync(PosDbContext db, IEnumerable<TrabajoImpresion> trabajos)
    {
        // También quien cambió el precio (2026-11-29).
        var ids = trabajos.SelectMany(t => new[] { t.AtendioId, t.PrecioCambiadoPorId }).OfType<Guid>().Distinct().ToList();
        return await db.Usuarios.Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Nombre);
    }

    /// <summary>
    /// Con Control Print, los costos de la sucursal vienen de allá (y se reemplazan cuando cambian): la calibración que se guarda en ellos
    /// (la de la 1) no llegaría a las impresiones y se perdería sola. Se hace en Control Print, como los costos (auditoría, 2026-11-04). Las
    /// que calibran en lo suyo (la L5590, otra WF-6590) sí se aplican aquí.
    /// </summary>
    private static void SinControlPrint(Impresora impresora, ControlPrintEnElServicio controlPrint)
    {
        if (controlPrint.Cola.Configurado && impresora.CalibraEnLaSucursal(ServicioImpresora.Propios(impresora)))
            throw new InvalidOperationException("Los costos vienen de Control Print: la calibración de esta impresora se aplica allá, como los costos.");
    }

    /// <summary>El producto de los servicios registrados, si el POS lo da (2026-12-02).</summary>
    private static IProductosDeLosServicios? ProductosDe(HttpContext http) => http.RequestServices.GetService(typeof(IProductosDeLosServicios)) as IProductosDeLosServicios;

    /// <summary>
    /// Los servicios de esas impresiones, con cuántas lleva cada uno (para F2, 2026-11-28). Con <paramref name="productos"/>, si un servicio
    /// registrado ya no tiene su producto para cobrarlo (2026-12-02): la tarjeta dice que se cobrará en «Impresiones».
    /// </summary>
    private static async Task<Func<TrabajoImpresion, ServicioDeImpresionDto?>> ServiciosAsync(PosDbContext db, IReadOnlyCollection<TrabajoImpresion> trabajos,
        IProductosDeLosServicios? productos = null)
    {
        var servicios = await ImpresionesDelPos.Servicios(db).DeAsync(trabajos);
        if (servicios.Count == 0)
            return _ => null;
        var sinProducto = new HashSet<string>(StringComparer.Ordinal);
        if (productos is not null && trabajos.FirstOrDefault()?.SucursalId is { } sucursalId)
        {
            foreach (var clave in servicios.Values.Select(x => x.Clave).Distinct())
            {
                if (ServiciosConSuProducto.Codigo(clave) is { } codigo && !await productos.EstaAsync(db, sucursalId, codigo))
                    sinProducto.Add(clave);
            }
        }
        var ids = servicios.Keys.ToList();
        var cuantas = await db.Set<TrabajoImpresion>().AsNoTracking().Where(t => t.ServicioId != null && ids.Contains(t.ServicioId.Value))
            .GroupBy(t => t.ServicioId!.Value).Select(g => new { g.Key, Cuantas = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Cuantas);
        return t => t.ServicioId is { } id && servicios.TryGetValue(id, out var x)
            ? new ServicioDeImpresionDto(x.Id, x.Clave, x.Nombre, x.Nota, x.CobradoCentavos, t.PrecioDeLaImpresionCentavos, cuantas.GetValueOrDefault(id, 1),
                t.Tipo != TipoTrabajoImpresion.Copia && sinProducto.Contains(x.Clave))
            : null;
    }

    /// <summary>Esas impresiones como las ve F2 (con su costo si quien pregunta lo ve).</summary>
    internal static async Task<List<ImpresionPorCobrarDto>> PorCobrarDeAsync(PosDbContext db, Guid sucursalId, Guid usuarioId, List<TrabajoImpresion> trabajos,
        IProductosDeLosServicios? productos = null)
    {
        var costos = await ImpresionesDelPos.Registro(db).CostosPorImpresoraAsync(sucursalId);
        var impresoras = await ImpresionesDelPos.Impresora(db).NombresAsync(sucursalId);
        var servicios = await ServiciosAsync(db, trabajos, productos);
        var nombres = await NombresAsync(db, trabajos);
        var veCosto = await VeCostoAsync(db, usuarioId);
        return trabajos.Select(t => PorCobrar(t, nombres, veCosto, costos, impresoras, servicios)).ToList();
    }

    internal static ImpresionPorCobrarDto PorCobrar(TrabajoImpresion t, Dictionary<Guid, string> nombres, bool veCosto, CostSettings costos,
        Func<Guid?, string?> impresoras, Func<TrabajoImpresion, ServicioDeImpresionDto?>? servicios = null) =>
        PorCobrar(t, nombres, veCosto, _ => costos, impresoras, servicios);

    internal static ImpresionPorCobrarDto PorCobrar(TrabajoImpresion t, Dictionary<Guid, string> nombres, bool veCosto,
        Func<TrabajoImpresion, CostSettings> costosPorTrabajo, Func<Guid?, string?> impresoras, Func<TrabajoImpresion, ServicioDeImpresionDto?>? servicios = null) =>
        new(t.Id, t.Documento, t.Pc, HoraMexico.ALocal(t.ImpresoUtc), t.Paginas, t.Caras, t.Color, t.Tamano, t.PrecioCentavos,
            t.AtendioId is { } a ? nombres.GetValueOrDefault(a) : null, null, t.Nota,
            veCosto ? RegistroImpresiones.Costo(t) : null, t.Tipo, t.CarasContadas, RegistroImpresiones.PrecioSoloLoQueSalio(t, costosPorTrabajo(t)),
            t.PrecioCompletoCentavos, impresoras(t.ImpresoraId), t.Estado, t.Medido, t.Copias, t.CarasColor, t.TipoPapel, t.Duplex,
            t.Miniatura is not null, TarjetasDelContador.Dto(t), t.PrecioCotizadoCentavos, t.PrecioImpresoCentavos, t.CobraLoCotizado,
            servicios?.Invoke(t), null, t.Hojas, ApiPrecioDeImpresiones.Dto(t, nombres), t.NumeroDelDia, t.PapelProducto,
            t.PapelVarianteId);

    /// <summary>
    /// Cuántas faltan por cobrar y la firma de cada lista, sin las listas. Las firmas cambian también con las marcas de los tickets del
    /// celular (2026-11-28), para que F2 y el celular vuelvan a leer.
    /// </summary>
    public static async Task<ResumenPorCobrarDto> ResumenAsync(PosDbContext db, Guid sucursalId, ControlPrintEnElServicio controlPrint,
        ImpresionesEnElCelular enElCelular, CancellationToken ct = default)
    {
        var (cuantas, firma) = await ImpresionesDelPos.Registro(db).CuantosPorCobrarAsync(sucursalId, ct);
        var cola = enElCelular.Marcar(await controlPrint.ParaLaCajaAsync(db, sucursalId, conCosto: false, ct));
        return new ResumenPorCobrarDto(cuantas, unchecked(firma * 31 + enElCelular.Version), cola.Trabajos.Count, cola.Version, cola.Configurado,
            cola.Contesta, cola.Aviso, cola.CobradasDosVeces);
    }

    /// <summary>Lo que falta cobrar en la sucursal como lo ve F2, sin costos (para el celular, 2026-11-28).</summary>
    public static async Task<List<ImpresionPorCobrarDto>> PorCobrarSinCostoAsync(PosDbContext db, Guid sucursalId, CancellationToken ct = default)
    {
        var registro = ImpresionesDelPos.Registro(db);
        var trabajos = await registro.PorCobrarAsync(sucursalId, ct: ct);
        var costos = await registro.CostosPorImpresoraAsync(sucursalId, ct);
        var nombres = await NombresAsync(db, trabajos);
        var impresoras = await ImpresionesDelPos.Impresora(db).NombresAsync(sucursalId, ct);
        return [.. trabajos.Select(t => PorCobrar(t, nombres, veCosto: false, costos, impresoras))];
    }

    /// <summary>Unas impresiones del módulo (ya cargadas para cobrar) como las ve F2, sin costos.</summary>
    public static async Task<List<ImpresionPorCobrarDto>> SinCostoAsync(PosDbContext db, Guid sucursalId, IReadOnlyList<TrabajoImpresion> trabajos,
        CancellationToken ct = default)
    {
        if (trabajos.Count == 0)
            return [];
        var costos = await ImpresionesDelPos.Registro(db).CostosPorImpresoraAsync(sucursalId, ct);
        var nombres = await NombresAsync(db, trabajos);
        var impresoras = await ImpresionesDelPos.Impresora(db).NombresAsync(sucursalId, ct);
        return [.. trabajos.Select(t => PorCobrar(t, nombres, veCosto: false, costos, impresoras))];
    }

    /// <summary>El papel de una impresora, con lo que dijo ella en su última lectura (si se quedó sin papel, sus bandejas).</summary>
    /// <summary>P sin departamento de papel, con un producto que no es de los papeles de la Configuración (el dueño, 2026-12-02).</summary>
    public const string SinDepartamentoDePapel =
        "Sin departamento de papel, P solo elige uno de los papeles de la Configuración de esa impresora que tienen su producto del inventario.";

    private static async Task<PapelImpresoraDto> PapelAsync(PosDbContext db, Impresora impresora, VigilanciaImpresora vigilancia)
    {
        var papel = ImpresionesDelPos.Papel(db);
        var (sinPapel, bandejas) = vigilancia.Papel(impresora.Id);
        var estados = await papel.EstadoAsync(impresora, sinPapel, bandejas);
        return new PapelImpresoraDto(impresora.Numero, impresora.Nombre, [.. estados.Select(e => new CharolaPapelDto(
            e.Charola.Numero, e.Charola.Nombre, e.Charola.Capacidad, e.Llenado?.Tamano ?? e.Charola.TamanoPorOmision.ToString(), e.Quedan, e.Esperadas,
            e.HastaLocal, e.Pico, e.SinPapel, e.Llenado is { } l ? HoraMexico.ALocal(l.AnotadoUtc) : null, e.Llenado?.Puestas, e.Nivel?.ToString()))]);
    }
}
