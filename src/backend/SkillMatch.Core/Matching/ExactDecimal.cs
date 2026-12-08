using System.Numerics;

namespace SkillMatch.Core.Matching;

/// <summary>
/// Exact conversions between <see cref="decimal"/> and integer fractions. Used so that scores are compared on
/// exact rational values (no repeating-fraction precision loss) while returned values stay <see cref="decimal"/>.
/// </summary>
public static class ExactDecimal
{
    private const int MaxScale = 28;

    /// <summary>The exact integer <paramref name="value"/> × 10^<paramref name="scale"/>. Requires scale ≥ the value's own scale.</summary>
    public static BigInteger ToScaledInteger(decimal value, int scale)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(scale, (int)value.Scale);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(scale, MaxScale);
        Span<int> bits = stackalloc int[4];
        decimal.GetBits(value, bits);
        var mantissa = ((BigInteger)(uint)bits[2] << 64) | ((BigInteger)(uint)bits[1] << 32) | (uint)bits[0];
        if (value < 0)
        {
            mantissa = -mantissa;
        }

        return mantissa * BigInteger.Pow(10, scale - value.Scale);
    }

    /// <summary>
    /// <paramref name="numerator"/>/<paramref name="denominator"/> as a decimal, truncated after as many
    /// fractional digits as fit (28 significant), with trailing zeros removed. Equal fractions always give
    /// identical decimals, because the result depends only on the reduced fraction.
    /// </summary>
    public static decimal FromFraction(BigInteger numerator, BigInteger denominator)
    {
        if (denominator.Sign <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(denominator), "Denominator must be positive.");
        }

        ArgumentOutOfRangeException.ThrowIfNegative(numerator);
        var gcd = BigInteger.GreatestCommonDivisor(numerator, denominator);
        if (!gcd.IsZero)
        {
            numerator /= gcd;
            denominator /= gcd;
        }

        var integerPart = numerator / denominator;
        var integerDigits = integerPart.IsZero ? 0 : integerPart.ToString(System.Globalization.CultureInfo.InvariantCulture).Length;
        var scale = Math.Max(0, MaxScale - integerDigits);
        var scaled = numerator * BigInteger.Pow(10, scale) / denominator;
        while (scale > 0 && (scaled % 10).IsZero)
        {
            scaled /= 10;
            scale--;
        }

        var lo = (int)(uint)(scaled & uint.MaxValue);
        var mid = (int)(uint)((scaled >> 32) & uint.MaxValue);
        var hi = (int)(uint)((scaled >> 64) & uint.MaxValue);
        if (!(scaled >> 96).IsZero)
        {
            throw new OverflowException("Fraction does not fit in a decimal.");
        }

        return new decimal(lo, mid, hi, isNegative: false, (byte)scale);
    }
}
