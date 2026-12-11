using System.Diagnostics;

namespace LiteEmu;

public static class Exec
{
    public static async Task<string> RunAsync(string exe, string args, int timeoutMs = 60000)
    {
        try
        {
            var psi = new ProcessStartInfo(exe, args)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            using var p = Process.Start(psi);
            if (p == null) return "Could not start " + exe;
            var o = p.StandardOutput.ReadToEndAsync();
            var er = p.StandardError.ReadToEndAsync();
            using var cts = new CancellationTokenSource(timeoutMs);
            try { await p.WaitForExitAsync(cts.Token); }
            catch (OperationCanceledException)
            {
                try { p.Kill(true); } catch { }
                return "Timeout.";
            }
            await Task.WhenAny(Task.WhenAll(o, er), Task.Delay(3000));
            return ((o.IsCompletedSuccessfully ? o.Result : "") +
                    (er.IsCompletedSuccessfully ? er.Result : "")).Trim();
        }
        catch (Exception ex) { return "Error: " + ex.Message; }
    }
}
