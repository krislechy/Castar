using Castar.Models.DataBase;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Castar.Backend.Persistence.Configurations;

internal sealed class IncomeConfiguration : IEntityTypeConfiguration<Income>
{
    public void Configure(EntityTypeBuilder<Income> builder)
    {
        builder.HasKey(entity => entity.Id);
        builder.ToTable("Incomes");
        builder.Ignore(x => x.MessageId);
        builder.Property<long?>(CastarDbContext.MessageIdField).HasColumnName("MessageId");
        builder.Property<int?>(CastarDbContext.LineNumber);
        builder.HasIndex(nameof(Income.UserId), CastarDbContext.MessageIdField).HasDatabaseName("IX_Incomes_UserId_MessageId");
        builder.HasIndex(x => x.AddedOn);
        builder.Property(x => x.Sum).HasPrecision(24, 2);
        builder.Property(x => x.Currency).HasMaxLength(3);
        builder.Property(x => x.Source).HasMaxLength(400);
        builder.Property(x => x.CategoryRevision).HasDefaultValue(0L).IsConcurrencyToken();
        builder.Property(x => x.CategoryState)
            .HasDefaultValue(IncomeCategoryState.Archived)
            .HasSentinel(IncomeCategoryState.Archived);
        builder.HasIndex(x => new { x.CategoryState, x.CreatedOn, x.Id }).HasFilter("[CategoryState] = 1");
        builder.HasOne(x => x.User)
            .WithMany()
            .HasForeignKey(x => x.UserId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_Incomes_Users");
        builder.HasOne<BudgetCategory>().WithMany().HasForeignKey(x => x.CategoryId).OnDelete(DeleteBehavior.Restrict);
    }
}
