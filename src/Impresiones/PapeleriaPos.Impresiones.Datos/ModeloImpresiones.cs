using Microsoft.EntityFrameworkCore;

namespace PapeleriaPos.Impresiones.Datos;

/// <summary>
/// El mapeo de las tablas del módulo: los trabajos de impresión, los costos de cada sucursal, sus impresoras y sus
/// lecturas, con sus nombres, llaves, precisión e índices. No pone las llaves foráneas hacia las tablas del POS
/// (sucursales, cajas y ventas): esas las agrega el POS encima (PapeleriaPos.Datos, Configuracion/ImpresionesConfiguracion.cs),
/// para que el módulo no arrastre sus entidades. Lo aplica el contexto del POS, y el de las pruebas del módulo.
/// <para>
/// Las tablas viven en la base del POS: un cambio aquí (una tabla, una columna, un índice) pide su migración en
/// PapeleriaPos.Datos, y la prueba de que el modelo no tiene cambios sin migración la reclama si falta. Supone las
/// convenciones del contexto del POS: los enum se guardan como texto y las fechas en UTC.
/// </para>
/// </summary>
public static class ModeloImpresiones
{
    public static ModelBuilder Configurar(ModelBuilder modelo)
    {
        modelo.Entity<TrabajoImpresion>(b =>
        {
            b.ToTable("TrabajosImpresion");
            b.Property(t => t.MargenPorcentaje).HasPrecision(9, 2);
            b.HasIndex(t => new { t.SucursalId, t.Cobro });
            b.HasIndex(t => t.VentaId);
            b.HasIndex(t => new { t.SucursalId, t.ImpresoUtc });
            // Lo de cada impresora (2026-11-03): su contador contra lo registrado y su calibración. Sin llave foránea: agregarla en SQLite
            // rehace la tabla de los trabajos (con sus miniaturas), y las impresoras no se borran, se dan de baja.
            b.HasIndex(t => new { t.ImpresoraId, t.ImpresoUtc });
            // Su servicio (2026-11-28), sin llave foránea por lo mismo.
            b.HasIndex(t => t.ServicioId);
            // Las que faltan por numerar (revisión del PR #286): el arranque las busca cada vez y casi nunca hay; el índice solo lleva esas.
            b.HasIndex(t => t.DiaDelNumero).HasFilter("\"DiaDelNumero\" IS NULL").HasDatabaseName("IX_TrabajosImpresion_SinNumero");
        });
        // Las impresiones marcadas como servicio (2026-11-28): solo para medir; se cobran como impresiones.
        modelo.Entity<ServicioDeImpresion>(b =>
        {
            b.ToTable("ServiciosDeImpresion");
            b.Property(x => x.Clave).HasMaxLength(40);
            b.Property(x => x.Nombre).HasMaxLength(80);
            b.Property(x => x.Nota).HasMaxLength(ServicioDeImpresion.LargoNota);
            b.Property(x => x.Sugerido).HasMaxLength(40);
            b.HasIndex(x => new { x.SucursalId, x.MarcadoUtc });
        });
        // Lo que imprimió la tienda en Control Print, traído solo para consultar (2026-11-28).
        modelo.Entity<TrabajoHistorialControlPrint>(b =>
        {
            b.ToTable("HistorialControlPrint");
            b.HasIndex(x => new { x.SucursalId, x.TrabajoId, x.DetectadoUtc }).IsUnique();
            b.HasIndex(x => new { x.SucursalId, x.DetectadoUtc });
            // Las que faltan por numerar (revisión del PR #286): el arranque las busca cada vez y casi nunca hay; el índice solo lleva esas.
            b.HasIndex(x => x.DiaDelNumero).HasFilter("\"DiaDelNumero\" IS NULL").HasDatabaseName("IX_HistorialControlPrint_SinNumero");
        });
        modelo.Entity<ConfiguracionImpresion>(b =>
        {
            b.ToTable("ConfiguracionesImpresion");
            b.HasKey(c => c.SucursalId);
        });
        // Las impresoras de cada sucursal (2026-11-03): la de antes es la número 1. El número es el de caja.json y no se repite.
        modelo.Entity<Impresora>(b =>
        {
            b.ToTable("Impresoras");
            b.HasIndex(i => new { i.SucursalId, i.Numero }).IsUnique();
        });
        // Los costos de antes, cada vez que se reemplazan (2026-10-29): nada se pierde, ni la calibración de la tinta.
        modelo.Entity<HistorialCostosImpresion>(b =>
        {
            b.ToTable("HistorialCostosImpresion");
            b.HasIndex(h => new { h.SucursalId, h.HastaUtc });
        });
        modelo.Entity<LecturaImpresora>(b =>
        {
            b.ToTable("LecturasImpresora");
            b.HasIndex(l => new { l.SucursalId, l.TomadaUtc });
            b.HasIndex(l => new { l.ImpresoraId, l.TomadaUtc });
        });
        // Lo que esta caja cobró de la cola de Control Print (2026-10-25): allá sigue «por cobrar» (el POS nunca le escribe).
        modelo.Entity<TrabajoControlPrintCobrado>(b =>
        {
            b.ToTable("TrabajosControlPrintCobrados");
            b.HasIndex(c => c.VentaId);
            // Uno cobrado a la vez: el mismo trabajo no queda dos veces cobrado sin liberar (dos tickets que lo llevan a la vez).
            b.HasIndex(c => new { c.SucursalId, c.TrabajoId, c.DetectadoUtc }).IsUnique().HasFilter("\"LiberadoUtc\" IS NULL")
                .HasDatabaseName("IX_TrabajosControlPrintCobrados_Vigente");
            // Las que faltan por numerar (revisión del PR #286): el arranque las busca cada vez y casi nunca hay; el índice solo lleva esas.
            b.HasIndex(c => c.DiaDelNumero).HasFilter("\"DiaDelNumero\" IS NULL").HasDatabaseName("IX_TrabajosControlPrintCobrados_SinNumero");
        });
        // Las cotizaciones guardadas (2026-11-08): las vigentes de la sucursal, para ligarlas a lo que se imprime; y la de cada trabajo.
        modelo.Entity<CotizacionImpresion>(b =>
        {
            b.ToTable("CotizacionesImpresion");
            b.Property(c => c.TintaSinCorregir).HasPrecision(18, 6);
            b.Property(c => c.TintaImpresa).HasPrecision(18, 6);
            b.HasIndex(c => new { c.SucursalId, c.VenceUtc });
            b.HasIndex(c => c.TrabajoId);
            // Las que faltan por numerar (revisión del PR #286): el arranque las busca cada vez y casi nunca hay; el índice solo lleva esas.
            b.HasIndex(c => c.DiaDelNumero).HasFilter("\"DiaDelNumero\" IS NULL").HasDatabaseName("IX_CotizacionesImpresion_SinNumero");
        });
        // Cuántas hojas se pusieron en cada charola (2026-11-28): el último de cada impresora y charola es el que cuenta.
        modelo.Entity<LlenadoPapel>(b =>
        {
            b.ToTable("LlenadosPapel");
            b.Property(l => l.Tamano).HasMaxLength(20);
            b.HasIndex(l => new { l.ImpresoraId, l.Charola, l.AnotadoUtc });
        });
        return modelo;
    }
}
