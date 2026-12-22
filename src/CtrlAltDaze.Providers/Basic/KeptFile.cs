using System.Text.Json;
using CtrlAltDaze.Runtime.Providers;

namespace CtrlAltDaze.Providers.Basic;

/// <summary>
/// What survives a restart (D-181): the flags and saved values whose step says "Keep after a restart", in one small JSON file next to the
/// run history. Read on first use and written only when a kept one changes (nothing runs while idle). Fail-soft: a file that isn't JSON is set
/// aside as <c>.bad</c> and starts empty; one that can't be read right now is never written over.
/// </summary>
public sealed class KeptFile(string path, Action<string, Exception?>? log = null)
{
    public const string FileName = "kept.json";

    /// <summary>The names come from flows and from values, so the file is bounded.</summary>
    public const int MaxEntries = 500;

    internal const string Flags = "flags", Values = "values";

    private readonly Lock _lock = new();
    private Dictionary<string, Dictionary<string, string>>? _sections;

    /// <summary>The name is written to the file too, so a private one can't be kept either (D-014).</summary>
    internal static void RefusePrivateName(StepContext context)
    {
        if (context.IsPrivate("name"))
            throw new StepFailedException("This name may be private, so it isn't written to disk. Use another name, or turn off \"Keep after a restart\".");
    }

    /// <summary>What is kept under <paramref name="name"/> (case ignored), or null.</summary>
    internal string? Read(string section, string name)
    {
        lock (_lock)
            return Load() is { } all ? all[section].GetValueOrDefault(name) : null;
    }

    /// <summary>Keeps <paramref name="text"/>, or forgets the name when it is null. Returns why it couldn't, in words that never hold the text.</summary>
    internal string? Write(string section, string name, string? text)
    {
        lock (_lock)
        {
            if (Load() is not { } all)
                return "the file of kept values can't be read right now";
            var entries = all[section];
            var had = entries.TryGetValue(name, out var was);
            if (text == was)
                return null;
            if (!had && all.Values.Sum(s => s.Count) >= MaxEntries)
                return $"{MaxEntries} are kept already";
            if (text is null)
                entries.Remove(name);
            else
                entries[name] = text;
            try
            {
                Save(all);
                return null;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Memory stays what the disk holds, so the next change tries again.
                if (had)
                    entries[name] = was!;
                else
                    entries.Remove(name);
                log?.Invoke($"kept: {path} not written", e);
                return "the file couldn't be written";
            }
        }
    }

    private Dictionary<string, Dictionary<string, string>>? Load()
    {
        if (_sections is not null)
            return _sections;
        var read = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal)
        {
            [Flags] = new(StringComparer.OrdinalIgnoreCase),
            [Values] = new(StringComparer.OrdinalIgnoreCase),
        };
        try
        {
            // Not File.Exists: it also says no when the file can't be looked at, and an empty start would then write over it.
            using var document = JsonDocument.Parse(File.ReadAllBytes(path));
            foreach (var (name, entries) in read)
            {
                if (!document.RootElement.TryGetProperty(name, out var section))
                    continue;
                foreach (var entry in section.EnumerateObject())
                    entries[entry.Name] = entry.Value.GetString() ?? "";
            }
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            // Nothing kept yet.
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException)
        {
            log?.Invoke($"kept: {path} isn't readable, starting empty", e);
            foreach (var entries in read.Values)
                entries.Clear();
            try
            {
                File.Move(path, path + ".bad", overwrite: true);
            }
            catch (Exception move) when (move is IOException or UnauthorizedAccessException)
            {
                log?.Invoke($"kept: {path} not set aside", move);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            log?.Invoke($"kept: {path} not read", e);
            return null; // asked again next time
        }
        return _sections = read;
    }

    /// <summary>Written beside and moved over, so a crash leaves the old file or the new one (D-004).</summary>
    private void Save(Dictionary<string, Dictionary<string, string>> all)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var temp = path + ".tmp";
        using (var stream = File.Create(temp))
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
        {
            writer.WriteStartObject();
            foreach (var (name, entries) in all)
            {
                writer.WriteStartObject(name);
                foreach (var (key, text) in entries)
                    writer.WriteString(key, text);
                writer.WriteEndObject();
            }
            writer.WriteEndObject();
        }
        File.Move(temp, path, overwrite: true);
    }
}
