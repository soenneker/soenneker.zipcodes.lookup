using System;
using System.Collections.Generic;

namespace Soenneker.ZipCodes.Lookup;

internal sealed class CityStateComparer : IEqualityComparer<(string City, string State)>
{
    internal static readonly CityStateComparer Instance = new();

    public bool Equals((string City, string State) x, (string City, string State) y) =>
        StringComparer.OrdinalIgnoreCase.Equals(x.City, y.City) && StringComparer.OrdinalIgnoreCase.Equals(x.State, y.State);

    public int GetHashCode((string City, string State) key) =>
        HashCode.Combine(StringComparer.OrdinalIgnoreCase.GetHashCode(key.City), StringComparer.OrdinalIgnoreCase.GetHashCode(key.State));
}
