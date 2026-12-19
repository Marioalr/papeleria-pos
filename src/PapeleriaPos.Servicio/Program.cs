using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PapeleriaPos.Datos;
using PapeleriaPos.Impresion;
using PapeleriaPos.Impresiones.Servicio;
using PapeleriaPos.Interfaz;
using PapeleriaPos.Servicio;
using PapeleriaPos.Servicio.Componentes;
using PapeleriaPos.Servicio.Telegram;

// Dinero y números como en México, aunque la PC o la cuenta del sistema con que corre el servicio estén en otra región.
CultureInfo.CurrentCulture = CultureInfo.DefaultThreadCurrentCulture = CultureInfo.GetCultureInfo("es-MX");

// Juntar los datos del piloto (instalacion\juntar-datos-piloto.ps1, el piloto alfa): el mismo programa, sin arrancar el servicio ni
// abrir la base que usa; solo lee una copia (un respaldo) y deja los CSV y la configuración de la PC sin secretos.
if (args is [JuntarDatosDelPiloto.Verbo, .. var datosDelPiloto])
    return await JuntarDatosDelPiloto.CorrerAsync(datosDelPiloto, Console.Out);
// Abrir una copia de la nube (auditoría 2, D8) va en cualquier PC con el programa, también en la del central: no lee la configuración ni
// arranca nada (revisión del #359, N3).
if (args is [PapeleriaPos.Servicio.Nube.VerbosDeLaNube.AbrirCopia, .. var abrirCopia])
    return await PapeleriaPos.Servicio.Nube.VerbosDeLaNube.AbrirCopiaAsync(abrirCopia, Console.In, Console.Out, Console.Error);

// Servicio de la sucursal: el único que escribe en la base. En la caja principal corre como servicio de Windows y
// atiende por la red a las cajas dadas de alta. Para probar sin la ventana de Windows, muestra la caja en el navegador
// (con vista previa del ticket en lugar de imprimir).
var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args,
    // Los archivos (configuración, wwwroot) se buscan junto al programa, no en la carpeta actual: como servicio de
    // Windows es System32, y abierto desde otra carpeta la caja del navegador saldría sin estilos ni scripts.
    ContentRootPath = AppContext.BaseDirectory,
});
// La configuración de esta PC (C:\ProgramData\PapeleriaPos\servicio.json), fuera de la carpeta del programa: actualizar no la
// toca. Manda sobre appsettings.json; las variables de entorno y la línea de órdenes, sobre ella (la clave de eleventa va solo en
// una variable de entorno).
ConfiguracionDeLaPc.Agregar(builder.Configuration, RutasServicio.ConfiguracionDeLaPc(builder.Configuration), args);
// El servidor central («PapeleriaPos:Modo»: «Central», en la nube): solo lo suyo, sin nada de lo de la tienda que sigue abajo (ModoCentral). Un modo
// desconocido no arranca; los verbos de la tienda, en el central, no hacen nada (no arranca el servidor en su lugar).
if (ModoCentral.Activo(builder.Configuration))
{
    if (args is [PinUsuario.Verbo or MudanzaDeLaBase.Verbo or RescateDeLaBase.Verbo or PapeleriaPos.Servicio.Nube.VerbosDeLaNube.Conectar, ..])
    {
        await Console.Error.WriteLineAsync(ModoCentral.SinVerbosDeLaTienda(args[0]));
        return 2;
    }
    // El código para enlazar una sucursal (paso 4): solo en la máquina del central, con el usuario del servicio; no hay ruta para generarlo.
    if (args is [PapeleriaPos.Datos.Central.EnlaceDeSucursales.Verbo, .. var codigoDeEnlace])
        return await PapeleriaPos.Servicio.Central.CodigoDeEnlaceDelCentral.CorrerAsync(builder.Configuration, codigoDeEnlace, Console.Out, Console.Error);
    // Cómo va cada sucursal y los avisos para el dueño (una época nueva, réplicas apartadas, poco disco): hasta que exista el panel (6.3).
    if (args is [PapeleriaPos.Servicio.Central.AvisosDelCentralEnLaConsola.Verbo])
        return await PapeleriaPos.Servicio.Central.AvisosDelCentralEnLaConsola.CorrerAsync(builder.Configuration, Console.Out);
    // Las réplicas apartadas: listarlas y borrar una a mano, con confirmación. Nunca se borran solas.
    if (args is [PapeleriaPos.Servicio.Central.ApartadasEnLaConsola.Verbo, .. var apartadas])
        return await PapeleriaPos.Servicio.Central.ApartadasEnLaConsola.CorrerAsync(builder.Configuration, apartadas, Console.In, Console.Out, Console.Error);
    // El cuadre de cada sucursal: cómo va, sus últimos 30 días y, solo si se pide con --con-importes, el corte de un día sobre su réplica.
    if (args is [PapeleriaPos.Servicio.Central.CuadreEnLaConsola.Verbo, .. var delCuadre])
        return await PapeleriaPos.Servicio.Central.CuadreEnLaConsola.CorrerAsync(builder.Configuration, delCuadre, Console.Out, Console.Error);
    // Las cuentas del panel de consulta (docs/propuestas/central-panel.md, P1a): alta, contraseña de un solo uso, permisos por sucursal y rastro.
    if (args is [PapeleriaPos.Servicio.Central.CuentasEnLaConsola.Verbo, .. var deCuentas])
        return await PapeleriaPos.Servicio.Central.CuentasEnLaConsola.CorrerAsync(builder.Configuration, deCuentas, Console.Out, Console.Error);
    var central = ModoCentral.Armar(builder);
    if (builder.Configuration.GetValue("Prueba:DetenerAlCerrarEntrada", false))
        ModoPrueba.DetenerAlCerrarEntrada(Console.OpenStandardInput(), central.Lifetime.StopApplication);
    // Como en la tienda: un trabajo de fondo que truena sale con 1, y systemd lo vuelve a arrancar (auditoría 2, A3-03).
    var caidosDelCentral = TrabajosDeFondoCaidos.Vigilar(central);
    await central.RunAsync();
    return caidosDelCentral.Codigo;
}
// Y el del central, en la tienda, tampoco arranca el servicio en su lugar.
if (args is [PapeleriaPos.Datos.Central.EnlaceDeSucursales.Verbo or PapeleriaPos.Servicio.Central.AvisosDelCentralEnLaConsola.Verbo
        or PapeleriaPos.Servicio.Central.ApartadasEnLaConsola.Verbo or PapeleriaPos.Servicio.Central.CuadreEnLaConsola.Verbo
        or PapeleriaPos.Servicio.Central.CuentasEnLaConsola.Verbo, ..])
{
    await Console.Error.WriteLineAsync(PapeleriaPos.Servicio.Central.CodigoDeEnlaceDelCentral.SinVerboEnLaTienda);
    return 2;
}
// Ponerle o cambiarle el PIN a alguien (pin-usuario, revisión del PR #144): el mismo programa, sin arrancar el servicio, con la
// base de su configuración. Es lo que queda instalado en la caja 2 para cuando al dueño se le olvide el suyo.
if (args is [PinUsuario.Verbo, .. var pinUsuario])
    return await PinUsuarioDelServicio.CorrerAsync(RutasServicio.CadenaConexion(builder.Configuration), pinUsuario, PinUsuario.Leer,
        PinUsuario.Intentos, Console.Out, Console.Error);
// Cambiar la llave del servicio, planeado (cambiar-llave; auditoría 2, 2G): el mismo programa, sin arrancar el servicio. La nueva se usa al
// arrancarlo otra vez, firmada con la de antes: los equipos que ya hablan cifrado la aprenden solos.
if (args is [CambioDeLaLlave.Verbo, .. var cambiarLlave])
    return CambioDeLaLlave.Correr(RutasServicio.CadenaConexion(builder.Configuration), cambiarLlave, TimeProvider.System, Console.Out, Console.Error);
// Sacar la base para mudarla a otra PC (mudanza-sacar, 2026-11-11; docs/instalacion.md, «La base de la tienda»): el mismo programa, sin
// arrancar el servicio y con la configuración de esta PC. Lo corre el instalador como administrador, con el servicio ya detenido: deja el
// paquete de mudanza en la carpeta que se le diga (la USB) y, junto a la base, la marca con la que este servicio ya no arranca (abajo).
if (args is [MudanzaDeLaBase.Verbo, .. var mudanzaSacar])
    return await MudanzaDeLaBase.CorrerAsync(builder.Configuration, mudanzaSacar, Console.Out, Console.Error);
// Rescatar lo que se hizo después de un respaldo restaurado (auditoría 2, A12-06 y D9): compara la base que se apartó con la de ahora y deja
// un Excel con lo que falta. Solo lee, también con el servicio en marcha.
if (args is [RescateDeLaBase.Verbo, .. var rescatar])
    return await RescateDeLaBase.CorrerAsync(RutasServicio.CadenaConexion(builder.Configuration), rescatar, Console.Out, Console.Error);
// La copia en la nube (auditoría 2, D8): conectarla una vez (como administrador, en la caja principal; abrir una copia va arriba).
if (args is [PapeleriaPos.Servicio.Nube.VerbosDeLaNube.Conectar, .. var conectarNube])
    return await PapeleriaPos.Servicio.Nube.VerbosDeLaNube.ConectarAsync(RutasServicio.CadenaConexion(builder.Configuration), conectarNube, Console.Out,
        Console.Error);
builder.Host.UseWindowsService(o => o.ServiceName = "PapeleriaPos");
// La caja de la prueba (la que pasa esta opción) guarda lo que escribe este servicio en su registro
// (registros\servicio-….log): en UTF-8, para que lleguen los acentos; si no, sale en la página de códigos de la consola.
if (builder.Configuration.GetValue("Prueba:DetenerAlCerrarEntrada", false))
{
    try
    {
        Console.OutputEncoding = new System.Text.UTF8Encoding(false);
    }
    catch (IOException)
    {
        // Sin consola ya escribe en UTF-8.
    }
}

var cadena = RutasServicio.CadenaConexion(builder.Configuration);
// El registro del servicio en archivos, uno por día (el piloto alfa, 2026-10-25): registros\servicio-AAAA-MM-DD.log, junto a la
// base, con lo que pasa con eleventa (cada envío, cada lectura, el respaldo del día), los turnos del piloto y la contingencia.
// Antes solo quedaban los avisos y los errores, en el Visor de eventos.
RegistroDelServicio.Agregar(builder, cadena);
// La base de esta PC se sacó para mudarla a otra PC (mudanza-sacar, arriba): con su marca junto a la base (pos.db.mudada) este servicio no
// arranca, aunque alguien lo habilite: otra PC tiene ya esa base, o la va a tener, y dos vivas venderían y escribirían en eleventa cada una
// por su lado. Aquí, antes de todo lo demás: sin tocar la base, sin registrar ninguna tarea de fondo y sin atender; solo lo dice, en su
// registro y en el Visor de eventos (con lo que ya se configuró arriba, y nada más), y el programa termina con ese error, antes de que
// exista el host que habla con Windows: Windows solo ve que el servicio no arrancó. Los verbos de arriba (pin-usuario) no cambian.
MudanzaDeLaBase.NoArrancarConLaMarca(cadena, builder.Services);
// La prueba con una persona real: la base empieza como copia de la de prueba (docs/plan.md). Se pone al arrancar, después de
// restaurar un respaldo si se pidió (abajo).
var prueba = ModoPrueba.Crear(builder.Configuration, cadena);
builder.Services.AddSingleton(prueba);
// Las versiones de la copia de las cajas y sus llaves, en memoria (entrega 5, parte 2): lo que se guarda en la base las
// vuelve a leer al momento.
builder.Services.AddSingleton<VersionesDeLaCopia>();
builder.Services.AddSingleton<LlavesDeCajas>();
builder.Services.AddDbContext<PosDbContext>((proveedor, o) => o.UseSqlite(cadena)
    .AddInterceptors(new AlGuardarEnLaBase(proveedor.GetRequiredService<VersionesDeLaCopia>())));
builder.Services.AddSingleton<CatalogoEnMemoria>();
// El producto de cada servicio registrado (2026-12-02), para que F2 diga si uno marcado se cobrará en «Impresiones».
builder.Services.AddSingleton<PapeleriaPos.Impresiones.Servicio.IProductosDeLosServicios, ProductosDeLosServicios>();
// Las fotos de los productos se preparan de una en una: leer una grande ocupa memoria por un momento (entrega 13, parte 2).
builder.Services.AddSingleton<PreparacionDeFotos>();
builder.Services.Configure<OpcionesTicket>(builder.Configuration.GetSection("Ticket"));

// La base contra apagones (entrega 10): si la vez anterior no se detuvo bien, se revisa la base antes de seguir. Si
// salió dañada, se avisa (también directo por Telegram si ni se puede migrar) y no se hacen respaldos.
builder.Services.TryAddSingleton<IRevisionRapida, RevisionRapidaSqlite>();
builder.Services.AddSingleton(proveedor => new RevisionAlArrancar(cadena, RutasServicio.CarpetaRespaldos(builder.Configuration, cadena),
    proveedor.GetRequiredService<IRevisionRapida>(), proveedor.GetRequiredService<ILogger<RevisionAlArrancar>>(),
    builder.Configuration.GetValue("Telegram:Activo", true) ? proveedor.GetRequiredService<ITelegram>() : null));
var respaldos = builder.Configuration.GetValue("Respaldos:Activo", true);
builder.Services.AddSingleton(proveedor => new ServicioRespaldos(cadena, RutasServicio.CarpetaRespaldos(builder.Configuration, cadena),
    builder.Configuration.GetValue("Respaldos:Dias", 30), proveedor.GetRequiredService<ILogger<ServicioRespaldos>>())
    {
        Activo = respaldos,
        Revision = proveedor.GetRequiredService<RevisionAlArrancar>(),
        Disco = proveedor.GetRequiredService<IEspacioEnDisco>(),
    });
if (respaldos)
    builder.Services.AddHostedService<RespaldoDiario>();
// La copia diaria en Google Drive (auditoría 2, D8): sin conectar (nube-conectar) no hace nada.
if (respaldos)
    builder.Services.AddHostedService<PapeleriaPos.Servicio.Nube.RespaldoEnLaNube>();
// Restaurar un respaldo (Configuración › Respaldos, 2026-10-23): el pedido se deja junto a la base y el servicio se detiene; Windows
// lo vuelve a arrancar y, antes de revisar la base y de migrarla, se restaura. Las pruebas cambian el reinicio por uno de mentiras.
// El respaldo pasa la revisión completa y tiene que caber en el disco (revisión del PR #136); las pruebas los cambian.
builder.Services.TryAddSingleton<IReinicioDelServicio, ReinicioComoServicioDeWindows>();
builder.Services.TryAddSingleton<IRevisionCompleta, RevisionCompletaSqlite>();
builder.Services.TryAddSingleton<IEspacioEnDisco, EspacioEnDisco>();
builder.Services.AddSingleton(proveedor => new RestauracionDeRespaldos(cadena, RutasServicio.CarpetaRespaldos(builder.Configuration, cadena),
    proveedor.GetRequiredService<IRevisionCompleta>(), proveedor.GetRequiredService<IEspacioEnDisco>(),
    proveedor.GetRequiredService<ILogger<RestauracionDeRespaldos>>(), proveedor.GetRequiredService<TimeProvider>()));
// La red de la tienda en el POS (docs/arquitectura.md, «La red de la matriz»): solo se contesta a la red de la tienda.
builder.Services.TryAddSingleton(new RedLocalDelServicio());
// La llave propia del servicio (pos.llave, junto a la base y fuera de ella): firma quién es. Se hace o se lee la primera vez que
// se usa (al dar de alta una caja o al probar quién es).
builder.Services.TryAddSingleton(proveedor => new Lazy<LlaveDelServicio>(() => LlaveDelServicio.CargarOCrear(
    LlaveDelServicio.Archivo(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder(cadena).DataSource),
    ex => proveedor.GetRequiredService<ILogger<LlaveDelServicio>>().LogWarning(ex,
        "La llave del servicio no se pudo leer (¿viene de otra PC?): se hizo otra. Las cajas que conocían la de antes se dan de alta otra vez."))));
// TLS en la red de la tienda y la sesión (auditoría 2, 2G): el certificado sale de esa llave, en su propio puerto, además del HTTP de siempre.
RedCifrada.Agregar(builder);
// El papel de esta PC, del instalador (servicio.json, «Instalacion», 2026-10-31). Con «La única caja» no se contesta a quien busca el
// servicio en la red: ninguna otra PC se da de alta como caja (ApiCajas). Los celulares entran por el 5080, como siempre.
var instalacion = builder.Configuration.GetSection("Instalacion").Get<OpcionesInstalacion>() ?? new OpcionesInstalacion();
builder.Services.AddSingleton(instalacion);
if (builder.Configuration.GetValue("Descubrimiento:Activo", true) && !instalacion.UnaSolaCaja)
    builder.Services.AddHostedService<DescubrimientoEnRed>();
// El vigía de la red: si hay internet y si contesta el router (lo dice en /api/estado, para la franja de las cajas), y la bitácora
// de red (registros\red-servicio-AAAA-MM-DD.log, junto a la base). Apagado en desarrollo (Red:Vigilar).
if (builder.Configuration.GetValue("Red:Vigilar", true))
{
    builder.Services.TryAddSingleton<IPruebasDeRed, PruebasDeRed>();
    builder.Services.TryAddSingleton<IRedDelEquipo>(new RedDelEquipo());
    builder.Services.AddSingleton<CajasQueLaten>();
    builder.Services.AddSingleton(proveedor =>
    {
        var reloj = proveedor.GetRequiredService<TimeProvider>();
        var bitacora = new BitacoraDeRed(RutasServicio.CarpetaRegistros(builder.Configuration, cadena), "red-servicio", reloj,
            builder.Configuration.GetValue("Red:Dias", BitacoraDeRed.DiasPorOmision));
        var cajas = proveedor.GetRequiredService<CajasQueLaten>();
        return new VigiaDeLaRed(bitacora, proveedor.GetRequiredService<IRedDelEquipo>(), proveedor.GetRequiredService<IPruebasDeRed>(), new OpcionesDelVigia
        {
            Quien = "la caja principal",
            AlTerminar = "se detuvo el servicio",
            Internet = ConfiguracionDeRed.Internet(builder.Configuration),
            NombreDelRouter = builder.Configuration.GetValue<string?>("Red:NombreDelRouter", "tendawifi.com") is { Length: > 0 } nombre ? nombre : null,
            Equipos = ConfiguracionDeRed.Equipos(builder.Configuration, proveedor.GetRequiredService<OpcionesEleventa>()),
            AlEmpezar = () => ConfiguracionDeRed.PorNombre(proveedor.GetRequiredService<OpcionesEleventa>()),
            Ademas = cajas.RevisarAsync,
        }, reloj);
    });
    builder.Services.AddHostedService<VigiaDeRedDelServicio>();
}

// Telegram: el bot vive en la caja principal; sin token (Telegram:Token o telegram-token.txt) no hace nada.
builder.Services.AddSingleton<PresenciaCajas>();
// Lo que sube con la bandeja sin la versión de su copia: solo se cuenta en el registro (auditoría 2, 2G).
builder.Services.AddSingleton<CopiaSinVersion>();
builder.Services.AddSingleton<ITelegram>(new TelegramBot(TelegramBot.LeerToken(builder.Configuration)));
builder.Services.AddSingleton<MotorTelegram>();
if (builder.Configuration.GetValue("Telegram:Activo", true))
    builder.Services.AddHostedService<TrabajadorTelegram>();

// La hora de los trabajos de fondo (la impresora, eleventa, los celulares); las pruebas la cambian.
builder.Services.TryAddSingleton(TimeProvider.System);
// El módulo de impresión (src/Impresiones): las impresoras de cada sucursal, la IP de cada una está en su tabla, Impresoras
// (niveles, contador, hojas que salieron), y la cola de Control Print si este servicio tiene la sección «ControlPrint» (la caja 2;
// solo la lee, con el código en la variable de entorno ControlPrint__Codigo). Sus rutas van abajo, en el grupo «/api» de siempre.
builder.Services.AgregarImpresiones(builder.Configuration, new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder(cadena).DataSource);

// El piloto en la caja 2: lee el catálogo y las existencias de eleventa cada pocos minutos (solo si Eleventa:Activo).
var opcionesEleventa = builder.Configuration.GetSection("Eleventa").Get<OpcionesEleventa>() ?? new OpcionesEleventa();
builder.Services.AddSingleton(opcionesEleventa);
// Antes de lo primero que escribe en eleventa cada día, el puente la respalda con gbak (las pruebas ponen uno de mentiras).
builder.Services.TryAddSingleton<PapeleriaPos.Eleventa.IEjecutorGbak, PapeleriaPos.Eleventa.EjecutorGbak>();
builder.Services.AddSingleton(proveedor => new PapeleriaPos.Eleventa.RespaldoDeEleventa(
    new PapeleriaPos.Eleventa.OpcionesRespaldoEleventa(opcionesEleventa.Gbak, RutasServicio.CarpetaRespaldosEleventa(opcionesEleventa, cadena),
        opcionesEleventa.DiasDeRespaldos),
    proveedor.GetRequiredService<PapeleriaPos.Eleventa.IEjecutorGbak>()));
builder.Services.AddSingleton<LecturaEleventa>();
builder.Services.AddHostedService(proveedor => proveedor.GetRequiredService<LecturaEleventa>());
// El «Interruptor con eleventa» (terminar el puente, sección 6): en la memoria de este servicio; cada PosDbContext lo toma de aquí.
// La lectura de antes de prenderlo (las pruebas ponen una de mentiras).
builder.Services.TryAddSingleton<ILecturaParaPrender>(proveedor => proveedor.GetRequiredService<LecturaEleventa>());
builder.Services.AddSingleton<InterruptorConEleventa>();
builder.Services.AddSingleton<IInterruptorConEleventa>(proveedor => proveedor.GetRequiredService<InterruptorConEleventa>());
builder.Services.AddHostedService(proveedor => proveedor.GetRequiredService<InterruptorConEleventa>());
// La lectura pedida en el momento (aceptar un conteo del celular en el piloto); las pruebas ponen una de mentiras.
builder.Services.TryAddSingleton<ILecturaFresca>(proveedor => proveedor.GetRequiredService<LecturaEleventa>());
// El kardex de eleventa, leído al revisar o aceptar un conteo del celular en el piloto: lo que eleventa movió desde que se contó.
builder.Services.AddSingleton<KardexDelConteo>();
// Y manda cada venta a eleventa (solo si Eleventa:Escribir), con su bandeja de salida.
// Lo que falta para poder prender el interruptor con eleventa (las pruebas lo dan por resuelto para probar el camino de la bandeja).
builder.Services.TryAddSingleton(RequisitosDelCatalogo.DelCodigo);
// La subida al central (docs/propuestas/central-subida-y-cuadre.md, «La tienda manda»): el enlace (central.enlace, junto a la base y
// fuera de sus respaldos) y el trabajo que manda la bandeja. Sin enlace no hace nada.
builder.Services.AddSingleton(proveedor => new PapeleriaPos.Servicio.Central.EnlaceConElCentral(
    PapeleriaPos.Servicio.Central.EnlaceConElCentral.Archivo(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder(cadena).DataSource),
    proveedor.GetRequiredService<ILogger<PapeleriaPos.Servicio.Central.EnlaceConElCentral>>()));
builder.Services.AddSingleton(proveedor => new PapeleriaPos.Servicio.Central.ConfirmadoFueraDeLaBase(
    PapeleriaPos.Servicio.Central.ConfirmadoFueraDeLaBase.Archivo(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder(cadena).DataSource),
    proveedor.GetRequiredService<ILogger<PapeleriaPos.Servicio.Central.ConfirmadoFueraDeLaBase>>()));
builder.Services.TryAddSingleton<PapeleriaPos.Servicio.Central.CanalAlCentral>();
builder.Services.AddSingleton<PapeleriaPos.Servicio.Central.SubidaAlCentral>();
builder.Services.AddHostedService(proveedor => proveedor.GetRequiredService<PapeleriaPos.Servicio.Central.SubidaAlCentral>());
builder.Services.AddSingleton<EnvioVentasEleventa>();
builder.Services.AddHostedService(proveedor => proveedor.GetRequiredService<EnvioVentasEleventa>());
// Un trabajo de fondo que tronó y reinició el servicio: lo anota junto a la base y el arranque siguiente lo dice en el «!» (revisión del #356, C3).
builder.Services.AddSingleton(proveedor => new AvisoDeTrabajoCaido(AvisoDeTrabajoCaido.CarpetaDe(cadena), proveedor.GetRequiredService<IServiceScopeFactory>(),
    proveedor.GetRequiredService<ILogger<AvisoDeTrabajoCaido>>()));
// El camino del cobro, una vuelta al arrancar (se deshace): el primer cobro del día no pasa del plazo de la caja.
if (builder.Configuration.GetValue("Cobro:Calentar", true))
    builder.Services.AddHostedService<CalentarElCobro>();

// Un celular que apaga la pantalla mientras cuenta se desconecta: al volver retoma donde estaba si no pasó media hora.
builder.Services.AddRazorComponents().AddInteractiveServerComponents(o => o.DisconnectedCircuitRetentionPeriod = TimeSpan.FromMinutes(30));
builder.Services.AddSingleton<SesionesCelular>();
builder.Services.AddSingleton<BuzonDeTickets>();
// El ticket de lo que cobra el celular, a la impresora de la caja donde entró (docs/celular-como-caja.md, paso 11).
builder.Services.AddSingleton<ImpresionDelCelular>();
builder.Services.AddSingleton<IntentosPorAparato>();
var urlPropia = new Uri(builder.Configuration["Caja:Servicio"] ?? "http://localhost:5080");
// Sin impresora configurada, la caja del navegador muestra el ticket en pantalla; con "tcp://ip:9100", imprime.
// Para probar en el navegador lo que hace la ventana de Windows: Caja:PideAlta=true pasa por el alta, y Caja:BaseLocal
// (una ruta) la deja vender sin la caja principal de Caja:Servicio.
var pideAlta = builder.Configuration.GetValue("Caja:PideAlta", false);
var conexion = new ConexionCaja
{
    Servicio = urlPropia,
    PideAlta = pideAlta,
    LlaveDeLaPagina = pideAlta ? null : Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)),
};
// La impresora de tickets por nombre («tcp://tickets:9100»): el estado de arriba avisa que se configure por IP.
builder.Services.AgregarInterfazCaja(conexion, Impresoras.Crear(builder.Configuration["Caja:Impresora"]), builder.Configuration["Caja:BaseLocal"],
    new OpcionesRedDeLaCaja { Impresora = builder.Configuration["Caja:Impresora"] });
// Caja:ActualizacionPrueba=true muestra Configuración › Actualización en el navegador: busca y baja, pero no instala.
if (builder.Configuration.GetValue("Caja:ActualizacionPrueba", false))
    builder.Services.AgregarActualizacionPrueba(new EquipoDeNavegador(), GitHubPrueba.RepositorioPorOmision);

// Lo pesado del arranque (restaurar, revisar y migrar), como el primer trabajo de fondo: el host ya habló con Windows, que a los 30 s de no
// oírlo da el arranque por fallido, y un error es una caída que Windows reintenta. Kestrel arranca al último: nadie entra a una base sin preparar.
string? falloAlArrancar = null;
builder.Services.Insert(0, ServiceDescriptor.Singleton<IHostedService>(proveedor => new PreparacionAlArrancar(async ct =>
{
    // Restaurar un respaldo: si se pidió, primero que nada (antes de revisar la base y de migrarla) se pone el respaldo y la base de
    // antes se aparta en su carpeta. Si no se puede terminar, el servicio no arranca: así no abre una base a medias, ni una vacía.
    var restauracion = proveedor.GetRequiredService<RestauracionDeRespaldos>();
    restauracion.SiSePidio();
    ct.ThrowIfCancellationRequested();
    // Después la base de la prueba, si falta: antes de restaurar ocuparía el lugar de la base de antes (revisión del PR #136).
    prueba.PrepararBase();
    // Antes de migrar, la revisión rápida de la base (en cada arranque: auditoría 2, A12-09 d).
    var revision = proveedor.GetRequiredService<RevisionAlArrancar>();
    using var alcance = proveedor.CreateScope();
    PosDbContext db;
    try
    {
        revision.Revisar();
        db = alcance.ServiceProvider.GetRequiredService<PosDbContext>();
        await revision.PrepararAsync(db, ct);
    }
    catch (Exception ex) when (revision.MotivoDeNoArrancar(ex) is { } motivo)
    {
        falloAlArrancar = motivo;
        throw;
    }
    // La bandeja de lo que sube al central (docs/propuestas/central-subida-y-cuadre.md, paso 3): sus disparadores, después de migrar.
    // Sigue al enlace con el central (paso 5, EnlaceConElCentral.BandejaEncendida): encendida si la base está enlazada, y nunca en el modo
    // de prueba, cuya base no es la de la tienda. «Central:Bandeja» en false la apaga y en true la enciende sin enlace (el simulador, las
    // pruebas). Apagarla los quita; si había, se avisa: lo que se escriba mientras no se marca. Antes de regresar una migración a mano, se
    // apaga.
    // Si central.enlace está pero ahora no se pudo abrir (un error pasajero), no se toma como «sin enlace»: apagarla olvidaría la subida
    // completa y lo que se vendiera mientras no se marcaría. Se dejan los disparadores como están; el trabajo de subida reintenta leerlo.
    var (enlazada, enlaceIlegible) = proveedor.GetRequiredService<PapeleriaPos.Servicio.Central.EnlaceConElCentral>().LeerSinFallar();
    var bandeja = PapeleriaPos.Servicio.Central.EnlaceConElCentral.BandejaEncendida(proveedor.GetRequiredService<IConfiguration>(),
        enlazada is not null || enlaceIlegible, prueba.Activo);
    // Apagarla con disparadores puestos, o encenderla sin ninguno puesto, olvida la subida completa (BandejaDelCentral.SubidaCompleta):
    // lo que se escribió mientras no se marcaba, así que el envío empieza otra vez por subir todo.
    var (puestos, quitados) = enlaceIlegible ? (0, 0)
        : bandeja ? await BandejaDelCentral.EncenderAsync(db, ct) : await BandejaDelCentral.ApagarAsync(db, ct);
    var registroDeLaBandeja = proveedor.GetRequiredService<ILogger<PreparacionAlArrancar>>();
    if (enlaceIlegible)
        registroDeLaBandeja.LogWarning("Bandeja del central: el enlace no se pudo abrir al arrancar; se dejan sus disparadores como estaban.");
    if (bandeja && enlazada is null && !enlaceIlegible)
        registroDeLaBandeja.LogWarning(
            "Bandeja del central encendida sin enlace (Central:Bandeja=true): es solo para el simulador y las pruebas. Nada sube y las marcas se "
            + "juntan sin tope; quítalo y enlaza la tienda en Configuración › Central.");
    if (!bandeja && quitados > 0)
        registroDeLaBandeja.LogWarning(
            "Bandeja del central apagada: se quitaron sus {Quitados} disparadores. Lo ya marcado se queda; lo que se escriba mientras no se marca, "
            + "así que al encenderla hay que volver a subir todo.", quitados);
    else if (puestos + quitados > 0)
        registroDeLaBandeja.LogInformation("Bandeja del central: {Puestos} disparadores puestos y {Quitados} quitados.", puestos, quitados);
    if (bandeja && await BandejaDelCentral.QueSeEnviaAsync(db, modoPrueba: false, ct) is (not BandejaDelCentral.QueSeEnvia.LoMarcado, { } porQue))
        registroDeLaBandeja.LogInformation("Bandeja del central: {PorQue}", porQue);
    // La caja de esta PC es la principal: sin letra (los folios sin letra, 2026-11-22). Si no se puede, sigue: sus folios en línea salen
    // sin letra de todos modos; solo lo que cobre sin conexión llevaría la suya.
    try
    {
        if (await PrincipalSinLetra.AplicarAsync(db, Environment.MachineName, ct) is var (principal, letra))
            proveedor.GetRequiredService<ILogger<PreparacionAlArrancar>>().LogInformation(
                "{Caja} es la caja de esta PC: es la principal y se quedó sin letra (tenía la {Letra}; sus tickets de antes la conservan).", principal.Nombre, letra);
    }
    catch (DbUpdateException ex)
    {
        proveedor.GetRequiredService<ILogger<PreparacionAlArrancar>>().LogWarning(ex, "No se le pudo quitar la letra a la caja de esta PC.");
    }
    // Los folios siguen a eleventa (2026-11-27): una base instalada con el consecutivo desde 1 sigue después del historial importado.
    try
    {
        await new RegistroCaja(db).SeguirAlHistorialAsync(ct);
    }
    catch (DbUpdateException ex)
    {
        proveedor.GetRequiredService<ILogger<PreparacionAlArrancar>>().LogWarning(ex, "No se pudo poner el folio después del historial de eleventa.");
    }
    // «La única caja» con cajas dadas de alta en otras PC (revisión del 2026-10-31): siguen, pero ya no la encuentran solas en la red.
    if (instalacion.UnaSolaCaja)
    {
        var registro = proveedor.GetRequiredService<ILogger<PreparacionAlArrancar>>();
        try
        {
            if (await OpcionesInstalacion.AvisoDeOtrasCajasAsync(db, Environment.MachineName) is { } otrasCajas)
                registro.LogWarning("{Aviso}", otrasCajas);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Solo es un aviso: con la base dañada, lo dice la revisión de arriba.
            registro.LogDebug(ex, "No se pudieron contar las cajas de otras PC.");
        }
    }
    // Ya migrada la base restaurada: a su bitácora, y lo pendiente del puente con eleventa como «ya se intentó». Y su respaldo, para
    // que lo más reciente de la carpeta sea de esta base (revisión del PR #136).
    if (await restauracion.DespuesDeMigrarAsync(db, ct))
        proveedor.GetRequiredService<ServicioRespaldos>().HacerAlRestaurar();
})));
// Justo después de preparar la base y antes de todos los demás trabajos: la primera pasada del aviso de un trabajo que tronó (revisión del
// #356, R1). Así un trabajo que truena en cuanto arranca ya no alcanza a cancelarla.
builder.Services.Insert(1, ServiceDescriptor.Singleton<IHostedService>(proveedor => proveedor.GetRequiredService<AvisoDeTrabajoCaido>()));

var app = builder.Build();

// Al detenerse bien (también al apagar Windows), se quita la marca de que el servicio está corriendo.
var alDetenerse = app.Services.GetRequiredService<RevisionAlArrancar>();
// Un trabajo de fondo que truena detiene el servicio: el programa sale con 1, no con 0 (auditoría 2, A3-03).
var caidos = TrabajosDeFondoCaidos.Vigilar(app);
// Detenido para restaurar, o por un trabajo de fondo que tronó (servicio de Windows): al final del apagado sale con 1 y Windows lo vuelve
// a arrancar.
if (app.Services.GetRequiredService<IReinicioDelServicio>() is ReinicioComoServicioDeWindows reinicio)
    app.Lifetime.ApplicationStopped.Register(() => reinicio.AlDetenerse(alDetenerse.Detenido, caidos.Cual));
app.Lifetime.ApplicationStopped.Register(alDetenerse.Detenido);
using var paroDePrueba = new CancellationTokenSource();
var enServicioSinBase = false;
// La caja de la prueba arranca este servicio y, al cerrarse, le cierra la entrada: se detiene bien y quita la marca.
if (builder.Configuration.GetValue("Prueba:DetenerAlCerrarEntrada", false))
    ModoPrueba.DetenerAlCerrarEntrada(Console.OpenStandardInput(), () =>
    {
        paroDePrueba.Cancel();
        if (!Volatile.Read(ref enServicioSinBase))
            app.Lifetime.StopApplication();
    });

app.UsarRedCifrada();
app.UseAntiforgery();
app.UsarLlavesDeCaja();
app.MapStaticAssets();
app.MapearApiCajas();
app.MapearApiCaja();
app.MapearApiConfiguracion();
app.MapearApiInterruptor();
app.MapearApiControl();
app.MapearApiUsuarios();
app.MapearApiDevoluciones();
app.MapearApiOtrosDias();
app.MapearApiReportes();
app.MapearApiContingencia();
app.MapearApiCopia();
app.MapearApiTicketsDelCelular();
app.MapearApiConteosDelCelular();

app.MapearApiCobroDelCelular();
app.MapearApiImpresionesDelCelular();
app.MapearApiImpresionDelCelular();
app.MapearApiTelegram();
app.MapearApiAvisos();
app.MapGroup("/api").ConErrores().SoloSuCaja().MapearApiImpresiones();
app.MapearApiServiciosDeImpresion();
app.MapearApiRed();
app.MapearApiRedCifrada();
app.MapearApiDescuentos();
app.MapearApiClientes();
app.MapearApiCredito();
app.MapearApiCatalogo();
app.MapearApiPromociones();
app.MapearApiMostrador();
app.MapearApiFotos();
app.MapearApiTemporadas();
app.MapearApiCompras();
app.MapearApiTraspasos();
app.MapearApiFacturas();
app.MapearApiReportesInventario();
app.MapearApiConteos();
app.MapearApiEtiquetas();
app.MapearApiPrueba();
app.MapearApiEleventa();
PapeleriaPos.Servicio.Central.ApiCentralDeLaTienda.MapearApiCentralDeLaTienda(app);
app.MapRazorComponents<App>().AddInteractiveServerRenderMode();

try
{
    app.Run();
}
catch (OperationCanceledException) when (app.Lifetime.ApplicationStopping.IsCancellationRequested)
{
    // Lo detuvieron a media preparación (Windows ya lo deja: antes de avisarle, no). La marca se queda y el siguiente arranque revisa la base.
    app.Logger.LogWarning("El servicio se detuvo antes de terminar de preparar la base.");
}
catch (Exception) when (falloAlArrancar is not null && !paroDePrueba.IsCancellationRequested)
{
    app.Logger.LogWarning("La base no pudo arrancar: se queda contestando el aviso para las demás cajas.");
    Volatile.Write(ref enServicioSinBase, true);
    await app.DisposeAsync();
    await ServicioSinBase.CorrerAsync(args, cadena, falloAlArrancar, paroDePrueba.Token);
    return 0;
}
return caidos.Codigo;

/// <summary>Para las pruebas de la API (WebApplicationFactory).</summary>
public partial class Program;
