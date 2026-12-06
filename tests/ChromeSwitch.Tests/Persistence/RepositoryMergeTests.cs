using System.IO;
using System.Text.Json;
using ChromeSwitch.Core.Models;
using ChromeSwitch.Core.Persistence;
using ChromeSwitch.Core.Services;
using Xunit;

namespace ChromeSwitch.Tests.Persistence;

public sealed class RepositoryMergeTests
{
    [Fact]
    public async Task 两类配置保存互不覆盖()
    {
        using var directory = new TestTempDirectory();
        var path = directory.FilePath("config.json");
        var first = CreateConfig(path);
        var second = CreateConfig(path);

        var chromeSave = first.SaveChromePreferencesAsync(
            new ChromeDisplayPreferences(["Profile 1", "Default"], ["Profile 2"]),
            CancellationToken.None);
        var browserSave = second.SaveOtherBrowserPreferencesAsync(
            new OtherBrowserDisplayPreferences(["Firefox", "MSEdge"], ["MSEdge"]),
            CancellationToken.None);
        var results = await Task.WhenAll(chromeSave, browserSave);

        Assert.All(results, result => Assert.True(result.IsSuccess, result.Error?.UserMessage));
        var current = await CreateConfig(path).LoadAsync(CancellationToken.None);
        Assert.Equal(["Profile 1", "Default"], current.Config.ChromeProfiles.Order);
        Assert.Equal(["Profile 2"], current.Config.ChromeProfiles.Hidden);
        Assert.Equal(["Firefox", "MSEdge"], current.Config.OtherBrowsers.Order);
        Assert.Equal(["MSEdge"], current.Config.OtherBrowsers.Hidden);
    }

    [Fact]
    public async Task 不同主机并发更新全部保留()
    {
        using var directory = new TestTempDirectory();
        var path = directory.FilePath("rules.json");
        var saves = Enumerable.Range(0, 16).Select(index =>
            CreateRules(path).UpsertAsync(
                $"host{index}.example",
                new OpenTarget(OpenTargetKind.ChromeProfile, $"Profile {index}"),
                CancellationToken.None));

        var results = await Task.WhenAll(saves);

        Assert.All(results, result => Assert.True(result.IsSuccess, result.Error?.UserMessage));
        var current = await CreateRules(path).LoadAsync(CancellationToken.None);
        Assert.True(current.IsSuccess, current.FatalError?.UserMessage);
        Assert.Equal(16, current.Rules.Count);
        Assert.Equal(
            Enumerable.Range(0, 16).Select(index => $"host{index}.example").OrderBy(x => x),
            current.Rules.Select(rule => rule.Host).OrderBy(x => x));
    }

    [Fact]
    public async Task 同主机并发更新最终只有一条有效映射()
    {
        using var directory = new TestTempDirectory();
        var path = directory.FilePath("rules.json");
        var saves = Enumerable.Range(0, 8).Select(index =>
            CreateRules(path).UpsertAsync(
                "Example.COM.",
                new OpenTarget(OpenTargetKind.ChromeProfile, $"Profile {index}"),
                CancellationToken.None));

        var results = await Task.WhenAll(saves);

        Assert.All(results, result => Assert.True(result.IsSuccess, result.Error?.UserMessage));
        var current = await CreateRules(path).LoadAsync(CancellationToken.None);
        var rule = Assert.Single(current.Rules);
        Assert.Equal("example.com", rule.Host);
        Assert.Matches(@"^Profile [0-7]$", rule.Target.Id);
        Assert.Empty(current.Issues);
    }

    [Fact]
    public async Task 显式更新修复冲突并原位保留其他原始项()
    {
        using var directory = new TestTempDirectory();
        var path = directory.FilePath("rules.json");
        await File.WriteAllTextAsync(path, """
            {
              "future": "保留",
              "rules": [
                {"host":"Example.COM.","target":{"kind":"chromeProfile","id":"Default","futureTarget":true},"futureRule":"保留1"},
                {"host":"bad/path","target":{"kind":"chromeProfile","id":"Bad"},"unknown":1},
                {"host":"example.com","target":{"kind":"otherBrowser","id":"Firefox"}},
                {"host":"last.example","target":{"kind":"chromeProfile","id":"Last"}}
              ]
            }
            """);
        var repository = CreateRules(path);

        var save = await repository.UpsertAsync(
            "例子.测试",
            new OpenTarget(OpenTargetKind.OtherBrowser, "Firefox"),
            CancellationToken.None);
        Assert.True(save.IsSuccess, save.Error?.UserMessage);
        save = await repository.UpsertAsync(
            "EXAMPLE.COM.",
            new OpenTarget(OpenTargetKind.ChromeProfile, "Profile 1"),
            CancellationToken.None);

        Assert.True(save.IsSuccess, save.Error?.UserMessage);
        using var json = JsonDocument.Parse(await File.ReadAllBytesAsync(path));
        Assert.Equal("保留", json.RootElement.GetProperty("future").GetString());
        var rules = json.RootElement.GetProperty("rules");
        Assert.Equal(4, rules.GetArrayLength());
        Assert.Equal("example.com", rules[0].GetProperty("host").GetString());
        Assert.Equal("Profile 1", rules[0].GetProperty("target").GetProperty("id").GetString());
        Assert.Equal("保留1", rules[0].GetProperty("futureRule").GetString());
        Assert.True(rules[0].GetProperty("target").GetProperty("futureTarget").GetBoolean());
        Assert.Equal("bad/path", rules[1].GetProperty("host").GetString());
        Assert.Equal(1, rules[1].GetProperty("unknown").GetInt32());
        Assert.Equal("last.example", rules[2].GetProperty("host").GetString());
        Assert.Equal(
            "xn--fsqu00a.xn--0zwm56d",
            rules[3].GetProperty("host").GetString());
    }

    [Fact]
    public async Task 规则改名在单次写入中移除旧主机()
    {
        using var directory = new TestTempDirectory();
        var path = directory.FilePath("rules.json");
        var repository = CreateRules(path);
        await repository.UpsertAsync(
            "old.example",
            new OpenTarget(OpenTargetKind.ChromeProfile, "Default"),
            CancellationToken.None);

        var result = await repository.RenameAsync(
            "old.example",
            "New.EXAMPLE.",
            new OpenTarget(OpenTargetKind.OtherBrowser, "Firefox"),
            CancellationToken.None);
        var current = await repository.LoadAsync(CancellationToken.None);

        Assert.True(result.IsSuccess, result.Error?.UserMessage);
        var rule = Assert.Single(current.Rules);
        Assert.Equal("new.example", rule.Host);
        Assert.Equal("Firefox", rule.Target.Id);
        Assert.DoesNotContain(current.Rules, item => item.Host == "old.example");
    }

    [Fact]
    public async Task scoped配置保存保留锁内最新文件中的过期ID()
    {
        using var directory = new TestTempDirectory();
        var path = directory.FilePath("config.json");
        var repository = CreateConfig(path);
        var initial = await repository.SaveChromePreferencesAsync(
            new ChromeDisplayPreferences(["Default", "LatestStale"], ["LatestStale"]),
            CancellationToken.None);
        Assert.True(initial.IsSuccess, initial.Error?.UserMessage);

        var result = await repository.SaveChromePreferencesAsync(
            new ChromeDisplayPreferences(["Default"], []),
            ["Default"],
            CancellationToken.None);

        Assert.True(result.IsSuccess, result.Error?.UserMessage);
        Assert.Contains("LatestStale", result.Value!.ChromeProfiles.Order);
        Assert.Contains("LatestStale", result.Value.ChromeProfiles.Hidden);
    }

    [Fact]
    public async Task 删除规范化主机且重复删除幂等()
    {
        using var directory = new TestTempDirectory();
        var path = directory.FilePath("rules.json");
        var repository = CreateRules(path);
        await repository.UpsertAsync(
            "example.com",
            new OpenTarget(OpenTargetKind.ChromeProfile, "Default"),
            CancellationToken.None);

        var first = await repository.DeleteAsync("EXAMPLE.COM.", CancellationToken.None);
        var second = await repository.DeleteAsync("example.com", CancellationToken.None);
        var current = await repository.LoadAsync(CancellationToken.None);

        Assert.True(first.IsSuccess, first.Error?.UserMessage);
        Assert.True(second.IsSuccess, second.Error?.UserMessage);
        Assert.Equal("example.com", first.Value);
        Assert.Empty(current.Rules);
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
