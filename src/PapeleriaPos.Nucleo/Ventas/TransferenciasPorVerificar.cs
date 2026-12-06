namespace PapeleriaPos.Nucleo.Ventas;

/// <summary>
/// Cuánto esperan las transferencias por verificar (auditoría 2, A13-01; decisión D4 del dueño, 2026-12-03: «avisan a los 2 días y nunca
/// desaparecen de la lista»). Lo usan el servicio (el aviso del «!» y la lista) y la ventana «Verificar transferencias».
/// </summary>
public static class TransferenciasPorVerificar
{
    /// <summary>Lo que espera una transferencia por verificar antes de que la caja avise.</summary>
    public const int DiasParaAvisar = 2;

    /// <summary>Lo que se quedan en la lista las ya revisadas; las por verificar se quedan siempre.</summary>
    public const int DiasEnLaLista = 30;
}
