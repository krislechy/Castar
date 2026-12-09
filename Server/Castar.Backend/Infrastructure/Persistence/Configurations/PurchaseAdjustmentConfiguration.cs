using Castar.Models.DataBase;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Castar.Backend.Persistence.Configurations;

internal sealed class PurchaseAdjustmentConfiguration : IEntityTypeConfiguration<PurchaseAdjustment>
{
    public void Configure(EntityTypeBuilder<PurchaseAdjustment> builder)
    {
        builder.ToTable("PurchaseAdjustments");
        builder.HasKey(adjustment => adjustment.PurchaseId);
        builder.Property(adjustment => adjustment.Currency).HasMaxLength(3);
        builder.Property(adjustment => adjustment.Amount).HasPrecision(24, 2);
    }
}
