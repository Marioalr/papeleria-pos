using PapeleriaPos.Nucleo.Contratos;

namespace PapeleriaPos.Interfaz;

/// <summary>
/// La copia firmada (auditoría 2, A9-06; docs/propuestas/sesion-y-tls.md, decisión 4): antes de dejar entrar o autorizar sin conexión, la
/// caja revisa con la llave del servicio que guardó al darse de alta que los usuarios y permisos de su copia son los que firmó la caja
/// principal, y que la firma no tiene más de 7 días. Si no cuadra, no usa la copia para eso y lo dice en la franja; vender sigue.
/// </summary>
public sealed partial class Contingencia
{
    /// <summary>Dónde se guarda la firma, junto a la copia.</summary>
    internal const string ClaveFirma = "firma-de-la-copia";

    /// <summary>Cada cuánto se renueva la firma con la caja principal contestando: así la vejez cuenta desde la última vez que se vio.</summary>
    public static readonly TimeSpan RenovarFirma = TimeSpan.FromHours(1);

    private FirmaDeLaCopiaDto? _firma;
    private bool _firmaLeida;

    /// <summary>La huella de los usuarios y permisos de la copia cargada, y de cuál copia es (se calcula una vez por copia).</summary>
    private (Copia Copia, string Huella)? _huellaDeLaCopia;

    /// <summary>
    /// Solo la caja que guardó la llave del servicio (todas las que se dan de alta o estrenan llave por la red cifrada) y que no es la
    /// principal en su misma PC, que no trabaja sin conexión. Sin la llave no hay con qué revisar (las pruebas y la caja de prueba).
    /// </summary>
    private bool RequiereFirma => _conexion.LlaveDelServicio is not null && !_conexion.ServicioEsEstaPc;

    private FirmaDeLaCopiaDto? Firma
    {
        get
        {
            if (!_firmaLeida)
            {
                _firma = LeerAlAbrir<FirmaDeLaCopiaDto>(ClaveFirma);
                _firmaLeida = true;
            }
            return _firma;
        }
    }

    private string HuellaDeLaCopia(Copia copia)
    {
        if (_huellaDeLaCopia is { } guardada && ReferenceEquals(guardada.Copia, copia))
            return guardada.Huella;
        var huella = FirmaDeLaCopia.Huella(copia.Paquete.Usuarios, copia.Paquete.Permisos ?? []);
        _huellaDeLaCopia = (copia, huella);
        return huella;
    }

    /// <summary>Si la firma guardada es de la caja principal, para esta caja y esta copia: la firma, la caja, la base y la huella.</summary>
    private bool FirmaCuadra(FirmaDeLaCopiaDto? firma, Copia? copia) =>
        firma is not null && copia is not null && _conexion.CajaId == firma.CajaId && copia.Paquete.Base == firma.Base
        && HuellaDeLaCopia(copia) == firma.Huella
        && Descubrimiento.FirmaValida(_conexion.LlaveDelServicio, FirmaDeLaCopia.Mensaje(firma.CajaId, firma.Base, firma.FechaUtc, firma.Huella), firma.Firma);

    /// <summary>
    /// Por qué la copia no sirve para decidir sin conexión quién entra o autoriza; vacío si sirve (o si esta caja no la revisa). Lo dice la
    /// franja sin conexión.
    /// </summary>
    public string? CopiaSinFirma
    {
        get
        {
            if (!RequiereFirma || CopiaCargada() is not { } copia)
                return null;
            var firma = Firma;
            if (!FirmaCuadra(firma, copia))
                return "La copia de esta caja no cuadra con la firma de la caja principal: sin conexión no entra ni autoriza nadie. Se arregla sola al volver la conexión.";
            if (Ahora - firma!.FechaUtc > FirmaDeLaCopia.Vejez)
                return "Esta caja lleva más de 7 días sin la caja principal: sigue vendiendo, pero sin conexión ya no entra nadie nuevo.";
            return null;
        }
    }

    /// <summary>Antes de decidir con la copia quién entra o autoriza sin conexión.</summary>
    private void RevisarLaFirma()
    {
        if (CopiaSinFirma is { } porque)
            throw new InvalidOperationException(porque);
    }

    /// <summary>
    /// Con la caja principal contestando: pide la firma si no tiene, si ya no cuadra con su copia (cambió un usuario, un PIN, un permiso)
    /// o cada <see cref="RenovarFirma"/>. Una que no cuadra no se guarda. Si no contesta, sigue con la que tenía.
    /// </summary>
    private async Task FirmaAlDiaAsync()
    {
        if (!RequiereFirma || _conexion.CajaId is not { } caja || CopiaCargada() is not { } copia)
            return;
        var antes = Firma;
        if (antes is not null && FirmaCuadra(antes, copia) && Ahora - antes.FechaUtc < RenovarFirma)
            return;
        FirmaDeLaCopiaDto? nueva;
        try
        {
            nueva = await _http.GetAsync<FirmaDeLaCopiaDto>(FirmaDeLaCopia.Ruta(caja), espera: EsperaSubida);
        }
        catch (ErrorCaja)
        {
            // Una caja principal de antes (no la tiene) o no contestó: la siguiente vuelta.
            return;
        }
        // Una firma que no cuadra con esta copia (la copia cambió mientras tanto): la siguiente vuelta, con la copia al día.
        if (!FirmaCuadra(nueva, copia))
            return;
        _firma = nueva;
        _firmaLeida = true;
        await _almacen.EscribirAsync(l => l.Guardar(ClaveFirma, nueva), "la firma de la copia");
        Cambio?.Invoke();
    }
}
