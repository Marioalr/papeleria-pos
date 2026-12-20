using System.Collections;
using System.Collections.Concurrent;
using System.Reflection;
using PapeleriaPos.Datos;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Usuarios;

namespace PapeleriaPos.Servicio;

/// <summary>
/// Que el id de quien hace la acción sea el de quien entró (auditoría 2, R4; docs/propuestas/sesion-y-tls.md, decisión 5). Hoy cada ruta
/// cree el <c>usuarioId</c> que le mandan; con esto, en las que lo reciben, tiene que ser el de la sesión (<see cref="SesionesDeLaTienda"/>).
/// <para>
/// Un solo punto, cerrado por omisión: se registra en <see cref="ErroresApi.ConErrores"/>, así que lo pasan todos los grupos de la tienda, y
/// los archivos de las rutas no cambian. Decide al armar las rutas: mira los parámetros del manejador y sus tipos, a cualquier profundidad,
/// y anota cuáles llevan a quien hace la acción (<see cref="QuienHaceEnLaRuta"/> y <see cref="QuienHaceEnElCuerpo"/>). En la petición solo
/// lee esos argumentos ya enlazados: nunca vuelve a leer la petición, así que no lo engañan mayúsculas, nombres repetidos ni formularios.
/// Compara y rechaza; no reescribe.
/// </para>
/// <para>
/// Revisa lo que llega por TLS y desde esta misma PC. Por el HTTP de la red solo entra una caja de antes durante la transición, y le basta
/// lo de hoy (decisión 6). Una llamada sin dirección se salta el filtro solo en el anfitrión de las pruebas
/// (<see cref="SinDireccionEsDeLasPruebas"/>, decidido al armar las rutas); en el servicio de verdad ese camino no existe.
/// </para>
/// </summary>
public static class SesionEnLasRutas
{
    public const string CodigoSesionRequerida = "sesion-requerida";
    public const string CodigoSesionVencida = "sesion-vencida";
    public const string CodigoOtraPersona = "otra-persona";
    public const string CodigoSinPersona = "sin-persona";
    public const string CodigoElCelularNoHablaPorNadie = "celular-sin-persona";

    /// <summary>Quien hace la acción, como parámetro de la consulta o de la ruta.</summary>
    public static readonly IReadOnlySet<string> QuienHaceEnLaRuta = new HashSet<string>(StringComparer.Ordinal) { "usuarioId" };

    /// <summary>Quien hace la acción, en el cuerpo (a cualquier profundidad).</summary>
    public static readonly IReadOnlySet<string> QuienHaceEnElCuerpo = new HashSet<string>(StringComparer.Ordinal) { "UsuarioId", "CajeroId", "SolicitanteId" };

    /// <summary>
    /// Quien atendió una copia: es quien hace la acción solo en <c>POST /api/impresiones/copias</c> (<see cref="Trato.CompararQuienAtendio"/>).
    /// En lo demás es de otra persona.
    /// </summary>
    public const string QuienAtendio = "AtendioId";

    /// <summary>
    /// Ids de otra persona: el filtro no los compara (a quien se le cambian los permisos, de quién se copian, los filtros de los reportes,
    /// quien autorizó o hizo un corte sin conexión, quien atiende).
    /// </summary>
    public static readonly IReadOnlySet<string> DeOtraPersona = new HashSet<string>(StringComparer.Ordinal)
    {
        "DeUsuarioId", "cajero", "quienId", "personaId", "AutorizoId", "AutorizadorId", "RealizadoPorId", "atiende",
    };

    /// <summary>
    /// Ids de algo que no es quien hace la acción. Uno nuevo se agrega aquí, o a una de las otras dos listas, al escribir la ruta.
    /// <c>id</c>/<c>Id</c> es lo de la ruta o la solicitud (una venta, una autorización, el reintento); en «Usuarios y permisos», a quien se le
    /// cambian los permisos o el PIN: otra persona. Un cliente de la tienda no entra a la caja.
    /// </summary>
    public static readonly IReadOnlySet<string> NoEsPersona = new HashSet<string>(StringComparer.Ordinal)
    {
        "id", "Id", "sucursalId", "SucursalId", "cajaId", "CajaId", "caja", "Caja", "turnoId", "TurnoId", "ventaId", "VentaId",
        "varianteId", "VarianteId", "productoId", "ProductoDestinoId", "PresentacionId", "departamentoId", "DepartamentoId", "PasarA", "compraId", "ordenId",
        "OrdenId", "ProveedorId", "renglonId", "RenglonId", "conteoId", "capturaId", "revisionId", "lugarId", "OrigenId", "DestinoId",
        "Destino", "clienteId", "ClienteId", "abonoId", "cobroId", "movimientoId", "bitacoraId", "impresionId", "CopiasId", "servicioId",
        "chatId", "laBase", "AutorizacionId", "AutorizacionBajoCostoId", "AutorizacionDescuentoId", "AutorizacionCreditoId",
    };

    /// <summary>Cómo trata el filtro una ruta.</summary>
    public enum Trato
    {
        /// <summary>Lo de siempre: el id de quien hace la acción es obligatorio y es el de la sesión.</summary>
        Comparar,

        /// <summary>No compara: crea la sesión, trae el usuario y su PIN en la misma petición, o es lo hecho sin conexión.</summary>
        Exenta,

        /// <summary>Con la llave de un celular el id va vacío; con la de una caja es obligatorio y se compara.</summary>
        PorLaLlave,

        /// <summary>Como <see cref="PorLaLlave"/>, pero solo consulta: con la llave de una caja, si viene se compara.</summary>
        PorLaLlaveSoloConsulta,

        /// <summary>Quien hace la acción llega como <see cref="QuienAtendio"/>: se compara.</summary>
        CompararQuienAtendio,

        /// <summary>No trae persona pero cambia algo: pide sesión.</summary>
        PideSesion,
    }

    /// <summary>
    /// La tabla de excepciones (decisión 5): una sola lista, por método y ruta. Lo que no está aquí y recibe a quien hace la acción, compara.
    /// </summary>
    public static readonly IReadOnlyList<(string Metodo, string Ruta, Trato Trato, string Porque)> Excepciones =
    [
        ("POST", "/api/sesion", Trato.Exenta, "Crea la sesión"),
        ("POST", "/api/cajas/{cajaId:guid}/sesion", Trato.Exenta, "Crea la sesión"),
        ("POST", "/api/alta/tienda-nueva", Trato.Exenta, "Crea al dueño y su sesión"),
        ("POST", "/api/alta/opciones", Trato.Exenta, "Usuario y PIN en la misma petición"),
        ("POST", "/api/alta", Trato.Exenta, "Usuario y PIN en la misma petición"),
        ("POST", "/api/sucursales/{sucursalId:guid}/telegram/codigo", Trato.Exenta, "Usuario y PIN en la misma petición"),
        ("POST", "/api/sucursales/{sucursalId:guid}/telegram/chats/{chatId:guid}/desvincular", Trato.Exenta, "Usuario y PIN en la misma petición"),
        ("PUT", "/api/sucursales/{sucursalId:guid}/telegram/alertas", Trato.Exenta, "Usuario y PIN en la misma petición"),
        ("POST", "/api/sucursales/{sucursalId:guid}/telegram/prueba", Trato.Exenta, "Usuario y PIN en la misma petición"),
        ("POST", "/api/bandeja/turnos", Trato.Exenta, "Lo hecho sin conexión (2B)"),
        ("POST", "/api/bandeja/ventas", Trato.Exenta, "Lo hecho sin conexión (2B)"),
        ("POST", "/api/bandeja/abonos", Trato.Exenta, "Lo hecho sin conexión (2B)"),
        ("POST", "/api/bandeja/turnos/{turnoId:guid}/movimientos", Trato.Exenta, "Lo hecho sin conexión (2B)"),
        ("POST", "/api/bandeja/bitacora", Trato.Exenta, "Lo hecho sin conexión (2B)"),
        ("POST", "/api/bandeja/turnos/{turnoId:guid}/corte-z", Trato.Exenta, "Lo hecho sin conexión (2B)"),
        ("POST", "/api/impresiones", Trato.Exenta, "Lo medido sube después, también sin conexión o tras un reinicio"),
        ("POST", "/api/impresiones/copias", Trato.CompararQuienAtendio, "Quien hace la acción llega como AtendioId"),
        ("POST", "/api/cajas/{cajaId:guid}/cotizar", Trato.PorLaLlaveSoloConsulta, "El celular; solo consulta"),
        ("POST", "/api/impresiones/cotizar", Trato.PorLaLlaveSoloConsulta, "Solo consulta"),
        ("GET", "/api/sucursales/{sucursalId:guid}/avisos", Trato.PorLaLlaveSoloConsulta,
            "Los avisos del «!», con la llave; los de «Para revisar» (#354) solo con la sesión de quien los pide"),
        ("GET", "/api/turnos/{turnoId:guid}/resumen", Trato.PorLaLlaveSoloConsulta,
            "La caja sin sesión lee la cuenta del turno sin ver lo esperado (A9-07); con usuarioId, compara"),
        ("POST", "/api/cajas/{cajaId:guid}/cobrar", Trato.PorLaLlave, "El celular"),
        ("POST", "/api/cajas/{cajaId:guid}/ventas/{ventaId:guid}/imprimir", Trato.PorLaLlave, "El celular"),
        ("POST", "/api/cajas/{cajaId:guid}/mandar-conteo", Trato.PorLaLlave, "El celular"),
        ("PUT", "/api/fotos/{varianteId:guid}", Trato.PorLaLlave, "Las fotos del celular"),
        ("POST", "/api/fotos/{varianteId:guid}/quitar", Trato.PorLaLlave, "Las fotos del celular"),
        ("POST", "/api/sucursales/{sucursalId:guid}/impresoras/{numero:int}/papel", Trato.PorLaLlave, "El papel (sin persona: nadie)"),
        ("POST", "/api/sucursales/{sucursalId:guid}/impresiones/servicio/{servicioId:guid}/quitar", Trato.PideSesion, "Cambia algo sin persona"),
        ("POST", "/api/autorizaciones/remotas/{id:guid}/cancelar", Trato.PideSesion, "Cambia algo sin persona"),
    ];

    /// <summary>Lo que se guarda en la petición: la sesión de quien entró, si la revisó este filtro.</summary>
    public const string SesionDeLaPeticion = "sesion-de-la-peticion";

    /// <summary>Cómo trata el filtro esa ruta (de la tabla; si no está, <see cref="Trato.Comparar"/>).</summary>
    public static Trato TratoDe(string metodo, string ruta)
    {
        var normal = Normal(ruta);
        foreach (var e in Excepciones)
        {
            if (string.Equals(e.Metodo, metodo, StringComparison.OrdinalIgnoreCase) && Normal(e.Ruta) == normal)
                return e.Trato;
        }
        return Trato.Comparar;
    }

    private static string Normal(string ruta) => "/" + ruta.Trim('/').ToLowerInvariant();

    /// <summary>
    /// Cómo trata el filtro esa ruta: el de la tabla si todos sus métodos dan el mismo; si no, o si no es una ruta,
    /// <see cref="Trato.Comparar"/>. No guarda nada: lo guarda el filtro de cada ruta (<see cref="DeEstaRuta"/>), que se va con ella.
    /// </summary>
    internal static Trato TratoDe(Endpoint? ruta)
    {
        if (ruta is not RouteEndpoint conRuta)
            return Trato.Comparar;
        var metodos = conRuta.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? [];
        var tratos = metodos.Select(m => TratoDe(m, conRuta.RoutePattern.RawText ?? "")).Distinct().ToList();
        return tratos.Count == 1 ? tratos[0] : Trato.Comparar;
    }

    /// <summary>El trato de una ruta, junto con la ruta de la que es: solo sirve para esa misma.</summary>
    internal sealed class TratoGuardado(Endpoint ruta, Trato trato)
    {
        public Endpoint Ruta { get; } = ruta;
        public Trato Trato { get; } = trato;
    }

    /// <summary>
    /// El trato de la ruta de este filtro, una sola vez. Cada ruta arma su filtro (<see cref="Fabrica"/>), así que se guarda en él y se va
    /// con la ruta: nada estático que deje vivo al servicio después de desecharlo, como pasaba con las pruebas que arman muchos (auditoría 2, 2G).
    /// Se guarda con su ruta y solo se usa para esa misma: si por el mismo filtro pasara otra, se calcula la suya y no se guarda. Así lo
    /// cerrado por omisión no depende de cómo se arman hoy los filtros. Sin ruta no se guarda nada.
    /// </summary>
    internal static Trato DeEstaRuta(ref TratoGuardado? guardado, Endpoint? ruta)
    {
        if (Volatile.Read(ref guardado) is { } yaVisto && ReferenceEquals(yaVisto.Ruta, ruta))
            return yaVisto.Trato;
        var trato = TratoDe(ruta);
        if (ruta is RouteEndpoint)
            Interlocked.CompareExchange(ref guardado, new TratoGuardado(ruta, trato), null);
        return trato;
    }

    /// <summary>
    /// La fábrica del filtro, para <c>AddEndpointFilterFactory</c>: arma, una vez por ruta, de dónde sale quien hace la acción en sus
    /// argumentos; en cada petición los compara con la sesión.
    /// </summary>
    public static EndpointFilterDelegate Fabrica(EndpointFilterFactoryContext contexto, EndpointFilterDelegate siguiente)
    {
        var filtro = Filtro(Plan.De(contexto.MethodInfo), siguiente);
        // Solo en el anfitrión de las pruebas: una llamada sin dirección es del mismo proceso. Se decide aquí, al armar la ruta, y no con
        // nada que traiga la petición; sin la marca (el servicio de verdad) no hay excepción.
        if (contexto.ApplicationServices.GetService<SinDireccionEsDeLasPruebas>() is null)
            return filtro;
        return invocacion => invocacion.HttpContext.Connection.RemoteIpAddress is null ? siguiente(invocacion) : filtro(invocacion);
    }

    private static EndpointFilterDelegate Filtro(Plan plan, EndpointFilterDelegate siguiente)
    {
        TratoGuardado? deEstaRuta = null;
        return async invocacion =>
        {
            var http = invocacion.HttpContext;
            var trato = DeEstaRuta(ref deEstaRuta, http.GetEndpoint());
            if (SeHaceSinSesion(trato, plan))
                return await siguiente(invocacion);
            // Por el HTTP de la red (con su dirección): una caja de antes, como hoy. Sin dirección no es eso: se revisa.
            if (SeguridadCajas.PorElHttpDeLaRed(http))
                return await siguiente(invocacion);

            var ids = plan.Valores(invocacion.Arguments, trato == Trato.CompararQuienAtendio);
            var db = http.RequestServices.GetRequiredService<PosDbContext>();
            if (http.Items.TryGetValue(SeguridadCajas.CajaDeLaLlave, out var deLaLlave) && deLaLlave is Guid caja
                && await TipoDeEquipo.EsCelularAsync(db, caja, http.RequestAborted))
            {
                // La llave del celular no habla por nadie (A5-D1): ningún id de persona, y solo en sus rutas.
                if (trato is Trato.PorLaLlave or Trato.PorLaLlaveSoloConsulta && ids.All(i => i is null || i == Guid.Empty))
                    return await siguiente(invocacion);
                return No(StatusCodes.Status403Forbidden, "Desde el celular esto no se hace a nombre de nadie.", CodigoElCelularNoHablaPorNadie);
            }
            if (trato == Trato.PorLaLlaveSoloConsulta && ids.All(i => i is null || i == Guid.Empty))
                return await siguiente(invocacion);

            var sesiones = http.RequestServices.GetRequiredService<SesionesDeLaTienda>();
            await sesiones.RevisarLosPinAsync(db, http.RequestAborted);
            var llave = http.Request.Headers[SeguridadCajas.Encabezado].ToString();
            var (estado, sesion) = sesiones.Revisar(http.Request.Headers[SesionesDeLaTienda.Encabezado].ToString(), SesionesDeLaTienda.HuellaDeLaLlave(llave));
            switch (estado)
            {
                case SesionesDeLaTienda.Estado.Sin:
                    return No(StatusCodes.Status401Unauthorized, "Pon tu PIN para seguir.", CodigoSesionRequerida);
                case SesionesDeLaTienda.Estado.Vencida or SesionesDeLaTienda.Estado.OtraLlave:
                    return No(StatusCodes.Status401Unauthorized, "Se cerró tu sesión: pon tu PIN otra vez.", CodigoSesionVencida);
            }
            if (sesion!.PinPorCambiar && !ApiSesion.EsPonerMiPin(http))
                return No(StatusCodes.Status403Forbidden, PinDeQuienAdministra.PonloAntes, PinDeQuienAdministra.CodigoPonloAntes);
            http.Items[SesionDeLaPeticion] = sesion;
            if (trato == Trato.PideSesion && plan.Vacio)
                return await siguiente(invocacion);
            // Cerrado por omisión: sin nadie, o con el id vacío, no; con otra persona, tampoco.
            if (ids.All(i => i is null) || ids.Any(i => i == Guid.Empty))
                return No(StatusCodes.Status403Forbidden, "Falta quién lo hace: sal y vuelve a entrar.", CodigoSinPersona);
            if (ids.Any(i => i is { } id && id != sesion.UsuarioId))
                return No(StatusCodes.Status403Forbidden, "Esto lo hace quien entró en esta caja: sal y entra con tu PIN.", CodigoOtraPersona);
            return await siguiente(invocacion);
        };
    }

    /// <summary>
    /// La ruta pasa sin mirar la sesión: exenta, o sin persona en la ruta ni en el cuerpo (y no la pide de todos modos). Lo usa el filtro, y
    /// las pruebas de los clientes de la caja que van sin sesión (revisión del #365).
    /// </summary>
    internal static bool SeHaceSinSesion(Trato trato, Plan plan) =>
        trato == Trato.Exenta || (plan.Vacio && trato is not (Trato.PideSesion or Trato.CompararQuienAtendio));

    private static IResult No(int estado, string mensaje, string codigo) => Results.Json(new ErrorDto(mensaje, codigo), statusCode: estado);

    /// <summary>
    /// De dónde sale quien hace la acción en los argumentos de una ruta: los parámetros con su nombre (<see cref="QuienHaceEnLaRuta"/>) y,
    /// dentro de los cuerpos, las propiedades con el suyo (<see cref="QuienHaceEnElCuerpo"/>), en objetos y listas a cualquier profundidad.
    /// </summary>
    internal sealed class Plan
    {
        private readonly List<(int Indice, Func<object?, IEnumerable<Guid?>> Leer)> _quienHace = [];
        private readonly List<(int Indice, Func<object?, IEnumerable<Guid?>> Leer)> _quienAtendio = [];

        public bool Vacio => _quienHace.Count == 0;

        public static Plan De(MethodInfo manejador)
        {
            var plan = new Plan();
            var parametros = manejador.GetParameters();
            for (var i = 0; i < parametros.Length; i++)
            {
                var p = parametros[i];
                if (EsGuid(p.ParameterType))
                {
                    if (p.Name is { } nombre && QuienHaceEnLaRuta.Contains(nombre))
                        plan._quienHace.Add((i, Directo));
                    continue;
                }
                if (Lector(p.ParameterType, QuienHaceEnElCuerpo) is { } quienHace)
                    plan._quienHace.Add((i, quienHace));
                if (Lector(p.ParameterType, new HashSet<string> { QuienAtendio }) is { } quienAtendio)
                    plan._quienAtendio.Add((i, quienAtendio));
            }
            return plan;
        }

        /// <summary>Los ids de quien hace la acción que trae la petición (null: el campo vino vacío o sin el objeto que lo lleva).</summary>
        public List<Guid?> Valores(IList<object?> argumentos, bool conQuienAtendio)
        {
            var valores = new List<Guid?>();
            foreach (var (i, leer) in conQuienAtendio ? _quienHace.Concat(_quienAtendio) : _quienHace)
                valores.AddRange(i < argumentos.Count ? leer(argumentos[i]) : [null]);
            return valores;
        }

        private static IEnumerable<Guid?> Directo(object? valor) => [valor as Guid?];

        private static bool EsGuid(Type tipo) => tipo == typeof(Guid) || tipo == typeof(Guid?);

        private static readonly ConcurrentDictionary<(Type, string), Func<object?, IEnumerable<Guid?>>?> Lectores = new();

        /// <summary>Cómo leer, de un objeto de ese tipo, los Guid con esos nombres; null si no hay ninguno.</summary>
        private static Func<object?, IEnumerable<Guid?>>? Lector(Type tipo, IReadOnlySet<string> nombres) =>
            Lectores.GetOrAdd((tipo, string.Join(",", nombres.Order())), _ => Armar(tipo, nombres, []));

        private static Func<object?, IEnumerable<Guid?>>? Armar(Type tipo, IReadOnlySet<string> nombres, HashSet<Type> enCamino)
        {
            if (Recorrido.EsHoja(tipo) || !enCamino.Add(tipo))
                return null;
            try
            {
                if (Recorrido.Elemento(tipo) is { } elemento)
                {
                    if (Armar(elemento, nombres, enCamino) is not { } deCadaUno)
                        return null;
                    return valor => valor is IEnumerable lista ? lista.Cast<object?>().SelectMany(deCadaUno) : [];
                }
                var partes = new List<Func<object?, IEnumerable<Guid?>>>();
                foreach (var propiedad in Recorrido.Propiedades(tipo))
                {
                    if (EsGuid(propiedad.PropertyType))
                    {
                        if (nombres.Contains(propiedad.Name))
                            partes.Add(valor => valor is null ? [] : [(Guid?)propiedad.GetValue(valor)]);
                    }
                    else if (Armar(propiedad.PropertyType, nombres, enCamino) is { } adentro)
                    {
                        partes.Add(valor => valor is null ? [] : adentro(propiedad.GetValue(valor)));
                    }
                }
                return partes.Count == 0 ? null : valor => partes.SelectMany(p => p(valor));
            }
            finally
            {
                enCamino.Remove(tipo);
            }
        }
    }

    /// <summary>Cómo se recorren los tipos de los argumentos: lo mismo para el filtro y para la prueba que recorre las rutas.</summary>
    public static class Recorrido
    {
        /// <summary>Lo que no tiene adentro nada que recorrer: los valores simples y los servicios que el marco inyecta.</summary>
        public static bool EsHoja(Type tipo)
        {
            var t = Nullable.GetUnderlyingType(tipo) ?? tipo;
            return t.IsPrimitive || t.IsEnum || t == typeof(string) || t == typeof(decimal) || t == typeof(DateTime) || t == typeof(DateTimeOffset)
                || t == typeof(DateOnly) || t == typeof(TimeOnly) || t == typeof(TimeSpan) || t == typeof(Guid) || t == typeof(Uri) || t == typeof(object)
                || t == typeof(CancellationToken) || t.IsInterface || t.IsAbstract || t.Namespace?.StartsWith("Microsoft.", StringComparison.Ordinal) == true
                || t.Namespace?.StartsWith("System.", StringComparison.Ordinal) == true && Elemento(t) is null
                || !t.IsPublic && !t.IsNestedPublic
                || (t.Namespace?.StartsWith("PapeleriaPos.", StringComparison.Ordinal) == true && !EsContrato(t));
        }

        /// <summary>Los contratos que viajan en el cuerpo: los de <c>PapeleriaPos.Nucleo</c> y de las impresiones (no los servicios del POS).</summary>
        private static bool EsContrato(Type tipo) =>
            tipo.Assembly == typeof(ErrorDto).Assembly || tipo.Assembly.GetName().Name == "PapeleriaPos.Impresiones";

        /// <summary>El tipo de cada elemento de una lista (no de un texto); null si no es lista.</summary>
        public static Type? Elemento(Type tipo)
        {
            if (tipo == typeof(string))
                return null;
            if (tipo.IsArray)
                return tipo.GetElementType();
            var enumerable = tipo.IsGenericType && tipo.GetGenericTypeDefinition() == typeof(IEnumerable<>)
                ? tipo
                : tipo.GetInterfaces().FirstOrDefault(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IEnumerable<>));
            if (enumerable is null)
                return null;
            var elemento = enumerable.GetGenericArguments()[0];
            // Un diccionario: sus valores.
            return elemento.IsGenericType && elemento.GetGenericTypeDefinition() == typeof(KeyValuePair<,>) ? elemento.GetGenericArguments()[1] : elemento;
        }

        public static IEnumerable<PropertyInfo> Propiedades(Type tipo) =>
            tipo.GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => p.CanRead && p.GetIndexParameters().Length == 0);
    }
}
