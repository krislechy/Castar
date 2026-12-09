using Castar.Models.DataBase;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Castar.Backend.Persistence.Configurations;

internal sealed class BudgetCategoryConfiguration : IEntityTypeConfiguration<BudgetCategory>
{
    public void Configure(EntityTypeBuilder<BudgetCategory> builder)
    {
        builder.HasKey(entity => entity.Id);
        builder.ToTable("BudgetCategories");
        builder.Property(x => x.Kind).HasMaxLength(16);
        builder.Property(x => x.Name).HasMaxLength(100);
        builder.Property(x => x.NormalizedName).HasMaxLength(100);
        builder.Property(x => x.IconKey).HasMaxLength(24);
        builder.PrimitiveCollection(x => x.Tags).IsRequired().HasDefaultValueSql("'[]'");
        builder.HasIndex(x => new { x.Kind, x.NormalizedName }).IsUnique();
    }
}
