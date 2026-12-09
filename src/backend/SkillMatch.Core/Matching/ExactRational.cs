using System.Numerics;

namespace SkillMatch.Core.Matching;

/// <summary>
/// A small exact non-negative fraction (BigInteger numerator / positive denominator), used to compare hybrid
/// scores exactly. <see cref="FromDouble"/> converts a finite double without loss (every double is a dyadic
/// rational). Exactness applies to the comparison of computed scores only: the cosine distance itself is a
/// floating-point result from pgvector.
/// </summary>
public readonly record struct ExactRational : IComparable<ExactRational>
{
    private ExactRational(BigInteger numerator, BigInteger denominator)
    {
        var gcd = BigInteger.GreatestCommonDivisor(numerator, denominator);
        if (!gcd.IsZero && !gcd.IsOne)
        {
            numerator /= gcd;
            denominator /= gcd;
        }

        Numerator = numerator;
        Denominator = denominator;
    }

    public BigInteger Numerator { get; }

    public BigInteger Denominator { get; }

    public static ExactRational Create(BigInteger numerator, BigInteger denominator)
    {
        if (denominator.Sign <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(denominator), "Denominator must be positive.");
        }

        ArgumentOutOfRangeException.ThrowIfNegative(numerator);
        return new ExactRational(numerator, denominator);
    }

    public static ExactRational FromDouble(double value)
    {
        if (!double.IsFinite(value) || value < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(value), "Value must be finite and non-negative.");
        }

        if (value == 0)
        {
            return new ExactRational(BigInteger.Zero, BigInteger.One);
        }

        var bits = BitConverter.DoubleToInt64Bits(value);
        var exponent = (int)((bits >> 52) & 0x7FF);
        var mantissa = bits & 0xFFFFFFFFFFFFFL;
        if (exponent == 0)
        {
            exponent = 1; // subnormal
        }
        else
        {
            mantissa |= 1L << 52;
        }

        exponent -= 1075; // value = mantissa · 2^exponent
        return exponent >= 0
            ? new ExactRational(new BigInteger(mantissa) << exponent, BigInteger.One)
            : new ExactRational(new BigInteger(mantissa), BigInteger.One << -exponent);
    }

    public static ExactRational operator +(ExactRational a, ExactRational b) =>
        new(a.Numerator * b.Denominator + b.Numerator * a.Denominator, a.Denominator * b.Denominator);

    public static ExactRational operator *(ExactRational a, ExactRational b) =>
        new(a.Numerator * b.Numerator, a.Denominator * b.Denominator);

    public static bool operator <(ExactRational a, ExactRational b) => a.CompareTo(b) < 0;

    public static bool operator >(ExactRational a, ExactRational b) => a.CompareTo(b) > 0;

    public static bool operator <=(ExactRational a, ExactRational b) => a.CompareTo(b) <= 0;

    public static bool operator >=(ExactRational a, ExactRational b) => a.CompareTo(b) >= 0;

    public ExactRational Add(ExactRational other) => this + other;

    public ExactRational Multiply(ExactRational other) => this * other;

    public int CompareTo(ExactRational other) => (Numerator * other.Denominator).CompareTo(other.Numerator * Denominator);

    public decimal ToDecimal() => ExactDecimal.FromFraction(Numerator, Denominator);
}
