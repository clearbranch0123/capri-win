namespace Capri.Desktop.Core.Ipc;

/// <summary>
/// Tracks host-created temporary attachment files (screen region snips and pasted clipboard PNGs)
/// so they are deterministically deleted after sending, removing, rejecting, or exiting — while never
/// touching user-selected files attached via file picker or drag-and-drop.
/// </summary>
public sealed class TempAttachmentTracker
{
    private readonly object _lock = new();
    private readonly HashSet<string> _trackedPaths = new(StringComparer.OrdinalIgnoreCase);

    public int Count
    {
        get
        {
            lock (_lock)
            {
                return _trackedPaths.Count;
            }
        }
    }

    public void RegisterTempFile(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }
        var full = Path.GetFullPath(path);
        lock (_lock)
        {
            _trackedPaths.Add(full);
        }
    }

    public bool IsTracked(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }
        var full = Path.GetFullPath(path);
        lock (_lock)
        {
            return _trackedPaths.Contains(full);
        }
    }

    public bool DiscardTempFile(string? path)
    {
        RegisterTempFile(path);
        return DeleteIfTemp(path);
    }

    public bool DeleteIfTemp(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        var full = Path.GetFullPath(path);
        lock (_lock)
        {
            if (!_trackedPaths.Contains(full))
            {
                return false;
            }
        }

        bool existedBefore = File.Exists(full);
        bool deletedNow = TryDeleteFile(full);
        if (!File.Exists(full))
        {
            lock (_lock)
            {
                _trackedPaths.Remove(full);
            }
            return deletedNow || !existedBefore;
        }
        return false;
    }

    public int CleanupAll()
    {
        string[] snapshot;
        lock (_lock)
        {
            snapshot = _trackedPaths.ToArray();
        }

        int deleted = 0;
        var removed = new List<string>(snapshot.Length);
        foreach (var path in snapshot)
        {
            bool existedBefore = File.Exists(path);
            if (TryDeleteFile(path) && existedBefore)
            {
                deleted++;
            }
            if (!File.Exists(path))
            {
                removed.Add(path);
            }
        }

        if (removed.Count > 0)
        {
            lock (_lock)
            {
                foreach (var path in removed)
                {
                    _trackedPaths.Remove(path);
                }
            }
        }

        return deleted;
    }

    private static bool TryDeleteFile(string fullPath)
    {
        try
        {
            if (File.Exists(fullPath))
            {
                File.Delete(fullPath);
                return true;
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
        return false;
    }
}
