using System;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis.Operations;

namespace CodeAnalyzers;

/// <summary>
///     What is known about one variable: the lowest and highest value it can hold, and single values it cannot hold.
/// </summary>
internal sealed class ValueRange(long low, long high, ImmutableHashSet<long> excluded)
{
    public static readonly ValueRange Unknown = new(long.MinValue, long.MaxValue, []);

    private long Low { get; } = low;

    private long High { get; } = high;

    private ImmutableHashSet<long> Excluded { get; } = excluded;

    public static ValueRange Exactly(long value)
    {
        return new ValueRange(value, value, []);
    }

    public bool? Decide(BinaryOperatorKind comparison, long constant)
    {
        return comparison switch
        {
            BinaryOperatorKind.Equals => Low == constant && High == constant ? true : constant < Low || constant > High || Excluded.Contains(constant) ? false : null,
            BinaryOperatorKind.NotEquals => !Decide(BinaryOperatorKind.Equals, constant),
            BinaryOperatorKind.LessThan => High < constant ? true : Low >= constant ? false : null,
            BinaryOperatorKind.LessThanOrEqual => High <= constant ? true : Low > constant ? false : null,
            BinaryOperatorKind.GreaterThan => Low > constant ? true : High <= constant ? false : null,
            BinaryOperatorKind.GreaterThanOrEqual => Low >= constant ? true : High < constant ? false : null,
            _ => null
        };
    }

    public ValueRange? Assume(BinaryOperatorKind comparison, long constant)
    {
        if (Decide(comparison, constant) == false) return null;
        return comparison switch
        {
            BinaryOperatorKind.Equals => Exactly(constant),
            BinaryOperatorKind.NotEquals => new ValueRange(Low, High, Excluded.Add(constant)),
            BinaryOperatorKind.LessThan when constant > long.MinValue => new ValueRange(Low, Math.Min(High, constant - 1), Excluded),
            BinaryOperatorKind.LessThanOrEqual => new ValueRange(Low, Math.Min(High, constant), Excluded),
            BinaryOperatorKind.GreaterThan when constant < long.MaxValue => new ValueRange(Math.Max(Low, constant + 1), High, Excluded),
            BinaryOperatorKind.GreaterThanOrEqual => new ValueRange(Math.Max(Low, constant), High, Excluded),
            _ => this
        };
    }

    public ValueRange Join(ValueRange other)
    {
        return new ValueRange(Math.Min(Low, other.Low), Math.Max(High, other.High), Excluded.Intersect(other.Excluded));
    }

    public bool SameAs(ValueRange other)
    {
        return Low == other.Low && High == other.High && Excluded.SetEquals(other.Excluded);
    }

    public bool IsUnknown => Low == long.MinValue && High == long.MaxValue && Excluded.IsEmpty;
}
