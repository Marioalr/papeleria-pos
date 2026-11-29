using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PapeleriaPos.Impresiones;
using PapeleriaPos.Nucleo.Catalogo;
using PapeleriaPos.Nucleo.Turnos;
using PapeleriaPos.Nucleo.Usuarios;
using PapeleriaPos.Nucleo.Ventas;

namespace PapeleriaPos.Datos.Configuracion;

// Las tablas del módulo de impresión las mapea el módulo (ModeloImpresiones: nombres, llaves, precisión e índices, y
// PosDbContext lo aplica). Aquí solo van, encima, sus llaves foráneas hacia las tablas del POS: el módulo no conoce las
// sucursales, las cajas ni las ventas, y la base sigue igual que antes de separarlo.

internal sealed class TrabajoImpresionConfiguracion : IEntityTypeConfiguration<TrabajoImpresion>
{
    public void Configure(EntityTypeBuilder<TrabajoImpresion> b)
    {
        b.HasOne<Sucursal>().WithMany().HasForeignKey(t => t.SucursalId);
        b.HasOne<Caja>().WithMany().HasForeignKey(t => t.CajaId);
        b.HasOne<Venta>().WithMany().HasForeignKey(t => t.VentaId);
    }
}

internal sealed class ConfiguracionImpresionConfiguracion : IEntityTypeConfiguration<ConfiguracionImpresion>
{
    public void Configure(EntityTypeBuilder<ConfiguracionImpresion> b) => b.HasOne<Sucursal>().WithMany().HasForeignKey(c => c.SucursalId);
}

/// <summary>Las impresoras de cada sucursal (2026-11-03): la de antes es la número 1.</summary>
internal sealed class ImpresoraConfiguracion : IEntityTypeConfiguration<Impresora>
{
    public void Configure(EntityTypeBuilder<Impresora> b) => b.HasOne<Sucursal>().WithMany().HasForeignKey(i => i.SucursalId);
}

internal sealed class HistorialCostosImpresionConfiguracion : IEntityTypeConfiguration<HistorialCostosImpresion>
{
    public void Configure(EntityTypeBuilder<HistorialCostosImpresion> b) => b.HasOne<Sucursal>().WithMany().HasForeignKey(h => h.SucursalId);
}

internal sealed class LecturaImpresoraConfiguracion : IEntityTypeConfiguration<LecturaImpresora>
{
    public void Configure(EntityTypeBuilder<LecturaImpresora> b) => b.HasOne<Sucursal>().WithMany().HasForeignKey(l => l.SucursalId);
}

internal sealed class TrabajoControlPrintCobradoConfiguracion : IEntityTypeConfiguration<TrabajoControlPrintCobrado>
{
    public void Configure(EntityTypeBuilder<TrabajoControlPrintCobrado> b)
    {
        b.HasOne<Sucursal>().WithMany().HasForeignKey(c => c.SucursalId);
        b.HasOne<Venta>().WithMany().HasForeignKey(c => c.VentaId);
    }
}

/// <summary>Las cotizaciones guardadas (2026-11-08): de una sucursal. Sin llave a la caja ni al trabajo: se leen por la sucursal.</summary>
internal sealed class CotizacionImpresionConfiguracion : IEntityTypeConfiguration<CotizacionImpresion>
{
    public void Configure(EntityTypeBuilder<CotizacionImpresion> b) => b.HasOne<Sucursal>().WithMany().HasForeignKey(c => c.SucursalId);
}

// Los llenados de papel de cada charola (2026-11-28): de su sucursal y de su impresora (las impresoras no se borran, se dan de baja).
internal sealed class LlenadoPapelConfiguracion : IEntityTypeConfiguration<LlenadoPapel>
{
    public void Configure(EntityTypeBuilder<LlenadoPapel> b)
    {
        b.HasOne<Sucursal>().WithMany().HasForeignKey(l => l.SucursalId);
        b.HasOne<Impresora>().WithMany().HasForeignKey(l => l.ImpresoraId);
    }
}

/// <summary>Las impresiones marcadas como servicio (2026-11-28): de una sucursal, marcadas por un usuario.</summary>
internal sealed class ServicioDeImpresionConfiguracion : IEntityTypeConfiguration<ServicioDeImpresion>
{
    public void Configure(EntityTypeBuilder<ServicioDeImpresion> b)
    {
        b.HasOne<Sucursal>().WithMany().HasForeignKey(x => x.SucursalId);
        b.HasOne<Usuario>().WithMany().HasForeignKey(x => x.UsuarioId);
    }
}

/// <summary>Lo que imprimió la tienda en Control Print, traído para consultar (2026-11-28).</summary>
internal sealed class TrabajoHistorialControlPrintConfiguracion : IEntityTypeConfiguration<TrabajoHistorialControlPrint>
{
    public void Configure(EntityTypeBuilder<TrabajoHistorialControlPrint> b) => b.HasOne<Sucursal>().WithMany().HasForeignKey(x => x.SucursalId);
}
