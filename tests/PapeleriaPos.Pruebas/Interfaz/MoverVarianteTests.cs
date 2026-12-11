using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using System.Security.Cryptography;
using PapeleriaPos.Interfaz;
using PapeleriaPos.Interfaz.Componentes;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Catalogo;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Importacion;
using PapeleriaPos.Pruebas.Servicio;

namespace PapeleriaPos.Pruebas.Interfaz;

/// <summary>
/// La ficha con el nombre propio y «Mover a otro producto…» (terminar el puente, docs/propuestas/puente-terminacion.md, secciones 1 y 2;
/// maquetas 2a, 3a a 3e), sin navegador y solo con el teclado: Enter en el botón abre la lista con el cursor en lo que se busca, Enter elige,
/// la confirmación pone el cursor en el nombre y Enter lo mueve; Esc cancela; con algo sin guardar, primero pide guardar. Los nombres son
/// inventados.
/// </summary>
public sealed class MoverVarianteTests(ServicioDePrueba servicio) : IClassFixture<ServicioDePrueba>
{
    private sealed record Caja(ClienteCaja Cliente, CajaDto Datos, ServiceProvider Servicios, SesionDto Encargado, PaginaQueContesta Pagina);

    private static async Task<Caja> PrepararAsync(WebApplicationFactory<Program> fabrica)
    {
        var conexion = new ConexionCaja { Servicio = new Uri("http://localhost/") };
        var cliente = new ClienteCaja(new HttpClient(fabrica.Server.CreateHandler()), conexion);
        var caja = (await cliente.CajasAsync()).Single();
        conexion.CajaId = caja.Id;
        var pagina = new PaginaQueContesta();
        var servicios = new ServiceCollection()
            .AddSingleton(conexion)
            .AddSingleton(cliente)
            .AddSingleton<IJSRuntime>(pagina)
            .AddScoped<ModuloCaja>()
            .BuildServiceProvider();
        return new Caja(cliente, caja, servicios, await cliente.EntrarAsync("encargado", "2222"), pagina);
    }

    /// <summary>Un producto con sus variantes (descripción y código), en el primer departamento.</summary>
    private async Task<(Guid Producto, List<Guid> Variantes)> ProductoAsync(string nombre, params string[] variantes)
    {
        await using var db = servicio.Base();
        var producto = new Producto { Nombre = nombre, DepartamentoId = await db.Departamentos.Select(d => d.Id).FirstAsync() };
        db.Productos.Add(producto);
        var ids = new List<Guid>();
        foreach (var descripcion in variantes.DefaultIfEmpty(""))
        {
            var variante = new Variante { ProductoId = producto.Id, Descripcion = descripcion };
            var pieza = new Presentacion { VarianteId = variante.Id, Nombre = "Pieza", EsBase = true };
            db.AddRange(variante, pieza, new CodigoBarras { Codigo = $"MOV{Guid.NewGuid():N}"[..16], PresentacionId = pieza.Id },
                new Precio { VarianteId = variante.Id, PrecioCentavos = 3500 });
            ids.Add(variante.Id);
        }
        await db.SaveChangesAsync();
        return (producto.Id, ids);
    }

    /// <summary>Productos con el producto buscado en su detalle, y su ficha abierta con «Editar».</summary>
    private static async Task<PantallaSinNavegador> FichaAsync(Caja c, string nombre)
    {
        var p = new PantallaSinNavegador(c.Servicios);
        await p.AbrirAsync<Productos>(new()
        {
            [nameof(Productos.Caja)] = c.Datos,
            [nameof(Productos.Sesion)] = c.Encargado,
            [nameof(Productos.Acceso)] = new PermisosDePagina(c.Encargado, null),
            [nameof(Productos.Estado)] = new ProductosVistos { Texto = nombre },
            [nameof(Productos.Etiquetas)] = new EtiquetasPorImprimir(),
        });
        await p.EsperarElementoAsync("prod-0");
        await p.EsperarAsync(t => t.Contains("Últimos movimientos") || t.Contains("Todavía no tiene movimientos"), "el detalle");
        await p.OprimirAsync(await p.BotonAsync("Editar"));
        await p.EsperarElementoAsync("ficha-nombre");
        return p;
    }

    private static string Id(Guid variante) => variante.ToString("N");

    private static string? Enfocado(Caja c) => c.Pagina.Llamadas.LastOrDefault(l => l.Funcion == "enfocar").Argumentos?.FirstOrDefault()?.ToString();

    /// <summary>Que el cursor llegue ahí (lo pone el siguiente dibujo); con plazo amplio, por la carga de las suites.</summary>
    private static async Task EsperarFocoAsync(Caja c, string selector)
    {
        var hasta = DateTime.UtcNow.AddSeconds(30);
        while (Enfocado(c) != selector)
        {
            if (DateTime.UtcNow > hasta)
                throw new Xunit.Sdk.XunitException($"El cursor no llegó a {selector}: está en {Enfocado(c)}.");
            await Task.Delay(20);
        }
    }

    [Fact]
    public async Task Mover_a_otro_producto_solo_con_el_teclado()
    {
        var c = await PrepararAsync(servicio.Fabrica);
        var destino = $"Cuaderno ejemplo {Guid.NewGuid():N}"[..25];
        var origen = await ProductoAsync($"{destino} blanco");
        var (destinoId, _) = await ProductoAsync(destino, "Cuadro", "Raya");
        // La búsqueda de siempre contesta con lo que tiene mientras se pone al día: que ya tenga lo recién dado de alta.
        await servicio.CatalogoAlDiaAsync();
        await using var p = await FichaAsync(c, $"{destino} blanco");
        var id = Id(origen.Variantes[0]);

        // Enter en «Mover a otro producto…» (en «Otros datos», junto a «Ver kardex») abre la lista con el cursor en lo que se busca.
        await p.OprimirAsync(await p.PorIdAsync($"mover-{id}"));
        await EsperarFocoAsync(c, $"#mover-buscar-{id}");
        Assert.Contains("Solo salen los que llevan inventario, como este.", await p.TextoAsync());
        Assert.DoesNotContain("A un producto nuevo", await p.TextoAsync());
        await p.EscribirAsync($"mover-buscar-{id}", destino);
        await p.EsperarAsync(t => t.Contains($"{destino} Raya"), "los destinos");
        // Su propio producto no sale.
        Assert.DoesNotContain($"{destino} blanco", (await p.PorIdAsync($"mover-{id}-0")).Texto);

        // Enter elige y pasa a la confirmación, con el cursor en el nombre que propone el POS.
        await p.TeclaAsync($"mover-buscar-{id}", "Enter");
        await p.EsperarAsync(t => t.Contains($"Mover «{destino} blanco» a «{destino}»"), "la confirmación");
        await EsperarFocoAsync(c, $"#mover-nombre-{id}");
        Assert.Equal("Blanco", (await p.PorIdAsync($"mover-nombre-{id}")).Valor);
        var texto = await p.TextoAsync();
        Assert.Contains("se queda sin variantes y se desactiva.", texto);
        Assert.Contains("Moverlo", texto);

        // Enter lo mueve con lo escrito: se abre la ficha del producto donde quedó, con lo que se hizo arriba.
        await p.EscribirAsync($"mover-nombre-{id}", "Blanco liso");
        await p.TeclaAsync($"mover-nombre-{id}", "Enter");
        await p.EsperarAsync(t => t.Contains($"pasó a «{destino}» como «Blanco liso»"), "lo que se hizo");
        Assert.Empty(p.Errores);
        await using var db = servicio.Base();
        var movida = await db.Variantes.AsNoTracking().SingleAsync(v => v.Id == origen.Variantes[0]);
        Assert.Equal((destinoId, "Blanco liso"), (movida.ProductoId, movida.Descripcion));
    }

    [Fact]
    public async Task Esc_cancela_y_con_algo_sin_guardar_primero_pide_guardar()
    {
        var c = await PrepararAsync(servicio.Fabrica);
        var nombre = $"Regla ejemplo {Guid.NewGuid():N}"[..22];
        var origen = await ProductoAsync(nombre);
        await using var p = await FichaAsync(c, nombre);
        var id = Id(origen.Variantes[0]);

        await p.OprimirAsync(await p.PorIdAsync($"mover-{id}"));
        await EsperarFocoAsync(c, $"#mover-buscar-{id}");
        await p.TeclaAsync($"mover-buscar-{id}", "Escape");
        await EsperarFocoAsync(c, $"#mover-{id}");
        Assert.DoesNotContain("¿A qué producto se mueve", await p.TextoAsync());

        // Algo escrito sin guardar: no abre la lista, lo dice y el cursor se queda en el botón.
        await p.DispararAsync(await p.PorIdAsync("ficha-nombre"), "onchange", new Microsoft.AspNetCore.Components.ChangeEventArgs { Value = $"{nombre} 30 cm" });
        await p.OprimirAsync(await p.PorIdAsync($"mover-{id}"));
        await p.EsperarAsync(t => t.Contains("Primero guarda lo que cambiaste."), "el aviso de guardar primero");
        Assert.DoesNotContain("¿A qué producto se mueve", await p.TextoAsync());
        Assert.Equal($"#mover-{id}", Enfocado(c));
    }

    [Fact]
    public async Task Separar_una_variante_empieza_con_a_un_producto_nuevo_ya_elegido()
    {
        var c = await PrepararAsync(servicio.Fabrica);
        var nombre = $"Libreta ejemplo {Guid.NewGuid():N}"[..24];
        var (_, variantes) = await ProductoAsync(nombre, "Cuadro", "Raya");
        await using var p = await FichaAsync(c, nombre);
        var raya = variantes[1];
        var id = Id(raya);

        // Con varias, «Mover a otro producto…» va en su «Mayoreo y cajas…».
        var mas = (await p.LeerAsync()).Elementos.Where(e => e.Etiqueta == "button" && PantallaSinNavegador.Limpio(e.Texto) == "Mayoreo y cajas…").ToList();
        await p.OprimirAsync(mas[1]);
        await p.OprimirAsync(await p.PorIdAsync($"mover-{id}"));
        await EsperarFocoAsync(c, $"#mover-buscar-{id}");
        Assert.Contains($"A un producto nuevo · separar «Raya» de «{nombre}»", PantallaSinNavegador.Limpio((await p.PorIdAsync($"mover-{id}-0")).Texto));
        Assert.Contains("seleccionada", (await p.PorIdAsync($"mover-{id}-0")).Clase);

        await p.TeclaAsync($"mover-buscar-{id}", "Enter");
        await p.EsperarAsync(t => t.Contains($"Separar «Raya» de «{nombre}»: pasa a un producto nuevo"), "la confirmación");
        await EsperarFocoAsync(c, $"#mover-nombre-{id}");
        Assert.Equal($"{nombre} raya", (await p.PorIdAsync($"mover-nombre-{id}")).Valor);
        await p.TeclaAsync($"mover-nombre-{id}", "Enter");
        await p.EsperarAsync(t => t.Contains("se separó de"), "lo que se hizo");

        await using var db = servicio.Base();
        var separada = await db.Variantes.AsNoTracking().Include(v => v.Producto).SingleAsync(v => v.Id == raya);
        Assert.Equal(($"{nombre} raya", ""), (separada.Producto!.Nombre, separada.Descripcion));
    }

    /// <summary>
    /// La ficha de un producto con dos variantes y otro producto que la búsqueda encuentra con <paramref name="destino"/>, con el «Mover a
    /// otro producto…» de la segunda variante abierto: se puede separar.
    /// </summary>
    private async Task<(PantallaSinNavegador Pantalla, string Id, string Origen)> SeparableAsync(Caja c, string destino)
    {
        var origen = $"{destino} doble";
        var (_, variantes) = await ProductoAsync(origen, "Azul", "Roja");
        await ProductoAsync(destino, "Carta", "Oficio");
        await servicio.CatalogoAlDiaAsync();
        var p = await FichaAsync(c, origen);
        var id = Id(variantes[1]);
        var mas = (await p.LeerAsync()).Elementos.Where(e => e.Etiqueta == "button" && PantallaSinNavegador.Limpio(e.Texto) == "Mayoreo y cajas…").ToList();
        await p.OprimirAsync(mas[1]);
        await p.OprimirAsync(await p.PorIdAsync($"mover-{id}"));
        await EsperarFocoAsync(c, $"#mover-buscar-{id}");
        return (p, id, origen);
    }

    [Fact]
    public async Task Al_poder_separar_lo_escrito_que_encuentra_algo_elige_el_primero_y_enter_lo_mueve()
    {
        var c = await PrepararAsync(servicio.Fabrica);
        var destino = $"Carpeta ejemplo {Guid.NewGuid():N}"[..24];
        var (p, id, origen) = await SeparableAsync(c, destino);
        await using var _ = p;

        // Lo escrito encuentra algo: queda elegido el primero encontrado, como en «Mover» sin separar (maqueta 3c: «lo escrito busca los
        // demás productos, como en 3a»).
        await p.EscribirAsync($"mover-buscar-{id}", destino);
        await p.EsperarAsync(t => t.Contains($"{destino} Oficio"), "los destinos");
        Assert.Contains("seleccionada", (await p.PorIdAsync($"mover-{id}-1")).Clase);
        Assert.DoesNotContain("seleccionada", (await p.PorIdAsync($"mover-{id}-0")).Clase);
        // ↑ regresa a «A un producto nuevo», y ↓ otra vez al primero.
        await p.TeclaAsync($"mover-buscar-{id}", "ArrowUp");
        Assert.Contains("seleccionada", (await p.PorIdAsync($"mover-{id}-0")).Clase);
        await p.TeclaAsync($"mover-buscar-{id}", "ArrowDown");
        Assert.Contains("seleccionada", (await p.PorIdAsync($"mover-{id}-1")).Clase);

        // Enter lo mueve a ese, no lo separa: las mismas teclas que en una variante que está sola en su producto.
        await p.TeclaAsync($"mover-buscar-{id}", "Enter");
        await p.EsperarAsync(t => t.Contains("Mover «") || t.Contains("Separar «"), "la confirmación");
        Assert.Contains($"Mover «{origen} Roja» a «{destino}»", await p.TextoAsync());

        // Lo escrito que no encuentra nada deja «A un producto nuevo» elegida: Enter la separa.
        await p.TeclaAsync($"mover-nombre-{id}", "Escape");
        await p.OprimirAsync(await p.PorIdAsync($"mover-{id}"));
        await EsperarFocoAsync(c, $"#mover-buscar-{id}");
        await p.EscribirAsync($"mover-buscar-{id}", "zzqx");
        await p.TeclaAsync($"mover-buscar-{id}", "Enter");
        await p.EsperarAsync(t => t.Contains("Mover «") || t.Contains("Separar «"), "la confirmación");
        Assert.Contains($"Separar «Roja» de «{origen}»: pasa a un producto nuevo", await p.TextoAsync());
    }

    [Fact]
    public async Task Al_poder_separar_enter_antes_de_que_lleguen_los_destinos_busca_lo_escrito_y_lo_mueve()
    {
        var c = await PrepararAsync(servicio.Fabrica);
        var destino = $"Sobre ejemplo {Guid.NewGuid():N}"[..22];
        var (p, id, origen) = await SeparableAsync(c, destino);
        await using var _ = p;

        // Se escribe y se da Enter sin esperar la búsqueda (la pantalla busca un momento después de dejar de teclear): Enter busca lo
        // escrito, aunque estuviera elegida «A un producto nuevo», y elige el primero encontrado.
        var escribir = p.EscribirAsync($"mover-buscar-{id}", destino);
        await p.TeclaAsync($"mover-buscar-{id}", "Enter");
        await escribir;

        await p.EsperarAsync(t => t.Contains("Mover «") || t.Contains("Separar «"), "la confirmación");
        Assert.Contains($"Mover «{origen} Roja» a «{destino}»", await p.TextoAsync());
    }

    [Fact]
    public async Task Dos_variantes_guardadas_juntas_tienen_cada_una_su_boton_y_esc_regresa_al_suyo()
    {
        var c = await PrepararAsync(servicio.Fabrica);
        var nombre = $"Carpeta ejemplo {Guid.NewGuid():N}"[..24];
        // Los ID son UUIDv7: los de un mismo guardado comparten su hora, los primeros 12 caracteres. Aquí, a propósito, la misma.
        var momento = DateTimeOffset.UtcNow;
        (Guid Producto, List<Guid> Variantes) producto;
        using (Ids.Usar(() => Ids.Version7(momento, RandomNumberGenerator.GetBytes(10))))
            producto = await ProductoAsync(nombre, "Azul", "Verde");
        var (azul, verde) = (producto.Variantes[0], producto.Variantes[1]);
        Assert.Equal(azul.ToString("N")[..12], verde.ToString("N")[..12]);
        await using var p = await FichaAsync(c, nombre);

        // Con los dos «Mayoreo y cajas…» abiertos hay un «Mover a otro producto…» por variante, cada uno con su id.
        foreach (var i in new[] { 0, 1 })
        {
            var mas = (await p.LeerAsync()).Elementos.Where(e => e.Etiqueta == "button" && PantallaSinNavegador.Limpio(e.Texto) == "Mayoreo y cajas…").ToList();
            await p.OprimirAsync(mas[i]);
        }
        var botones = (await p.LeerAsync()).Elementos
            .Where(e => e.Etiqueta == "button" && PantallaSinNavegador.Limpio(e.Texto) == "Mover a otro producto…").Select(e => e.Id).ToList();
        Assert.Equal(2, botones.Distinct().Count());
        Assert.Equal([$"mover-{Id(azul)}", $"mover-{Id(verde)}"], botones);

        // El de la segunda: Enter lo abre y Esc regresa el cursor a su botón, el único con ese id.
        await p.OprimirAsync(await p.PorIdAsync($"mover-{Id(verde)}"));
        await EsperarFocoAsync(c, $"#mover-buscar-{Id(verde)}");
        await p.TeclaAsync($"mover-buscar-{Id(verde)}", "Escape");
        await EsperarFocoAsync(c, $"#mover-{Id(verde)}");
        Assert.Single((await p.LeerAsync()).Elementos, e => e.Id == $"mover-{Id(verde)}");
        Assert.Empty(p.Errores);
    }

    [Fact]
    public async Task El_producto_que_se_quedo_vacio_no_sale_con_los_inactivos_y_su_ficha_no_se_rompe()
    {
        var c = await PrepararAsync(servicio.Fabrica);
        var destino = $"Sobre ejemplo {Guid.NewGuid():N}"[..22];
        var origen = await ProductoAsync($"{destino} manila");
        var (destinoId, _) = await ProductoAsync(destino, "Blanco", "Kraft");
        await c.Cliente.MoverVarianteAsync(new SolicitudMoverVariante(c.Encargado.UsuarioId, c.Datos.SucursalId, origen.Variantes[0], destinoId));

        // Productos con los inactivos a la vista, buscándolo por su nombre (el de destino no se llama así) y como si se hubiera quedado elegido:
        // no sale nada.
        await using var p = new PantallaSinNavegador(c.Servicios);
        await p.AbrirAsync<Productos>(new()
        {
            [nameof(Productos.Caja)] = c.Datos,
            [nameof(Productos.Sesion)] = c.Encargado,
            [nameof(Productos.Acceso)] = new PermisosDePagina(c.Encargado, null),
            [nameof(Productos.Estado)] = new ProductosVistos { Texto = $"{destino} manila", Inactivos = true, Elegido = origen.Producto },
            [nameof(Productos.Etiquetas)] = new EtiquetasPorImprimir(),
        });
        await p.EsperarAsync(t => t.Contains("Nada coincide"), "la lista sin el vacío");
        var (_, elementos) = await p.LeerAsync();
        Assert.DoesNotContain(elementos, e => e.Id == "prod-0");

        // Abierta directo (un enlace de antes), su ficha dice que ya no existe: no se rompe.
        await using var ficha = new PantallaSinNavegador(c.Servicios);
        await ficha.AbrirAsync<FichaProducto>(new()
        {
            [nameof(FichaProducto.Caja)] = c.Datos,
            [nameof(FichaProducto.Sesion)] = c.Encargado,
            [nameof(FichaProducto.Opciones)] = await c.Cliente.OpcionesCatalogoAsync(),
            [nameof(FichaProducto.ProductoId)] = origen.Producto,
        });
        await ficha.EsperarAsync(t => t.Contains("El producto ya no existe."), "el aviso de que ya no existe");
        Assert.Empty(p.Errores);
        Assert.Empty(ficha.Errores);
    }

    [Fact]
    public async Task En_el_piloto_la_ficha_dice_como_se_llama_en_eleventa_y_si_ya_se_renombro_aqui()
    {
        await using var piloto = servicio.Fabrica.WithWebHostBuilder(b => b.UseSetting("Eleventa:Activo", "true"));
        var c = await PrepararAsync(piloto);
        var nombre = $"Compás ejemplo {Guid.NewGuid():N}"[..23];
        var (_, variantes) = await ProductoAsync(nombre);
        await using (var db = servicio.Base())
        {
            db.MapeosImportacion.Add(new MapeoImportacion
            {
                Origen = "eleventa", Entidad = nameof(Variante), IdOrigen = Random.Shared.Next(100_000, 999_999).ToString(), IdNuevo = variantes[0],
            });
            (await db.Variantes.SingleAsync(v => v.Id == variantes[0])).NombreEnEleventa = "COMPAS EJ";
            await db.SaveChangesAsync();
        }
        await using var p = await FichaAsync(c, nombre);

        // El nombre se escribe aquí, sin candado; debajo, el de allá, de solo lectura.
        Assert.False((await p.PorIdAsync("ficha-nombre")).Desactivado);
        Assert.Equal("En eleventa: COMPAS EJ", PantallaSinNavegador.Limpio((await p.PorIdAsync("ficha-en-eleventa")).Texto));
        Assert.Contains("Renombrado aquí: ya no toma las correcciones de nombre que le hagas en eleventa.", await p.TextoAsync());
    }
}
