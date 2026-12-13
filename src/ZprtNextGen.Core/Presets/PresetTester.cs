using ZprtNextGen.Core.Diagnostics;
using ZprtNextGen.Core.Engine;
using ZprtNextGen.Core.Process;

namespace ZprtNextGen.Core.Presets;

/// <summary>Результат проверки одного пресета.</summary>
/// <param name="ElapsedMs">Измеренная HTTP-задержка успешного обхода, либо <c>null</c>,
/// если задержку измерить не удалось (таймаут/ошибка запуска).</param>
/// <param name="TimedOut"><c>true</c>, если проверка закончилась таймаутом, а не измеренной задержкой.</param>
public record PresetTestResult(
    string PresetId, string Name, bool Success, long? ElapsedMs, string? Detail, bool TimedOut = false)
{
    /// <summary>Доступен YouTube.</summary>
    public bool YoutubeOk { get; init; }

    /// <summary>Доступен Discord.</summary>
    public bool DiscordOk { get; init; }

    /// <summary>Задержка YouTube (минимум по первичным целям).</summary>
    public long? YoutubeMs { get; init; }

    /// <summary>Задержка Discord (минимум по первичным целям).</summary>
    public long? DiscordMs { get; init; }

    /// <summary>Рабочий обход: доступны оба сервиса.</summary>
    public bool Qualified => YoutubeOk && DiscordOk;

    /// <summary>Оценка обхода: худшая из задержек.</summary>
    public long? ScoreMs => YoutubeMs is { } youtube && DiscordMs is { } discord
        ? Math.Max(youtube, discord)
        : null;

    /// <summary>Краткий текст результата для отображения в UI.</summary>
    public string StatusText => Success ? "Успех" : $"Ошибка: {Detail ?? "неизвестная"}";

    /// <summary>Задержка для UI: «N мс», «таймаут» или «—» (нет измерения).</summary>
    public string LatencyText => Success && ElapsedMs is { } ms
        ? $"{ms} мс"
        : TimedOut ? "таймаут" : "—";
}

/// <summary>Прогресс прогона всех пресетов.</summary>
public record PresetTestProgress(int Index, int Total, Preset Preset, PresetTestResult? Result);

/// <summary>Проверка всех пресетов последовательно: старт → ожидание готовности движка → проверка связи → остановка.</summary>
public interface IPresetTester
{
    Task<IReadOnlyList<PresetTestResult>> TestAllAsync(IReadOnlyList<Preset> presets, string engineRoot,
        GameFilterMode filter, IProgress<PresetTestProgress>? progress, CancellationToken ct);
}

/// <summary>Реализация <see cref="IPresetTester"/>.</summary>
public sealed class PresetTester : IPresetTester
{
    private readonly IEngineProcessManager _engine;
    private readonly IConnectivityService _connectivity;
    private readonly TimeSpan _startupDelay;
    private readonly TimeSpan _pollInterval;
    private readonly TimeSpan _settleDelay;

    public PresetTester(
        IEngineProcessManager engine,
        IConnectivityService connectivity,
        TimeSpan? startupDelay = null,
        TimeSpan? pollInterval = null,
        TimeSpan? settleDelay = null)
    {
        _engine = engine ?? throw new ArgumentNullException(nameof(engine));
        _connectivity = connectivity ?? throw new ArgumentNullException(nameof(connectivity));
        _startupDelay = startupDelay ?? TimeSpan.FromSeconds(2);
        _pollInterval = pollInterval ?? TimeSpan.FromMilliseconds(200);
        _settleDelay = settleDelay ?? TimeSpan.FromMilliseconds(300);
    }

    private async Task WaitForEngineRunningAsync(CancellationToken ct)
    {
        var deadline = DateTime.UtcNow + _startupDelay;

        while (_engine.Status != EngineStatus.Running)
        {
            // Процесс уже упал — ждать предел бессмысленно.
            if (_engine.Status is EngineStatus.Stopped or EngineStatus.Error)
                return;

            if (DateTime.UtcNow >= deadline)
                return;

            await Task.Delay(_pollInterval, ct);
        }

        // Дать winws стабилизироваться после Running.
        await Task.Delay(_settleDelay, ct);
    }

    public async Task<IReadOnlyList<PresetTestResult>> TestAllAsync(IReadOnlyList<Preset> presets, string engineRoot,
        GameFilterMode filter, IProgress<PresetTestProgress>? progress, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(presets);
        ArgumentException.ThrowIfNullOrWhiteSpace(engineRoot);

        var bin = Path.Combine(engineRoot, "bin");
        var results = new List<PresetTestResult>(presets.Count);

        for (var i = 0; i < presets.Count; i++)
        {
            ct.ThrowIfCancellationRequested();

            var preset = presets[i];
            var result = new PresetTestResult(preset.Id, preset.Name, false, null, null);

            try
            {
                if (_engine.IsForeignInstanceRunning())
                {
                    result = new PresetTestResult(
                        preset.Id, preset.Name, false, null,
                        "Обход уже запущен извне. Остановите его перед тестированием пресетов.");
                    results.Add(result);
                    progress?.Report(new PresetTestProgress(i + 1, presets.Count, preset, result));
                    continue;
                }

                var arguments = PresetArgumentBuilder.Build(preset, engineRoot, filter);
                await _engine.StartAsync(EnginePaths.GetWinwsExecutablePath(engineRoot), arguments, bin, ct);

                await WaitForEngineRunningAsync(ct);

                if (_engine.Status != EngineStatus.Running)
                {
                    // WaitForEngineRunningAsync возвращает при упавшем процессе или по истечении
                    // времени ожидания — диагностика различаем, иначе «завершился» неверно.
                    var reason = _engine.Status is EngineStatus.Stopped or EngineStatus.Error
                        ? "Движок (winws) завершился сразу после запуска. Проверьте права администратора, WinDivert/драйвер, файлы списков и аргументы пресета."
                        : "Движок (winws) не отвечает в течение отведённого времени. Проверьте права администратора, WinDivert/драйвер, файлы списков и аргументы пресета.";

                    result = new PresetTestResult(preset.Id, preset.Name, false, null, reason);
                }
                else
                {
                    var report = await _connectivity.CheckAsync(ct);
                    ct.ThrowIfCancellationRequested();

                    var qualified = report.BothOk;
                    if (qualified)
                    {
                        // Оценка — худшая из задержек двух сервисов, а не длительность паузы.
                        result = new PresetTestResult(
                            preset.Id, preset.Name, true, report.ScoreMs, null)
                        {
                            YoutubeOk = report.YouTubeOk,
                            DiscordOk = report.DiscordOk,
                            YoutubeMs = report.YouTubeLatencyMs,
                            DiscordMs = report.DiscordLatencyMs,
                        };
                    }
                    else
                    {
                        result = new PresetTestResult(
                            preset.Id, preset.Name, false, null, "Связь не подтверждена",
                            report.Results.Any(r => r.TimedOut))
                        {
                            YoutubeOk = report.YouTubeOk,
                            DiscordOk = report.DiscordOk,
                            YoutubeMs = report.YouTubeLatencyMs,
                            DiscordMs = report.DiscordLatencyMs,
                        };
                    }
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                result = new PresetTestResult(preset.Id, preset.Name, false, null, ex.Message);
            }
            finally
            {
                try
                {
                    // Останавливаем при любом незавершённом состоянии (Running/Starting/Stopping/Error),
                    // иначе процесс winws может остаться висеть после теста.
                    if (_engine.Status != EngineStatus.Stopped)
                        await _engine.StopAsync(CancellationToken.None);
                }
                catch
                {
                    // Лучшая попытка остановить движок между пресетами.
                }
            }

            results.Add(result);
            progress?.Report(new PresetTestProgress(i + 1, presets.Count, preset, result));
        }

        return results;
    }
}
