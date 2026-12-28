namespace Wop;

// Build presentation-only tags. A mission can use a built-in level without adding a map.
static class ModTags
{
    static readonly string[] Order = ["载具", "修复补丁", "地图", "任务", "玩法", "武器", "规则", "界面", "声音", "涂装", "原生扩展", "其他"];
    static string? Topic(string value) => value.ToLowerInvariant() switch
    {
        "vehicle" or "vehicles" or "载具" => "载具",
        "patch" or "fix" or "hotfix" or "bugfix" or "修复" or "补丁" or "修复补丁" => "修复补丁",
        "level" or "map" or "maps" or "地图" => "地图",
        "mission" or "missions" or "quest" or "任务" => "任务",
        "mode" or "gamemode" or "玩法" or "模式" => "玩法",
        "weapon" or "mount" or "武器" => "武器",
        "ai" or "mechanics" or "rule" or "rules" or "规则" => "规则",
        "hud" or "ui" or "界面" => "界面",
        "sound" or "audio" or "声音" or "音效" => "声音",
        "skin" or "skins" or "涂装" => "涂装",
        "native" or "原生" or "原生扩展" => "原生扩展",
        _ => null
    };
    internal static string[] Classify(JsonNode? doc, JsonNode? row = null)
    {
        var tags = new HashSet<string>();
        void Add(string token)
        {
            if (Topic(token.Trim()) is string topic) tags.Add(topic);
        }
        void Resource(string type)
        {
            var parts = type.Split('.');
            if (parts.Length > 0) Add(parts[0] == "core" && parts.Length > 1 ? parts[1] : parts[0]);
        }
        if (doc is JsonObject obj)
        {
            Add(obj.Str("category"));
            if (obj["tags"] is JsonArray extra) foreach (var tag in extra) Add(tag?.ToString() ?? "");
            foreach (var field in new[] { "vehicles", "missions", "maps", "mechanics", "ui", "skins", "sound" })
                if (obj[field] != null) Add(field);
            if (obj["weaponMountSpec"] != null) Add("weapon");
            if (obj["aiDoctrine"] != null) Add("ai");
            foreach (var resource in obj.Rows("provides")) Resource(resource.Str("type"));
            if (obj["patches"] is JsonArray { Count: > 0 })
            {
                Add("patch");
                foreach (var patch in obj.Rows("patches")) Resource(patch.Str("target"));
            }
        }
        var fallback = row.Str("category");
        if (fallback == "原生" || row.Str("scope") == "review") Add("native");
        if (int.TryParse(row.Str("vehicleCount"), out int n) && n > 0) Add("vehicle");
        if (row?["provided"] is JsonArray names)
            foreach (var item in names)
            {
                var name = item?.ToString() ?? "";
                var prefix = row.Str("id") + ".";
                if (name.StartsWith(prefix, StringComparison.Ordinal)) Resource(name[prefix.Length..]);
            }
        if (tags.Count == 0 || tags.SetEquals(["原生扩展"]))
        {
            var id = doc.Str("id") + " " + row.Str("id");
            foreach (string word in id.Split(['.', ' ', '_', '-'], StringSplitOptions.RemoveEmptyEntries)) Add(word);
            var title = doc.Str("name") + " " + row.Str("name");
            foreach (string word in new[] { "修复", "补丁", "任务", "地图", "涂装", "音效", "界面" })
                if (title.Contains(word)) Add(word);
        }
        if (tags.Count == 0 || fallback is "补丁" or "载具" or "武器") Add(fallback);
        if (tags.Count == 0) tags.Add("其他");
        return Order.Where(tags.Contains).ToArray();
    }
}
