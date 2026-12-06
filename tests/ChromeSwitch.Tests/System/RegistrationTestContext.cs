using ChromeSwitch.SystemLayer.Paths;
using ChromeSwitch.SystemLayer.Registration;
using Microsoft.Win32;
using Xunit;

namespace ChromeSwitch.Tests.SystemLayerTests;

internal sealed class RegistrationTestContext
{
    internal const string Exe = @"C:\便携 目录\ChromeSwitch.exe";
    internal const string Client = @"Software\Clients\StartMenuInternet\ChromeSwitch";
    internal const string ProgId = @"Software\Classes\ChromeSwitchURL";
    internal const string RegisteredApplications = @"Software\RegisteredApplications";
    internal const string CapabilityReference = @"Software\Clients\StartMenuInternet\ChromeSwitch\Capabilities";

    private RegistrationTestContext(
        FakeRegistryBackend registry,
        FakeLocalFileSystem files,
        WindowsRegistrationService service)
    {
        Registry = registry;
        Files = files;
        Service = service;
    }

    internal FakeRegistryBackend Registry { get; }

    internal FakeLocalFileSystem Files { get; }

    internal WindowsRegistrationService Service { get; }

    internal static RegistrationTestContext Create(string executablePath = Exe)
    {
        var registry = new FakeRegistryBackend();
        foreach (var parent in new[]
                 {
                     "Software",
                     @"Software\Clients",
                     @"Software\Clients\StartMenuInternet",
                     @"Software\Classes",
                     RegisteredApplications,
                 })
        {
            registry.CreateKey(RegistryHive.CurrentUser, RegistryView.Default, parent).Dispose();
        }

        registry.ClearOperations();
        var files = new FakeLocalFileSystem();
        files.AddFile(executablePath);
        return new RegistrationTestContext(
            registry,
            files,
            new WindowsRegistrationService(
                registry,
                files,
                new PortablePathProvider(executablePath)));
    }

    internal void AssertValue(
        string path,
        string? name,
        object? expected,
        RegistryValueKind expectedKind = RegistryValueKind.String)
    {
        var value = Registry.ReadValue(RegistryHive.CurrentUser, RegistryView.Default, path, name);
        Assert.NotNull(value);
        Assert.Equal(expected, value!.Data);
        Assert.Equal(expectedKind, value.Kind);
    }

    internal void AssertNoValue(string path, string? name)
    {
        Assert.Null(Registry.ReadValue(RegistryHive.CurrentUser, RegistryView.Default, path, name));
    }

    internal void Seed(
        string path,
        string? name,
        object? value,
        RegistryValueKind kind = RegistryValueKind.String)
    {
        Registry.SeedValue(
            RegistryHive.CurrentUser,
            RegistryView.Default,
            path,
            name,
            value,
            kind);
    }
}
