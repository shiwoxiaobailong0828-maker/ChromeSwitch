using Microsoft.Win32;

namespace ChromeSwitch.SystemLayer.Registry;

internal sealed record RegistryValueSnapshot(
    object? Data,
    RegistryValueKind Kind);

internal interface IRegistryBackend
{
    IRegistryKeyHandle? OpenKey(
        RegistryHive hive,
        RegistryView view,
        string path,
        bool writable);

    IRegistryKeyHandle CreateKey(
        RegistryHive hive,
        RegistryView view,
        string path);

    void DeleteKey(
        RegistryHive hive,
        RegistryView view,
        string path);
}

internal interface IRegistryKeyHandle : IDisposable
{
    bool TryGetValue(string? name, out RegistryValueSnapshot value);

    string[] GetValueNames();

    string[] GetSubKeyNames();

    IRegistryKeyHandle? OpenSubKey(string path, bool writable);

    IRegistryKeyHandle CreateSubKey(string path);

    void SetValue(string? name, object? data, RegistryValueKind kind);

    void DeleteValue(string? name);
}

internal sealed class WindowsRegistryBackend : IRegistryBackend
{
    public IRegistryKeyHandle? OpenKey(
        RegistryHive hive,
        RegistryView view,
        string path,
        bool writable)
    {
        using var root = RegistryKey.OpenBaseKey(hive, view);
        var key = root.OpenSubKey(path, writable);
        return key is null ? null : new WindowsRegistryKeyHandle(key);
    }

    public IRegistryKeyHandle CreateKey(
        RegistryHive hive,
        RegistryView view,
        string path)
    {
        using var root = RegistryKey.OpenBaseKey(hive, view);
        return new WindowsRegistryKeyHandle(root.CreateSubKey(path, writable: true));
    }

    public void DeleteKey(
        RegistryHive hive,
        RegistryView view,
        string path)
    {
        using var root = RegistryKey.OpenBaseKey(hive, view);
        root.DeleteSubKey(path, throwOnMissingSubKey: false);
    }
}

internal sealed class WindowsRegistryKeyHandle : IRegistryKeyHandle
{
    private readonly RegistryKey _key;

    internal WindowsRegistryKeyHandle(RegistryKey key)
    {
        _key = key;
    }

    public bool TryGetValue(string? name, out RegistryValueSnapshot value)
    {
        var valueName = name ?? string.Empty;
        var exists = _key.GetValueNames().Contains(valueName, StringComparer.OrdinalIgnoreCase);
        if (!exists)
        {
            value = new RegistryValueSnapshot(null, RegistryValueKind.None);
            return false;
        }

        value = new RegistryValueSnapshot(
            _key.GetValue(valueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames),
            _key.GetValueKind(valueName));
        return true;
    }

    public string[] GetValueNames() => _key.GetValueNames();

    public string[] GetSubKeyNames() => _key.GetSubKeyNames();

    public IRegistryKeyHandle? OpenSubKey(string path, bool writable)
    {
        var key = _key.OpenSubKey(path, writable);
        return key is null ? null : new WindowsRegistryKeyHandle(key);
    }

    public IRegistryKeyHandle CreateSubKey(string path)
    {
        return new WindowsRegistryKeyHandle(_key.CreateSubKey(path, writable: true));
    }

    public void SetValue(string? name, object? data, RegistryValueKind kind)
    {
        _key.SetValue(name ?? string.Empty, data!, kind);
    }

    public void DeleteValue(string? name)
    {
        _key.DeleteValue(name ?? string.Empty, throwOnMissingValue: false);
    }

    public void Dispose() => _key.Dispose();
}
