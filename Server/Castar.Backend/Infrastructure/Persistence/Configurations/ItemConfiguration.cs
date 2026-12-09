using Castar.Models.DataBase;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Castar.Backend.Persistence.Configurations;

internal sealed class ItemConfiguration : IEntityTypeConfiguration<Item>
{
    public void Configure(EntityTypeBuilder<Item> builder)
    {
        builder.HasKey(entity => entity.Id);
        builder.ToTable("Items");
        builder.Property(x => x.Name).HasMaxLength(400);
        builder.Property(x => x.Price).HasPrecision(24, 2);
        builder.Property(x => x.Sum).HasPrecision(24, 2);
        builder.Property(x => x.Currency).HasMaxLength(3);
        builder.Property<int?>(CastarDbContext.LineNumber);
        builder.Ignore(x => x.Users);
        builder.HasOne(x => x.Purchase)
            .WithMany(x => x.Items)
            .HasForeignKey(x => x.PurchaseId)
            .OnDelete(DeleteBehavior.Cascade)
            .HasConstraintName("FK_Items_Purchases");
        builder.HasOne<BudgetCategory>().WithMany().HasForeignKey(x => x.BudgetCategoryId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(x => x.CategoryState)
            .HasDefaultValue(ItemCategoryState.Archived)
            .HasSentinel(ItemCategoryState.Archived);
        builder.HasIndex(x => new { x.CategoryState, x.CreatedOn, x.Id }).HasFilter("[CategoryState] = 1");
    }
}
