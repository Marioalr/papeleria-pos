using PapeleriaPos.Interfaz;

namespace PapeleriaPos.Pruebas.Interfaz;

/// <summary>
/// El panel de herramientas (docs/propuestas/quitar-fondo-interfaz.md; el dueño, 2026-11-28: un solo atajo y se escoge la herramienta):
/// cada herramienta con su letra fija, «Quitar fondo» solo con una imagen copiada, y mientras se junta, terminar ya elegido.
/// </summary>
public class PanelDeHerramientasTests
{
    [Fact]
    public void Sin_junta_salen_juntar_capturas_y_quitar_fondo_con_su_letra()
    {
        var lista = HerramientasDelPanel.Lista(EstadoDeLaJunta.Nada, 0, LoCopiado.Imagen);
        Assert.Equal([("J", HerramientasDelPanel.Juntar), ("C", HerramientasDelPanel.Capturas), ("F", HerramientasDelPanel.Fondo)],
            lista.Select(h => (h.Tecla, h.Id)));
        Assert.All(lista, h => Assert.False(h.Apagada));
    }

    [Theory]
    [InlineData(LoCopiado.Nada)]
    [InlineData(LoCopiado.Otro)]
    public void Sin_imagen_copiada_quitar_fondo_sale_apagada_y_su_letra_no_hace_nada(LoCopiado copiado)
    {
        var lista = HerramientasDelPanel.Lista(EstadoDeLaJunta.Nada, 0, copiado);
        var fondo = Assert.Single(lista, h => h.Id == HerramientasDelPanel.Fondo);
        Assert.True(fondo.Apagada);
        Assert.Equal("Copia una foto en WhatsApp primero", fondo.Ayuda);
        Assert.Null(HerramientasDelPanel.PorTecla(lista, "F", 0));
        Assert.Null(HerramientasDelPanel.PorTecla(lista, "f", 0));
    }

    [Fact]
    public void La_letra_abre_directo_sin_importar_mayusculas()
    {
        var lista = HerramientasDelPanel.Lista(EstadoDeLaJunta.Nada, 0, LoCopiado.Imagen);
        Assert.Equal(HerramientasDelPanel.Fondo, HerramientasDelPanel.PorTecla(lista, "f", 0)?.Id);
        Assert.Equal(HerramientasDelPanel.Juntar, HerramientasDelPanel.PorTecla(lista, "J", 1)?.Id);
        Assert.Null(HerramientasDelPanel.PorTecla(lista, "Q", 0));
        // Enter: la elegida.
        Assert.Equal(HerramientasDelPanel.Fondo, HerramientasDelPanel.PorTecla(lista, "Enter", 2)?.Id);
    }

    [Fact]
    public void Mientras_se_junta_terminar_sale_elegido_y_Supr_cancela()
    {
        var lista = HerramientasDelPanel.Lista(EstadoDeLaJunta.Juntando, 7, LoCopiado.Imagen);
        Assert.Equal([HerramientasDelPanel.Terminar, HerramientasDelPanel.CancelarJunta, HerramientasDelPanel.Fondo], lista.Select(h => h.Id));
        Assert.Equal("Terminar de juntar · 7 imágenes", lista[0].Nombre);
        Assert.Equal("Se borran las 7 juntadas", lista[1].Ayuda);
        Assert.True(lista[1].Peligro);
        // Aunque la última que se usó sea quitar fondo: Ctrl+Alt+H y Enter terminan.
        var elegida = HerramientasDelPanel.ElegidaAlAbrir(lista, HerramientasDelPanel.Fondo);
        Assert.Equal(HerramientasDelPanel.Terminar, HerramientasDelPanel.PorTecla(lista, "Enter", elegida)?.Id);
        Assert.Equal(HerramientasDelPanel.CancelarJunta, HerramientasDelPanel.PorTecla(lista, "Delete", elegida)?.Id);
        // La J ya no está mientras se junta (no se empieza otra encima).
        Assert.Null(HerramientasDelPanel.PorTecla(lista, "J", elegida));
    }

    [Fact]
    public void Con_lo_juntado_de_hace_un_rato_se_puede_ver_o_empezar_de_nuevo()
    {
        var lista = HerramientasDelPanel.Lista(EstadoDeLaJunta.Copiadas, 3, LoCopiado.Nada);
        Assert.Equal([HerramientasDelPanel.VerJuntadas, HerramientasDelPanel.Juntar, HerramientasDelPanel.Capturas, HerramientasDelPanel.Fondo], lista.Select(h => h.Id));
        Assert.Equal("Ver las juntadas · 3 imágenes", lista[0].Nombre);
        Assert.Equal(HerramientasDelPanel.VerJuntadas, HerramientasDelPanel.PorTecla(lista, "v", 0)?.Id);
    }

    [Fact]
    public void Al_abrir_sale_elegida_la_ultima_que_se_uso_si_se_puede()
    {
        var conImagen = HerramientasDelPanel.Lista(EstadoDeLaJunta.Nada, 0, LoCopiado.Imagen);
        Assert.Equal(2, HerramientasDelPanel.ElegidaAlAbrir(conImagen, HerramientasDelPanel.Fondo));
        Assert.Equal(1, HerramientasDelPanel.ElegidaAlAbrir(conImagen, HerramientasDelPanel.Capturas));
        Assert.Equal(0, HerramientasDelPanel.ElegidaAlAbrir(conImagen, HerramientasDelPanel.Juntar));
        Assert.Equal(0, HerramientasDelPanel.ElegidaAlAbrir(conImagen, null));
        // Quitar fondo apagada (sin imagen): sale juntar.
        var sinImagen = HerramientasDelPanel.Lista(EstadoDeLaJunta.Nada, 0, LoCopiado.Nada);
        Assert.Equal(0, HerramientasDelPanel.ElegidaAlAbrir(sinImagen, HerramientasDelPanel.Fondo));
    }

    [Fact]
    public void Las_flechas_se_saltan_las_apagadas_y_dan_la_vuelta()
    {
        var lista = HerramientasDelPanel.Lista(EstadoDeLaJunta.Juntando, 2, LoCopiado.Nada);
        Assert.Equal(1, HerramientasDelPanel.Mover(lista, 0, +1));
        Assert.Equal(0, HerramientasDelPanel.Mover(lista, 1, +1)); // la 2 (quitar fondo) está apagada
        Assert.Equal(1, HerramientasDelPanel.Mover(lista, 0, -1));
    }

    [Fact]
    public void Lo_copiado_se_dice_arriba()
    {
        Assert.Equal("Imagen · 1080 × 1350", HerramientasDelPanel.TextoDelPortapapeles(LoCopiado.Imagen, 1080, 1350));
        Assert.Equal("Nada", HerramientasDelPanel.TextoDelPortapapeles(LoCopiado.Nada));
        Assert.StartsWith("Texto", HerramientasDelPanel.TextoDelPortapapeles(LoCopiado.Otro));
    }

    [Fact]
    public void Con_la_ventanita_minimizada_solo_se_puede_regresar_y_sale_elegido()
    {
        // Con «juntar» como la última usada: antes, Enter empezaba de nuevo y borraba lo juntado.
        var lista = HerramientasDelPanel.Lista(EstadoDeLaJunta.Juntadas, 4, LoCopiado.Nada, ventanitaAbierta: true);
        Assert.Equal([HerramientasDelPanel.VerJuntadas, HerramientasDelPanel.Fondo], lista.Select(h => h.Id));
        Assert.Equal("Regresar a las juntadas · 4 imágenes", lista[0].Nombre);
        var elegida = HerramientasDelPanel.ElegidaAlAbrir(lista, HerramientasDelPanel.Juntar);
        Assert.Equal(HerramientasDelPanel.VerJuntadas, lista[elegida].Id);
        Assert.Null(HerramientasDelPanel.PorTecla(lista, "J", elegida));
    }

    [Fact]
    public void Con_una_captura_copiada_sale_elegida_capturas_y_dice_que_es_captura()
    {
        var lista = HerramientasDelPanel.Lista(EstadoDeLaJunta.Nada, 0, LoCopiado.Captura);
        Assert.Equal([HerramientasDelPanel.Juntar, HerramientasDelPanel.Capturas, HerramientasDelPanel.Fondo], lista.Select(h => h.Id));
        Assert.False(lista[2].Apagada);
        Assert.StartsWith("Empieza con la que copiaste", lista[1].Ayuda);
        Assert.Equal(1, HerramientasDelPanel.ElegidaAlAbrir(lista, HerramientasDelPanel.Juntar, LoCopiado.Captura));
        Assert.Equal(HerramientasDelPanel.Capturas, HerramientasDelPanel.PorTecla(lista, "c", 0)?.Id);
        Assert.Equal("Captura de pantalla · 1080 × 2400", HerramientasDelPanel.TextoDelPortapapeles(LoCopiado.Captura, 1080, 2400));
        // Con una foto, la de siempre.
        var conFoto = HerramientasDelPanel.Lista(EstadoDeLaJunta.Nada, 0, LoCopiado.Imagen);
        Assert.Equal(0, HerramientasDelPanel.ElegidaAlAbrir(conFoto, HerramientasDelPanel.Juntar, LoCopiado.Imagen));
    }

    [Fact]
    public void Juntando_capturas_los_textos_dicen_capturas()
    {
        var lista = HerramientasDelPanel.Lista(EstadoDeLaJunta.Juntando, 3, LoCopiado.Nada, sonCapturas: true);
        Assert.Equal("Terminar de juntar · 3 capturas", lista[0].Nombre);
    }
}
