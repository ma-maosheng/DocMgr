using DocMgr.Models.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
namespace DocMgr.Data.Configurations
{
    public class UserPreferenceConfiguration : IEntityTypeConfiguration<UserPreference>
    {
        public void Configure(EntityTypeBuilder<UserPreference> builder)
        {
            builder.HasKey(x => x.Id); builder.HasIndex(x => x.UserId).IsUnique();
            builder.Property(x => x.UiThemeKey).HasMaxLength(32).HasDefaultValue(UiThemeKeys.Default);
        }
    }
}