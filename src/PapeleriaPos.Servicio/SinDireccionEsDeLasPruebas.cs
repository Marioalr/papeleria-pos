namespace PapeleriaPos.Servicio;

/// <summary>
/// La marca que solo registra el anfitrión de las pruebas (FabricaDePrueba, en tests/): con ella, una petición sin dirección es una llamada
/// dentro del mismo proceso, y cuenta como desde esta PC y sin el filtro de la sesión (<see cref="SesionEnLasRutas.Fabrica"/>,
/// <see cref="SeguridadCajas.SinDireccionDeLasPruebas"/>). El servicio de verdad nunca la registra (una prueba lo revisa): ahí una petición
/// sin dirección (otro transporte que no sea TCP) no es de esta PC ni se salta nada. Cerrado por omisión (auditoría 2, 2G).
/// </summary>
public sealed class SinDireccionEsDeLasPruebas;
