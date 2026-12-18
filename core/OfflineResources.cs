using System.Diagnostics;
using System.Net;
using System.Security.Cryptography.X509Certificates;

namespace Rf4Hub;

internal record OfflineResource(string Tag, string OriginalSha256, string Name, long Bytes, string Sha256)
{
    internal bool Matches(ServerRelease release) => release.Tag == Tag && release.Sha256 == OriginalSha256;
}

public sealed partial class Vault
{
    private static readonly Lazy<OfflineResource?> OfflineCatalog = new(() =>
    {
        var file = Combine(Catalog, "servers", "offline.json");
        if (!File.Exists(file)) return null;
        Disk.NoLinks(file);
        var pin = Disk.Read<OfflineResource>(file);
        Require(pin.Name == $"RF4-Hub-Resources-{pin.Tag}.zip" && GetFileName(pin.Name) == pin.Name &&
            pin.Bytes is > 0 and <= 512L << 20 && pin.Sha256.Length == 64 && pin.Sha256.All(char.IsAsciiHexDigit),
            "服务发布信息无效，请重新检查版本。");
        return pin;
    });
    internal OfflineResource? ResourcePin { get; init; } = OfflineCatalog.Value;
    internal string CompatibilityBin { get; init; } = GetDirectoryName(UnifiedEntry.LauncherPath)!;

    private Package ImportResources(string zip, ServerRelease release, Work work)
    {
        // Only the reviewed, digest-pinned subset reaches this method. Keys never
        // come from the ZIP. Retries reuse this library's existing installation.
        var installed = State.Packages.FirstOrDefault(x => x.Kind == "server" && x.Version == release.Tag &&
            x.GameVersion == release.GameVersion && x.Source == "offline");
        if (installed != null) return installed;
        using var stage = new Stage(this);
        var source = Combine(stage.Path, "resources");
        Archives.Unpack(zip, source, work, serverPackage:true);
        var bin = Combine(source, "bin");
        foreach (var file in new[]{"launcher.exe", "join-config-key.exe"})
        {
            var input = Combine(CompatibilityBin, file);
            Disk.NoLinks(input);
            Require(File.Exists(input), "缺少 Hub 服务组件，请重新解压完整桌面包。");
            Disk.Transfer(input, Combine(bin, file), file, work);
        }
        InitializeResources(source, work);
        return Collect(source, stage, "server", release.Tag, "社区原版", release.GameVersion, "offline", work);
    }

    private static void InitializeResources(string source, Work work)
    {
        var certs = Combine(source, "certs");
        Directory.CreateDirectory(certs);
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=api.rf4game.ru", key, HashAlgorithmName.SHA256);
        var names = new SubjectAlternativeNameBuilder();
        foreach (var host in new[]{"api.rf4game.ru", "api.rf4game.com", "localhost"}) names.AddDnsName(host);
        names.AddIpAddress(IPAddress.Loopback);
        names.AddIpAddress(IPAddress.IPv6Loopback);
        request.CertificateExtensions.Add(names.Build());
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(new OidCollection { new("1.3.6.1.5.5.7.3.1") }, false));
        var now = DateTimeOffset.UtcNow;
        using var cert = request.CreateSelfSigned(now.AddMinutes(-5), now.AddYears(10));
        File.WriteAllText(Combine(certs, "server.key"), key.ExportECPrivateKeyPem());
        File.WriteAllText(Combine(certs, "server.crt"), cert.ExportCertificatePem());

        var start = new ProcessStartInfo(Combine(source, "bin", "join-config-key.exe"))
        {
            WorkingDirectory = source, UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true
        };
        start.ArgumentList.Add("-key");
        start.ArgumentList.Add(Combine(certs, "join-config.key"));
        work.Token.ThrowIfCancellationRequested();
        using var helper = Process.Start(start) ?? throw new HubError("服务包缺少联机配置公钥。");
        if (!helper.WaitForExit(15000))
        {
            helper.Kill();
            helper.WaitForExit();
            throw new HubError("服务包缺少联机配置公钥。");
        }
        var publicKey = helper.StandardOutput.ReadToEnd().Trim();
        Require(helper.ExitCode == 0 && UnifiedEntry.PublicKey(publicKey) && File.Exists(Combine(certs, "join-config.key")),
            "服务包缺少联机配置公钥。");
        Disk.Write(Combine(source, "bin", "join.json"), new {
            config_url = JoinEndpoint, config_key = publicKey, cert = "server.crt", region = "CN", account = "player"
        });

        static string Secret() => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
        var yaml = File.ReadAllText(Combine(source, "config.example.yaml"))
            .Replace("replace-with-shared-random-secret", Secret())
            .Replace("replace-with-long-random-secret", Secret())
            .Replace("replace-with-strong-password", "admin123");
        Require(!yaml.Contains("replace-with-"), "服务版本已变化，请重新检查。");
        File.WriteAllText(Combine(source, "config.yaml"), yaml);
    }
}
