using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace CodeAnalyzers;

/// <summary>The value range of every variable something is known about, at one point in a method.</summary>
internal sealed class VariableFacts(ImmutableDictionary<ISymbol, ValueRange> ranges)
{
    public static readonly VariableFacts Empty = new(ImmutableDictionary.Create<ISymbol, ValueRange>(SymbolEqualityComparer.Default));

    private ImmutableDictionary<ISymbol, ValueRange> Ranges { get; } = ranges;

    public ValueRange Get(ISymbol symbol)
    {
        return Ranges.TryGetValue(symbol, out var range) ? range : ValueRange.Unknown;
    }

    public VariableFacts With(ISymbol symbol, ValueRange range)
    {
        return range.IsUnknown ? Without(symbol) : new VariableFacts(Ranges.SetItem(symbol, range));
    }

    public VariableFacts Without(ISymbol symbol)
    {
        return new VariableFacts(Ranges.Remove(symbol));
    }

    public VariableFacts Join(VariableFacts other)
    {
        var joined = Empty;
        foreach (var pair in Ranges)
        {
            if (other.Ranges.TryGetValue(pair.Key, out var otherRange)) joined = joined.With(pair.Key, pair.Value.Join(otherRange));
        }

        return joined;
    }

    public bool SameAs(VariableFacts other)
    {
        return Ranges.Count == other.Ranges.Count && Ranges.All(pair => other.Ranges.TryGetValue(pair.Key, out var range) && range.SameAs(pair.Value));
    }
}
