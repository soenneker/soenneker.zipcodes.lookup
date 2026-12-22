using System;

namespace Soenneker.ZipCodes.Lookup;

internal readonly ref struct CityStateKey(ReadOnlySpan<char> city, ReadOnlySpan<char> state)
{
    internal readonly ReadOnlySpan<char> City = city;
    internal readonly ReadOnlySpan<char> State = state;
}
