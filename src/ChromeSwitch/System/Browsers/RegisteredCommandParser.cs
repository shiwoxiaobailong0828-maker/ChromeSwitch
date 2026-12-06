using System.IO;
using ChromeSwitch.Core.Models;
using ChromeSwitch.SystemLayer.Files;

namespace ChromeSwitch.SystemLayer.Browsers;

internal sealed class RegisteredCommandParser
{
    private readonly ILocalFileSystem _fileSystem;
    private readonly LocalPathValidator _pathValidator;

    public RegisteredCommandParser()
        : this(new PhysicalLocalFileSystem())
    {
    }

    internal RegisteredCommandParser(ILocalFileSystem fileSystem)
    {
        _fileSystem = fileSystem ?? throw new ArgumentNullException(nameof(fileSystem));
        _pathValidator = new LocalPathValidator(fileSystem);
    }

    internal OperationResult<string> Parse(string? command)
    {
        if (string.IsNullOrWhiteSpace(command) || command.Any(IsControl))
        {
            return Failure("COMMAND_INVALID", "浏览器登记命令为空或包含控制字符。");
        }

        if (command[0] == '"')
        {
            var closingQuote = command.IndexOf('"', 1);
            return closingQuote <= 1
                ? Failure("COMMAND_INVALID", "浏览器登记命令缺少完整的可执行路径。")
                : ValidateCandidate(command[1..closingQuote]);
        }

        var validPaths = new List<string>();
        var searchStart = 0;
        while (searchStart < command.Length)
        {
            var exeIndex = command.IndexOf(".exe", searchStart, StringComparison.OrdinalIgnoreCase);
            if (exeIndex < 0)
            {
                break;
            }

            var candidate = command[..(exeIndex + 4)];
            var validated = ValidateCandidate(candidate);
            if (validated.IsSuccess)
            {
                validPaths.Add(validated.Value!);
            }

            if (validPaths.Count > 0)
            {
                AddAdditionalValidCandidates(command, exeIndex + 4, validPaths);
            }

            searchStart = exeIndex + 4;
        }

        var distinct = validPaths.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        return distinct.Length switch
        {
            1 => OperationResult<string>.Success(distinct[0]),
            0 => Failure("COMMAND_INVALID", "登记命令中没有可用的本地可执行文件。"),
            _ => Failure("COMMAND_AMBIGUOUS", "登记命令包含多个有效可执行文件，已拒绝歧义路径。"),
        };
    }

    private void AddAdditionalValidCandidates(
        string command,
        int exeEnd,
        List<string> validPaths)
    {
        for (var start = 1; start < exeEnd; start++)
        {
            if (!char.IsWhiteSpace(command[start - 1]))
            {
                continue;
            }

            var candidate = command[start..exeEnd];
            var validated = ValidateCandidate(candidate);
            if (validated.IsSuccess)
            {
                validPaths.Add(validated.Value!);
            }
        }
    }

    private OperationResult<string> ValidateCandidate(string candidate)
    {
        try
        {
            var expanded = Environment.ExpandEnvironmentVariables(candidate);
            if (expanded.Contains('%', StringComparison.Ordinal) ||
                !_pathValidator.TryGetLocalExecutable(expanded, out var normalizedPath))
            {
                return Failure("EXE_PATH_INVALID", "可执行文件不是明确存在的本地绝对 exe 路径。");
            }

            return OperationResult<string>.Success(normalizedPath);
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return Failure("EXE_PATH_INVALID", "可执行文件路径无法安全解析。");
        }
    }

    private static bool IsControl(char value) => value < 0x20 || value == 0x7f;

    private static OperationResult<string> Failure(string code, string message)
    {
        return OperationResult<string>.Failure(new UserError(code, message));
    }
}
