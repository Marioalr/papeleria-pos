using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Storage;
using PapeleriaPos.Impresiones.Datos;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Catalogo;
using PapeleriaPos.Nucleo.Clientes;
using PapeleriaPos.Nucleo.Configuracion;
using PapeleriaPos.Nucleo.Control;
using PapeleriaPos.Nucleo.Historico;
using PapeleriaPos.Nucleo.Importacion;
using PapeleriaPos.Nucleo.Inventario;
using PapeleriaPos.Nucleo.Telegram;
using PapeleriaPos.Nucleo.Turnos;
using PapeleriaPos.Nucleo.Usuarios;
using PapeleriaPos.Nucleo.Ventas;

namespace PapeleriaPos.Datos;

public class PosDbContext(DbContextOptions<PosDbContext> options) : DbContext(options)
{
    public DbSet<Sucursal> Sucursales => Set<Sucursal>();
    public DbSet<Departamento> Departamentos => Set<Departamento>();
    public DbSet<Marca> Marcas => Set<Marca>();
    public DbSet<Producto> Productos => Set<Producto>();
    public DbSet<Variante> Variantes => Set<Variante>();
    public DbSet<Presentacion> Presentaciones => Set<Presentacion>();
    public DbSet<CodigoBarras> CodigosBarras => Set<CodigoBarras>();
    public DbSet<Precio> Precios => Set<Precio>();
    public DbSet<PrecioHistorial> PreciosHistorial => Set<PrecioHistorial>();
    public DbSet<Proveedor> Proveedores => Set<Proveedor>();
    public DbSet<ProveedorVariante> ProveedoresVariantes => Set<ProveedorVariante>();
    public DbSet<MovimientoInventario> MovimientosInventario => Set<MovimientoInventario>();
    public DbSet<Existencia> Existencias => Set<Existencia>();
    public DbSet<VentaHistorica> VentasHistoricas => Set<VentaHistorica>();
    public DbSet<VentaHistoricaLinea> VentasHistoricasLineas => Set<VentaHistoricaLinea>();
    public DbSet<HistorialDeEleventa> HistorialesDeEleventa => Set<HistorialDeEleventa>();
    public DbSet<MapeoImportacion> MapeosImportacion => Set<MapeoImportacion>();
    public DbSet<Secuencia> Secuencias => Set<Secuencia>();
    public DbSet<Usuario> Usuarios => Set<Usuario>();
    public DbSet<Caja> Cajas => Set<Caja>();
    public DbSet<Turno> Turnos => Set<Turno>();
    public DbSet<MovimientoCaja> MovimientosCaja => Set<MovimientoCaja>();
    public DbSet<AperturaCajon> AperturasCajon => Set<AperturaCajon>();
    public DbSet<Venta> Ventas => Set<Venta>();
    public DbSet<EnvioAEleventa> EnviosAEleventa => Set<EnvioAEleventa>();
    public DbSet<RecepcionEleventaRenglon> RecepcionesEnEleventa => Set<RecepcionEleventaRenglon>();
    public DbSet<AperturaEleventa> AperturasEnEleventa => Set<AperturaEleventa>();
    public DbSet<ExistenciaInicialEleventa> ExistenciasInicialesEnEleventa => Set<ExistenciaInicialEleventa>();
    public DbSet<ClienteRegistrado> ClientesRegistrados => Set<ClienteRegistrado>();
    public DbSet<MovimientoCredito> MovimientosCredito => Set<MovimientoCredito>();
    public DbSet<Abono> Abonos => Set<Abono>();
    public DbSet<RevisionCredito> RevisionesCredito => Set<RevisionCredito>();
    public DbSet<DecisionDepuracion> DecisionesDepuracion => Set<DecisionDepuracion>();
    public DbSet<MayoreoPorRevisar> MayoreoPorRevisar => Set<MayoreoPorRevisar>();
    public DbSet<VentaLinea> VentasLineas => Set<VentaLinea>();
    public DbSet<Cobro> Cobros => Set<Cobro>();
    public DbSet<Corte> Cortes => Set<Corte>();
    public DbSet<CorteConteo> CortesConteo => Set<CorteConteo>();
    public DbSet<ConfiguracionTicket> ConfiguracionesTicket => Set<ConfiguracionTicket>();
    public DbSet<ConfiguracionSucursal> ConfiguracionesSucursal => Set<ConfiguracionSucursal>();

    /// <summary>Quién es esta instalación: una sola fila, con su sucursal y su época (<see cref="IdentidadDeLaInstalacion"/>).</summary>
    public DbSet<EstaInstalacion> Instalacion => Set<EstaInstalacion>();

    /// <summary>De antes de la entrega 1: solo la lee la migración a <see cref="PermisosUsuario"/> (<see cref="MigracionPermisos"/>).</summary>
    public DbSet<ReglaPermiso> ReglasPermiso => Set<ReglaPermiso>();
    public DbSet<PermisoUsuario> PermisosUsuario => Set<PermisoUsuario>();
    public DbSet<Autorizacion> Autorizaciones => Set<Autorizacion>();
    public DbSet<Bitacora> Bitacora => Set<Bitacora>();

    /// <summary>Lo completo de un renglón de la bitácora que cambió muchas cosas a la vez (una importación de Excel).</summary>
    public DbSet<DetalleBitacora> DetallesBitacora => Set<DetalleBitacora>();
    public DbSet<Devolucion> Devoluciones => Set<Devolucion>();
    public DbSet<DevolucionLinea> DevolucionesLineas => Set<DevolucionLinea>();
    public DbSet<ChatTelegram> ChatsTelegram => Set<ChatTelegram>();
    public DbSet<CodigoVinculacion> CodigosVinculacion => Set<CodigoVinculacion>();
    public DbSet<SolicitudRemota> SolicitudesRemotas => Set<SolicitudRemota>();
    public DbSet<MensajeTelegram> MensajesTelegram => Set<MensajeTelegram>();
    public DbSet<Compra> Compras => Set<Compra>();
    public DbSet<CompraConteo> ComprasConteo => Set<CompraConteo>();
    public DbSet<CompraRenglon> ComprasRenglones => Set<CompraRenglon>();
    public DbSet<CompraDocumento> ComprasDocumentos => Set<CompraDocumento>();
    public DbSet<LigaProveedor> LigasProveedor => Set<LigaProveedor>();
    public DbSet<OrdenCompra> OrdenesCompra => Set<OrdenCompra>();
    public DbSet<OrdenRenglon> OrdenesRenglones => Set<OrdenRenglon>();
    public DbSet<AperturaPaquete> AperturasPaquete => Set<AperturaPaquete>();
    public DbSet<AjusteInventario> AjustesInventario => Set<AjusteInventario>();

    /// <summary>Lo que llegó de un producto con «Agregar inventario» (como en eleventa, 2026-10-24): el documento de su movimiento.</summary>
    public DbSet<EntradaInventario> EntradasInventario => Set<EntradaInventario>();
    public DbSet<CostoCapturado> CostosCapturados => Set<CostoCapturado>();

    /// <summary>Los traspasos por archivo, provisionales mientras no exista el servidor (2026-11-26): el lado de esta sucursal.</summary>
    public DbSet<Traspaso> Traspasos => Set<Traspaso>();
    public DbSet<TraspasoRenglon> TraspasosRenglones => Set<TraspasoRenglon>();
    public DbSet<ConteoCiclico> ConteosCiclicos => Set<ConteoCiclico>();
    public DbSet<ConteoCiclicoRenglon> ConteosCiclicosRenglones => Set<ConteoCiclicoRenglon>();
    public DbSet<ConteoDepartamento> ConteosDepartamento => Set<ConteoDepartamento>();
    public DbSet<CapturaConteo> CapturasConteo => Set<CapturaConteo>();
    public DbSet<ConteoDepartamentoRenglon> ConteosDepartamentoRenglones => Set<ConteoDepartamentoRenglon>();
    public DbSet<ConteoDelCelular> ConteosDelCelular => Set<ConteoDelCelular>();
    public DbSet<ConteoDelCelularRenglon> ConteosDelCelularRenglones => Set<ConteoDelCelularRenglon>();
    public DbSet<RenglonHojaCodigos> HojaCodigos => Set<RenglonHojaCodigos>();
    public DbSet<Busqueda> Busquedas => Set<Busqueda>();
    public DbSet<Sinonimo> Sinonimos => Set<Sinonimo>();

    /// <summary>Lo que se señala (entrega 13): los exhibidores y las temporadas, sus lugares y lo acomodado en ellos.</summary>
    public DbSet<Exhibidor> Exhibidores => Set<Exhibidor>();

    public DbSet<LugarExhibidor> LugaresExhibidor => Set<LugarExhibidor>();
    public DbSet<ProductoExhibido> ProductosExhibidos => Set<ProductoExhibido>();

    /// <summary>Las fotos de los productos (entrega 13, parte 2): una por variante, ya chica.</summary>
    public DbSet<FotoProducto> FotosProducto => Set<FotoProducto>();

    /// <summary>Cada temporada en cada año (entrega 13, parte 3): cuándo se confirmaron sus precios y cuándo se terminó, con su resumen.</summary>
    public DbSet<TemporadaDelAnio> TemporadasDelAnio => Set<TemporadaDelAnio>();

    public DbSet<RenglonTemporadaDelAnio> TemporadasDelAnioRenglones => Set<RenglonTemporadaDelAnio>();

    /// <summary>Lo que se contó al terminar cada temporada, con lo que decía el sistema al contarlo.</summary>
    public DbSet<ContadoDeTemporada> ContadosDeTemporada => Set<ContadoDeTemporada>();

    /// <summary>Las tarjetas de precio que se imprimieron, con el precio y el código con que salieron.</summary>
    public DbSet<TarjetaDePrecio> TarjetasDePrecio => Set<TarjetaDePrecio>();

    /// <summary>Lo que se pregunta en el verificador (F9): una por consulta.</summary>
    public DbSet<ConsultaDePrecio> ConsultasDePrecio => Set<ConsultaDePrecio>();

    /// <summary>Las promociones con fechas (fase 3): van en la copia de las cajas, con sus fechas y a qué tocan.</summary>
    public DbSet<Promocion> Promociones => Set<Promocion>();

    public DbSet<AlcancePromocion> AlcancesPromocion => Set<AlcancePromocion>();

    /// <summary>Lo quitado de lo que lleva la copia de las cajas, con su versión (entrega 5, parte 2): lo escribe la base al guardar.</summary>
    public DbSet<Borrado> Borrados => Set<Borrado>();

    /// <summary>Lo que falta subir al central: lo escriben los disparadores de <see cref="BandejaDelCentral"/>, si está encendida.</summary>
    public DbSet<PorSubir> PorSubir => Set<PorSubir>();

    /// <summary>Los avisos de la caja (el «!» de arriba, 2026-11-28): los pone y los quita cada módulo por <see cref="RegistroAvisos"/>.</summary>
    public DbSet<PapeleriaPos.Nucleo.Avisos.Aviso> Avisos => Set<PapeleriaPos.Nucleo.Avisos.Aviso>();

    /// <summary>Reloj para <see cref="IVersionado.ModificadoUtc"/> y el historial de precios; las pruebas lo fijan.</summary>
    public TimeProvider Reloj { get; init; } = TimeProvider.System;

    private IInterruptorConEleventa? _interruptor;
    private bool _interruptorBuscado;

    /// <summary>
    /// El «Interruptor con eleventa» de esta instalación (terminar el puente, sección 6; <see cref="IInterruptorConEleventa"/>): el del
    /// servicio que creó este contexto, y vacío sin él (las herramientas y las pruebas de la base). Vacío es «apagado», y esta PC no da de alta
    /// nada en eleventa: así nunca encolan nada del catálogo (respuesta 8 de la revisora). Las pruebas pueden poner uno.
    /// </summary>
    public IInterruptorConEleventa? Interruptor
    {
        get
        {
            if (!_interruptorBuscado)
            {
                _interruptorBuscado = true;
                // El servicio lo registra; el contexto lo toma de quien lo creó, también si lo crea una prueba con las opciones del servicio.
                _interruptor = Microsoft.EntityFrameworkCore.Infrastructure.AccessorExtensions.GetService<
                        Microsoft.EntityFrameworkCore.Infrastructure.IDbContextOptions>(this)
                    .FindExtension<Microsoft.EntityFrameworkCore.Infrastructure.CoreOptionsExtension>()?.ApplicationServiceProvider
                    ?.GetService(typeof(IInterruptorConEleventa)) as IInterruptorConEleventa;
            }
            return _interruptor;
        }
        init => (_interruptor, _interruptorBuscado) = (value, true);
    }

    /// <summary>Cómo está el interruptor de esta instalación; sin él, apagado.</summary>
    public Nucleo.Contratos.EstadoDelInterruptor ElInterruptor => Interruptor?.Estado ?? Nucleo.Contratos.EstadoDelInterruptor.Apagado;

    /// <summary>
    /// Lo que se guarda a continuación cambia algo de eleventa con el interruptor prendido (lo revisó quien guarda): si al guardar ya no está
    /// prendido, no se guarda (<see cref="InterruptorApagado"/>), en lugar de guardarse aquí sin bajar a eleventa. Vale para un solo guardado.
    /// </summary>
    public bool ConElInterruptor { get; set; }

    /// <summary>
    /// Cada conexión que abre, con <c>synchronous=FULL</c> y <c>busy_timeout</c> (<see cref="AjustesContraApagones"/>),
    /// la cree quien la cree: el servicio, las herramientas o las pruebas.
    /// </summary>
    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder) => optionsBuilder.AddInterceptors(AjustesAlAbrir.Instancia);

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        configurationBuilder.Properties<Cantidad>().HaveConversion<CantidadConverter>();
        configurationBuilder.Properties<DateTime>().HaveConversion<UtcConverter>();
        configurationBuilder.Properties<Enum>().HaveConversion<string>();
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // Las tablas del módulo de impresión las mapea el módulo; sus llaves foráneas hacia el POS van en
        // Configuracion/ImpresionesConfiguracion.cs. No tienen DbSet aquí: el POS las usa por ImpresionesDelPos.
        ModeloImpresiones.Configurar(modelBuilder);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(PosDbContext).Assembly);

        // Nada se borra en cascada: el catálogo se desactiva y el kardex nunca se toca.
        foreach (var fk in modelBuilder.Model.GetEntityTypes().SelectMany(t => t.GetForeignKeys()))
            fk.DeleteBehavior = DeleteBehavior.Restrict;
    }

    private List<Func<CancellationToken, Task>>? _alGuardar;

    /// <summary>
    /// Si lo que se guarda del catálogo entra a la bandeja hacia eleventa (<see cref="BandejaDelCatalogo"/>), con las reglas del interruptor con
    /// eleventa. Lo apagan la lectura de eleventa y la importación (<see cref="SinEncolarElCatalogo"/>): lo que guardan viene de eleventa.
    /// </summary>
    public bool EncolarElCatalogo { get; private set; } = true;

    /// <summary>
    /// Mientras no se suelte, lo que se guarde del catálogo no entra a la bandeja hacia eleventa: para lo que viene de eleventa (la lectura,
    /// la importación). Al soltarlo, queda como estaba.
    /// </summary>
    public IDisposable SinEncolarElCatalogo()
    {
        var antes = EncolarElCatalogo;
        EncolarElCatalogo = false;
        return new AlSoltar(() => EncolarElCatalogo = antes);
    }

    private sealed class AlSoltar(Action soltar) : IDisposable
    {
        private Action? _soltar = soltar;

        public void Dispose() => Interlocked.Exchange(ref _soltar, null)?.Invoke();
    }

    /// <summary>
    /// Lo que se decide al guardar, ya con el candado de escritura (revisión del PR #144): <paramref name="decidir"/> corre en la
    /// transacción del siguiente guardado, antes de mandar los cambios, y con lo que lee ahí decide lo que se guarda. Es para lo
    /// que se decidió con lo que se leyó antes y que otro guardado de en medio pudo cambiar: dar de baja a quien eleventa dio de
    /// baja solo si queda alguien más que dé los PIN, la misma regla que «Usuarios y permisos» revisa en su transacción. Se
    /// guarda con <see cref="SaveChangesAsync(bool, CancellationToken)"/>.
    /// </summary>
    public void DecidirAlGuardar(Func<CancellationToken, Task> decidir) => (_alGuardar ??= []).Add(decidir);

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        if (_alGuardar is not null)
            throw new InvalidOperationException("Lo que se decide al guardar (DecidirAlGuardar) se guarda con SaveChangesAsync.");
        var tomado = TomarElInterruptor();
        try
        {
            return GuardarSinTomar(acceptAllChangesOnSuccess);
        }
        finally
        {
            if (tomado)
                _guardaConElInterruptor = false;
        }
    }

    private int GuardarSinTomar(bool acceptAllChangesOnSuccess)
    {
        var versiones = Revisar();
        if (!versiones.Alguna)
            return base.SaveChanges(acceptAllChangesOnSuccess);
        // Lo que se lee, antes de tomar el candado de escritura.
        if (versiones.PresentacionesPorLeer is { Count: > 0 } porLeer)
            versiones.Variantes(Presentaciones.AsNoTracking().Where(p => porLeer.Contains(p.Id)).Select(p => new { p.Id, p.VarianteId })
                .AsEnumerable().Select(p => (p.Id, p.VarianteId)));
        using var propia = Database.CurrentTransaction is null ? Database.BeginTransaction() : null;
        try
        {
            return GuardarConVersiones(versiones, propia, acceptAllChangesOnSuccess);
        }
        catch
        {
            NumeroDelDia.Deshacer(versiones.PorNumerar);
            foreach (var b in versiones.BitacoraNueva)
                b.Huella = null;
            throw;
        }
    }

    private int GuardarConVersiones(VersionesPorSubir versiones, IDbContextTransaction? propia, bool acceptAllChangesOnSuccess)
    {
        if (versiones.PorNumerar.Count > 0)
            // Lo mismo que el guardado asíncrono, sin esperar: cada paso ya terminó al regresar.
            NumeroDelDia.NumerarAsync(versiones.PorNumerar, t => NumeroDelDia.YaNumeradosAsync(this, t, default), nombre =>
            {
                using var comando = ComandoParaSubir(nombre);
                return Task.FromResult(Convert.ToInt64(comando.ExecuteScalar()));
            }).GetAwaiter().GetResult();
        // SQLite no espera en lo asíncrono: esto termina al regresar, como el número del día de arriba.
        EncolarElCatalogoAsync(versiones, default).GetAwaiter().GetResult();
        SinDetectar(() => SubirVersiones(versiones, nombre =>
        {
            using var comando = ComandoParaSubir(nombre);
            return Convert.ToInt64(comando.ExecuteScalar());
        }));
        if (versiones.BitacoraNueva.Count > 0)
            EncadenarBitacora(versiones.BitacoraNueva);
        var cambios = base.SaveChanges(acceptAllChangesOnSuccess);
        propia?.Commit();
        return cambios;
    }

    public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        var tomado = TomarElInterruptor();
        try
        {
            return await GuardarSinTomarAsync(acceptAllChangesOnSuccess, cancellationToken);
        }
        finally
        {
            if (tomado)
                _guardaConElInterruptor = false;
        }
    }

    private bool _guardaConElInterruptor;

    /// <summary>
    /// Si este guardado lo autorizó el interruptor prendido (<see cref="ConElInterruptor"/>): la bandeja encola lo de eleventa con esa decisión,
    /// la de antes de tomar el candado de escritura, aunque el interruptor se apague mientras se espera ese candado (lo encolado se manda
    /// siempre, G2 a). Si no, decide con cómo está el interruptor al encolar.
    /// </summary>
    internal bool GuardaConElInterruptor => _guardaConElInterruptor;

    /// <summary>
    /// Al entrar al guardado: si lo que se guarda pidió el interruptor prendido (<see cref="ConElInterruptor"/>) y ya no lo está, no se guarda
    /// (sección 6, M8). Regresa si este guardado lo tomó (para soltarlo al terminar).
    /// </summary>
    private bool TomarElInterruptor()
    {
        if (!ConElInterruptor)
            return false;
        ConElInterruptor = false;
        if (ElInterruptor != Nucleo.Contratos.EstadoDelInterruptor.Prendido)
            throw new InterruptorApagado(Interruptor?.NoSeGuardo() ?? Nucleo.Contratos.TextosDelInterruptor.NoSeGuardo(null, ElInterruptor));
        _guardaConElInterruptor = true;
        return true;
    }

    private async Task<int> GuardarSinTomarAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken)
    {
        if (_alGuardar is { } decisiones)
        {
            _alGuardar = null;
            // El candado de escritura desde antes de decidir (SQLite: BEGIN IMMEDIATE): nadie guarda entre lo que se lee y lo que se guarda.
            await using var transaccion = Database.CurrentTransaction is null ? await Database.BeginTransactionAsync(cancellationToken) : null;
            foreach (var decidir in decisiones)
                await decidir(cancellationToken);
            var guardados = await SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
            if (transaccion is not null)
                await transaccion.CommitAsync(cancellationToken);
            return guardados;
        }
        var versiones = Revisar();
        if (!versiones.Alguna)
            return await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
        if (versiones.PresentacionesPorLeer is { Count: > 0 } porLeer)
            versiones.Variantes((await Presentaciones.AsNoTracking().Where(p => porLeer.Contains(p.Id)).Select(p => new { p.Id, p.VarianteId })
                .ToListAsync(cancellationToken)).Select(p => (p.Id, p.VarianteId)));
        await using var propia = Database.CurrentTransaction is null ? await Database.BeginTransactionAsync(cancellationToken) : null;
        try
        {
            return await GuardarConVersionesAsync(versiones, propia, acceptAllChangesOnSuccess, cancellationToken);
        }
        catch
        {
            // La transacción regresa los contadores: el número que se puso ya no vale (un reintento lo repetiría).
            NumeroDelDia.Deshacer(versiones.PorNumerar);
            foreach (var b in versiones.BitacoraNueva)
                b.Huella = null;
            throw;
        }
    }

    private async Task<int> GuardarConVersionesAsync(VersionesPorSubir versiones, IDbContextTransaction? propia, bool acceptAllChangesOnSuccess,
        CancellationToken cancellationToken)
    {
        var subidas = new Dictionary<string, long>();
        foreach (var nombre in versiones.PorSubir)
        {
            await using var comando = ComandoParaSubir(nombre);
            subidas[nombre] = Convert.ToInt64(await comando.ExecuteScalarAsync(cancellationToken));
        }
        // El número del día de las impresiones nuevas, ya con el candado de escritura: dos cajas a la vez no repiten número.
        if (versiones.PorNumerar.Count > 0)
            await NumeroDelDia.NumerarAsync(versiones.PorNumerar, t => NumeroDelDia.YaNumeradosAsync(this, t, cancellationToken), async nombre =>
            {
                await using var comando = ComandoParaSubir(nombre);
                return Convert.ToInt64(await comando.ExecuteScalarAsync(cancellationToken));
            });
        // Lo del catálogo, a la bandeja hacia eleventa en esta misma transacción (terminar el puente, G3).
        await EncolarElCatalogoAsync(versiones, cancellationToken);
        SinDetectar(() => SubirVersiones(versiones, nombre => subidas[nombre]));
        if (versiones.BitacoraNueva.Count > 0)
            await EncadenarBitacoraAsync(versiones.BitacoraNueva, cancellationToken);
        var cambios = await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
        if (propia is not null)
            await propia.CommitAsync(cancellationToken);
        return cambios;
    }

    /// <summary>
    /// Lo que se revisa antes de guardar, comparando lo seguido una sola vez, al entrar. Cada <c>ChangeTracker.Entries</c> vuelve a
    /// comparar todo, y aquí hay unas 15: con el catálogo seguido (la lectura de eleventa, cada 5 minutos) eran 650 MB de basura por
    /// guardado, con la base apartada para escribir. El guardado de verdad compara otra vez: ve la versión y la hora que se pusieron.
    /// Quien apagó la detección para un lote la lleva él: aquí no se compara ni se prende.
    /// </summary>
    private VersionesPorSubir Revisar()
    {
        if (ChangeTracker.AutoDetectChangesEnabled)
            ChangeTracker.DetectChanges();
        VersionesPorSubir versiones = null!;
        SinDetectar(() =>
        {
            AlertasTelegram.RevisarBitacora(this);
            versiones = PrepararCambios();
        });
        return versiones;
    }

    /// <summary>
    /// Lo del catálogo, a la bandeja hacia eleventa (<see cref="BandejaDelCatalogo"/>), sin volver a comparar lo seguido: lo que cambió ya se
    /// comparó al entrar (<see cref="Revisar"/>), y cada <c>ChangeTracker.Entries</c> con la detección prendida lo volvería a comparar todo.
    /// Después, la detección queda como estaba.
    /// </summary>
    private async Task EncolarElCatalogoAsync(VersionesPorSubir versiones, CancellationToken ct)
    {
        var antes = ChangeTracker.AutoDetectChangesEnabled;
        ChangeTracker.AutoDetectChangesEnabled = false;
        try
        {
            await BandejaDelCatalogo.AlGuardarAsync(this, versiones.DeLaCopia, versiones.VariantesQuitadas, ct);
        }
        finally
        {
            ChangeTracker.AutoDetectChangesEnabled = antes;
        }
    }

    /// <summary>Corre <paramref name="revisar"/> sin volver a comparar lo seguido; después, la detección queda como estaba.</summary>
    private void SinDetectar(Action revisar)
    {
        var antes = ChangeTracker.AutoDetectChangesEnabled;
        ChangeTracker.AutoDetectChangesEnabled = false;
        try
        {
            revisar();
        }
        finally
        {
            ChangeTracker.AutoDetectChangesEnabled = antes;
        }
    }

    /// <summary>Sube un contador en la transacción abierta y dice cuánto quedó (<see cref="ComandoParaSubir"/>).</summary>
    internal async Task<long> SubirContadorAsync(string nombre, CancellationToken ct)
    {
        await using var comando = ComandoParaSubir(nombre);
        return Convert.ToInt64(await comando.ExecuteScalarAsync(ct));
    }

    /// <summary>
    /// Sube un contador de versión en la base, en la transacción abierta (que tiene el candado de escritura), y regresa el
    /// valor que quedó (<see cref="Secuencia.Subir"/>): dos cambios a la vez dan dos versiones distintas, y ninguna caja ve un
    /// cambio sin su versión. Antes la del catálogo se leía antes de la transacción y dos guardados juntos podían quedar con
    /// la misma; con los cambios de la copia, el segundo no le llegaría a una caja que ya pidió esa versión.
    /// </summary>
    private System.Data.Common.DbCommand ComandoParaSubir(string nombre)
    {
        var comando = Database.GetDbConnection().CreateCommand();
        comando.Transaction = Database.CurrentTransaction!.GetDbTransaction();
        comando.CommandText = Secuencia.Subir(nombre);
        return comando;
    }

    /// <summary>
    /// Lo que cambia los saldos que conocen las cajas: un movimiento de la cuenta, un abono (verificar o cancelar cambia lo
    /// que está por verificar) o el límite y el plazo de un cliente.
    /// </summary>
    private bool HayCambiosDeCredito() =>
        ChangeTracker.Entries<MovimientoCredito>().Any(e => e.State == EntityState.Added)
        || ChangeTracker.Entries<Abono>().Any(e => e.State is EntityState.Added or EntityState.Modified)
        || ChangeTracker.Entries<ClienteRegistrado>().Any(e => e.State == EntityState.Added && e.Entity.LimiteCreditoCentavos > 0
            || e.State == EntityState.Modified && (e.Property(c => c.LimiteCreditoCentavos).IsModified || e.Property(c => c.PlazoCreditoDias).IsModified));

    /// <summary>Qué versiones sube este guardado y qué lleva cada una (entrega 5, parte 2).</summary>
    private sealed class VersionesPorSubir
    {
        /// <summary>Lo que cambió de lo que lleva la copia de las cajas (<see cref="LoQueLlevaLaCopia"/>): sube la del catálogo.</summary>
        public List<EntityEntry> DeLaCopia { get; } = [];

        /// <summary>Lo quitado (o pasado a otro producto) de lo que lleva la copia, con la variante de la que era.</summary>
        public List<(EntityEntry Entrada, Guid? VarianteId, Guid? Presentacion)> Quitados { get; } = [];

        /// <summary>Las existencias a las que les cambió la cantidad: sube la de las existencias.</summary>
        public List<EntityEntry<Existencia>> Existencias { get; } = [];

        public bool Credito { get; init; }

        /// <summary>Si se capturó un costo a mano (F3): no va en la copia, pero va a eleventa (<see cref="BandejaDelCatalogo"/>).</summary>
        public bool Costos { get; init; }

        /// <summary>Las variantes de lo quitado (o pasado a otra), ya leídas.</summary>
        public IEnumerable<Guid> VariantesQuitadas => Quitados.Select(q => q.VarianteId).OfType<Guid>();

        /// <summary>Las impresiones nuevas que llevan su número del día (<see cref="NumeroDelDia"/>).</summary>
        public List<NumeroDelDia.PorNumerar> PorNumerar { get; } = [];

        /// <summary>Los renglones nuevos de <see cref="Bitacora"/> que llevan huella encadenada.</summary>
        public List<Bitacora> BitacoraNueva { get; } = [];

        public bool Alguna => DeLaCopia.Count > 0 || Existencias.Count > 0 || Credito || Costos || PorNumerar.Count > 0 || BitacoraNueva.Count > 0;

        public IEnumerable<string> PorSubir =>
            new[] { (DeLaCopia.Count > 0, Secuencia.Catalogo), (Existencias.Count > 0, Secuencia.Existencias), (Credito, Secuencia.Credito) }
                .Where(x => x.Item1).Select(x => x.Item2);

        /// <summary>Los códigos quitados cuya presentación no está en memoria: de qué variante eran se lee de la base.</summary>
        public List<Guid>? PresentacionesPorLeer => Quitados.Where(q => q.VarianteId is null && q.Presentacion is not null)
            .Select(q => q.Presentacion!.Value).Distinct().ToList() is { Count: > 0 } ids ? ids : null;

        public void Variantes(IEnumerable<(Guid Presentacion, Guid Variante)> leidas)
        {
            var deCada = leidas.ToDictionary(x => x.Presentacion, x => x.Variante);
            for (var i = 0; i < Quitados.Count; i++)
            {
                if (Quitados[i] is { VarianteId: null, Presentacion: { } p } && deCada.TryGetValue(p, out var variante))
                    Quitados[i] = Quitados[i] with { VarianteId = variante };
            }
        }
    }

    /// <summary>
    /// Lo que se revisa y se anota antes de guardar, sin leer la base: lo que solo se agrega no se toca, la hora de cada
    /// cambio versionado, y qué versiones suben. La del catálogo sube solo con lo que lleva la copia de las cajas (antes subía
    /// con cualquier cambio versionado: un PIN mal tecleado o abrir un turno obligaban a cada caja a bajar su copia completa).
    /// </summary>
    private VersionesPorSubir PrepararCambios()
    {
        var ahora = Reloj.GetUtcNow().UtcDateTime;

        ProtegerSoloAgregar<MovimientoInventario>();
        ProtegerSoloAgregar<EntradaInventario>();
        ProtegerSoloAgregar<CostoCapturado>();
        ProtegerSoloAgregar<PrecioHistorial>();
        ProtegerSoloAgregar<Bitacora>();
        ProtegerSoloAgregar<DetalleBitacora>();
        ProtegerSoloAgregar<Devolucion>();
        ProtegerSoloAgregar<MovimientoCredito>();
        ProtegerSoloAgregar<Borrado>();

        var versionados = ChangeTracker.Entries<IVersionado>()
            .Where(e => e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted).ToList();
        var versiones = new VersionesPorSubir
        {
            Credito = HayCambiosDeCredito(), Costos = ChangeTracker.Entries<CostoCapturado>().Any(e => e.State == EntityState.Added),
        };
        foreach (var entrada in versionados.Where(LoQueLlevaLaCopia.Cuenta))
        {
            versiones.DeLaCopia.Add(entrada);
            if (LoQueLlevaLaCopia.DejaOtroProducto(entrada))
                versiones.Quitados.Add(DeQueVariante(entrada));
        }
        // La hora de cada cambio, vaya o no en la copia (el sugerido ordena los proveedores con ella).
        foreach (var entrada in versionados.Where(e => e.State is EntityState.Added or EntityState.Modified))
            entrada.Entity.ModificadoUtc = ahora;
        versiones.Existencias.AddRange(ChangeTracker.Entries<Existencia>()
            .Where(e => e.State == EntityState.Added || e.State == EntityState.Modified && e.Property(x => x.Cantidad).IsModified));
        versiones.PorNumerar.AddRange(NumeroDelDia.Buscar(ChangeTracker));
        versiones.BitacoraNueva.AddRange(ChangeTracker.Entries<Bitacora>().Where(e => e.State == EntityState.Added)
            .Select(e => e.Entity).OrderBy(b => b.FechaUtc).ThenBy(b => b.Id));
        return versiones;
    }

    private void EncadenarBitacora(List<Bitacora> nuevas)
    {
        using var comando = ComandoParaUltimaHuella();
        var ultima = comando.ExecuteScalar() as string;
        AplicarHuellas(nuevas, ultima);
    }

    private async Task EncadenarBitacoraAsync(List<Bitacora> nuevas, CancellationToken ct)
    {
        await using var comando = ComandoParaUltimaHuella();
        var ultima = await comando.ExecuteScalarAsync(ct) as string;
        AplicarHuellas(nuevas, ultima);
    }

    private System.Data.Common.DbCommand ComandoParaUltimaHuella()
    {
        var comando = Database.GetDbConnection().CreateCommand();
        comando.Transaction = Database.CurrentTransaction!.GetDbTransaction();
        comando.CommandText = "SELECT \"Huella\" FROM \"Bitacora\" WHERE \"Huella\" IS NOT NULL ORDER BY \"Huella\" DESC LIMIT 1";
        return comando;
    }

    private static void AplicarHuellas(List<Bitacora> nuevas, string? ultima)
    {
        long orden = 0;
        string? anterior = null;
        if (CadenaBitacora.IntentarLeerOrden(ultima, out var leido))
            (orden, anterior) = (leido, ultima);
        foreach (var renglon in nuevas)
        {
            orden++;
            var huella = CadenaBitacora.Calcular(orden, anterior, renglon);
            renglon.Huella = huella;
            anterior = huella;
        }
    }

    /// <summary>
    /// De qué variante era lo quitado (o lo que pasó a otra): la de antes del cambio. De un código, la de su presentación
    /// de antes; si esa presentación no está en memoria, se lee de la base al guardar.
    /// </summary>
    private (EntityEntry, Guid?, Guid?) DeQueVariante(EntityEntry entrada)
    {
        Guid? Original(string propiedad) => entrada.Property(propiedad).OriginalValue as Guid?;
        switch (entrada.Entity)
        {
            case Variante:
                return (entrada, Original(nameof(Variante.Id)), null);
            case Presentacion:
                return (entrada, Original(nameof(Presentacion.VarianteId)), null);
            case Precio:
                return (entrada, Original(nameof(Precio.VarianteId)), null);
            case CodigoBarras when Original(nameof(CodigoBarras.PresentacionId)) is { } presentacion:
                var enMemoria = ChangeTracker.Entries<Presentacion>().FirstOrDefault(p => p.Entity.Id == presentacion);
                return enMemoria is null ? (entrada, null, presentacion) : (entrada, enMemoria.Property(p => p.VarianteId).OriginalValue, null);
            default:
                return (entrada, null, null);
        }
    }

    /// <summary>
    /// Sube las versiones que tocan y se las pone a lo que cambió (en la transacción abierta): todo lo que se guarda junto
    /// lleva la misma, y los cambios de la copia de una caja son «lo posterior a su versión». También el historial de precios
    /// (entrega 5): con ella sabe el cobro si un precio cambió después de la copia. Y lo quitado, para decírselo a las cajas.
    /// </summary>
    private void SubirVersiones(VersionesPorSubir versiones, Func<string, long> subir)
    {
        var ahora = Reloj.GetUtcNow().UtcDateTime;
        long? catalogo = versiones.DeLaCopia.Count > 0 ? subir(Secuencia.Catalogo) : null;
        RegistrarCambiosDePrecio(ahora, catalogo);
        if (catalogo is { } version)
        {
            foreach (var entrada in versiones.DeLaCopia.Where(e => e.State is EntityState.Added or EntityState.Modified))
                ((IVersionado)entrada.Entity).Version = version;
            foreach (var (entrada, variante, _) in versiones.Quitados)
                Borrados.Add(new Borrado
                {
                    Entidad = entrada.Metadata.ClrType.Name, EntidadId = LlaveGuid(entrada), VarianteId = variante, Version = version, FechaUtc = ahora,
                });
        }
        if (versiones.Existencias.Count > 0)
        {
            var existencias = subir(Secuencia.Existencias);
            foreach (var entrada in versiones.Existencias)
                entrada.Entity.Version = existencias;
        }
        if (versiones.Credito)
            subir(Secuencia.Credito);
    }

    private static Guid? LlaveGuid(EntityEntry entrada) =>
        entrada.Metadata.FindPrimaryKey()?.Properties is [var unica] ? entrada.Property(unica.Name).OriginalValue as Guid? : null;

    private void ProtegerSoloAgregar<T>() where T : class
    {
        if (ChangeTracker.Entries<T>().Any(e => e.State is EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException($"Los registros de {typeof(T).Name} solo se agregan: no se editan ni se borran.");
    }

    private void RegistrarCambiosDePrecio(DateTime ahora, long? version)
    {
        foreach (var entry in ChangeTracker.Entries<Precio>().ToList())
        {
            (long? anterior, long? nuevo) = entry.State switch
            {
                EntityState.Added => (null, entry.Entity.PrecioCentavos),
                EntityState.Deleted => (Original(entry), null),
                EntityState.Modified when entry.Property(p => p.PrecioCentavos).IsModified
                    && Original(entry) != entry.Entity.PrecioCentavos => (Original(entry), entry.Entity.PrecioCentavos),
                _ => ((long?)null, (long?)null),
            };
            if (anterior is null && nuevo is null)
                continue;

            PreciosHistorial.Add(new PrecioHistorial
            {
                PrecioId = entry.Entity.Id,
                VarianteId = entry.Entity.VarianteId,
                PresentacionId = entry.Entity.PresentacionId,
                SucursalId = entry.Entity.SucursalId,
                CantidadMinima = entry.Entity.CantidadMinima,
                PrecioAnteriorCentavos = anterior,
                PrecioNuevoCentavos = nuevo,
                FechaUtc = ahora,
                VersionCatalogo = version,
            });
        }

        static long Original(EntityEntry<Precio> entry) => entry.Property(p => p.PrecioCentavos).OriginalValue;
    }
}
