using Castar.Models.DataBase;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Castar.Backend.Persistence.Configurations;

internal sealed class UserConfiguration : IEntityTypeConfiguration<User>
{
    public void Configure(EntityTypeBuilder<User> builder)
    {
        builder.HasKey(entity => entity.Id);
        builder.ToTable("Users");
        builder.Property(x => x.Name).HasMaxLength(200);
        builder.Property(x => x.TelegramNotificationsEnabled).HasDefaultValue(true).HasSentinel(true);
        builder.Property(x => x.ColorRaw).HasColumnName("Color");
        builder.Property(x => x.ImageRaw).HasColumnName("Image");
        builder.Ignore(x => x.Color);
        builder.Ignore(x => x.Items);
    }
}
