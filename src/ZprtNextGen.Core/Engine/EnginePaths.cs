namespace ZprtNextGen.Core.Engine;

using System.IO;

/// <summary>Пути и имена исполняемых файлов движка Flowseal zapret (winws2 / legacy winws).</summary>
public static class EnginePaths
{
    /// <summary>Относительный путь к основному исполняемому файлу zapret 2.0.</summary>
    public const string Winws2ExecutableRelative = @"bin\winws2.exe";

    /// <summary>Относительный путь к устаревшему winws.exe (до 2.0).</summary>
    public const string WinwsLegacyExecutableRelative = @"bin\winws.exe";

    /// <summary>Имена процессов без расширения для поиска чужих экземпляров.</summary>
    public static IReadOnlyList<string> EngineProcessNames { get; } = ["winws2", "winws"];

    /// <summary>
    /// Возвращает путь к winws2.exe, если есть, иначе к winws.exe, иначе ожидаемый winws2.
    /// </summary>
    public static string GetWinwsExecutablePath(string engineRoot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(engineRoot);
        var root = Path.GetFullPath(engineRoot);
        var winws2 = Path.Combine(root, "bin", "winws2.exe");
        if (File.Exists(winws2))
            return winws2;

        var legacy = Path.Combine(root, "bin", "winws.exe");
        if (File.Exists(legacy))
            return legacy;

        return winws2;
    }

    /// <summary>Находит исполняемый файл движка в распакованном архиве (сначала winws2.exe).</summary>
    public static string FindWinwsExecutableInTree(string extractRoot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(extractRoot);

        foreach (var name in new[] { "winws2.exe", "winws.exe" })
        {
            var found = Directory.GetFiles(extractRoot, name, SearchOption.AllDirectories)
                .FirstOrDefault(p => string.Equals(
                    Path.GetFileName(Path.GetDirectoryName(p)),
                    "bin",
                    StringComparison.OrdinalIgnoreCase));
            if (found is not null)
                return found;
        }

        throw new InvalidDataException(
            "В архиве движка не найден bin\\winws2.exe (или bin\\winws.exe).");
    }
}