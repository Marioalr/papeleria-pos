using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using PapeleriaPos.Datos;
using PapeleriaPos.Datos.Central;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Catalogo;
using PapeleriaPos.Nucleo.Central;
using PapeleriaPos.Nucleo.Clientes;
using PapeleriaPos.Nucleo.Control;
using PapeleriaPos.Nucleo.Turnos;
using PapeleriaPos.Nucleo.Ventas;
using static PapeleriaPos.Pruebas.Datos.TiendaDeReportes;

namespace PapeleriaPos.Pruebas.Datos;

/// <summary>
/// El día cuadra como negocio (docs/propuestas/central-cuadre.md, paso 6d): el central arma sobre la réplica el mismo corte del día que
/// ve la tienda, con la hora y el «piloto» que ella dice, y compara sus partidas; una que no coincide se dice con su día y su nombre,
/// nunca con su importe (ni en la respuesta, ni en central.db, ni en el registro, ni en el aviso); solo se compara con la misma versión
/// del programa; su aviso se pone con las filas iguales y solo lo quita un cuadre que sí comparó el día. La tienda es la de los
/// reportes, con una semana inventada que tiene de todo, subida al central con lotes de verdad.
/// </summary>
public sealed class CuadreDelDiaTests : IAsyncLifetime
{
    private const string Programa = "1.0.0-prueba";

    /// <summary>Un importe que no se parece a nada más: la entrada de efectivo de hoy.</summary>
    private const long LaEntrada = 7_654_321;

    /// <summary>Lo que diría una tienda cuya cuenta sale distinta.</summary>
    private const long OtraCuenta = 987_654_321;

    /// <summary>Hoy en la tienda: el miércoles 21 de octubre de 2026 a la 1:30 de la tarde.</summary>
    private static readonly DateTime Ahora = new(2026, 10, 21, 13, 30, 0);

    private static readonly DateOnly Hoy = DateOnly.FromDateTime(Ahora);
    private static readonly DateTime AhoraUtc = HoraMexico.AUtc(Ahora);

    private TiendaDeReportes _tienda = null!;
    private CentralDePrueba _central = null!;
    private CuadreDelCentral _cuadre = null!;
    private Turno _largo = null!;
    private Turno _deBeto = null!;
    private Venta _conTransferencia = null!;
    private string _ultimaRespuesta = "";

    private Guid Sucursal => _tienda.Matriz.Id;

    public async Task InitializeAsync()
    {
        _tienda = await CrearAsync(Ahora);
        _central = await CentralDePrueba.CrearAsync();
        _cuadre = _central.Cuadre(new OpcionesDelCuadre { Programa = Programa });
        await using (var db = _tienda.Contexto())
        {
            await IdentidadDeLaInstalacion.FijarAsync(db, Sucursal);
            await db.SaveChangesAsync();
            await _central.EnlazarAsync(Sucursal);
            await BandejaDelCentral.EncenderAsync(db);
            await BandejaDelCentral.EmpezarSubidaCompletaAsync(db);
        }
        await UnaSemanaConDeTodoAsync();
        await SubirAsync();
    }

    public async Task DisposeAsync()
    {
        await _tienda.DisposeAsync();
        await _central.DisposeAsync();
    }

    /// <summary>
    /// Lo que pasó en la tienda (todo inventado):
    /// <list type="bullet">
    /// <item>El domingo 18: Ana abre a las 9 y corta a las 18 (sobraron $5); un cuaderno por transferencia; Carmen cierra el día.</item>
    /// <item>Ayer, martes 20: Ana abre a las 16 y sigue abierta hoy (su turno pasa de la medianoche); tres plumas a las 18 y un
    /// cuaderno a las 23:50 que se cancela hoy a las 00:10.</item>
    /// <item>Hoy, Beto en la caja 2, de 8 a 10 (faltaron $20): una goma; un engargolado por transferencia, por verificar; dos plumas
    /// por transferencia, que el encargado rechazó.</item>
    /// <item>Hoy, Ana: dos cuadernos fiados a un cliente; una goma con impresiones; doce plumas al mayoreo con descuento y un artículo
    /// común, con tarjeta y efectivo; se devuelve un cuaderno fiado y una pluma de ayer; un engargolado se cobra y se cancela.</item>
    /// <item>Hoy, en la caja de Ana: una entrada de efectivo, tres salidas (dos con el mismo motivo escrito distinto) y una salida
    /// cancelada; el cliente abona en efectivo y por transferencia.</item>
    /// </list>
    /// </summary>
    private async Task UnaSemanaConDeTodoAsync()
    {
        var t = _tienda;
        var cliente = new ClienteRegistrado { Nombre = "Doña Rosa", SucursalId = t.Matriz.Id, LimiteCreditoCentavos = 1_000_000 };
        await using (var db = t.Contexto())
        {
            db.Add(cliente);
            await db.SaveChangesAsync();
        }
        var caja2 = await t.OtraCajaAsync();

        var delDomingo = await t.TurnoAsync(t.Ana, A(2026, 10, 18, 9), A(2026, 10, 18, 18), diferencia: 500);
        await t.VenderAsync(delDomingo, A(2026, 10, 18, 10), [(t.Cuaderno, 1)], cobros: new CobroSolicitado(FormaPago.Transferencia, 4000, "SPEI 1"));

        _largo = await t.TurnoAsync(t.Ana, A(2026, 10, 20, 16));
        var plumasDeAyer = await t.CobrarAsync(_largo, A(2026, 10, 20, 18), v => Agregar(v, t.Pluma, 3));
        var cuadernoDeLaNoche = await t.CobrarAsync(_largo, A(2026, 10, 20, 23, 50), v => Agregar(v, t.Cuaderno, 1));
        await t.CancelarAsync(cuadernoDeLaNoche, A(2026, 10, 21, 0, 10));

        _deBeto = await t.TurnoAsync(t.Beto, A(2026, 10, 21, 8), A(2026, 10, 21, 10), diferencia: -2000, caja: caja2);
        await t.VenderAsync(_deBeto, A(2026, 10, 21, 9, 10), [(t.Goma, 1)]);
        _conTransferencia = await t.VenderAsync(_deBeto, A(2026, 10, 21, 9, 20), [(t.Engargolado, 1)],
            cobros: new CobroSolicitado(FormaPago.Transferencia, 3500, "SPEI 2"));
        var rechazada = await t.VenderAsync(_deBeto, A(2026, 10, 21, 9, 40), [(t.Pluma, 2)], cobros: new CobroSolicitado(FormaPago.Transferencia, 2000, "SPEI 3"));

        var fiado = await t.CobrarAsync(_largo, A(2026, 10, 21, 9), v =>
        {
            v.ClienteId = cliente.Id;
            Agregar(v, t.Cuaderno, 2);
        }, new CobroSolicitado(FormaPago.Credito, 8000));
        await t.CobrarAsync(_largo, A(2026, 10, 21, 9, 30), v =>
        {
            Agregar(v, t.Goma, 1);
            v.FijarImpresiones(730, 210);
        });
        await t.CobrarAsync(_largo, A(2026, 10, 21, 10), v =>
        {
            var plumas = Agregar(v, t.Pluma, 12, new Precio { VarianteId = t.Pluma.Variante.Id, CantidadMinima = Cantidad.Piezas(12), PrecioCentavos = 800 });
            v.AplicarDescuentoSolicitado(plumas, 1000, null, "Cliente frecuente");
            v.AgregarArticuloComun("Recuerdo", 1550, Cantidad.Piezas(1));
        }, new CobroSolicitado(FormaPago.Tarjeta, 5000, "Aut 1"), new CobroSolicitado(FormaPago.Efectivo, 20000));
        await t.DevolverAsync(fiado, t.Cuaderno, 1, _largo, A(2026, 10, 21, 11));
        await t.DevolverAsync(plumasDeAyer, t.Pluma, 1, _largo, A(2026, 10, 21, 11, 30));
        var engargolado = await t.CobrarAsync(_largo, A(2026, 10, 21, 12), v => Agregar(v, t.Engargolado, 1));
        await t.CancelarAsync(engargolado, A(2026, 10, 21, 12, 5));

        await using (var db = t.Contexto())
        {
            MovimientoCaja Movimiento(TipoMovimientoCaja tipo, long monto, string motivo, DateTime fechaUtc) =>
                new() { TurnoId = _largo.Id, Tipo = tipo, MontoCentavos = monto, Motivo = motivo, UsuarioId = t.Ana.Id, FechaUtc = fechaUtc };
            var equivocada = Movimiento(TipoMovimientoCaja.Salida, 50_000, "Se tecleó de más", A(2026, 10, 21, 11, 50));
            equivocada.Cancelar(t.Carmen.Id, "No era", A(2026, 10, 21, 11, 55));
            db.MovimientosCaja.AddRange(
                Movimiento(TipoMovimientoCaja.Entrada, LaEntrada, "Cambio", A(2026, 10, 21, 9, 5)),
                Movimiento(TipoMovimientoCaja.Salida, 9_000, "Garrafón", A(2026, 10, 21, 10, 30)),
                Movimiento(TipoMovimientoCaja.Salida, 4_500, " garrafón ", A(2026, 10, 21, 11, 15)),
                Movimiento(TipoMovimientoCaja.Salida, 3_000, "Pasajes", A(2026, 10, 21, 11, 45)),
                equivocada);
            Abono DelCliente(FormaPago forma, long monto, Verificacion verificacion, DateTime fechaUtc) => new()
            {
                SucursalId = t.Matriz.Id, CajaId = t.Caja.Id, TurnoId = _largo.Id, ClienteId = cliente.Id, UsuarioId = t.Ana.Id, Tipo = TipoAbono.Abono,
                Forma = forma, MontoCentavos = monto, RecibidoCentavos = monto, Verificacion = verificacion, FechaUtc = fechaUtc,
            };
            db.Abonos.AddRange(
                DelCliente(FormaPago.Efectivo, 3_000, Verificacion.NoAplica, A(2026, 10, 21, 12, 30)),
                DelCliente(FormaPago.Transferencia, 1_500, Verificacion.PorVerificar, A(2026, 10, 21, 12, 40)));
            (await db.Cobros.SingleAsync(c => c.VentaId == _conTransferencia.Id)).Verificacion = Verificacion.PorVerificar;
            var noLlego = await db.Cobros.SingleAsync(c => c.VentaId == rechazada.Id);
            (noLlego.Verificacion, noLlego.VerificadoPorId, noLlego.VerificadoUtc) = (Verificacion.Rechazada, t.Carmen.Id, A(2026, 10, 21, 13));
            db.Bitacora.Add(new Bitacora
            {
                SucursalId = t.Matriz.Id, CajaId = t.Caja.Id, UsuarioId = t.Carmen.Id, Accion = AccionControlada.CorteDelDia, Detalle = "Cierre del día",
                Resultado = ResultadoBitacora.Hecho, FechaUtc = A(2026, 10, 18, 20),
            });
            await db.SaveChangesAsync();
        }
    }

    private async Task SubirAsync()
    {
        await using var db = _tienda.Contexto();
        Assert.True(await _central.SubirLoMarcadoAsync(db) > 0);
    }

    /// <summary>
    /// El resumen que mandaría la tienda: su lectura, con el corte de hoy y de los 7 días anteriores armado en esa misma lectura, con la
    /// hora que diga su reloj.
    /// </summary>
    private async Task<ResumenDelCuadre> ResumenAsync(DateTime? tomadoUtc = null, bool piloto = false, string programa = Programa, params string[] conTramos)
    {
        var tomado = tomadoUtc ?? AhoraUtc;
        await using var db = _tienda.Contexto();
        var lectura = await ResumenDeLaBase.DeLaTiendaAsync(db, conTramos, losDias: conTramos.Length > 0 ? null : (conexion, enLectura, sucursal) =>
            DiasDelCuadre.DeUnaLecturaAsync(conexion, enLectura, sucursal, new CorteQueSeCuadra(tomado, piloto)).GetAwaiter().GetResult());
        Assert.NotNull(lectura);
        return new ResumenDelCuadre(ContratoDelCuadre.Cuadre, lectura.Sucursal, lectura.Epoca, lectura.Estructura, programa, lectura.Hasta, tomado, piloto,
            lectura.Tablas, lectura.Dias, conTramos.Length == 0 ? null : lectura.Tramos);
    }

    /// <summary>El mismo resumen con una partida de un día cambiada (o quitada): una tienda cuya cuenta de ese día sale distinta.</summary>
    private static ResumenDelCuadre Con(ResumenDelCuadre resumen, DateOnly fecha, string partida, long? numero) => resumen with
    {
        Dias = resumen.Dias!.Select(d =>
        {
            if (d.Fecha != fecha)
                return d;
            var partidas = new Dictionary<string, long>(d.Partidas);
            if (numero is { } n)
                partidas[partida] = n;
            else
                Assert.True(partidas.Remove(partida));
            return d with { Partidas = partidas };
        }).ToList(),
    };

    /// <summary>Lo que el central contesta, como lo lee la tienda: pasado por el JSON del contrato (que queda en <see cref="_ultimaRespuesta"/>).</summary>
    private async Task<RespuestaDelCuadre> CuadrarAsync(ResumenDelCuadre resumen)
    {
        var recepcion = await _cuadre.RecibirAsync(Sucursal, ContratoDelCuadre.Comprimir(resumen));
        Assert.True(recepcion.Http == 200, $"{recepcion.Http}: {(recepcion.Respuesta as ErrorDelCentral)?.Motivo}");
        _ultimaRespuesta = JsonSerializer.Serialize(Assert.IsType<RespuestaDelCuadre>(recepcion.Respuesta), ContratoDelCuadre.Json);
        return JsonSerializer.Deserialize<RespuestaDelCuadre>(_ultimaRespuesta, ContratoDelCuadre.Json)!;
    }

    private async Task AlterarLaReplicaAsync(string sql)
    {
        await using var replica = await _central.Replicas.AbrirAsync(Sucursal, CancellationToken.None);
        await using var alterar = replica.CreateCommand();
        alterar.CommandText = sql;
        Assert.True(await alterar.ExecuteNonQueryAsync() > 0);
    }

    private async Task<CuadreDeSucursal> UltimoGuardadoAsync()
    {
        await using var db = _central.Base();
        return await db.Cuadres.AsNoTracking().OrderByDescending(c => c.Id).FirstAsync();
    }

    /// <summary>Los avisos del día que siguen sin resolver.</summary>
    private async Task<List<AvisoDelCentral>> AvisosDelDiaAsync()
    {
        await using var db = _central.Base();
        return await db.Avisos.AsNoTracking().Where(a => a.Motivo == MotivosDeAviso.CuadreDia && a.ResueltoUtc == null).OrderBy(a => a.Id).ToListAsync();
    }

    private async Task<EstadoDelCuadre> EstadoAsync() => (await _cuadre.EstadoAsync()).Single(e => e.Sucursal == Sucursal);

    /// <summary>Todo lo que hay en central.db, valor por valor, como texto.</summary>
    private async Task<string> TodoLoDelCentralAsync()
    {
        await using var conexion = new SqliteConnection($"Data Source={Path.Combine(_central.Carpeta, CentralDbContext.Archivo)};Pooling=False");
        await conexion.OpenAsync();
        var tablas = new List<string>();
        await using (var cuales = conexion.CreateCommand())
        {
            cuales.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table' AND name NOT LIKE 'sqlite_%'";
            await using var lector = await cuales.ExecuteReaderAsync();
            while (await lector.ReadAsync())
                tablas.Add(lector.GetString(0));
        }
        var todo = new StringBuilder();
        foreach (var tabla in tablas)
        {
            await using var filas = conexion.CreateCommand();
            filas.CommandText = $"SELECT * FROM \"{tabla}\"";
            await using var lector = await filas.ExecuteReaderAsync();
            while (await lector.ReadAsync())
                for (var i = 0; i < lector.FieldCount; i++)
                    todo.Append(tabla).Append('.').Append(lector.GetName(i)).Append('=').Append(Convert.ToString(lector.GetValue(i), System.Globalization.CultureInfo.InvariantCulture)).Append('\n');
        }
        return todo.ToString();
    }

    /// <summary>Ni la respuesta, ni central.db, ni el registro del central traen ese texto.</summary>
    private async Task EnNingunLadoAsync(params string[] textos)
    {
        var central = await TodoLoDelCentralAsync();
        Assert.Contains("Cuadres.Resultado=", central);
        foreach (var texto in textos)
        {
            Assert.DoesNotContain(texto, _ultimaRespuesta);
            Assert.DoesNotContain(texto, central);
            Assert.All(_central.Registro.Textos, linea => Assert.DoesNotContain(texto, linea));
        }
    }

    [Fact]
    public async Task El_corte_sobre_la_replica_da_las_mismas_partidas_que_el_de_la_tienda_tambien_con_lo_dificil()
    {
        var resumen = await ResumenAsync();

        // No es una segunda cuenta: las partidas de hoy son las del corte que la tienda ve en su pantalla.
        var dias = resumen.Dias!;
        Assert.Equal(Enumerable.Range(0, 8).Select(i => Hoy.AddDays(-i)), dias.Select(d => d.Fecha));
        var hoy = dias[0].Partidas;
        Assert.Equal(PartidasDelCorte.De(await _tienda.CorteDelDiaAsync(Hoy)), hoy);
        Assert.Equal(PartidasDelCorte.De(await _tienda.CorteDelDiaAsync(Hoy.AddDays(-1))), dias[1].Partidas);
        // Y el día no está vacío: trae de todo.
        Assert.Equal((6L, 2L, 8000L, 5000L, 5500L, 2L, 1L, 2000L),
            (hoy["ventas.tickets"], hoy["turnos.cuantos"], hoy["cobros.fiado"], hoy["cobros.tarjeta"], hoy["cobros.transferencia"], hoy["cobros.porVerificar"],
                hoy["cobros.rechazadas"], hoy["cobros.rechazadasImporte"]));
        Assert.Equal((LaEntrada, 3L, 16_500L, 2L, 2L, 2L, 4_500L, 730L, 0L),
            (hoy["movimientos.entradas"], hoy["movimientos.salidas"], hoy["movimientos.salidasImporte"], hoy["devoluciones.cuantas"],
                hoy["cancelaciones.cuantas"], hoy["abonos.cuantos"], hoy["abonos.importe"], hoy["impresiones.importe"], hoy["dia.cerrado"]));
        Assert.Equal((-2000L, 48_000L, 1L), (hoy[$"turnos.{_deBeto.Id:D}.diferencia"], hoy[$"turnos.{_deBeto.Id:D}.contado"], hoy[$"turnos.{_deBeto.Id:D}.cerrado"]));
        // El turno de Ana sigue abierto: lo esperado es el de ahora, y no tiene contado.
        Assert.True(hoy.ContainsKey($"turnos.{_largo.Id:D}.esperado"));
        Assert.False(hoy.ContainsKey($"turnos.{_largo.Id:D}.contado"));
        Assert.True(hoy["utilidad.costo"] > 0 && hoy["departamentos.cuantos"] >= 2 && hoy["departamentos.articuloComun"] > 0);
        // Ayer se vendió, y el domingo se cerró el día.
        Assert.Equal((1L, 1L), (dias[1].Partidas["ventas.tickets"], dias[3].Partidas["dia.cerrado"]));

        var respuesta = await CuadrarAsync(resumen);

        Assert.Equal((ResultadoDelCuadre.Cuadra, (int?)8), (respuesta.Resultado, respuesta.DiasComparados));
        Assert.Empty(respuesta.Dias);
        Assert.Empty(respuesta.Distintas);
        var guardado = await UltimoGuardadoAsync();
        Assert.Equal(("cuadra", (int?)8, "[]"), (guardado.Resultado, guardado.DiasComparados, guardado.Dias));
        var estado = await EstadoAsync();
        Assert.Equal((false, false, (DateTime?)null, false), (estado.ConDiaDistinto, estado.DiaSinCompararDeMas, estado.DiaSinCompararDesdeUtc, estado.Falla));
        Assert.Empty(estado.DiasDistintos);
        Assert.Empty(await AvisosDelDiaAsync());
        // El registro dice que se comparó, sin un importe.
        Assert.Contains(_central.Registro.Textos, linea => linea.Contains("8 comparados, todos coinciden", StringComparison.Ordinal));
        await EnNingunLadoAsync(LaEntrada.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public async Task El_central_arma_el_corte_con_la_hora_y_el_piloto_que_dice_la_tienda_no_con_los_suyos()
    {
        // Con el reloj de la tienda bien, tres días adelantado, un día atrasado, justo en la medianoche y un minuto antes; cortando en
        // el POS o en eleventa. Y con el reloj del central en otro mes. Siempre cuadra: el central repite la cuenta con lo que dice ella.
        (int Minutos, bool Piloto)[] casos = [(0, false), (0, true), (3 * 24 * 60, false), (-24 * 60, false), (-(13 * 60 + 30), false), (-(13 * 60 + 31), true)];
        foreach (var (minutos, piloto) in casos)
        {
            var respuesta = await CuadrarAsync(await ResumenAsync(AhoraUtc.AddMinutes(minutos), piloto));
            Assert.True((respuesta.Resultado, respuesta.DiasComparados) == (ResultadoDelCuadre.Cuadra, 8),
                $"A {minutos} minutos de la hora, piloto {piloto}: {respuesta.Resultado}, no coinciden {PartidasDelCorte.EnPalabras(respuesta.Dias)}.");
            _central.Reloj.Avanzar(TimeSpan.FromDays(40));
        }

        // Y sí es la hora de ella la que usa. La tienda arma su corte a una hora y dice otra, de mañana: para el central el turno
        // abierto de Ana ya es «de otro día» y no lleva lo esperado; la tienda sí lo mandó.
        var esperado = $"turnos.{_largo.Id:D}.esperado";
        var conOtraHora = await CuadrarAsync((await ResumenAsync()) with { TomadoUtc = AhoraUtc.AddDays(1) });
        Assert.Equal((ResultadoDelCuadre.Distinto, (int?)7), (conOtraHora.Resultado, conOtraHora.DiasComparados));
        var dia = Assert.Single(conOtraHora.Dias);
        Assert.Equal((Hoy, esperado), (dia.Fecha, Assert.Single(dia.Partidas)));

        // Lo mismo con el piloto: la tienda arma su corte como si cortara en el POS y dice que corta en eleventa.
        var conOtroPiloto = await CuadrarAsync((await ResumenAsync()) with { Piloto = true });
        dia = Assert.Single(conOtroPiloto.Dias);
        Assert.Equal((Hoy, esperado, (int?)8), (dia.Fecha, Assert.Single(dia.Partidas), conOtroPiloto.DiasComparados));
    }

    [Fact]
    public async Task Una_cuenta_distinta_se_dice_con_el_dia_y_el_nombre_de_la_partida_y_nunca_con_su_importe()
    {
        var bien = await ResumenAsync();
        Assert.Equal(LaEntrada, bien.Dias![0].Partidas["movimientos.entradas"]);

        // La tienda dice otra cuenta de las entradas de hoy. Las filas son las mismas: solo el día no coincide.
        var respuesta = await CuadrarAsync(Con(bien, Hoy, "movimientos.entradas", OtraCuenta));

        Assert.Equal((ResultadoDelCuadre.Distinto, (int?)8), (respuesta.Resultado, respuesta.DiasComparados));
        Assert.Empty(respuesta.Distintas);
        Assert.Empty(respuesta.Detalle);
        var dia = Assert.Single(respuesta.Dias);
        Assert.Equal((Hoy, "movimientos.entradas"), (dia.Fecha, Assert.Single(dia.Partidas)));

        // Queda guardado con el día y el nombre, y su aviso lo dice en palabras.
        var guardado = await UltimoGuardadoAsync();
        Assert.Equal(("distinto", "[]", (int?)8), (guardado.Resultado, guardado.Distintas, guardado.DiasComparados));
        var guardadoDia = Assert.Single(CuadreDelCentral.DiasDistintos(guardado.Dias));
        Assert.Equal((Hoy, "movimientos.entradas"), (guardadoDia.Fecha, Assert.Single(guardadoDia.Partidas)));
        var aviso = Assert.Single(await AvisosDelDiaAsync());
        Assert.Contains("2026-10-21 (entradas de efectivo)", aviso.Texto);
        Assert.Contains("«Matriz»", aviso.Texto);
        // No es la diferencia de las filas: ese aviso no se pone.
        await using (var db = _central.Base())
            Assert.False(await db.Avisos.AnyAsync(a => a.Motivo == MotivosDeAviso.CuadreDiferencia));
        var estado = await EstadoAsync();
        Assert.Equal((true, false, false, true), (estado.ConDiaDistinto, estado.ConDiferencia, estado.SinCuadrar, estado.Falla));
        var delEstado = Assert.Single(estado.DiasDistintos);
        Assert.Equal((Hoy, "movimientos.entradas"), (delEstado.Fecha, Assert.Single(delEstado.Partidas)));
        Assert.Contains(_central.Registro.Textos, linea => linea.Contains("no coinciden 2026-10-21 (entradas de efectivo)", StringComparison.Ordinal));
        // Ni lo que dijo la tienda ni lo que salió en el central están en ningún lado.
        string[] importes = [OtraCuenta.ToString(System.Globalization.CultureInfo.InvariantCulture), LaEntrada.ToString(System.Globalization.CultureInfo.InvariantCulture)];
        await EnNingunLadoAsync(importes);
        Assert.DoesNotContain(importes[0], aviso.Texto);
        Assert.DoesNotContain(importes[1], aviso.Texto);

        // Otra vez igual: el mismo aviso, no otro.
        await CuadrarAsync(Con(bien, Hoy, "movimientos.entradas", OtraCuenta));
        Assert.Equal(2, Assert.Single(await AvisosDelDiaAsync()).Veces);

        // Una partida que a la tienda le falta, y otra de ayer con un nombre que este programa no conoce: el nombre que ella eligió
        // no se repite ni se guarda.
        var conInventada = Con(Con(bien, Hoy, "ventas.tickets", null), Hoy.AddDays(-1), "algo.que-invento-la-tienda", 5);
        respuesta = await CuadrarAsync(conInventada);
        Assert.Equal(new[] { (Hoy, "ventas.tickets"), (Hoy.AddDays(-1), PartidasDelCorte.Desconocida) }, respuesta.Dias.Select(d => (d.Fecha, Assert.Single(d.Partidas))));
        await EnNingunLadoAsync("invento", importes[1]);
        aviso = Assert.Single(await AvisosDelDiaAsync());
        Assert.Contains("2026-10-21 (los tickets); 2026-10-20 (una partida que este programa no conoce)", aviso.Texto);

        // Cuando el día vuelve a coincidir, el aviso se quita solo y el latido deja de fallar.
        respuesta = await CuadrarAsync(bien);
        Assert.Equal((ResultadoDelCuadre.Cuadra, (int?)8), (respuesta.Resultado, respuesta.DiasComparados));
        Assert.Empty(await AvisosDelDiaAsync());
        estado = await EstadoAsync();
        Assert.Equal((false, false), (estado.ConDiaDistinto, estado.Falla));
        Assert.Empty(estado.DiasDistintos);
    }

    [Fact]
    public async Task Con_las_filas_distintas_el_dia_no_pone_su_aviso_y_un_dia_que_no_se_comparo_no_lo_quita()
    {
        // La réplica cambia por fuera en una venta de hoy: no coinciden ni las filas ni el día, y lo que se dice es lo de las filas.
        var venta = _conTransferencia.Id.ToString().ToUpperInvariant();
        await AlterarLaReplicaAsync($"UPDATE \"Ventas\" SET \"TotalCentavos\" = \"TotalCentavos\" + 100 WHERE \"Id\" = '{venta}'");
        var respuesta = await CuadrarAsync(await ResumenAsync());
        Assert.Equal((ResultadoDelCuadre.Distinto, (int?)8), (respuesta.Resultado, respuesta.DiasComparados));
        Assert.Equal(["Ventas"], respuesta.Distintas);
        var dia = Assert.Single(respuesta.Dias);
        Assert.Equal(Hoy, dia.Fecha);
        Assert.Equal([$"turnos.{_deBeto.Id:D}.vendido", "ventas.vendido"], dia.Partidas);
        Assert.Empty(await AvisosDelDiaAsync());
        Assert.False((await EstadoAsync()).ConDiaDistinto);

        // La réplica vuelve a quedar igual: cuadran las filas y el día.
        await AlterarLaReplicaAsync($"UPDATE \"Ventas\" SET \"TotalCentavos\" = \"TotalCentavos\" - 100 WHERE \"Id\" = '{venta}'");
        Assert.Equal(ResultadoDelCuadre.Cuadra, (await CuadrarAsync(await ResumenAsync())).Resultado);

        // Con las filas iguales y la cuenta distinta, sí: su aviso.
        var bien = await ResumenAsync();
        var mal = Con(bien, Hoy, "cobros.tarjeta", OtraCuenta);
        Assert.Equal(ResultadoDelCuadre.Distinto, (await CuadrarAsync(mal)).Resultado);
        Assert.Single(await AvisosDelDiaAsync());

        // Un cuadre de otra versión del programa no compara el día: no dice que coincide, así que no quita el aviso.
        _central.Reloj.Avanzar(TimeSpan.FromHours(1));
        var desde = _central.Reloj.AhoraUtc;
        respuesta = await CuadrarAsync(bien with { Programa = "9.9.9" });
        Assert.Equal((ResultadoDelCuadre.Cuadra, (int?)null), (respuesta.Resultado, respuesta.DiasComparados));
        Assert.Empty(respuesta.Dias);
        Assert.Single(await AvisosDelDiaAsync());
        var estado = await EstadoAsync();
        Assert.Equal((true, (DateTime?)desde, true), (estado.ConDiaDistinto, estado.DiaSinCompararDesdeUtc, estado.Falla));
        // Lo que se dice del día sigue siendo lo del último cuadre que lo comparó.
        Assert.Equal("cobros.tarjeta", Assert.Single(Assert.Single(estado.DiasDistintos).Partidas));

        // Tampoco uno que llega sin días (una petición con tramos): ese no dice nada del día.
        await CuadrarAsync(await ResumenAsync(conTramos: "Marcas"));
        Assert.Null((await UltimoGuardadoAsync()).DiasComparados);
        Assert.Single(await AvisosDelDiaAsync());

        // Lo quita el primero que sí lo compara y coincide.
        respuesta = await CuadrarAsync(bien);
        Assert.Equal((ResultadoDelCuadre.Cuadra, (int?)8), (respuesta.Resultado, respuesta.DiasComparados));
        Assert.Empty(await AvisosDelDiaAsync());
        estado = await EstadoAsync();
        Assert.Equal((false, (DateTime?)null, false), (estado.ConDiaDistinto, estado.DiaSinCompararDesdeUtc, estado.Falla));
    }

    [Fact]
    public async Task Con_otra_version_del_programa_el_dia_queda_sin_comparar_y_a_los_siete_dias_falla_el_latido()
    {
        // La tienda tiene otra versión y además su cuenta sale distinta: no se compara, así que no es una diferencia.
        var bien = await ResumenAsync();
        var deOtraVersion = Con(bien, Hoy, "cobros.efectivo", OtraCuenta) with { Programa = "9.9.9" };
        var desde = _central.Reloj.AhoraUtc;
        var respuesta = await CuadrarAsync(deOtraVersion);

        Assert.Equal((ResultadoDelCuadre.Cuadra, (int?)null), (respuesta.Resultado, respuesta.DiasComparados));
        Assert.Empty(respuesta.Dias);
        var guardado = await UltimoGuardadoAsync();
        Assert.Equal(("cuadra", (int?)0, (string?)null), (guardado.Resultado, guardado.DiasComparados, guardado.Dias));
        Assert.Empty(await AvisosDelDiaAsync());
        var estado = await EstadoAsync();
        Assert.Equal((false, (DateTime?)desde, false, false), (estado.ConDiaDistinto, estado.DiaSinCompararDesdeUtc, estado.DiaSinCompararDeMas, estado.Falla));
        Assert.Equal(DateTimeKind.Utc, estado.DiaSinCompararDesdeUtc!.Value.Kind);
        Assert.Contains(_central.Registro.Textos, linea => linea.Contains("Días: sin comparar", StringComparison.Ordinal));
        await EnNingunLadoAsync(OtraCuenta.ToString(System.Globalization.CultureInfo.InvariantCulture));

        // Siguen llegando así, y uno con los días vacíos (la tienda no pudo armar su corte): cuenta igual, desde el primero. A los 7
        // días justos todavía no falla; pasados, sí.
        _central.Reloj.Avanzar(TimeSpan.FromDays(3));
        await CuadrarAsync(bien with { Dias = [] });
        Assert.Equal(0, (await UltimoGuardadoAsync()).DiasComparados);
        _central.Reloj.Avanzar(TimeSpan.FromDays(4));
        await CuadrarAsync(deOtraVersion);
        estado = await EstadoAsync();
        Assert.Equal(((DateTime?)desde, false, false), (estado.DiaSinCompararDesdeUtc, estado.DiaSinCompararDeMas, estado.Falla));
        _central.Reloj.Avanzar(TimeSpan.FromMinutes(1));
        await CuadrarAsync(deOtraVersion);
        estado = await EstadoAsync();
        Assert.Equal(((DateTime?)desde, true, true, false, false), (estado.DiaSinCompararDesdeUtc, estado.DiaSinCompararDeMas, estado.Falla, estado.SinCuadrar,
            estado.VersionesDeMas));
        Assert.Empty(estado.SinCompararDeMas);

        // Con la misma versión se compara, y deja de fallar.
        respuesta = await CuadrarAsync(bien);
        Assert.Equal((ResultadoDelCuadre.Cuadra, (int?)8), (respuesta.Resultado, respuesta.DiasComparados));
        estado = await EstadoAsync();
        Assert.Equal(((DateTime?)null, false, false), (estado.DiaSinCompararDesdeUtc, estado.DiaSinCompararDeMas, estado.Falla));

        // Una tienda que todavía no manda sus días (un programa de antes) no cuenta para ese plazo: no dice nada del día.
        _central.Reloj.Avanzar(TimeSpan.FromDays(1));
        await CuadrarAsync(bien with { Dias = null });
        Assert.Null((await UltimoGuardadoAsync()).DiasComparados);
        _central.Reloj.Avanzar(TimeSpan.FromDays(8));
        await CuadrarAsync(bien with { Dias = null });
        estado = await EstadoAsync();
        Assert.Equal(((DateTime?)null, false, false), (estado.DiaSinCompararDesdeUtc, estado.DiaSinCompararDeMas, estado.Falla));
    }

    [Fact]
    public async Task Solo_se_comparan_los_dias_que_arman_los_dos_lados()
    {
        var bien = await ResumenAsync();

        // La tienda manda tres días: se comparan esos tres.
        var respuesta = await CuadrarAsync(bien with { Dias = bien.Dias!.Take(3).ToList() });
        Assert.Equal((ResultadoDelCuadre.Cuadra, (int?)3), (respuesta.Resultado, respuesta.DiasComparados));

        // Un día que el central no arma (de hace un mes, con una cuenta cualquiera) no se compara ni cuenta; los demás, sí.
        var deHaceUnMes = new DiaDelCuadre(Hoy.AddDays(-30), new Dictionary<string, long> { ["ventas.tickets"] = OtraCuenta });
        respuesta = await CuadrarAsync(bien with { Dias = [deHaceUnMes, bien.Dias![0]] });
        Assert.Equal((ResultadoDelCuadre.Cuadra, (int?)1), (respuesta.Resultado, respuesta.DiasComparados));
        Assert.Empty(respuesta.Dias);

        // Si solo manda ese, el día queda sin comparar: no es una diferencia.
        respuesta = await CuadrarAsync(bien with { Dias = [deHaceUnMes] });
        Assert.Equal((ResultadoDelCuadre.Cuadra, (int?)null), (respuesta.Resultado, respuesta.DiasComparados));
        Assert.Equal(0, (await UltimoGuardadoAsync()).DiasComparados);
        Assert.Empty(await AvisosDelDiaAsync());
        await EnNingunLadoAsync(OtraCuenta.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public async Task Un_dia_que_no_cabe_en_el_contrato_no_se_manda_ni_se_compara_y_los_demas_si()
    {
        // Más de cien turnos en un día: sus partidas pasan de las que el contrato deja mandar por día. Si se mandaran, el central
        // rechazaría el resumen entero y tampoco se compararían las filas.
        var elViernes = new DateOnly(2026, 10, 16);
        for (var i = 0; i < 170; i++)
            await _tienda.TurnoAsync(_tienda.Ana, A(2026, 10, 16, 8).AddMinutes(5 * i), A(2026, 10, 16, 8).AddMinutes(5 * i + 4), diferencia: 0);
        await SubirAsync();
        Assert.True(PartidasDelCorte.De(await _tienda.CorteDelDiaAsync(elViernes)).Count > ContratoDelCuadre.PartidasMaximas);

        var resumen = await ResumenAsync();

        Assert.Equal(Enumerable.Range(0, 8).Select(i => Hoy.AddDays(-i)).Where(d => d != elViernes), resumen.Dias!.Select(d => d.Fecha));
        var respuesta = await CuadrarAsync(resumen);
        Assert.Equal((ResultadoDelCuadre.Cuadra, (int?)7), (respuesta.Resultado, respuesta.DiasComparados));
        Assert.Empty(respuesta.Dias);
        Assert.Empty(respuesta.SinComparar);
    }

    [Fact]
    public async Task Si_el_corte_no_se_puede_armar_sobre_la_replica_el_dia_queda_sin_comparar_y_las_filas_si_se_comparan()
    {
        // En la réplica, la hora de cierre de los turnos deja de ser una hora: el resumen de las filas la lee como texto (y no
        // coincide), pero el corte no se puede armar con eso.
        await AlterarLaReplicaAsync("UPDATE \"Turnos\" SET \"CerradoUtc\" = 'no-es-una-hora' WHERE \"CerradoUtc\" IS NOT NULL");

        var respuesta = await CuadrarAsync(await ResumenAsync());

        // El cuadre no falla: contesta lo de las filas, y del día, que no se comparó.
        Assert.Equal((ResultadoDelCuadre.Distinto, (int?)null), (respuesta.Resultado, respuesta.DiasComparados));
        Assert.Equal(["Turnos"], respuesta.Distintas);
        Assert.Empty(respuesta.Dias);
        Assert.Equal(0, (await UltimoGuardadoAsync()).DiasComparados);
        Assert.Empty(await AvisosDelDiaAsync());
        // Queda en el registro como un error, con la clase de la falla y sin su mensaje, que puede traer un valor de la base.
        var linea = Assert.Single(_central.Registro.Lineas, l => l.Texto.Contains("El corte del día no se pudo armar", StringComparison.Ordinal));
        Assert.Equal(LogLevel.Error, linea.Nivel);
        Assert.Null(linea.Error);
        await EnNingunLadoAsync("no-es-una-hora");
    }

    /// <summary>
    /// Lo que el corte lee de la base, columna por columna, mientras se arman los 8 días: lo dice SQLite mismo al preparar cada
    /// consulta (su autorizador), no un texto que haya que interpretar. Una tabla de la que solo se cuentan filas sale con la columna vacía.
    /// </summary>
    private async Task<SortedSet<(string Tabla, string Columna)>> LoQueLeeElCorteAsync(bool piloto)
    {
        const int Leer = 20; // SQLITE_READ
        var leido = new SortedSet<(string, string)>();
        await using var db = _tienda.Contexto();
        var lectura = await ResumenDeLaBase.DeLaTiendaAsync(db, losDias: (conexion, enLectura, sucursal) =>
        {
            SQLitePCL.strdelegate_authorizer anotar = (_, accion, tabla, columna, _, _) =>
            {
                if (accion == Leer)
                    leido.Add((tabla ?? "", columna ?? ""));
                return SQLitePCL.raw.SQLITE_OK;
            };
            SQLitePCL.raw.sqlite3_set_authorizer(conexion.Handle, anotar, null);
            try
            {
                return DiasDelCuadre.DeUnaLecturaAsync(conexion, enLectura, sucursal, new CorteQueSeCuadra(AhoraUtc, piloto)).GetAwaiter().GetResult();
            }
            finally
            {
                SQLitePCL.raw.sqlite3_set_authorizer(conexion.Handle, (SQLitePCL.strdelegate_authorizer?)null, null);
            }
        });
        Assert.Equal(8, lectura!.Dias!.Count);
        return leido;
    }

    /// <summary>
    /// Lo que el corte lee y no sube: columnas que llegan con la fila entera y que ninguna partida usa. Cada una con su razón; la
    /// prueba de abajo deja fijo que no hay más y que, con un valor en la tienda que la réplica no tiene, el día coincide igual.
    /// </summary>
    private static readonly SortedDictionary<string, string> LeidoQueNoSube = new(StringComparer.Ordinal)
    {
        ["Cajas.LlaveHuella"] = "Llega con la fila de la caja: el corte solo usa su nombre.",
        ["Usuarios.BloqueadoHastaUtc"] = "Llega con la fila del usuario: el corte solo usa su nombre.",
        ["Usuarios.IntentosFallidos"] = "Llega con la fila del usuario: el corte solo usa su nombre.",
        ["Usuarios.PinHash"] = "Llega con la fila del usuario: el corte solo usa su nombre.",
    };

    /// <summary>Los valores distintos de una columna, como los guarda SQLite.</summary>
    private static async Task<string> ValoresAsync(SqliteConnection conexion, string tablaYColumna)
    {
        var (tabla, columna) = (tablaYColumna.Split('.')[0], tablaYColumna.Split('.')[1]);
        await using var leer = conexion.CreateCommand();
        leer.CommandText = $"SELECT COALESCE(group_concat(valor, ' '), '') FROM (SELECT DISTINCT quote(\"{columna}\") AS valor FROM \"{tabla}\" ORDER BY 1)";
        return (string)(await leer.ExecuteScalarAsync())!;
    }

    /// <summary>
    /// «Que suban todas las tablas que lee el corte» (docs/propuestas/central-cuadre.md, «El día cuadra como negocio»), fijo: el central
    /// arma el corte sobre la réplica, y lo que no sube no está en ella. Si el corte empieza a leer una tabla o una columna que no sube,
    /// esta prueba lo dice antes de que el día deje de coincidir en una tienda de verdad.
    /// </summary>
    [Fact]
    public async Task Todo_lo_que_el_corte_lee_sube_al_central_y_lo_poco_que_no_sube_no_cambia_ninguna_partida()
    {
        // Con el rastreo de copias encendido el corte lee también lo de las impresoras. Y lo que no sube lleva un valor en la tienda.
        await using (var db = _tienda.Contexto())
        {
            await db.Database.ExecuteSqlRawAsync("""
                UPDATE "Usuarios" SET "PinHash" = 'no-sube', "IntentosFallidos" = 3, "BloqueadoHastaUtc" = '2026-10-21 21:00:00';
                UPDATE "Cajas" SET "LlaveHuella" = 'no-sube-' || "Id";
                """);
            var configuracion = await db.ConfiguracionesSucursal.SingleOrDefaultAsync(c => c.SucursalId == Sucursal);
            if (configuracion is null)
                db.ConfiguracionesSucursal.Add(configuracion = new() { SucursalId = Sucursal });
            configuracion.RastreoDeCopias = true;
            await db.SaveChangesAsync();
        }
        await SubirAsync();

        var leido = await LoQueLeeElCorteAsync(piloto: false);
        leido.UnionWith(await LoQueLeeElCorteAsync(piloto: true));

        // El testigo sirve: ve lo que el corte lee de verdad, también lo que solo lee con devoluciones o con el rastreo de copias.
        var tablas = leido.Select(l => l.Tabla).ToHashSet(StringComparer.Ordinal);
        Assert.Superset(new HashSet<string>(StringComparer.Ordinal)
        {
            "Abonos", "Bitacora", "Cajas", "Cobros", "ConfiguracionesSucursal", "Cortes", "Departamentos", "Devoluciones", "DevolucionesLineas",
            "LecturasImpresora", "MovimientosCaja", "Turnos", "Usuarios", "Variantes", "Ventas", "VentasLineas",
        }, tablas);
        Assert.Contains(("Ventas", "TotalCentavos"), leido);

        var suben = ResumenDeLaBase.Tablas.ToDictionary(t => t.Nombre, t => t.Columnas.ToHashSet(StringComparer.Ordinal), StringComparer.Ordinal);
        var tablasQueNoSuben = tablas.Where(t => !suben.ContainsKey(t)).Order(StringComparer.Ordinal).ToList();
        Assert.True(tablasQueNoSuben.Count == 0,
            $"El corte del día lee tablas que no suben al central: {string.Join(", ", tablasQueNoSuben)}. El central arma el corte sobre la réplica, "
            + "que no las tiene, y el día dejaría de coincidir: o suben (LoQueSubeAlCentral), o lo que sale de ellas no es una partida "
            + "(PartidasDelCorte.Excluidos) y se anota en esta prueba con su razón.");
        var columnasQueNoSuben = leido.Where(l => l.Columna.Length > 0 && !suben[l.Tabla].Contains(l.Columna)).Select(l => $"{l.Tabla}.{l.Columna}").ToList();
        Assert.True(LeidoQueNoSube.Keys.SequenceEqual(columnasQueNoSuben),
            $"El corte del día lee columnas que no suben al central: {string.Join(", ", columnasQueNoSuben)}; las que se sabe que no cambian ninguna "
            + $"partida son {string.Join(", ", LeidoQueNoSube.Keys)}. Una nueva: o sube (LoQueSubeAlCentral), o se anota aquí con su razón; una que "
            + "sobra se quita de la lista.");

        // Y esas no cambian nada: en la tienda tienen un valor que la réplica no tiene, y los 8 días coinciden, cortando aquí o en eleventa.
        await using (var replica = await _central.Replicas.AbrirAsync(Sucursal, CancellationToken.None))
        await using (var db = _tienda.Contexto())
        {
            await db.Database.OpenConnectionAsync();
            foreach (var columna in LeidoQueNoSube.Keys)
                Assert.NotEqual(await ValoresAsync((SqliteConnection)db.Database.GetDbConnection(), columna), await ValoresAsync(replica, columna));
        }
        foreach (var piloto in new[] { false, true })
        {
            var respuesta = await CuadrarAsync(await ResumenAsync(piloto: piloto));
            Assert.Equal((ResultadoDelCuadre.Cuadra, (int?)8), (respuesta.Resultado, respuesta.DiasComparados));
            Assert.Empty(respuesta.Dias);
        }
    }

    [Fact]
    public async Task Cuadrar_el_dia_no_escribe_en_la_replica()
    {
        // Lo que cuenta SQLite de los cambios que otros han guardado en esa base, visto desde una conexión que se queda abierta.
        await using var testigo = await _central.Replicas.AbrirAsync(Sucursal, CancellationToken.None);
        async Task<long> CambiosAsync()
        {
            await using var leer = testigo.CreateCommand();
            leer.CommandText = "PRAGMA data_version";
            return (long)(await leer.ExecuteScalarAsync())!;
        }
        var antes = await CambiosAsync();

        Assert.Equal(ResultadoDelCuadre.Cuadra, (await CuadrarAsync(await ResumenAsync())).Resultado);
        Assert.Equal(ResultadoDelCuadre.Distinto, (await CuadrarAsync(Con(await ResumenAsync(), Hoy, "cobros.efectivo", OtraCuenta))).Resultado);
        Assert.Equal(antes, await CambiosAsync());

        // Y sí cambia cuando llega un lote: el testigo sirve.
        await using (var db = _tienda.Contexto())
            await db.Database.ExecuteSqlRawAsync("UPDATE \"Departamentos\" SET \"Nombre\" = 'Escritura fina' WHERE \"Nombre\" = 'Escritura'");
        await SubirAsync();
        Assert.NotEqual(antes, await CambiosAsync());
    }
}
