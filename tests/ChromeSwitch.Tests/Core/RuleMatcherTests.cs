using ChromeSwitch.Core.Models;
using ChromeSwitch.Core.Services;
using Xunit;

namespace ChromeSwitch.Tests.Core;

public sealed class RuleMatcherTests
{
    private readonly RuleMatcher _matcher = new();

    [Fact]
    public void 只按规范化主机Ordinal精确匹配()
    {
        var expected = Rule("example.com", "Default");
        var rules = new[]
        {
            Rule("www.example.com", "Wrong 1"),
            expected,
            Rule("example.com.cn", "Wrong 2"),
        };

        var match = _matcher.Match("example.com", rules);
        var subDomain = _matcher.Match("www.example.com", [expected]);
        var wrongCase = _matcher.Match("EXAMPLE.COM", [expected]);

        Assert.True(match.IsSuccess);
        Assert.Same(expected, match.Value);
        Assert.Null(subDomain.Value);
        Assert.Null(wrongCase.Value);
    }

    [Fact]
    public void 冲突项不会随机取首条或末条()
    {
        var result = _matcher.Match(
            "example.com",
            [Rule("example.com", "Default"), Rule("example.com", "Profile 1")]);

        Assert.False(result.IsSuccess);
        Assert.Equal("RULE_CONFLICT", result.Error!.Code);
    }

    [Fact]
    public void 中文Punycode和IPv6均保持精确文本匹配()
    {
        var idn = Rule("xn--fsqu00a.xn--0zwm56d", "Default");
        var ipv6 = Rule("2001:db8::1", "Profile 1");

        Assert.Same(idn, _matcher.Match("xn--fsqu00a.xn--0zwm56d", [idn]).Value);
        Assert.Same(ipv6, _matcher.Match("2001:db8::1", [ipv6]).Value);
        Assert.Null(_matcher.Match("2001:db8::2", [ipv6]).Value);
    }

    private static DomainRule Rule(string host, string id)
    {
        return new DomainRule(
            host,
            new OpenTarget(OpenTargetKind.ChromeProfile, id));
    }
}
