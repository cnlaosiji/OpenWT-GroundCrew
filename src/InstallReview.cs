// SPDX-License-Identifier: GPL-3.0-only
namespace Wop;

sealed partial class OpenWt
{
    internal object? InstallReview { get; private set; }

    // Presentation only. Group individual SDK warning rows, never split human-readable text.
    object? Review(JsonObject plan, string[] targets, string waitNote, string? resources)
    {
        if (plan["warnings"] is not JsonArray {Count:>0} messages) return null;
        var ids=targets.Select(t=>t.Split('|')[1]).Distinct(CI).ToArray();
        var names=ids.Select(id=>{
            var name=plan.Rows("mods").FirstOrDefault(m=>m.Str("id")==id).Str("name");
            if(string.IsNullOrWhiteSpace(name)) name=Queue.FirstOrDefault(m=>m.Str("id")==id).Str("name");
            return string.IsNullOrWhiteSpace(name)?id:name;
        }).ToArray();
        var affected=(plan["affected"] as JsonArray)?.Select(x=>x?.ToString()??"").Distinct(CI).ToArray()??[];
        var vehicles=affected.Count(x=>Regex.IsMatch(x,@"\A[a-z0-9_.]+\.vehicle\.[a-z0-9_]+\z"));
        var rows=messages.Select(m=>m?.ToString()??"").ToArray();
        var groups=new Dictionary<string,int>();
        var other=new List<string>();
        int degraded=0;
        foreach(var row in rows)
        {
            var match=Regex.Match(row,@"\A[\w.-]+ [\w./-]+ (?:model\.tex|model|icon|displayName) → [\w./-]+ \((missing_texture_pack|missing_ui_icon|missing_localization|missing_dynmodel_desc)\)( \[兼容模式已降级\])?\z",RegexOptions.NonBacktracking);
            if(!match.Success){other.Add(row);continue;}
            var category=match.Groups[1].Value;
            groups[category]=groups.GetValueOrDefault(category)+1;
            if(match.Groups[2].Success)degraded++;
        }
        var safety=(JsonObject)plan.DeepClone();
        safety.Remove("warnings");
        safety.Remove("added");
        safety.Remove("affected");
        if (safety["accounts"] is JsonObject accounts &&
            new[]{"affected","accounts","references","loadoutFiles"}.All(k=>accounts.Str(k)=="0")) safety.Remove("accounts");
        var safetyText=waitNote+Summary(safety);
        // Keep every warning with unknown semantics immediately visible.
        return new {names=names.Select(Reports.Clean),vehicles,groups,degraded,other=other.Select(Reports.Clean),total=rows.Length,safetyText=Reports.Clean(safetyText),resources=Reports.Clean(resources)};
    }
}
