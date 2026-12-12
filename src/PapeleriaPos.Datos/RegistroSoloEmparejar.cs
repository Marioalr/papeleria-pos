using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Datos.Documentos;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Catalogo;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Control;
using PapeleriaPos.Nucleo.Inventario;

namespace PapeleriaPos.Datos;

/// <summary>
/// Inventario › «Solo emparejar» (pedido del dueño, temporal): lee varios XML de facturas viejas sin guardar nada y guarda solo
/// las ligas de cada proveedor (y un código de barras nuevo si la clave del proveedor es uno), para que las siguientes facturas
/// ya lleguen emparejadas. No mueve existencias, no toca costos ni últimos costos, no crea compras ni documentos, no sobrescribe
/// ligas que ya existen y nunca escribe en eleventa.
/// </summary>
public sealed class RegistroSoloEmparejar(PosDbContext db)
{
    private sealed class PendienteAcumulado(string clave, string? codigoProveedor, string descripcion, string? unidad, long? costoUnitarioCentavos)
    {
        public string Clave { get; } = clave;
        public string? CodigoProveedor { get; } = codigoProveedor;
        public string Descripcion { get; } = descripcion;
        public string? Unidad { get; } = unidad;
        public long? CostoUnitarioCentavos { get; } = costoUnitarioCentavos;
        public HashSet<int> Archivos { get; } = [];
    }

    private sealed class ProveedorAcumulado(Guid? id, string rfc, string nombre, bool esNuevo)
    {
        public Guid? ProveedorId { get; } = id;
        public string Rfc { get; } = rfc;
        public string Nombre { get; } = nombre;
        public bool EsNuevo { get; } = esNuevo;
        public HashSet<string> YaEmparejadas { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, PendienteAcumulado> Pendientes { get; } = new(StringComparer.Ordinal);
    }

    public async Task<LecturaSoloEmparejarDto> LeerAsync(SolicitudLeerSoloEmparejar s, CancellationToken ct = default)
    {
        await ExigirAsync(s.UsuarioId, s.SucursalId, ct);
        if (s.Archivos is not { Count: > 0 })
            return new LecturaSoloEmparejarDto([], []);

        var proveedores = await db.Proveedores.AsNoTracking().ToListAsync(ct);
        var compras = new RegistroCompras(db);
        var acumulados = new Dictionary<string, ProveedorAcumulado>(StringComparer.OrdinalIgnoreCase);
        var errores = new List<ErrorArchivoSoloEmparejarDto>();

        for (var i = 0; i < s.Archivos.Count; i++)
        {
            var archivo = s.Archivos[i];
            var nombre = Path.GetFileName((archivo.Nombre ?? "").Trim().Replace('\\', '/')) is { Length: > 0 } limpio ? limpio : "factura.xml";
            byte[] contenido;
            try
            {
                contenido = Convert.FromBase64String(archivo.ContenidoBase64 ?? "");
            }
            catch (FormatException)
            {
                errores.Add(new ErrorArchivoSoloEmparejarDto(nombre, "El archivo no llegó completo: vuelve a elegirlo."));
                continue;
            }
            if (contenido.AsSpan(0, Math.Min(contenido.Length, 1024)).IndexOf("%PDF"u8) >= 0)
            {
                errores.Add(new ErrorArchivoSoloEmparejarDto(nombre, RegistroFacturas.SoloElXml));
                continue;
            }
            DocumentoLeido leido;
            try
            {
                leido = LectorDocumentos.Leer(contenido);
            }
            catch (InvalidOperationException ex)
            {
                errores.Add(new ErrorArchivoSoloEmparejarDto(nombre, ex.Message));
                continue;
            }
            if (leido.Tipo != TipoDocumentoProveedor.Xml)
            {
                errores.Add(new ErrorArchivoSoloEmparejarDto(nombre, RegistroFacturas.SoloElXml));
                continue;
            }
            if (leido.RfcEmisor is not { } rfcRaw)
            {
                errores.Add(new ErrorArchivoSoloEmparejarDto(nombre, "La factura no dice el RFC de quien la emitió."));
                continue;
            }
            var mercancia = leido.Lineas.Where(l => !l.Servicio).ToList();
            if (mercancia.Count == 0)
            {
                errores.Add(new ErrorArchivoSoloEmparejarDto(nombre, "La factura no trae mercancía: todos sus conceptos son servicios."));
                continue;
            }

            var rfc = rfcRaw.Trim().ToUpperInvariant();
            if (!acumulados.TryGetValue(rfc, out var grupo))
            {
                var existente = BuscarProveedor(proveedores, rfc, leido.NombreEmisor);
                var nombreProveedor = existente?.Nombre ?? (string.IsNullOrWhiteSpace(leido.NombreEmisor) ? rfc : leido.NombreEmisor.Trim());
                grupo = new ProveedorAcumulado(existente?.Id, rfc, nombreProveedor, existente is null);
                acumulados[rfc] = grupo;
            }

            foreach (var l in mercancia)
            {
                var clave = LigaProveedor.ClaveDe(l.Codigo, l.Descripcion);
                if (await compras.ReconocerAsync(grupo.ProveedorId ?? Guid.Empty, l, ct) is not null)
                {
                    grupo.Pendientes.Remove(clave);
                    grupo.YaEmparejadas.Add(clave);
                    continue;
                }
                if (grupo.YaEmparejadas.Contains(clave))
                    continue;
                if (!grupo.Pendientes.TryGetValue(clave, out var pendiente))
                {
                    long? costo = l.Cantidad > 0 ? (long?)Math.Round(l.ImporteCentavos / l.Cantidad, MidpointRounding.AwayFromZero) : null;
                    pendiente = new PendienteAcumulado(clave, RegistroCompras.Limpio(l.Codigo), l.Descripcion, l.Unidad, costo);
                    grupo.Pendientes[clave] = pendiente;
                }
                pendiente.Archivos.Add(i);
            }
        }

        // Sugerencias («¿Es …?»), con el mismo criterio de parecido que al cargar una factura.
        List<(Guid Id, Guid PiezaId, string Nombre, IReadOnlyList<string> Palabras)>? catalogo = null;
        Dictionary<Guid, HashSet<Guid>>? delProveedor = null;
        if (acumulados.Values.Any(g => g.Pendientes.Count > 0))
        {
            var variantes = await db.Variantes.AsNoTracking()
                .Where(v => v.Activa && v.Producto!.Activo && v.Producto.Tipo == TipoProducto.Mercancia)
                .Include(v => v.Producto).ThenInclude(p => p!.Marca)
                .Include(v => v.Presentaciones)
                .AsSplitQuery()
                .ToListAsync(ct);
            catalogo = variantes
                .Select(v => (v.Id, PiezaId: v.Presentaciones.FirstOrDefault(p => p.EsBase)?.Id ?? Guid.Empty,
                    Nombre: RegistroCompras.Nombre(v), Palabras: NombresParecidos.Palabras($"{v.Producto!.Nombre} {v.Producto.Marca?.Nombre} {v.Descripcion}")))
                .Where(x => x.PiezaId != Guid.Empty)
                .ToList();
            var idsProveedores = acumulados.Values.Select(g => g.ProveedorId).OfType<Guid>().ToList();
            delProveedor = idsProveedores.Count == 0
                ? []
                : (await db.ProveedoresVariantes.AsNoTracking().Where(pv => idsProveedores.Contains(pv.ProveedorId))
                        .Select(pv => new { pv.ProveedorId, pv.VarianteId }).ToListAsync(ct))
                    .GroupBy(x => x.ProveedorId)
                    .ToDictionary(g => g.Key, g => g.Select(x => x.VarianteId).ToHashSet());
        }

        var resultado = acumulados.Values
            .OrderBy(g => g.Nombre, StringComparer.CurrentCultureIgnoreCase)
            .Select(g =>
            {
                var propias = g.ProveedorId is { } pid && delProveedor is not null && delProveedor.TryGetValue(pid, out var set) ? set : null;
                var pendientes = g.Pendientes.Values.Select(p =>
                {
                    (Guid Id, Guid PiezaId, string Nombre, double Puntaje) mejor = default;
                    if (catalogo is not null)
                    {
                        var palabras = NombresParecidos.Palabras(p.Descripcion);
                        var candidato = catalogo
                            .Select(c => (c.Id, c.PiezaId, c.Nombre,
                                Puntaje: NombresParecidos.Parecido(palabras, c.Palabras) + (propias?.Contains(c.Id) == true ? 0.05 : 0)))
                            .Where(x => x.Puntaje >= 0.6)
                            .OrderByDescending(x => x.Puntaje)
                            .FirstOrDefault();
                        mejor = candidato;
                    }
                    return new PendienteSoloEmparejarDto(p.Clave, p.CodigoProveedor, p.Descripcion, p.Unidad, p.Archivos.Count,
                        p.CostoUnitarioCentavos, mejor.Id == Guid.Empty ? null : mejor.Id, mejor.Id == Guid.Empty ? null : mejor.PiezaId,
                        mejor.Id == Guid.Empty ? null : mejor.Nombre);
                }).ToList();
                return new ProveedorSoloEmparejarDto(g.ProveedorId, g.Rfc, g.Nombre, g.EsNuevo, g.YaEmparejadas.ToList(), pendientes);
            })
            .ToList();

        return new LecturaSoloEmparejarDto(resultado, errores);
    }

    public async Task<ResultadoSoloEmparejarDto> GuardarAsync(SolicitudGuardarSoloEmparejar s, CancellationToken ct = default)
    {
        await ExigirAsync(s.UsuarioId, s.SucursalId, ct);
        if (s.Emparejados is not { Count: > 0 })
            return new ResultadoSoloEmparejarDto(0, 0, 0);

        await using var transaccion = await db.Database.BeginTransactionAsync(ct);
        try
        {
            var compras = new RegistroCompras(db);
            var control = new ServicioControl(db);
            var avisos = new List<string>();
            var guardados = 0;
            var codigosAgregados = 0;
            var proveedoresNuevos = 0;

            foreach (var grupo in s.Emparejados.GroupBy(e => e.RfcProveedor.Trim().ToUpperInvariant(), StringComparer.OrdinalIgnoreCase))
            {
                if (string.IsNullOrWhiteSpace(grupo.Key))
                    throw new ArgumentException("Falta el RFC del proveedor.");
                var proveedor = await RegistroFacturas.ProveedorAsync(db, s.SucursalId, s.CajaId, s.UsuarioId, grupo.Key,
                    grupo.Select(x => x.NombreProveedor).FirstOrDefault(n => !string.IsNullOrWhiteSpace(n)),
                    AccionControlada.ModificarRecepcionConFactura, avisos, ct);
                if (db.Entry(proveedor).State == EntityState.Added && db.Proveedores.Local.Contains(proveedor))
                    proveedoresNuevos++;

                // Evita duplicados en la misma corrida o sobrescribir una liga que ya existía.
                var ligadasDelProveedor = (await db.LigasProveedor.AsNoTracking()
                        .Where(l => l.ProveedorId == proveedor.Id)
                        .Select(l => l.Clave)
                        .ToListAsync(ct))
                    .ToHashSet(StringComparer.Ordinal);
                var enEsteProveedor = 0;

                foreach (var item in grupo)
                {
                    var clave = LigaProveedor.ClaveDe(item.CodigoProveedor, item.Descripcion);
                    if (!ligadasDelProveedor.Add(clave))
                        continue;
                    var presentacion = await compras.PresentacionAsync(item.VarianteId, item.PresentacionId, ct);
                    await compras.LigarAsync(proveedor.Id, clave, presentacion.Id, ct);
                    if (await RegistroCompras.CodigoNuevoAsync(db, s.SucursalId, item.CodigoProveedor, presentacion, "al emparejar facturas", ct))
                        codigosAgregados++;
                    enEsteProveedor++;
                    guardados++;
                }

                if (enEsteProveedor > 0)
                    control.Registrar(s.SucursalId, s.CajaId, s.UsuarioId, AccionControlada.ModificarRecepcionConFactura,
                        $"Solo emparejar (facturas viejas): {(enEsteProveedor == 1 ? "1 clave" : $"{enEsteProveedor} claves")} de «{proveedor.Nombre}»");
            }

            await db.SaveChangesAsync(ct);
            await transaccion.CommitAsync(ct);
            return new ResultadoSoloEmparejarDto(guardados, codigosAgregados, proveedoresNuevos);
        }
        catch
        {
            db.ChangeTracker.Clear();
            throw;
        }
    }

    private static Proveedor? BuscarProveedor(List<Proveedor> todos, string rfc, string? nombreEmisor)
    {
        if (todos.Where(p => string.Equals(p.Rfc, rfc, StringComparison.OrdinalIgnoreCase)).OrderByDescending(p => p.Activo).FirstOrDefault() is { } porRfc)
            return porRfc;
        var nombre = string.IsNullOrWhiteSpace(nombreEmisor) ? rfc : nombreEmisor.Trim();
        return todos.FirstOrDefault(p => p.Rfc is null && Texto.Normalizar(p.Nombre) == Texto.Normalizar(nombre));
    }

    /// <summary>Solo quien tiene «Recibir con factura: modificar lo que llegó» en «Puede».</summary>
    private async Task ExigirAsync(Guid usuarioId, Guid sucursalId, CancellationToken ct)
    {
        var control = new ServicioControl(db);
        if ((await control.EvaluarAsync(usuarioId, sucursalId, AccionControlada.ModificarRecepcionConFactura, ct: ct)).Nivel == NivelPermiso.Permitido)
            return;
        throw new PermisoRequerido(AccionControlada.ModificarRecepcionConFactura, NivelPermiso.NoPermitido,
            Permisos.QuienLoHace(AccionControlada.ModificarRecepcionConFactura,
                await control.QuienesPuedenAsync(sucursalId, AccionControlada.ModificarRecepcionConFactura, ct)));
    }
}
