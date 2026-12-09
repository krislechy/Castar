using Castar.Models.DataBase;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Castar.Backend.Persistence.Configurations;

internal sealed class PurchaseConfiguration : IEntityTypeConfiguration<Purchase>
{
    public void Configure(EntityTypeBuilder<Purchase> builder)
    {
        builder.HasKey(entity => entity.Id);
        builder.ToTable("Purchases");
        builder.Ignore(x => x.MessageId);
        builder.Property<long?>(CastarDbContext.MessageIdField).HasColumnName("MessageId");
        builder.HasIndex(nameof(Purchase.TelegramOriginUserId), CastarDbContext.MessageIdField)
            .HasDatabaseName("IX_Purchases_TelegramOriginUserId_MessageId");
        builder.Property(x => x.Name).HasMaxLength(400);
        builder.Ignore(x => x.TotalSum);
        builder.Property(x => x.Revision).HasDefaultValue(0L).IsConcurrencyToken();
        builder.Property(x => x.AddedOn).IsRequired();
        builder.HasIndex(x => x.AddedOn);
        builder.Property(x => x.RetailPlace).HasMaxLength(400);
        builder.Property(x => x.RetailPlaceAddress).HasMaxLength(400);
        builder.Ignore(x => x.Currency);
        builder.Property<byte[]?>(CastarDbContext.ReceiptKey).HasMaxLength(32);
        builder.HasIndex(CastarDbContext.ReceiptKey)
            .IsUnique()
            .HasDatabaseName(CastarDbContext.ReceiptIndex)
            .HasFilter("[ReceiptKey] IS NOT NULL");
        builder.HasOne(x => x.User)
            .WithMany()
            .HasForeignKey(x => x.UserId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_Purchases_Users");
        builder.HasOne(purchase => purchase.Adjustment)
            .WithOne()
            .HasForeignKey<PurchaseAdjustment>(adjustment => adjustment.PurchaseId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
