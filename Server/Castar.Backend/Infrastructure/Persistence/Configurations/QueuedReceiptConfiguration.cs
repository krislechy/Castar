using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Castar.Backend.Persistence.Configurations;

internal sealed class QueuedReceiptConfiguration : IEntityTypeConfiguration<QueuedReceipt>
{
    public void Configure(EntityTypeBuilder<QueuedReceipt> builder)
    {
        builder.ToTable("QueuedReceipts");
        builder.HasKey(x => x.Key);
        builder.Property(x => x.Key).HasMaxLength(64);
        builder.Property(x => x.ProviderId).HasMaxLength(100);
        builder.HasIndex(x => x.NextAttemptUtc);
    }
}
