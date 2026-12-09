using Castar.Models.DataBase;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Castar.Backend.Persistence.Configurations;

internal sealed class ItemCategoryHistoryConfiguration : IEntityTypeConfiguration<ItemCategoryHistory>
{
    public void Configure(EntityTypeBuilder<ItemCategoryHistory> builder)
    {
        builder.ToTable("ItemCategoryHistory");
        builder.HasKey(x => x.Key);
        builder.Property(x => x.Key).HasMaxLength(64);
        builder.HasOne<BudgetCategory>().WithMany().HasForeignKey(x => x.BudgetCategoryId).OnDelete(DeleteBehavior.Restrict);
    }
}
