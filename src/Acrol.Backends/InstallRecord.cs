using System.Text.Json;

namespace Acrol.Backends;

/// <summary>A station as the last sync put it into the game. Name and hash are null when that was not recorded.</summary>
public sealed record InstalledStation(int Place, string? Name, string? ContentHash);

/// <summary>What sync remembers between runs, in a small file in the stations folder. A backend can derive its own, with more in it.</summary>
public class InstallRecord
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    /// <summary>Place of each station on the wheel, from 1, by station id. Adding a station never moves another.</summary>
    public Dictionary<string, int> Places { get; set; } = [];

    /// <summary>What the last sync installed, by station id, or null when an earlier version of ACROL did it.</summary>
    public Dictionary<string, InstalledStation>? Installed { get; set; }

    public static T Load<T>(string file) where T : InstallRecord, new()
    {
        if (!File.Exists(file)) return new T();
        try
        {
            T record = JsonSerializer.Deserialize<T>(File.ReadAllText(file), Options) ?? new T();
            record.Places ??= [];
            return record;
        }
        catch (JsonException e)
        {
            throw new BackendException($"\"{file}\" is damaged: {e.Message} Correct it, or delete it to hand out places on the wheel anew.");
        }
    }

    public void Save(string file)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, JsonSerializer.Serialize(this, GetType(), Options));
    }

    /// <summary>Gives every station its remembered place, or the first free one.</summary>
    /// <param name="highest">The last usable place.</param>
    public Dictionary<string, int> Assign(IEnumerable<string> stationIds, int highest)
    {
        List<string> ids = stationIds.Order(StringComparer.Ordinal).ToList();
        var result = new Dictionary<string, int>();
        var taken = new HashSet<int>();
        foreach (string id in ids)
            if (Places.TryGetValue(id, out int place) && place >= 1 && place <= highest && taken.Add(place)) result[id] = place;
        foreach (string id in ids.Where(id => !result.ContainsKey(id)))
        {
            int place = 1;
            while (!taken.Add(place)) place++;
            result[id] = place;
        }
        return result;
    }
}
