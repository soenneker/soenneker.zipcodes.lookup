using System;
using System.Collections.Generic;

namespace Soenneker.ZipCodes.Lookup;

internal sealed class CityStateComparer : IEqualityComparer<(string City, string State)>,
    IAlternateEqualityComparer<CityStateKey, (string City, string State)>
{
    internal static readonly CityStateComparer Instance = new();

    public bool Equals((string City, string State) x, (string City, string State) y) =>
        StringComparer.OrdinalIgnoreCase.Equals(x.City, y.City) && StringComparer.OrdinalIgnoreCase.Equals(x.State, y.State);

    public int GetHashCode((string City, string State) key) =>
        HashCode.Combine(StringComparer.OrdinalIgnoreCase.GetHashCode(key.City), StringComparer.OrdinalIgnoreCase.GetHashCode(key.State));

    public bool Equals(CityStateKey alternate, (string City, string State) key) =>
        alternate.City.Equals(key.City, StringComparison.OrdinalIgnoreCase) &&
        alternate.State.Equals(key.State, StringComparison.OrdinalIgnoreCase);

    public int GetHashCode(CityStateKey key) =>
        HashCode.Combine(string.GetHashCode(key.City, StringComparison.OrdinalIgnoreCase),
            string.GetHashCode(key.State, StringComparison.OrdinalIgnoreCase));

    public (string City, string State) Create(CityStateKey key) => (key.City.ToString(), key.State.ToString());
}
