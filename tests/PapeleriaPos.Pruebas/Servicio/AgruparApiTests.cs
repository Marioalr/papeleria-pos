using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Datos;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Catalogo;
using PapeleriaPos.Nucleo.Configuracion;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Importacion;
using PapeleriaPos.Nucleo.Inventario;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// «Mover a otro producto…» de la ficha (terminar el puente con eleventa, docs/propuestas/puente-terminacion.md, sección 2): agrupar una
/// variante en otro producto y separarla en uno nuevo, por la API. Los nombres son inventados.
/// </summary>
public class AgruparApiTests(ServicioDePrueba servicio) : IClassFixture<ServicioDePrueba>
{
    private static async Task<T> Leer<T>(HttpResponseMessage r)
    {
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        return (await r.Content.ReadFromJsonAsync<T>())!;
    }

    private static async Task<(HttpClient Http, CajaDto Caja, SesionDto Cajero, SesionDto Encargado)> PrepararAsync(WebApplicationFactory<Program> fabrica)
    {
        var http = fabrica.CreateClient();
        var caja = (await http.GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.Single();
        var cajero = await Leer<SesionDto>(await http.PostAsJsonAsync("api/sesion", new SolicitudEntrada("cajero", "1111")));
        var encargado = await Leer<SesionDto>(await http.PostAsJsonAsync("api/sesion", new SolicitudEntrada("encargado", "2222")));
        return (http, caja, cajero, encargado);
    }

    private sealed record Hecho(Guid Producto, List<Guid> Variantes, List<string> Codigos);

    /// <summary>Un producto con su marca y su departamento (se crean si no están), y sus variantes con código, precio y existencia.</summary>
    private async Task<Hecho> ProductoAsync(Guid sucursalId, string nombre, string? marca, string departamento,
        IEnumerable<(string Descripcion, long Precio, int Existencia)> variantes, TipoProducto tipo = TipoProducto.Mercancia, string? claveSat = null)
    {
        await using var db = servicio.Base();
        var depto = await db.Departamentos.FirstOrDefaultAsync(d => d.Nombre == departamento) ?? db.Departamentos.Add(new Departamento { Nombre = departamento }).Entity;
        var suMarca = marca is null ? null : await db.Marcas.FirstOrDefaultAsync(m => m.Nombre == marca) ?? db.Marcas.Add(new Marca { Nombre = marca }).Entity;
        var producto = new Producto { Nombre = nombre, DepartamentoId = depto.Id, MarcaId = suMarca?.Id, Tipo = tipo, ClaveSat = claveSat };
        db.Productos.Add(producto);
        var hecho = new Hecho(producto.Id, [], []);
        var existencias = new List<(Variante, int)>();
        foreach (var (descripcion, precio, existencia) in variantes)
        {
            var variante = new Variante { ProductoId = producto.Id, Descripcion = descripcion };
            var pieza = new Presentacion { VarianteId = variante.Id, Nombre = "Pieza", EsBase = true };
            var codigo = $"AGR{Guid.NewGuid():N}"[..16];
            db.AddRange(variante, pieza, new CodigoBarras { Codigo = codigo, PresentacionId = pieza.Id }, new Precio { VarianteId = variante.Id, PrecioCentavos = precio });
            hecho.Variantes.Add(variante.Id);
            hecho.Codigos.Add(codigo);
            if (existencia > 0)
                existencias.Add((variante, existencia));
        }
        await db.SaveChangesAsync();
        foreach (var (variante, existencia) in existencias)
            await new RegistroInventario(db).RegistrarAsync(Kardex.Entrada(sucursalId, variante, TipoMovimiento.InventarioInicial, Cantidad.Unidades(existencia),
                existencia * 1000L, DateTime.UtcNow, "Inicial de prueba"));
        return hecho;
    }

    private async Task<(long Variante, long Origen, long Destino)> VersionesAsync(Guid variante, Guid origen, Guid destino)
    {
        await using var db = servicio.Base();
        return ((await db.Variantes.AsNoTracking().SingleAsync(v => v.Id == variante)).Version,
            (await db.Productos.AsNoTracking().SingleAsync(p => p.Id == origen)).Version,
            (await db.Productos.AsNoTracking().SingleAsync(p => p.Id == destino)).Version);
    }

    private static string Unico(string nombre) => $"{nombre} {Guid.NewGuid().ToString("N")[..6]}";

    [Fact]
    public async Task Mover_se_lleva_lo_de_la_variante_toma_lo_del_destino_y_desactiva_el_producto_vacio()
    {
        var (http, caja, cajero, encargado) = await PrepararAsync(servicio.Fabrica);
        var destinoNombre = Unico("Cuaderno ejemplo 100 hojas");
        var origen = await ProductoAsync(caja.SucursalId, $"{destinoNombre} blanco", "Otra marca", "Papelería ejemplo", [("", 3500, 6)]);
        var destino = await ProductoAsync(caja.SucursalId, destinoNombre, "Marca ejemplo", "Cuadernos ejemplo", [("Cuadro", 3500, 12), ("Raya", 3500, 9)],
            claveSat: "14111514");
        var variante = origen.Variantes[0];
        await using (var db = servicio.Base())
        {
            db.FotosProducto.Add(new FotoProducto { VarianteId = variante, Datos = [1, 2, 3], Huella = "foto-de-prueba", Ancho = 1, Alto = 1 });
            await db.SaveChangesAsync();
        }
        var antes = await VersionesAsync(variante, origen.Producto, destino.Producto);
        var solicitud = new SolicitudMoverVariante(encargado.UsuarioId, caja.SucursalId, variante, destino.Producto);

        // La confirmación: lo que propone, lo que toma del destino y lo que se lleva.
        var vista = await Leer<VistaDeMoverDto>(await http.PostAsJsonAsync("api/catalogo/mover/vista", solicitud));
        Assert.Equal("Blanco", vista.Propuesto);
        Assert.Equal(destinoNombre, vista.Destino);
        Assert.Equal(["Marca (sale en el nombre)", "Departamento", "Clave SAT"], vista.Toma.Select(t => t.Que));
        Assert.Contains(vista.Toma, t => t is { Que: "Departamento", Ahora: "Papelería ejemplo", Queda: "Cuadernos ejemplo" });
        Assert.Contains(vista.Notas, n => n.StartsWith("Se lleva su precio ($35.00), sus códigos, su existencia (6) y sus presentaciones, y también su foto.", StringComparison.Ordinal));
        Assert.Contains("El impuesto es igual: no cambia.", vista.Notas);
        Assert.Contains($"«{destinoNombre} blanco» se queda sin variantes y se desactiva.", vista.Notas);
        Assert.Contains(RegistroAgrupar.PromocionesNuevas, vista.Notas);
        // Fuera del piloto no dice nada de eleventa.
        Assert.DoesNotContain(vista.Notas, n => n.Contains("eleventa", StringComparison.Ordinal));

        // Solo quien edita el catálogo.
        Assert.Equal(HttpStatusCode.Forbidden, (await http.PostAsJsonAsync("api/catalogo/mover", solicitud with { UsuarioId = cajero.UsuarioId })).StatusCode);
        var movida = await Leer<VarianteMovidaDto>(await http.PostAsJsonAsync("api/catalogo/mover", solicitud));

        Assert.Equal(destino.Producto, movida.ProductoId);
        Assert.Contains($"pasó a «{destinoNombre}» como «Blanco»", movida.Aviso);
        Assert.Contains("se quedó sin variantes y se desactivó", movida.Aviso);
        await using (var db = servicio.Base())
        {
            var movidaAhora = await db.Variantes.AsNoTracking().Include(v => v.Presentaciones).ThenInclude(p => p.Codigos).SingleAsync(v => v.Id == variante);
            Assert.Equal((destino.Producto, "Blanco"), (movidaAhora.ProductoId, movidaAhora.Descripcion));
            // Se queda con lo suyo: precio, códigos, existencia y foto.
            Assert.Equal(origen.Codigos[0], movidaAhora.Presentaciones.Single(p => p.EsBase).Codigos.Single().Codigo);
            Assert.Equal(3500, (await db.Precios.AsNoTracking().SingleAsync(p => p.VarianteId == variante)).PrecioCentavos);
            Assert.Equal(Cantidad.Unidades(6), (await db.Existencias.AsNoTracking().SingleAsync(e => e.VarianteId == variante && e.SucursalId == caja.SucursalId)).Cantidad);
            Assert.True(await db.FotosProducto.AnyAsync(f => f.VarianteId == variante));
            // El de origen, vacío, se desactiva.
            Assert.False((await db.Productos.AsNoTracking().SingleAsync(p => p.Id == origen.Producto)).Activo);
            Assert.True(await db.Bitacora.AnyAsync(b => b.Detalle == $"Movió «{destinoNombre} blanco» a «{destinoNombre}», como «Blanco»"));
        }
        // La variante y los dos productos suben su versión: la copia de las cajas y el central se enteran.
        var despues = await VersionesAsync(variante, origen.Producto, destino.Producto);
        Assert.True(despues.Variante > antes.Variante && despues.Origen > antes.Origen && despues.Destino > antes.Destino, $"{antes} → {despues}");
        // La búsqueda lo encuentra con su nombre nuevo: la versión subió y el índice se rearma (en segundo plano: mientras, contesta el de antes).
        var nuevo = $"{destinoNombre} Marca ejemplo Blanco";
        List<ResultadoBusquedaDto> encontrados = [];
        for (var vez = 0; vez < 100 && !(encontrados.Count == 1 && encontrados[0].Descripcion == nuevo); vez++)
        {
            if (vez > 0)
                await Task.Delay(100);
            encontrados = (await http.GetFromJsonAsync<List<ResultadoBusquedaDto>>(
                $"api/productos/buscar?q={Uri.EscapeDataString(origen.Codigos[0])}&sucursalId={caja.SucursalId}"))!;
        }
        Assert.Equal(nuevo, Assert.Single(encontrados).Descripcion);
    }

    [Fact]
    public async Task Separar_hace_un_producto_nuevo_que_copia_lo_del_de_origen()
    {
        var (http, caja, _, encargado) = await PrepararAsync(servicio.Fabrica);
        var nombre = Unico("Cuaderno ejemplo 100 hojas");
        var origen = await ProductoAsync(caja.SucursalId, nombre, "Marca ejemplo", "Cuadernos ejemplo", [("Cuadro", 3500, 12), ("Raya", 3500, 9)],
            claveSat: "14111514");
        var raya = origen.Variantes[1];
        var antes = await VersionesAsync(raya, origen.Producto, origen.Producto);
        var solicitud = new SolicitudMoverVariante(encargado.UsuarioId, caja.SucursalId, raya, null);

        var vista = await Leer<VistaDeMoverDto>(await http.PostAsJsonAsync("api/catalogo/mover/vista", solicitud));
        Assert.Null(vista.Destino);
        Assert.Equal($"{nombre} raya", vista.Propuesto);
        Assert.Equal([("Marca (sale en el nombre)", "Marca ejemplo"), ("Departamento", "Cuadernos ejemplo"), ("Impuesto", "IVA 16 %"), ("Clave SAT", "14111514")],
            vista.Toma.Select(t => (t.Que, t.Queda)));
        Assert.Contains("Se lleva su precio ($35.00), sus códigos, su existencia (9) y sus presentaciones. Lleva inventario, como el de origen.", vista.Notas);
        Assert.Contains($"«{nombre}» se queda con «Cuadro».", vista.Notas);

        var movida = await Leer<VarianteMovidaDto>(await http.PostAsJsonAsync("api/catalogo/mover", solicitud with { Nombre = $"{nombre} rayado" }));

        await using var db = servicio.Base();
        var nuevo = await db.Productos.AsNoTracking().Include(p => p.Variantes).SingleAsync(p => p.Id == movida.ProductoId);
        var de = await db.Productos.AsNoTracking().SingleAsync(p => p.Id == origen.Producto);
        Assert.Equal(($"{nombre} rayado", de.MarcaId, de.DepartamentoId, de.Impuesto, "14111514", true),
            (nuevo.Nombre, nuevo.MarcaId, nuevo.DepartamentoId, nuevo.Impuesto, nuevo.ClaveSat, nuevo.Activo));
        // Con una sola variante, su descripción va vacía; el de origen se queda con la otra, activo y con su versión arriba.
        Assert.Equal((raya, ""), (nuevo.Variantes.Single().Id, nuevo.Variantes.Single().Descripcion));
        Assert.True(de.Activo);
        Assert.True(de.Version > antes.Origen);
        Assert.Equal(Cantidad.Unidades(9), (await db.Existencias.AsNoTracking().SingleAsync(e => e.VarianteId == raya && e.SucursalId == caja.SucursalId)).Cantidad);
    }

    [Fact]
    public async Task Solo_se_mueve_a_otro_producto_activo_del_mismo_tipo_con_un_nombre_que_no_tenga()
    {
        var (http, caja, _, encargado) = await PrepararAsync(servicio.Fabrica);
        var origen = await ProductoAsync(caja.SucursalId, Unico("Lápiz ejemplo"), null, "Escolar ejemplo", [("", 800, 3)]);
        var servicioDeAqui = await ProductoAsync(caja.SucursalId, Unico("Enmicado ejemplo"), null, "Servicios ejemplo", [("", 1500, 0)], TipoProducto.Servicio);
        var conAzul = await ProductoAsync(caja.SucursalId, Unico("Lápiz ejemplo de color"), null, "Escolar ejemplo", [("Azul", 900, 1), ("Rojo", 900, 1)]);
        var apagado = await ProductoAsync(caja.SucursalId, Unico("Lápiz ejemplo viejo"), null, "Escolar ejemplo", [("Verde", 900, 0)]);
        await using (var db = servicio.Base())
        {
            (await db.Productos.SingleAsync(p => p.Id == apagado.Producto)).Activo = false;
            await db.SaveChangesAsync();
        }
        async Task RechazaAsync(string esperado, Guid? destino, string? nombre = null)
        {
            var r = await http.PostAsJsonAsync("api/catalogo/mover", new SolicitudMoverVariante(encargado.UsuarioId, caja.SucursalId, origen.Variantes[0], destino, nombre));
            var texto = await r.Content.ReadAsStringAsync();
            Assert.True(!r.IsSuccessStatusCode && texto.Contains(esperado, StringComparison.Ordinal), $"{(int)r.StatusCode}: {texto}");
        }

        await RechazaAsync("es un servicio y este es mercancía", servicioDeAqui.Producto);
        await RechazaAsync("está desactivado", apagado.Producto);
        await RechazaAsync("Ya es de", origen.Producto);
        await RechazaAsync("Solo se separa una variante de un producto con varias", null);
        await RechazaAsync("ya tiene «Azul»", conAzul.Producto, "azul");

        // Nada se movió.
        await using var lectura = servicio.Base();
        Assert.Equal(origen.Producto, (await lectura.Variantes.AsNoTracking().SingleAsync(v => v.Id == origen.Variantes[0])).ProductoId);
        Assert.True((await lectura.Productos.AsNoTracking().SingleAsync(p => p.Id == origen.Producto)).Activo);
    }

    [Fact]
    public async Task Los_destinos_son_los_de_la_busqueda_del_mismo_tipo_sin_el_suyo()
    {
        var (http, caja, _, _) = await PrepararAsync(servicio.Fabrica);
        var clave = Guid.NewGuid().ToString("N")[..8];
        var origen = await ProductoAsync(caja.SucursalId, $"Marcador ejemplo {clave}", null, "Escolar ejemplo", [("Negro", 1200, 0), ("Rojo", 1200, 0)]);
        var otro = await ProductoAsync(caja.SucursalId, $"Marcador ejemplo {clave} fino", null, "Escolar ejemplo", [("", 1300, 0)]);
        await ProductoAsync(caja.SucursalId, $"Marcador ejemplo {clave} rotulado", null, "Servicios ejemplo", [("", 500, 0)], TipoProducto.Servicio);

        // La búsqueda de siempre contesta con lo que tiene mientras se pone al día en segundo plano: lo recién dado de alta llega en un momento.
        List<DestinoParaMoverDto> destinos = [];
        for (var vez = 0; vez < 100 && destinos.Count == 0; vez++)
        {
            if (vez > 0)
                await Task.Delay(100);
            destinos = (await http.GetFromJsonAsync<List<DestinoParaMoverDto>>(
                $"api/catalogo/mover/destinos?varianteId={origen.Variantes[0]}&q={clave}&sucursalId={caja.SucursalId}"))!;
        }

        Assert.Equal([otro.Producto], destinos.Select(d => d.ProductoId).Distinct());
    }

    [Fact]
    public async Task En_el_piloto_dice_que_en_eleventa_no_cambia_nada_y_con_el_pos_mandando_que_el_departamento_si_baja()
    {
        await using var piloto = servicio.Fabrica.WithWebHostBuilder(b => b.UseSetting("Eleventa:Activo", "true"));
        var (http, caja, _, encargado) = await PrepararAsync(piloto);
        var destinoNombre = Unico("Goma ejemplo");
        var origen = await ProductoAsync(caja.SucursalId, $"{destinoNombre} migajón", null, "Papelería ejemplo", [("", 700, 2)]);
        var destino = await ProductoAsync(caja.SucursalId, destinoNombre, null, "Escolar ejemplo", [("Blanca", 700, 4), ("Verde", 700, 4)]);
        await using (var db = servicio.Base())
        {
            db.MapeosImportacion.Add(new MapeoImportacion
            {
                Origen = "eleventa", Entidad = nameof(Variante), IdOrigen = Random.Shared.Next(100_000, 999_999).ToString(), IdNuevo = origen.Variantes[0],
            });
            (await db.Variantes.SingleAsync(v => v.Id == origen.Variantes[0])).NombreEnEleventa = "GOMA EJ MIGAJON";
            await db.SaveChangesAsync();
        }
        var solicitud = new SolicitudMoverVariante(encargado.UsuarioId, caja.SucursalId, origen.Variantes[0], destino.Producto);

        var vista = await Leer<VistaDeMoverDto>(await http.PostAsJsonAsync("api/catalogo/mover/vista", solicitud));
        Assert.Contains("En eleventa no cambia nada: allá sigue siendo «GOMA EJ MIGAJON».", vista.Notas);

        // Con el POS mandando en el catálogo, hasta el PR 2 del puente un departamento nuevo todavía baja a eleventa: lo dice.
        Guid sucursal;
        await using (var db = servicio.Base())
        {
            sucursal = (await IdentidadDeLaInstalacion.SucursalAsync(db))!.Value;
            var configuracion = await db.ConfiguracionesSucursal.SingleOrDefaultAsync(c => c.SucursalId == sucursal)
                ?? db.ConfiguracionesSucursal.Add(new ConfiguracionSucursal { SucursalId = sucursal }).Entity;
            configuracion.ElPosMandaEnElCatalogo = true;
            await db.SaveChangesAsync();
        }
        try
        {
            var conElPos = await Leer<VistaDeMoverDto>(await http.PostAsJsonAsync("api/catalogo/mover/vista", solicitud));
            Assert.Contains("En eleventa no cambia el nombre: allá sigue siendo «GOMA EJ MIGAJON». Su departamento nuevo sí baja a eleventa, como cualquier "
                + "cambio de departamento, porque el POS manda en el catálogo.", conElPos.Notas);
        }
        finally
        {
            await using var db = servicio.Base();
            (await db.ConfiguracionesSucursal.SingleAsync(c => c.SucursalId == sucursal)).ElPosMandaEnElCatalogo = false;
            await db.SaveChangesAsync();
        }
    }

    [Fact]
    public async Task Un_servicio_no_pasa_a_un_cobro_de_terceros_aunque_ninguno_lleve_inventario()
    {
        var (http, caja, _, encargado) = await PrepararAsync(servicio.Fabrica);
        var clave = Guid.NewGuid().ToString("N")[..8];
        var engargolado = await ProductoAsync(caja.SucursalId, $"Engargolado ejemplo {clave}", null, "Servicios ejemplo", [("", 3000, 0)], TipoProducto.Servicio);
        var recarga = await ProductoAsync(caja.SucursalId, $"Recarga ejemplo {clave}", null, "Servicios ejemplo", [("", 5000, 0)], TipoProducto.CobroTerceros);
        var otroServicio = await ProductoAsync(caja.SucursalId, $"Enmicado ejemplo {clave}", null, "Servicios ejemplo", [("Carta", 2000, 0), ("Oficio", 2500, 0)],
            TipoProducto.Servicio);

        // El tipo es del producto: lo tomaría callado. En un cobro de terceros el dinero es del proveedor.
        var r = await http.PostAsJsonAsync("api/catalogo/mover", new SolicitudMoverVariante(encargado.UsuarioId, caja.SucursalId, engargolado.Variantes[0], recarga.Producto));
        var texto = await r.Content.ReadAsStringAsync();
        Assert.True(!r.IsSuccessStatusCode && texto.Contains("es un cobro de terceros y este es un servicio", StringComparison.Ordinal), texto);

        // Y en la lista solo salen los del mismo tipo: el otro servicio, no la recarga.
        List<DestinoParaMoverDto> destinos = [];
        for (var vez = 0; vez < 100 && destinos.Count == 0; vez++)
        {
            if (vez > 0)
                await Task.Delay(100);
            destinos = (await http.GetFromJsonAsync<List<DestinoParaMoverDto>>(
                $"api/catalogo/mover/destinos?varianteId={engargolado.Variantes[0]}&q={clave}&sucursalId={caja.SucursalId}"))!;
        }
        Assert.Equal([otroServicio.Producto], destinos.Select(d => d.ProductoId).Distinct());
        await using var db = servicio.Base();
        Assert.Equal(engargolado.Producto, (await db.Variantes.AsNoTracking().SingleAsync(v => v.Id == engargolado.Variantes[0])).ProductoId);
    }

    [Fact]
    public async Task El_producto_que_se_queda_vacio_no_se_lista_ni_se_abre_ni_se_edita()
    {
        var (http, caja, _, encargado) = await PrepararAsync(servicio.Fabrica);
        var destinoNombre = Unico("Folder ejemplo");
        var origen = await ProductoAsync(caja.SucursalId, $"{destinoNombre} rojo", null, "Papelería ejemplo", [("", 900, 2)]);
        var destino = await ProductoAsync(caja.SucursalId, destinoNombre, null, "Papelería ejemplo", [("Azul", 900, 1), ("Verde", 900, 1)]);
        await Leer<VarianteMovidaDto>(await http.PostAsJsonAsync("api/catalogo/mover",
            new SolicitudMoverVariante(encargado.UsuarioId, caja.SucursalId, origen.Variantes[0], destino.Producto)));

        // Se desactivó y no tiene variantes: no sale en la lista de Productos ni en su búsqueda de antes, tampoco con los inactivos (ni, por eso,
        // en el Excel de la lista).
        var lista = await Leer<ListaProductosDto>(await http.GetAsync(
            $"api/catalogo/lista?sucursalId={caja.SucursalId}&usuarioId={encargado.UsuarioId}&q={Uri.EscapeDataString(destinoNombre)}&inactivos=true"));
        Assert.Equal([destino.Producto], lista.Productos.Select(p => p.ProductoId));
        var buscados = await Leer<List<ProductoCatalogoDto>>(await http.GetAsync(
            $"api/catalogo/productos?sucursalId={caja.SucursalId}&q={Uri.EscapeDataString(destinoNombre)}&inactivos=true"));
        Assert.DoesNotContain(buscados, p => p.ProductoId == origen.Producto);
        // Su ficha ya no se abre: para la caja, ya no existe.
        Assert.Equal(HttpStatusCode.NotFound,
            (await http.GetAsync($"api/catalogo/productos/{origen.Producto}?sucursalId={caja.SucursalId}&usuarioId={encargado.UsuarioId}")).StatusCode);
        // Y no se edita: ni reactivarlo ni darle una variante nueva.
        Guid departamento;
        await using (var db = servicio.Base())
            departamento = (await db.Productos.AsNoTracking().SingleAsync(p => p.Id == origen.Producto)).DepartamentoId;
        var ficha = new FichaProductoDto(origen.Producto, $"{destinoNombre} rojo", departamento, null, TipoProducto.Mercancia, Impuesto.Iva16, null, true, false,
            [new VarianteFichaDto(null, "", UnidadBase.Pieza, true, [new PresentacionFichaDto(null, "Pieza", 1000, true, [])], [new PrecioFichaDto(null, 1000, 900)])]);
        var editar = await http.PostAsJsonAsync("api/catalogo/productos", new SolicitudGuardarProducto(encargado.UsuarioId, caja.SucursalId, ficha));
        Assert.Equal(HttpStatusCode.BadRequest, editar.StatusCode);
        Assert.Contains(RegistroCatalogo.SeQuedoVacio, await editar.Content.ReadAsStringAsync());
        await using var lectura = servicio.Base();
        var vacio = await lectura.Productos.AsNoTracking().Include(p => p.Variantes).SingleAsync(p => p.Id == origen.Producto);
        Assert.Equal((false, 0), (vacio.Activo, vacio.Variantes.Count));
    }

    [Theory]
    [InlineData("Cuaderno ejemplo 100 hojas blanco", "", "Cuaderno ejemplo 100 hojas", "Blanco")]
    [InlineData("Cuaderno ejemplo", "Raya", "Cuaderno ejemplo 200 hojas", "Raya")]
    [InlineData("Lápiz ejemplo", "", "Lapiz ejemplo", "")]
    public void Propone_las_palabras_que_no_estan_en_el_destino(string origen, string descripcion, string destino, string propuesto) =>
        Assert.Equal(propuesto, RegistroAgrupar.ProponerVariante(origen, descripcion, destino));

    [Theory]
    [InlineData("Cuaderno ejemplo 100 hojas", "Raya", "Cuaderno ejemplo 100 hojas raya")]
    [InlineData("Lápiz ejemplo", "HB", "Lápiz ejemplo HB")]
    [InlineData("Lápiz ejemplo", "", "Lápiz ejemplo")]
    public void Al_separar_propone_el_producto_con_su_variante(string origen, string descripcion, string propuesto) =>
        Assert.Equal(propuesto, RegistroAgrupar.ProponerProducto(origen, descripcion));
}
