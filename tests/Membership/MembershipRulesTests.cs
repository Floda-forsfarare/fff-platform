using System.Security.Cryptography;
using Fff.Platform.Membership;
using Fff.Platform.Membership.Core;
using Fff.Platform.Shared;
using Microsoft.Extensions.Options;

namespace Fff.Platform.Tests.Membership;

/// <summary>
/// Personnummer here are from Skatteverket's list of test numbers, or nobody's. Phone numbers
/// that belong to a test person are from the range PTS keeps for fiction.
/// </summary>
public sealed class MembershipRulesTests
{
    private static readonly Season Season = new(2027);
    private static readonly PriceList Prices = PriceList.Club;

    [Theory]
    [InlineData("19850314-2393", 1985)]
    [InlineData(" 198503142393 ", 1985)]
    [InlineData("8503142391", null)]
    [InlineData("19850314-2392", null)]
    [InlineData("20270230-2391", null)]
    [InlineData("18850314-2391", null)]
    [InlineData("１９８５0314-2391", null)]
    [InlineData(null, null)]
    public void A_personnummer_is_read_strictly(string? text, int? birthYear) => Assert.Equal(birthYear, Personnummer.Parse(text)?.BirthYear);

    [Fact]
    public void A_samordningsnummer_is_accepted() => Assert.Equal(1900, Personnummer.Parse("19000161-0013")?.BirthYear);

    [Fact]
    public void Personal_data_never_prints()
    {
        var personnummer = Personnummer.Parse("19850314-2393")!;
        Assert.DoesNotContain("1985", $"{personnummer}");
        Assert.DoesNotContain("nils", $"{Email.Parse("nils@example.com")}");
        Assert.DoesNotContain("46", $"{PhoneNumber.Parse("070-174 06 05")}");
        Assert.DoesNotContain("Nils", $"{new PersonForm("Nils", "S", "19850314-2393", null, null, false, false, false, null, null, null)}");
    }

    [Fact]
    public void A_sealed_personnummer_opens_only_with_its_key_and_for_its_person()
    {
        var personnummer = Personnummer.Parse("19850314-2393")!;
        var id = Guid.NewGuid();
        var sealer = Sealer(1);
        var sealedValue = sealer.Seal(personnummer, id);

        Assert.StartsWith("v1.", sealedValue);
        Assert.NotEqual(sealedValue, sealer.Seal(personnummer, id));
        Assert.Equal(personnummer, sealer.Open(sealedValue, id));
        Assert.ThrowsAny<CryptographicException>(() => sealer.Open(sealedValue, Guid.NewGuid()));
        Assert.ThrowsAny<CryptographicException>(() => Sealer(2).Open(sealedValue, id));

        static PersonnummerSealer Sealer(byte fill) =>
            new(Options.Create(new MembershipOptions { SealingKey = Convert.ToBase64String([.. Enumerable.Repeat(fill, 32)]) }));
    }

    [Theory]
    [InlineData("2026-11-30T22:59:59Z", 2026)]
    [InlineData("2026-11-30T23:00:00Z", 2027)] // midnight in Sweden
    [InlineData("2026-12-31T23:30:00Z", 2027)] // already January in Sweden
    [InlineData("2027-01-01T00:00:00Z", 2027)]
    public void The_next_season_goes_on_sale_on_1_December_Swedish_time(string now, int year) =>
        Assert.Equal(year, Season.OnSale(DateTimeOffset.Parse(now)).Year);

    [Theory]
    [InlineData("senior", 2016, 0)]
    [InlineData("senior", 2015, 400)]
    [InlineData("familj", 2008, 400)]
    [InlineData("familj", 2007, 800)]
    [InlineData("pensionar", 1950, 800)]
    [InlineData("senior", null, 800)]
    public void The_gym_is_priced_by_age_first_and_then_by_the_plan(string plan, int? birthYear, int kr) =>
        Assert.Equal(kr, Prices.GymPrice(Prices.BandOf(Prices.Plan(plan)!, birthYear, Season)).Kr);

    [Theory]
    [InlineData("junior", 2008, null)]
    [InlineData("junior", 2007, "Junior gäller den som fyller högst 19 år under 2027, alltså född 2008 eller senare.")]
    [InlineData("pensionar", 1962, null)]
    [InlineData("pensionar", 1963, "Pensionär gäller den som fyller minst 65 år under 2027, alltså född 1962 eller tidigare.")]
    [InlineData("senior", 1900, null)]
    public void A_plan_is_held_to_its_ages(string plan, int birthYear, string? refusal) =>
        Assert.Equal(refusal, Prices.Plan(plan)!.Refusal(birthYear, Season));

    [Fact]
    public void The_lines_say_what_each_costs()
    {
        var lines = Prices.Lines(Prices.Plan("familj")!, [new("Nils", " Svensson", 1985, true, true), new("Olle", "Svensson", 2017, true, false)], Season);
        Assert.Equal([("Medlemskap Familj (säsong 2027)", 600), ("Gymaccess Nils Svensson (vuxen)", 800), ("Gymaccess Olle Svensson (barn)", 0), ("Tävlingslicens Nils Svensson", 0)],
            lines.Select(line => (line.Label, line.Amount.Kr)));
        Assert.Equal(1400, lines.Total().Kr);
    }

    [Theory]
    [InlineData("070-174 06 05", "46701740605")]
    [InlineData("+46 (0)70 174 06 05", "46701740605")]
    [InlineData("0046701740605", "46701740605")]
    [InlineData("46701740605", "46701740605")]
    [InlineData("4670174", "4670174")]
    [InlineData("031-390 06 05", "46313900605")]
    [InlineData("+44 7700 900123", "447700900123")]
    [InlineData("ring mamma", "ring mamma")]
    public void A_phone_number_is_kept_in_one_form(string typed, string kept)
    {
        Assert.Equal(kept, PhoneNumber.Format(typed));
        Assert.Equal(kept, PhoneNumber.Format(kept));
    }

    [Theory]
    [InlineData("12345", null)]
    [InlineData("ring mamma", null)]
    [InlineData("070-174 06 05", "46701740605")]
    public void What_is_no_phone_number_is_refused(string typed, string? kept) => Assert.Equal(kept, PhoneNumber.Parse(typed)?.Number);
}
