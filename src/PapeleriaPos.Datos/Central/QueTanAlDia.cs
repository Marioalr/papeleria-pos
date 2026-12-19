using System.Globalization;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Central;

namespace PapeleriaPos.Datos.Central;

/// <summary>
/// Los nueve estados de la franja «qué tan al día está» del panel del central (docs/propuestas/central-panel.md, §2, paso P2).
/// </summary>
public enum EstadoAlDia
{
    AlDiaYCuadrada,
    SinRecibirRato,
    CopiaNuevaSinCuadre,
    CuadreNoCoincide,
    VersionesDistintas,
    FaltaActualizarCentral,
    EnlazadaSinSubir,
    PrimeraSubidaSinCuadre,
    ReplicaDanada,
}

/// <summary>Lo que necesita la franja «qué tan al día está» y la lista de sucursales en Inicio.</summary>
public sealed record QueTanAlDiaDeSucursal(
    Guid SucursalId,
    string Nombre,
    EstadoAlDia Estado,
    string Mensaje,
    bool PuedeAbrirConsultas,
    DateTime? RecibidoUtc,
    long? Hasta,
    Guid? Epoca,
    DateTime? UltimoCuadreUtc,
    string? UltimoCuadreResultado,
    bool? CortaEnEleventa,
    bool? CobraEnEleventa,
    bool VerCostosYGanancia = false)
{
    /// <summary>
    /// Si el panel debe tratar la sucursal como que cobra en eleventa: cuando la tienda no mandó el dato (<c>null</c>),
    /// se cuenta como si cobrara en eleventa (docs/propuestas/central-panel.md, §2).
    /// </summary>
    public bool CobraEnEleventaEfectivo => CobraEnEleventa ?? true;

    /// <summary>Si el aviso requiere atención visual destacada (error o advertencia).</summary>
    public string NivelCss => Estado switch
    {
        EstadoAlDia.AlDiaYCuadrada => "bien",
        EstadoAlDia.ReplicaDanada or EstadoAlDia.CuadreNoCoincide => "error",
        _ => "aviso",
    };

    /// <summary>Texto breve en letra chica para el cambio y la época de la réplica.</summary>
    public string? DetalleTecnico => Hasta is { } h
        ? Epoca is { } e && e != Guid.Empty
            ? $"Hasta cambio {h.ToString("N0", CultureInfo.GetCultureInfo("es-MX"))} · época {e.ToString("D")[..8]}"
            : $"Hasta cambio {h.ToString("N0", CultureInfo.GetCultureInfo("es-MX"))}"
        : null;
}

/// <summary>
/// Calcula qué tan al día está cada sucursal combinando <c>central.db</c> (sucursal enlazada, épocas apartadas, cuadres y avisos)
/// y <c>__Recibido</c> de su réplica abierta solo para leer (<see cref="ReplicasDelCentral.AbrirSoloLecturaAsync"/>).
/// Nunca modifica la réplica y nunca expone importes ni cuentas de filas.
/// </summary>
public sealed class QueTanAlDia
{
    /// <summary>Después de cuánto tiempo sin recibir un lote se advierte que la tienda puede estar sin internet.</summary>
    public static readonly TimeSpan UmbralSinRecibir = TimeSpan.FromHours(1);

    private static readonly CultureInfo EsMx = CultureInfo.GetCultureInfo("es-MX");

    private static readonly string Cuadra = CuadreDelCentral.Nombre(ResultadoDelCuadre.Cuadra);
    private static readonly string Distinto = CuadreDelCentral.Nombre(ResultadoDelCuadre.Distinto);
    private static readonly string SinCompararse = CuadreDelCentral.Nombre(ResultadoDelCuadre.SinComparar);
    private static readonly string Espera = CuadreDelCentral.Nombre(ResultadoDelCuadre.Espera);

    private readonly string _carpeta;
    private readonly ReplicasDelCentral _replicas;
    private readonly TimeProvider _reloj;
    private readonly TimeSpan _umbralSinRecibir;

    public QueTanAlDia(string carpeta, ReplicasDelCentral replicas, TimeProvider? reloj = null, TimeSpan? umbralSinRecibir = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(carpeta);
        ArgumentNullException.ThrowIfNull(replicas);
        _carpeta = carpeta;
        _replicas = replicas;
        _reloj = reloj ?? TimeProvider.System;
        _umbralSinRecibir = umbralSinRecibir ?? UmbralSinRecibir;
    }

    /// <summary>Consulta el estado de una sucursal autorizada por un <see cref="PaseDelPanel"/>.</summary>
    public async Task<QueTanAlDiaDeSucursal?> ConsultarAsync(PaseDelPanel pase, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(pase);
        var ahoraUtc = _reloj.GetUtcNow().UtcDateTime;
        await using var central = new CentralDbContext(CentralDbContext.Opciones(_carpeta));
        var sucursal = await central.Sucursales.AsNoTracking().SingleOrDefaultAsync(s => s.Id == pase.SucursalId, ct);
        if (sucursal is null)
            return null;
        return await ArmarAsync(central, sucursal, pase.VerCostosYGanancia, ahoraUtc, ct);
    }

    /// <summary>Consulta el estado de todas las sucursales permitidas para una cuenta del panel.</summary>
    public async Task<IReadOnlyList<QueTanAlDiaDeSucursal>> ConsultarPermitidasAsync(
        IReadOnlyList<SucursalPermitidaPanel> permitidas,
        CancellationToken ct = default)
    {
        if (permitidas.Count == 0)
            return [];
        var ahoraUtc = _reloj.GetUtcNow().UtcDateTime;
        var ids = permitidas.Select(p => p.SucursalId).ToHashSet();
        await using var central = new CentralDbContext(CentralDbContext.Opciones(_carpeta));
        var sucursales = await central.Sucursales.AsNoTracking()
            .Where(s => ids.Contains(s.Id))
            .OrderBy(s => s.Nombre)
            .ToDictionaryAsync(s => s.Id, ct);

        var resultado = new List<QueTanAlDiaDeSucursal>(permitidas.Count);
        foreach (var permitida in permitidas)
        {
            if (sucursales.TryGetValue(permitida.SucursalId, out var sucursal))
                resultado.Add(await ArmarAsync(central, sucursal, permitida.VerCostosYGanancia, ahoraUtc, ct));
        }
        return resultado;
    }

    private async Task<QueTanAlDiaDeSucursal> ArmarAsync(
        CentralDbContext central,
        SucursalEnlazada sucursal,
        bool verCostosYGanancia,
        DateTime ahoraUtc,
        CancellationToken ct)
    {
        // Datos de central.db sobre cuadres y épocas apartadas.
        var cuadres = central.Cuadres.AsNoTracking().Where(c => c.SucursalId == sucursal.Id);
        var ultimoCuadre = await cuadres.OrderByDescending(c => c.Id).FirstOrDefaultAsync(ct);
        var hayCuadreAlguno = ultimoCuadre is not null;
        var tieneEpocaAnterior = await central.EpocasApartadas.AsNoTracking().AnyAsync(e => e.SucursalId == sucursal.Id, ct);
        var conDiferencia = await central.Avisos.AsNoTracking()
            .AnyAsync(a => a.SucursalId == sucursal.Id && a.Motivo == MotivosDeAviso.CuadreDiferencia && a.ResueltoUtc == null, ct);
        var conDiaDistinto = await central.Avisos.AsNoTracking()
            .AnyAsync(a => a.SucursalId == sucursal.Id && a.Motivo == MotivosDeAviso.CuadreDia && a.ResueltoUtc == null, ct);

        var ultimoIgualUtc = await cuadres
            .Where(c => c.Resultado == Cuadra)
            .OrderByDescending(c => c.Id)
            .Select(c => (DateTime?)c.FechaUtc)
            .FirstOrDefaultAsync(ct);

        var cortaEnEleventa = await cuadres
            .Where(c => c.CortaEnEleventa != null)
            .OrderByDescending(c => c.Id)
            .Select(c => c.CortaEnEleventa)
            .FirstOrDefaultAsync(ct);

        var cobraEnEleventa = await cuadres
            .Where(c => c.CobraEnEleventa != null)
            .OrderByDescending(c => c.Id)
            .Select(c => c.CobraEnEleventa)
            .FirstOrDefaultAsync(ct);

        // Leer __Recibido de la réplica en modo de solo lectura.
        RecibidoDeReplica? recibido = null;
        var replicaDanada = false;
        try
        {
            await using var conexion = await _replicas.AbrirSoloLecturaAsync(sucursal.Id, ct);
            if (conexion is not null)
                recibido = await LeerRecibidoAsync(conexion, ct);
        }
        catch (ReplicaDanada)
        {
            replicaDanada = true;
        }
        catch (SqliteException)
        {
            replicaDanada = true;
        }
        catch (InvalidOperationException)
        {
            replicaDanada = true;
        }

        // 1. Réplica dañada (o no se puede leer __Recibido).
        if (replicaDanada)
        {
            return new QueTanAlDiaDeSucursal(
                sucursal.Id, sucursal.Nombre, EstadoAlDia.ReplicaDanada,
                "No se puede leer la copia de esta sucursal. Avísale al dueño.",
                PuedeAbrirConsultas: false,
                RecibidoUtc: null, Hasta: null, Epoca: sucursal.Epoca,
                UltimoCuadreUtc: EnUtc(ultimoCuadre?.FechaUtc), UltimoCuadreResultado: ultimoCuadre?.Resultado,
                CortaEnEleventa: cortaEnEleventa, CobraEnEleventa: cobraEnEleventa,
                VerCostosYGanancia: verCostosYGanancia);
        }

        var recibidoUtc = EnUtc(recibido?.RecibidoUtc) ?? EnUtc(sucursal.UltimoLoteUtc);
        var epocaActual = recibido?.Epoca ?? sucursal.Epoca;
        var hastaActual = recibido?.Hasta;

        // 2. Falta actualizar el central (en cuarentena por algo que no entiende).
        if (sucursal.EsperaDesdeUtc is not null)
        {
            var mensaje = recibidoUtc is { } r
                ? $"La tienda mandó algo que este central todavía no entiende. Lo que ves llega hasta {FormatearCuando(r, ahoraUtc)}."
                : "La tienda mandó algo que este central todavía no entiende.";
            return new QueTanAlDiaDeSucursal(
                sucursal.Id, sucursal.Nombre, EstadoAlDia.FaltaActualizarCentral,
                mensaje,
                PuedeAbrirConsultas: hayCuadreAlguno && recibido is not null,
                RecibidoUtc: recibidoUtc, Hasta: hastaActual, Epoca: epocaActual,
                UltimoCuadreUtc: EnUtc(ultimoCuadre?.FechaUtc), UltimoCuadreResultado: ultimoCuadre?.Resultado,
                CortaEnEleventa: cortaEnEleventa, CobraEnEleventa: cobraEnEleventa,
                VerCostosYGanancia: verCostosYGanancia);
        }

        // 3. Enlazada, sin subir nada.
        if (recibido is null || (recibido.RecibidoUtc is null && recibido.Hasta == 0 && !hayCuadreAlguno))
        {
            return new QueTanAlDiaDeSucursal(
                sucursal.Id, sucursal.Nombre, EstadoAlDia.EnlazadaSinSubir,
                "Todavía no ha subido nada.",
                PuedeAbrirConsultas: false,
                RecibidoUtc: null, Hasta: null, Epoca: epocaActual,
                UltimoCuadreUtc: EnUtc(ultimoCuadre?.FechaUtc), UltimoCuadreResultado: ultimoCuadre?.Resultado,
                CortaEnEleventa: cortaEnEleventa, CobraEnEleventa: cobraEnEleventa,
                VerCostosYGanancia: verCostosYGanancia);
        }

        // Determinar si hay cuadre comparado en la época actual.
        var comparadoEnEpoca = epocaActual is { } ep && ep != Guid.Empty
            ? await cuadres
                .Where(c => c.Epoca == ep && (c.Resultado == Cuadra || c.Resultado == Distinto))
                .OrderByDescending(c => c.Id)
                .FirstOrDefaultAsync(ct)
            : null;

        // 4. Copia nueva (época nueva sin cuadre todavía en esta época).
        if ((tieneEpocaAnterior || (hayCuadreAlguno && epocaActual is not null && ultimoCuadre!.Epoca != epocaActual))
            && comparadoEnEpoca is null)
        {
            var desdeUtc = EnUtc(sucursal.EpocaDesdeUtc) ?? recibidoUtc ?? ahoraUtc;
            return new QueTanAlDiaDeSucursal(
                sucursal.Id, sucursal.Nombre, EstadoAlDia.CopiaNuevaSinCuadre,
                $"La tienda está subiendo todo otra vez desde {FormatearCuando(desdeUtc, ahoraUtc)}. Los números pueden estar incompletos.",
                PuedeAbrirConsultas: true,
                RecibidoUtc: recibidoUtc, Hasta: hastaActual, Epoca: epocaActual,
                UltimoCuadreUtc: EnUtc(ultimoCuadre?.FechaUtc), UltimoCuadreResultado: ultimoCuadre?.Resultado,
                CortaEnEleventa: cortaEnEleventa, CobraEnEleventa: cobraEnEleventa,
                VerCostosYGanancia: verCostosYGanancia);
        }

        // 5. Primera subida, sin ningún cuadre todavía.
        if (!hayCuadreAlguno)
        {
            return new QueTanAlDiaDeSucursal(
                sucursal.Id, sucursal.Nombre, EstadoAlDia.PrimeraSubidaSinCuadre,
                "Todavía no ha terminado de subir.",
                PuedeAbrirConsultas: false,
                RecibidoUtc: recibidoUtc, Hasta: hastaActual, Epoca: epocaActual,
                UltimoCuadreUtc: null, UltimoCuadreResultado: null,
                CortaEnEleventa: null, CobraEnEleventa: null,
                VerCostosYGanancia: verCostosYGanancia);
        }

        // 6. El cuadre no coincide (último comparado distinto, o aviso abierto de diferencia o día).
        if (comparadoEnEpoca is { Resultado: var res } && res == Distinto || conDiferencia || conDiaDistinto)
        {
            var refCuadre = comparadoEnEpoca ?? ultimoCuadre!;
            var fechaCuadre = EnUtc(refCuadre.FechaUtc) ?? ahoraUtc;
            var nombres = ObtenerNombresDistintos(refCuadre);
            var detalle = nombres.Count > 0 ? $" en {UnirNombres(nombres)}" : "";
            return new QueTanAlDiaDeSucursal(
                sucursal.Id, sucursal.Nombre, EstadoAlDia.CuadreNoCoincide,
                $"Cuadre: {FormatearCuando(fechaCuadre, ahoraUtc)}, no coincide{detalle}. Los totales pueden no ser los de la tienda.",
                PuedeAbrirConsultas: true,
                RecibidoUtc: recibidoUtc, Hasta: hastaActual, Epoca: epocaActual,
                UltimoCuadreUtc: fechaCuadre, UltimoCuadreResultado: refCuadre.Resultado,
                CortaEnEleventa: cortaEnEleventa, CobraEnEleventa: cobraEnEleventa,
                VerCostosYGanancia: verCostosYGanancia);
        }

        // 7. Versiones distintas (el último cuadre fue sinComparar o espera).
        if (ultimoCuadre!.Resultado == SinCompararse || ultimoCuadre.Resultado == Espera)
        {
            var cola = ultimoIgualUtc is { } igual
                ? $"El último igual: {FormatearCuando(igual, ahoraUtc)}."
                : "Todavía no hay un cuadre igual.";
            return new QueTanAlDiaDeSucursal(
                sucursal.Id, sucursal.Nombre, EstadoAlDia.VersionesDistintas,
                $"Cuadre en espera: la tienda y el central tienen versiones distintas. {cola}",
                PuedeAbrirConsultas: true,
                RecibidoUtc: recibidoUtc, Hasta: hastaActual, Epoca: epocaActual,
                UltimoCuadreUtc: EnUtc(ultimoCuadre.FechaUtc), UltimoCuadreResultado: ultimoCuadre.Resultado,
                CortaEnEleventa: cortaEnEleventa, CobraEnEleventa: cobraEnEleventa,
                VerCostosYGanancia: verCostosYGanancia);
        }

        // 8. Lleva rato sin recibir.
        if (recibidoUtc is { } ultimoLote && ahoraUtc - ultimoLote > _umbralSinRecibir)
        {
            return new QueTanAlDiaDeSucursal(
                sucursal.Id, sucursal.Nombre, EstadoAlDia.SinRecibirRato,
                $"Lo último llegó {FormatearCuando(ultimoLote, ahoraUtc)} ({FormatearHace(ahoraUtc - ultimoLote)}). "
                + "Si la tienda está abierta, puede estar sin internet. Lo que ves llega hasta esa hora.",
                PuedeAbrirConsultas: true,
                RecibidoUtc: ultimoLote, Hasta: hastaActual, Epoca: epocaActual,
                UltimoCuadreUtc: EnUtc(ultimoCuadre.FechaUtc), UltimoCuadreResultado: ultimoCuadre.Resultado,
                CortaEnEleventa: cortaEnEleventa, CobraEnEleventa: cobraEnEleventa,
                VerCostosYGanancia: verCostosYGanancia);
        }

        // 9. Al día y cuadrada.
        var llegada = recibidoUtc is { } rOk
            ? $"Lo último llegó {FormatearCuando(rOk, ahoraUtc)} ({FormatearHace(ahoraUtc - rOk)})"
            : "Lo último llegó hace un momento";
        var cuadreOk = ultimoIgualUtc is { } uOk
            ? $"Cuadre: {FormatearCuando(uOk, ahoraUtc)}, igual a la tienda"
            : $"Cuadre: {FormatearCuando(EnUtc(ultimoCuadre.FechaUtc) ?? ahoraUtc, ahoraUtc)}, igual a la tienda";
        return new QueTanAlDiaDeSucursal(
            sucursal.Id, sucursal.Nombre, EstadoAlDia.AlDiaYCuadrada,
            $"{sucursal.Nombre} · {llegada} · {cuadreOk}",
            PuedeAbrirConsultas: true,
            RecibidoUtc: recibidoUtc, Hasta: hastaActual, Epoca: epocaActual,
            UltimoCuadreUtc: EnUtc(ultimoCuadre.FechaUtc), UltimoCuadreResultado: ultimoCuadre.Resultado,
            CortaEnEleventa: cortaEnEleventa, CobraEnEleventa: cobraEnEleventa,
            VerCostosYGanancia: verCostosYGanancia);
    }

    private sealed record RecibidoDeReplica(Guid Sucursal, Guid Epoca, long Hasta, DateTime? RecibidoUtc);

    private static async Task<RecibidoDeReplica> LeerRecibidoAsync(SqliteConnection conexion, CancellationToken ct)
    {
        await using var cmd = conexion.CreateCommand();
        cmd.CommandText = $"SELECT \"Sucursal\", \"Epoca\", \"Hasta\", \"RecibidoUtc\" FROM \"{ReplicasDelCentral.TablaRecibido}\" WHERE \"Id\" = 1";
        await using var lector = await cmd.ExecuteReaderAsync(ct);
        if (!await lector.ReadAsync(ct))
            throw new InvalidOperationException("La réplica no tiene fila en __Recibido.");

        var sucursal = Guid.TryParse(lector.GetString(0), out var s) ? s : throw new InvalidOperationException("Sucursal inválida en __Recibido.");
        var epoca = Guid.TryParse(lector.GetString(1), out var e) ? e : throw new InvalidOperationException("Época inválida en __Recibido.");
        var hasta = lector.GetInt64(2);
        DateTime? recibidoUtc = null;
        if (!lector.IsDBNull(3))
        {
            var texto = lector.GetString(3);
            if (DateTime.TryParse(texto, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var parsed))
                recibidoUtc = parsed;
        }
        return new RecibidoDeReplica(sucursal, epoca, hasta, recibidoUtc);
    }

    private static List<string> ObtenerNombresDistintos(CuadreDeSucursal cuadre)
    {
        var nombres = new List<string>();
        foreach (var tabla in CuadreDelCentral.TablasDistintas(cuadre))
            nombres.Add(tabla.Tabla);
        if (nombres.Count == 0 && cuadre.Dias is { Length: > 2 })
        {
            foreach (var dia in CuadreDelCentral.DiasDistintos(cuadre.Dias))
                foreach (var partida in dia.Partidas)
                    if (!nombres.Contains(partida, StringComparer.Ordinal))
                        nombres.Add(partida);
        }
        return nombres;
    }

    private static string UnirNombres(IReadOnlyList<string> nombres) => nombres.Count switch
    {
        0 => "",
        1 => nombres[0],
        2 => $"{nombres[0]} y {nombres[1]}",
        3 => $"{nombres[0]}, {nombres[1]} y {nombres[2]}",
        _ => $"{nombres[0]}, {nombres[1]}, {nombres[2]} y {nombres.Count - 3} más",
    };

    /// <summary>Formatea una fecha UTC en hora de la tienda relativa a <paramref name="ahoraUtc"/> («hoy 10:39», «ayer 19:40», «12/12/2026 09:05»).</summary>
    public static string FormatearCuando(DateTime fechaUtc, DateTime ahoraUtc)
    {
        var local = HoraMexico.ALocal(DateTime.SpecifyKind(fechaUtc, DateTimeKind.Utc));
        var hoy = HoraMexico.ALocal(DateTime.SpecifyKind(ahoraUtc, DateTimeKind.Utc)).Date;
        var hora = local.ToString("HH:mm", EsMx);
        if (local.Date == hoy)
            return $"hoy {hora}";
        if (local.Date == hoy.AddDays(-1))
            return $"ayer {hora}";
        return local.ToString("dd/MM/yyyy HH:mm", EsMx);
    }

    /// <summary>Formatea un lapso en español corto («hace 3 min», «hace 2 h 24 min», «hace 2 d»).</summary>
    public static string FormatearHace(TimeSpan lapso)
    {
        if (lapso < TimeSpan.FromMinutes(1))
            return "hace menos de 1 min";
        if (lapso < TimeSpan.FromHours(1))
            return $"hace {(int)lapso.TotalMinutes} min";
        if (lapso < TimeSpan.FromDays(1))
        {
            var horas = (int)lapso.TotalHours;
            var minutos = lapso.Minutes;
            return minutos == 0 ? $"hace {horas} h" : $"hace {horas} h {minutos} min";
        }
        var dias = (int)lapso.TotalDays;
        var restoHoras = lapso.Hours;
        return restoHoras == 0 ? $"hace {dias} d" : $"hace {dias} d {restoHoras} h";
    }

    private static DateTime? EnUtc(DateTime? fecha) =>
        fecha is { } f ? DateTime.SpecifyKind(f, DateTimeKind.Utc) : null;
}
