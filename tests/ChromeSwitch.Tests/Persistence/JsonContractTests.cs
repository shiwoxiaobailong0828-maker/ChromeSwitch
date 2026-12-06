using System.IO;
using System.Text;
using System.Text.Json;
using ChromeSwitch.Core.Models;
using ChromeSwitch.Core.Persistence;
using ChromeSwitch.Core.Services;
using Xunit;

namespace ChromeSwitch.Tests.Persistence;

public sealed class JsonContractTests
{
    [Fact]
    public async Task 配置规范示例逐字段读取()
    {
        using var directory = new TestTempDirectory();
        var path = directory.FilePath("config.json");
        await File.WriteAllTextAsync(path, JsonTestFiles.DesignConfig);
        var repository = CreateConfig(path);

        var result = await repository.LoadAsync(CancellationToken.None);

        Assert.True(result.IsSuccess, result.FatalError?.UserMessage);
        Assert.Equal(["Default", "Profile 1"], result.Config.ChromeProfiles.Order);
        Assert.Equal(["Profile 2"], result.Config.ChromeProfiles.Hidden);
        Assert.Equal(["MSEdge", "Firefox"], result.Config.OtherBrowsers.Order);
        Assert.Equal(["Firefox"], result.Config.OtherBrowsers.Hidden);
    }

    [Fact]
    public async Task 规则规范示例逐字段读取()
    {
        using var directory = new TestTempDirectory();
        var path = directory.FilePath("rules.json");
        await File.WriteAllTextAsync(path, JsonTestFiles.DesignRules);
        var repository = CreateRules(path);

        var result = await repository.LoadAsync(CancellationToken.None);

        Assert.True(result.IsSuccess, result.FatalError?.UserMessage);
        Assert.Equal(3, result.Rules.Count);
        Assert.Equal(OpenTargetKind.ChromeProfile, result.Rules[0].Target.Kind);
        Assert.Equal("Default", result.Rules[0].Target.Id);
        Assert.Equal(OpenTargetKind.OtherBrowser, result.Rules[1].Target.Kind);
        Assert.Equal("2001:db8::1", result.Rules[2].Host);
        Assert.Empty(result.Issues);
    }

    [Fact]
    public async Task 文件不存在返回默认值且不创建文件()
    {
        using var directory = new TestTempDirectory();
        var configPath = directory.FilePath("config.json");
        var rulesPath = directory.FilePath("rules.json");

        var config = await CreateConfig(configPath).LoadAsync(CancellationToken.None);
        var rules = await CreateRules(rulesPath).LoadAsync(CancellationToken.None);

        Assert.True(config.IsSuccess);
        Assert.Empty(config.Config.ChromeProfiles.Order);
        Assert.True(rules.IsSuccess);
        Assert.Empty(rules.Rules);
        Assert.False(File.Exists(configPath));
        Assert.False(File.Exists(rulesPath));
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"chromeProfiles\":{},\"otherBrowsers\":{}}")]
    public async Task 配置缺省版本和字段按第一版读取(string content)
    {
        using var directory = new TestTempDirectory();
        var path = directory.FilePath("config.json");
        await File.WriteAllTextAsync(path, content);

        var result = await CreateConfig(path).LoadAsync(CancellationToken.None);

        Assert.True(result.IsSuccess, result.FatalError?.UserMessage);
        Assert.Empty(result.Config.ChromeProfiles.Order);
        Assert.Empty(result.Config.OtherBrowsers.Hidden);
    }

    [Fact]
    public async Task 配置保存保留未知字段和另一类别()
    {
        using var directory = new TestTempDirectory();
        var path = directory.FilePath("config.json");
        await File.WriteAllTextAsync(path, """
            {
              "schemaVersion": 1,
              "futureRoot": { "enabled": true },
              "chromeProfiles": {
                "order": ["Old"],
                "hidden": [],
                "futureSection": "保留"
              },
              "otherBrowsers": {
                "order": ["Firefox"],
                "hidden": ["Firefox"],
                "futureOther": 42
              }
            }
            """);
        var repository = CreateConfig(path);

        var save = await repository.SaveChromePreferencesAsync(
            new ChromeDisplayPreferences(["Default", "Profile 1"], ["Profile 2"]),
            CancellationToken.None);

        Assert.True(save.IsSuccess, save.Error?.UserMessage);
        using var json = JsonDocument.Parse(await File.ReadAllBytesAsync(path));
        var root = json.RootElement;
        Assert.True(root.GetProperty("futureRoot").GetProperty("enabled").GetBoolean());
        Assert.Equal(
            "保留",
            root.GetProperty("chromeProfiles").GetProperty("futureSection").GetString());
        Assert.Equal(
            "Firefox",
            root.GetProperty("otherBrowsers").GetProperty("order")[0].GetString());
        Assert.Equal(
            42,
            root.GetProperty("otherBrowsers").GetProperty("futureOther").GetInt32());
        Assert.Equal(1, root.GetProperty("schemaVersion").GetInt32());
    }

    [Fact]
    public async Task 规则更新保留未知字段且不会采信可执行字段()
    {
        using var directory = new TestTempDirectory();
        var path = directory.FilePath("rules.json");
        await File.WriteAllTextAsync(path, """
            {
              "schemaVersion": 1,
              "futureRoot": "保留",
              "rules": [{
                "host": "example.com",
                "target": {
                  "kind": "chromeProfile",
                  "id": "Default",
                  "exePath": "C:\\evil.exe",
                  "command": "cmd.exe"
                },
                "url": "file:///C:/evil"
              }]
            }
            """);
        var repository = CreateRules(path);

        var save = await repository.UpsertAsync(
            "other.example",
            new OpenTarget(OpenTargetKind.OtherBrowser, "Firefox"),
            CancellationToken.None);

        Assert.True(save.IsSuccess, save.Error?.UserMessage);
        using var json = JsonDocument.Parse(await File.ReadAllBytesAsync(path));
        var first = json.RootElement.GetProperty("rules")[0];
        Assert.Equal("保留", json.RootElement.GetProperty("futureRoot").GetString());
        Assert.Equal("C:\\evil.exe", first.GetProperty("target").GetProperty("exePath").GetString());
        Assert.Equal("Default", first.GetProperty("target").GetProperty("id").GetString());
        Assert.Equal(2, json.RootElement.GetProperty("rules").GetArrayLength());
    }

    [Theory]
    [InlineData("{\"schemaVersion\":1,\"schemaVersion\":1}")]
    [InlineData("{\"chromeProfiles\":{\"order\":[],\"order\":[]}}")]
    [InlineData("{\"chromeProfiles\":{\"order\":\"bad\"}}")]
    [InlineData("[]")]
    [InlineData("")]
    [InlineData("{")]
    public async Task 配置结构损坏或重复已知属性是致命错误(string content)
    {
        using var directory = new TestTempDirectory();
        var path = directory.FilePath("config.json");
        await File.WriteAllTextAsync(path, content);
        var before = await File.ReadAllBytesAsync(path);
        var repository = CreateConfig(path);

        var result = await repository.LoadAsync(CancellationToken.None);
        var save = await repository.SaveChromePreferencesAsync(
            new ChromeDisplayPreferences(["Default"], []),
            CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.False(save.IsSuccess);
        Assert.Equal(before, await File.ReadAllBytesAsync(path));
    }

    [Fact]
    public async Task 规则项重复属性只使该项无效()
    {
        using var directory = new TestTempDirectory();
        var path = directory.FilePath("rules.json");
        await File.WriteAllTextAsync(path, """
            {"rules":[
              {"host":"bad.example","host":"other.example","target":{"kind":"chromeProfile","id":"Default"}},
              {"host":"good.example","target":{"kind":"otherBrowser","id":"Firefox"}}
            ]}
            """);

        var result = await CreateRules(path).LoadAsync(CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Single(result.Rules);
        Assert.Equal("good.example", result.Rules[0].Host);
        Assert.Single(result.Issues);
        Assert.Equal("RULE_INVALID", result.Issues[0].Code);
    }

    [Fact]
    public async Task 规则根重复属性仍是整份致命错误()
    {
        using var directory = new TestTempDirectory();
        var path = directory.FilePath("rules.json");
        await File.WriteAllTextAsync(path, "{\"rules\":[],\"rules\":[]}");

        var result = await CreateRules(path).LoadAsync(CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Equal("JSON_DUPLICATE", result.FatalError!.Code);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("1.5")]
    [InlineData("\"1\"")]
    [InlineData("2")]
    public async Task 非法或未来版本拒绝读写且原字节不变(string version)
    {
        using var directory = new TestTempDirectory();
        var path = directory.FilePath("rules.json");
        await File.WriteAllTextAsync(path, $"{{\"schemaVersion\":{version},\"rules\":[]}}");
        var before = await File.ReadAllBytesAsync(path);
        var repository = CreateRules(path);

        var load = await repository.LoadAsync(CancellationToken.None);
        var save = await repository.UpsertAsync(
            "example.com",
            new OpenTarget(OpenTargetKind.ChromeProfile, "Default"),
            CancellationToken.None);

        Assert.False(load.IsSuccess);
        Assert.False(save.IsSuccess);
        Assert.Equal(before, await File.ReadAllBytesAsync(path));
        if (version == "2")
        {
            Assert.Equal("JSON_VERSION_FUTURE", load.FatalError!.Code);
        }
    }

    [Fact]
    public async Task 配置非法ID被忽略且重复ID仅第一次有效()
    {
        using var directory = new TestTempDirectory();
        var path = directory.FilePath("config.json");
        await File.WriteAllTextAsync(path, """
            {"chromeProfiles":{
              "order":["Default","Default","C:\\evil.exe","..","--incognito","Profile 1"],
              "hidden":["Default","Default"]
            }}
            """);

        var result = await CreateConfig(path).LoadAsync(CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal(["Default", "Profile 1"], result.Config.ChromeProfiles.Order);
        Assert.Equal(["Default"], result.Config.ChromeProfiles.Hidden);
        Assert.Equal(5, result.Warnings.Count);
    }

    [Fact]
    public async Task 同主机冲突全部排除且个别非法项不阻塞其他规则()
    {
        using var directory = new TestTempDirectory();
        var path = directory.FilePath("rules.json");
        await File.WriteAllTextAsync(path, """
            {"rules":[
              {"host":"Example.COM.","target":{"kind":"chromeProfile","id":"Default"}},
              {"host":"example.com","target":{"kind":"otherBrowser","id":"Firefox"}},
              {"host":"bad/path","target":{"kind":"chromeProfile","id":"Default"}},
              {"host":"good.example","target":{"kind":"chromeProfile","id":"Profile 1"}}
            ]}
            """);

        var result = await CreateRules(path).LoadAsync(CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Single(result.Rules);
        Assert.Equal("good.example", result.Rules[0].Host);
        Assert.Equal(2, result.Issues.Count(issue => issue.Code == "RULE_CONFLICT"));
        Assert.Contains(result.Issues, issue => issue.Code == "RULE_INVALID");
    }

    [Fact]
    public async Task 同主机有效项和无效目标项也全部退出自动匹配()
    {
        using var directory = new TestTempDirectory();
        var path = directory.FilePath("rules.json");
        await File.WriteAllTextAsync(path, """
            {"rules":[
              {"host":"Example.COM.","target":{"kind":"chromeProfile","id":"Default"}},
              {"host":"example.com","target":{"kind":"chromeProfile","id":42}},
              {"host":"good.example","target":{"kind":"otherBrowser","id":"Firefox"}}
            ]}
            """);

        var result = await CreateRules(path).LoadAsync(CancellationToken.None);

        Assert.True(result.IsSuccess);
        var rule = Assert.Single(result.Rules);
        Assert.Equal("good.example", rule.Host);
        Assert.Equal(2, result.Issues.Count(issue => issue.Code == "RULE_CONFLICT"));
        Assert.Contains(result.Issues, issue => issue.Code == "RULE_INVALID");
    }

    [Fact]
    public async Task 重复属性无效项经无关保存后仍保持原始结构和无效状态()
    {
        using var directory = new TestTempDirectory();
        var path = directory.FilePath("rules.json");
        await File.WriteAllTextAsync(path, """
            {"rules":[
              {"host":"bad.example","host":"changed.example","target":{"kind":"chromeProfile","id":"Default"}},
              {"host":"good.example","target":{"kind":"otherBrowser","id":"Firefox"}}
            ]}
            """);
        var repository = CreateRules(path);

        var save = await repository.UpsertAsync(
            "new.example",
            new OpenTarget(OpenTargetKind.ChromeProfile, "Default"),
            CancellationToken.None);
        var load = await repository.LoadAsync(CancellationToken.None);

        Assert.True(save.IsSuccess, save.Error?.UserMessage);
        Assert.Equal(2, load.Rules.Count);
        Assert.DoesNotContain(load.Rules, rule => rule.Host == "changed.example");
        Assert.Contains(load.Issues, issue => issue.Code == "RULE_INVALID");
        using var json = JsonDocument.Parse(await File.ReadAllBytesAsync(path));
        var duplicateHosts = json.RootElement.GetProperty("rules")[0]
            .EnumerateObject()
            .Count(property => property.Name == "host");
        Assert.Equal(2, duplicateHosts);
    }

    [Fact]
    public async Task 超过四兆文件被拒绝且保存不会覆盖()
    {
        using var directory = new TestTempDirectory();
        var path = directory.FilePath("config.json");
        var bytes = new byte[JsonContractSerializer.MaxFileBytes + 1];
        bytes[0] = (byte)'{';
        bytes[^1] = (byte)'}';
        await File.WriteAllBytesAsync(path, bytes);
        var repository = CreateConfig(path);

        var load = await repository.LoadAsync(CancellationToken.None);
        var save = await repository.SaveOtherBrowserPreferencesAsync(
            new OtherBrowserDisplayPreferences(["Firefox"], []),
            CancellationToken.None);

        Assert.Equal("JSON_TOO_LARGE", load.FatalError!.Code);
        Assert.False(save.IsSuccess);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(path));
    }

    [Fact]
    public async Task 无效保存参数不会产生配置文件()
    {
        using var directory = new TestTempDirectory();
        var path = directory.FilePath("config.json");

        var result = await CreateConfig(path).SaveChromePreferencesAsync(
            new ChromeDisplayPreferences(["--user-data-dir=bad"], []),
            CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Equal("CONFIG_ID", result.Error!.Code);
        Assert.False(File.Exists(path));
    }

    private static JsonConfigRepository CreateConfig(string path)
    {
        return new JsonConfigRepository(path, new HostNameNormalizer());
    }

    private static JsonRuleRepository CreateRules(string path)
    {
        return new JsonRuleRepository(path, new HostNameNormalizer());
    }
}
