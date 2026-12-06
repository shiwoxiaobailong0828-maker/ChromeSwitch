using System.IO;
using ChromeSwitch.Core.Models;
using ChromeSwitch.SystemLayer.Chrome;
using ChromeSwitch.SystemLayer.Files;
using Xunit;

namespace ChromeSwitch.Tests.SystemLayerTests;

public sealed class LocalStateProfileReaderTests
{
    [Fact]
    public async Task 合成Profile按固定字段口径读取并验证头像()
    {
        using var directory = new TestTempDirectory();
        var root = CreateUserData(directory, "Default", "Profile 1");
        var avatar = Path.Combine(root, "Default", "Google Profile Picture.png");
        await File.WriteAllTextAsync(avatar, "合成图片内容");
        var localState = Path.Combine(root, "Local State");
        await File.WriteAllTextAsync(localState, """
            {"profile":{"info_cache":{
              "Default":{"name":"工作账号","user_name":"work@example.test","gaia_picture_file_name":"Google Profile Picture.png"},
              "Profile 1":{"name":"个人账号","user_name":"","gaia_name":"个人副标题"}
            }}}
            """);
        var reader = new LocalStateProfileReader(root, new PhysicalLocalFileSystem());

        var result = await Read(reader);

        Assert.True(result.IsSuccess, result.FatalError?.UserMessage);
        Assert.Equal(2, result.Items.Count);
        Assert.Equal("工作账号", result.Items[0].DisplayName);
        Assert.Equal("work@example.test", result.Items[0].Subtitle);
        Assert.Equal(avatar, result.Items[0].AvatarFilePath);
        Assert.Equal("个人副标题", result.Items[1].Subtitle);
        Assert.Null(result.Items[1].AvatarFilePath);
    }

    [Fact]
    public async Task LocalState缺失和损坏均返回致命错误且不改写源文件()
    {
        using var directory = new TestTempDirectory();
        var root = CreateUserData(directory, "Default");
        var localState = Path.Combine(root, "Local State");
        var reader = new LocalStateProfileReader(root, new PhysicalLocalFileSystem());

        var missing = await Read(reader);
        await File.WriteAllTextAsync(localState, "{broken");
        var before = await File.ReadAllBytesAsync(localState);
        var broken = await Read(reader);

        Assert.False(missing.IsSuccess);
        Assert.False(broken.IsSuccess);
        Assert.Equal(before, await File.ReadAllBytesAsync(localState));
    }

    [Theory]
        [InlineData("{}")]
    [InlineData("{\"profile\":{}}")]
    [InlineData("{\"profile\":{\"info_cache\":[]}}")]
    public async Task 根结构无效不会伪造Default(string content)
    {
        using var directory = new TestTempDirectory();
        var root = CreateUserData(directory);
        await File.WriteAllTextAsync(Path.Combine(root, "Local State"), content);
        var reader = new LocalStateProfileReader(root, new PhysicalLocalFileSystem());

        var result = await Read(reader);

        Assert.False(result.IsSuccess);
        Assert.Equal("LOCAL_STATE_SCHEMA", result.FatalError!.Code);
        Assert.Empty(result.Items);
    }

    [Fact]
    public async Task 超过十六兆的LocalState被拒绝()
    {
        using var directory = new TestTempDirectory();
        var root = CreateUserData(directory);
        var localState = Path.Combine(root, "Local State");
        using (var stream = File.Create(localState))
        {
            stream.SetLength(16L * 1024 * 1024 + 1);
        }

        var reader = new LocalStateProfileReader(root, new PhysicalLocalFileSystem());
        var result = await Read(reader);

        Assert.False(result.IsSuccess);
        Assert.Equal("LOCAL_STATE_IO", result.FatalError!.Code);
    }

    [Fact]
    public async Task 单项损坏跳过且空名称回退目录ID()
    {
        using var directory = new TestTempDirectory();
        var root = CreateUserData(directory, "Default", "Profile 1");
        await File.WriteAllTextAsync(Path.Combine(root, "Local State"), """
            {"profile":{"info_cache":{
              "Default":{"name":"","gaia_name":"备用名称"},
              "Profile 1":{"name":42},
              "Missing":{"name":"不存在"}
            }}}
            """);
        var reader = new LocalStateProfileReader(root, new PhysicalLocalFileSystem());

        var result = await Read(reader);

        var item = Assert.Single(result.Items);
        Assert.Equal("Default", item.ProfileId);
        Assert.Equal("Default", item.DisplayName);
        Assert.Equal("备用名称", item.Subtitle);
        Assert.Contains(result.Warnings, warning => warning.Code == "PROFILE_NAME_FALLBACK");
        Assert.Contains(result.Warnings, warning => warning.Code == "PROFILE_INVALID");
    }

    [Fact]
    public async Task 越界ProfileID和头像路径不会读取目录外文件()
    {
        var root = @"C:\Synthetic\User Data";
        var files = new FakeLocalFileSystem();
        files.AddDirectory(root);
        files.AddDirectory(@"C:\Synthetic\User Data\Default");
        files.AddDirectory(@"C:\Synthetic\Outside");
        files.AddFile(
            root + "\\Local State",
            """
            {"profile":{"info_cache":{
              "../Outside":{"name":"越界"},
              "Default":{"name":"正常","gaia_picture_file_name":"..\\Outside\\secret.png","icon_resource":"internal.png"}
            }}}
            """);
        var reader = new LocalStateProfileReader(root, files);

        var result = await Read(reader);

        var item = Assert.Single(result.Items);
        Assert.Equal("Default", item.ProfileId);
        Assert.Null(item.AvatarFilePath);
        Assert.DoesNotContain(files.ReadPaths, path => path.Contains("secret", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(files.ReadPaths, path => path.Contains("Cookie", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Profile目录重解析越界会跳过整个条目()
    {
        var root = @"C:\Synthetic\User Data";
        var profile = root + "\\Default";
        var files = new FakeLocalFileSystem();
        files.AddDirectory(root);
        files.AddDirectory(profile);
        files.AddFile(root + "\\Local State", "{\"profile\":{\"info_cache\":{\"Default\":{\"name\":\"账号\"}}}}");
        files.Attributes[profile] = FileAttributes.ReparsePoint;
        files.Links[profile] = @"C:\Outside\Default";
        var reader = new LocalStateProfileReader(root, files);

        var result = await Read(reader);

        Assert.True(result.IsSuccess);
        Assert.Empty(result.Items);
        Assert.Contains(result.Warnings, warning => warning.Code == "PROFILE_INVALID");
    }

    [Fact]
    public async Task 头像重解析仅接受Profile内最终本地文件()
    {
        var root = @"C:\Synthetic\User Data";
        var profile = root + "\\Default";
        var avatar = profile + "\\Google Profile Picture.png";
        var actual = profile + "\\actual.png";
        var files = new FakeLocalFileSystem();
        files.AddDirectory(root);
        files.AddDirectory(profile);
        files.AddFile(root + "\\Local State", "{\"profile\":{\"info_cache\":{\"Default\":{\"name\":\"账号\",\"gaia_picture_file_name\":\"Google Profile Picture.png\"}}}}");
        files.AddFile(avatar);
        files.AddFile(actual, "合成头像");
        files.Attributes[avatar] = FileAttributes.ReparsePoint;
        files.Links[avatar] = actual;
        var reader = new LocalStateProfileReader(root, files);

        var valid = await Read(reader);
        files.Links[avatar] = @"C:\Outside\actual.png";
        var outside = await Read(reader);

        Assert.Equal(actual, valid.Items.Single().AvatarFilePath);
        Assert.Null(outside.Items.Single().AvatarFilePath);
    }

    [Fact]
    public async Task 超过八兆的头像降级但不移除Profile()
    {
        var root = @"C:\Synthetic\User Data";
        var profile = root + "\\Default";
        var avatar = profile + "\\avatar.png";
        var files = new FakeLocalFileSystem();
        files.AddDirectory(root);
        files.AddDirectory(profile);
        files.AddFile(root + "\\Local State", "{\"profile\":{\"info_cache\":{\"Default\":{\"name\":\"账号\",\"gaia_picture_file_name\":\"avatar.png\"}}}}");
        files.AddFile(avatar, length: 8L * 1024 * 1024 + 1);
        var reader = new LocalStateProfileReader(root, files);

        var result = await Read(reader);

        var item = Assert.Single(result.Items);
        Assert.Null(item.AvatarFilePath);
        Assert.Contains(result.Warnings, warning => warning.Code == "PROFILE_AVATAR_INVALID");
    }

    [Fact]
    public async Task UserData根目录重解析到外部时拒绝读取()
    {
        var root = @"C:\Synthetic\User Data";
        var files = new FakeLocalFileSystem();
        files.AddDirectory(root);
        files.AddFile(root + "\\Local State", "{\"profile\":{\"info_cache\":{}}}");
        files.Attributes[root] = FileAttributes.ReparsePoint;
        files.Links[root] = @"C:\Outside\User Data";
        var reader = new LocalStateProfileReader(root, files);

        var result = await Read(reader);

        Assert.False(result.IsSuccess);
        Assert.Empty(files.ReadPaths);
    }

    [Fact]
    public async Task Chrome持有写句柄且允许共享时读取仍成功()
    {
        using var directory = new TestTempDirectory();
        var root = CreateUserData(directory, "Default");
        var localState = Path.Combine(root, "Local State");
        await File.WriteAllTextAsync(
            localState,
            "{\"profile\":{\"info_cache\":{\"Default\":{\"name\":\"账号\"}}}}");
        var reader = new LocalStateProfileReader(root, new PhysicalLocalFileSystem());
        using var writer = new FileStream(
            localState,
            FileMode.Open,
            FileAccess.Write,
            FileShare.ReadWrite | FileShare.Delete);

        var result = await Read(reader);

        Assert.True(result.IsSuccess, result.FatalError?.UserMessage);
        Assert.Single(result.Items);
    }

    [Fact]
    public async Task 名称回退和头像降级警告可以同时保留()
    {
        var root = @"C:\Synthetic\User Data";
        var profile = root + "\\Default";
        var files = new FakeLocalFileSystem();
        files.AddDirectory(root);
        files.AddDirectory(profile);
        files.AddFile(
            root + "\\Local State",
            "{\"profile\":{\"info_cache\":{\"Default\":{\"name\":\"\",\"gaia_picture_file_name\":\"missing.png\"}}}}");
        var reader = new LocalStateProfileReader(root, files);

        var result = await Read(reader);

        Assert.Single(result.Items);
        Assert.Contains(result.Warnings, warning => warning.Code == "PROFILE_NAME_FALLBACK");
        Assert.Contains(result.Warnings, warning => warning.Code == "PROFILE_AVATAR_INVALID");
    }

    private static Task<CatalogReadResult<ChromeProfile>> Read(LocalStateProfileReader reader)
    {
        return reader.ReadAsync(
            new ChromeInstallation(@"C:\Synthetic\chrome.exe"),
            CancellationToken.None);
    }

    private static string CreateUserData(TestTempDirectory directory, params string[] profiles)
    {
        var root = Path.Combine(directory.Path, "Synthetic Chrome", "User Data");
        Directory.CreateDirectory(root);
        foreach (var profile in profiles)
        {
            Directory.CreateDirectory(Path.Combine(root, profile));
        }

        return root;
    }
}
