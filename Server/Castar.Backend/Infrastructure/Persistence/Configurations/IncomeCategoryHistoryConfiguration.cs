using Castar.Models.DataBase;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Castar.Backend.Persistence.Configurations;

internal sealed class IncomeCategoryHistoryConfiguration : IEntityTypeConfiguration<IncomeCategoryHistory>
{
    public void Configure(EntityTypeBuilder<IncomeCategoryHistory> builder)
    {
        builder.ToTable("IncomeCategoryHistory");
        builder.HasKey(x => x.Key);
        builder.Property(x => x.Key).HasMaxLength(64);
        builder.HasOne<BudgetCategory>().WithMany().HasForeignKey(x => x.CategoryId).OnDelete(DeleteBehavior.Restrict);
    }
}
