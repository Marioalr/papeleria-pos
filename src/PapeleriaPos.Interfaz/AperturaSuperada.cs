namespace PapeleriaPos.Interfaz;

/// <summary>
/// Una apertura del panel que otra apertura o un cierre dejaron atrás (F1, 2026-12-09): el trámite se terminó mientras el panel abría y
/// se pidió otro, o solo se terminó. No dejó nada en la pantalla ni le dijo nada a su trámite. Nunca regresa normal: así el trámite no
/// queda creyendo que abrió (ni cierra después el panel de otro).
/// </summary>
/// <param name="donde">En qué espera se supo: el cierre del de antes, crear el navegador, o arrancar el panel.</param>
public sealed class AperturaSuperada(string donde) : OperationCanceledException($"Otra apertura del panel o un cierre la dejó atrás ({donde}).")
{
    public string Donde { get; } = donde;
}
