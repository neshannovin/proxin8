using FlowProxy.Core.Config;
using Microsoft.Playwright;

namespace FlowProxy.Core.Report;

/// <summary>
/// Manages per-run stage screenshots under %LOCALAPPDATA%\FlowProxy\screenshots.
/// </summary>
public sealed class ScreenshotStore
{
    /// <summary>Captures a PNG screenshot for a given run, proxy, and stage number.</summary>
    public async Task<string?> CaptureAsync(IPage page, long runId, long proxyId, int stageNum, CancellationToken ct = default)
    {
        try
        {
            string runDir = Path.Combine(AppSettings.ScreenshotsDirectory, $"run_{runId}");
            Directory.CreateDirectory(runDir);
            string filePath = Path.Combine(runDir, $"p{proxyId}_s{stageNum}_{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}.png");
            await page.ScreenshotAsync(new PageScreenshotOptions
            {
                Path = filePath,
                FullPage = false
            }).ConfigureAwait(false);
            return filePath;
        }
        catch
        {
            return null;
        }
    }
}
