using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using Rf4Hub;
using static System.IO.Path;
using static Scenarios;

internal static class Handoff
{
    internal static int FreePort()
    {
        using var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        return ((IPEndPoint)probe.LocalEndpoint).Port;
    }

    // Isolated RF4 Hub probe: no server supervision, no game launch, no browser,
    // no hosts restoration and no login. Never use an existing panel.
    internal static async Task Check(Vault v, World w, string? supervisor = null)
    {
        var server = Combine(v.WorldPath(w.Id), "server");
        var exe = Combine(server, "bin", "launcher.exe");
        var endpoint = "127.0.0.1:" + FreePort();
        var info = supervisor != null ? UnifiedEntry.Supervisor(v.WorldPath(w.Id), supervisor, new()) : new ProcessStartInfo(exe)
        {
            WorkingDirectory = server,
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden
        };
        foreach (var key in info.Environment.Keys.Where(k => k.StartsWith("RF4_", StringComparison.OrdinalIgnoreCase)).ToArray())
            info.Environment.Remove(key);
        if (supervisor != null) UnifiedEntry.Apply(info, w, v.WorldPath(w.Id));
        foreach (var a in new[] { "-config", "config.yaml", "-no-autostart", "-no-browser", "-panel-addr", endpoint })
            info.ArgumentList.Add(a);
        using var p = Process.Start(info) ?? throw new Exception("RF4 Hub did not start");
        try
        {
            using var http = new HttpClient(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false });
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            for (int n = 0; !p.HasExited; n++)
            {
                await Task.Delay(250, timeout.Token);
                try
                {
                    using var doc = JsonDocument.Parse(await http.GetByteArrayAsync("http://" + endpoint + "/api/status", timeout.Token));
                    var game = doc.RootElement.GetProperty("game_path").GetString()!;
                    Expect(Guard.CI.Equals(GetFullPath(game), Configuration.GameExe(v.WorldPath(w.Id))), "RF4 Hub points at selected client " + w.Name);
                    Expect(doc.RootElement.GetProperty("game_region").GetString() == w.Setup.Region, "RF4 Hub region matches");
                    var view = await v.ReadController(w, int.Parse(endpoint.Split(':')[1]), timeout.Token);
                    Expect(view.PathMatches && view.RegionMatches, "native Hub status matches the selected client and region");
                    var runtime = v.Runtime();
                    Expect(runtime.WorldId == w.Id && runtime.Status == "launcher", "Hub recognized running launcher by folder");
                    Fails(() => v.Backup(w.Id, new()), "active launcher prevents save writes");
                    return;
                }
                catch (HttpRequestException) when (n < 40) { }
            }
            throw new Exception("RF4 Hub exited before reporting its target");
        }
        finally
        {
            // Only terminate this test's own disposable, unsupervised panel.
            if (!p.HasExited)
            {
                p.Kill();
                await p.WaitForExitAsync();
            }
        }
    }
}
