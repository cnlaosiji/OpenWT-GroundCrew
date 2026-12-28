using Wop;
using System.Text;
using System.Text.Json;

try
{
    if (args is not [var key, var json, var sig, var asset, var channel, var current])
        throw new ArgumentException("GroundCrewVerify key.pem manifest.json manifest.json.sig asset.exe stable|beta currentVersion");
    var entry = CrewRelease.Verify(Encoding.UTF8.GetString(CrewRelease.Bounded(key, 4096)),
        CrewRelease.Bounded(json, CrewRelease.MaxJson), CrewRelease.Bounded(sig, 90), channel, current);
    using var file = File.OpenRead(asset);
    entry.VerifyAsset(file, current);
    entry.VerifyProduct(asset);
    Console.WriteLine(JsonSerializer.Serialize(new { ok = true, entry.Channel, entry.Version, entry.Size, entry.Sha256 }));
    return 0;
}
catch (Exception ex) { Console.Error.WriteLine(JsonSerializer.Serialize(new { ok = false, error = ex.Message })); return 1; }
