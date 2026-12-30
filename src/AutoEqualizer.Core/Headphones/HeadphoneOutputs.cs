using System.Text.Json;
using AutoEqualizer.Core.Parametric;

namespace AutoEqualizer.Core.Headphones;

/// <summary>The correction chosen for one output.</summary>
/// <param name="Amount">From 0 to 1.</param>
public sealed record HeadphoneSetting(HeadphoneCorrection Correction, double Amount = 1, bool Enabled = true)
{
    private ParametricEq? _filters;

    /// <summary>A copy with another amount has other filters, so they aren't copied.</summary>
    private HeadphoneSetting(HeadphoneSetting other) => (Correction, Amount, Enabled) = (other.Correction, other.Amount, other.Enabled);

    /// <summary>The filters that play, or null if there are none.</summary>
    public ParametricEq? Filters => Enabled && Amount > 0 ? _filters ??= Correction.At(Amount) : null;
}

/// <summary>
/// The correction of each Windows output, in one local file per endpoint. The filters are kept in it, so an update of the
/// list never changes how an output sounds.
/// </summary>
public sealed class HeadphoneOutputs(string folder)
{
    private sealed record Entry(string Name, string Credit, string[] Filters, double Amount, bool Enabled, bool Declined);

    private Guid? _endpoint;

    public HeadphoneSetting? Current { get; private set; }

    /// <summary>The user doesn't want the correction that was offered for this output.</summary>
    public bool Declined { get; private set; }

    public bool HasOutput => _endpoint is not null;

    private string FileFor(Guid id) => Path.Combine(folder, id.ToString("N") + ".json");

    /// <summary>A correction never plays on an output that isn't its own. False if its file can't be read.</summary>
    public bool Select(OutputDevice output)
    {
        var id = output.Status == OutputStatus.Registered && output.EndpointId != Guid.Empty ? output.EndpointId : null;
        if (id == _endpoint) return true;
        (_endpoint, Current, Declined) = (id, null, false);
        if (id is null) return true;
        try
        {
            var entry = JsonSerializer.Deserialize<Entry>(File.ReadAllText(FileFor(id.Value)));
            if (entry is null) return false;
            Declined = entry.Declined;
            if (entry.Filters is not { Length: > 0 }) return true;
            var (filters, error) = FilterFile.Read(string.Join('\n', entry.Filters));
            if (error is not null || entry.Name is null || !(entry.Amount >= 0 && entry.Amount <= 1)) return false;
            Current = new HeadphoneSetting(new HeadphoneCorrection(entry.Name, entry.Credit ?? "", filters), entry.Amount, entry.Enabled);
            return true;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { return true; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return false; }
    }

    /// <summary>False if it couldn't be saved, and then nothing changes.</summary>
    public bool Set(HeadphoneSetting? setting) => Save(setting, declined: Declined || setting is null);

    public bool Decline() => Save(Current, declined: true);

    private bool Save(HeadphoneSetting? setting, bool declined)
    {
        if (_endpoint is not Guid id) return false;
        var entry = new Entry(setting?.Correction.Name ?? "", setting?.Correction.Credit ?? "",
            [.. setting?.Correction.Filters.Select(f => f.Render()) ?? []], setting?.Amount ?? 0, setting?.Enabled == true, declined);
        try
        {
            Directory.CreateDirectory(folder);
            if (SafeFileWriter.Write(FileFor(id), JsonSerializer.Serialize(entry)) != null) return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
        (Current, Declined) = (setting, declined);
        return true;
    }
}
