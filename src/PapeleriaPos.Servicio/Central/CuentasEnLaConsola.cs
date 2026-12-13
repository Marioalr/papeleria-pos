using System.Globalization;
using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Datos.Central;
using PapeleriaPos.Nucleo;

namespace PapeleriaPos.Servicio.Central;

/// <summary>
/// El verbo <c>central-cuenta</c> (docs/propuestas/central-panel.md, «3. El acceso», paso P1a): en la máquina del central,
/// administra las cuentas del panel de solo consulta, emite la contraseña de un solo uso (que se enseña una sola vez, vence
/// en 72 horas y solo sirve para poner la propia), ajusta los permisos por sucursal («Puede» / «No»), enciende/apaga cuentas
/// y consulta el rastro. En una tienda no hace nada.
/// <code>
/// PapeleriaPos.Servicio central-cuenta
/// PapeleriaPos.Servicio central-cuenta --crear &lt;nombre&gt;
/// PapeleriaPos.Servicio central-cuenta --reiniciar &lt;nombre&gt;
/// PapeleriaPos.Servicio central-cuenta --permiso &lt;nombre&gt; --sucursal &lt;id o nombre&gt; [--ver puede|no] [--costos puede|no]
/// PapeleriaPos.Servicio central-cuenta --apagar &lt;nombre&gt; | --encender &lt;nombre&gt;
/// PapeleriaPos.Servicio central-cuenta --cerrar-sesion &lt;nombre&gt;
/// PapeleriaPos.Servicio central-cuenta --rastro [&lt;nombre&gt;]
/// </code>
/// </summary>
public static class CuentasEnLaConsola
{
    public const string Verbo = "central-cuenta";
    public const string OpcionCrear = "--crear";
    public const string OpcionReiniciar = "--reiniciar";
    public const string OpcionPermiso = "--permiso";
    public const string OpcionSucursal = "--sucursal";
    public const string OpcionVer = "--ver";
    public const string OpcionCostos = "--costos";
    public const string OpcionApagar = "--apagar";
    public const string OpcionEncender = "--encender";
    public const string OpcionCerrarSesion = "--cerrar-sesion";
    public const string OpcionRastro = "--rastro";

    public static async Task<int> CorrerAsync(IConfiguration configuracion, string[] argumentos, TextWriter salida, TextWriter errores,
        TimeProvider? reloj = null)
    {
        if (!TryParseArgs(argumentos, out var accion, out var errorUso))
        {
            await errores.WriteLineAsync(errorUso);
            return 2;
        }

        var tiempo = reloj ?? TimeProvider.System;
        var ahoraUtc = tiempo.GetUtcNow().UtcDateTime;
        var carpeta = RutasServicio.CarpetaDeDatos(configuracion);
        try
        {
            ModoCentral.PrepararCarpeta(carpeta);
            await CentralDbContext.PrepararAsync(carpeta);
            var cuentas = new CuentasDelPanel(carpeta, tiempo);

            switch (accion)
            {
                case Accion.Listar:
                    return await ListarAsync(carpeta, cuentas, ahoraUtc, salida);
                case Accion.Crear(var nombre):
                {
                    var emitida = await cuentas.CrearCuentaAsync(nombre);
                    await EscribirTemporalAsync(salida, emitida, nueva: true);
                    return 0;
                }
                case Accion.Reiniciar(var nombre):
                {
                    var emitida = await cuentas.ReiniciarContrasenaAsync(nombre);
                    await EscribirTemporalAsync(salida, emitida, nueva: false);
                    return 0;
                }
                case Accion.Permiso(var nombre, var sucursalFiltro, var ver, var costos):
                    return await CambiarPermisoAsync(carpeta, cuentas, nombre, sucursalFiltro, ver, costos, salida, errores);
                case Accion.Estado(var nombre, var activa):
                    await cuentas.CambiarEstadoAsync(nombre, activa);
                    await salida.WriteLineAsync($"Cuenta «{CuentasDelPanel.NormalizarNombre(nombre)}» {(activa ? "encendida" : "apagada")}.");
                    return 0;
                case Accion.CerrarSesion(var nombre):
                {
                    var normalizado = CuentasDelPanel.NormalizarNombre(nombre);
                    var cerradas = await cuentas.CerrarSesionesDeCuentaAsync(normalizado);
                    await salida.WriteLineAsync(cerradas switch
                    {
                        0 => $"La cuenta «{normalizado}» no tenía sesiones activas.",
                        1 => $"Se cerró 1 sesión activa de «{normalizado}».",
                        _ => $"Se cerraron {cerradas} sesiones activas de «{normalizado}».",
                    });
                    return 0;
                }
                case Accion.Rastro(var nombre):
                    return await MostrarRastroAsync(cuentas, nombre, salida);
                default:
                    return 2;
            }
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            await errores.WriteLineAsync(ex.Message);
            return 1;
        }
    }

    private static async Task EscribirTemporalAsync(TextWriter salida, ContrasenaTemporalEmitida emitida, bool nueva)
    {
        await salida.WriteLineAsync(nueva
            ? $"Cuenta «{emitida.Nombre}» creada (permisos por sucursal en «No»)."
            : $"Nueva contraseña de un solo uso para «{emitida.Nombre}» (la anterior ya no sirve):");
        await salida.WriteLineAsync($"Contraseña de un solo uso (se muestra una sola vez): {emitida.Temporal}");
        await salida.WriteLineAsync(
            $"Solo sirve para poner la contraseña propia al entrar por primera vez. Vence el {Hora(emitida.VenceUtc)} (hora del centro de México, en 72 horas).");
    }

    private static async Task<int> ListarAsync(string carpeta, CuentasDelPanel cuentas, DateTime ahoraUtc, TextWriter salida)
    {
        var lista = await cuentas.ListarAsync();
        if (lista.Count == 0)
        {
            await salida.WriteLineAsync("No hay cuentas del panel.");
            return 0;
        }
        await using var db = new CentralDbContext(CentralDbContext.Opciones(carpeta));
        var sucursales = await db.Sucursales.AsNoTracking().ToDictionaryAsync(s => s.Id, s => s.Nombre);

        await salida.WriteLineAsync("Cuentas del panel (hora del centro de México):");
        foreach (var c in lista)
        {
            var claveEstado = c.TieneContrasenaPropia
                ? "con contraseña propia"
                : c.TemporalVenceUtc is { } vence
                    ? (ahoraUtc < vence ? $"esperando contraseña propia (temporal vence {Hora(vence)})" : "contraseña temporal vencida")
                    : "sin contraseña";
            await salida.WriteLineAsync($"- {c.Nombre} [{(c.Activa ? "Activa" : "Apagada")}], {claveEstado}");
            if (c.Permisos.Count == 0)
            {
                await salida.WriteLineAsync("  Permisos: sin sucursales (todo en No).");
                continue;
            }
            foreach (var p in c.Permisos)
            {
                var nombreSucursal = sucursales.TryGetValue(p.SucursalId, out var n) ? $"{n} ({p.SucursalId})" : p.SucursalId.ToString();
                await salida.WriteLineAsync(
                    $"  Sucursal {nombreSucursal}: Ver la sucursal = {PuedeONo(p.VerSucursal)}, Ver costos y ganancia = {PuedeONo(p.VerCostosYGanancia)}");
            }
        }
        return 0;
    }

    private static async Task<int> CambiarPermisoAsync(string carpeta, CuentasDelPanel cuentas, string nombre, string sucursalFiltro,
        bool? ver, bool? costos, TextWriter salida, TextWriter errores)
    {
        await using var db = new CentralDbContext(CentralDbContext.Opciones(carpeta));
        var sucursal = await BuscarSucursalAsync(db, sucursalFiltro, errores);
        if (sucursal is null)
            return 1;
        var resultado = await cuentas.EstablecerPermisosAsync(nombre, sucursal.Id, ver, costos);
        await salida.WriteLineAsync(
            $"Permisos de «{CuentasDelPanel.NormalizarNombre(nombre)}» en {sucursal.Nombre} ({sucursal.Id}): "
            + $"Ver la sucursal = {PuedeONo(resultado.VerSucursal)}, Ver costos y ganancia = {PuedeONo(resultado.VerCostosYGanancia)}.");
        return 0;
    }

    private static async Task<int> MostrarRastroAsync(CuentasDelPanel cuentas, string? nombre, TextWriter salida)
    {
        var entradas = await cuentas.LeerRastroAsync(nombre);
        if (entradas.Count == 0)
        {
            await salida.WriteLineAsync("No hay entradas registradas en el rastro.");
            return 0;
        }
        await salida.WriteLineAsync("Rastro de entradas al panel (últimos 90 días, hora del centro de México):");
        foreach (var e in entradas)
            await salida.WriteLineAsync($"- {Hora(e.FechaUtc)} | {e.Cuenta} | {e.Direccion}");
        return 0;
    }

    private static async Task<SucursalEnlazada?> BuscarSucursalAsync(CentralDbContext db, string filtro, TextWriter errores)
    {
        if (Guid.TryParse(filtro, out var id))
        {
            var porId = await db.Sucursales.AsNoTracking().SingleOrDefaultAsync(s => s.Id == id);
            if (porId is null)
                await errores.WriteLineAsync($"No hay ninguna sucursal enlazada con Id {id}.");
            return porId;
        }
        var porNombre = await db.Sucursales.AsNoTracking()
            .Where(s => s.Nombre.ToLower() == filtro.ToLower())
            .ToListAsync();
        if (porNombre.Count == 1)
            return porNombre[0];
        await errores.WriteLineAsync(porNombre.Count == 0
            ? $"No hay ninguna sucursal enlazada llamada «{filtro}»."
            : $"Hay {porNombre.Count} sucursales llamadas «{filtro}»; indica su Id.");
        return null;
    }

    private static bool TryParseArgs(string[] args, out Accion? accion, out string error)
    {
        accion = null;
        error = "";
        var uso = $"Uso: {Verbo} | {OpcionCrear} <nombre> | {OpcionReiniciar} <nombre> | "
            + $"{OpcionPermiso} <nombre> {OpcionSucursal} <sucursal> [{OpcionVer} puede|no] [{OpcionCostos} puede|no] | "
            + $"{OpcionApagar} <nombre> | {OpcionEncender} <nombre> | {OpcionCerrarSesion} <nombre> | {OpcionRastro} [<nombre>]";

        switch (args)
        {
            case []:
                accion = new Accion.Listar();
                return true;
            case [OpcionCrear, var nombre]:
                accion = new Accion.Crear(nombre);
                return true;
            case [OpcionReiniciar, var nombre]:
                accion = new Accion.Reiniciar(nombre);
                return true;
            case [OpcionApagar, var nombre]:
                accion = new Accion.Estado(nombre, false);
                return true;
            case [OpcionEncender, var nombre]:
                accion = new Accion.Estado(nombre, true);
                return true;
            case [OpcionCerrarSesion, var nombre]:
                accion = new Accion.CerrarSesion(nombre);
                return true;
            case [OpcionRastro]:
                accion = new Accion.Rastro(null);
                return true;
            case [OpcionRastro, var nombre]:
                accion = new Accion.Rastro(nombre);
                return true;
            case [OpcionPermiso, var nombre, .. var resto]:
            {
                string? sucursal = null;
                bool? ver = null;
                bool? costos = null;
                for (var i = 0; i < resto.Length; i++)
                {
                    switch (resto[i])
                    {
                        case OpcionSucursal when i + 1 < resto.Length && sucursal is null:
                            sucursal = resto[++i];
                            break;
                        case OpcionVer when i + 1 < resto.Length && ver is null && TryParsePuedeONo(resto[++i], out var v):
                            ver = v;
                            break;
                        case OpcionCostos when i + 1 < resto.Length && costos is null && TryParsePuedeONo(resto[++i], out var c):
                            costos = c;
                            break;
                        default:
                            error = uso;
                            return false;
                    }
                }
                if (sucursal is null || (ver is null && costos is null))
                {
                    error = uso;
                    return false;
                }
                accion = new Accion.Permiso(nombre, sucursal, ver, costos);
                return true;
            }
            default:
                error = uso;
                return false;
        }
    }

    private static bool TryParsePuedeONo(string texto, out bool puede)
    {
        if (string.Equals(texto, "puede", StringComparison.OrdinalIgnoreCase))
        {
            puede = true;
            return true;
        }
        if (string.Equals(texto, "no", StringComparison.OrdinalIgnoreCase))
        {
            puede = false;
            return true;
        }
        puede = false;
        return false;
    }

    private static string PuedeONo(bool valor) => valor ? "Puede" : "No";

    private static string Hora(DateTime utc) => $"{HoraMexico.ALocal(utc).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)}";

    private abstract record Accion
    {
        public sealed record Listar : Accion;
        public sealed record Crear(string Nombre) : Accion;
        public sealed record Reiniciar(string Nombre) : Accion;
        public sealed record Permiso(string Nombre, string Sucursal, bool? Ver, bool? Costos) : Accion;
        public sealed record Estado(string Nombre, bool Activa) : Accion;
        public sealed record CerrarSesion(string Nombre) : Accion;
        public sealed record Rastro(string? Nombre) : Accion;
    }
}
