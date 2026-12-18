using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace LiveTheme;

public static class Ffmpeg
{
    public static string Exe => Path.Combine(AppContext.BaseDirectory, "tools", "ffmpeg.exe");
    public static bool Available => File.Exists(Exe);

    static ProcessStartInfo Psi(string args) => new(Exe, args)
    {
        UseShellExecute = false,
        CreateNoWindow = true,
        RedirectStandardOutput = true,
        RedirectStandardError = true,
        StandardOutputEncoding = Encoding.UTF8,
        StandardErrorEncoding = Encoding.UTF8
    };

    /// <summary>Достаёт один кадр нужного размера (для превью, цвета темы и статичных обоев).</summary>
    public static async Task<bool> FrameAsync(string video, string output, int w, int h, double seek = 1)
    {
        if (!Available) return false;
        foreach (var t in new[] { seek, 0 })
        {
            try { if (File.Exists(output)) File.Delete(output); } catch { }
            var args = $"-y -hide_banner -loglevel error -ss {t.ToString(CultureInfo.InvariantCulture)} -i \"{video}\" " +
                       $"-frames:v 1 -update 1 -vf \"scale={w}:{h}:force_original_aspect_ratio=increase:flags=lanczos,crop={w}:{h}\" \"{output}\"";
            using var p = Process.Start(Psi(args))!;
            _ = p.StandardOutput.ReadToEndAsync();
            _ = p.StandardError.ReadToEndAsync();
            await p.WaitForExitAsync();
            if (File.Exists(output) && new FileInfo(output).Length > 0) return true;
        }
        return false;
    }

    /// <summary>Конвертирует любое видео в 4K (3840x2160) с обрезкой под 16:9, без чёрных полос.</summary>
    public static async Task ConvertTo4KAsync(string input, string output, string codec, int crf, int fps,
        bool keepAudio, IProgress<double> progress, CancellationToken ct)
    {
        if (!Available) throw new FileNotFoundException("ffmpeg.exe не найден рядом с программой.");

        var sb = new StringBuilder();
        sb.Append($"-y -hide_banner -i \"{input}\" ");
        sb.Append($"-vf \"scale=3840:2160:force_original_aspect_ratio=increase:flags=lanczos,crop=3840:2160,fps={fps},format=yuv420p\" ");
        if (codec == "h265")
            sb.Append($"-c:v libx265 -preset medium -crf {crf} -tag:v hvc1 -x265-params log-level=error ");
        else
            sb.Append($"-c:v libx264 -preset medium -crf {crf} ");
        sb.Append(keepAudio ? "-c:a aac -b:a 192k " : "-an ");
        sb.Append($"-movflags +faststart -progress pipe:1 -nostats \"{output}\"");

        using var p = new Process { StartInfo = Psi(sb.ToString()) };
        double duration = 0;
        var tail = new Queue<string>();

        p.ErrorDataReceived += (_, e) =>
        {
            if (string.IsNullOrWhiteSpace(e.Data)) return;
            lock (tail) { tail.Enqueue(e.Data); while (tail.Count > 6) tail.Dequeue(); }
            if (duration <= 0)
            {
                var m = Regex.Match(e.Data, @"Duration:\s*(\d+):(\d+):(\d+(?:\.\d+)?)");
                if (m.Success)
                    duration = int.Parse(m.Groups[1].Value) * 3600 + int.Parse(m.Groups[2].Value) * 60 +
                               double.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture);
            }
        };
        p.OutputDataReceived += (_, e) =>
        {
            if (e.Data == null || duration <= 0) return;
            if (e.Data.StartsWith("out_time_us=") || e.Data.StartsWith("out_time_ms="))
            {
                var v = e.Data[(e.Data.IndexOf('=') + 1)..];
                if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var us) && us >= 0)
                    progress.Report(Math.Min(0.99, us / 1_000_000.0 / duration));
            }
        };

        p.Start();
        p.BeginErrorReadLine();
        p.BeginOutputReadLine();

        try
        {
            await p.WaitForExitAsync(ct);
        }
        catch (OperationCanceledException)
        {
            try { p.Kill(true); } catch { }
            throw;
        }

        if (p.ExitCode != 0)
        {
            string log;
            lock (tail) log = string.Join("\n", tail);
            throw new InvalidOperationException("FFmpeg завершился с ошибкой:\n" + log);
        }
        progress.Report(1);
    }
}
