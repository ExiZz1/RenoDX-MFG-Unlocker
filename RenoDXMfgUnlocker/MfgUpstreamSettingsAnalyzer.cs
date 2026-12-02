using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace RenoDXMfgUnlocker;

internal sealed record UpstreamSourceSnapshot(string Tag, string Commit, Dictionary<string,string> Files, int ApprovalContract = 0, UpstreamSettingChange[]? ReviewHistory = null);
internal sealed record UpstreamSettingFinding(string File, string Section, string Key, string Label, string Description,
    string Source, int Line, MfgCatalogEntry? Definition, string Reason)
{
    internal bool IsContextual { get; init; }
    public IReadOnlyList<MfgUnlockSettingChoice> EnumChoices { get; init; } = [];
    public MfgCatalogEntry? DeclaredMetadata { get; init; }
    public IReadOnlyDictionary<string,string> TextDiagnostics { get; init; } = new Dictionary<string,string>();
    internal string Id => File+"|"+Section+"|"+Key;
}
internal enum UpstreamAnalysisStatus { Complete, Partial, Unsupported, Incomplete }
internal sealed record UpstreamSettingsAnalysis(UpstreamSourceSnapshot Snapshot, IReadOnlyList<UpstreamSettingFinding> Findings, bool SchemaRecognized)
{
    internal UpstreamAnalysisStatus Status { get; init; }
    internal int DeclarationCount { get; init; }
    internal int ParsedCount { get; init; }
    internal bool DeclarationAnalysisComplete { get; init; }
    internal bool UsesLocalizedContract { get; init; }
    internal bool CanReview => SchemaRecognized && Status is UpstreamAnalysisStatus.Complete or UpstreamAnalysisStatus.Partial;
    internal bool CanApplyCachedApproval => CanReview && (!UsesLocalizedContract
        || Snapshot.ApprovalContract == MfgUpstreamSettingsAnalyzer.LocalizedApprovalContract
        || Snapshot.ApprovalContract == 1 && Status == UpstreamAnalysisStatus.Complete);
    internal bool CanRequestApproval(int reviewCount) => CanReview && reviewCount > 0;
    internal IReadOnlyList<UpstreamSettingFinding> Editable => CanReview ? Findings.Where(f=>f.Definition is not null).ToArray() : [];
}
internal sealed record UpstreamSettingChange(string Id,string Kind);

/// <summary>Finite C++ declaration grammar, not a C++ evaluator. Only the reviewed standalone Option editor grants metadata.
/// Unrecognized code, readers and derived/runtime conditions never grant writing authority.</summary>
internal static class MfgUpstreamSettingsAnalyzer
{
    internal const string Prefix="src/addons/mfgunlock/";
    internal const string OptionPath=Prefix+"advanced_settings.hpp";
    private sealed record Token(string Text,int Line);
    private sealed record ArrayDeclaration(string Kind,string Name,Token[] Body,int Start,int End,bool Scalar);
    private static readonly Regex Identifier=new(@"\A[A-Za-z][A-Za-z0-9_]*\z",RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(100));
    internal const int MaximumSourceFiles = 384;
    // Existing complete v1 approvals remain valid; partial per-entry review requires new consent.
    internal const int LocalizedApprovalContract = 2;
    internal static void ValidateSnapshot(UpstreamSourceSnapshot s)
    {
        if(!Regex.IsMatch(s.Commit??"",@"\A[a-f0-9]{40}\z")||!Regex.IsMatch(s.Tag??"",@"\A[0-9]+\.[0-9]+\.[0-9]+\z")
            ||!MfgSettingsCapabilityCatalog.TryStableVersion(s.Tag,out _)||s.Files is null||s.Files.Count is <1 or >MaximumSourceFiles||s.ApprovalContract is <0 or >LocalizedApprovalContract||s.ReviewHistory is {Length:>512})throw new InvalidDataException("Invalid upstream source snapshot.");
        long total=0;
        foreach(var (path,text) in s.Files){
            if(!SafeSourcePath(path)||text is null||Encoding.UTF8.GetByteCount(text)>512*1024||(total+=Encoding.UTF8.GetByteCount(text))>6*1024*1024)
                throw new InvalidDataException("Upstream source limits exceeded.");
        }
    }
    internal static bool SafeSourcePath(string path)=>path.StartsWith(Prefix,StringComparison.Ordinal)&&path.Length<=240&&!path.Contains("..")&&!path.Contains('\\')
        &&(Regex.IsMatch(path,@"\A[A-Za-z0-9_./-]+\.(?:hpp|cpp|inl|h)\z",RegexOptions.CultureInvariant)
            ||path is Prefix+"xemfg/dependency_catalog.json" or Prefix+"xemfg/streamline_catalog.json");
    internal static UpstreamSettingsAnalysis Analyze(UpstreamSourceSnapshot snapshot,CancellationToken cancellationToken=default)
    {
        var started=System.Diagnostics.Stopwatch.GetTimestamp();
        void Budget(){cancellationToken.ThrowIfCancellationRequested();if(System.Diagnostics.Stopwatch.GetElapsedTime(started)>TimeSpan.FromSeconds(3))throw new TimeoutException("Upstream analysis limits exceeded.");}
        Budget();
        ValidateSnapshot(snapshot);
        var findings = new List<UpstreamSettingFinding>();
        var inspected = snapshot.Files.TryGetValue(OptionPath, out var source)
            ? ReadDeclarations(snapshot, source, findings, Budget)
            : (UpstreamAnalysisStatus.Unsupported, 0, 0, false, false, false);
        // Literal readers are discoveries only: path, nonliteral defaults, ranges and dependencies cannot be guessed.
        foreach(var (path,text) in snapshot.Files){
            Budget();
            foreach(Match m in Regex.Matches(text,@"GetPrivateProfile(?:Int|String)W\s*\(\s*L""(?<s>[A-Za-z][A-Za-z0-9_.]*)""\s*,\s*L""(?<k>[A-Za-z][A-Za-z0-9_.]*)""",RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(150))){
                Budget();
                var section=m.Groups["s"].Value;var key=m.Groups["k"].Value;
                if(findings.Any(f=>f.Section==section&&f.Key==key))continue;
                if(findings.Count>=512)throw new InvalidDataException("Too many discovered upstream readers.");
                findings.Add(new("Unresolved",section,key,key,"",path,1+text[..m.Index].Count(c=>c=='\n'),null,
                    section.StartsWith("XeFG.Learned",StringComparison.OrdinalIgnoreCase)?"Learned/internal state; never editable.":"Literal reader only; file/type/range/dependencies require review."));
            }
            if(Regex.IsMatch(text,@"kConfigSection\s*=\s*""RenoDX\.MFGUnlock""",RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(100))){
                foreach(Match m in Regex.Matches(text,@"reshade::get_config_value\s*\(\s*nullptr\s*,\s*kConfigSection\s*,\s*""(?<k>[A-Za-z][A-Za-z0-9_.]*)""",RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(150))){
                    Budget();
                    var key=m.Groups["k"].Value;if(findings.Any(f=>f.File=="ReShade.ini"&&f.Key==key))continue;
                    if(findings.Count>=512)throw new InvalidDataException("Too many discovered upstream readers.");
                    findings.Add(new("ReShade.ini","RenoDX.MFGUnlock",key,key,"",path,1+text[..m.Index].Count(c=>c=='\n'),null,"ReShade reader only; defaults/type/dependencies require review. No write authority."));
                }
            }
        }
        return new(snapshot,findings,inspected.Item4) {
            Status=inspected.Item1, DeclarationCount=inspected.Item2, ParsedCount=inspected.Item3, UsesLocalizedContract=inspected.Item5,
            DeclarationAnalysisComplete=inspected.Item6
        };
    }
    private const string UnknownRow = "Unsupported declaration; no write authority.";
    private const string Contextual = "Contextual upstream control; runtime conditions require separate review.";
    private const string Standalone = "Standalone upstream editor; no INI prerequisite declared. Runtime applicability is not inferred.";
    private const string Unreviewed = "Source editor framework changed or setting is internal; read-only.";
    private const string MissingText = "Upstream text identifier could not be verified; no write authority.";

    private static (UpstreamAnalysisStatus, int, int, bool, bool, bool) ReadDeclarations(
        UpstreamSourceSnapshot snapshot, string source, List<UpstreamSettingFinding> findings, Action budget)
    {
        var declared = 0;
        var parsed = 0;
        var recognized = false;
        var localized = false;
        var incomplete = false;
        var isolatedTextFailure = false;
        try {
            var tokens = Lex(source);
            var declarations = Arrays(tokens);
            var framework = Framework(tokens,declarations);
            localized = framework == ReviewedFramework("upstream-localized-option-contract.hpp");
            recognized = localized || framework == ReviewedFramework("upstream-option-contract.hpp");
            var texts = UpstreamPanelStrings.TryRead(snapshot.Files,out var invalidTexts);
            var choices = new Dictionary<string,MfgUnlockSettingChoice[]>(StringComparer.Ordinal);
            var invalidChoices = new Dictionary<string,Dictionary<string,string>>(StringComparer.Ordinal);
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var declaration in declarations.Where(d=>d.Kind=="Choice")) {
                budget();
                if(!names.Add(declaration.Name)) throw Invalid();
                var values = new List<MfgUnlockSettingChoice>();
                var textErrors = new Dictionary<string,string>(StringComparer.Ordinal);
                foreach (var row in Rows(declaration)) {
                    var r = new Reader(row);
                    r.Take("{");
                    var choiceLabel = r.Display(texts);
                    if (choiceLabel is null && r.LastTextId is {} textId && invalidTexts.TryGetValue(textId,out var diagnostic))textErrors[textId]=diagnostic;
                    else if (choiceLabel is null || !ValidText(choiceLabel,120)) incomplete = true;
                    r.Take(",");
                    var value = r.Literal(true);
                    values.Add(new(value,choiceLabel??value) { IsOriginal=true });
                    r.Take("}");
                    if(!r.Done)throw Invalid();
                }
                if(values.Count is <1 or >32 || values.Any(v=>!ValidChoice(v.Value))
                    || values.Select(v=>v.Value).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=values.Count) throw Invalid();
                choices.Add(declaration.Name,values.ToArray());
                if(textErrors.Count>0)invalidChoices.Add(declaration.Name,textErrors);
            }
            foreach (var declaration in declarations.Where(d=>d.Kind=="Option")) {
                budget();
                if(!names.Add(declaration.Name)) throw Invalid();
                foreach (var row in Rows(declaration)) {
                    budget();
                    if (++declared > 128) throw Invalid();
                    var section = "?";
                    var key = "?";
                    var label = "";
                    var help = "";
                    var line = row[0].Line;
                    try {
                        var r = new Reader(row);
                        r.Take("{"); section=r.Literal(true); r.Take(","); key=r.Literal(true); r.Take(",");
                        if (!IniName(section) || !IniName(key)) throw Invalid();
                        var textErrors=new Dictionary<string,string>(StringComparer.Ordinal);
                        void TextError(string? id){if(id is not null&&invalidTexts.TryGetValue(id,out var diagnostic))textErrors[id]=diagnostic;}
                        var display=r.Display(texts);var labelTextId=r.LastTextId;TextError(labelTextId);r.Take(",");var description=r.Display(texts);var descriptionTextId=r.LastTextId;TextError(descriptionTextId);r.Take(",");
                        label=display??key; help=description??"";
                        var fallback=r.Literal(true); r.Take(",");
                        var mode=r.Next(); r.Take("(");
                        string type; string[]? values=null; decimal? low=null,high=null;
                        MfgUnlockSettingChoice[] enumChoices=[];
                        if(mode=="MFGUNLOCK_CHOICES") {
                            var choiceName=r.Next();if(!choices.TryGetValue(choiceName,out var items))throw Invalid();
                            if(invalidChoices.TryGetValue(choiceName,out var errors))foreach(var error in errors)textErrors[error.Key]=error.Value;
                            values=items.Select(i=>i.Value).ToArray();
                            type=values.SequenceEqual(new[]{"0","1"})?"Boolean":"Enum";
                            if(type=="Boolean")values=null;
                            else enumChoices=items;
                        } else if(mode=="MFGUNLOCK_NUMBER") {
                            type="Integer"; low=r.Integer(); r.Take(","); high=r.Integer();
                        } else throw Invalid();
                        r.Take(")"); r.Take("}"); if(!r.Done)throw Invalid();
                        var v=Version.Parse(snapshot.Tag);
                        var entry=new MfgCatalogEntry("MFGAdaUnlock.ini",section,key,type,fallback,snapshot.Tag,
                            new Version(v.Major,v.Minor,v.Build,1).ToString(),"Advanced",help,Evidence(snapshot.Commit,OptionPath,line),true,
                            Values:values,Minimum:low,Maximum:high,Requires:[]);
                        if(low>high||low < -1000000000||high>1000000000||MfgDynamicSettingsCatalog.Canonical(entry,fallback) is null)throw Invalid();
                        if (textErrors.Count>0 || display is null || description is null || !ValidText(label,120) || !ValidText(help,2000)) {
                            findings.Add(new("MFGAdaUnlock.ini",section,key,label,help,OptionPath,line,null,MissingText){TextDiagnostics=textErrors});
                            if(textErrors.Count>0 && (display is not null&&ValidText(label,120)||textErrors.ContainsKey(labelTextId??"")) && (description is not null&&ValidText(help,2000)||textErrors.ContainsKey(descriptionTextId??"")))isolatedTextFailure=true;
                            else incomplete=true;
                            continue;
                        }
                        parsed++;
                        // Scalar controls and arrays outside the reviewed 1.10 standalone pages may have
                        // routing conditions or custom setters in a different translation unit.
                        var contextual = declaration.Scalar || localized &&
                            (!StandalonePage(declaration.Name) || RequiresRuntimeReview(section,key));
                        var eligible = recognized && !contextual && !section.StartsWith("XeFG.Learned",StringComparison.OrdinalIgnoreCase);
                        findings.Add(new("MFGAdaUnlock.ini",section,key,label,help,OptionPath,line,eligible?entry:null,
                            eligible?Standalone:contextual?Contextual:Unreviewed) {DeclaredMetadata=entry,EnumChoices=enumChoices,IsContextual=contextual});
                    } catch(Exception ex) when (ParseFailure(ex)) {
                        incomplete=true;
                        findings.Add(new("MFGAdaUnlock.ini",section,key,label,help,OptionPath,line,null,UnknownRow));
                    }
                }
            }
            var repeated=findings.Where(f=>f.Key!="?").GroupBy(f=>f.File+"|"+f.Key,StringComparer.OrdinalIgnoreCase).Where(g=>g.Count()>1).ToArray();
            if(repeated.Length!=0)incomplete=true;
        } catch(Exception ex) when (ParseFailure(ex)) {
            findings.Add(new("?","?","?","", "",OptionPath,1,null,UnknownRow));
            return (UpstreamAnalysisStatus.Incomplete,declared,parsed, false,localized,false);
        }
        var status = !recognized || parsed==0 ? UpstreamAnalysisStatus.Unsupported
            : incomplete || isolatedTextFailure ? UpstreamAnalysisStatus.Partial : UpstreamAnalysisStatus.Complete;
        return (status,declared,parsed,recognized&&!incomplete&&parsed>0,localized,
            !incomplete&&!isolatedTextFailure&&parsed>0&&parsed==declared);
    }

    private static bool ParseFailure(Exception ex) => ex is InvalidDataException or FormatException or OverflowException or ArgumentException or JsonException;
    private static bool ValidText(string text,int max) => text.Length>=1&&text.Length<=max&&!text.Any(char.IsControl);
    private static bool ValidChoice(string value) => Regex.IsMatch(value,@"\A[^\p{Cc};#=\[\]\\/]{1,128}\z");
    private static bool IniName(string value) => Regex.IsMatch(value,@"\A[A-Za-z][A-Za-z0-9_.]{0,79}\z");
    // Verified runtime gates live outside the Option editor. Keep these descriptors
    // discoverable without treating the standalone panel metadata as the whole contract.
    private static readonly HashSet<string> RouteSpecificDlssgKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "HostVulkan", "XmxUiComposition", "PreAdaRequirementsAnswer", "AddFrameGeneration",
        "XmxVulkan", "XmxSaveVram", "XmxVulkanPacing", "HudFix", "XmxHudDebug",
        "ForceFrameGeneration", "HostStreamline"
    };
    private static bool RequiresRuntimeReview(string section,string key) =>
        section.Equals("DLSSG",StringComparison.OrdinalIgnoreCase) && RouteSpecificDlssgKeys.Contains(key);
    private static bool StandalonePage(string name) => name is "kXeMfg" or "kVulkan" or "kDiagnostics" or "kDlssG";

    private static string ReviewedFramework(string resource)
    {
        using var stream = typeof(MfgUpstreamSettingsAnalyzer).Assembly.GetManifestResourceStream("RenoDXMfgUnlocker.SettingsCatalog."+resource)!;
        using var reader = new StreamReader(stream,Encoding.UTF8);
        var tokens = Lex(reader.ReadToEnd());
        return Framework(tokens,Arrays(tokens));
    }

    private static IEnumerable<Token[]> Rows(ArrayDeclaration declaration)
    {
        var tokens = declaration.Body;
        if(tokens.Any(t=>t.Text=="#"))throw Invalid(); // Never remove preprocessor directives with descriptor data.
        if(declaration.Scalar){yield return tokens;yield break;}
        for(int i=0;i<tokens.Length;) {
            var start=i;
            if(tokens[i++].Text!="{")throw Invalid();
            var depth=1;
            while(i<tokens.Length&&depth!=0) {
                if(tokens[i].Text=="{")depth++;
                if(tokens[i].Text=="}")depth--;
                i++;
            }
            if(depth!=0)throw Invalid();
            yield return tokens[start..i];
            if(i<tokens.Length&&tokens[i++].Text!=",")throw Invalid();
        }
    }

    internal static string Evidence(string commit,string path,int line)=>"https://github.com/mavismmg/MFGAdaUnlock-RenoDx/blob/"+commit+"/"+path+"#L"+line;
    internal static string CompareKnown(UpstreamSettingFinding f,MfgDynamicSettingsCatalog baseline,string version)
    {
        if(f.File is not ("ReShade.ini" or "MFGAdaUnlock.ini"))return "Reader only; origin/semantics unresolved";
        var service=new MfgUnlockSettingsService(f.File=="MFGAdaUnlock.ini",baseline);
        var old=service.DefinitionsFor(version).FirstOrDefault(d=>d.Key.Equals(f.Key,StringComparison.OrdinalIgnoreCase));
        if(old is null)return f.Definition is null?"Read-only":"New declaration candidate";
        if(f.Definition is not {} e)return "Existing definition retained; source metadata unresolved";
        var values=e.Type=="Boolean"?new[]{"0","1"}:e.Values??[];
        var same=service.SectionFor(old)==e.Section&&old.DefaultValue==e.Default&&old.Choices.Select(c=>c.Value).SequenceEqual(values)
            &&(old.CatalogEntry is not {} previous||previous.Type==e.Type&&previous.Minimum==e.Minimum&&previous.Maximum==e.Maximum);
        return same?"Existing definition retained":"Metadata conflict; existing definition retained; manual review required";
    }
    internal static IReadOnlyList<UpstreamSettingChange> Compare(UpstreamSettingsAnalysis before,UpstreamSettingsAnalysis after)
    {
        var result=new List<UpstreamSettingChange>();
        var a=before.Findings.Where(f=>f.Key!="?").GroupBy(f=>f.Id,StringComparer.OrdinalIgnoreCase).ToDictionary(g=>g.Key,g=>g.First(),StringComparer.OrdinalIgnoreCase);
        var b=after.Findings.Where(f=>f.Key!="?").GroupBy(f=>f.Id,StringComparer.OrdinalIgnoreCase).ToDictionary(g=>g.Key,g=>g.First(),StringComparer.OrdinalIgnoreCase);
        var paired=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var old in a.Values.Where(f=>f.File=="Unresolved")){
            var resolved=b.Values.Where(f=>f.File!="Unresolved"&&f.Section==old.Section&&f.Key==old.Key&&!a.ContainsKey(f.Id)).ToArray();
            if(resolved.Length==1){paired.Add(old.Id);paired.Add(resolved[0].Id);result.Add(new(resolved[0].Id,"Declaration matches earlier untyped reader; not proof of a new setting"));}
        }
        foreach(var id in a.Keys.Union(b.Keys,StringComparer.OrdinalIgnoreCase)){
            if(paired.Contains(id))continue;
            if(!a.TryGetValue(id,out var old)){result.Add(new(id,"New declaration/reader"));continue;}
            if(!b.TryGetValue(id,out var current)){result.Add(new(id,"No longer found (not proof of removal)"));continue;}
            var x=old.Definition??old.DeclaredMetadata;var y=current.Definition??current.DeclaredMetadata;
            if(x is null||y is null){if((x is null)!=(y is null))result.Add(new(id,"Metadata availability changed"));continue;}
            if(x.Type!=y.Type)result.Add(new(id,"Type changed"));
            if(x.Description!=y.Description)result.Add(new(id,"Upstream description changed"));
            if(x.Default!=y.Default)result.Add(new(id,"Default changed"));
            if(x.Minimum!=y.Minimum||x.Maximum!=y.Maximum)result.Add(new(id,"Range changed"));
            if(!(x.Values??[]).SequenceEqual(y.Values??[]))result.Add(new(id,"Enum values changed"));
            if(!(x.Requires??[]).SequenceEqual(y.Requires??[]))result.Add(new(id,"Declared dependencies changed"));
        }
        if(before.SchemaRecognized&&!after.SchemaRecognized)result.Add(new("*","Framework/dependency semantics unresolved; all new declarations read-only"));
        return result;
    }
    private static Token[] Lex(string source)
    {
        var result=new List<Token>();var i=0;var line=1;
        while(i<source.Length){
            if(char.IsWhiteSpace(source[i])){if(source[i++]=='\n')line++;continue;}
            if(i+1<source.Length&&source[i]=='/'&&source[i+1]=='/'){while(i<source.Length&&source[i]!='\n')i++;continue;}
            if(i+1<source.Length&&source[i]=='/'&&source[i+1]=='*'){i+=2;while(i+1<source.Length&&!(source[i]=='*'&&source[i+1]=='/')){if(source[i++]=='\n')line++;}if(i+1>=source.Length)throw Invalid();i+=2;continue;}
            var start=i;var tokenLine=line;
            if(source[i]=='"'||source[i]=='L'&&i+1<source.Length&&source[i+1]=='"'){
                if(source[i]=='L')i++;i++;
                while(i<source.Length&&source[i]!='"'){if(source[i]=='\n'||source[i]=='\r')throw Invalid();if(source[i]=='\\'){i++;if(i>=source.Length||source[i] is not ('"' or '\\'))throw Invalid();}i++;}
                if(i>=source.Length)throw Invalid();i++;
            }else if(char.IsLetterOrDigit(source[i])||source[i]=='_'){while(i<source.Length&&(char.IsLetterOrDigit(source[i])||source[i]=='_'))i++;}
            else i++;
            result.Add(new(source[start..i],tokenLine));if(result.Count>40000)throw Invalid();
        }
        return result.ToArray();
    }
    private static List<ArrayDeclaration> Arrays(Token[] tokens)
    {
        var result=new List<ArrayDeclaration>();
        for(var i=0;i+2<tokens.Length;i++){
            if(tokens[i].Text!="inline"||tokens[i+1].Text!="constexpr"||tokens[i+2].Text is not ("Choice" or "Option"))continue;
            if(i+6>=tokens.Length)throw Invalid();
            var scalar=tokens[i+4].Text=="{";
            var start=i+(scalar?4:6);
            if(!Identifier.IsMatch(tokens[i+3].Text)
                || (scalar?tokens[i+2].Text!="Option":tokens[i+4].Text!="["||tokens[i+5].Text!="]"||tokens[start].Text!="{"))throw Invalid();
            var end=start+1;var depth=1;
            while(end<tokens.Length&&depth>0){if(tokens[end].Text=="{")depth++;if(tokens[end].Text=="}")depth--;if(depth>0)end++;}
            if(depth!=0||end+1>=tokens.Length||tokens[end+1].Text!=";")throw Invalid();
            result.Add(new(tokens[i+2].Text,tokens[i+3].Text,scalar?tokens[start..(end+1)]:tokens[(start+1)..end],i,end+2,scalar));i=end+1;
        }
        return result;
    }
    private static string Framework(Token[] tokens,List<ArrayDeclaration> arrays)
    {
        var excluded=arrays.SelectMany(a=>Enumerable.Range(a.Start,a.End-a.Start)).ToHashSet();
        return string.Join('\n',tokens.Where((_,i)=>!excluded.Contains(i)).Select(t=>t.Text));
    }
    private sealed class Reader(Token[] tokens)
    {
        private int index;
        internal string? LastTextId {get;private set;}
        internal bool Done=>index==tokens.Length;
        internal int Line=>!Done?tokens[index].Line:1;
        internal string Next()=>!Done?tokens[index++].Text:throw Invalid();
        internal void Take(string text){if(Next()!=text)throw Invalid();}
        internal string Literal(bool wide){var s=Next();if(wide?!s.StartsWith("L\"",StringComparison.Ordinal):!s.StartsWith('"'))throw Invalid();return JsonSerializer.Deserialize<string>(wide?s[1..]:s)??throw Invalid();}
        internal string? Display(IReadOnlyDictionary<string,string>? texts)
        {
            LastTextId=null;
            if(!Done&&tokens[index].Text.StartsWith('"'))return Literal(false);
            Take("Str");Take(":");Take(":");var id=Next();
            if(!Identifier.IsMatch(id))throw Invalid();
            LastTextId=id;
            return texts?.GetValueOrDefault(id);
        }
        internal int Integer(){var s=Next();if(s=="-")s+=Next();return int.Parse(s,NumberStyles.AllowLeadingSign,CultureInfo.InvariantCulture);}
    }
    private static InvalidDataException Invalid()=>new("Unsupported C++ option declaration.");
}
