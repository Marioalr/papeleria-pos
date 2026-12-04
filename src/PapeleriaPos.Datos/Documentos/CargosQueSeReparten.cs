using System.Text.Json;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Contratos;

namespace PapeleriaPos.Datos.Documentos;

/// <summary>
/// Un cargo que un proveedor agrega a sus facturas como un concepto aparte y que es parte del costo de la mercancía
/// (<see cref="CargoRepartidoDto"/>). Va en la configuración de la PC que recibe (servicio.json, sección
/// <see cref="CargosQueSeReparten.Seccion"/>), no en el código: es de un proveedor.
/// <code>
/// "Recibir": { "CargosQueSeReparten": [ { "Concepto": "NOMBRE DEL CARGO", "Porcentaje": 1.5 } ] }
/// </code>
/// </summary>
public sealed class CargoQueSeReparte
{
    /// <summary>La descripción del concepto, completa; se compara sin importar mayúsculas, acentos ni espacios de más.</summary>
    public string Concepto { get; set; } = "";

    /// <summary>Lo que suele ser del costo de los productos, en por ciento (1.5 = 1.5 %): si la factura trae otro, se avisa. Vacío: no se revisa.
    /// Solo sirve para avisar: lo que se reparte es lo que cobra la factura, así que si el proveedor lo cambia el costo sale bien igual.</summary>
    public decimal? Porcentaje { get; set; }
}

/// <summary>
/// Reparte en el costo de los productos los cargos de <see cref="CargoQueSeReparte"/> que trae una factura (dueño, 2026-12-03). Se
/// reconoce el cargo en la factura en lugar de sumar siempre el porcentaje: en las promociones el proveedor no lo cobra, y sumarlo
/// inflaría el costo.
/// <list type="bullet">
/// <item>Lo que se reparte es lo que se paga por el cargo, con la regla del costo de los productos (<see cref="LectorCfdi"/>): importe −
/// descuento + impuestos trasladados.</item>
/// <item>Se reparte entre los renglones de mercancía en proporción a lo que cobra cada uno sin impuestos (importe − descuento), que es
/// sobre lo que el proveedor calcula el cargo: al costo de cada producto con IVA le sube el mismo porcentaje (a uno sin IVA, ese porcentaje
/// más el IVA de su parte del cargo, que también se paga). Los servicios (el flete) siguen sin tomarse.</item>
/// <item>Ningún centavo se pierde ni se duplica: cada parte se redondea hacia abajo y lo que sobra (menos de un centavo por renglón)
/// va al renglón que más cobra. La suma de lo repartido es lo que cobra el cargo.</item>
/// <item>Sin el cargo en la factura, o con el cargo en cero (una promoción), no se suma nada. El cargo no es un renglón: no se empareja
/// con un producto ni entra al inventario.</item>
/// </list>
/// Lo repartido se guarda con los avisos del documento (<see cref="PapeleriaPos.Nucleo.Inventario.CompraDocumento.Avisos"/>, en un
/// renglón propio: <see cref="ParaGuardar"/>) para mostrarlo cada vez que se abre la factura.
/// </summary>
public static class CargosQueSeReparten
{
    /// <summary>Dónde van en la configuración de la PC.</summary>
    public const string Seccion = "Recibir:CargosQueSeReparten";

    /// <summary>El principio del renglón de los avisos del documento que guarda lo repartido (nunca empieza así un aviso).</summary>
    private const string Marca = "[cargo repartido] ";

    /// <summary>
    /// Las líneas de la factura sin los conceptos del cargo y con su parte sumada al importe de cada renglón de mercancía, y lo que se
    /// repartió. Sin cargos configurados, o si la factura no trae ninguno, las líneas como estaban y nada repartido.
    /// </summary>
    public static (IReadOnlyList<LineaLeida> Lineas, CargoRepartidoDto? Cargo) Repartir(IReadOnlyList<LineaLeida> lineas, IReadOnlyList<CargoQueSeReparte>? cargos)
    {
        var buscados = (cargos ?? []).Where(c => !string.IsNullOrWhiteSpace(c.Concepto)).ToList();
        CargoQueSeReparte? Cargo(LineaLeida l) => buscados.FirstOrDefault(c => Texto.Normalizar(c.Concepto) == Texto.Normalizar(l.Descripcion));
        var delCargo = lineas.Where(l => Cargo(l) is not null).ToList();
        if (delCargo.Count == 0)
            return (lineas, null);

        // Dos cargos configurados distintos en la misma factura no se esperan (hoy hay uno). Si pasa, se reparten juntos: la línea los
        // nombra a todos, y lo de siempre es la suma de sus porcentajes (si a uno le falta, no se revisa).
        var porCargo = delCargo.GroupBy(l => Cargo(l)!).ToList();
        var esperado = porCargo.All(g => g.Key.Porcentaje is not null) ? porCargo.Sum(g => g.Key.Porcentaje) : null;
        var concepto = string.Join("» y «", porCargo.Select(g => g.First().Descripcion.Trim()));
        var resto = lineas.Where(l => Cargo(l) is null).ToList();
        static long Peso(LineaLeida l) => Math.Max(0, l.BaseCentavos ?? l.ImporteCentavos);
        var mercancia = Enumerable.Range(0, resto.Count).Where(i => !resto[i].Servicio && Peso(resto[i]) > 0).ToList();
        var importe = delCargo.Sum(l => l.ImporteCentavos);
        var pesoTotal = mercancia.Sum(i => Peso(resto[i]));
        if (importe <= 0 || pesoTotal <= 0)
            return (resto, new CargoRepartidoDto(concepto, Math.Max(0, importe), 0, 0, esperado));

        var partes = mercancia.ToDictionary(i => i, i => (long)((Int128)importe * Peso(resto[i]) / pesoTotal));
        // Los centavos que sobran del redondeo, al que más cobra (el primero, si hay dos iguales).
        var mayor = mercancia.OrderByDescending(i => Peso(resto[i])).ThenBy(i => i).First();
        partes[mayor] += importe - partes.Values.Sum();
        var repartidas = resto.Select((l, i) => partes.TryGetValue(i, out var parte) ? l with { ImporteCentavos = l.ImporteCentavos + parte } : l).ToList();
        var porcentaje = Math.Round(100m * delCargo.Sum(l => Math.Max(0, l.BaseCentavos ?? l.ImporteCentavos)) / pesoTotal, 4, MidpointRounding.AwayFromZero);
        return (repartidas, new CargoRepartidoDto(concepto, importe, mercancia.Count, porcentaje, esperado));
    }

    /// <summary>El renglón de los avisos del documento que guarda lo repartido.</summary>
    public static string ParaGuardar(CargoRepartidoDto cargo) => Marca + JsonSerializer.Serialize(cargo);

    /// <summary>Los avisos del documento como se guardaron, y lo repartido aparte (si hubo).</summary>
    public static (IReadOnlyList<string> Avisos, CargoRepartidoDto? Cargo) Separar(string? avisosDelDocumento)
    {
        var avisos = new List<string>();
        CargoRepartidoDto? cargo = null;
        foreach (var renglon in avisosDelDocumento?.Split('\n', StringSplitOptions.RemoveEmptyEntries) ?? [])
        {
            if (!renglon.StartsWith(Marca, StringComparison.Ordinal))
                avisos.Add(renglon);
            else if (cargo is null)
            {
                try
                {
                    cargo = JsonSerializer.Deserialize<CargoRepartidoDto>(renglon[Marca.Length..]);
                }
                catch (JsonException)
                {
                    // Uno que no se entiende no tumba la factura: no se muestra.
                }
            }
        }
        return (avisos, cargo);
    }

    /// <summary>Los avisos del documento como texto: lo repartido primero (con su aviso del porcentaje, si lo hay) y los demás.</summary>
    public static IReadOnlyList<string> ComoTexto(string? avisosDelDocumento)
    {
        var (avisos, cargo) = Separar(avisosDelDocumento);
        return cargo is null ? avisos : [cargo.Linea(), .. cargo.Aviso() is { } aviso ? [aviso] : Array.Empty<string>(), .. avisos];
    }
}
