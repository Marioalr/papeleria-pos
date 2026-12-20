using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Datos.Central;
using PapeleriaPos.Pruebas.Servicio;

namespace PapeleriaPos.Pruebas.Datos;

/// <summary>
/// Las cuentas del panel mínimo de solo consulta (docs/propuestas/central-panel.md, «3. El acceso», paso P1a):
/// PBKDF2-HMAC-SHA256 con sal por cuenta y 600,000 vueltas, verificación en trabajo constante exista o no la cuenta,
/// contraseña de un solo uso que vence en 72 horas y solo sirve para poner la propia, permisos por sucursal en «No»
/// por defecto (sin «Ver la sucursal» no arma pase), rastro recortado a 90 días y cero secretos en los registros.
/// </summary>
public sealed class CuentasDelPanelTests : IDisposable
{
    private readonly string _carpeta = Path.Combine(Path.GetTempPath(), $"pos-central-cuentas-{Guid.NewGuid():N}");

    public CuentasDelPanelTests() => Directory.CreateDirectory(_carpeta);

    public void Dispose() => ArchivosDePrueba.BorrarCarpeta(_carpeta);

    private async Task PrepararAsync() => await CentralDbContext.PrepararAsync(_carpeta);

    [Fact]
    public async Task La_huella_lleva_sal_y_seiscientas_mil_vueltas_y_dos_cuentas_con_la_misma_contrasena_guardan_distinto()
    {
        await PrepararAsync();
        var cuentas = new CuentasDelPanel(_carpeta, RelojDePrueba.AlMediodia());
        const string Misma = "contrasena-compartida-2026";

        var ana = await cuentas.CrearCuentaAsync("ana");
        var luis = await cuentas.CrearCuentaAsync("luis");
        Assert.IsType<ResultadoCambioContrasena.Cambiada>(
            await cuentas.EstablecerContrasenaConTemporalAsync("ana", ana.Temporal, Misma));
        Assert.IsType<ResultadoCambioContrasena.Cambiada>(
            await cuentas.EstablecerContrasenaConTemporalAsync("luis", luis.Temporal, Misma));

        await using var db = new CentralDbContext(CentralDbContext.Opciones(_carpeta));
        var filas = await db.Cuentas.AsNoTracking().OrderBy(c => c.Nombre).ToListAsync();
        Assert.Equal(2, filas.Count);

        foreach (var fila in filas)
        {
            Assert.Null(fila.HuellaTemporal);
            Assert.Null(fila.TemporalVenceUtc);
            Assert.NotNull(fila.HuellaContrasena);
            var partes = fila.HuellaContrasena!.Split('$');
            Assert.Equal(4, partes.Length);
            Assert.Equal("pbkdf2-sha256", partes[0]);
            Assert.Equal("600000", partes[1]);
            var sal = Convert.FromBase64String(partes[2]);
            var hash = Convert.FromBase64String(partes[3]);
            Assert.Equal(16, sal.Length);
            Assert.Equal(32, hash.Length);
            var esperado = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(Misma), sal, 600_000, HashAlgorithmName.SHA256, 32);
            Assert.Equal(esperado, hash);
        }

        Assert.NotEqual(filas[0].HuellaContrasena, filas[1].HuellaContrasena);
    }

    [Fact]
    public async Task Revisar_una_contrasena_hace_el_mismo_trabajo_exista_o_no_la_cuenta()
    {
        await PrepararAsync();
        var llamadas = 0;
        var vueltas = 0L;
        var cuentas = new CuentasDelPanel(_carpeta, RelojDePrueba.AlMediodia(), opciones: new OpcionesDeCuentas
        {
            AlDerivar = n =>
            {
                llamadas++;
                vueltas += n;
            },
        });

        var activa = await cuentas.CrearCuentaAsync("activa");
        Assert.IsType<ResultadoCambioContrasena.Cambiada>(
            await cuentas.EstablecerContrasenaConTemporalAsync("activa", activa.Temporal, "clave-segura-activa"));
        var apagada = await cuentas.CrearCuentaAsync("apagada");
        Assert.IsType<ResultadoCambioContrasena.Cambiada>(
            await cuentas.EstablecerContrasenaConTemporalAsync("apagada", apagada.Temporal, "clave-segura-apagada"));
        await cuentas.CambiarEstadoAsync("apagada", false);
        await cuentas.CrearCuentaAsync("solo-temporal");

        async Task<(int Llamadas, long Vueltas, ResultadoEntradaPanel Resultado)> MedirEntradaAsync(string nombre, string clave)
        {
            (llamadas, vueltas) = (0, 0);
            var r = await cuentas.VerificarEntradaAsync(nombre, clave);
            return (llamadas, vueltas, r);
        }

        var buena = await MedirEntradaAsync("activa", "clave-segura-activa");
        var mala = await MedirEntradaAsync("activa", "otra-clave-cualquiera");
        var corta = await MedirEntradaAsync("activa", "123");
        var larga = await MedirEntradaAsync("activa", new string('a', CuentasDelPanel.LargoMaximoContrasena + 1));
        var inexistente = await MedirEntradaAsync("no-existe-esta-cuenta", "otra-clave-cualquiera");
        var deshabilitada = await MedirEntradaAsync("apagada", "clave-segura-apagada");
        var temporalMala = await MedirEntradaAsync("solo-temporal", "otra-clave-cualquiera");

        Assert.IsType<ResultadoEntradaPanel.Permitido>(buena.Resultado);
        Assert.Equal((1, 600_000L), (buena.Llamadas, buena.Vueltas));

        foreach (var fallo in new[] { mala, corta, larga, inexistente, deshabilitada, temporalMala })
        {
            Assert.Equal((1, 600_000L), (fallo.Llamadas, fallo.Vueltas));
            var rechazado = Assert.IsType<ResultadoEntradaPanel.Rechazado>(fallo.Resultado);
            Assert.Equal(CuentasDelPanel.MensajeAccesoRechazado, rechazado.Motivo);
        }

        // También al intentar cambiar contraseña con temporal: mismo trabajo exista o no la cuenta.
        (llamadas, vueltas) = (0, 0);
        var cambioInexistente = await cuentas.EstablecerContrasenaConTemporalAsync("inexistente", "AAAA-BBBB-CCCC-DDDD", "clave-nueva-12345");
        Assert.Equal((1, 600_000L), (llamadas, vueltas));
        Assert.Equal(CuentasDelPanel.MensajeAccesoRechazado, Assert.IsType<ResultadoCambioContrasena.Rechazado>(cambioInexistente).Motivo);
    }

    [Fact]
    public async Task La_contrasena_de_un_solo_uso_solo_sirve_para_poner_la_propia_y_vence_a_las_72_horas()
    {
        await PrepararAsync();
        var reloj = RelojDePrueba.AlMediodia();
        var cuentas = new CuentasDelPanel(_carpeta, reloj);
        var sucursal = Guid.NewGuid();

        var primera = await cuentas.CrearCuentaAsync("encargado");
        await cuentas.EstablecerPermisosAsync("encargado", sucursal, verSucursal: true, verCostosYGanancia: true);

        // Con la de un solo uso no entra al panel ni arma pase: solo sirve para poner la propia.
        Assert.IsType<ResultadoEntradaPanel.RequiereCambio>(
            await cuentas.VerificarEntradaAsync("encargado", primera.Temporal));
        Assert.Null(await cuentas.ArmarPaseAsync(primera.CuentaId, sucursal));

        // Contraseña menor a 10 caracteres se rechaza sin quemar la temporal.
        var muyCorta = await cuentas.EstablecerContrasenaConTemporalAsync("encargado", primera.Temporal, "corta123");
        Assert.IsType<ResultadoCambioContrasena.Invalida>(muyCorta);

        // A las 71h 59m todavía sirve para poner la propia.
        reloj.Avanzar(TimeSpan.FromHours(72) - TimeSpan.FromMinutes(1));
        Assert.IsType<ResultadoCambioContrasena.Cambiada>(
            await cuentas.EstablecerContrasenaConTemporalAsync("encargado", primera.Temporal, "mi-clave-propia-10"));

        // Después de poner la propia, la de un solo uso ya no sirve (ni para entrar ni para cambiar) y la propia sí arma pase.
        Assert.IsType<ResultadoEntradaPanel.Rechazado>(
            await cuentas.VerificarEntradaAsync("encargado", primera.Temporal));
        Assert.IsType<ResultadoCambioContrasena.Rechazado>(
            await cuentas.EstablecerContrasenaConTemporalAsync("encargado", primera.Temporal, "otra-clave-propia-10"));
        Assert.IsType<ResultadoEntradaPanel.Permitido>(
            await cuentas.VerificarEntradaAsync("encargado", "mi-clave-propia-10"));
        Assert.NotNull(await cuentas.ArmarPaseAsync(primera.CuentaId, sucursal));

        // Al cumplirse las 72 horas exactas, vence y ya no sirve ni para poner la propia.
        var segunda = await cuentas.CrearCuentaAsync("vence");
        reloj.Avanzar(TimeSpan.FromHours(72));
        Assert.IsType<ResultadoEntradaPanel.Rechazado>(
            await cuentas.VerificarEntradaAsync("vence", segunda.Temporal));
        Assert.IsType<ResultadoCambioContrasena.Rechazado>(
            await cuentas.EstablecerContrasenaConTemporalAsync("vence", segunda.Temporal, "otra-clave-propia-10"));

        // Reiniciar emite una nueva temporal de 72h e invalida la contraseña anterior hasta que ponga una nueva.
        var reinicio = await cuentas.ReiniciarContrasenaAsync("encargado");
        Assert.NotEqual(primera.Temporal, reinicio.Temporal);
        Assert.IsType<ResultadoEntradaPanel.Rechazado>(
            await cuentas.VerificarEntradaAsync("encargado", "mi-clave-propia-10"));
        Assert.Null(await cuentas.ArmarPaseAsync(primera.CuentaId, sucursal));
        Assert.IsType<ResultadoCambioContrasena.Cambiada>(
            await cuentas.EstablecerContrasenaConTemporalAsync("encargado", reinicio.Temporal, "clave-nueva-despues-10"));
        Assert.IsType<ResultadoEntradaPanel.Permitido>(
            await cuentas.VerificarEntradaAsync("encargado", "clave-nueva-despues-10"));
    }

    [Fact]
    public async Task Los_permisos_vienen_en_No_y_sin_Ver_la_sucursal_no_arma_el_pase()
    {
        await PrepararAsync();
        var reloj = RelojDePrueba.AlMediodia();
        var cuentas = new CuentasDelPanel(_carpeta, reloj);
        var (matriz, sucursal2) = (Guid.NewGuid(), Guid.NewGuid());
        await using (var db = new CentralDbContext(CentralDbContext.Opciones(_carpeta)))
        {
            db.Sucursales.AddRange(
                new SucursalEnlazada { Id = matriz, Nombre = "Matriz", HuellaDeLlave = "h1", EnlazadaUtc = reloj.AhoraUtc },
                new SucursalEnlazada { Id = sucursal2, Nombre = "Sucursal 2", HuellaDeLlave = "h2", EnlazadaUtc = reloj.AhoraUtc });
            await db.SaveChangesAsync();
        }

        // El constructor de PaseDelPanel es internal: nadie fuera de PapeleriaPos.Datos puede inventar un pase.
        Assert.Empty(typeof(PaseDelPanel).GetConstructors(BindingFlags.Public | BindingFlags.Instance));

        var emitida = await cuentas.CrearCuentaAsync("gerente");
        Assert.IsType<ResultadoCambioContrasena.Cambiada>(
            await cuentas.EstablecerContrasenaConTemporalAsync("gerente", emitida.Temporal, "clave-gerente-segura"));

        // De fábrica todo en «No»: no arma pase para ninguna sucursal.
        Assert.Null(await cuentas.ArmarPaseAsync(emitida.CuentaId, matriz));
        Assert.Empty(await cuentas.SucursalesPermitidasAsync(emitida.CuentaId));

        // «Ver costos y ganancia» sin «Ver la sucursal» tampoco arma pase.
        var soloCostos = await cuentas.EstablecerPermisosAsync("gerente", matriz, verCostosYGanancia: true);
        Assert.Equal((false, true), (soloCostos.VerSucursal, soloCostos.VerCostosYGanancia));
        Assert.Null(await cuentas.ArmarPaseAsync(emitida.CuentaId, matriz));

        // Con «Ver la sucursal» en «Puede», arma pase con sus permisos exactos.
        await cuentas.EstablecerPermisosAsync("gerente", sucursal2, verSucursal: true);
        var paseSuc2 = await cuentas.ArmarPaseAsync(emitida.CuentaId, sucursal2);
        Assert.NotNull(paseSuc2);
        Assert.Equal((emitida.CuentaId, "gerente", sucursal2, false),
            (paseSuc2.CuentaId, paseSuc2.Cuenta, paseSuc2.SucursalId, paseSuc2.VerCostosYGanancia));

        await cuentas.EstablecerPermisosAsync("gerente", matriz, verSucursal: true);
        var paseMatriz = await cuentas.ArmarPaseAsync(emitida.CuentaId, matriz);
        Assert.NotNull(paseMatriz);
        Assert.True(paseMatriz.VerCostosYGanancia);
        Assert.Equal(2, (await cuentas.SucursalesPermitidasAsync(emitida.CuentaId)).Count);

        // Si se apaga la cuenta, deja de armar pases.
        await cuentas.CambiarEstadoAsync("gerente", false);
        Assert.Null(await cuentas.ArmarPaseAsync(emitida.CuentaId, matriz));
        Assert.Empty(await cuentas.SucursalesPermitidasAsync(emitida.CuentaId));
    }

    [Fact]
    public async Task El_rastro_se_recorta_a_los_noventa_dias()
    {
        await PrepararAsync();
        var reloj = RelojDePrueba.AlMediodia();
        var cuentas = new CuentasDelPanel(_carpeta, reloj);
        var emitida = await cuentas.CrearCuentaAsync("auditor");
        Assert.IsType<ResultadoCambioContrasena.Cambiada>(
            await cuentas.EstablecerContrasenaConTemporalAsync("auditor", emitida.Temporal, "clave-auditor-segura"));

        var dia0 = reloj.AhoraUtc;
        await cuentas.RegistrarEntradaAsync(emitida.CuentaId, "100.64.0.10");

        reloj.Avanzar(TimeSpan.FromDays(10));
        await cuentas.RegistrarEntradaAsync(emitida.CuentaId, "100.64.0.11");

        // Justo a los 90 días: la entrada del día 0 todavía queda dentro del límite.
        reloj.Avanzar(TimeSpan.FromDays(80));
        await cuentas.RegistrarEntradaAsync(emitida.CuentaId, "100.64.0.12");
        var aLos90 = await cuentas.LeerRastroAsync();
        Assert.Equal(3, aLos90.Count);
        Assert.Contains(aLos90, r => r.FechaUtc == dia0);

        // Un minuto después de los 90 días: la del día 0 se recorta al anotar la nueva entrada.
        reloj.Avanzar(TimeSpan.FromMinutes(1));
        await cuentas.RegistrarEntradaAsync(emitida.CuentaId, "100.64.0.13");
        var despues = await cuentas.LeerRastroAsync();
        Assert.Equal(3, despues.Count);
        Assert.DoesNotContain(despues, r => r.FechaUtc == dia0);
        Assert.Equal(["100.64.0.13", "100.64.0.12", "100.64.0.11"], despues.Select(r => r.Direccion));
    }

    [Fact]
    public async Task Ni_la_contrasena_ni_su_huella_aparecen_en_ningun_registro()
    {
        await PrepararAsync();
        var reloj = RelojDePrueba.AlMediodia();
        var registroEnMemoria = new RegistroEnMemoria();
        using var fabricaDeLogs = new Microsoft.Extensions.Logging.LoggerFactory([registroEnMemoria]);
        var cuentas = new CuentasDelPanel(_carpeta, reloj, Microsoft.Extensions.Logging.LoggerFactoryExtensions.CreateLogger<CuentasDelPanel>(fabricaDeLogs));

        const string Propia = "SuperSecretaPropia#2026";
        const string SecretoEnNombreInexistente = "ClaveTecleadaPorErrorEnUsuario#99";
        var emitida = await cuentas.CrearCuentaAsync("encargado");
        Assert.IsType<ResultadoCambioContrasena.Cambiada>(
            await cuentas.EstablecerContrasenaConTemporalAsync("encargado", emitida.Temporal, Propia));

        // Guardamos la huella real para asegurarnos de que tampoco se filtre al reiniciar ni en ningún log.
        string huellaReal;
        await using (var db = new CentralDbContext(CentralDbContext.Opciones(_carpeta)))
            huellaReal = (await db.Cuentas.AsNoTracking().SingleAsync()).HuellaContrasena!;

        await cuentas.VerificarEntradaAsync("encargado", "mala-clave-12345", "100.64.0.21", registrarRastro: true);
        await cuentas.VerificarEntradaAsync(SecretoEnNombreInexistente, "otra-clave-12345", "100.64.0.22", registrarRastro: true);
        await cuentas.VerificarEntradaAsync("encargado", Propia, "100.64.0.20", registrarRastro: true);
        await cuentas.EstablecerPermisosAsync("encargado", Guid.NewGuid(), verSucursal: true);
        var reinicio = await cuentas.ReiniciarContrasenaAsync("encargado");

        var logs = string.Join('\n', registroEnMemoria.Textos);
        Assert.NotEmpty(logs);
        foreach (var secreto in new[] { emitida.Temporal, Propia, reinicio.Temporal, huellaReal, "pbkdf2-sha256", SecretoEnNombreInexistente, "mala-clave-12345" })
            Assert.DoesNotContain(secreto, logs, StringComparison.OrdinalIgnoreCase);

        var rastro = await cuentas.LeerRastroAsync();
        var renglon = Assert.Single(rastro);
        Assert.Equal(("encargado", "100.64.0.20"), (renglon.Cuenta, renglon.Direccion));
    }

    [Fact]
    public async Task Cambiar_la_contrasena_propia_valida_la_actual_en_trabajo_constante_y_no_deja_secretos()
    {
        await PrepararAsync();
        var reloj = RelojDePrueba.AlMediodia();
        var llamadas = 0;
        var vueltas = 0L;
        var registroEnMemoria = new RegistroEnMemoria();
        using var fabricaDeLogs = new Microsoft.Extensions.Logging.LoggerFactory([registroEnMemoria]);
        var cuentas = new CuentasDelPanel(
            _carpeta,
            reloj,
            Microsoft.Extensions.Logging.LoggerFactoryExtensions.CreateLogger<CuentasDelPanel>(fabricaDeLogs),
            new OpcionesDeCuentas
            {
                AlDerivar = n =>
                {
                    llamadas++;
                    vueltas += n;
                },
            });

        const string Inicial = "ClaveInicialPropia#1";
        const string Nueva = "ClaveNuevaPropia#2";
        var emitida = await cuentas.CrearCuentaAsync("encargado");
        Assert.IsType<ResultadoCambioContrasena.Cambiada>(
            await cuentas.EstablecerContrasenaConTemporalAsync("encargado", emitida.Temporal, Inicial));

        // Contraseña actual incorrecta o cuenta inexistente: rechazan con el mismo trabajo PBKDF2.
        (llamadas, vueltas) = (0, 0);
        Assert.IsType<ResultadoCambioContrasena.Rechazado>(
            await cuentas.CambiarContrasenaAsync(emitida.CuentaId, "otra-actual-incorrecta", Nueva));
        Assert.Equal((1, 600_000L), (llamadas, vueltas));

        (llamadas, vueltas) = (0, 0);
        Assert.IsType<ResultadoCambioContrasena.Rechazado>(
            await cuentas.CambiarContrasenaAsync(999_999, Inicial, Nueva));
        Assert.Equal((1, 600_000L), (llamadas, vueltas));

        // Nueva contraseña inválida: no cambia la actual.
        Assert.IsType<ResultadoCambioContrasena.Invalida>(
            await cuentas.CambiarContrasenaAsync(emitida.CuentaId, Inicial, "corta"));
        Assert.IsType<ResultadoEntradaPanel.Permitido>(
            await cuentas.VerificarEntradaAsync("encargado", Inicial));

        // Cambio válido: actualiza la huella y la fecha, y la anterior deja de servir.
        reloj.Avanzar(TimeSpan.FromHours(1));
        var cambiada = Assert.IsType<ResultadoCambioContrasena.Cambiada>(
            await cuentas.CambiarContrasenaAsync(emitida.CuentaId, Inicial, Nueva));
        Assert.Equal((emitida.CuentaId, "encargado"), (cambiada.CuentaId, cambiada.Nombre));
        Assert.IsType<ResultadoEntradaPanel.Rechazado>(
            await cuentas.VerificarEntradaAsync("encargado", Inicial));
        Assert.IsType<ResultadoEntradaPanel.Permitido>(
            await cuentas.VerificarEntradaAsync("encargado", Nueva));

        // Cuenta apagada: no puede cambiar su contraseña.
        await cuentas.CambiarEstadoAsync("encargado", false);
        Assert.IsType<ResultadoCambioContrasena.Rechazado>(
            await cuentas.CambiarContrasenaAsync(emitida.CuentaId, Nueva, "OtraClaveMas#2026"));

        var logs = string.Join('\n', registroEnMemoria.Textos);
        foreach (var secreto in new[] { emitida.Temporal, Inicial, Nueva, "otra-actual-incorrecta", "OtraClaveMas#2026", "pbkdf2-sha256" })
            Assert.DoesNotContain(secreto, logs, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task La_sesion_vence_a_los_treinta_minutos_sin_uso_y_a_las_doce_horas_aunque_se_use()
    {
        await PrepararAsync();
        var reloj = RelojDePrueba.AlMediodia();
        var cuentas = new CuentasDelPanel(_carpeta, reloj);
        var emitida = await cuentas.CrearCuentaAsync("encargado");
        Assert.IsType<ResultadoCambioContrasena.Cambiada>(
            await cuentas.EstablecerContrasenaConTemporalAsync("encargado", emitida.Temporal, "ClaveSesion#2026"));

        var inactiva = await cuentas.CrearSesionAsync(emitida.CuentaId, "100.64.0.10");
        Assert.NotNull(inactiva);

        // A los 29 minutos sigue vigente y renueva actividad.
        reloj.Avanzar(TimeSpan.FromMinutes(29));
        Assert.NotNull(await cuentas.ValidarYRefrescarSesionAsync(emitida.CuentaId, inactiva.SesionId));

        // 29 minutos más después de renovarse sigue vigente; al llegar a 30 min sin uso, vence.
        reloj.Avanzar(TimeSpan.FromMinutes(29));
        Assert.NotNull(await cuentas.ValidarYRefrescarSesionAsync(emitida.CuentaId, inactiva.SesionId));
        reloj.Avanzar(TimeSpan.FromMinutes(30));
        Assert.Null(await cuentas.ValidarYRefrescarSesionAsync(emitida.CuentaId, inactiva.SesionId));

        // Otra sesión usada continuamente cada 20 minutos: a las 11h 59m vive; al cumplir 12h exactas, vence.
        var continua = await cuentas.CrearSesionAsync(emitida.CuentaId, "100.64.0.11");
        Assert.NotNull(continua);
        for (var i = 0; i < 35; i++)
        {
            reloj.Avanzar(TimeSpan.FromMinutes(20));
            Assert.NotNull(await cuentas.ValidarYRefrescarSesionAsync(emitida.CuentaId, continua.SesionId));
        }
        // Van 35 * 20 = 700 minutos (11h 40m). Avanzamos 19 min (11h 59m): sigue vigente.
        reloj.Avanzar(TimeSpan.FromMinutes(19));
        Assert.NotNull(await cuentas.ValidarYRefrescarSesionAsync(emitida.CuentaId, continua.SesionId));
        // Un minuto más (12h exactas): vence aunque se usó hace 1 minuto.
        reloj.Avanzar(TimeSpan.FromMinutes(1));
        Assert.Null(await cuentas.ValidarYRefrescarSesionAsync(emitida.CuentaId, continua.SesionId));
    }

    [Fact]
    public async Task Cambiar_contrasena_cierra_las_otras_sesiones_y_apagar_o_reiniciar_cierra_todas()
    {
        await PrepararAsync();
        var reloj = RelojDePrueba.AlMediodia();
        var cuentas = new CuentasDelPanel(_carpeta, reloj);
        var emitida = await cuentas.CrearCuentaAsync("encargado");
        Assert.IsType<ResultadoCambioContrasena.Cambiada>(
            await cuentas.EstablecerContrasenaConTemporalAsync("encargado", emitida.Temporal, "ClaveUnoSegura#2026"));

        var sesion1 = (await cuentas.CrearSesionAsync(emitida.CuentaId, "100.64.0.10"))!;
        var sesion2 = (await cuentas.CrearSesionAsync(emitida.CuentaId, "100.64.0.11"))!;
        Assert.Equal(2, await cuentas.ContarSesionesActivasAsync("encargado"));

        // Cambiar contraseña conservando sesion1 cierra sesion2 y deja sesion1 viva.
        Assert.IsType<ResultadoCambioContrasena.Cambiada>(
            await cuentas.CambiarContrasenaAsync(emitida.CuentaId, "ClaveUnoSegura#2026", "ClaveDosSegura#2026", sesion1.SesionId));
        Assert.NotNull(await cuentas.ValidarYRefrescarSesionAsync(emitida.CuentaId, sesion1.SesionId));
        Assert.Null(await cuentas.ValidarYRefrescarSesionAsync(emitida.CuentaId, sesion2.SesionId));

        // Cerrar sesiones explícitamente desde el central.
        var sesion3 = (await cuentas.CrearSesionAsync(emitida.CuentaId, "100.64.0.12"))!;
        Assert.Equal(2, await cuentas.CerrarSesionesDeCuentaAsync("encargado"));
        Assert.Null(await cuentas.ValidarYRefrescarSesionAsync(emitida.CuentaId, sesion1.SesionId));
        Assert.Null(await cuentas.ValidarYRefrescarSesionAsync(emitida.CuentaId, sesion3.SesionId));

        // Apagar la cuenta cierra todas sus sesiones.
        var sesion4 = (await cuentas.CrearSesionAsync(emitida.CuentaId, "100.64.0.13"))!;
        await cuentas.CambiarEstadoAsync("encargado", false);
        Assert.Null(await cuentas.ValidarYRefrescarSesionAsync(emitida.CuentaId, sesion4.SesionId));

        // Encender y reiniciar contraseña también cierra todas las sesiones.
        await cuentas.CambiarEstadoAsync("encargado", true);
        var sesion5 = (await cuentas.CrearSesionAsync(emitida.CuentaId, "100.64.0.14"))!;
        await cuentas.ReiniciarContrasenaAsync("encargado");
        Assert.Null(await cuentas.ValidarYRefrescarSesionAsync(emitida.CuentaId, sesion5.SesionId));
    }
}
