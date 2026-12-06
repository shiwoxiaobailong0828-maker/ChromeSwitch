using System.IO;
using ChromeSwitch.Core.Models;
using ChromeSwitch.Core.Persistence;
using ChromeSwitch.Core.Services;
using Xunit;

namespace ChromeSwitch.Tests.Core;

public sealed class PersistenceThreadTests
{
    [Fact]
    public async Task 保存完成后可再次获取并释放锁()
    {
        using var directory = new TestTempDirectory();
        var path = directory.FilePath("rules.json");
        var repository = new JsonRuleRepository(path, new HostNameNormalizer());
        var target = new OpenTarget(OpenTargetKind.ChromeProfile, "Default");

        var first = await repository.UpsertAsync("first.example", target, CancellationToken.None);
        var second = await repository.UpsertAsync("second.example", target, CancellationToken.None);
        var current = await repository.LoadAsync(CancellationToken.None);

        Assert.True(first.IsSuccess, first.Error?.UserMessage);
        Assert.True(second.IsSuccess, second.Error?.UserMessage);
        Assert.Equal(2, current.Rules.Count);
    }
}
