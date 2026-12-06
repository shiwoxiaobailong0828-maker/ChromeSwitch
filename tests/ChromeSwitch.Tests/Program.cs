using System.IO;

namespace ChromeSwitch.Tests;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Length > 0 &&
            string.Equals(args[0], "--concurrency-probe", StringComparison.Ordinal))
        {
            try
            {
                return ConcurrencyProbe.RunAsync(args[1..]).GetAwaiter().GetResult();
            }
            catch (Exception exception) when (
                exception is IOException or UnauthorizedAccessException or ArgumentException)
            {
                Console.Error.WriteLine($"并发探针失败：{exception.Message}");
                return 2;
            }
        }

        // VSTest 由 testhost 发现和执行测试；无探针时保持 SDK 默认入口的空操作语义。
        return 0;
    }
}
