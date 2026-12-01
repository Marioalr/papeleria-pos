using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Datos;
using PapeleriaPos.Nucleo.Catalogo;

namespace PapeleriaPos.Pruebas.Datos;

/// <summary>
/// Apagar la bandeja deja una marca que no se pierde (revisión del PR #286, punto 9): «se apagó en el cambio N». Mientras está, y
/// siempre en el modo de prueba, no se manda nada al central.
/// </summary>
public partial class BandejaDelCentralTests
{
    [Fact]
    public async Task Apagarla_con_disparadores_deja_la_marca_del_cambio_en_que_se_apago_y_no_se_envia()
    {
        await EncenderAsync();
        await using (var db = _base.Contexto())
        {
            db.Marcas.Add(new Marca { Nombre = "Pelikan" });
            await db.SaveChangesAsync();
            Assert.Null(await BandejaDelCentral.PorQueNoSeEnviaAsync(db, modoPrueba: false));
        }
        long ultimo;
        await using (var db = _base.Contexto())
        {
            ultimo = await db.PorSubir.MaxAsync(p => p.Cambio);
            Assert.True((await BandejaDelCentral.ApagarAsync(db)).Quitados > 0);
        }

        // Volver a encenderla no quita la marca, ni apagarla otra vez la mueve.
        await EncenderAsync();
        await using (var db = _base.Contexto())
        {
            db.Marcas.Add(new Marca { Nombre = "Azor" });
            await db.SaveChangesAsync();
            await BandejaDelCentral.ApagarAsync(db);
        }
        await using (var db = _base.Contexto())
        {
            Assert.Equal(ultimo, await BandejaDelCentral.ApagadaEnAsync(db));
            Assert.Contains($"cambio {ultimo}", await BandejaDelCentral.PorQueNoSeEnviaAsync(db, modoPrueba: false));
            // Solo la subida completa (paso 5) la quita.
            await BandejaDelCentral.QuitarLaMarcaDeApagadaAsync(db);
            Assert.Null(await BandejaDelCentral.PorQueNoSeEnviaAsync(db, modoPrueba: false));
        }
    }

    [Fact]
    public async Task Apagarla_cuando_no_estaba_puesta_no_deja_marca_y_en_el_modo_de_prueba_no_se_envia()
    {
        await using var db = _base.Contexto();
        Assert.Equal(0, (await BandejaDelCentral.ApagarAsync(db)).Quitados);
        Assert.Null(await BandejaDelCentral.ApagadaEnAsync(db));
        Assert.NotNull(await BandejaDelCentral.PorQueNoSeEnviaAsync(db, modoPrueba: true));
    }

    /// <summary>Al migrar se quitan y se vuelven a poner en el mismo arranque: eso no es apagarla.</summary>
    [Fact]
    public async Task Quitarlos_para_migrar_no_deja_la_marca()
    {
        await EncenderAsync();
        await using var db = _base.Contexto();
        await BandejaDelCentral.AplicarAsync(db, encendida: false);
        await BandejaDelCentral.AplicarAsync(db, encendida: true);
        Assert.Null(await BandejaDelCentral.ApagadaEnAsync(db));
    }
}
