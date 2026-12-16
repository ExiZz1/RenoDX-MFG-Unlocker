using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace RenoDXMfgUnlocker;

internal static partial class SettingsContractValidator
{
    internal const string PrelaunchEpoch="prelaunch-source-evidence-v2";
    internal static PrelaunchEligibilityEvidence PrelaunchEvidence(ReviewAnalysisSession session,SemanticAnalysis semantic,SettingsContractObservations storage,IndexedScalarAnalysis indexed,CancellationToken token)
    {
        if(semantic.InputIdentity!=session.InputIdentity||storage.InputIdentity!=session.InputIdentity)throw new InvalidOperationException("PrelaunchSourceIdentityMismatch");
        var boundaries=ConsumerBoundaries(session,storage);var results=new List<PrelaunchSettingEligibilityEvidence>();
        var texts=UpstreamPanelStrings.TryRead(session.Source,out _);
        bool VerifiedText(string expression,string? fallback){
            var normalized=string.Concat(expression.Where(c=>!char.IsWhiteSpace(c)));var match=Regex.Match(normalized,@"\A(?:[A-Za-z_][A-Za-z0-9_]*::)*Str::(?<key>k[A-Za-z0-9_]+)\z",RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(50));
            return match.Success?texts is not null&&texts.ContainsKey(match.Groups["key"].Value):!string.IsNullOrEmpty(fallback);
        }
        var requiredConsumers=boundaries.Where(b=>b.Id is "Consumer.TextLookup.ConfigurationEffects" or "Consumer.Wrapper.ConfigurationEffects"
            ||b.Id=="Consumer.Toggle.ConfigurationEffects"&&storage.Flows.Any(f=>f.Kind=="Boolean")
            ||b.Id=="Consumer.Segmented.ConfigurationEffects"&&storage.Flows.Any(f=>f.Kind=="Segmented")).ToArray();
        foreach(var s in semantic.Settings){
            token.ThrowIfCancellationRequested();session.Index.Budget.Check();var open=new List<string>();var properties=new List<string>();var refs=new List<SemanticSourceWitness>();
            var values=s.Choices.Select(c=>c.Value).ToImmutableArray();var type=values.Length>0?"Enum":s.Type;string? readerIdentity=null;
            if(!s.MetadataComplete||s.DeclarationEnd is null)open.Add("CompleteFixedDeclarationRequired");
            if(!VerifiedText(s.LabelExpression,s.Label)||!VerifiedText(s.DescriptionExpression,s.Description))open.Add("IndependentPresentationMetadataUnverified");
            if(s.File!="MFGAdaUnlock.ini"||!SafeScalarName(s.Section)||!SafeScalarName(s.Key))open.Add("FixedExistingWriterDestinationRequired");
            if(s.BuildConditions.Length>0)open.Add("DeclarationBuildContextUnknown");
            // Explicit exclusions are safety policy, not a recognizer whitelist or a claim about future versions.
            if(s.Section.StartsWith("DLSS5",StringComparison.OrdinalIgnoreCase))open.Add("DLSS5ContextualStartupAndCustomApplyContractNotClosed");
            if(s.Section.Equals("DLSS5",StringComparison.OrdinalIgnoreCase)&&s.Key is "Enabled" or "AllowUnsigned" or "RuntimePath"
                ||s.Section.Equals("DLSS5.Looks",StringComparison.OrdinalIgnoreCase))open.Add("SensitivePathOrCustomOperationExcluded");
            if(s.Section.StartsWith("XeFG.Learned",StringComparison.OrdinalIgnoreCase))open.Add("GeneratedStateExcluded");
            // A literal/default writer or migration for this exact row cannot be hidden by an
            // otherwise pure reader. Opaque dynamic/global startup effects remain a separate limit.
            foreach(var writer in semantic.Writers.Where(w=>w.File is null||string.Equals(w.File,s.File,StringComparison.OrdinalIgnoreCase))){
                if(writer.Assignments.Select(a=>a.Split('|')).Any(a=>a.Length>=3&&a[0].Equals(s.Section,StringComparison.OrdinalIgnoreCase)&&a[1].Equals(s.Key,StringComparison.OrdinalIgnoreCase))){
                    open.Add("CompetingSourceWriterOrMigrationRequiresApplicabilityReview");refs.Add(session.Region(writer.Source,writer.Source,"CompetingConfigurationWriter"));
                }
            }
            var entry=new MfgCatalogEntry(s.File??"Unknown",s.Section,s.Key,type,s.Default??"","1.0.0",null,"Advanced","Read-only shape check; no catalog authority","",true,values.Length>0?values.ToArray():null,s.Minimum,s.Maximum);
            if(s.Default is null||MfgDynamicSettingsCatalog.Canonical(entry,s.Default)!=s.Default||values.Any(v=>MfgDynamicSettingsCatalog.Canonical(entry,v)!=v))open.Add("ExistingTypedWriterDomainMismatch");
            foreach(var dep in new[]{"Storage.Layout","Storage.Directory","Storage.Current","Storage.State","Storage.Save","Storage.Store"}){
                var proof=storage.Mechanism(dep);if(!proof.Complete)open.Add("NeedsStorageEvidence:"+dep);refs.AddRange(proof.References);
            }
            var localFlow=storage.Mechanism("Presentation.ValueFlow");if(!localFlow.Complete)open.Add("PotentialAutomaticDrawOptionEffectNotClosed");refs.AddRange(localFlow.References);
            foreach(var boundary in requiredConsumers){if(!boundary.Complete)open.Add("PotentialInterveningUIConfigurationEffect:"+boundary.Id);refs.AddRange(boundary.References);}
            if(s.DeclarationEnd is {} end&&s.Sources.Length>0)refs.Add(session.Region(s.Sources[0],end,"PrelaunchDeclaration"));
            var readers=semantic.Readers.Where(r=>r.File==s.File&&r.Section==s.Section&&r.Key==s.Key).ToArray();
            var tableReads = indexed.Reads.Where(r => r.File == s.File && r.Section == s.Section && r.Key == s.Key &&
                s.Sources.Contains(r.Declaration)).ToArray();
            if (readers.Length == 0 && tableReads.Length == 0) open.Add("IndependentApplicationReaderNotResolved");
            if (tableReads.Length > 0)
            {
                foreach (var read in tableReads)
                {
                    properties.Add($"IndexedReader={read.Reader};Index={read.Enumerator};Ordinal={read.Ordinal}");
                    refs.Add(session.Region(read.Consumer, read.Consumer, "IndexedOptionReader"));
                }
                open.Add("IndexedConsumerFirstUseAndCacheOrderUnverified");
            }
            var identities=new List<string>();
            foreach(var reader in readers){
                try{var proof=FixedReader(session,storage,reader,s);identities.Add(proof.Identity);refs.Add(proof.Reference);properties.Add(proof.Property);if(proof.ProcessLatched)open.Add("ProcessLatchedReaderRequiresSeparateStartupApplicabilityContract");}
                catch(Open ex){open.Add(ex.Message);}
            }
            if(identities.Count>0)readerIdentity=EvidencePolicy.Id(JsonSerializer.SerializeToUtf8Bytes(identities.Order(StringComparer.Ordinal)));
            properties.Add("UIBoundary=ExternalWriterDoesNotInvokeUpstreamCpp;NativeReaderClosureDoesNotCallDrawOptionOrUIHelpers");
            properties.Add("ApplicationScope=FirstNormalReadInNextProcess;NoInterveningConfigMutation;NoClaimOfFullStartupRuntimeOrFrameGeneration");
            properties.Add("WriterAudit=NoConflictingResolvedLiteralWriter;OpaqueDynamicGlobalStartupEffectsNotUniversallyProven");
            properties.Add("Prerequisites=ClosedGameAndFreshTarget;ConditionalFeatureUseAndBinaryBuildRemainSeparate");
            var state=open.Count==0?SettingsProofState.ProvenUnderAssumptions:SettingsProofState.Incomplete;
            if(refs.Distinct().Count()>256)open.Add("PrelaunchReferenceBudget");state=open.Count==0?SettingsProofState.ProvenUnderAssumptions:SettingsProofState.Incomplete;
            // The configuration property is stable when new presentation branches independently
            // re-prove noninterference. Snapshot identity/references retain the freshly checked closure;
            // descriptor equality alone is never an applicability receipt or an approval replay.
            var identity=state==SettingsProofState.ProvenUnderAssumptions?EvidencePolicy.Id(JsonSerializer.SerializeToUtf8Bytes(new{PrelaunchEpoch,s.File,s.Section,s.Key,Type=type,s.Default,s.Minimum,s.Maximum,Values=values,Reader=readerIdentity,Storage=storage.Mechanism("Storage.Store").SemanticIdentity,ConsumerNoninterference="FreshlyProvenWithinBoundedRoute",Scope=properties.Order(StringComparer.Ordinal)})):null;
            results.Add(new(session.InputIdentity,s.File??"Unknown",s.Section,s.Key,type,s.Default,values,s.Minimum,s.Maximum,s.Identity,identity,state,properties.Distinct().ToImmutableArray(),open.Distinct().ToImmutableArray(),refs.Distinct().Take(256).ToImmutableArray()));
        }
        return new(PrelaunchEpoch,session.InputIdentity,boundaries,results.ToImmutableArray(),session.ParseCount);
    }
    private static bool SafeScalarName(string text)=>Regex.IsMatch(text,@"\A[A-Za-z][A-Za-z0-9_.]{0,79}\z",RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(50));
    private sealed record FixedReaderProof(string Identity,string Property,SemanticSourceWitness Reference,bool ProcessLatched);
    private static FixedReaderProof FixedReader(ReviewAnalysisSession session,SettingsContractObservations storage,SemanticReader reader,SemanticSetting setting)
    {
        var call=session.Index.Calls.SingleOrDefault(c=>c.Source==reader.Source)??throw new Open("ReaderCallBindingUnknown");
        var f=call.Owner??throw new Open("ReaderOwnerUnknown");
        if(reader.BuildConditions.Length>0||f.Header.Concat(f.Body).Any(t=>t.Conditions.Length>0||t.Text.StartsWith('#')))throw new Open("ReaderBuildContextUnknown");
        if(f.Body.Length>300||f.Header.Concat(f.Body).Any(t=>session.Index.Macros.ContainsKey(t.Text)||session.Index.ObjectMacros.Contains(t.Text)))throw new Open("ReaderEffectsOutsideFiniteSubset");
        if(session.Diagnostics[f.Source.File].Any(d=>d.Source.Line>=f.Header[0].Source.Line&&d.Source.Line<=(f.End?.Line??f.Source.Line)))throw new Open("ReaderRegionParseDiagnostic");
        if(reader.Default!=setting.Default||reader.Unresolved.Length>0)throw new Open("ReaderDefaultOrFileBindingIncomplete");
        if(setting.Choices.Length!=2||!setting.Choices.Select(c=>c.Value).Order(StringComparer.Ordinal).SequenceEqual(new[]{"0","1"}))throw new Open("ReaderValueMappingOutsideBooleanNativeSubset");
        var h=new Cursor(f.Header);h.Take("inline? bool $fn ( )");h.End();var b=new Cursor(f.Body);var latched=b.TryTake("static const bool $saved =");
        var localFile=b.TryTake("const auto $ini = $ns :: $dir ( ) / $L_file ;");
        if(!latched)b.Take("return");
        if(localFile)b.Take("GetPrivateProfileIntW ( $L_section , $L_key , $N_fallback , $ini . c_str ( ) )");
        else b.Take("GetPrivateProfileIntW ( $L_section , $L_key , $N_fallback , ( $ns :: $dir ( ) / $L_file ) . c_str ( ) )");
        var notZero=b.TryTake("!= 0 ;");if(!notZero)b.Take("== 0 ;");if(latched)b.Take("return $saved ;");b.End();
        if(b["L_section"]!=setting.Section||b["L_key"]!=setting.Key||b["N_fallback"]!=setting.Default||b["L_file"]!=storage.Mechanism("Storage.Current").Properties["File"])throw new Open("ReaderArgumentOrDestinationMismatch");
        // Resolve the actual directory helper; identical spelling alone never proves its binding.
        var parts=f.Scope.Split("::",StringSplitOptions.RemoveEmptyEntries);CppBlock? directory=null;
        for(var n=parts.Length;n>=0;n--){var prefix=string.Join("::",parts.Take(n));var names=session.Symbols[(prefix.Length==0?"":prefix+"::")+b["ns"]+"::"+b["dir"]].ToArray();if(names.Length>1)throw new Open("ReaderDirectoryAmbiguous");if(names.Length==1){directory=names[0];break;}}
        var known=storage.Mechanism("Storage.Directory").References.FirstOrDefault(r=>r.Role=="FunctionDefinition");
        if(directory is null||known is null||directory.Header[0].Source!=known.Start)throw new Open("ReaderDirectoryNotBoundToVerifiedRoot");
        if(session.Functions.Any(fun=>fun.Name=="GetPrivateProfileIntW"))throw new Open("ShadowedNativeProfileReader");
        var properties=new{Kind="PureNativeFixedBooleanReader",Comparison=notZero?"!=0":"==0",Lifecycle=latched?"FunctionLocalStaticFirstReadPerProcess":"ReadOnEachInvocation",setting.File,setting.Section,setting.Key,setting.Default};
        return new(EvidencePolicy.Id(JsonSerializer.SerializeToUtf8Bytes(properties)),JsonSerializer.Serialize(properties),session.Function(f),latched);
    }
}
