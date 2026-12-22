using System.Runtime.InteropServices;
using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Soenneker.Asyncs.Initializers;
using Soenneker.Extensions.ValueTask;
using Soenneker.TimeZones.Lookup.Abstract;
using Soenneker.Utils.File.Abstract;
using Soenneker.Utils.Paths.Resources.Abstract;
using Soenneker.ZipCodes.Lookup.Abstract;

namespace Soenneker.ZipCodes.Lookup;

/// <inheritdoc cref="IZipCodeLookupUtil"/>
public sealed class ZipCodeLookupUtil : IZipCodeLookupUtil
{
    private const string _fileName = "USZipCodeGeometry.txt";
    private static readonly IReadOnlyList<ZipCodeInfo> _emptyList = [];

    private readonly IFileUtil _fileUtil;
    private readonly IResourcesPathUtil _resourcesPathUtil;
    private readonly ITimeZoneLookupUtil _timeZoneLookupUtil;
    private readonly AsyncInitializer _initializer;
    private volatile ZipCodeIndex? _index;

    public ZipCodeLookupUtil(IFileUtil fileUtil, IResourcesPathUtil resourcesPathUtil, ITimeZoneLookupUtil timeZoneLookupUtil)
    {
        _fileUtil = fileUtil;
        _resourcesPathUtil = resourcesPathUtil;
        _timeZoneLookupUtil = timeZoneLookupUtil;
        _initializer = new AsyncInitializer(Initialize);
    }

    public async ValueTask<IReadOnlyCollection<ZipCodeInfo>> GetAll(CancellationToken cancellationToken = default)
    {
        ZipCodeIndex index = await GetIndex(cancellationToken);
        return index.All;
    }

    public async ValueTask<ZipCodeInfo?> Get(string zipCode, CancellationToken cancellationToken = default)
    {
        if (!TryParseZipCode(zipCode, out int normalizedZipCode))
            return null;

        ZipCodeIndex index = await GetIndex(cancellationToken).NoSync();
        return index.ByZipCode[normalizedZipCode];
    }

    public async ValueTask<bool> Exists(string zipCode, CancellationToken cancellationToken = default)
    {
        if (!TryParseZipCode(zipCode, out int normalizedZipCode))
            return false;

        ZipCodeIndex index = await GetIndex(cancellationToken).NoSync();
        return index.ByZipCode[normalizedZipCode] is not null;
    }

    public async ValueTask<string?> GetCity(string zipCode, CancellationToken cancellationToken = default)
    {
        ZipCodeInfo? info = await Get(zipCode, cancellationToken).NoSync();
        return info?.City;
    }

    public async ValueTask<string?> GetState(string zipCode, CancellationToken cancellationToken = default)
    {
        ZipCodeInfo? info = await Get(zipCode, cancellationToken);
        return info?.State;
    }

    public async ValueTask<double?> GetLatitude(string zipCode, CancellationToken cancellationToken = default)
    {
        ZipCodeCoordinates? coordinates = await GetCoordinates(zipCode, cancellationToken).NoSync();
        return coordinates?.Latitude;
    }

    public async ValueTask<double?> GetLongitude(string zipCode, CancellationToken cancellationToken = default)
    {
        ZipCodeCoordinates? coordinates = await GetCoordinates(zipCode, cancellationToken);
        return coordinates?.Longitude;
    }

    public async ValueTask<(double Latitude, double Longitude)?> GetLatitudeLongitude(string zipCode, CancellationToken cancellationToken = default)
    {
        ZipCodeCoordinates? coordinates = await GetCoordinates(zipCode, cancellationToken).NoSync();

        if (coordinates == null)
            return null;

        return (coordinates.Value.Latitude, coordinates.Value.Longitude);
    }

    public async ValueTask<ZipCodeCoordinates?> GetCoordinates(string zipCode, CancellationToken cancellationToken = default)
    {
        if (!TryParseZipCode(zipCode, out int normalizedZipCode))
            return null;

        ZipCodeIndex index = await GetIndex(cancellationToken).NoSync();
        return index.ByZipCode[normalizedZipCode] is { } info ? new ZipCodeCoordinates(info.Latitude, info.Longitude) : null;
    }

    public async ValueTask<string?> GetTimeZoneId(string zipCode, CancellationToken cancellationToken = default)
    {
        ZipCodeCoordinates? coordinates = await GetCoordinates(zipCode, cancellationToken).NoSync();

        if (coordinates == null)
            return null;

        return await _timeZoneLookupUtil.GetTimeZoneId(coordinates.Value.Latitude, coordinates.Value.Longitude, cancellationToken).NoSync();
    }

    public async ValueTask<IReadOnlyList<ZipCodeInfo>> GetByState(string state, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(state))
            return _emptyList;

        ZipCodeIndex index = await GetIndex(cancellationToken).NoSync();
        return index.ByState.GetAlternateLookup<ReadOnlySpan<char>>().TryGetValue(state.AsSpan().Trim(), out var items) ? items : _emptyList;
    }

    public async ValueTask<IReadOnlyList<ZipCodeInfo>> GetByCity(string city, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(city))
            return _emptyList;

        ZipCodeIndex index = await GetIndex(cancellationToken).NoSync();
        return index.ByCity.GetAlternateLookup<ReadOnlySpan<char>>().TryGetValue(city.AsSpan().Trim(), out var items) ? items : _emptyList;
    }

    public ValueTask<IReadOnlyList<ZipCodeInfo>> GetByCityAndState(string city, string state, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(city) || string.IsNullOrWhiteSpace(state))
            return new ValueTask<IReadOnlyList<ZipCodeInfo>>(_emptyList);

        if (_index is { } index)
            return new ValueTask<IReadOnlyList<ZipCodeInfo>>(FindCityState(index, city, state));

        return LoadCityState(city, state, cancellationToken);
    }

    private async ValueTask<IReadOnlyList<ZipCodeInfo>> LoadCityState(string city, string state, CancellationToken cancellationToken)
    {
        ZipCodeIndex index = await GetIndex(cancellationToken).NoSync();
        return FindCityState(index, city, state);
    }

    private static IReadOnlyList<ZipCodeInfo> FindCityState(ZipCodeIndex index, string city, string state)
    {
        if (!char.IsWhiteSpace(city[0]) && !char.IsWhiteSpace(city[^1]) && !char.IsWhiteSpace(state[0]) && !char.IsWhiteSpace(state[^1]))
            return index.ByCityState.TryGetValue((city, state), out var exact) ? exact : _emptyList;

        var lookup = index.ByCityState.GetAlternateLookup<CityStateKey>();
        var key = new CityStateKey(city.AsSpan().Trim(), state.AsSpan().Trim());
        return lookup.TryGetValue(key, out var items) ? items : _emptyList;
    }

    private ValueTask<ZipCodeIndex> GetIndex(CancellationToken cancellationToken)
    {
        if (_index is { } index)
            return new ValueTask<ZipCodeIndex>(index);

        return GetIndexSlow(cancellationToken);
    }

    private async ValueTask<ZipCodeIndex> GetIndexSlow(CancellationToken cancellationToken)
    {
        await _initializer.Init(cancellationToken);
        return _index!;
    }

    private async ValueTask Initialize(CancellationToken cancellationToken)
    {
        _index = await LoadIndex(cancellationToken).NoSync();
    }

    private async ValueTask<ZipCodeIndex> LoadIndex(CancellationToken cancellationToken)
    {
        string filePath = await GetDataFilePath(cancellationToken).NoSync();

        var all = new List<ZipCodeInfo>(45000);
        // Validated five-digit codes form a bounded, dense key space. Duplicate codes keep the last row.
        var byZipCode = new ZipCodeInfo?[100_000];
        var byState = new Dictionary<string, List<ZipCodeInfo>>(StringComparer.OrdinalIgnoreCase);
        var byCity = new Dictionary<string, List<ZipCodeInfo>>(30000, StringComparer.OrdinalIgnoreCase);
        var byCityState = new Dictionary<(string City, string State), List<ZipCodeInfo>>(30000, CityStateComparer.Instance);

        var lineNumber = 0;
        // Reuse across awaits. The extra slot detects rows with more than five columns.
        var columns = new Range[6];

        await using FileStream fileStream = _fileUtil.OpenRead(filePath, log: false);
        using var reader = new StreamReader(fileStream);

        using var rows = new ZipCodeRowReader(reader);
        while (await rows.Read(cancellationToken) is { } line)
        {
            cancellationToken.ThrowIfCancellationRequested();
            lineNumber++;

            if (line.Span.IsWhiteSpace())
                continue;

            ReadOnlySpan<char> lineSpan = line.Span;
            int columnCount = lineSpan.Split(columns, '\t');

            if (columnCount != 5)
                throw new InvalidDataException($"Unexpected ZIP code geometry format at line {lineNumber}. Expected 5 tab-delimited columns.");

            ReadOnlySpan<char> zip = lineSpan[columns[0]];
            if (!TryParseZipCode(zip, out int zipCode))
                throw new InvalidDataException($"Unexpected ZIP code geometry format at line {lineNumber}. ZIP code must contain five digits.");

            var info = new ZipCodeInfo(zip.ToString(), GetName(byCity, lineSpan[columns[1]]), GetName(byState, lineSpan[columns[2]]),
                double.Parse(lineSpan[columns[3]], CultureInfo.InvariantCulture), double.Parse(lineSpan[columns[4]], CultureInfo.InvariantCulture));

            all.Add(info);
            byZipCode[zipCode] = info;
            Add(byState, info.State, info);
            Add(byCity, info.City, info);
            Add(byCityState, (info.City, info.State), info);
        }

        return new ZipCodeIndex(all.ToArray(), byZipCode, Freeze(byState), Freeze(byCity),
            Freeze(byCityState));
    }

    private async ValueTask<string> GetDataFilePath(CancellationToken cancellationToken)
    {
        string filePath = await _resourcesPathUtil.GetResourceFilePath(_fileName, cancellationToken).NoSync();

        if (await _fileUtil.Exists(filePath, cancellationToken).NoSync())
            return filePath;

        throw new FileNotFoundException(
            $"Could not locate {filePath}. Ensure the Soenneker.ZipCodes.Data.GeoNames content file is copied to the output directory.", filePath);
    }

    private static bool TryParseZipCode(string zipCode, out int result)
    {
        result = 0;

        ReadOnlySpan<char> value = zipCode.AsSpan();
        if (value.Length == 5)
            return TryParseZipCode(value, out result);

        value = value.Trim();
        if (value.Length == 9 || (value.Length == 10 && value[5] == '-'))
        {
            if (value[^4..].ContainsAnyExceptInRange('0', '9'))
                return false;

            value = value[..5];
        }

        return TryParseZipCode(value, out result);
    }

    private static bool TryParseZipCode(ReadOnlySpan<char> zipCode, out int result)
    {
        result = 0;
        if (zipCode.Length != 5)
            return false;

        for (var i = 0; i < zipCode.Length; i++)
        {
            char value = zipCode[i];

            if (value is < '0' or > '9')
                return false;

            result = (result * 10) + value - '0';
        }

        return true;
    }

    private static string GetName(Dictionary<string, List<ZipCodeInfo>> groups, ReadOnlySpan<char> name)
    {
        // Lookup is case insensitive, but retain each row's original spelling.
        return groups.GetAlternateLookup<ReadOnlySpan<char>>().TryGetValue(name, out string? key, out _) && name.SequenceEqual(key)
            ? key
            : name.ToString();
    }

    private static void Add<TKey>(Dictionary<TKey, List<ZipCodeInfo>> dictionary, TKey key, ZipCodeInfo info) where TKey : notnull
    {
        ref List<ZipCodeInfo>? entries = ref CollectionsMarshal.GetValueRefOrAddDefault(dictionary, key, out _);
        (entries ??= new List<ZipCodeInfo>(1)).Add(info);
    }

    private static FrozenDictionary<TKey, List<ZipCodeInfo>> Freeze<TKey>(Dictionary<TKey, List<ZipCodeInfo>> source) where TKey : notnull
    {
        foreach (List<ZipCodeInfo> group in source.Values)
            group.TrimExcess();

        return source.ToFrozenDictionary(source.Comparer);
    }

    private sealed record ZipCodeIndex(
        IReadOnlyCollection<ZipCodeInfo> All,
        ZipCodeInfo?[] ByZipCode,
        FrozenDictionary<string, List<ZipCodeInfo>> ByState,
        FrozenDictionary<string, List<ZipCodeInfo>> ByCity,
        FrozenDictionary<(string City, string State), List<ZipCodeInfo>> ByCityState);
}
