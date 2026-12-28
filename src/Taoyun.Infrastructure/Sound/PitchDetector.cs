namespace Taoyun.Infrastructure.Sound;

/// <summary>
/// 单音基频识别：YIN（累积均值归一化差分）算法，适合识别陶笛这种单声、谐波丰富的吹奏音。
/// 输入归一化到 -1..1 的采样（建议 22050Hz、2048 点），输出基频（Hz）、置信度（0..1，越大越可信）与音量（RMS）。
/// </summary>
public static class PitchDetector
{
    public sealed record Result(double Frequency, double Confidence, double Level, bool HasPitch);

    public static Result Analyze(float[] samples, int sampleRate, double minFrequency = 360, double maxFrequency = 1650)
    {
        var n = samples.Length;
        if (n < 256 || sampleRate <= 0)
            return new Result(0, 0, 0, false);

        double mean = 0;
        for (var i = 0; i < n; i++) mean += samples[i];
        mean /= n;

        double sumSq = 0;
        var centered = new double[n];
        for (var i = 0; i < n; i++)
        {
            var v = samples[i] - mean;
            centered[i] = v;
            sumSq += v * v;
        }
        var rms = Math.Sqrt(sumSq / n);
        if (rms < 0.0006)
            return new Result(0, 1, rms, false);

        var minLag = Math.Max(2, (int)Math.Floor(sampleRate / maxFrequency));
        var maxLag = Math.Min(n / 2 - 1, (int)Math.Ceiling(sampleRate / minFrequency));
        if (maxLag <= minLag + 2)
            return new Result(0, 0, rms, false);

        var w = n - maxLag;
        var d = new double[maxLag + 1];
        for (var tau = 1; tau <= maxLag; tau++)
        {
            double sum = 0;
            for (var i = 0; i < w; i++)
            {
                var diff = centered[i] - centered[i + tau];
                sum += diff * diff;
            }
            d[tau] = sum;
        }

        // 累积均值归一化差分（CMND）
        var cmnd = new double[maxLag + 1];
        cmnd[0] = 1;
        double running = 0;
        for (var tau = 1; tau <= maxLag; tau++)
        {
            running += d[tau];
            cmnd[tau] = running > 1e-12 ? d[tau] * tau / running : 1;
        }

        const double threshold = 0.25;
        var bestTau = -1;
        for (var tau = minLag; tau <= maxLag; tau++)
        {
            if (cmnd[tau] < threshold)
            {
                bestTau = tau;
                while (bestTau + 1 <= maxLag && cmnd[bestTau + 1] < cmnd[bestTau]) bestTau++;
                break;
            }
        }
        if (bestTau < 0)
        {
            double minVal = double.MaxValue;
            for (var tau = minLag; tau <= maxLag; tau++)
            {
                if (cmnd[tau] < minVal) { minVal = cmnd[tau]; bestTau = tau; }
            }
            if (bestTau < 0 || minVal > 0.45)
                return new Result(0, Math.Clamp(1 - minVal, 0, 1), rms, false);
        }

        // 抛物线插值，细化周期
        var shift = 0.0;
        if (bestTau > 1 && bestTau < maxLag)
        {
            var x0 = cmnd[bestTau - 1];
            var x1 = cmnd[bestTau];
            var x2 = cmnd[bestTau + 1];
            var denom = x0 - 2 * x1 + x2;
            if (Math.Abs(denom) > 1e-9)
                shift = Math.Clamp(0.5 * (x0 - x2) / denom, -0.5, 0.5);
        }

        var period = bestTau + shift;
        if (period <= 0) return new Result(0, 0, rms, false);
        var frequency = sampleRate / period;
        if (frequency < minFrequency * 0.9 || frequency > maxFrequency * 1.1)
            return new Result(0, 0, rms, false);
        var confidence = Math.Clamp(1 - cmnd[bestTau], 0, 1);
        return new Result(frequency, confidence, rms, true);
    }
}
