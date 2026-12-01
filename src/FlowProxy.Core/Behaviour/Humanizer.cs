using Microsoft.Playwright;

namespace FlowProxy.Core.Behaviour;

/// <summary>
/// Profile-seeded human-like pointer, scroll, dwell, and typing primitives.
/// </summary>
public sealed class Humanizer
{
    private readonly Random _rng;
    private readonly double _intensity;
    private double _lastX = 120;
    private double _lastY = 120;

    /// <summary>Initializes a new <see cref="Humanizer"/> seeded by the profile.</summary>
    public Humanizer(int seed, double intensity = 1.0)
    {
        _rng = new Random(seed);
        _intensity = Math.Clamp(intensity, 0.2, 2.0);
    }

    /// <summary>Moves the mouse along a cubic Bezier path with natural overshoot and corrective micro-moves.</summary>
    public async Task MoveMouseAsync(IPage page, double targetX, double targetY, CancellationToken ct = default)
    {
        double startX = _lastX;
        double startY = _lastY;
        double dx = targetX - startX;
        double dy = targetY - startY;

        double cp1x = startX + dx * (0.2 + _rng.NextDouble() * 0.25) + (_rng.NextDouble() - 0.5) * 80;
        double cp1y = startY + dy * (0.1 + _rng.NextDouble() * 0.35) + (_rng.NextDouble() - 0.5) * 80;
        double cp2x = startX + dx * (0.55 + _rng.NextDouble() * 0.3) + (_rng.NextDouble() - 0.5) * 60;
        double cp2y = startY + dy * (0.55 + _rng.NextDouble() * 0.3) + (_rng.NextDouble() - 0.5) * 60;

        double overshootX = targetX + (_rng.NextDouble() - 0.5) * 36.0; // up to 18px each direction
        double overshootY = targetY + (_rng.NextDouble() - 0.5) * 36.0;

        int samples = _rng.Next(8, 15);
        for (int i = 1; i <= samples; i++)
        {
            ct.ThrowIfCancellationRequested();
            double t = (double)i / samples;
            double u = 1.0 - t;
            double x = u * u * u * startX + 3 * u * u * t * cp1x + 3 * u * t * t * cp2x + t * t * t * overshootX;
            double y = u * u * u * startY + 3 * u * u * t * cp1y + 3 * u * t * t * cp2y + t * t * t * overshootY;

            await page.Mouse.MoveAsync((float)x, (float)y).ConfigureAwait(false);
            int stepDelay = ScaleMs(_rng.Next(30, 91));
            await Task.Delay(stepDelay, ct).ConfigureAwait(false);
        }

        // Corrective micro-moves to exact target
        int microSteps = _rng.Next(2, 4);
        for (int m = 1; m <= microSteps; m++)
        {
            double frac = (double)m / microSteps;
            double cx = overshootX + (targetX - overshootX) * frac;
            double cy = overshootY + (targetY - overshootY) * frac;
            await page.Mouse.MoveAsync((float)cx, (float)cy).ConfigureAwait(false);
            await Task.Delay(ScaleMs(_rng.Next(25, 55)), ct).ConfigureAwait(false);
        }

        _lastX = targetX;
        _lastY = targetY;

        // Brief pause before press
        await Task.Delay(ScaleMs(_rng.Next(60, 180)), ct).ConfigureAwait(false);
    }

    /// <summary>Performs eased wheel scroll bursts with pauses and occasional reverse scrolls.</summary>
    public async Task ScrollAsync(IPage page, int moves, CancellationToken ct = default)
    {
        for (int i = 0; i < moves; i++)
        {
            ct.ThrowIfCancellationRequested();
            int burst = _rng.Next(80, 161);
            int subSteps = _rng.Next(3, 6);
            for (int s = 0; s < subSteps; s++)
            {
                double weight = Math.Sin(((double)(s + 1) / (subSteps + 1)) * Math.PI);
                double delta = burst * (weight / subSteps) * 1.6;
                await page.Mouse.WheelAsync(0, (float)delta).ConfigureAwait(false);
                await Task.Delay(ScaleMs(_rng.Next(40, 121)), ct).ConfigureAwait(false);
            }

            // 20% chance of a 10-20% reverse scroll
            if (_rng.NextDouble() < 0.20)
            {
                double reverseFactor = 0.10 + _rng.NextDouble() * 0.10;
                await page.Mouse.WheelAsync(0, (float)(-burst * reverseFactor)).ConfigureAwait(false);
                await Task.Delay(ScaleMs(_rng.Next(80, 180)), ct).ConfigureAwait(false);
            }

            int pauseMs = ScaleMs(_rng.Next(1500, 6001));
            await Task.Delay(pauseMs, ct).ConfigureAwait(false);
        }
    }

    /// <summary>Dwells proportionally to visible text length (900 ms + 22 ms/char, capped at 12 s).</summary>
    public async Task DwellAsync(IPage page, CancellationToken ct = default)
    {
        int visibleChars = 0;
        try
        {
            visibleChars = await page.EvaluateAsync<int>("() => (document.body && document.body.innerText) ? document.body.innerText.trim().length : 0")
                .ConfigureAwait(false);
        }
        catch
        {
            visibleChars = 200;
        }

        int dwellMs = Math.Min(12_000, 900 + visibleChars * 22);
        dwellMs = ScaleMs(dwellMs);
        await Task.Delay(dwellMs, ct).ConfigureAwait(false);
    }

    /// <summary>Types text into a locator with 90-250 ms per character and 3% transposition corrected via backspace.</summary>
    public async Task TypeAsync(ILocator locator, string text, CancellationToken ct = default)
    {
        await locator.ClickAsync().ConfigureAwait(false);
        for (int i = 0; i < text.Length; i++)
        {
            ct.ThrowIfCancellationRequested();
            char ch = text[i];

            if (i + 1 < text.Length && _rng.NextDouble() < 0.03 && char.IsLetterOrDigit(ch))
            {
                char next = text[i + 1];
                await locator.PressSequentiallyAsync(next.ToString(), new LocatorPressSequentiallyOptions { Delay = ScaleMs(_rng.Next(90, 180)) }).ConfigureAwait(false);
                await Task.Delay(ScaleMs(_rng.Next(120, 240)), ct).ConfigureAwait(false);
                await locator.PressAsync("Backspace").ConfigureAwait(false);
                await Task.Delay(ScaleMs(_rng.Next(80, 160)), ct).ConfigureAwait(false);
            }

            await locator.PressSequentiallyAsync(ch.ToString(), new LocatorPressSequentiallyOptions { Delay = ScaleMs(_rng.Next(90, 251)) }).ConfigureAwait(false);
        }
    }

    /// <summary>Probability-gated link hover to add natural variation between runs.</summary>
    public async Task HoverLinkAsync(IPage page, CancellationToken ct = default)
    {
        if (_rng.NextDouble() > 0.45)
        {
            return;
        }

        try
        {
            ILocator links = page.Locator("a:visible");
            int count = await links.CountAsync().ConfigureAwait(false);
            if (count == 0)
            {
                return;
            }

            int idx = _rng.Next(Math.Min(count, 10));
            LocatorBoundingBoxResult? box = await links.Nth(idx).BoundingBoxAsync().ConfigureAwait(false);
            if (box is not null)
            {
                await MoveMouseAsync(page, box.X + box.Width / 2.0, box.Y + box.Height / 2.0, ct).ConfigureAwait(false);
            }
        }
        catch
        {
            // Ignore transient DOM changes during ambient hover
        }
    }

    /// <summary>Probability-gated short idle pause.</summary>
    public async Task MicroIdleAsync(CancellationToken ct = default)
    {
        if (_rng.NextDouble() < 0.35)
        {
            await Task.Delay(ScaleMs(_rng.Next(250, 950)), ct).ConfigureAwait(false);
        }
    }

    private int ScaleMs(int ms) => Math.Max(20, (int)Math.Round(ms * _intensity));
}
