using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using OrderTracking.Domain;

namespace OrderTracking.Infrastructure.Persistence;

public sealed class OrdersDbContext(DbContextOptions<OrdersDbContext> options) : DbContext(options)
{
    private static readonly ValueConverter<DateTime, DateTime> UtcConverter =
        new(v => v, v => DateTime.SpecifyKind(v, DateTimeKind.Utc));

    public DbSet<Order> Orders => Set<Order>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Order>(b =>
        {
            b.ToTable("Orders");
            b.HasKey(o => o.Id);
            b.Property(o => o.Id).ValueGeneratedNever();
            b.Property(o => o.Cliente).HasMaxLength(Order.ClienteMaxLength).IsRequired();
            b.Property(o => o.Valor).HasPrecision(18, 2);
            // As datas são gravadas em UTC; ao ler, marca o Kind como UTC para serializar com "Z".
            b.Property(o => o.DataPedido).HasColumnType("datetime2").HasConversion(UtcConverter);
            b.Property(o => o.ProcessadoEm).HasColumnType("datetime2").HasConversion(UtcConverter);
            b.Property(o => o.Status).HasConversion<string>().HasMaxLength(20);
            b.HasIndex(o => o.DataPedido);
        });
    }
}
