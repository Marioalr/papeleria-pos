using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Impresiones.Contratos;
using PapeleriaPos.Impresiones.Datos;
using PapeleriaPos.Impresiones.Medicion;

namespace PapeleriaPos.Impresiones.Pruebas;

/// <summary>
/// Las copias del panel que cuenta la impresora (2026-11-28; la medición de la WF-6590: su tabla de caras por función separa las copiadas de las
/// impresas). Salen solas en F2 como unas copias por cobrar, en la línea «Copias»; lo que se imprimió y nadie registró sigue en su tarjeta, ya sin
/// las copias; las que se registran a mano las encogen; con Control Print también salen; y si tomaron hojas del alimentador trasero, piden
/// revisar el papel.
/// </summary>
public sealed class CopiasDetectadasTests : IAsyncLifetime
{
    private BaseDelModulo _base = null!;
    private CajaDelPos _caja = null!;

    private DateTime Ahora => _base.Pos.Hora.Ahora.UtcDateTime;

    public async Task InitializeAsync()
    {
        _base = await BaseDelModulo.CrearAsync();
        _caja = _base.Pos.NuevaCaja("CAJA1");
    }

    public async Task DisposeAsync() => await _base.DisposeAsync();

    private async Task<Impresora> ImpresoraAsync()
    {
        await using var db = _base.Contexto();
        return await _base.Impresora(db).AgregarAsync(PosDePrueba.Sucursal, "WF-6590", PerfilImpresora.WF6590, "192.0.2.10");
    }

    /// <summary>Una lectura: el total y, de él, las copias (vacío: la impresora no las dice), con el color de cada uno y las hojas por entrada.</summary>
    private async Task<bool> LeerAsync(Impresora impresora, long contador, long? copias, long color = 0, long? copiasColor = 0, int despuesDe = 10,
        long charola = 5000, long trasero = 300, bool conControlPrint = false)
    {
        _base.Pos.Hora.Ahora += TimeSpan.FromSeconds(despuesDe);
        var lectura = new PrinterStatus
        {
            TakenUtc = Ahora, LifeCount = contador, ColorCount = color, MonoCount = contador - color, Serial = "X1",
            CopyCount = copias, CopyColorCount = copias is null ? null : copiasColor,
            SheetsByInput = new Dictionary<int, long> { [1] = 10, [2] = trasero, [3] = charola },
        };
        await using (var db = _base.Contexto())
        {
            var servicio = _base.Impresora(db);
            await servicio.GuardarLecturaAsync((await servicio.PorIdAsync(impresora.Id))!, lectura);
        }
        await using var otra = _base.Contexto();
        return await new TarjetasDelContador(otra, _base.Pos).RevisarAsync(impresora.Id, lectura, conControlPrint);
    }

    private async Task<List<TrabajoImpresion>> DeLaImpresoraAsync()
    {
        await using var db = _base.Contexto();
        return await db.Set<TrabajoImpresion>().AsNoTracking().Where(t => t.Tipo != TipoTrabajoImpresion.Impresion).OrderBy(t => t.ImpresoUtc).ToListAsync();
    }

    private TrabajoMedidoDto Trabajo(Impresora impresora, int paginas, DateTime impresoUtc) =>
        new(Guid.NewGuid(), _caja.Id, null, "CAJA1", "WF-6590", 7, "Tarea.pdf", "cajero", impresoUtc, EstadoTrabajo.Impreso,
            new AjustesTrabajoDto("Standard", "Plain", "NorthAmericaLetter", 215.9, 279.4, false, false, 1, 1, true),
            Enumerable.Range(0, paginas).Select(_ => new CoberturaPaginaDto(0, 0, 0, 0.05, 0.05, 93.5, false)).ToList(), true, null, null,
            impresoUtc.AddSeconds(-20), Impresora: impresora.Numero);

    [Fact]
    public void Las_copias_solo_valen_si_la_tabla_cuadra_con_el_contador()
    {
        // Como la tabla de una WF-6590 (números inventados): impresas, copiadas, la tercera y la cuarta función; suman el contador.
        Assert.Equal((2000L, 150L), PrinterStatusReader.CopiasSiCuadran(6010, 2160, [4000, 2000, 0, 10], [2000, 150, 0, 10]));
        // El color que no cuadra: las copias sí, su color no.
        Assert.Equal((2000L, null), PrinterStatusReader.CopiasSiCuadran(6010, 2100, [4000, 2000, 0, 10], [2000, 150, 0, 10]));
        // Las caras que no suman el contador (otro firmware), o una tabla a medias: nada.
        Assert.Equal((null, null), PrinterStatusReader.CopiasSiCuadran(6011, 2160, [4000, 2000, 0, 10], [2000, 150, 0, 10]));
        Assert.Equal((null, null), PrinterStatusReader.CopiasSiCuadran(6010, 2160, [4000, 2000], []));
        Assert.Equal((null, null), PrinterStatusReader.CopiasSiCuadran(null, null, [1, 2, 3, 4], []));
    }

    [Fact]
    public async Task Las_copias_salen_como_copias_del_panel_y_lo_del_celular_aparte()
    {
        var wf = await ImpresoraAsync();
        await LeerAsync(wf, 1000, 300);
        // Una PC manda 2 caras (su agente las registra), el panel copia 3 (1 a color) y un celular imprime 2.
        _base.Pos.Hora.Ahora += TimeSpan.FromSeconds(5);
        await using (var db = _base.Contexto())
            await _base.Registro(db).RegistrarAsync(Trabajo(wf, 2, Ahora));
        await LeerAsync(wf, 1007, 303, color: 1, copiasColor: 1);
        // Las copias no esperan a ninguna PC: con la pausa basta.
        await LeerAsync(wf, 1007, 303, color: 1, copiasColor: 1, despuesDe: 70);
        var trabajos = await DeLaImpresoraAsync();
        var copias = Assert.Single(trabajos, t => t.Tipo == TipoTrabajoImpresion.Copia);
        Assert.Equal(("Copias del panel · 3 caras (2 B/N, 1 color)", CopiasDetectadas.Pc, 3, 1, EstadoCobroImpresion.PorCobrar),
            (copias.Documento, copias.Pc, copias.Caras, copias.CarasColor, copias.Cobro));
        Assert.True(copias.PrecioCentavos > 0);
        Assert.Null(copias.Nota);
        Assert.True(TarjetasDelContador.Detectadas(copias));
        // Lo del celular espera lo de las PC, como siempre, y ya no lleva las copias.
        await LeerAsync(wf, 1007, 303, color: 1, copiasColor: 1, despuesDe: 30);
        var celular = Assert.Single(await DeLaImpresoraAsync(), t => t.Tipo == TipoTrabajoImpresion.Contador);
        Assert.Equal("Celular o sin registrar · 2 caras (B/N)", celular.Documento);
    }

    [Fact]
    public async Task Las_registradas_a_mano_encogen_las_que_conto_la_impresora()
    {
        var wf = await ImpresoraAsync();
        await LeerAsync(wf, 1000, 300);
        await LeerAsync(wf, 1004, 304);
        await LeerAsync(wf, 1004, 304, despuesDe: 70);
        Assert.Equal(4, Assert.Single(await DeLaImpresoraAsync(), TarjetasDelContador.Detectadas).Caras);

        // El cajero registra 3 de esas copias a mano: las que contó la impresora quedan en 1.
        await using (var db = _base.Contexto())
            await _base.Registro(db).RegistrarCopiasAsync(new SolicitudCopias(Guid.NewGuid(), _caja.Id, null, 3, false, "Carta", false, null, null, wf.Numero));
        var detectadas = Assert.Single(await DeLaImpresoraAsync(), TarjetasDelContador.Detectadas);
        Assert.Equal(("Copias del panel · 1 cara (B/N)", 1), (detectadas.Documento, detectadas.Caras));
        // Y no sale ninguna tarjeta «Copias o celular»: las copias no eran del celular.
        await LeerAsync(wf, 1004, 304, despuesDe: 60);
        Assert.DoesNotContain(await DeLaImpresoraAsync(), t => t.Tipo == TipoTrabajoImpresion.Contador);
    }

    [Fact]
    public async Task Del_alimentador_trasero_piden_revisar_el_papel()
    {
        var wf = await ImpresoraAsync();
        await LeerAsync(wf, 1000, 300);
        // Dos copias en hojas del alimentador trasero (ahí entra oficio, fotográfico, opalina, vinil).
        await LeerAsync(wf, 1002, 302, trasero: 302);
        await LeerAsync(wf, 1002, 302, trasero: 302, despuesDe: 70);
        Assert.Equal(TarjetasDelContador.RevisaElPapel, Assert.Single(await DeLaImpresoraAsync(), TarjetasDelContador.Detectadas).Nota);
    }

    [Fact]
    public async Task Con_Control_Print_salen_las_copias_pero_no_la_tarjeta_de_lo_impreso()
    {
        var wf = await ImpresoraAsync();
        await LeerAsync(wf, 1000, 300, conControlPrint: true);
        // 2 copias y 3 caras de una PC de la caja principal (las registra Control Print, no el POS).
        await LeerAsync(wf, 1005, 302, conControlPrint: true);
        await LeerAsync(wf, 1005, 302, despuesDe: 70, conControlPrint: true);
        await LeerAsync(wf, 1005, 302, despuesDe: 30, conControlPrint: true);
        var trabajo = Assert.Single(await DeLaImpresoraAsync());
        Assert.True(TarjetasDelContador.Detectadas(trabajo));
        Assert.Equal(2, trabajo.Caras);
    }

    /// <summary>
    /// Una lectura sin copias en un día que ya las tenía (revisión del PR #243: una hoja a media lectura, un paquete perdido): no vuelve al camino de
    /// antes, que sacaría «Copias o celular» con todas las copias del día. Se salta, y con la siguiente buena todo sigue igual.
    /// </summary>
    [Fact]
    public async Task Una_lectura_sin_copias_en_medio_o_al_final_no_saca_las_copias_del_dia()
    {
        var wf = await ImpresoraAsync();
        await LeerAsync(wf, 1000, 300);
        await LeerAsync(wf, 1004, 304);
        await LeerAsync(wf, 1004, 304, despuesDe: 70);
        Assert.Equal(4, Assert.Single(await DeLaImpresoraAsync(), TarjetasDelContador.Detectadas).Caras);

        // Al final, sin copias, y pasada la pausa y lo que se espera a las PC: nada nuevo.
        await LeerAsync(wf, 1004, null, despuesDe: 60);
        await LeerAsync(wf, 1004, null, despuesDe: 60);
        Assert.DoesNotContain(await DeLaImpresoraAsync(), t => t.Tipo == TipoTrabajoImpresion.Contador);
        // En medio: lo que siga se cuenta bien con la siguiente buena (2 copias más).
        await LeerAsync(wf, 1006, 306);
        await LeerAsync(wf, 1006, 306, despuesDe: 70);
        var trabajos = await DeLaImpresoraAsync();
        Assert.Equal([4, 2], trabajos.Where(TarjetasDelContador.Detectadas).Select(t => t.Caras));
        Assert.DoesNotContain(trabajos, t => t.Tipo == TipoTrabajoImpresion.Contador);
    }

    [Fact]
    public async Task Sin_la_tabla_de_copias_todo_sigue_como_antes()
    {
        var wf = await ImpresoraAsync();
        await LeerAsync(wf, 1000, null);
        await LeerAsync(wf, 1003, null);
        await LeerAsync(wf, 1003, null, despuesDe: 70);
        await LeerAsync(wf, 1003, null, despuesDe: 30);
        var tarjeta = Assert.Single(await DeLaImpresoraAsync());
        Assert.Equal((TipoTrabajoImpresion.Contador, "Copias o celular · 3 caras (B/N)"), (tarjeta.Tipo, tarjeta.Documento));
    }
}
