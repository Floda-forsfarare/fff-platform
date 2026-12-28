using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Fff.Platform.Shared;

/// <summary>Whole kronor, never negative.</summary>
public readonly record struct Money
{
    public Money(int kr)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(kr);
        Kr = kr;
    }

    public int Kr { get; }

    public static Money Zero => default;

    public static Money operator +(Money a, Money b) => new(a.Kr + b.Kr);

    public Money Less(int percent) => new((int)Math.Round(Kr * (100 - percent) / 100m, MidpointRounding.AwayFromZero));

    public override string ToString() => $"{Kr} kr";
}

public sealed class MoneyConverter() : ValueConverter<Money, int>(money => money.Kr, kr => new Money(kr));
