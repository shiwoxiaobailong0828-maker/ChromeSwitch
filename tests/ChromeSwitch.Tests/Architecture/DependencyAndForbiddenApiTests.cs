using System.IO;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using ChromeSwitch.Core.Services;
using Xunit;

namespace ChromeSwitch.Tests.Architecture;

public sealed class DependencyAndForbiddenApiTests
{
    [Fact]
    public void 生产二进制没有反向分层网络数据库或危险成员引用()
    {
        var assemblyPath = typeof(UrlValidator).Assembly.Location;
        var scan = ProductionBinaryScanner.Scan(assemblyPath);

        Assert.True(scan.TypeReferenceCount > 20, "二进制扫描没有读到足够的 TypeRef，结果不可信。");
        Assert.True(scan.MemberReferenceCount > 20, "二进制扫描没有读到足够的 MemberRef，结果不可信。");
        Assert.Contains("System.Net.IPAddress", scan.TypeReferences);
        Assert.DoesNotContain(scan.Violations, item => item.Contains("IPAddress", StringComparison.Ordinal));
        Assert.Empty(scan.Violations);
    }

    [Fact]
    public void 生产源码和项目文件守住分层发布与注册边界()
    {
        var root = LocateRepositoryRoot();
        var violations = ProductionSourceScanner.Scan(root);

        Assert.Empty(violations);
    }

    [Fact]
    public void 违规源码样例必定被扫描器拒绝()
    {
        var samples = new[]
        {
            new SourceSample(
                "Core/Bad.cs",
                "namespace ChromeSwitch.Core; " +
                "public sealed class Bad { private ChromeSwitch.UI.Views.MainWindow? value; }"),
            new SourceSample(
                "System/Bad.cs",
                "namespace ChromeSwitch.SystemLayer; " +
                "public sealed class Bad { private ChromeSwitch.UI.Views.MainWindow? value; }"),
            new SourceSample(
                "Core/Bad.cs",
                "namespace ChromeSwitch.System; public sealed class Bad { }"),
            new SourceSample(
                "Core/Bad.cs",
                "using System.Net.Http; namespace ChromeSwitch.Core; " +
                "public sealed class Bad { private HttpClient? client; }"),
            new SourceSample(
                "System/Bad.cs",
                "using System.Net.Sockets; namespace ChromeSwitch.SystemLayer; " +
                "public sealed class Bad { private Socket? socket; }"),
            new SourceSample(
                "System/Bad.cs",
                "namespace ChromeSwitch.SystemLayer; public sealed class Bad { " +
                "void Run() { var start = new System.Diagnostics.ProcessStartInfo(); " +
                "start.Arguments = url; } }"),
            new SourceSample(
                "System/Bad.cs",
                "namespace ChromeSwitch.SystemLayer; public sealed class Bad { " +
                "void Run() { var start = new System.Diagnostics.ProcessStartInfo " +
                "{ UseShellExecute = true }; } }"),
            new SourceSample(
                "System/Bad.cs",
                "namespace ChromeSwitch.SystemLayer; public sealed class Bad { " +
                "string Run() => typeof(System.Reflection.Assembly).Assembly.Location; }"),
            new SourceSample(
                "System/Bad.cs",
                "namespace ChromeSwitch.SystemLayer; public sealed class Bad { " +
                "void Run(Microsoft.Win32.RegistryKey key) { key.SetValue(\"x\", \"y\"); } }"),
            new SourceSample(
                "System/Bad.cs",
                "namespace ChromeSwitch.SystemLayer; public sealed class Bad { " +
                "const string Path = @\"Software\\Classes\\http\"; }"),
        };

        foreach (var sample in samples)
        {
            Assert.NotEmpty(ProductionSourceScanner.ScanSample(sample.RelativePath, sample.Text));
        }

        Assert.Empty(ProductionSourceScanner.ScanSample(
            "Core/Services/HostNameNormalizer.cs",
            "using System.Net; using System.Net.Sockets; " +
            "namespace ChromeSwitch.Core.Services; public sealed class HostNameNormalizer { " +
            "bool Run(string text) => IPAddress.TryParse(text, out _); " +
            "AddressFamily Family => AddressFamily.InterNetwork; }"));
        Assert.Empty(ProductionSourceScanner.ScanSample(
            "System/Settings/WindowsSettingsOpener.cs",
            "namespace ChromeSwitch.SystemLayer.Settings; " +
            "public sealed class WindowsSettingsOpener { public void OpenDefaultApps() { " +
            "var start = new System.Diagnostics.ProcessStartInfo { " +
            "FileName = \"ms-settings:defaultapps\", UseShellExecute = true }; } }"));
    }

    [Fact]
    public void 禁用能力谓词能识别网络类型和危险常量而非只看当前结果()
    {
        Assert.NotEmpty(ProductionBinaryScanner.FindForbiddenReferences(
            ["System.Net.IPAddress", "System.Net.Http.HttpClient"]));
        Assert.NotEmpty(ProductionBinaryScanner.FindForbiddenReferences(
            ["System.Net.Sockets.Socket"]));
        Assert.NotEmpty(ProductionBinaryScanner.FindForbiddenReferences(
            ["System.Net.Dns"]));
        Assert.NotEmpty(ProductionBinaryScanner.FindForbiddenReferences(
            ["System.Net.WebRequest"]));
        Assert.Empty(ProductionBinaryScanner.FindForbiddenReferences(
            ["System.Net.IPAddress", "System.Net.Sockets.AddressFamily"]));

        var harmless = Encoding.Unicode.GetBytes("仅做本地主机名解析");
        var harmful = Encoding.Unicode.GetBytes("不要调用 cmd.exe 或 explorer.exe");
        Assert.Empty(ProductionBinaryScanner.FindForbiddenConstantStrings(harmless));
        Assert.Equal(2, ProductionBinaryScanner.FindForbiddenConstantStrings(harmful).Count);
    }

    [Fact]
    public void OnlyManualReleaseClientMayUseHttp()
    {
        var root = Path.Combine(LocateRepositoryRoot(), "src");
        var updateRoot = Path.Combine(root, "ChromeSwitch.Updates");
        var files = Directory.GetFiles(updateRoot, "*.cs", SearchOption.AllDirectories)
            .Select(p => Path.GetRelativePath(updateRoot, p).Replace('\\', '/'))
            .Where(p => !p.StartsWith("bin/") && !p.StartsWith("obj/")).ToArray();
        Assert.Equal("GitHubReleaseClient.cs", Assert.Single(files));
        var source = File.ReadAllText(Path.Combine(updateRoot, files[0]));
        Assert.DoesNotContain("Process.Start", source);
        Assert.DoesNotContain("System.Windows", source);
        Assert.DoesNotContain("System.Net.Sockets", source);
        Assert.DoesNotContain("Registry", source);
        Assert.DoesNotContain("Timer", source);
        var uses = Directory.GetFiles(Path.Combine(root, "ChromeSwitch"), "*.cs", SearchOption.AllDirectories)
            .Where(p => File.ReadAllText(p).Contains("new GitHubReleaseClient(", StringComparison.Ordinal));
        Assert.Equal("MainWindow.Updates.cs", Path.GetFileName(Assert.Single(uses)));
    }

    [Fact]
    public void 测试工程与发布边界没有进入生产依赖()
    {
        var root = LocateRepositoryRoot();
        var project = XDocument.Load(Path.Combine(root, "src", "ChromeSwitch", "ChromeSwitch.csproj"));
        var references = project.Descendants()
            .Where(element => element.Name.LocalName is "PackageReference" or "ProjectReference")
            .Select(element => element.Attribute("Include")?.Value ?? string.Empty)
            .ToArray();
        Assert.Equal(new[] { "../ChromeSwitch.Updates/ChromeSwitch.Updates.csproj" }, references);
        Assert.Empty(project.Descendants("PackageReference"));
        var updates = XDocument.Load(Path.Combine(root, "src", "ChromeSwitch.Updates", "ChromeSwitch.Updates.csproj"));
        Assert.DoesNotContain(updates.Descendants(), e => e.Name.LocalName is "PackageReference" or "ProjectReference");

        var publish = Path.Combine(root, "artifacts", "publish", "win-x64");
        if (Directory.Exists(publish))
        {
            Assert.DoesNotContain(Directory.GetFiles(publish, "*", SearchOption.AllDirectories), path =>
                Path.GetFileName(path).Contains("test", StringComparison.OrdinalIgnoreCase));
        }
    }

    private static string LocateRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "ChromeSwitch.sln")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException("无法从测试输出目录定位 ChromeSwitch.sln。");
    }

    private sealed record SourceSample(string RelativePath, string Text);
}

internal static class ProductionBinaryScanner
{
    private static readonly string[] ForbiddenAssemblyPrefixes =
    [
        "System.Net.Http",
        "System.Net.Sockets",
        "System.Data",
        "Microsoft.Data",
        "System.Data.SqlClient",
        "Microsoft.EntityFrameworkCore",
        "Electron",
        "Microsoft.Web.WebView2",
        "Sentry",
    ];

    internal static BinaryScanResult Scan(string assemblyPath)
    {
        using var stream = File.OpenRead(assemblyPath);
        using var peReader = new PEReader(stream);
        var reader = peReader.GetMetadataReader();
        var references = new HashSet<string>(StringComparer.Ordinal);
        var members = new List<(string Parent, string Name)>();
        foreach (var handle in reader.TypeReferences)
        {
            var type = reader.GetTypeReference(handle);
            references.Add(FullName(reader, type.Namespace, type.Name));
        }

        foreach (var handle in reader.TypeDefinitions)
        {
            var type = reader.GetTypeDefinition(handle);
            references.Add(FullName(reader, type.Namespace, type.Name));
        }

        foreach (var handle in reader.MemberReferences)
        {
            var member = reader.GetMemberReference(handle);
            var parent = ResolveParent(reader, member.Parent);
            var name = reader.GetString(member.Name);
            members.Add((parent, name));
            if (parent.Length > 0)
            {
                references.Add(parent);
            }
        }

        var violations = FindForbiddenReferences(references).ToList();
        foreach (var reference in reader.AssemblyReferences)
        {
            var name = reader.GetString(reader.GetAssemblyReference(reference).Name);
            if (ForbiddenAssemblyPrefixes.Any(prefix =>
                    name.Equals(prefix, StringComparison.OrdinalIgnoreCase) ||
                    name.StartsWith(prefix + ".", StringComparison.OrdinalIgnoreCase)))
            {
                violations.Add($"禁止的程序集引用：{name}");
            }
        }

        foreach (var (parent, name) in members)
        {
            if (parent == "System.Diagnostics.ProcessStartInfo" && name == "set_Arguments")
            {
                violations.Add("禁止使用 ProcessStartInfo.Arguments 拼接参数。");
            }

            if (parent == "System.Reflection.Assembly" && name == "get_Location")
            {
                violations.Add("禁止使用 Assembly.Location 定位便携目录。");
            }
        }

        using var raw = File.OpenRead(assemblyPath);
        using var memory = new MemoryStream();
        raw.CopyTo(memory);
        violations.AddRange(FindForbiddenConstantStrings(memory.ToArray()));
        return new BinaryScanResult(
            reader.TypeReferences.Count,
            reader.MemberReferences.Count,
            references,
            violations.Distinct(StringComparer.Ordinal).ToArray());
    }

    internal static IReadOnlyList<string> FindForbiddenReferences(IEnumerable<string> references)
    {
        var results = new List<string>();
        foreach (var reference in references.Distinct(StringComparer.Ordinal))
        {
            var forbidden = reference.StartsWith("System.Net.Http.", StringComparison.Ordinal) ||
                reference.StartsWith("System.Net.WebSockets.", StringComparison.Ordinal) ||
                reference.StartsWith("System.Net.Mail.", StringComparison.Ordinal) ||
                (reference.StartsWith("System.Net.Sockets.", StringComparison.Ordinal) &&
                 reference != "System.Net.Sockets.AddressFamily") ||
                reference is "System.Net.Dns" or
                    "System.Net.WebRequest" or
                    "System.Net.HttpWebRequest" or
                    "System.Net.FtpWebRequest" or
                    "System.Net.WebClient" or
                    "System.Data.SqlClient.SqlConnection" or
                    "Microsoft.Data.SqlClient.SqlConnection" or
                    "System.Data.SQLite.SQLiteConnection" or
                    "Microsoft.Data.Sqlite.SqliteConnection";
            if (forbidden)
            {
                results.Add($"禁止的类型引用：{reference}");
            }
        }

        return results;
    }

    internal static IReadOnlyList<string> FindForbiddenConstantStrings(byte[] assemblyBytes)
    {
        var forbidden = new[] { "cmd.exe", "powershell.exe", "pwsh.exe", "explorer.exe" };
        return forbidden.Where(text => ContainsBytes(assemblyBytes, Encoding.Unicode.GetBytes(text)) ||
                                      ContainsBytes(assemblyBytes, Encoding.ASCII.GetBytes(text)))
            .Select(text => $"禁止的命令解释器或 Shell 常量：{text}")
            .ToArray();
    }

    private static string ResolveParent(MetadataReader reader, EntityHandle parent)
    {
        return parent.Kind switch
        {
            HandleKind.TypeReference => FullName(
                reader,
                reader.GetTypeReference((TypeReferenceHandle)parent).Namespace,
                reader.GetTypeReference((TypeReferenceHandle)parent).Name),
            HandleKind.TypeDefinition => FullName(
                reader,
                reader.GetTypeDefinition((TypeDefinitionHandle)parent).Namespace,
                reader.GetTypeDefinition((TypeDefinitionHandle)parent).Name),
            _ => string.Empty,
        };
    }

    private static string FullName(
        MetadataReader reader,
        StringHandle namespaceHandle,
        StringHandle nameHandle)
    {
        var name = nameHandle.IsNil ? string.Empty : reader.GetString(nameHandle);
        if (namespaceHandle.IsNil)
        {
            return name;
        }

        return reader.GetString(namespaceHandle) + "." + name;
    }

    private static bool ContainsBytes(byte[] content, byte[] needle)
    {
        for (var start = 0; start <= content.Length - needle.Length; start++)
        {
            if (content.AsSpan(start, needle.Length).SequenceEqual(needle))
            {
                return true;
            }
        }

        return false;
    }
}

internal sealed record BinaryScanResult(
    int TypeReferenceCount,
    int MemberReferenceCount,
    IReadOnlyCollection<string> TypeReferences,
    IReadOnlyList<string> Violations);

internal static class ProductionSourceScanner
{
    private static readonly Regex ArgumentsAssignment = new(@"\.Arguments\s*(?:\+=|=)", RegexOptions.Compiled);
    private static readonly Regex ForbiddenNamespace = new(
        @"namespace\s+ChromeSwitch\.System(?:\s|;|\.)",
        RegexOptions.Compiled);
    private static readonly Regex ForbiddenClassPath = new(
        @"Software\\Classes\\(?:https?|ChromeSwitch(?!URL\b|(?:\s|\\|""|$)))",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    internal static IReadOnlyList<string> Scan(string repositoryRoot)
    {
        var sourceRoot = Path.Combine(repositoryRoot, "src", "ChromeSwitch");
        var violations = new List<string>();
        foreach (var path in Directory.GetFiles(sourceRoot, "*", SearchOption.AllDirectories))
        {
            var binSegment = $"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}";
            var objSegment = $"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}";
            if (path.Contains(binSegment, StringComparison.OrdinalIgnoreCase) ||
                path.Contains(objSegment, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
            {
                var relative = Path.GetRelativePath(sourceRoot, path).Replace('\\', '/');
                violations.AddRange(ScanSample(relative, File.ReadAllText(path))
                    .Select(item => $"{relative}: {item}"));
            }
        }

        var projectPath = Path.Combine(sourceRoot, "ChromeSwitch.csproj");
        var project = XDocument.Load(projectPath);
        foreach (var package in project.Descendants().Where(
                     element => element.Name.LocalName == "PackageReference"))
        {
            var name = package.Attribute("Include")?.Value ?? string.Empty;
            const string forbiddenPackages =
                "Electron|WebView2|Sqlite|SQLite|EntityFramework|Npgsql|MySql|" +
                "MongoDB|Sentry|Telemetry|RestSharp|Flurl|Grpc|Newtonsoft";
            if (Regex.IsMatch(name, forbiddenPackages, RegexOptions.IgnoreCase))
            {
                violations.Add($"生产项目含禁止包：{name}");
            }
        }

        return violations;
    }

    internal static IReadOnlyList<string> ScanSample(string relativePath, string text)
    {
        var normalized = relativePath.Replace('\\', '/');
        var violations = new List<string>();
        if (normalized.StartsWith("Core/", StringComparison.OrdinalIgnoreCase))
        {
            if (text.Contains("ChromeSwitch.SystemLayer", StringComparison.Ordinal) ||
                text.Contains("ChromeSwitch.UI", StringComparison.Ordinal))
            {
                violations.Add("Core 存在反向分层引用。");
            }
        }

        if (normalized.StartsWith("System/", StringComparison.OrdinalIgnoreCase) &&
            text.Contains("ChromeSwitch.UI", StringComparison.Ordinal))
        {
            violations.Add("SystemLayer 不得引用 UI。");
        }

        if (ForbiddenNamespace.IsMatch(text))
        {
            violations.Add("禁止使用会遮蔽 global::System 的 ChromeSwitch.System 命名空间。");
        }

        const string forbiddenNetwork =
            @"System\.Net\.Http|\bHttpClient\b|\bSockets?\.Socket\b|\bSocket\b|" +
            @"\bDns\b|\bWebRequest\b|\bHttpWebRequest\b|\bWebClient\b";
        if (Regex.IsMatch(text, forbiddenNetwork))
        {
            violations.Add("禁止网络请求 API；IPAddress 与 AddressFamily 的纯解析用法不在此规则内。");
        }

        if (ArgumentsAssignment.IsMatch(text))
        {
            violations.Add("禁止使用 ProcessStartInfo.Arguments 拼接参数。");
        }

        if (Regex.IsMatch(text, @"UseShellExecute\s*=\s*true") &&
            (!normalized.Equals("System/Settings/WindowsSettingsOpener.cs", StringComparison.OrdinalIgnoreCase) ||
             !text.Contains("OpenDefaultApps", StringComparison.Ordinal) ||
             !text.Contains("ms-settings:defaultapps", StringComparison.Ordinal)))
        {
            violations.Add("UseShellExecute=true 只允许固定默认应用设置页。");
        }

        if (text.Contains("Assembly.Location", StringComparison.Ordinal))
        {
            violations.Add("禁止使用 Assembly.Location 定位便携目录。");
        }

        if (Regex.IsMatch(text, @"\b(?:cmd|powershell|pwsh|explorer)\.exe\b", RegexOptions.IgnoreCase))
        {
            violations.Add("禁止命令解释器或 Shell 可执行文件常量。");
        }

        var registryWriteAllowed = normalized is
            "System/Registry/RegistryAbstractions.cs" or
            "System/Registration/WindowsRegistrationService.cs" or
            "System/Registration/RegistryChangeJournal.cs";
        const string registryWrites =
            @"\.(?:SetValue|CreateSubKey|DeleteValue|DeleteSubKey|DeleteSubKeyTree)\s*\(";
        if (!registryWriteAllowed && Regex.IsMatch(text, registryWrites))
        {
            violations.Add("注册表写入只能位于白名单注册实现和真实后端。");
        }

        if (ForbiddenClassPath.IsMatch(text) || text.Contains("UserChoice", StringComparison.Ordinal))
        {
            violations.Add("发现越权注册表路径。");
        }

        if (text.Contains("RegistryHive.LocalMachine", StringComparison.Ordinal) &&
            Regex.IsMatch(text, @"writable\s*:\s*true"))
        {
            violations.Add("HKLM 只允许只读访问。");
        }

        return violations;
    }
}
