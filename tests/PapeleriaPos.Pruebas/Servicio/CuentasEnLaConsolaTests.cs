using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using PapeleriaPos.Datos.Central;
using PapeleriaPos.Pruebas.Datos;
using PapeleriaPos.Servicio.Central;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// El verbo <c>central-cuenta</c> (docs/propuestas/central-panel.md, paso P1a):
/// en una tienda no hace nada (igual que los demás verbos del central); en el central crea cuentas con contraseña de un solo uso
/// (mostrada una sola vez), ajusta permisos por sucursal («Puede» / «No»), enciende/apaga cuentas y consulta el rastro sin enseñar
/// contraseñas ni huellas.
/// </summary>
public sealed partial class CuentasEnLaConsolaTests : IAsyncLifetime
{
    private CentralDePrueba _central = null!;
    private IConfiguration _config = null!;
    private Guid _matriz;

    [GeneratedRegex("[A-Z2-9]{4}-[A-Z2-9]{4}-[A-Z2-9]{4}-[A-Z2-9]{4}")]
    private static partial Regex PatronTemporal();

    public async Task InitializeAsync()
    {
        _central = await CentralDePrueba.CrearAsync();
        _matriz = await _central.SucursalAsync();
        _config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Datos:Carpeta"] = _central.Carpeta })
            .Build();
    }

    public Task DisposeAsync() => _central.DisposeAsync().AsTask();

    private async Task<(int Codigo, string Salida, string Errores)> CorrerAsync(params string[] argumentos)
    {
        var (salida, errores) = (new StringWriter(), new StringWriter());
        var codigo = await CuentasEnLaConsola.CorrerAsync(_config, argumentos, salida, errores, _central.Reloj);
        return (codigo, salida.ToString(), errores.ToString());
    }

    [Fact]
    public async Task En_una_tienda_central_cuenta_no_hace_nada()
    {
        var carpetaTienda = Path.Combine(Path.GetTempPath(), $"pos-tienda-cuenta-{Guid.NewGuid():N}");
        Directory.CreateDirectory(carpetaTienda);
        try
        {
            var corrida = await ProgramaDelServicio.CorrerAsync(carpetaTienda, [CuentasEnLaConsola.Verbo, "--crear", "encargado"]);
            Assert.Equal(2, corrida.Codigo);
            Assert.Equal(string.Empty, corrida.Salida);
            Assert.Contains(CodigoDeEnlaceDelCentral.SinVerboEnLaTienda, corrida.Errores, StringComparison.Ordinal);
            Assert.False(File.Exists(Path.Combine(carpetaTienda, CentralDbContext.Archivo)));
            Assert.False(File.Exists(Path.Combine(carpetaTienda, "pos.db")));
        }
        finally
        {
            ArchivosDePrueba.BorrarCarpeta(carpetaTienda);
        }
    }

    [Fact]
    public async Task En_el_central_el_programa_atiende_central_cuenta_y_ensena_la_temporal_una_sola_vez()
    {
        var carpeta = Path.Combine(Path.GetTempPath(), $"pos-central-cli-{Guid.NewGuid():N}");
        Directory.CreateDirectory(carpeta);
        try
        {
            var crear = await ProgramaDelServicio.CorrerAsync(
                carpeta,
                [CuentasEnLaConsola.Verbo, CuentasEnLaConsola.OpcionCrear, "encargado"],
                ("PapeleriaPos__Modo", "Central"),
                ("Datos__Carpeta", carpeta));
            Assert.True(crear.Codigo == 0, crear.Todo);
            var temporal = PatronTemporal().Match(crear.Salida).Value;
            Assert.NotEmpty(temporal);
            Assert.Contains("una sola vez", crear.Salida, StringComparison.Ordinal);
            Assert.Contains("72 horas", crear.Salida, StringComparison.Ordinal);
            Assert.DoesNotContain("pbkdf2", crear.Salida + crear.Errores, StringComparison.OrdinalIgnoreCase);

            var listar = await ProgramaDelServicio.CorrerAsync(
                carpeta,
                [CuentasEnLaConsola.Verbo],
                ("PapeleriaPos__Modo", "Central"),
                ("Datos__Carpeta", carpeta));
            Assert.True(listar.Codigo == 0, listar.Todo);
            Assert.Contains("encargado", listar.Salida, StringComparison.Ordinal);
            Assert.DoesNotContain(temporal, listar.Salida + listar.Errores, StringComparison.Ordinal);
            Assert.DoesNotContain("pbkdf2", listar.Salida + listar.Errores, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            ArchivosDePrueba.BorrarCarpeta(carpeta);
        }
    }

    [Fact]
    public async Task Alta_permisos_reinicio_apagado_y_rastro_desde_la_consola()
    {
        // 1. Crear cuenta: muestra temporal una vez y sus permisos vienen en «No».
        var crear = await CorrerAsync("--crear", "encargado");
        Assert.Equal((0, ""), (crear.Codigo, crear.Errores));
        var temporal1 = PatronTemporal().Match(crear.Salida).Value;
        Assert.NotEmpty(temporal1);

        var listarInicial = await CorrerAsync();
        Assert.Equal((0, ""), (listarInicial.Codigo, listarInicial.Errores));
        Assert.Contains("encargado", listarInicial.Salida, StringComparison.Ordinal);
        Assert.Contains("todo en No", listarInicial.Salida, StringComparison.Ordinal);
        Assert.DoesNotContain(temporal1, listarInicial.Salida, StringComparison.Ordinal);
        Assert.DoesNotContain("pbkdf2", listarInicial.Salida, StringComparison.OrdinalIgnoreCase);

        // 2. Poner la contraseña propia usando la temporal; luego intentar entrar y armar pase (sin «Ver la sucursal» todavía no arma).
        var cuentas = new CuentasDelPanel(_central.Carpeta, _central.Reloj);
        const string Propia = "ClavePropiaSegura#2026";
        Assert.IsType<ResultadoCambioContrasena.Cambiada>(
            await cuentas.EstablecerContrasenaConTemporalAsync("encargado", temporal1, Propia));

        // 3. Dar solo «Ver costos y ganancia» sin «Ver la sucursal»: no debe armar pase.
        var soloCostos = await CorrerAsync("--permiso", "encargado", "--sucursal", "Matriz", "--costos", "puede");
        Assert.Equal((0, ""), (soloCostos.Codigo, soloCostos.Errores));
        Assert.Contains("Ver la sucursal = No, Ver costos y ganancia = Puede", soloCostos.Salida, StringComparison.Ordinal);

        var permitidoSinVer = Assert.IsType<ResultadoEntradaPanel.Permitido>(
            await cuentas.VerificarEntradaAsync("encargado", Propia, "100.64.0.30", registrarRastro: true));
        Assert.Null(await cuentas.ArmarPaseAsync(permitidoSinVer.CuentaId, _matriz));

        // 4. Dar «Ver la sucursal» en «Puede»: ya arma pase con costos en «Puede».
        var darVer = await CorrerAsync("--permiso", "encargado", "--sucursal", "Matriz", "--ver", "puede");
        Assert.Equal((0, ""), (darVer.Codigo, darVer.Errores));
        Assert.Contains("Ver la sucursal = Puede, Ver costos y ganancia = Puede", darVer.Salida, StringComparison.Ordinal);
        var pase = await cuentas.ArmarPaseAsync(permitidoSinVer.CuentaId, _matriz);
        Assert.NotNull(pase);
        Assert.True(pase.VerCostosYGanancia);

        // 5. Apagar y volver a encender.
        var apagar = await CorrerAsync("--apagar", "encargado");
        Assert.Equal((0, ""), (apagar.Codigo, apagar.Errores));
        Assert.Null(await cuentas.ArmarPaseAsync(permitidoSinVer.CuentaId, _matriz));
        var encender = await CorrerAsync("--encender", "encargado");
        Assert.Equal((0, ""), (encender.Codigo, encender.Errores));
        Assert.NotNull(await cuentas.ArmarPaseAsync(permitidoSinVer.CuentaId, _matriz));

        // 6. Reiniciar da nueva contraseña temporal una sola vez; luego listar y --rastro nunca enseñan contraseñas ni huellas.
        var reiniciar = await CorrerAsync("--reiniciar", "encargado");
        Assert.Equal((0, ""), (reiniciar.Codigo, reiniciar.Errores));
        var temporal2 = PatronTemporal().Match(reiniciar.Salida).Value;
        Assert.NotEmpty(temporal2);
        Assert.NotEqual(temporal1, temporal2);

        var listarFinal = await CorrerAsync();
        var rastro = await CorrerAsync("--rastro", "encargado");
        Assert.Equal((0, ""), (rastro.Codigo, rastro.Errores));
        Assert.Contains("100.64.0.30", rastro.Salida, StringComparison.Ordinal);

        string? huellaTemporal;
        await using (var db = _central.Base())
            huellaTemporal = (await db.Cuentas.AsNoTracking().SingleAsync()).HuellaTemporal;

        var todoSinEmision = listarFinal.Salida + rastro.Salida + listarFinal.Errores + rastro.Errores;
        foreach (var secreto in new[] { temporal1, temporal2, Propia, huellaTemporal!, "pbkdf2" })
            Assert.DoesNotContain(secreto, todoSinEmision, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task El_rastro_tambien_recorta_a_los_noventa_dias_con_el_reloj_del_sistema()
    {
        // Usa TimeProvider.System explícitamente para comprobar que el recorte sigue también el reloj del proceso (p. ej. bajo como-si.sh).
        var cuentas = new CuentasDelPanel(_central.Carpeta);
        var emitida = await cuentas.CrearCuentaAsync("reloj-sistema");
        Assert.IsType<ResultadoCambioContrasena.Cambiada>(
            await cuentas.EstablecerContrasenaConTemporalAsync("reloj-sistema", emitida.Temporal, "ClaveSistemaSegura#90"));

        var ahora = TimeProvider.System.GetUtcNow().UtcDateTime;
        await using (var db = _central.Base())
        {
            db.RastroDelPanel.Add(new RastroDelPanel
            {
                CuentaId = emitida.CuentaId, Cuenta = emitida.Nombre, FechaUtc = ahora.AddDays(-91), Direccion = "100.64.0.91",
            });
            db.RastroDelPanel.Add(new RastroDelPanel
            {
                CuentaId = emitida.CuentaId, Cuenta = emitida.Nombre, FechaUtc = ahora.AddDays(-10), Direccion = "100.64.0.10",
            });
            await db.SaveChangesAsync();
        }

        await cuentas.RegistrarEntradaAsync(emitida.CuentaId, "100.64.0.1");
        var rastro = await cuentas.LeerRastroAsync();
        Assert.Equal(["100.64.0.1", "100.64.0.10"], rastro.Select(r => r.Direccion));
    }

    [Fact]
    public async Task Argumentos_invalidos_regresan_codigo_dos_con_el_uso()
    {
        var malo = await CorrerAsync("--permiso", "encargado");
        Assert.Equal(2, malo.Codigo);
        Assert.Contains("Uso:", malo.Errores, StringComparison.Ordinal);

        var sucursalInexistente = await CorrerAsync("--crear", "encargado");
        Assert.Equal(0, sucursalInexistente.Codigo);
        var sinSucursal = await CorrerAsync("--permiso", "encargado", "--sucursal", "NoExiste", "--ver", "puede");
        Assert.Equal(1, sinSucursal.Codigo);
    }

    [Fact]
    public async Task Cerrar_sesion_desde_la_consola_cierra_todas_las_sesiones_activas_de_la_cuenta()
    {
        var crear = await CorrerAsync("--crear", "encargado");
        Assert.Equal(0, crear.Codigo);
        var temporal = PatronTemporal().Match(crear.Salida).Value;
        var cuentas = new CuentasDelPanel(_central.Carpeta, _central.Reloj);
        var cambiada = Assert.IsType<ResultadoCambioContrasena.Cambiada>(
            await cuentas.EstablecerContrasenaConTemporalAsync("encargado", temporal, "ClaveConsolaSegura#1"));

        var s1 = (await cuentas.CrearSesionAsync(cambiada.CuentaId, "100.64.0.20"))!;
        var s2 = (await cuentas.CrearSesionAsync(cambiada.CuentaId, "100.64.0.21"))!;

        var cerrar = await CorrerAsync("--cerrar-sesion", "encargado");
        Assert.Equal((0, ""), (cerrar.Codigo, cerrar.Errores));
        Assert.Contains("2 sesiones", cerrar.Salida, StringComparison.Ordinal);
        Assert.Null(await cuentas.ValidarYRefrescarSesionAsync(cambiada.CuentaId, s1.SesionId));
        Assert.Null(await cuentas.ValidarYRefrescarSesionAsync(cambiada.CuentaId, s2.SesionId));

        var sinSesiones = await CorrerAsync("--cerrar-sesion", "encargado");
        Assert.Equal((0, ""), (sinSesiones.Codigo, sinSesiones.Errores));
        Assert.Contains("no tenía sesiones activas", sinSesiones.Salida, StringComparison.Ordinal);

        var noExiste = await CorrerAsync("--cerrar-sesion", "inexistente");
        Assert.Equal(1, noExiste.Codigo);
    }
}
