using System.Globalization;

namespace RenoDXMfgUnlocker;

/// <summary>Localizes RenoDX analysis messages only. Keys, constraints, evidence and upstream quotations remain opaque data.</summary>
internal static class MfgUpstreamSettingsPresentation
{
    internal static string StatusKey(UpstreamSettingsAnalysis analysis,int reviewCount,bool approved=false) =>
        analysis.Status switch {
            UpstreamAnalysisStatus.Unsupported when analysis.DeclarationAnalysisComplete =>
                "The source declarations were parsed. Writing new settings requires a separately verified editor contract.",
            UpstreamAnalysisStatus.Unsupported when analysis.ParsedCount>0 => "Partial source analysis. Editing approval is unavailable.",
            UpstreamAnalysisStatus.Partial when !analysis.CanReview=>"Partial source analysis. Editing approval is unavailable.",
            UpstreamAnalysisStatus.Partial=>"Partial source analysis. Verified independent settings can be reviewed; unresolved settings remain read-only.",
            UpstreamAnalysisStatus.Unsupported=>"The upstream source format is unsupported.",
            UpstreamAnalysisStatus.Incomplete=>"Could not verify that source analysis is complete.",
            _ when approved=>"This release snapshot has already been approved.",
            _ when reviewCount==0=>"Source analysis complete. No settings require approval.",
            _=>"Source analysis complete. Review the settings before approval."
        };

    internal static string Summary(UpstreamSettingsAnalysis analysis,int reviewCount,UiLocalization language) =>
        language.Format(StatusKey(analysis,reviewCount),analysis.ParsedCount)+"\n"+language.Format(
            "Declarations: {0} \u00b7 Recognized: {1} \u00b7 Unsupported: {2} \u00b7 Eligible for approval: {3}",
            analysis.DeclarationCount,analysis.ParsedCount,analysis.DeclarationCount-analysis.ParsedCount,reviewCount);

    internal static int UniqueIniKeyCount(UpstreamSettingsAnalysis analysis) =>
        analysis.Findings.Select(f => f.Section + "\0" + f.Key).Distinct(StringComparer.OrdinalIgnoreCase).Count();

    internal static bool IsApproved(UpstreamSettingsAnalysis current,UpstreamSettingsAnalysis? approved) =>
        approved?.CanApplyCachedApproval == true && current.CanReview &&
        current.Snapshot.Tag==approved.Snapshot.Tag && current.Snapshot.Commit==approved.Snapshot.Commit &&
        current.Snapshot.Files.Count==approved.Snapshot.Files.Count &&
        current.Snapshot.Files.All(f=>approved.Snapshot.Files.TryGetValue(f.Key,out var value)&&f.Value==value);

    private static HashSet<string> ProtectedIds(MfgDynamicSettingsCatalog baseline,string version) =>
        new[]{false,true}.SelectMany(x=>{
            var service=new MfgUnlockSettingsService(x,baseline);
            return service.DefinitionsFor(version).Where(d => d.CatalogEntry?.Type != "ReadOnly")
                .Select(d=> service.ConfigFileName+"|"+service.SectionFor(d)+"|"+d.Key);
        }).ToHashSet(StringComparer.OrdinalIgnoreCase);

    internal static string Summary(UpstreamSettingsAnalysis analysis,MfgDynamicSettingsCatalog baseline,int eligible,bool approved,UiLocalization language)
    {
        var protectedIds=ProtectedIds(baseline,analysis.Snapshot.Tag);
        var declared=analysis.Findings.Where(f=>f.DeclaredMetadata is not null).ToArray();
        var protectedCount=declared.Count(f=>protectedIds.Contains(f.Id));
        var contextual=declared.Count(f=>f.IsContextual && !protectedIds.Contains(f.Id));
        var counts=language.Format("Parsed declarations: {0} | Protected editors: {1} | Available for approval: {2} | Contextual read-only: {3} | Unrecognized declarations: {4}",
            analysis.ParsedCount,protectedCount,approved?0:eligible,contextual,Math.Max(0,analysis.DeclarationCount-analysis.ParsedCount));
        var found = UniqueIniKeyCount(analysis);
        var other = Math.Max(0, declared.Length - protectedCount - contextual - eligible);
        return language.Format(StatusKey(analysis,eligible,approved),analysis.ParsedCount)+"\n"+counts
            +"\n"+language.Format("Found INI keys: {0} | Other read-only declarations: {1}", found, other)
            +(approved?"\n"+language.Format("Approved source editors: {0}",eligible):"");
    }

    internal static string Render(UpstreamSettingsAnalysis? analysis,MfgDynamicSettingsCatalog baseline,UpstreamSourceSnapshot? approved,
        IReadOnlyList<UpstreamSettingChange> changes,UiLocalization language,UpstreamSettingsAnalysis? approvedAnalysis=null)
    {
        if(analysis is null)return language.Lookup("No upstream source has been checked.");
        var review=MfgUpstreamApprovalReview.Compare(analysis,baseline,approved,approvedAnalysis).ToDictionary(i=>i.Finding.Id,i=>i.Kind,StringComparer.OrdinalIgnoreCase);
        var confirmed=IsApproved(analysis,approvedAnalysis);
        var protectedIds=ProtectedIds(baseline,analysis.Snapshot.Tag);
        string Finding(UpstreamSettingFinding f)
        {
            var hasEditor=protectedIds.Contains(f.Id);
            var state=hasEditor?(f.IsContextual||f.DeclaredMetadata is null ? "Read-only source finding; verified editor exists" : "Protected catalog editor")
                :review.TryGetValue(f.Id,out var kind)?confirmed?"Approved source editor":kind
                :"Read-only source finding";
            var result="["+f.Section+"] "+f.Key+" | "+language.Lookup(state);
            if((f.Definition??f.DeclaredMetadata) is {} d){
                var values=d.Type=="Integer"?d.Minimum?.ToString(CultureInfo.InvariantCulture)+" … "+d.Maximum?.ToString(CultureInfo.InvariantCulture)
                    :f.EnumChoices.Count>0?string.Join(" / ",f.EnumChoices.Select(c=>c.Value+" = "+c.Label))
                    :string.Join(" / ",d.Type=="Boolean"?new[]{"0","1"}:d.Values??[]);
                result+="\n"+language.Format("Default: {0} · Values: {1} · Confirmed release: {2}",d.Default,values,d.MinimumAddon);
            }
            result+="\n"+language.Lookup(f.Reason);
            if(f.TextDiagnostics.Count>0)result+="\n"+language.Lookup("Technical Details")+": "+string.Join(" · ",f.TextDiagnostics.Select(d=>d.Key+" = "+d.Value));
            if(!string.IsNullOrEmpty(f.Description))result+="\n"+language.Lookup("Upstream description (original language)")+": "+f.Description;
            return result+"\n"+MfgUpstreamSettingsAnalyzer.Evidence(analysis.Snapshot.Commit,f.Source,f.Line);
        }
        return analysis.Snapshot.Tag+" · "+analysis.Snapshot.Commit+"\n"+language.Lookup("Analysis results")+"\n"
            +Summary(analysis,baseline,review.Count,confirmed,language)+"\n\n"+string.Join("\n\n",analysis.Findings.Select(Finding))
            +(changes.Count==0?"":"\n\n"+language.Lookup("Changes from the previous source snapshot:")+"\n"+string.Join("\n",changes.Select(d=>d.Id+" · "+language.Lookup(d.Kind))))
            +(approved is null?"":"\n\n"+language.Lookup("Approved source snapshot:")+" "+approved.Tag+" · "+approved.Commit);
    }
}
