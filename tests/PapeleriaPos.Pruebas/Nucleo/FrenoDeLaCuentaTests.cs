using PapeleriaPos.Nucleo.Usuarios;

namespace PapeleriaPos.Pruebas.Nucleo;

/// <summary>
/// El freno de la cuenta (auditoría 2, A6-18): cinco PIN malos y la cuenta espera; cada bloqueo seguido espera el doble (5, 10, 20…
/// minutos) hasta 4 horas, desde cualquier aparato. Vuelve a la primera espera con el PIN bueno, con un PIN nuevo o a un día sin bloquearse.
/// </summary>
public class FrenoDeLaCuentaTests
{
    private static readonly DateTime Inicio = new(2026, 12, 5, 18, 0, 0, DateTimeKind.Utc);

    private static Usuario ConPin()
    {
        var usuario = new Usuario { Nombre = "Usuario de prueba", NombreUsuario = "prueba" };
        usuario.EstablecerPin("4821");
        return usuario;
    }

    /// <summary>Cinco PIN malos seguidos, a esa hora: el quinto bloquea. Regresa cuánto espera la cuenta.</summary>
    private static TimeSpan Bloquear(Usuario usuario, DateTime ahora)
    {
        for (var i = 0; i < Usuario.IntentosPermitidos - 1; i++)
            Assert.Equal(ResultadoPin.Incorrecto, usuario.VerificarPin("0000", ahora));
        Assert.Equal(ResultadoPin.Bloqueado, usuario.VerificarPin("0000", ahora));
        return usuario.BloqueadoHastaUtc!.Value - ahora;
    }

    [Fact]
    public void Cada_bloqueo_seguido_espera_el_doble_hasta_cuatro_horas()
    {
        var usuario = ConPin();
        var ahora = Inicio;
        var esperas = new List<TimeSpan>();
        for (var i = 0; i < 9; i++)
        {
            var espera = Bloquear(usuario, ahora);
            esperas.Add(espera);
            // Mientras espera, ni con el bueno.
            Assert.Equal(ResultadoPin.Bloqueado, usuario.VerificarPin("4821", ahora + espera - TimeSpan.FromSeconds(1)));
            ahora += espera;
        }

        Assert.Equal(new[] { 5, 10, 20, 40, 80, 160, 240, 240, 240 }.Select(m => TimeSpan.FromMinutes(m)), esperas);
        // Lo de esta vuelta sigue diciendo «te quedan N intentos».
        Assert.Equal(ResultadoPin.Incorrecto, usuario.VerificarPin("0000", ahora));
        Assert.Equal(1, usuario.IntentosFallidos);
    }

    [Fact]
    public void Con_el_pin_bueno_o_uno_nuevo_vuelve_a_la_primera_espera()
    {
        var usuario = ConPin();
        var ahora = Inicio;
        ahora += Bloquear(usuario, ahora);
        ahora += Bloquear(usuario, ahora);
        Assert.Equal(2, usuario.Bloqueos);

        Assert.Equal(ResultadoPin.Correcto, usuario.VerificarPin("4821", ahora));
        Assert.Equal((0, 0), (usuario.IntentosFallidos, usuario.Bloqueos));
        ahora += Bloquear(usuario, ahora);
        Assert.Equal(TimeSpan.FromMinutes(10), Bloquear(usuario, ahora));

        usuario.EstablecerPin("5932");
        Assert.Equal(TimeSpan.FromMinutes(5), Bloquear(usuario, ahora));
    }

    [Fact]
    public void Un_dia_sin_bloquearse_vuelve_a_la_primera_espera()
    {
        var usuario = ConPin();
        var ahora = Inicio;
        for (var i = 0; i < 4; i++)
            ahora += Bloquear(usuario, ahora);
        Assert.Equal(4, usuario.Bloqueos);

        // Poco antes de un día desde la última espera, sigue creciendo; a un día, empieza otra vez.
        Assert.Equal(TimeSpan.FromMinutes(80), Bloquear(usuario, ahora + Usuario.Olvido - TimeSpan.FromMinutes(1)));
        ahora = usuario.BloqueadoHastaUtc!.Value + Usuario.Olvido;
        Assert.Equal(ResultadoPin.Incorrecto, usuario.VerificarPin("0000", ahora));
        Assert.Equal((1, 0), (usuario.IntentosFallidos, usuario.Bloqueos));
        for (var i = 0; i < Usuario.IntentosPermitidos - 2; i++)
            Assert.Equal(ResultadoPin.Incorrecto, usuario.VerificarPin("0000", ahora));
        Assert.Equal(ResultadoPin.Bloqueado, usuario.VerificarPin("0000", ahora));
        Assert.Equal(TimeSpan.FromMinutes(5), usuario.BloqueadoHastaUtc!.Value - ahora);
    }
}
