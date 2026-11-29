using PapeleriaPos.Nucleo.Imagenes;

namespace PapeleriaPos.Pruebas.Nucleo;

/// <summary>
/// El recorte para fotos de documento: centrado en la cara, con aire arriba de la cabeza y los hombros abajo, encontrando la cabeza en la
/// máscara de la persona (se ensancha, se angosta en el cuello y se vuelve a ensanchar en los hombros).
/// </summary>
public class RecorteDeDocumentoTests
{
    /// <summary>Una «persona» de frente: cabeza (elipse), cuello y hombros hasta abajo.</summary>
    private static byte[] Persona(int ancho, int alto, int cx, int coronilla, int altoDeCabeza, bool conCuello = true)
    {
        var alfa = new byte[ancho * alto];
        var anchoDeCabeza = altoDeCabeza * 0.75;
        var cy = coronilla + altoDeCabeza / 2.0;
        var barbilla = coronilla + altoDeCabeza;
        for (var y = 0; y < alto; y++)
        {
            for (var x = 0; x < ancho; x++)
            {
                var dx = (x - cx) / (anchoDeCabeza / 2);
                var dy = (y - cy) / (altoDeCabeza / 2.0);
                var enCabeza = dx * dx + dy * dy <= 1;
                var enCuello = conCuello && y >= barbilla - 5 && y < barbilla + altoDeCabeza * 0.2 && Math.Abs(x - cx) <= anchoDeCabeza * 0.3;
                var enHombros = y >= barbilla + altoDeCabeza * 0.2 && Math.Abs(x - cx) <= anchoDeCabeza * 1.6;
                if (enCabeza || enCuello || enHombros)
                    alfa[y * ancho + x] = 255;
            }
        }
        return alfa;
    }

    [Fact]
    public void Encuentra_la_cabeza_hasta_el_cuello()
    {
        var alfa = Persona(400, 500, 210, 80, 160);
        var c = RecorteDeDocumento.Cabeza(alfa, 400, 500)!.Value;
        Assert.InRange(c.Arriba, 80, 82); // la punta de la elipse es más angosta que lo mínimo
        Assert.InRange(c.Alto, 140, 200);
        Assert.InRange(c.CentroX, 205, 215);
    }

    [Fact]
    public void El_recorte_deja_la_cabeza_al_centro_con_aire_arriba_y_la_proporcion_de_la_medida()
    {
        var alfa = Persona(400, 500, 210, 80, 160);
        var medida = new MedidaDeDocumento("Infantil", 2.5, 3);
        var r = RecorteDeDocumento.CentradoEnLaCara(alfa, 400, 500, medida.Aspecto);
        Assert.Equal(medida.Aspecto, r.Ancho / r.Alto, 3);
        Assert.InRange(r.X + r.Ancho / 2, 205, 215);
        // La coronilla queda a una décima del borde de arriba, y la cabeza ocupa más o menos la mitad de la foto.
        Assert.InRange(r.Y - (80 - RecorteDeDocumento.AireArriba * r.Alto), 0, 2);
        Assert.InRange(160 / r.Alto, 0.45, 0.65);
    }

    [Fact]
    public void Sin_cuello_claro_calcula_la_cabeza_por_lo_ancho()
    {
        // El pelo hasta los hombros: no se angosta.
        var alfa = Persona(400, 500, 200, 60, 160, conCuello: false);
        var c = RecorteDeDocumento.Cabeza(alfa, 400, 500)!.Value;
        Assert.InRange(c.Arriba, 60, 62);
        Assert.InRange(c.Alto, 120, 260);
    }

    [Fact]
    public void De_cerca_el_recorte_no_se_pasa_de_abajo_ni_de_los_lados()
    {
        // Una selfie muy de cerca: la cabeza ocupa casi toda la foto.
        var alfa = Persona(300, 360, 150, 20, 260);
        var r = RecorteDeDocumento.CentradoEnLaCara(alfa, 300, 360, 2.5 / 3);
        Assert.True(r.Y + r.Alto <= 360.001, $"abajo {r.Y + r.Alto}");
        Assert.True(r.X >= 0 && r.X + r.Ancho <= 300.001, $"de {r.X} a {r.X + r.Ancho}");
        Assert.Equal(2.5 / 3, r.Ancho / r.Alto, 3);
    }

    [Fact]
    public void Sin_persona_el_recorte_va_al_centro()
    {
        var r = RecorteDeDocumento.CentradoEnLaCara(new byte[100 * 100], 100, 100, 0.5);
        Assert.Equal(new Recorte(25, 0, 50, 100), r);
    }

    [Fact]
    public void Mover_y_escalar_no_cambian_la_proporcion()
    {
        var r = new Recorte(10, 20, 50, 60);
        Assert.Equal(new Recorte(15, 17, 50, 60), r.Mover(5, -3));
        var g = r.Escalar(2);
        Assert.Equal(new Recorte(-15, -10, 100, 120), g);
    }

    [Fact]
    public void Dice_cuantos_puntos_por_pulgada_da_la_medida()
    {
        var medida = new MedidaDeDocumento("Infantil", 2.5, 3);
        Assert.Equal(300, RecorteDeDocumento.PuntosPorPulgada(new Recorte(0, 0, 295.3, 354.33), medida), 0);
    }

    [Theory]
    [InlineData("Infantil", 2.5, 3, true)]
    [InlineData("", 2.5, 3, false)]
    [InlineData("Chica", 0.2, 3, false)]
    [InlineData("Enorme", 2.5, 40, false)]
    public void Medidas_validas(string nombre, double ancho, double alto, bool valida) =>
        Assert.Equal(valida, new MedidaDeDocumento(nombre, ancho, alto).EsValida);

    [Fact]
    public void Los_ajustes_recuerdan_la_medida_por_nombre_y_limitan_las_copias()
    {
        var a = new AjustesDeQuitarFondo { Medida = "Credencial" };
        Assert.Equal(new MedidaDeDocumento("Credencial", 3.5, 4.5), a.MedidaElegida);
        Assert.Null((a with { Medida = "No existe" }).MedidaElegida);
        Assert.Equal(AjustesDeQuitarFondo.CopiasMaximas, a.ConCopias(99).Copias);
        Assert.Equal(1, a.ConCopias(0).Copias);
        Assert.Equal("fondo blanco, Credencial · 3.5 × 4.5 cm, tira de 6", a.ConCopias(6).Resumen());
    }
}
