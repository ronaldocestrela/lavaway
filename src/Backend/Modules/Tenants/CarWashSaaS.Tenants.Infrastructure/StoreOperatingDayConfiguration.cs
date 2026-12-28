using CarWashSaaS.Tenants.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CarWashSaaS.Tenants.Infrastructure;

public sealed class StoreOperatingDayConfiguration : IEntityTypeConfiguration<StoreOperatingDay>
{
    public void Configure(EntityTypeBuilder<StoreOperatingDay> builder)
    {
        builder.ToTable("StoreOperatingHours", "tenants");

        builder.HasKey(d => d.Id);
        builder.Property(d => d.Id).ValueGeneratedNever();
        builder.Property(d => d.TenantId).IsRequired();
        builder.Property(d => d.DayOfWeek).HasConversion<int>().IsRequired();
        builder.Property(d => d.IsOpen).IsRequired();
        builder.Property(d => d.MorningStart).HasColumnType("time");
        builder.Property(d => d.MorningEnd).HasColumnType("time");
        builder.Property(d => d.AfternoonStart).HasColumnType("time");
        builder.Property(d => d.AfternoonEnd).HasColumnType("time");

        builder.HasIndex(d => new { d.TenantId, d.DayOfWeek }).IsUnique();
    }
}
