using System.Net;
using System.Text;
using PapeleriaPos.Interfaz;
using PapeleriaPos.Nucleo.Contratos;

namespace PapeleriaPos.Pruebas.Interfaz;

/// <summary>
/// La CURP escaneada o tecleada en la caja (2026-12-08; docs/tramites.md, «La CURP, escaneada o tecleada en la caja»): reconocerla
/// (los 18 caracteres o el primer campo del QR de RENAPO), revisarla (avisa, nunca frena), que no llegue a ninguna búsqueda ni al
/// registro de búsquedas (P1), que el lector por puerto tire lo demás del QR y el diagnóstico no la enseñe, y el trámite: la copia, la
/// vuelve a copiar y la quita al terminar. Todas las CURP de aquí son inventadas (empiezan con XXXX), con su dígito bien calculado.
/// </summary>
public sealed class CurpTests : IDisposable
{
    /// <summary>Inventadas: nacido en 1980 en la Ciudad de México (DF), en 2005 en Puebla (la 17 es letra), y sexo X nacido en el extranjero.</summary>
    private const string Hombre1980 = "XXXX800101HDFBCD05";
    private const string Mujer2005 = "XXXX050615MPLRNTA4";
    private const string SexoXEnElExtranjero = "XXXX991231XNEBBB01";

    private readonly string _carpeta = Path.Combine(Path.GetTempPath(), $"curp-{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(_carpeta))
            Directory.Delete(_carpeta, recursive: true);
    }

    // ── Reconocerla y revisarla ──

    [Theory]
    [InlineData(Hombre1980, Hombre1980)]
    [InlineData(" xxxx800101hdfbcd05 ", Hombre1980)]
    [InlineData(Mujer2005, Mujer2005)]
    [InlineData(SexoXEnElExtranjero, SexoXEnElExtranjero)]
    // El QR de la CURP impresa de RENAPO: solo el primer campo.
    [InlineData(Hombre1980 + "||INVENTADO|INVENTADA|NOMBRE|HOMBRE|01/01/1980|CIUDAD DE MEXICO|09|", Hombre1980)]
    [InlineData("7501234567890", null)]
    [InlineData("XXXX800101HDFBCD0", null)]
    [InlineData("XXXX800101HDFBCD055", null)]
    [InlineData("XXXX800101ZDFBCD05", null)]
    // Cifras de otra escritura (árabes orientales) no son cifras de una CURP: antes truena al revisarla en el Enter de la venta.
    [InlineData("XXXX\u0668\u0660\u0660\u0661\u0660\u0661HDFBCD05", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void Se_reconoce_sola_o_como_primer_campo_del_qr_y_lo_demas_no_sale(string? leido, string? curp) =>
        Assert.Equal(curp, Curp.DeLoLeido(leido));

    [Theory]
    [InlineData(Hombre1980, 5)]
    [InlineData(Mujer2005, 4)]
    [InlineData(SexoXEnElExtranjero, 1)]
    public void El_digito_verificador_es_el_de_RENAPO(string curp, int digito) => Assert.Equal(digito, Curp.DigitoVerificador(curp));

    [Theory]
    [InlineData(Hombre1980, null)]
    [InlineData(Mujer2005, null)]
    [InlineData(SexoXEnElExtranjero, null)]
    [InlineData("XXXX800101HDFBCD06", "El último dígito no cuadra: revisa la CURP.")]
    [InlineData("XXXX801301HDFBCD05", "La fecha de la CURP no es una fecha: revísala.")]
    [InlineData("XXXX800101HZZBCD05", "La entidad de la CURP no es una de México ni NE: revísala.")]
    [InlineData("XXXX800101HDFBAD05", "Las letras 14 a 16 de la CURP son consonantes: revísala.")]
    public void La_revision_dice_que_no_cuadra_sin_frenar(string curp, string? dice) => Assert.Equal(dice, Curp.Revisar(curp));

    [Theory]
    // Completa, en cualquier lugar, en minúsculas, o el principio que se va tecleando (las iniciales, la fecha y el sexo).
    [InlineData(Hombre1980, true)]
    [InlineData("2*" + Hombre1980, true)]
    [InlineData("xxxx800101h", true)]
    [InlineData("XXXX800101HDF", true)]
    // Lo de siempre.
    [InlineData("cuaderno profesional", false)]
    [InlineData("7501234567890", false)]
    [InlineData("XXXX800101", false)]
    [InlineData("curp", false)]
    public void Parece_curp_lo_que_trae_una_o_su_principio(string texto, bool parece) => Assert.Equal(parece, Curp.Parece(texto));

    [Fact]
    public void Se_tapa_donde_se_ensena_lo_que_llego() =>
        Assert.Equal("antes [CURP] después", Curp.Tapar($"antes {Hombre1980} después"));

    // ── P1: ni la búsqueda de productos ni el registro de búsquedas ──

    [Fact]
    public async Task Una_curp_no_va_a_ninguna_busqueda_ni_al_registro_de_busquedas_ni_por_su_codigo_a_la_principal()
    {
        var red = new RedQueAnota();
        var cliente = new ClienteCaja(new HttpClient(red), new ConexionCaja { Servicio = new Uri("http://localhost/") });
        var sucursal = Guid.NewGuid();

        foreach (var texto in new[] { Hombre1980, "2*" + Hombre1980, "xxxx800101h" })
        {
            Assert.Empty(await cliente.BuscarAsync(texto, sucursal));
            // En la copia: vacía, no «no hay copia» (eso le preguntaría al servicio).
            Assert.Equal([], cliente.BuscarEnLaCopia(texto));
            await cliente.RegistrarBusquedaAsync(new SolicitudBusqueda(Guid.NewGuid(), texto, 0, null));
        }
        Assert.Null(await cliente.PorCodigoAsync(Hombre1980, sucursal));
        Assert.Equal(CodigoDeLaPrincipal.NoExiste, await cliente.BuscarEnLaPrincipalAsync(Hombre1980, sucursal));
        Assert.Empty(red.Pedidos);

        // Lo de siempre sí va.
        await cliente.BuscarAsync("cuaderno", sucursal);
        await cliente.RegistrarBusquedaAsync(new SolicitudBusqueda(Guid.NewGuid(), "cuaderno", 0, null));
        Assert.Equal(2, red.Pedidos.Count);
    }

    /// <summary>
    /// C3 de la revisión de #387: no solo la búsqueda de la venta. Cada método de <see cref="ClienteCaja"/> con un texto (las listas y el
    /// Excel de Productos, las variantes, las búsquedas con «q=», los folios), con una CURP en cada texto: ninguna dirección que sale la
    /// trae. Lo que trae una CURP no sale; lo demás sí (así se ve que el recorrido llega a la red).
    /// </summary>
    [Fact]
    public async Task Ninguna_direccion_que_sale_de_la_caja_trae_una_curp_desde_ningun_metodo()
    {
        // Con la CURP en cada texto (también el de un filtro, como FiltroMovimientosDto.Texto): nada sale con ella.
        var (metodos, conCurp) = await RecorrerAsync(Hombre1980);
        Assert.DoesNotContain(conCurp, p => Curp.Contiene(Uri.UnescapeDataString(p)));
        // Con un texto de siempre, el mismo recorrido sí llega a la red: el de arriba no salió vacío por tronar antes.
        var (_, conCuaderno) = await RecorrerAsync("cuaderno");
        Assert.True(conCuaderno.Count(p => p.Contains("cuaderno", StringComparison.Ordinal)) >= 10, string.Join("\n", conCuaderno));
        // Los nombrados en la revisión, por su dirección.
        foreach (var direccion in new[] { "api/catalogo/lista?", "api/catalogo/lista/excel?", "api/catalogo/productos?", "api/catalogo/variantes?",
                     "api/productos/buscar?", "/ventas/folio/", "&folio=", "movimientos", "bajos" })
            Assert.Contains(conCuaderno, p => p.Contains(direccion, StringComparison.Ordinal) && p.Contains("cuaderno", StringComparison.Ordinal));
        Assert.True(metodos > 15, $"Solo {metodos} métodos con texto: ¿cambió ClienteCaja?");

        // Las páginas (Productos, Inventario, un folio, Ventas del día) enseñan el mensaje del error tal cual: nunca lo escrito.
        var cliente = new ClienteCaja(new HttpClient(new RedQueAnota()), new ConexionCaja { Servicio = new Uri("http://localhost/") });
        var error = await Assert.ThrowsAsync<ErrorCaja>(() => cliente.ExcelProductosAsync(Guid.NewGuid(), Guid.NewGuid(), Hombre1980, default, null, false));
        Assert.Equal(Transporte.MensajeConCurp, error.Message);
        Assert.DoesNotContain("XXXX", error.Message);
    }

    /// <summary>Llama cada método público de <see cref="ClienteCaja"/> que lleva un texto (suelto o dentro de un filtro) con ese texto.</summary>
    private static async Task<(int Metodos, List<string> Pedidos)> RecorrerAsync(string texto)
    {
        var red = new RedQueAnota();
        var cliente = new ClienteCaja(new HttpClient(red), new ConexionCaja { Servicio = new Uri("http://localhost/") });
        var metodos = typeof(ClienteCaja).GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance)
            .Where(m => m.DeclaringType == typeof(ClienteCaja) && !m.IsSpecialName && m.GetParameters().Any(p => LlevaTexto(p.ParameterType)))
            .ToList();
        foreach (var metodo in metodos)
        {
            var argumentos = metodo.GetParameters().Select(p => Argumento(p.ParameterType, texto, 0)).ToArray();
            try
            {
                if (metodo.Invoke(cliente, argumentos) is Task tarea)
                    await tarea.WaitAsync(TimeSpan.FromSeconds(10));
            }
            catch (Exception)
            {
                // Que truene con argumentos de mentira (o porque no salió) no importa: solo a dónde pidió.
            }
        }
        lock (red.Pedidos)
            return (metodos.Count, [.. red.Pedidos]);
    }

    private static bool LlevaTexto(Type tipo) =>
        tipo == typeof(string) || (tipo.IsClass && tipo != typeof(object) && tipo.Namespace?.StartsWith("PapeleriaPos", StringComparison.Ordinal) == true
            && tipo.GetConstructors().Any(c => c.GetParameters().Any(p => p.ParameterType == typeof(string))));

    private static object? Argumento(Type tipo, string texto, int hondo)
    {
        if (tipo == typeof(string))
            return texto;
        if (tipo == typeof(CancellationToken))
            return new CancellationTokenSource(TimeSpan.FromSeconds(5)).Token;
        if (Nullable.GetUnderlyingType(tipo) is not null)
            return null;
        if (tipo == typeof(Guid))
            return Guid.NewGuid();
        if (tipo.IsValueType)
            return Activator.CreateInstance(tipo);
        if (hondo < 2 && LlevaTexto(tipo) && tipo.GetConstructors().MaxBy(c => c.GetParameters().Length) is { } constructor)
            return constructor.Invoke([.. constructor.GetParameters().Select(p => Argumento(p.ParameterType, texto, hondo + 1))]);
        return null;
    }

    /// <summary>La red de la caja: anota a dónde se pidió (sin cuerpos) y contesta vacío.</summary>
    private sealed class RedQueAnota : HttpMessageHandler
    {
        public List<string> Pedidos { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            lock (Pedidos)
                Pedidos.Add($"{request.Method} {request.RequestUri}");
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("[]", Encoding.UTF8, "application/json") });
        }
    }

    // ── El lector por puerto ──

    [Fact]
    public void Del_qr_por_el_puerto_solo_llega_la_curp_y_lo_demas_no_se_guarda_ni_para_el_diagnostico()
    {
        var decodificador = new DecodificadorLector(FinDelCodigo.Auto, TimeSpan.FromMilliseconds(100));
        // Más largo que un código y con acentos (en UTF-8): antes se descartaba entero, y se guardaba para el diagnóstico.
        var qr = Encoding.UTF8.GetBytes(Hombre1980 + "||INVENTADO|PEÑA|NOMBRE INVENTADO|HOMBRE|01/01/1980|CIUDAD DE MÉXICO|09|\r");

        var lectura = Assert.Single(decodificador.Agregar(qr, TimeSpan.Zero));

        Assert.Equal(Hombre1980, lectura.Codigo);
        Assert.Null(lectura.Descartada);
        Assert.DoesNotContain("INVENTADO", lectura.Visible);
        Assert.DoesNotContain("PE", lectura.Visible[18..]);
        Assert.True(lectura.TraeUnaCurp);
        // El Code 128 de la CURP impresa: un código de 18, y el diagnóstico tampoco la enseña.
        var sola = Assert.Single(decodificador.Agregar(Encoding.ASCII.GetBytes(Mujer2005 + "\r"), TimeSpan.FromSeconds(1)));
        Assert.Equal(Mujer2005, sola.Codigo);
        Assert.True(sola.TraeUnaCurp);
        Assert.False(Assert.Single(decodificador.Agregar("7501234567890\r"u8, TimeSpan.FromSeconds(2))).TraeUnaCurp);
    }

    // ── El trámite: la copia, la vuelve a copiar y la quita al terminar ──

    private RegistroDiario Registro => new(Path.Combine(_carpeta, "registros"), "caja");

    private TramiteEnCurso Tramite(IPanelDeTramites? panel) =>
        new(Tramites.Curp, "T-0042", panel, new ArchivosDeTramites(_carpeta), () => Task.FromResult<string?>(null), registro: Registro);

    private string LoQueSeAnoto() => File.Exists(Registro.ArchivoDeHoy) ? File.ReadAllText(Registro.ArchivoDeHoy) : "";

    [Fact]
    public async Task El_tramite_copia_la_curp_la_vuelve_a_copiar_y_al_terminar_la_quita_sin_anotarla()
    {
        var panel = new PanelDeTramitesFalso();
        var tramite = Tramite(panel);
        await tramite.AbrirAsync();

        tramite.UsarCurp(Hombre1980);

        Assert.Equal(Hombre1980, panel.TextoCopiado);
        Assert.True(tramite.CurpCopiada);
        Assert.Null(tramite.Aviso);
        // Se copió otra cosa encima; Ctrl+K la vuelve a copiar.
        panel.TextoCopiado = "otra cosa";
        tramite.CopiarCurpOtraVez();
        Assert.Equal(Hombre1980, panel.TextoCopiado);
        Assert.Equal(2, panel.TextosCopiados);
        // Desde la página oficial, Ctrl+K llega a la caja.
        var tecla = "";
        tramite.TeclaDeLaPagina += t => tecla = t;
        Assert.True(panel.Atrapa!.Tecla("Ctrl+K"));
        Assert.Equal("Ctrl+K", tecla);

        await tramite.TerminarAsync();

        Assert.Null(panel.TextoCopiado);
        Assert.False(tramite.CurpCopiada);
        var anotado = LoQueSeAnoto();
        Assert.Contains("Trámite T-0042 · CURP", anotado);
        Assert.DoesNotContain("XXXX", anotado);
        Assert.DoesNotContain(panel.Pedido, p => p.Contains("XXXX", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Si_no_cuadra_lo_dice_y_la_copia_igual_y_si_ya_se_copio_otra_cosa_al_terminar_no_la_toca()
    {
        var panel = new PanelDeTramitesFalso();
        var tramite = Tramite(panel);
        await tramite.AbrirAsync();

        tramite.UsarCurp("XXXX800101HDFBCD06");

        Assert.Equal("El último dígito no cuadra: revisa la CURP. Está copiada por si de todos modos quieres buscarla.", tramite.Aviso);
        Assert.True(tramite.AvisoEsError);
        Assert.Equal("XXXX800101HDFBCD06", panel.TextoCopiado);
        panel.TextoCopiado = "lo que copió el cajero";
        await tramite.TerminarAsync();
        Assert.Equal("lo que copió el cajero", panel.TextoCopiado);
    }

    // ── P1 (revisión de la propuesta (b), 2026-12-09): cargar la página no borra el aviso de la CURP ──

    /// <summary>Una inventada con el último dígito mal (la buena termina en 05).</summary>
    private const string Hombre1980MalDigito = "XXXX800101HDFBCD06";

    private const string NoCuadra = "El último dígito no cuadra: revisa la CURP. Está copiada por si de todos modos quieres buscarla.";

    [Fact]
    public async Task Cargar_la_pagina_no_borra_el_aviso_de_la_curp_que_no_cuadra()
    {
        var panel = new PanelDeTramitesFalso();
        var tramite = Tramite(panel);
        await tramite.AbrirAsync();
        tramite.UsarCurp(Hombre1980MalDigito);

        panel.Atrapa!.Cargo();

        Assert.Equal(EstadoTramite.EnLaPagina, tramite.Estado);
        Assert.True(tramite.CurpCopiada);
        Assert.Equal(NoCuadra, tramite.Aviso);
        Assert.True(tramite.AvisoEsError);
    }

    [Fact]
    public async Task Una_curp_buena_despues_de_una_que_no_cuadra_quita_el_aviso_y_cargar_no_lo_regresa()
    {
        // Revisión K4 de #395: lo que el aviso recordado podría hacer mal. Antes del arreglo, el aviso de la de antes se quedaba a la
        // vista con la buena.
        var panel = new PanelDeTramitesFalso();
        var tramite = Tramite(panel);
        tramite.UsarCurp(Hombre1980MalDigito);
        await tramite.AbrirAsync();
        tramite.UsarCurp(Mujer2005);
        Assert.Null(tramite.Aviso);

        panel.Atrapa!.Cargo();

        Assert.Equal(EstadoTramite.EnLaPagina, tramite.Estado);
        Assert.True(tramite.CurpCopiada);
        Assert.Null(tramite.Aviso);
        Assert.False(tramite.AvisoEsError);
    }

    [Fact]
    public async Task Con_la_curp_dada_antes_de_abrir_el_aviso_sigue_al_cargar()
    {
        // Como la da la venta con el arreglo: en cuanto el trámite existe, antes de abrir el panel.
        var panel = new PanelDeTramitesFalso();
        var tramite = Tramite(panel);
        tramite.UsarCurp(Hombre1980MalDigito);
        await tramite.AbrirAsync();

        panel.Atrapa!.Cargo();

        Assert.Equal(NoCuadra, tramite.Aviso);
    }

    [Fact]
    public async Task Si_abrir_falla_se_dice_eso_y_al_cargar_despues_vuelve_el_aviso_de_la_curp()
    {
        var panel = new PanelDeTramitesFalso { FallaAlAbrir = true };
        var tramite = Tramite(panel);
        tramite.UsarCurp(Hombre1980MalDigito);
        await tramite.AbrirAsync();

        // Mientras no abrió: lo de no abrir (es lo que hay que hacer ahora).
        Assert.Equal(EstadoTramite.NoContesta, tramite.Estado);
        Assert.Equal("La página oficial no abrió aquí: «Reintentar», o ábrela en el navegador.", tramite.Aviso);

        panel.FallaAlAbrir = false;
        await tramite.ReintentarAsync();
        panel.Atrapa!.Cargo();

        // Ya en la página: otra vez lo de la CURP, que sigue copiada.
        Assert.Equal(EstadoTramite.EnLaPagina, tramite.Estado);
        Assert.True(tramite.CurpCopiada);
        Assert.Equal(NoCuadra, tramite.Aviso);
    }

    [Fact]
    public async Task Cargar_la_pagina_no_borra_el_aviso_de_que_no_se_pudo_copiar()
    {
        // El otro aviso que UsarCurp deja mientras la página carga (revisión K1 de #395).
        var panel = new PanelDeTramitesFalso { FallaAlCopiar = true };
        var tramite = Tramite(panel);
        tramite.UsarCurp(Mujer2005);
        await tramite.AbrirAsync();

        panel.Atrapa!.Cargo();

        Assert.Equal(EstadoTramite.EnLaPagina, tramite.Estado);
        Assert.False(tramite.CurpCopiada);
        Assert.Equal("No se pudo copiar la CURP: escríbela en la página oficial, o escanéala otra vez.", tramite.Aviso);
        Assert.True(tramite.AvisoEsError);
    }

    [Fact]
    public async Task Si_no_se_puede_copiar_lo_dice_y_lo_anota_sin_la_curp_y_sin_panel_solo_dice_si_cuadra()
    {
        var panel = new PanelDeTramitesFalso { FallaAlCopiar = true };
        var tramite = Tramite(panel);
        await tramite.AbrirAsync();

        tramite.UsarCurp(Mujer2005);

        Assert.False(tramite.CurpCopiada);
        Assert.Equal("No se pudo copiar la CURP: escríbela en la página oficial, o escanéala otra vez.", tramite.Aviso);
        Assert.Contains("Trámites: no se copió la CURP", LoQueSeAnoto());
        Assert.DoesNotContain("XXXX", LoQueSeAnoto());
        await tramite.TerminarAsync();

        // La caja del navegador no tiene panel: no copia, dice si cuadra.
        var sinPanel = Tramite(null);
        await sinPanel.AbrirAsync();
        sinPanel.UsarCurp(SexoXEnElExtranjero);
        Assert.Equal("La CURP cuadra: escríbela en la página oficial (esta caja no la copia).", sinPanel.Aviso);
        Assert.False(sinPanel.CurpCopiada);
        await sinPanel.TerminarAsync();
    }
}
