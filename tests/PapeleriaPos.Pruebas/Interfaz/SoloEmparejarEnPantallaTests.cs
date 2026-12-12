using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using PapeleriaPos.Datos;
using PapeleriaPos.Interfaz;
using PapeleriaPos.Interfaz.Componentes;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Catalogo;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Inventario;
using PapeleriaPos.Pruebas.Datos;
using PapeleriaPos.Pruebas.Servicio;

namespace PapeleriaPos.Pruebas.Interfaz;

/// <summary>
/// Inventario › «Solo emparejar» (pedido del dueño, temporal; docs/solo-emparejar.md), sin navegador y solo con el teclado:
/// la tarjeta solo para quien tiene «Recibir con factura: modificar lo que llegó», cargar varios XML, emparejar con código o
/// «Nuevo producto», Ctrl+Enter para guardar, y Esc con emparejados sin guardar preguntando «Guardar y salir» o «Seguir aquí».
/// Los datos son inventados.
/// </summary>
public sealed class SoloEmparejarEnPantallaTests(ServicioDePrueba matriz) : IClassFixture<ServicioDePrueba>
{
    private sealed record Caja(
        ServicioDePrueba Servicio, ClienteCaja Cliente, CajaDto Datos, ServiceProvider Servicios, AbiertoDePrueba Abierto,
        PaginaQueContesta Pagina, SesionDto Cajero, SesionDto Encargado);

    private static async Task<Caja> PrepararAsync(ServicioDePrueba servicio)
    {
        var conexion = new ConexionCaja { Servicio = new Uri("http://localhost/") };
        var cliente = new ClienteCaja(new HttpClient(servicio.Fabrica.Server.CreateHandler()), conexion);
        var caja = (await cliente.CajasAsync()).Single();
        conexion.CajaId = caja.Id;
        var (abierto, pagina) = (new AbiertoDePrueba(), new PaginaQueContesta());
        var servicios = new ServiceCollection()
            .AddSingleton(conexion)
            .AddSingleton(cliente)
            .AddSingleton<IJSRuntime>(pagina)
            .AddSingleton<IAbrirArchivo>(abierto)
            .AddScoped<ModuloCaja>()
            .BuildServiceProvider();
        return new Caja(servicio, cliente, caja, servicios, abierto, pagina,
            await cliente.EntrarAsync("cajero", "1111"), await cliente.EntrarAsync("encargado", "2222"));
    }

    private static async Task<(Guid Variante, string Codigo)> ProductoAsync(Caja c, string nombre)
    {
        var opciones = await c.Cliente.OpcionesCatalogoAsync();
        var codigo = $"SP{Guid.NewGuid():N}"[..14];
        var ficha = await c.Cliente.GuardarProductoAsync(new SolicitudGuardarProducto(c.Encargado.UsuarioId, c.Datos.SucursalId,
            new FichaProductoDto(null, nombre, opciones.Departamentos[0].Id, null, TipoProducto.Mercancia, Impuesto.Iva16, null, true, false,
                [new VarianteFichaDto(null, "", UnidadBase.Pieza, true,
                    [new PresentacionFichaDto(null, "Pieza", 1000, true, [new CodigoFichaDto(codigo)])],
                    [new PrecioFichaDto(null, 1000, 2500)])])));
        await c.Servicio.CatalogoAlDiaAsync();
        return (ficha.Variantes[0].Id!.Value, codigo);
    }

    private static async Task<(PantallaSinNavegador Pantalla, Inventario Inventario)> InventarioAsync(
        Caja c, SesionDto quien, TareaInventario? tarea = TareaInventario.SoloEmparejar)
    {
        var p = new PantallaSinNavegador(c.Servicios);
        var inventario = await p.AbrirAsync<Inventario>(new()
        {
            [nameof(Inventario.Caja)] = c.Datos,
            [nameof(Inventario.Sesion)] = quien,
            [nameof(Inventario.Acceso)] = new PermisosDePagina(quien, null),
            [nameof(Inventario.EtiquetasPorImprimir)] = new EtiquetasPorImprimir(),
            [nameof(Inventario.TareaInicial)] = tarea,
        });
        if (tarea == TareaInventario.SoloEmparejar)
            await p.EsperarElementoAsync("solo-emparejar-cargar");
        else
            await p.EsperarAsync(t => t.Contains("Solo las tareas que tienes"), "las tarjetas del inventario");
        return (p, inventario);
    }

    private static string? Cursor(Caja c) => c.Pagina.Llamadas.LastOrDefault(l => l.Funcion == "enfocar").Argumentos?[0] as string;

    private static Task CursorEnAsync(PantallaSinNavegador p, Caja c, Func<string, bool> donde, string que) =>
        p.EsperarAsync(_ => Cursor(c) is { } cursor && donde(cursor), $"el cursor en {que} (está en «{Cursor(c)}»)");

    private static Task<ElementoDibujado> EnElCursorAsync(PantallaSinNavegador p, Caja c) => p.PorIdAsync(Cursor(c)!.TrimStart('#'));

    private static async Task EscanearAsync(PantallaSinNavegador p, string codigo)
    {
        await p.EscribirAsync("codigo-compra", codigo);
        await p.TeclaAsync("codigo-compra", "Enter");
    }

    private static Task DiceAsync(PantallaSinNavegador p, string texto) =>
        p.EsperarAsync(t => PantallaSinNavegador.Limpio(t).Contains(texto, StringComparison.Ordinal), $"«{texto}»");

    [Fact]
    public async Task La_tarjeta_solo_la_ve_quien_puede_modificar_facturas_y_con_el_teclado_carga_empareja_crea_y_guarda()
    {
        await using var propio = await ServicioDePrueba.CrearAsync();
        var c = await PrepararAsync(propio);
        var (_, codigoPluma) = await ProductoAsync(c, "Pluma escolar pantalla");
        var departamento = (await c.Cliente.OpcionesCatalogoAsync()).Departamentos[0].Id;

        // El cajero no ve la tarjeta.
        {
            var (pCajero, _) = await InventarioAsync(c, c.Cajero, tarea: null);
            await using var _cajero = pCajero;
            Assert.DoesNotContain((await pCajero.LeerAsync()).Elementos, e => e.Id == "tarea-SoloEmparejar");
        }

        // El encargado la ve, la abre y ve la nota gris; el cursor empieza en «Cargar los XML…».
        var (p, inventario) = await InventarioAsync(c, c.Encargado, tarea: null);
        await using var _ = p;
        Assert.NotNull(await p.PorIdAsync("tarea-SoloEmparejar"));
        await p.OprimirAsync(await p.PorIdAsync("tarea-SoloEmparejar"));
        await p.EsperarElementoAsync("solo-emparejar-cargar");
        await DiceAsync(p, "Temporal, mientras se empareja la mayoría de los productos. Nada de esto entra al inventario ni cuenta como factura recibida.");
        await CursorEnAsync(p, c, x => x == "#solo-emparejar-cargar", "«Cargar los XML…»");

        // Se cargan dos XML válidos y un PDF (el PDF queda como aviso de archivo y los XML cargan).
        var rfc = "SEP010101AAA";
        c.Abierto.Varios =
        [
            new("f1.xml", CfdiDePrueba.Factura(Guid.NewGuid().ToString(), [new("K-PLUMA", "PLUMA ESCOLAR", 2, 10m)], rfc: rfc, nombre: "PAPELERA PANTALLA", folio: "1")),
            new("f2.xml", CfdiDePrueba.Factura(Guid.NewGuid().ToString(), [new("K-PLUMA", "PLUMA ESCOLAR", 1, 10m), new("K-NUEVO", "FOLDER PANTALLA NUEVO", 5, 12m)], rfc: rfc, nombre: "PAPELERA PANTALLA", folio: "2")),
            new("nota.pdf", DocumentoProveedorTests.Pdf((700, [(50, "Nota 1")]))),
        ];
        await p.OprimirAsync(await p.PorIdAsync("solo-emparejar-cargar"));
        await DiceAsync(p, "PAPELERA PANTALLA");
        await DiceAsync(p, "proveedor nuevo: se da de alta al guardar");
        await DiceAsync(p, "2 por emparejar · 0 ya emparejadas");
        await DiceAsync(p, "en 2 facturas");
        await DiceAsync(p, "nota.pdf");

        // El cursor está en el primer «Emparejar»: Enter lleva al código, se escanea la pluma y pasa al segundo.
        await CursorEnAsync(p, c, x => x.StartsWith("#solo-emparejar-", StringComparison.Ordinal) && x != "#solo-emparejar-cargar" && x != "#solo-emparejar-guardar", "el primer «Emparejar»");
        await p.OprimirAsync(await EnElCursorAsync(p, c));
        await CursorEnAsync(p, c, x => x == "#codigo-compra", "el código");
        await EscanearAsync(p, codigoPluma);
        await DiceAsync(p, "Pluma escolar pantalla");
        await DiceAsync(p, "listo para guardar");

        // Con 1 emparejado sin guardar, Esc pregunta «Guardar y salir» / «Seguir aquí»; Esc sigue ahí.
        Assert.True(await p.Dispatcher.InvokeAsync(inventario.CerrarAsync));
        await p.EsperarElementoAsync("solo-emparejar-salir");
        await DiceAsync(p, "Hay 1 clave emparejada sin guardar.");
        await p.TeclaAsync("solo-emparejar-salir", "Escape");
        Assert.DoesNotContain((await p.LeerAsync()).Elementos, e => e.Id == "solo-emparejar-salir");

        // «Nuevo producto» para el segundo renglón: ficha sin «¿Cuántas hay?», se guarda y regresa emparejado.
        await p.OprimirAsync(await p.ElementoAsync(e => e.Id?.StartsWith("solo-nuevo-", StringComparison.Ordinal) == true, "«Nuevo producto»"));
        await p.EsperarElementoAsync("ficha-nombre");
        Assert.DoesNotContain((await p.LeerAsync()).Elementos, e => e.Id == "ficha-hay");
        await p.DispararAsync(await p.PorIdAsync("ficha-departamento"), "onchange", new ChangeEventArgs { Value = departamento.ToString() });
        await p.DispararAsync(await p.PorIdAsync("ficha-precio"), "onchange", new ChangeEventArgs { Value = "25" });
        await p.OprimirAsync(await p.PorIdAsync("ficha-guardar"));
        await DiceAsync(p, "Se dio de alta «Folder pantalla nuevo» y quedó emparejado");

        // Ctrl+Enter guarda lo emparejado y limpia las filas pendientes.
        await p.DispararAsync(await p.PorIdAsync("solo-emparejar"), "onkeydown", new KeyboardEventArgs { Key = "Enter", CtrlKey = true });
        await DiceAsync(p, "Se guardaron 2: la próxima factura de esos proveedores ya llega emparejada.");
        await DiceAsync(p, "0 por emparejar · 2 ya emparejadas");

        // Ya sin nada sin guardar, Esc regresa a las tarjetas de Inventario.
        Assert.True(await p.Dispatcher.InvokeAsync(inventario.CerrarAsync));
        await p.EsperarAsync(t => t.Contains("Solo las tareas que tienes"), "las tarjetas de Inventario");
        Assert.Empty(p.Errores);

        await using var db = propio.Base();
        var prov = await db.Proveedores.AsNoTracking().SingleAsync(x => x.Rfc == rfc);
        Assert.Equal(2, await db.LigasProveedor.CountAsync(l => l.ProveedorId == prov.Id));
        Assert.Empty(await db.Compras.ToListAsync());
    }

    [Fact]
    public async Task Esc_con_emparejados_sin_guardar_permite_guardar_y_salir_con_enter()
    {
        var c = await PrepararAsync(matriz);
        var (_, codigo) = await ProductoAsync(c, "Regla salir con enter");
        var (p, inventario) = await InventarioAsync(c, c.Encargado);
        await using var _ = p;
        var rfc = $"SAL{Guid.NewGuid():N}"[..12].ToUpperInvariant();
        c.Abierto.Varios = [new("s.xml", CfdiDePrueba.Factura(Guid.NewGuid().ToString(), [new("K-R", "REGLA", 1, 8m)], rfc: rfc, nombre: "PROV SALIR"))];

        await p.OprimirAsync(await p.PorIdAsync("solo-emparejar-cargar"));
        await DiceAsync(p, "PROV SALIR");
        await p.OprimirAsync(await EnElCursorAsync(p, c));
        await EscanearAsync(p, codigo);
        await DiceAsync(p, "listo para guardar");

        Assert.True(await p.Dispatcher.InvokeAsync(inventario.CerrarAsync));
        await p.EsperarElementoAsync("solo-emparejar-salir");
        await p.TeclaAsync("solo-emparejar-salir", "Enter");
        await p.EsperarAsync(t => t.Contains("Solo las tareas que tienes"), "las tarjetas de Inventario");
        Assert.Empty(p.Errores);

        await using var db = matriz.Base();
        var prov = await db.Proveedores.AsNoTracking().SingleAsync(x => x.Rfc == rfc);
        Assert.True(await db.LigasProveedor.AnyAsync(l => l.ProveedorId == prov.Id && l.Clave == LigaProveedor.ClaveDe("K-R", "REGLA")));
    }
}
