using System.Diagnostics;

namespace MiniVault.Cli;

/// <summary>Draws a single-line transfer progress indicator on interactive terminals.</summary>
public sealed class TransferProgress : IDisposable
{
    private readonly string label;
    private readonly long total;
    private readonly bool enabled = !Console.IsOutputRedirected;
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private long lastReportMs;
    private bool finished;

    public TransferProgress(string label, long total)
    {
        this.label = label;
        this.total = total;
    }

    public void Report(long done)
    {
        if (!enabled || finished)
        {
            return;
        }

        var now = clock.ElapsedMilliseconds;
        if (done < total && now - lastReportMs < 100)
        {
            return;
        }

        lastReportMs = now;
        var percent = total <= 0 ? 100 : (int)Math.Min(100, done * 100 / total);
        Console.Write(
            $"\r  {label} {CliOutput.Bytes(done)} / {CliOutput.Bytes(total)} ({percent,3}%)");
    }

    public void Complete()
    {
        if (enabled && !finished)
        {
            finished = true;
            Console.WriteLine();
        }
    }

    public void Dispose() => Complete();
}
