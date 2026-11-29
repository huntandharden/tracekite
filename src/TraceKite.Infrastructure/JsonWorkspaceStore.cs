using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using TraceKite.Application;
using TraceKite.Domain;

namespace TraceKite.Infrastructure;

public sealed class JsonWorkspaceStore(string directory) : IWorkspaceStore
{
    private const int SchemaVersion = 1;
    private const int HistoryLimit = 200;
    private const int ProfileLimit = 256;
    private const int FileLimit = 4 * 1024 * 1024;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        IgnoreReadOnlyProperties = true,
        Converters = { new JsonStringEnumConverter(namingPolicy: null, allowIntegerValues: false) }
    };

    public async Task<IReadOnlyList<DeviceProfile>> LoadProfilesAsync(CancellationToken cancellationToken)
    {
        await using var fileLock = await LockAsync(cancellationToken);
        return await ReadProfilesAsync(cancellationToken);
    }

    public async Task SaveProfileAsync(
        DeviceProfile profile, DeviceProfile? expected, CancellationToken cancellationToken)
    {
        profile = profile.Validate();
        await using var fileLock = await LockAsync(cancellationToken);
        var profiles = await ReadProfilesAsync(cancellationToken);
        var index = profiles.FindIndex(item => item.Id == profile.Id);
        if ((index >= 0 && profiles[index] != expected) || (index < 0 && expected is not null))
            throw new ProfileConflictException();
        if (index >= 0)
        {
            profiles[index] = profile;
        }
        else
        {
            if (profiles.Count >= ProfileLimit)
                throw new InvalidOperationException("Profil sınırına ulaşıldı.");
            profiles.Add(profile);
        }

        await WriteAsync("profiles.json", profiles, cancellationToken);
    }

    public async Task<IReadOnlyList<VersionRun>> LoadRunsAsync(CancellationToken cancellationToken)
    {
        await using var fileLock = await LockAsync(cancellationToken);
        return await ReadAsync<VersionRun>("runs.json", cancellationToken);
    }

    public async Task RecordRunAsync(VersionRun run, CancellationToken cancellationToken)
    {
        await using var fileLock = await LockAsync(cancellationToken);
        var runs = await ReadAsync<VersionRun>("runs.json", cancellationToken);
        if (runs.Any(existing => existing.RunId == run.RunId))
            return;
        var recent = runs.Append(run).OrderByDescending(item => item.FinishedAtUtc).Take(HistoryLimit).ToList();
        await WriteAsync("runs.json", recent, cancellationToken);
    }

    private async Task<List<DeviceProfile>> ReadProfilesAsync(CancellationToken cancellationToken)
    {
        var profiles = await ReadAsync<DeviceProfile>("profiles.json", cancellationToken);
        try
        {
            if (profiles.Count > ProfileLimit || profiles.Select(item => item.Id).Distinct().Count() != profiles.Count)
                throw new ArgumentException();
            return profiles.Select(item => item.Validate()).ToList();
        }
        catch (ArgumentException exception)
        {
            throw new InvalidDataException("Profil dosyasındaki bir kayıt geçersiz.", exception);
        }
    }

    private async Task<FileStream> LockAsync(CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, "workspace.lock");
        var elapsed = Stopwatch.StartNew();
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException) when (elapsed.Elapsed < TimeSpan.FromSeconds(2))
            {
                await Task.Delay(40, cancellationToken);
            }
        }
    }

    private async Task<List<T>> ReadAsync<T>(string name, CancellationToken cancellationToken) where T : class
    {
        string path = Path.Combine(directory, name);
        FileStream stream;
        try
        {
            stream = File.OpenRead(path);
        }
        catch (FileNotFoundException)
        {
            return [];
        }

        await using (stream)
        {
            if (stream.Length > FileLimit)
                throw new InvalidDataException("Yerel veri dosyası boyut sınırını aşıyor.");
            try
            {
                var document = await JsonSerializer.DeserializeAsync<StoreDocument<T>>(stream, JsonOptions, cancellationToken);
                if (document is not { SchemaVersion: SchemaVersion, Items: { } items } ||
                    items.Any(item => item is null))
                    throw new InvalidDataException("Yerel veri biçimi desteklenmiyor.");
                return items;
            }
            catch (JsonException exception)
            {
                throw new InvalidDataException("Yerel veri dosyası okunamadı.", exception);
            }
        }
    }

    private async Task WriteAsync<T>(string name, List<T> items, CancellationToken cancellationToken)
    {
        string path = Path.Combine(directory, name);
        string temporary = path + ".tmp";
        try
        {
            await using (var destination = new FileStream(
                temporary, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.Asynchronous))
            {
                await JsonSerializer.SerializeAsync(destination, new StoreDocument<T>(SchemaVersion, items),
                    JsonOptions, cancellationToken);
                await destination.FlushAsync(cancellationToken);
                destination.Flush(flushToDisk: true);
            }

            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    private sealed record StoreDocument<T>(int SchemaVersion, List<T> Items);
}
