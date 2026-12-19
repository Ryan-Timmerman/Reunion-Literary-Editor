using System.Collections.Concurrent;

namespace ReunionLiterary.LoadTest;

/// <summary>
/// What has been created so far, one "key TAB item ID" line each, so a run that stopped carries on where it was. There is one file per
/// universe, so a fresh server starts from nothing.
/// </summary>
public sealed class Journal : IDisposable
{
    private readonly ConcurrentDictionary<string, Guid> _done = new(StringComparer.Ordinal);
    private readonly StreamWriter? _writer;
    private readonly Lock _gate = new();

    /// <param name="path">The file, or null to remember only for this run.</param>
    public Journal(string? path)
    {
        if (path is null)
        {
            return;
        }

        if (File.Exists(path))
        {
            foreach (var parts in File.ReadLines(path).Select(l => l.Split('\t')))
            {
                if (parts.Length == 2 && Guid.TryParse(parts[1], out var id))
                {
                    _done[parts[0]] = id;
                }
            }
        }

        _writer = new StreamWriter(path, append: true) { AutoFlush = true };
    }

    public int Count => _done.Count;

    public ICollection<KeyValuePair<string, Guid>> Entries => _done.ToArray();

    public bool TryGet(string key, out Guid id) => _done.TryGetValue(key, out id);

    public void Add(string key, Guid id)
    {
        _done[key] = id;
        lock (_gate)
        {
            _writer?.WriteLine($"{key}\t{id}");
        }
    }

    public void Dispose() => _writer?.Dispose();
}
