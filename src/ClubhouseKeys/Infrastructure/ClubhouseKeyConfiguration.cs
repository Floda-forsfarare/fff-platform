using Fff.Platform.ClubhouseKeys.Core;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Fff.Platform.ClubhouseKeys.Infrastructure;

public sealed class ClubhouseKeyConfiguration : IEntityTypeConfiguration<ClubhouseKey>
{
    public void Configure(EntityTypeBuilder<ClubhouseKey> key)
    {
        key.ToTable("clubhouse_key");
        key.Property(k => k.Id).ValueGeneratedNever();
        key.Ignore(k => k.Tag);
        key.HasIndex(k => new { k.Address, k.Season }).IsUnique();
    }
}
