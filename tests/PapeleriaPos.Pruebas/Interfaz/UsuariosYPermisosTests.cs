using System.Net;
using System.Net.Http.Json;
using System.Runtime.ExceptionServices;
using System.Text;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.RenderTree;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using PapeleriaPos.Interfaz;
using PapeleriaPos.Interfaz.Componentes;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Control;
using PapeleriaPos.Pruebas.Servicio;

namespace PapeleriaPos.Pruebas.Interfaz;

/// <summary>
/// La pantalla «Usuarios y permisos» (entrega 1) contra el servicio de verdad, sin navegador: lo que enseña, como en el
/// prototipo, y que cada clic se guarda al momento.
/// </summary>
public sealed class UsuariosYPermisosTests(ServicioDePrueba servicio) : IClassFixture<ServicioDePrueba>
{
#pragma warning disable BL0006 // El renderizador de las pruebas: sin navegador.
    /// <summary>Dibuja un componente y deja leer su texto y oprimir sus botones, como lo haría quien la usa.</summary>
    /// <param name="Ref">El id de su @ref, si lo tiene: el que llega a la página cuando la pantalla le pone el foco.</param>
    private sealed record Control(string Elemento, string Texto, string? Clase, ulong Clic, ulong Cambio, string? Id = null, ulong Escribe = 0, ulong Tecla = 0, string? Valor = null,
        string? Ref = null);

    /// <summary>Sin navegador: lo que la pantalla le pida a la página (subir un logotipo, el foco) no hace nada.</summary>
    private sealed class SinNavegador : Microsoft.JSInterop.IJSRuntime
    {
        /// <summary>Lo que la pantalla le pidió a la página, en orden: el nombre y el primer argumento.</summary>
        public List<(string Que, object? Con)> Pedidos { get; } = [];

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args)
        {
            Pedidos.Add((identifier, args is { Length: > 0 } ? args[0] : null));
            return ValueTask.FromResult(default(TValue)!);
        }

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args) =>
            InvokeAsync<TValue>(identifier, args);
    }

    private sealed class Pantalla : Renderer
    {
        private int _raiz;

        /// <summary>
        /// El id del @ref de cada control con id. Blazor lo pone en el dibujo solo la vez que crea el elemento (después lo deja vacío y la
        /// pantalla se queda con el primero), así que se guarda al verlo: después de abrir y de cada clic, tecla o cambio.
        /// </summary>
        private readonly Dictionary<string, string> _refs = [];

        /// <summary>Con el contexto de la página: los @ref de la pantalla llevan su Id y FocusAsync llega a <see cref="SinNavegador"/>.</summary>
        public Pantalla(IServiceProvider servicios) : base(servicios, NullLoggerFactory.Instance)
        {
            Servicios = servicios;
            ElementReferenceContext = new WebElementReferenceContext(servicios.GetRequiredService<Microsoft.JSInterop.IJSRuntime>());
        }

        public IServiceProvider Servicios { get; }

        public override Dispatcher Dispatcher { get; } = Dispatcher.CreateDefault();

        public Task AbrirAsync<T>(Dictionary<string, object?> parametros) where T : IComponent => Dispatcher.InvokeAsync(async () =>
        {
            _raiz = AssignRootComponentId(InstantiateComponent(typeof(T)));
            await RenderRootComponentAsync(_raiz, ParameterView.FromDictionary(parametros));
            Controles();
        });

        protected override void HandleException(Exception exception) => ExceptionDispatchInfo.Capture(exception).Throw();

        protected override Task UpdateDisplayAsync(in RenderBatch lote) => Task.CompletedTask;

        private RenderTreeFrame[] Marcos()
        {
            var marcos = GetCurrentRenderTreeFrames(_raiz);
            return marcos.Array[..marcos.Count];
        }

        /// <summary>El texto de un marco: el de texto tal cual y el de marcado sin etiquetas.</summary>
        private static string? TextoDe(RenderTreeFrame m) => m.FrameType switch
        {
            RenderTreeFrameType.Text => m.TextContent,
            RenderTreeFrameType.Markup => WebUtility.HtmlDecode(System.Text.RegularExpressions.Regex.Replace(m.MarkupContent, "<[^>]*>", "")),
            _ => null,
        };

        /// <summary>Todo el texto de la pantalla; cada elemento empieza renglón.</summary>
        public string Texto()
        {
            var texto = new StringBuilder();
            foreach (var m in Marcos())
            {
                if (m.FrameType == RenderTreeFrameType.Element)
                    texto.Append('\n');
                else if (TextoDe(m) is { } t)
                    texto.Append(t);
            }
            return texto.ToString();
        }

        /// <summary>Los botones y los campos, en orden, con su texto, su clase y los manejadores de su clic y de su cambio.</summary>
        public List<Control> Controles()
        {
            var marcos = Marcos();
            var controles = new List<Control>();
            for (var i = 0; i < marcos.Length; i++)
            {
                var m = marcos[i];
                if (m.FrameType != RenderTreeFrameType.Element || m.ElementName is not ("button" or "input" or "select"))
                    continue;
                string? clase = null, id = null, valor = null;
                ulong clic = 0, cambio = 0, escribe = 0, tecla = 0;
                var j = i + 1;
                // Sus atributos van primero; después, lo que tiene adentro.
                for (; j < i + m.ElementSubtreeLength && marcos[j].FrameType == RenderTreeFrameType.Attribute; j++)
                {
                    var a = marcos[j];
                    if (a.AttributeName == "onclick")
                        clic = a.AttributeEventHandlerId;
                    else if (a.AttributeName == "onchange")
                        cambio = a.AttributeEventHandlerId;
                    else if (a.AttributeName == "oninput")
                        escribe = a.AttributeEventHandlerId;
                    else if (a.AttributeName == "onkeydown")
                        tecla = a.AttributeEventHandlerId;
                    else if (a.AttributeName == "class")
                        clase = a.AttributeValue?.ToString();
                    else if (a.AttributeName == "id")
                        id = a.AttributeValue?.ToString();
                    else if (a.AttributeName == "value")
                        valor = a.AttributeValue?.ToString();
                }
                // Su @ref va justo después de sus atributos.
                var referencia = j < i + m.ElementSubtreeLength && marcos[j].FrameType == RenderTreeFrameType.ElementReferenceCapture
                    ? marcos[j].ElementReferenceCaptureId
                    : null;
                if (id is not null && referencia is not null)
                    _refs[id] = referencia;
                else if (id is not null)
                    referencia = _refs.GetValueOrDefault(id);
                var texto = new StringBuilder();
                for (; j < i + m.ElementSubtreeLength; j++)
                {
                    if (TextoDe(marcos[j]) is { } t)
                        texto.Append(t);
                }
                controles.Add(new Control(m.ElementName, texto.ToString().Trim(), clase, clic, cambio, id, escribe, tecla, valor, referencia));
            }
            return controles;
        }

        public Task OprimirAsync(ulong manejador) => Dispatcher.InvokeAsync(async () =>
        {
            await DispatchEventAsync(manejador, null, new MouseEventArgs());
            Controles();
        });

        public Task CambiarAsync(ulong manejador, string valor) => Dispatcher.InvokeAsync(async () =>
        {
            await DispatchEventAsync(manejador, null, new ChangeEventArgs { Value = valor });
            Controles();
        });

        public Task TeclaAsync(ulong manejador, string tecla) => Dispatcher.InvokeAsync(async () =>
        {
            await DispatchEventAsync(manejador, null, new KeyboardEventArgs { Key = tecla });
            Controles();
        });
    }
#pragma warning restore BL0006

    private async Task<(Pantalla Pantalla, CajaDto Caja, SesionDto Sesion)> AbrirAsync(string usuario, string pin) =>
        await AbrirAsync<UsuariosYPermisos>(usuario, pin);

    private async Task<(Pantalla Pantalla, CajaDto Caja, SesionDto Sesion)> AbrirAsync<T>(string usuario, string pin) where T : IComponent
    {
        var http = servicio.Fabrica.CreateClient();
        var caja = (await http.GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.Single();
        var sesion = (await (await http.PostAsJsonAsync("api/sesion", new SolicitudEntrada(usuario, pin))).Content.ReadFromJsonAsync<SesionDto>())!;
        var servicios = new ServiceCollection()
            .AddSingleton(new ClienteCaja(servicio.Fabrica.CreateClient(), new ConexionCaja { Servicio = new Uri("http://localhost/"), CajaId = caja.Id }))
            .AddSingleton<PapeleriaPos.Impresion.IImpresora>(new PapeleriaPos.Impresion.SinImpresora())
            .AddSingleton<Microsoft.JSInterop.IJSRuntime>(new SinNavegador())
            .BuildServiceProvider();
        var pantalla = new Pantalla(servicios);
        await pantalla.AbrirAsync<T>(new() { ["Caja"] = caja, ["Sesion"] = sesion });
        return (pantalla, caja, sesion);
    }

    // Que el grupo «Usuarios y permisos» de la Configuración nueva es solo de quien lo tiene (y que ya no hay «Reglas») lo
    // prueba ConfiguracionTests.Los_grupos_son_los_de_los_permisos_de_quien_entro.

    /// <summary>El botón cuyo texto es ese.</summary>
    private static Control Boton(Pantalla p, string texto) => p.Controles().First(c => c.Elemento == "button" && c.Texto == texto);

    /// <summary>El de la lista de la izquierda que dice ese nombre.</summary>
    private static Control DeLaLista(Pantalla p, string nombre) => p.Controles().First(c => c.Elemento == "button" && c.Texto.Contains(nombre));

    /// <summary>Los tres botones de «Puede / Con autorización / No» del renglón de esa acción (los renglones van en el orden de la pantalla).</summary>
    /// <summary>Los botones del renglón de una acción: tres, o dos en Administración (solo «Puede» y «No»).</summary>
    private static List<Control> Segmento(Pantalla p, AccionControlada accion)
    {
        static int Botones(AccionControlada a) => Permisos.SoloPuedeONo(a) ? 2 : 3;
        var antes = Permisos.EnPantalla.TakeWhile(a => a != accion).Sum(Botones);
        return [.. p.Controles().Where(c => c.Elemento == "button" && c.Texto is "Puede" or "Con autorización" or "No").Skip(antes).Take(Botones(accion))];
    }

    /// <summary>El de ese id.</summary>
    private static Control PorId(Pantalla p, string id) => p.Controles().Single(c => c.Id == id);

    /// <summary>
    /// El primer cambio pide el PIN de quien entró («Tu PIN, para guardar»): se escribe y se oprime «Guardar», y el cambio que esperaba se
    /// guarda con él.
    /// </summary>
    private static async Task MiPinAsync(Pantalla p, string pin = "3333")
    {
        await p.CambiarAsync(PorId(p, "usuarios-mi-pin").Escribe, pin);
        await p.OprimirAsync(PorId(p, "usuarios-mi-pin-guardar").Clic);
    }

    /// <summary>Los campos del límite («hasta $…», «hasta …%»), en el orden de la pantalla.</summary>
    private static List<Control> Limites(Pantalla p) => [.. p.Controles().Where(c => c.Elemento == "input" && c.Cambio != 0)];

    [Fact]
    public async Task Ensena_la_leyenda_los_usuarios_y_los_de_defecto_por_grupos_como_el_prototipo()
    {
        var (p, _, _) = await AbrirAsync("dueno", "3333");

        var texto = p.Texto();
        Assert.Contains("Sin roles: cada usuario tiene sus permisos. Lo que cambies aquí cambia la caja al momento.", texto);
        Assert.Contains("Se guarda solo", texto);
        Assert.Contains("se ve con candado y el nombre de quien autoriza", texto);
        Assert.Contains("Permisos por defecto", texto);
        Assert.Contains("Los recibe cada usuario nuevo", texto);
        Assert.Contains("Dueño de prueba", texto);
        Assert.Contains("Todos los permisos · primera cuenta", texto);
        Assert.Contains("Corte de turno, productos y clientes", texto);
        Assert.Contains("Nuevo usuario", texto);
        Assert.Contains("Al instalar se ponen estos (los de un cajero). Cambiarlos no toca a los usuarios que ya existen.", texto);
        foreach (var grupo in new[] { "Venta", "Efectivo y corte", "Inventario", "Clientes y crédito", "Reportes", "Administración" })
            Assert.Contains($"\n{grupo}", texto);
        // Un renglón por acción de la pantalla, cada uno con sus tres niveles (en Administración solo «Puede» y «No», dueño
        // 2026-10-15), y el elegido marcado.
        var administracion = Permisos.EnPantalla.Count(Permisos.SoloPuedeONo);
        Assert.Equal(Permisos.EnPantalla.Count * 3 - administracion, p.Controles().Count(c => c.Texto is "Puede" or "Con autorización" or "No"));
        Assert.Equal(["Puede", "No"], Segmento(p, AccionControlada.ConfigurarTicket).Select(b => b.Texto));
        Assert.Equal("on p", Segmento(p, AccionControlada.Descuento)[0].Clase);
        Assert.Equal("on a", Segmento(p, AccionControlada.CambiarPrecio)[1].Clase);
        Assert.Equal("on n", Segmento(p, AccionControlada.CorteZ)[2].Clase);
        // El límite del descuento en por ciento y el de la devolución en pesos.
        Assert.Contains("hasta %", texto.Replace("\n", ""));
        Assert.Contains("hasta $", texto.Replace("\n", ""));
        // En los de defecto no van «Todos», «Cambiar PIN» ni «Copiar…».
        Assert.DoesNotContain(p.Controles(), c => c.Texto is "Todos" or "Cambiar PIN");
    }

    [Fact]
    public async Task Sin_el_permiso_dice_quien_lo_tiene()
    {
        var (p, _, _) = await AbrirAsync("encargado", "2222");

        Assert.Contains("Esto lo hace quien tiene el permiso «Usuarios y permisos»: Dueño de prueba.", p.Texto());
        Assert.DoesNotContain(p.Controles(), c => c.Texto == "Puede");
    }

    [Fact]
    public async Task Cada_clic_se_guarda_al_momento_y_dice_a_que_hora()
    {
        // Uno para esta prueba: los de prueba se quedan como están para las demás.
        var http = servicio.Fabrica.CreateClient();
        var dueno = (await (await http.PostAsJsonAsync("api/sesion", new SolicitudEntrada("dueno", "3333"))).Content.ReadFromJsonAsync<SesionDto>())!;
        var caja = (await http.GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.Single();
        (await http.PostAsJsonAsync($"api/cajas/{caja.Id}/usuarios-y-permisos/usuarios", new SolicitudNuevoUsuario(dueno.UsuarioId, "Beto Clics", "5151", "3333")))
            .EnsureSuccessStatusCode();
        async Task<UsuarioYPermisosDto> BetoAsync() =>
            (await http.GetFromJsonAsync<UsuariosYPermisosDto>($"api/cajas/{caja.Id}/usuarios-y-permisos?usuarioId={dueno.UsuarioId}"))!
                .Usuarios.Single(u => u.Nombre == "Beto Clics");
        var (p, _, _) = await AbrirAsync("dueno", "3333");

        // Lo elige y le quita «Reimprimir»: se guarda solo, y la pantalla lo dice.
        await p.OprimirAsync(DeLaLista(p, "Beto Clics").Clic);
        Assert.Contains("el suyo es «beto»", p.Texto());
        await p.OprimirAsync(Segmento(p, AccionControlada.Reimprimir)[2].Clic);
        // El primer cambio pide el PIN de quien entró; con él se guarda, y lo demás ya no lo pide.
        Assert.DoesNotContain("Guardado a las", p.Texto());
        await MiPinAsync(p);
        Assert.Contains("Guardado a las", p.Texto());
        Assert.Equal("on n", Segmento(p, AccionControlada.Reimprimir)[2].Clase);
        Assert.Equal(NivelPermiso.NoPermitido, (await BetoAsync()).Permisos.Single(x => x.Accion == AccionControlada.Reimprimir).Nivel);

        // «Todos», «Los de defecto» y el límite del descuento.
        await p.OprimirAsync(Boton(p, "Todos").Clic);
        Assert.Equal("Todos los permisos", (await BetoAsync()).Resumen);
        await p.OprimirAsync(Boton(p, "Los de defecto").Clic);
        Assert.Equal("Permisos por defecto", (await BetoAsync()).Resumen);
        await p.CambiarAsync(Limites(p)[0].Cambio, "15");
        Assert.Equal(1500, (await BetoAsync()).Permisos.Single(x => x.Accion == AccionControlada.Descuento).UmbralCentavos);
        // Un límite que no es número no se guarda, y lo dice.
        await p.CambiarAsync(Limites(p)[0].Cambio, "mucho");
        Assert.Contains("«mucho» no es un límite", p.Texto());
        Assert.Equal(1500, (await BetoAsync()).Permisos.Single(x => x.Accion == AccionControlada.Descuento).UmbralCentavos);
        // El del descuento es un porcentaje: «$10» son pesos, no 10 % (revisión de la coma), y más de 100 % no es un límite.
        await p.CambiarAsync(Limites(p)[0].Cambio, "$10");
        Assert.Contains("Escribe el porcentaje sin «$»: «$10» son pesos.", p.Texto());
        await p.CambiarAsync(Limites(p)[0].Cambio, "150");
        Assert.Contains("«150» no es un límite", p.Texto());
        Assert.Equal(1500, (await BetoAsync()).Permisos.Single(x => x.Accion == AccionControlada.Descuento).UmbralCentavos);
        // A «Con autorización» el campo se va; de vuelta en «Puede» regresa con su límite, no sin límite.
        var campos = Limites(p).Count;
        await p.OprimirAsync(Segmento(p, AccionControlada.Descuento)[1].Clic);
        Assert.Equal(campos - 1, Limites(p).Count);
        await p.OprimirAsync(Segmento(p, AccionControlada.Descuento)[0].Clic);
        Assert.Equal(campos, Limites(p).Count);
        Assert.Equal(new Permiso(AccionControlada.Descuento, NivelPermiso.Permitido, 1500),
            (await BetoAsync()).Permisos.Single(x => x.Accion == AccionControlada.Descuento));

        // «Copiar los permisos de…» el encargado de prueba.
        var encargado = (await http.GetFromJsonAsync<UsuariosYPermisosDto>($"api/cajas/{caja.Id}/usuarios-y-permisos?usuarioId={dueno.UsuarioId}"))!
            .Usuarios.Single(u => u.Usuario == "encargado");
        await p.CambiarAsync(p.Controles().First(c => c.Elemento == "select").Cambio, encargado.Id.ToString());
        Assert.Equal(encargado.Permisos, (await BetoAsync()).Permisos);

        // De baja y otra vez de alta.
        await p.OprimirAsync(Boton(p, "Dar de baja").Clic);
        Assert.False((await BetoAsync()).Activo);
        Assert.Contains("Está dado de baja: no entra ni autoriza.", p.Texto());
        await p.OprimirAsync(Boton(p, "Volver a dar de alta").Clic);
        Assert.True((await BetoAsync()).Activo);
    }

    /// <summary>
    /// Quien administra (A6-18) se cuenta con los permisos de ahora: al ponerle uno de esos en «Puede», la pantalla dice que su PIN es de 6
    /// cifras y que lo cambia en la caja principal; al quitárselo, ya no.
    /// </summary>
    [Fact]
    public async Task Al_darle_un_permiso_de_quien_administra_dice_que_su_pin_es_de_6_cifras()
    {
        var http = servicio.Fabrica.CreateClient();
        var dueno = (await (await http.PostAsJsonAsync("api/sesion", new SolicitudEntrada("dueno", "3333"))).Content.ReadFromJsonAsync<SesionDto>())!;
        var caja = (await http.GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.Single();
        (await http.PostAsJsonAsync($"api/cajas/{caja.Id}/usuarios-y-permisos/usuarios", new SolicitudNuevoUsuario(dueno.UsuarioId, "Lola Ascenso", "6262", "3333")))
            .EnsureSuccessStatusCode();
        const string Nota = "Administra (tiene en «Puede» «Usuarios y permisos», «Dar de alta y quitar cajas» o «Configuración de la tienda»): su PIN es "
                            + "de 6 cifras. Si entró con uno de 4, su sesión se cierra y al entrar otra vez lo cambia en la caja principal; en las demás "
                            + "cajas no entra ni autoriza hasta hacerlo.";
        string Texto(Pantalla p) => System.Text.RegularExpressions.Regex.Replace(p.Texto(), @"\s+", " ");
        var (p, _, _) = await AbrirAsync("dueno", "3333");

        await p.OprimirAsync(DeLaLista(p, "Lola Ascenso").Clic);
        Assert.DoesNotContain("Administra (tiene", Texto(p));
        await p.OprimirAsync(Segmento(p, AccionControlada.EditarReglas)[0].Clic);
        await MiPinAsync(p);
        Assert.Contains(Nota, Texto(p));
        // Su PIN nuevo ya se pide de 6 cifras.
        await p.OprimirAsync(Boton(p, "Cambiar PIN").Clic);
        Assert.Contains("PIN nuevo de Lola Ascenso (6 cifras)", Texto(p));
        await p.OprimirAsync(Boton(p, "Cancelar").Clic);

        // Sin el permiso, otra vez cajero (y los demás de esta clase no la ven con «Usuarios y permisos»).
        await p.OprimirAsync(Segmento(p, AccionControlada.EditarReglas)[1].Clic);
        Assert.DoesNotContain("Administra (tiene", Texto(p));
    }

    [Fact]
    public async Task Un_usuario_nuevo_con_su_pin_dos_veces_y_el_que_no_coincide_se_dice()
    {
        var (p, _, _) = await AbrirAsync("dueno", "3333");

        // Cada vez que se vuelve a dibujar, los manejadores cambian: se buscan otra vez, como el navegador.
        async Task EscribirAsync(int campo, string valor) =>
            await p.CambiarAsync(p.Controles().Where(c => c.Elemento == "input").ElementAt(campo).Cambio, valor);

        await p.OprimirAsync(DeLaLista(p, "Nuevo usuario").Clic);
        Assert.Contains("Empieza con los permisos por defecto", p.Texto());
        Assert.Equal(3, p.Controles().Count(c => c.Elemento == "input"));
        await EscribirAsync(0, "Zoe Prueba");
        await EscribirAsync(1, "4321");
        await EscribirAsync(2, "4320");
        await p.OprimirAsync(Boton(p, "Dar de alta").Clic);
        Assert.Contains("Los dos PIN no son iguales: escríbelo otra vez.", p.Texto());

        await EscribirAsync(1, "4321");
        await EscribirAsync(2, "4321");
        await p.OprimirAsync(Boton(p, "Dar de alta").Clic);
        await MiPinAsync(p);

        var texto = p.Texto();
        Assert.Contains("Guardado a las", texto);
        Assert.Contains("Zoe Prueba", texto);
        Assert.Contains("el suyo es «zoe»", texto);
        Assert.Contains(p.Controles(), c => c.Texto == "Dar de baja");

        // Su PIN, dos veces.
        await p.OprimirAsync(Boton(p, "Cambiar PIN").Clic);
        await EscribirAsync(0, "1234");
        await EscribirAsync(1, "1234");
        await p.OprimirAsync(p.Controles().Last(c => c.Texto == "Cambiar PIN").Clic);
        Assert.DoesNotContain("no son iguales", p.Texto());
        var http = servicio.Fabrica.CreateClient();
        var caja = (await http.GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.Single();
        var fichas = (await http.GetFromJsonAsync<List<FichaUsuarioDto>>($"api/cajas/{caja.Id}/usuarios"))!;
        Assert.True((await http.PostAsJsonAsync($"api/cajas/{caja.Id}/sesion",
            new SolicitudEntradaFicha(fichas.Single(f => f.Nombre == "Zoe Prueba").UsuarioId, "1234"))).IsSuccessStatusCode);
    }

    /// <summary>
    /// Cambiar usuarios y permisos pide el PIN de quien entró (auditoría 2, A6-10), una vez por visita y solo con el teclado: al pedirlo el
    /// foco va a él; Esc o «No guardar» no guardan; un PIN que no es lo dice, se borra y lo pide otra vez sin guardar; Enter con el suyo
    /// guarda lo que esperaba, y lo que sigue ya no lo pide. Cuando lo de arriba se va, el foco regresa al de la lista que se está viendo.
    /// </summary>
    [Fact]
    public async Task El_primer_cambio_pide_el_pin_de_quien_entro_una_vez_y_con_el_teclado()
    {
        var http = servicio.Fabrica.CreateClient();
        var dueno = (await (await http.PostAsJsonAsync("api/sesion", new SolicitudEntrada("dueno", "3333"))).Content.ReadFromJsonAsync<SesionDto>())!;
        var caja = (await http.GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.Single();
        (await http.PostAsJsonAsync($"api/cajas/{caja.Id}/usuarios-y-permisos/usuarios", new SolicitudNuevoUsuario(dueno.UsuarioId, "Lalo Teclas", "6161", "3333")))
            .EnsureSuccessStatusCode();
        async Task<NivelPermiso> ReimprimirAsync() =>
            (await http.GetFromJsonAsync<UsuariosYPermisosDto>($"api/cajas/{caja.Id}/usuarios-y-permisos?usuarioId={dueno.UsuarioId}"))!
                .Usuarios.Single(u => u.Nombre == "Lalo Teclas").Permisos.Single(x => x.Accion == AccionControlada.Reimprimir).Nivel;
        var antes = await ReimprimirAsync();
        Assert.NotEqual(NivelPermiso.NoPermitido, antes);
        var (p, _, _) = await AbrirAsync("dueno", "3333");
        var pagina = (SinNavegador)p.Servicios.GetRequiredService<Microsoft.JSInterop.IJSRuntime>();
        const string Enfocar = "Blazor._internal.domWrapper.focus";
        // A quién le puso el foco la pantalla la última vez (el @ref de ese control).
        string? Enfocado() => ((ElementReference)pagina.Pedidos.Last(x => x.Que == Enfocar).Con!).Id;
        await p.OprimirAsync(DeLaLista(p, "Lalo Teclas").Clic);
        var lalo = DeLaLista(p, "Lalo Teclas").Ref;
        Assert.NotNull(lalo);

        // Ver no lo pide; el primer cambio, sí: arriba, sin que se vea lo escrito, con el foco en él.
        Assert.DoesNotContain(p.Controles(), c => c.Id == "usuarios-mi-pin");
        pagina.Pedidos.Clear();
        await p.OprimirAsync(Segmento(p, AccionControlada.Reimprimir)[2].Clic);
        Assert.Contains("Tu PIN, para guardar", p.Texto());
        Assert.Single(pagina.Pedidos, x => x.Que == Enfocar);
        Assert.Equal(antes, await ReimprimirAsync());

        // Esc no guarda, la pantalla sigue como estaba y el foco regresa al de la lista que se está viendo (no se queda en la página).
        pagina.Pedidos.Clear();
        await p.TeclaAsync(PorId(p, "usuarios-mi-pin").Tecla, "Escape");
        Assert.DoesNotContain(p.Controles(), c => c.Id == "usuarios-mi-pin");
        Assert.NotEqual("on n", Segmento(p, AccionControlada.Reimprimir)[2].Clase);
        Assert.Single(pagina.Pedidos, x => x.Que == Enfocar);
        Assert.Equal(lalo, Enfocado());
        Assert.Equal(antes, await ReimprimirAsync());

        // Un PIN que no es el suyo: lo dice, lo pide otra vez (vacío, con el foco en él) y no guarda.
        await p.OprimirAsync(Segmento(p, AccionControlada.Reimprimir)[2].Clic);
        await p.CambiarAsync(PorId(p, "usuarios-mi-pin").Escribe, "1111");
        pagina.Pedidos.Clear();
        await p.TeclaAsync(PorId(p, "usuarios-mi-pin").Tecla, "Enter");
        Assert.Contains("Ese no es tu PIN.", p.Texto());
        Assert.Equal("", PorId(p, "usuarios-mi-pin").Valor ?? "");
        Assert.Single(pagina.Pedidos, x => x.Que == Enfocar);
        Assert.Equal(antes, await ReimprimirAsync());

        // «No guardar», como Esc: no guarda y el foco regresa a la lista.
        pagina.Pedidos.Clear();
        await p.OprimirAsync(Boton(p, "No guardar").Clic);
        Assert.DoesNotContain(p.Controles(), c => c.Id == "usuarios-mi-pin");
        Assert.Single(pagina.Pedidos, x => x.Que == Enfocar);
        Assert.Equal(lalo, Enfocado());
        Assert.Equal(antes, await ReimprimirAsync());

        // Con el suyo, Enter guarda lo que esperaba, y el foco regresa a la lista.
        await p.OprimirAsync(Segmento(p, AccionControlada.Reimprimir)[2].Clic);
        await p.CambiarAsync(PorId(p, "usuarios-mi-pin").Escribe, "3333");
        pagina.Pedidos.Clear();
        await p.TeclaAsync(PorId(p, "usuarios-mi-pin").Tecla, "Enter");
        Assert.Contains("Guardado a las", p.Texto());
        Assert.DoesNotContain(p.Controles(), c => c.Id == "usuarios-mi-pin");
        Assert.Single(pagina.Pedidos, x => x.Que == Enfocar);
        Assert.Equal(lalo, Enfocado());
        Assert.Equal(NivelPermiso.NoPermitido, await ReimprimirAsync());

        // Lo que sigue ya no lo pide.
        await p.OprimirAsync(Segmento(p, AccionControlada.Reimprimir)[0].Clic);
        Assert.DoesNotContain(p.Controles(), c => c.Id == "usuarios-mi-pin");
        Assert.Equal(NivelPermiso.Permitido, await ReimprimirAsync());
    }

    /// <summary>
    /// Quien vino de eleventa sin PIN (el piloto alfa, 2026-10-25): la lista lo dice, su detalle dice de dónde viene, y el dueño se
    /// lo pone con «Ponerle PIN», dos veces, como a cualquiera.
    /// </summary>
    [Fact]
    public async Task Quien_vino_de_eleventa_sin_pin_lo_dice_y_el_duenio_se_lo_pone()
    {
        var caja = (await servicio.Fabrica.CreateClient().GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.Single();
        await using (var db = servicio.Base())
        {
            await PapeleriaPos.Eleventa.UsuariosDeEleventa.AplicarAsync(db, [new PapeleriaPos.Eleventa.FilaUsuario(21, "rita", "Rita Eleventa", true, false)],
                caja.SucursalId);
            await db.SaveChangesAsync();
        }
        var (p, _, _) = await AbrirAsync("dueno", "3333");
        async Task EscribirAsync(int campo, string valor) =>
            await p.CambiarAsync(p.Controles().Where(c => c.Elemento == "input").ElementAt(campo).Cambio, valor);

        Assert.Contains("Permisos por defecto · sin PIN", p.Texto());
        await p.OprimirAsync(DeLaLista(p, "Rita Eleventa").Clic);
        var texto = p.Texto();
        Assert.Contains("Todavía no tiene PIN: hasta que se lo pongas («Ponerle PIN»), su ficha sale pero no entra.", texto);
        Assert.Contains("Viene de eleventa (su número allá es el 21)", texto);
        Assert.DoesNotContain(p.Controles(), c => c.Texto == "Cambiar PIN");

        await p.OprimirAsync(Boton(p, "Ponerle PIN").Clic);
        await EscribirAsync(0, "2468");
        await EscribirAsync(1, "2468");
        await p.OprimirAsync(p.Controles().Last(c => c.Texto == "Ponerle PIN").Clic);
        await MiPinAsync(p);

        Assert.Contains("Guardado a las", p.Texto());
        Assert.DoesNotContain("sin PIN", p.Texto());
        Assert.Contains(p.Controles(), c => c.Texto == "Cambiar PIN");
        var http = servicio.Fabrica.CreateClient();
        var fichas = (await http.GetFromJsonAsync<List<FichaUsuarioDto>>($"api/cajas/{caja.Id}/usuarios"))!;
        Assert.True((await http.PostAsJsonAsync($"api/cajas/{caja.Id}/sesion",
            new SolicitudEntradaFicha(fichas.Single(f => f.Nombre == "Rita Eleventa").UsuarioId, "2468"))).IsSuccessStatusCode);
    }

    /// <summary>
    /// Solo teclado (dueño, 2026-12-01): al abrir «Ponerle PIN» o «Nuevo usuario», el cursor va solo a su primer campo, sin tener que
    /// darle clic.
    /// </summary>
    [Fact]
    public async Task Al_abrir_el_pin_o_el_usuario_nuevo_el_cursor_va_a_su_primer_campo()
    {
        var (p, _, _) = await AbrirAsync("dueno", "3333");
        var pagina = (SinNavegador)p.Servicios.GetRequiredService<Microsoft.JSInterop.IJSRuntime>();
        const string Enfocar = "Blazor._internal.domWrapper.focus";

        await p.OprimirAsync(DeLaLista(p, "Nuevo usuario").Clic);
        Assert.Single(pagina.Pedidos, x => x.Que == Enfocar);

        await p.OprimirAsync(DeLaLista(p, "Dueño de prueba").Clic);
        pagina.Pedidos.Clear();
        await p.OprimirAsync(Boton(p, "Cambiar PIN").Clic);
        Assert.Single(pagina.Pedidos, x => x.Que == Enfocar);

        // Escribir en el campo vuelve a dibujar la pantalla, pero el cursor no salta otra vez.
        await p.CambiarAsync(p.Controles().First(c => c.Elemento == "input").Cambio, "12");
        Assert.Single(pagina.Pedidos, x => x.Que == Enfocar);
    }
}
