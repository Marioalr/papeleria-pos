using System.Net.Http.Json;
using System.Text;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using PapeleriaPos.Impresion;
using PapeleriaPos.Interfaz;
using PapeleriaPos.Interfaz.Componentes;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Pruebas.Servicio;

namespace PapeleriaPos.Pruebas.Interfaz;

/// <summary>
/// Una llave repetida en caja.json (2026-12-09): en la caja 2 se agregó «ColasImpresion» junto a «ColaImpresion» y abajo seguía el
/// «"ColasImpresion": null» que deja la caja al guardar. Ganó el de abajo y la caja vigiló una sola cola sin decir nada. Ahora sigue
/// ganando el de abajo, pero se anota y se ve arriba y en Configuración › Acerca de.
/// </summary>
public sealed class LlavesRepetidasTests(ServicioDePrueba servicio) : IClassFixture<ServicioDePrueba>, IDisposable
{
    private readonly string _carpeta = Path.Combine(Path.GetTempPath(), $"llaves-repetidas-{Guid.NewGuid():N}");

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_carpeta))
                Directory.Delete(_carpeta, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Lo quita la siguiente limpieza de la carpeta temporal.
        }
    }

    /// <summary>
    /// Como quedó en la caja 2: lo que escribe ConfiguracionCaja.Guardar (cada llave, también las nulas, con «ColasImpresion» al final) con la
    /// lista agregada junto a «ColaImpresion». Números y nombres inventados.
    /// </summary>
    public const string ComoQuedo = """
        {
          "Servicio": "http://localhost:5080/",
          "CajaId": "5a1d4c3e-0000-4000-8000-000000000002",
          "Impresora": null,
          "LlaveProtegida": null,
          "ColaImpresion": "Cola de la 1",
          "ColasImpresion": [ { "Cola": "Cola de la 2", "Impresora": 2 } ],
          "QuitarImpresos": true,
          "Prueba": false,
          "ServicioLocal": null,
          "BaseInicial": null,
          "CarpetaDatos": null,
          "LlaveDelServicio": null,
          "DireccionDeConfianza": null,
          "Red": null,
          "Lector": null,
          "ColasImpresion": null
        }
        """;

    private static IReadOnlyList<LlaveRepetida> Buscar(string json) => LlavesRepetidas.Buscar(Encoding.UTF8.GetBytes(json));

    [Fact]
    public void La_lista_agregada_junto_a_ColaImpresion_y_el_null_de_abajo_se_dicen_con_sus_renglones()
    {
        var repetida = Assert.Single(Buscar(ComoQuedo));

        Assert.Equal("ColasImpresion", repetida.Llave);
        Assert.Equal([7, 17], repetida.Renglones);
        Assert.False(repetida.ConOtrasMayusculas);
        Assert.Equal(
            @"C:\ProgramData\PapeleriaPos\Caja\caja.json trae dos veces «ColasImpresion» (renglones 7 y 17): la caja usa la de abajo, la del "
            + "renglón 17. Deja solo una.",
            LlavesRepetidas.Aviso(@"C:\ProgramData\PapeleriaPos\Caja\caja.json", repetida));
    }

    [Fact]
    public void Con_otras_mayusculas_es_la_misma_llave_y_se_dice()
    {
        var repetida = Assert.Single(Buscar("{\n  \"colasimpresion\": [],\n  \"Servicio\": \"http://localhost:5080/\",\n  \"ColasImpresion\": null\n}"));

        Assert.Equal("ColasImpresion", repetida.Llave);
        Assert.Equal([2, 4], repetida.Renglones);
        Assert.True(repetida.ConOtrasMayusculas);
        Assert.Equal("caja.json trae dos veces «ColasImpresion» (renglones 2 y 4, con otras mayúsculas: para la caja es la misma): la caja usa "
            + "la de abajo, la del renglón 4. Deja solo una.", LlavesRepetidas.Aviso("caja.json", repetida));
    }

    [Fact]
    public void Tres_veces_dos_llaves_y_solo_el_primer_nivel()
    {
        var json = """
            {
              "Lector": { "Puerto": "COM3", "Puerto": "COM4" },
              "Red": null,
              "Lector": null,
              "Red": { "DetalleWifi": true },
              "Lector": { "Puerto": "COM3" }
            }
            """;

        var repetidas = Buscar(json);

        // Lo de adentro de «Lector» (dos «Puerto») no cuenta: solo el primer nivel.
        Assert.Equal(["Lector", "Red"], repetidas.Select(r => r.Llave));
        Assert.Equal([2, 4, 6], repetidas[0].Renglones);
        Assert.Equal([3, 5], repetidas[1].Renglones);
        Assert.StartsWith("caja.json trae 3 veces «Lector» (renglones 2, 4 y 6): la caja usa la de abajo, la del renglón 6.",
            LlavesRepetidas.Aviso("caja.json", repetidas[0]));
    }

    [Fact]
    public void Sin_repetidas_con_marca_al_principio_o_mal_escrito_no_hay_nada_que_decir_ni_truena()
    {
        Assert.Empty(Buscar(ComoQuedo.Replace("\"ColasImpresion\": null", "\"Otra\": null")));
        // El Bloc de notas puede dejar la marca de UTF-8 al principio: los renglones se cuentan igual.
        var conMarca = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(ComoQuedo)).ToArray();
        Assert.Equal([7, 17], Assert.Single(LlavesRepetidas.Buscar(conMarca)).Renglones);
        // Mal escrito, la caja no abre y lo dice ella; aquí, lo que se alcanzó a leer.
        Assert.Empty(Buscar("{ \"Servicio\": "));
        Assert.Single(Buscar("{ \"A\": 1, \"a\": 2, \"B\": "));
    }

    private async Task<(CajaDto Caja, SesionDto Sesion, ServiceProvider Servicios)> PrepararAsync(ArchivoDeLaCaja? archivo)
    {
        var http = servicio.Fabrica.CreateClient();
        var caja = (await http.GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.Single();
        var sesion = (await (await http.PostAsJsonAsync("api/sesion", new SolicitudEntrada("dueno", "3333"))).Content.ReadFromJsonAsync<SesionDto>())!;
        var conexion = new ConexionCaja { Servicio = new Uri("http://localhost/"), CajaId = caja.Id };
        var servicios = new ServiceCollection()
            .AddSingleton(conexion)
            .AddSingleton(new ClienteCaja(servicio.Fabrica.CreateClient(), conexion))
            .AddSingleton<IImpresora>(new SinImpresora())
            .AddSingleton<IJSRuntime>(new PaginaQueContesta())
            .AddScoped<ModuloCaja>()
            .AddSingleton(new RendimientoCaja())
            .AddSingleton(new RegistroDiario(_carpeta, "caja"));
        if (archivo is not null)
            servicios.AddSingleton(archivo);
        return (caja, sesion, servicios.BuildServiceProvider());
    }

    private static async Task<PantallaSinNavegador> AbrirAcercaDeAsync(CajaDto caja, SesionDto sesion, ServiceProvider servicios)
    {
        var pantalla = new PantallaSinNavegador(servicios);
        await pantalla.AbrirAsync<Configuracion>(new()
        {
            [nameof(Configuracion.Caja)] = caja,
            [nameof(Configuracion.Sesion)] = sesion,
            [nameof(Configuracion.AlCambiar)] = new EventCallback(null, (Action)(() => { })),
            [nameof(Configuracion.AlNoGuardar)] = new EventCallback<string>(null, (Action<string>)(_ => { })),
        });
        await pantalla.EsperarAsync(t => !t.Contains("Cargando…"), "lo guardado");
        await pantalla.OprimirAsync(await pantalla.PorIdAsync("cfg-acerca"));
        await pantalla.EsperarAsync(t => t.Contains("Escanear", StringComparison.Ordinal), "Acerca de");
        return pantalla;
    }

    [Fact]
    public async Task Arriba_un_chip_y_en_Acerca_de_el_aviso_completo()
    {
        var aviso = LlavesRepetidas.Aviso(@"C:\ProgramData\PapeleriaPos\Caja\caja.json", Assert.Single(Buscar(ComoQuedo)));
        var (caja, sesion, servicios) = await PrepararAsync(new ArchivoDeLaCaja(@"C:\ProgramData\PapeleriaPos\Caja\caja.json", [aviso]));
        await using var _ = servicios;

        await using (var arriba = new PantallaSinNavegador(servicios))
        {
            await arriba.AbrirAsync<EstadoCaja>(new() { [nameof(EstadoCaja.Caja)] = caja, [nameof(EstadoCaja.Sesion)] = sesion });
            var chip = await arriba.PorIdAsync("chip-caja-json");
            Assert.Equal("vn-chip-estado aviso", chip.Clase);
            Assert.Equal("caja.json con una llave repetida", PantallaSinNavegador.Limpio(chip.Texto));
            Assert.Equal("caja.json con una llave repetida", chip.Atributos["aria-label"]?.ToString());
            Assert.Equal($"{aviso} Está completo en Configuración › Acerca de › caja.json.", chip.Atributos["title"]?.ToString());
        }

        await using var pantalla = await AbrirAcercaDeAsync(caja, sesion, servicios);
        var texto = PantallaSinNavegador.Limpio(await pantalla.TextoAsync());
        Assert.Contains("caja.json El archivo de esta caja trae una llave repetida. La caja usa la de abajo; se arregla con el Bloc de notas, "
            + "con la caja cerrada.", texto);
        Assert.Contains(aviso, PantallaSinNavegador.Limpio((await pantalla.PorIdAsync("caja-json-avisos")).Texto));
        Assert.Empty(pantalla.Errores);
    }

    [Fact]
    public async Task Sin_repetidas_o_en_el_navegador_no_sale_nada()
    {
        foreach (var archivo in new ArchivoDeLaCaja?[] { new(@"C:\ProgramData\PapeleriaPos\Caja\caja.json", []), null })
        {
            var (caja, sesion, servicios) = await PrepararAsync(archivo);
            await using var _ = servicios;
            await using (var arriba = new PantallaSinNavegador(servicios))
            {
                await arriba.AbrirAsync<EstadoCaja>(new() { [nameof(EstadoCaja.Caja)] = caja, [nameof(EstadoCaja.Sesion)] = sesion });
                Assert.DoesNotContain("caja.json", await arriba.TextoAsync());
            }
            await using var pantalla = await AbrirAcercaDeAsync(caja, sesion, servicios);
            Assert.DoesNotContain("llave repetida", await pantalla.TextoAsync());
        }
    }
}
