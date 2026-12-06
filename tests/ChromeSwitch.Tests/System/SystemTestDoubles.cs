using System.IO;
using ChromeSwitch.SystemLayer.Files;
using ChromeSwitch.SystemLayer.Registry;
using Microsoft.Win32;

namespace ChromeSwitch.Tests.SystemLayerTests;

internal sealed class FakeLocalFileSystem : ILocalFileSystem
{
    public HashSet<string> Files { get; } = new(StringComparer.OrdinalIgnoreCase);

    public HashSet<string> Directories { get; } = new(StringComparer.OrdinalIgnoreCase);

    public Dictionary<string, long> Lengths { get; } = new(StringComparer.OrdinalIgnoreCase);

    public Dictionary<string, FileAttributes> Attributes { get; } =
        new(StringComparer.OrdinalIgnoreCase);

    public Dictionary<string, string?> Links { get; } = new(StringComparer.OrdinalIgnoreCase);

    public Dictionary<string, DriveType> Drives { get; } = new(StringComparer.OrdinalIgnoreCase);

    public Dictionary<string, byte[]> Contents { get; } = new(StringComparer.OrdinalIgnoreCase);

    public HashSet<string> FailedReads { get; } = new(StringComparer.OrdinalIgnoreCase);

    public List<string> ReadPaths { get; } = [];

    public List<string> FileCheckPaths { get; } = [];

    public List<string> DirectoryCheckPaths { get; } = [];

    public bool FileExists(string path)
    {
        FileCheckPaths.Add(path);
        return Files.Contains(path) || File.Exists(path);
    }

    public bool DirectoryExists(string path)
    {
        DirectoryCheckPaths.Add(path);
        var fullPath = Path.GetFullPath(path);
        if (string.Equals(Path.GetPathRoot(fullPath), fullPath, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return Directories.Contains(path) || Directory.Exists(path);
    }

    public DriveType GetDriveType(string path)
    {
        if (Drives.TryGetValue(path, out var configured))
        {
            return configured;
        }

        var root = Path.GetPathRoot(path);
        return string.Equals(root, @"Z:\", StringComparison.OrdinalIgnoreCase)
            ? DriveType.Network
            : DriveType.Fixed;
    }

    public long GetFileLength(string path)
    {
        if (Lengths.TryGetValue(path, out var length))
        {
            return length;
        }

        return Contents.TryGetValue(path, out var content)
            ? content.Length
            : new FileInfo(path).Length;
    }

    public FileAttributes GetAttributes(string path)
    {
        return Attributes.TryGetValue(path, out var attributes)
            ? attributes
            : FileAttributes.Normal;
    }

    public string? ResolveLinkTarget(string path)
    {
        return Links.TryGetValue(path, out var target) ? target : null;
    }

    public Stream OpenRead(string path, FileShare share)
    {
        ReadPaths.Add(path);
        if (FailedReads.Contains(path))
        {
            throw new UnauthorizedAccessException("合成读取失败");
        }

        if (Contents.TryGetValue(path, out var content))
        {
            return new MemoryStream(content.ToArray(), writable: false);
        }

        return new FileStream(path, FileMode.Open, FileAccess.Read, share);
    }

    public void AddFile(string path, string? content = null, long? length = null)
    {
        Files.Add(path);
        if (content is not null)
        {
            Contents[path] = System.Text.Encoding.UTF8.GetBytes(content);
        }

        if (length.HasValue)
        {
            Lengths[path] = length.Value;
        }
    }

    public void AddDirectory(string path)
    {
        var current = Path.GetFullPath(path);
        while (true)
        {
            Directories.Add(current);
            var parent = Directory.GetParent(current);
            if (parent is null)
            {
                break;
            }

            current = parent.FullName;
        }
    }
}

internal sealed record RegistryOperation(
    string Action,
    RegistryHive Hive,
    RegistryView View,
    string Path,
    string? ValueName,
    RegistryValueKind? Kind);

internal sealed class FakeRegistryBackend : IRegistryBackend
{
    private readonly Dictionary<string, FakeRegistryKey> _keys =
        new(StringComparer.OrdinalIgnoreCase);

    public List<RegistryOperation> Operations { get; } = [];

    public Func<RegistryOperation, bool>? FailOperation { get; set; }

    public IRegistryKeyHandle? OpenKey(
        RegistryHive hive,
        RegistryView view,
        string path,
        bool writable)
    {
        var operation = new RegistryOperation("Open", hive, view, path, null, null);
        if (ShouldFail(operation))
        {
            throw new UnauthorizedAccessException("合成注册表读取失败");
        }

        return _keys.ContainsKey(KeyId(hive, view, path))
            ? new FakeRegistryKeyHandle(this, hive, view, path)
            : null;
    }

    public IRegistryKeyHandle CreateKey(
        RegistryHive hive,
        RegistryView view,
        string path)
    {
        var operation = new RegistryOperation("Create", hive, view, path, null, null);
        Operations.Add(operation);
        if (ShouldFail(operation))
        {
            throw new UnauthorizedAccessException("合成注册表创建失败");
        }

        EnsureKey(hive, view, path);
        return new FakeRegistryKeyHandle(this, hive, view, path);
    }

    public void DeleteKey(RegistryHive hive, RegistryView view, string path)
    {
        var operation = new RegistryOperation("DeleteKey", hive, view, path, null, null);
        Operations.Add(operation);
        if (ShouldFail(operation))
        {
            throw new UnauthorizedAccessException("合成注册表删除失败");
        }

        var id = KeyId(hive, view, path);
        if (_keys.Keys.Any(key => key.StartsWith(id + "\\", StringComparison.OrdinalIgnoreCase)))
        {
            throw new IOException("合成键仍含子键");
        }

        _keys.Remove(id);
    }

    public bool KeyExists(RegistryHive hive, RegistryView view, string path)
    {
        return _keys.ContainsKey(KeyId(hive, view, path));
    }

    public void SeedValue(
        RegistryHive hive,
        RegistryView view,
        string path,
        string? name,
        object? data,
        RegistryValueKind kind = RegistryValueKind.String)
    {
        EnsureKey(hive, view, path);
        _keys[KeyId(hive, view, path)].Values[name ?? string.Empty] =
            new RegistryValueSnapshot(data, kind);
    }

    public RegistryValueSnapshot? ReadValue(
        RegistryHive hive,
        RegistryView view,
        string path,
        string? name)
    {
        return _keys.TryGetValue(KeyId(hive, view, path), out var key) &&
               key.Values.TryGetValue(name ?? string.Empty, out var value)
            ? value
            : null;
    }

    public string[] GetValueNames(RegistryHive hive, RegistryView view, string path)
    {
        return _keys.TryGetValue(KeyId(hive, view, path), out var key)
            ? key.Values.Keys.ToArray()
            : [];
    }

    public string[] GetSubKeyNames(RegistryHive hive, RegistryView view, string path)
    {
        var prefix = KeyId(hive, view, path) + "\\";
        return _keys.Keys
            .Where(key => key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            .Select(key => key[prefix.Length..])
            .Where(relative => !relative.Contains('\\'))
            .Select(relative => relative.Split('|')[^1])
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public void ClearOperations() => Operations.Clear();

    private void SetValue(
        RegistryHive hive,
        RegistryView view,
        string path,
        string? name,
        object? data,
        RegistryValueKind kind)
    {
        var operation = new RegistryOperation("Set", hive, view, path, name, kind);
        Operations.Add(operation);
        if (ShouldFail(operation))
        {
            throw new UnauthorizedAccessException("合成注册表写入失败");
        }

        EnsureKey(hive, view, path);
        _keys[KeyId(hive, view, path)].Values[name ?? string.Empty] =
            new RegistryValueSnapshot(data, kind);
    }

    private void DeleteValue(RegistryHive hive, RegistryView view, string path, string? name)
    {
        var operation = new RegistryOperation("DeleteValue", hive, view, path, name, null);
        Operations.Add(operation);
        if (ShouldFail(operation))
        {
            throw new UnauthorizedAccessException("合成注册表值删除失败");
        }

        if (_keys.TryGetValue(KeyId(hive, view, path), out var key))
        {
            key.Values.Remove(name ?? string.Empty);
        }
    }

    private bool ShouldFail(RegistryOperation operation)
    {
        return FailOperation?.Invoke(operation) == true;
    }

    private void EnsureKey(RegistryHive hive, RegistryView view, string path)
    {
        var segments = path.Split('\\', StringSplitOptions.RemoveEmptyEntries);
        var current = string.Empty;
        foreach (var segment in segments)
        {
            current = current.Length == 0 ? segment : current + "\\" + segment;
            var id = KeyId(hive, view, current);
            _keys.TryAdd(id, new FakeRegistryKey());
        }
    }

    private static string KeyId(RegistryHive hive, RegistryView view, string path)
    {
        return $"{hive}|{view}|{path.Trim('\\')}";
    }

    private sealed class FakeRegistryKey
    {
        public Dictionary<string, RegistryValueSnapshot> Values { get; } =
            new(StringComparer.OrdinalIgnoreCase);
    }

    private sealed class FakeRegistryKeyHandle : IRegistryKeyHandle
    {
        private readonly FakeRegistryBackend _backend;
        private readonly RegistryHive _hive;
        private readonly RegistryView _view;
        private readonly string _path;

        internal FakeRegistryKeyHandle(
            FakeRegistryBackend backend,
            RegistryHive hive,
            RegistryView view,
            string path)
        {
            _backend = backend;
            _hive = hive;
            _view = view;
            _path = path;
        }

        public bool TryGetValue(string? name, out RegistryValueSnapshot value)
        {
            var snapshot = _backend.ReadValue(_hive, _view, _path, name);
            value = snapshot ?? new RegistryValueSnapshot(null, RegistryValueKind.None);
            return snapshot is not null;
        }

        public string[] GetValueNames() => _backend.GetValueNames(_hive, _view, _path);

        public string[] GetSubKeyNames() => _backend.GetSubKeyNames(_hive, _view, _path);

        public IRegistryKeyHandle? OpenSubKey(string path, bool writable)
        {
            return _backend.OpenKey(_hive, _view, Combine(path), writable);
        }

        public IRegistryKeyHandle CreateSubKey(string path)
        {
            return _backend.CreateKey(_hive, _view, Combine(path));
        }

        public void SetValue(string? name, object? data, RegistryValueKind kind)
        {
            _backend.SetValue(_hive, _view, _path, name, data, kind);
        }

        public void DeleteValue(string? name)
        {
            _backend.DeleteValue(_hive, _view, _path, name);
        }

        public void Dispose()
        {
        }

        private string Combine(string child) => _path + "\\" + child;
    }
}
