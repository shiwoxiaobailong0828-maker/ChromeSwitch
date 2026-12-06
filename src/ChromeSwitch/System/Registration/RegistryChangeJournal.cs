using System.IO;
using System.Runtime.InteropServices;
using System.Security;
using ChromeSwitch.SystemLayer.Registry;
using Microsoft.Win32;

namespace ChromeSwitch.SystemLayer.Registration;

internal sealed record RegistryLocation(
    RegistryHive Hive,
    RegistryView View,
    string Path);

internal sealed class RegistryChangeJournal
{
    private readonly IRegistryBackend _backend;
    private readonly List<JournalEntry> _entries = [];
    private readonly HashSet<string> _capturedValues = new(StringComparer.OrdinalIgnoreCase);

    internal RegistryChangeJournal(IRegistryBackend backend)
    {
        _backend = backend ?? throw new ArgumentNullException(nameof(backend));
    }

    internal int Count => _entries.Count;

    internal void CaptureValue(RegistryLocation location, string? valueName)
    {
        var captureKey = $"{location.Hive}|{location.View}|{location.Path}|{valueName ?? string.Empty}";
        if (!_capturedValues.Add(captureKey))
        {
            return;
        }

        RegistryValueSnapshot? previous = null;
        using (var key = _backend.OpenKey(location.Hive, location.View, location.Path, writable: false))
        {
            if (key is not null && key.TryGetValue(valueName, out var value))
            {
                previous = value;
            }
        }

        _entries.Add(new ValueEntry(location, valueName, previous));
    }

    internal void RecordKeyCreated(RegistryLocation location)
    {
        _entries.Add(new KeyEntry(location, WasCreated: true));
    }

    internal void RecordKeyDeleted(RegistryLocation location)
    {
        _entries.Add(new KeyEntry(location, WasCreated: false));
    }

    internal IReadOnlyList<string> Rollback()
    {
        var errors = new List<string>();
        for (var index = _entries.Count - 1; index >= 0; index--)
        {
            try
            {
                switch (_entries[index])
                {
                    case ValueEntry value:
                        RestoreValue(value);
                        break;
                    case KeyEntry key when key.WasCreated:
                        DeleteCreatedKeyIfEmpty(key.Location);
                        break;
                    case KeyEntry key:
                        _backend.CreateKey(key.Location.Hive, key.Location.View, key.Location.Path)
                            .Dispose();
                        break;
                }
            }
            catch (Exception exception) when (IsRegistryException(exception))
            {
                errors.Add($"恢复 {_entries[index].Location.Path} 时失败。");
            }
        }

        return errors;
    }

    private void RestoreValue(ValueEntry entry)
    {
        if (entry.Previous is null)
        {
            using var key = _backend.OpenKey(
                entry.Location.Hive,
                entry.Location.View,
                entry.Location.Path,
                writable: true);
            key?.DeleteValue(entry.ValueName);
            return;
        }

        using var restored = _backend.CreateKey(
            entry.Location.Hive,
            entry.Location.View,
            entry.Location.Path);
        restored.SetValue(
            entry.ValueName,
            entry.Previous.Data,
            entry.Previous.Kind);
    }

    private void DeleteCreatedKeyIfEmpty(RegistryLocation location)
    {
        using var key = _backend.OpenKey(location.Hive, location.View, location.Path, writable: false);
        if (key is null)
        {
            return;
        }

        if (key.GetValueNames().Length == 0 && key.GetSubKeyNames().Length == 0)
        {
            _backend.DeleteKey(location.Hive, location.View, location.Path);
        }
    }

    private static bool IsRegistryException(Exception exception)
    {
        return exception is IOException or
            UnauthorizedAccessException or
            SecurityException or
            InvalidOperationException or
            ArgumentException or
            ExternalException;
    }

    private abstract record JournalEntry(RegistryLocation Location);

    private sealed record ValueEntry(
        RegistryLocation Location,
        string? ValueName,
        RegistryValueSnapshot? Previous) : JournalEntry(Location);

    private sealed record KeyEntry(
        RegistryLocation Location,
        bool WasCreated) : JournalEntry(Location);
}
