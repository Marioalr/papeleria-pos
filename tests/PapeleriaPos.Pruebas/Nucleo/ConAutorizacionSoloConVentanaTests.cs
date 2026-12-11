using System.Text.RegularExpressions;
using PapeleriaPos.Nucleo.Control;
using PapeleriaPos.Pruebas.Instalacion;

namespace PapeleriaPos.Pruebas.Nucleo;

/// <summary>
/// «Con autorización» solo donde la caja tiene la ventana para pedirla (auditoría 2, A9-05): en las demás acciones es «Puede» o «No», y lo
/// que ya estaba guardado así se lee como funcionaba.
/// </summary>
public class ConAutorizacionSoloConVentanaTests
{
    /// <summary>
    /// Las pantallas cuya ventana para autorizar no dice su acción escrita (la toma de lo que se estaba haciendo): qué acciones abren ahí.
    /// Si una pantalla nueva hace lo mismo, esta prueba la pide aquí.
    /// </summary>
    private static readonly Dictionary<string, AccionControlada[]> Variables = new()
    {
        ["DevolverCancelar.razor"] = [AccionControlada.Devolucion, AccionControlada.CancelarTicket],
    };

    /// <summary>Las acciones de cada <c>&lt;AutorizarAccion&gt;</c> de las pantallas.</summary>
    private static Dictionary<AccionControlada, List<string>> AccionesDeLasVentanas()
    {
        var src = Path.Combine(ServicioJsonTests.RaizDelRepositorio(), "src");
        var acciones = new Dictionary<AccionControlada, List<string>>();
        void Agregar(AccionControlada accion, string archivo)
        {
            if (!acciones.TryGetValue(accion, out var donde))
                acciones[accion] = donde = [];
            donde.Add(archivo);
        }
        foreach (var ruta in Directory.EnumerateFiles(src, "*.razor", SearchOption.AllDirectories).Where(r => !r.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")))
        {
            var texto = File.ReadAllText(ruta);
            var archivo = Path.GetFileName(ruta);
            foreach (Match ventana in Regex.Matches(texto, @"<AutorizarAccion\b[^>]*?\sAccion=""([^""]+)"""))
            {
                var valor = ventana.Groups[1].Value;
                if (Regex.Match(valor, @"^AccionControlada\.(\w+)$") is { Success: true } escrita)
                {
                    Agregar(Enum.Parse<AccionControlada>(escrita.Groups[1].Value), archivo);
                    continue;
                }
                // La toma de lo pendiente: lo que dice el primer argumento de cada «new Pendiente(…».
                var pendientes = Regex.Matches(texto, @"new Pendiente\(([^,]+),").SelectMany(m => Regex.Matches(m.Groups[1].Value, @"AccionControlada\.(\w+)"))
                    .Select(m => Enum.Parse<AccionControlada>(m.Groups[1].Value)).ToList();
                if (pendientes.Count == 0)
                    pendientes = Variables.TryGetValue(archivo, out var conocidas) ? [.. conocidas]
                        : throw new Xunit.Sdk.XunitException($"{archivo}: la ventana para autorizar no dice su acción; agrégala a Variables.");
                foreach (var accion in pendientes)
                    Agregar(accion, archivo);
            }
        }
        return acciones;
    }

    [Fact]
    public void Cada_ventana_para_autorizar_es_de_una_accion_que_la_ofrece_y_al_reves()
    {
        var deLasVentanas = AccionesDeLasVentanas();

        Assert.All(deLasVentanas, a => Assert.True(Permisos.ConVentanaDeAutorizacion(a.Key), $"{a.Key} tiene ventana en {string.Join(", ", a.Value)}"));
        Assert.Equal(Permisos.Acciones.Where(Permisos.ConVentanaDeAutorizacion).Order(), deLasVentanas.Keys.Order());
        // En «Usuarios y permisos», las demás solo tienen «Puede» y «No».
        Assert.Equal(11, Permisos.EnPantalla.Count(a => !Permisos.SoloPuedeONo(a)));
    }

    [Fact]
    public void Lo_guardado_con_autorizacion_donde_no_hay_ventana_se_lee_como_funcionaba()
    {
        var guardado = new PermisosDeUsuario(Permisos.Acciones.Select(a => new Permiso(a, NivelPermiso.RequiereAutorizacion, PideMotivo: true)));

        // «Quitar un producto» la caja lo quitaba sin pedir nada: sigue en «Puede», ahora con su renglón en la bitácora.
        Assert.Equal(new Permiso(AccionControlada.QuitarProducto, NivelPermiso.Permitido, PideMotivo: true), guardado.De(AccionControlada.QuitarProducto));
        // Las demás sin ventana, «No», con el mensaje de «No» (que entre quien puede), no con uno que promete una autorización.
        Assert.All(Permisos.Acciones.Where(a => Permisos.SoloPuedeONo(a) && a != AccionControlada.QuitarProducto),
            a => Assert.Equal(NivelPermiso.NoPermitido, Permisos.Evaluar(guardado, a).Nivel));
        Assert.All(new[] { AccionControlada.ArticuloComun, AccionControlada.Reimprimir, AccionControlada.SalidaEfectivo, AccionControlada.EditarCatalogo },
            a => Assert.Equal(NivelPermiso.NoPermitido, guardado.De(a).Nivel));
        // Las que sí tienen ventana se quedan como estaban.
        Assert.All(Permisos.Acciones.Where(Permisos.ConVentanaDeAutorizacion),
            a => Assert.Equal(NivelPermiso.RequiereAutorizacion, guardado.De(a).Nivel));
    }
}
