using System.Text.Json.Serialization;
using System.Text.Json;
using Chordly.Configuration;
using Microsoft.Extensions.Options;

namespace Chordly.Identity;

/// <summary>What the bot should look like in one server. A missing field means "leave it as Discord has it".</summary>
public sealed record StoredIdentity(string? Nickname, string? Bio);

/// <summary>
/// Remembers each server's bot identity in a small JSON file, so a name chosen with <c>/botname</c> (or a tool) survives
/// restarts and can be put back when Discord's copy drifts. The file is read once and kept in memory; every change rewrites it
/// through a temporary file and a rename, so a crash cannot leave a half-written store. A file that cannot be parsed is set
/// aside (never overwritten) and the store starts empty.
/// </summary>
public sealed class IdentityStore
{
    internal const string FileName = "identities.json";

    private readonly string _directory;
    private readonly string _path;
    private readonly Lock _gate = new();
    private Dictionary<GuildId, StoredIdentity>? _entries;

    public IdentityStore(IOptions<ChordlyOptions> options)
        : this(DirectoryFor(options.Value))
    {
    }

    internal IdentityStore(string directory)
    {
        _directory = directory;
        _path = Path.Combine(directory, FileName);
    }

    /// <summary>Set when a corrupt file was set aside, so the host can tell the operator once.</summary>
    internal string? SetAsidePath { get; private set; }

    /// <summary>The stored identity of a server.</summary>
    /// <param name="guildId">ID of the server.</param>
    /// <returns>The identity, or null when none is stored.</returns>
    public StoredIdentity? Get(GuildId guildId)
    {
        lock (_gate)
        {
            return Load().GetValueOrDefault(guildId);
        }
    }

    /// <summary>All stored servers, for the startup correction.</summary>
    /// <returns>Every stored identity with its server ID.</returns>
    public IReadOnlyList<KeyValuePair<GuildId, StoredIdentity>> All()
    {
        lock (_gate)
        {
            return [.. Load()];
        }
    }

    /// <summary>Changes one server's entry. An entry with no nickname and no bio is removed. Throws <see cref="IOException"/> if the file cannot be written; the change is then not kept in memory either.</summary>
    /// <param name="guildId">ID of the server.</param>
    /// <param name="change">Receives the stored identity (or null) and returns the new one (or null to forget it).</param>
    public void Update(GuildId guildId, Func<StoredIdentity?, StoredIdentity?> change)
    {
        lock (_gate)
        {
            var entries = Load();
            var before = entries.GetValueOrDefault(guildId);
            var changed = change(before);
            var after = changed is { Nickname: not null } or { Bio: not null } ? changed : null;
            if (Equals(before, after))
            {
                return;
            }

            var next = new Dictionary<GuildId, StoredIdentity>(entries);
            if (after is null)
            {
                next.Remove(guildId);
            }
            else
            {
                next[guildId] = after;
            }

            Save(next);
            _entries = next;
        }
    }

    /// <summary>Forgets a server's stored identity.</summary>
    /// <param name="guildId">ID of the server.</param>
    public void Remove(GuildId guildId) => Update(guildId, static _ => null);

    /// <summary>Reads the identity file once and keeps it in memory; a file that cannot be read is set aside.</summary>
    /// <returns>The stored identities by server ID.</returns>
    private Dictionary<GuildId, StoredIdentity> Load()
    {
        if (_entries is not null)
        {
            return _entries;
        }

        _entries = [];
        if (!File.Exists(_path))
        {
            return _entries;
        }

        try
        {
            using var stream = File.OpenRead(_path);
            var file = JsonSerializer.Deserialize(stream, IdentityJson.Default.StoreFile);
            foreach (var (key, value) in file?.Servers ?? [])
            {
                if (ulong.TryParse(key, out var id) && value is not null)
                {
                    _entries[new GuildId(id)] = value;
                }
            }
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            _entries = [];
            SetAside();
        }

        return _entries;
    }

    /// <summary>Renames an unreadable identity file so it is not overwritten and the store starts empty.</summary>
    private void SetAside()
    {
        try
        {
            var aside = $"{_path}.corrupt-{DateTime.UtcNow:yyyyMMddHHmmss}";
            File.Move(_path, aside);
            SetAsidePath = aside;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Nothing more can be done; the next save will report if the folder is not writable.
        }
    }

    /// <summary>Writes the identity file through a temporary file so a crash cannot leave half a file.</summary>
    /// <param name="entries">The identities to write.</param>
    private void Save(Dictionary<GuildId, StoredIdentity> entries)
    {
        Directory.CreateDirectory(_directory);

        StoreFile file = new(entries.ToDictionary(e => e.Key.ToString(System.Globalization.CultureInfo.InvariantCulture), e => e.Value));
        var temporary = Path.Combine(_directory, $"{FileName}.{Guid.NewGuid():N}.tmp");
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, file, IdentityJson.Default.StoreFile);
                stream.Flush(flushToDisk: true);
            }

            File.Move(temporary, _path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary))
            {
                File.Delete(temporary);
            }
        }
    }

    /// <summary>The folder the identity file lives in: the configured data directory, or the per-user application data folder.</summary>
    /// <param name="options">The server's options.</param>
    /// <returns>The folder path.</returns>
    private static string DirectoryFor(ChordlyOptions options)
        => string.IsNullOrWhiteSpace(options.DataDirectory)
            ? DefaultDirectory(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData))
            : options.DataDirectory.Trim();

    /// <summary>
    /// The per-user folder for the identity file. Before the project was renamed it was called <c>DiscordMcp</c>; that folder is moved
    /// to the new name once, so the stored bot names and bios are not lost. If it cannot be moved (it is in use, or not ours to move),
    /// the old folder keeps being used.
    /// </summary>
    /// <param name="applicationData">The per-user application data folder.</param>
    /// <returns>The folder path.</returns>
    internal static string DefaultDirectory(string applicationData)
    {
        var current = Path.Combine(applicationData, "Chordly");
        var former = Path.Combine(applicationData, "DiscordMcp");
        if (Directory.Exists(current) || !Directory.Exists(former))
        {
            return current;
        }

        try
        {
            Directory.Move(former, current);
            return current;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return former;
        }
    }

    internal sealed record StoreFile(Dictionary<string, StoredIdentity> Servers);
}

[JsonSourceGenerationOptions(WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(IdentityStore.StoreFile))]
internal sealed partial class IdentityJson : JsonSerializerContext;
