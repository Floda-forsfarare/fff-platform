using Fff.Platform.Membership.Core;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Fff.Platform.Membership.Infrastructure;

public sealed class HouseholdConfiguration : IEntityTypeConfiguration<Household>, IEntityTypeConfiguration<Person>, IEntityTypeConfiguration<Payment>
{
    public void Configure(EntityTypeBuilder<Household> household)
    {
        household.ToTable("household");
        household.Property(h => h.Id).ValueGeneratedNever();
        // The same people in order, not another relationship.
        household.Ignore(h => h.InOrder);
        household.ComplexCollection(h => h.Lines, line => line.ToJson("lines"));
        household.HasMany(h => h.People).WithOne().HasForeignKey("HouseholdId").IsRequired().OnDelete(DeleteBehavior.Cascade);
        household.HasIndex(h => h.CreatedAt).HasDatabaseName("household_unpaid").HasFilter("paid_at is null");
        household.HasIndex(h => h.PaidAt).HasDatabaseName("household_not_in_sheet").HasFilter("in_sheet_at is null");
    }

    public void Configure(EntityTypeBuilder<Person> person)
    {
        person.ToTable("person");
        person.Property(p => p.Id).ValueGeneratedNever();
    }

    public void Configure(EntityTypeBuilder<Payment> payment)
    {
        payment.ToTable("payment");
        payment.HasKey(p => p.CheckoutId);
        payment.HasOne<Household>().WithMany().HasForeignKey(p => p.HouseholdId).OnDelete(DeleteBehavior.Cascade);
    }
}
