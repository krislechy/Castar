using Castar.Models.DataBase;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Castar.Backend.Persistence.Configurations;

internal sealed class RecurringPurchaseConfiguration : IEntityTypeConfiguration<RecurringPurchase>
{
    public void Configure(EntityTypeBuilder<RecurringPurchase> builder)
    {
        builder.ToTable("RecurringPurchases");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Revision).IsConcurrencyToken();
        builder.HasIndex(x => new { x.IsPaused, x.NextRunUtc, x.Id });
        builder.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}
