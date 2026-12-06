using System.IO;
using System.Text;
using System.Text.Json;
using ChromeSwitch.Core.Models;
using ChromeSwitch.Core.Persistence;
using ChromeSwitch.Core.Services;
using ChromeSwitch.Tests.Core;
using Xunit;

namespace ChromeSwitch.Tests.Persistence;

public sealed class JsonContractCompletionTests
{
    [Fact]
    public async Task 规则规范示例的每个主机类型和ID均完整对应()
    {
        using var directory = new TestTempDirectory();
        var path = directory.FilePath("rules.json");
        await File.WriteAllTextAsync(path, JsonTestFiles.DesignRules);

        var result = await CreateRules(path).LoadAsync(CancellationToken.None);

        Assert.True(result.IsSuccess, result.FatalError?.UserMessage);
        Assert.Equal(3, result.Rules.Count);
        Assert.Equal("example.com", result.Rules[0].Host);
        Assert.Equal(new OpenTarget(OpenTargetKind.ChromeProfile, "Default"), result.Rules[0].Target);
        Assert.Equal("xn--fsqu00a.xn--0zwm56d", result.Rules[1].Host);
        Assert.Equal(new OpenTarget(OpenTargetKind.OtherBrowser, "Firefox"), result.Rules[1].Target);
        Assert.Equal("2001:db8::1", result.Rules[2].Host);
        Assert.Equal(new OpenTarget(OpenTargetKind.ChromeProfile, "Profile 1"), result.Rules[2].Target);
    }

    [Fact]
    public async Task 缺省配置保存后输出全部规范字段和空数组()
    {
        using var directory = new TestTempDirectory();
        var path = directory.FilePath("config.json");

        var result = await CreateConfig(path).SaveChromePreferencesAsync(
            ChromeDisplayPreferences.Empty,
            CancellationToken.None);

        Assert.True(result.IsSuccess, result.Error?.UserMessage);
        using var json = JsonDocument.Parse(await File.ReadAllBytesAsync(path));
        var root = json.RootElement;
        Assert.Equal(1, root.GetProperty("schemaVersion").GetInt32());
        Assert.Equal(JsonValueKind.Array, root.GetProperty("chromeProfiles").GetProperty("order").ValueKind);
        Assert.Equal(JsonValueKind.Array, root.GetProperty("chromeProfiles").GetProperty("hidden").ValueKind);
        Assert.Equal(JsonValueKind.Array, root.GetProperty("otherBrowsers").GetProperty("order").ValueKind);
        Assert.Equal(JsonValueKind.Array, root.GetProperty("otherBrowsers").GetProperty("hidden").ValueKind);
        Assert.Empty(root.GetProperty("chromeProfiles").GetProperty("order").EnumerateArray());
        Assert.Empty(root.GetProperty("otherBrowsers").GetProperty("hidden").EnumerateArray());
    }

    [Fact]
    public async Task 删除不存在规则也输出规范版本和空规则数组()
    {
        using var directory = new TestTempDirectory();
        var path = directory.FilePath("rules.json");

        var result = await CreateRules(path).DeleteAsync("example.com", CancellationToken.None);

        Assert.True(result.IsSuccess, result.Error?.UserMessage);
        using var json = JsonDocument.Parse(await File.ReadAllBytesAsync(path));
        Assert.Equal(1, json.RootElement.GetProperty("schemaVersion").GetInt32());
        Assert.Equal(JsonValueKind.Array, json.RootElement.GetProperty("rules").ValueKind);
        Assert.Empty(json.RootElement.GetProperty("rules").EnumerateArray());
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("1.5")]
    [InlineData("\"1\"")]
    [InlineData("2")]
    public async Task 配置非法和未来版本均拒绝覆盖原字节(string version)
    {
        using var directory = new TestTempDirectory();
        var path = directory.FilePath("config.json");
        var content = $"{{\"schemaVersion\":{version},\"chromeProfiles\":{{}},\"otherBrowsers\":{{}}}}";
        var bytes = Encoding.UTF8.GetBytes(content);
        await File.WriteAllBytesAsync(path, bytes);
        var repository = CreateConfig(path);

        var load = await repository.LoadAsync(CancellationToken.None);
        var save = await repository.SaveOtherBrowserPreferencesAsync(
            new OtherBrowserDisplayPreferences(["Firefox"], []),
            CancellationToken.None);

        Assert.False(load.IsSuccess);
        Assert.False(save.IsSuccess);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(path));
        if (version == "2")
        {
            Assert.Equal("JSON_VERSION_FUTURE", load.FatalError!.Code);
        }
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("")]
    [InlineData("{")]
    [InlineData("{\"rules\":{}}")]
    [InlineData("{\"rules\":[],\"rules\":[]}")]
    [InlineData("{\"schemaVersion\":\"1\",\"rules\":[]}")]
    public async Task 规则致命结构错误读写失败且原字节不变(string content)
    {
        using var directory = new TestTempDirectory();
        var path = directory.FilePath("rules.json");
        var bytes = Encoding.UTF8.GetBytes(content);
        await File.WriteAllBytesAsync(path, bytes);
        var repository = CreateRules(path);

        var load = await repository.LoadAsync(CancellationToken.None);
        var save = await repository.UpsertAsync(
            "example.com",
            new OpenTarget(OpenTargetKind.ChromeProfile, "Default"),
            CancellationToken.None);

        Assert.False(load.IsSuccess);
        Assert.False(save.IsSuccess);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(path));
    }

    [Fact]
    public async Task 规则缺字段错类型未知枚举和恶意ID都只使对应项无效()
    {
        using var directory = new TestTempDirectory();
        var path = directory.FilePath("rules.json");
        await File.WriteAllTextAsync(path, """
            {"rules":[
              null,
              {},
              {"host":"missing-target.example"},
              {"host":"bad-kind.example","target":{"kind":"ChromeProfile","id":"Default"}},
              {"host":"bad-id.example","target":{"kind":"chromeProfile","id":"C:\\evil.exe"}},
              {"host":"bad-target.example","target":[]},
              {"host":"good.example","target":{"kind":"otherBrowser","id":"Firefox"}}
            ]}
            """);

        var result = await CreateRules(path).LoadAsync(CancellationToken.None);

        Assert.True(result.IsSuccess, result.FatalError?.UserMessage);
        var rule = Assert.Single(result.Rules);
        Assert.Equal("good.example", rule.Host);
        Assert.Equal(6, result.Issues.Count);
    }

    [Fact]
    public async Task 规则超过四兆时读取与保存均不覆盖()
    {
        using var directory = new TestTempDirectory();
        var path = directory.FilePath("rules.json");
        var bytes = new byte[JsonContractSerializer.MaxFileBytes + 1];
        bytes[0] = (byte)'{';
        bytes[^1] = (byte)'}';
        await File.WriteAllBytesAsync(path, bytes);
        var repository = CreateRules(path);

        var load = await repository.LoadAsync(CancellationToken.None);
        var save = await repository.UpsertAsync(
            "example.com",
            new OpenTarget(OpenTargetKind.ChromeProfile, "Default"),
            CancellationToken.None);

        Assert.Equal("JSON_TOO_LARGE", load.FatalError!.Code);
        Assert.False(save.IsSuccess);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(path));
    }

    [Fact]
    public async Task 合并后超过四兆时保存失败且原文件保留()
    {
        using var directory = new TestTempDirectory();
        var path = directory.FilePath("config.json");
        var padding = new string('x', JsonContractSerializer.MaxFileBytes - 512);
        await File.WriteAllTextAsync(path, $"{{\"schemaVersion\":1,\"future\":\"{padding}\"}}");
        var before = await File.ReadAllBytesAsync(path);
        Assert.True(before.Length <= JsonContractSerializer.MaxFileBytes);

        var result = await CreateConfig(path).SaveChromePreferencesAsync(
            new ChromeDisplayPreferences(Enumerable.Range(0, 30).Select(index => $"Profile {index}").ToArray(), []),
            CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Equal("JSON_TOO_LARGE", result.Error!.Code);
        Assert.Equal(before, await File.ReadAllBytesAsync(path));
    }

    [Fact]
    public async Task 恶意未知执行字段经真实目标解析仍只采用当次发现路径()
    {
        using var directory = new TestTempDirectory();
        var path = directory.FilePath("rules.json");
        await File.WriteAllTextAsync(path, """
            {"rules":[{
              "host":"example.com",
              "target":{
                "kind":"chromeProfile","id":"Default",
                "exePath":"C:\\evil.exe","command":"cmd.exe","arguments":"--incognito",
                "shell":"explorer.exe","profilePath":"C:\\evil"
              },
              "url":"file:///C:/evil"
            }]}
            """);
        var loaded = await CreateRules(path).LoadAsync(CancellationToken.None);
        var rule = Assert.Single(loaded.Rules);
        var resolver = new OpenTargetResolver(
            new FakeChromeLocator(),
            new FakeChromeProfileReader
            {
                Result = CatalogReadResult<ChromeProfile>.Success(
                    [new ChromeProfile("Default", "大号", null, null)]),
            },
            new FakeOtherBrowserDiscovery());

        var resolved = await resolver.ResolveAsync(rule.Target, CancellationToken.None);

        Assert.True(resolved.IsSuccess, resolved.Error?.UserMessage);
        Assert.Equal(@"C:\Chrome\chrome.exe", resolved.Value!.ExecutablePath);
        Assert.Equal("Default", resolved.Value.Target.Id);
    }

    private static JsonConfigRepository CreateConfig(string path) => new(path, new HostNameNormalizer());

    private static JsonRuleRepository CreateRules(string path) => new(path, new HostNameNormalizer());
}
