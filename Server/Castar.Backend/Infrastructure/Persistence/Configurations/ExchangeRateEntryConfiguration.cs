using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Castar.Backend.Persistence.Configurations;

internal sealed class ExchangeRateEntryConfiguration : IEntityTypeConfiguration<ExchangeRateEntry>
{
    public void Configure(EntityTypeBuilder<ExchangeRateEntry> builder)
    {
        builder.ToTable("ExchangeRates");
        builder.HasKey(x => new { x.Target, x.Source, x.Date });
        builder.Property(x => x.Target).HasMaxLength(3);
        builder.Property(x => x.Source).HasMaxLength(3);
    }
}
