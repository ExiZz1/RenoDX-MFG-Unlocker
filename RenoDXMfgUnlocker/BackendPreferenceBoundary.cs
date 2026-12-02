using System.Collections.Immutable;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace RenoDXMfgUnlocker;

/// <summary>
/// Operation grammar for a normal-return, native Windows C++ preference reader. It consumes all selected
/// statements and resolves the selected source helpers; it is neither a compiler nor a startup/writer proof.
/// </summary>
internal static class BackendPreferenceBoundary
{
    internal const string Epoch="backend-preference-reader-v1";
    private sealed class Open(string reason):Exception(reason);
    private static readonly HashSet<string> Interfaces=["windows.h","cwctype","filesystem","string","string_view","fstream","initializer_list","mutex","vector"];
    private static readonly string[] External=["iswspace","_wcsicmp","GetModuleFileNameW","GetPrivateProfileStringW","GetPrivateProfileIntW","DWORD","wchar_t"];
    private static readonly string[] Assumptions=["NativeWindowsCpp.StandardTypes.NoForcedMacroOrHeaderInjection.v1","UCRT.WideClassificationAndCompare.CurrentLocale.v1","Cxx.WideStringAndView.NormalReturn.v1","Cxx.FilesystemPath.Windows.NormalReturn.v1","Win32.ModulePath.NullHandle.ProcessExecutable.v1","Win32.ProfileString.BoundedNullTerminationAndIniMapping.v1","Win32.ProfileInt.UINT32.v1"];
    internal static T Analyze<T>(ReviewAnalysisSession session,BoundaryRequest request,Func<string,ImmutableArray<BoundaryFact>,ImmutableArray<string>,ImmutableArray<ImmutableArray<string>>,T> create)
    {
        var facts=new List<BoundaryFact>();var open=new List<string>();var selected=new Dictionary<string,CppBlock>();var properties=new SortedDictionary<string,string>(StringComparer.Ordinal);
        void Fact(string category,string detail,params SemanticSourceWitness[] sources)=>facts.Add(new(category,EvidencePolicy.Id(Encoding.UTF8.GetBytes(category+":"+detail)),detail,sources.ToImmutableArray()));
        try{
            if(request.Roots.Length!=2)throw new Open("RootSet.RequiresReadModeAndEffective");
            CppBlock Find(string name,string? scope=null,string? member=null){
                session.Index.Budget.Check();IEnumerable<CppBlock> found;
                if(scope is null)found=name.Contains("::",StringComparison.Ordinal)?session.Symbols[name.TrimStart(':')]:session.Names[name];
                else found=session.Symbols[scope.Length==0?name:scope+"::"+name];
                var array=found.Where(f=>member is null||f.Source.File==member).ToArray();
                if(array.Length!=1)throw new Open((array.Length==0?"MissingBinding:":"AmbiguousBinding:")+name);
                return array[0];
            }
            CppBlock Role(string role,CppBlock function){
                if(function.Conditions.Length!=0||function.Header.Concat(function.Body).Any(t=>t.Conditions.Length!=0||t.Text.StartsWith('#')))throw new Open("UnknownBuildBranch:"+role);
                if(function.Body.Length>600)throw new Open("FunctionSubsetBudget:"+role);
                if(selected.Values.Contains(function))throw new Open("RoleAliasOrRecursion:"+role);
                selected.Add(role,function);Fact("Function",role+"="+ReviewAnalysisSession.Symbol(function),session.Function(function));return function;
            }
            var roots=request.Roots.Select(r=>Find(r.Symbol,member:r.Member)).ToArray();
            var effective=Role("Effective",roots.SingleOrDefault(f=>f.Header.Count(t=>t.Identifier&&t.Text==f.Name)==1&&Array.IndexOf(f.Header.Select(t=>t.Text).ToArray(),"(")+1<f.Header.Length-1&&f.Header[^2].Identifier)??throw new Open("EffectiveRootSignature"));
            var mode=Role("ReadMode",roots.Single(f=>f!=effective));
            var ef=new Cursor(effective.Header);ef.Take("inline? $K $fn ( $K $arg )");ef.End();
            var kind=ef["K"];var ev=ef["arg"];
            var eb=new Cursor(effective.Body);eb.Take("return");var ternary=eb.Until(";");eb.End();
            var parts=Ternary(ternary);var ec=new Cursor(Comparison(parts.Condition));ec.Take("$value == $E :: $invalid");ec.End();
            if(ec["value"]!=ev||ec["E"]!=kind)throw new Open("EffectiveParameterBinding");
            var yes=new Cursor(parts.Yes);yes.Take("$E :: $fallback");yes.End();if(yes["E"]!=kind||Text(parts.No)!=ev)throw new Open("EffectiveReturnBinding");
            var invalid=ec["invalid"];var fallback=yes["fallback"];
            properties["Effective"]=invalid+"->"+fallback+";otherwise=argument";
            var mh=new Cursor(mode.Header);mh.Take("inline? $M $fn ( )");mh.End();var modeType=mh["M"];
            var mb=new Cursor(mode.Body);var first=mb.Condition("if");var mc=new Cursor(Comparison(first));mc.Take("$reader ( ) == $E :: $xe");mc.End();if(mc["E"]!=kind)throw new Open("ModeKindBinding");
            mb.Take("return $M :: $xeMode ; return");if(mb["M"]!=modeType)throw new Open("ModeReturnType");var modeReturn=Ternary(mb.Until(";"));mb.End();
            var intCondition=new Cursor(Comparison(modeReturn.Condition));intCondition.Take("GetPrivateProfileIntW ( $L_section , $L_key , $N_default , ( $directory ( ) / $L_file ) . c_str ( ) ) == $N_test");intCondition.End();
            var ma=new Cursor(modeReturn.Yes);ma.Take("$M :: $xmx");ma.End();var mn=new Cursor(modeReturn.No);mn.Take("$M :: $dlss");mn.End();if(ma["M"]!=modeType||mn["M"]!=modeType)throw new Open("ModeBranchType");
            var read=Role("Read",Find(mc["reader"],mode.Scope));var directory=Role("Directory",Find(intCondition["directory"],mode.Scope));
            properties["ReadMode"]=mc["xe"]+"->"+mb["xeMode"]+";otherwise=uint32-profile=="+intCondition["N_test"]+"?"+ma["xmx"]+":"+mn["dlss"];
            properties["XmxProfile"]=intCondition["L_section"]+"/"+intCondition["L_key"]+";default="+intCondition["N_default"]+";file="+intCondition["L_file"];
            var rh=new Cursor(read.Header);rh.Take("inline? $K $fn ( )");rh.End();if(rh["K"]!=kind)throw new Open("ReaderReturnType");
            var rb=new Cursor(read.Body);rb.Take("const auto $dir = $directory ( ) ;");if(rb["directory"]!=directory.Name||directory.Scope!=read.Scope)throw new Open("DirectoryBinding");
            rb.ExpectCondition("if",rb["dir"]+" . empty ( )");rb.Take("return $K :: $invalid ; wchar_t $buffer [ $N_capacity ] { } ;");
            if(rb["K"]!=kind||rb["invalid"]!=invalid)throw new Open("ReadInvalidBinding");
            rb.Take("GetPrivateProfileStringW ( $L_section , $L_key , $L_default , $buffer , $N_count , ( $dir / $L_file ) . c_str ( ) ) ; return $parse ( $buffer ) ;");rb.End();
            if(rb.Number("N_capacity")<1||rb.Number("N_capacity")>32768||rb.Number("N_count")!=rb.Number("N_capacity"))throw new Open("UnsafeOrUnprovenProfileBufferBound");
            var parse=Role("Parse",Find(rb["parse"],read.Scope));
            properties["BackendProfile"]=rb["L_section"]+"/"+rb["L_key"]+";default="+rb["L_default"]+";file="+rb["L_file"]+";capacity="+rb["N_capacity"];
            var ph=new Cursor(parse.Header);ph.Take("inline? $K $fn ( std :: wstring_view $view )");ph.End();if(ph["K"]!=kind)throw new Open("DecoderReturnType");
            var pb=new Cursor(parse.Body);pb.Set("view",ph["view"]);
            pb.ExpectCondition("while","! "+pb["view"]+" . empty ( ) && iswspace ( "+pb["view"]+" . front ( ) )");pb.Take("$view . remove_prefix ( 1 ) ;");
            pb.ExpectCondition("while","! "+pb["view"]+" . empty ( ) && iswspace ( "+pb["view"]+" . back ( ) )");pb.Take("$view . remove_suffix ( 1 ) ; const std :: wstring $text ( $view ) ;");
            var mapping=new List<string>();
            for(var i=0;i<2;i++){
                var condition=pb.Condition("if");var test=new Cursor(Comparison(condition));test.Take("! _wcsicmp ( $text . c_str ( ) , $L_literal )");test.End();if(test["text"]!=pb["text"])throw new Open("CompareBufferBinding");
                var ret=pb.ReturnEnum();if(ret.Type!=kind)throw new Open("DecoderEnumBinding");mapping.Add(test["L_literal"]+"=>"+ret.Value);
            }
            pb.Take("return $K :: $invalid ;");pb.End();if(pb["K"]!=kind||pb["invalid"]!=invalid||mapping.Select(m=>m.Split("=>")[0]).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=2)throw new Open("DecoderFallbackOrAmbiguousMapping");
            properties["Decode"]=string.Join(";",mapping)+";otherwise="+invalid+";trim=guarded-current-locale-wide-space-both-ends;compare=UCRT-current-locale-case-insensitive-NUL-terminated";
            var dh=new Cursor(directory.Header);dh.Take("inline? std :: filesystem :: path $fn ( )");dh.End();var db=new Cursor(directory.Body);
            db.Take("std :: wstring $path ( $N_capacity , L'\\0' ) ; const auto $n = GetModuleFileNameW ( nullptr , $path . data ( ) , DWORD ( $path . size ( ) ) ) ;");
            if(db.Number("N_capacity")<2||db.Number("N_capacity")>32768)throw new Open("DirectoryCapacityOutsideSubset");
            db.ExpectCondition("if","! "+db["n"]+" || "+db["n"]+" >= "+db["path"]+" . size ( )");db.Take("return { } ; $path . resize ( $n ) ; return std :: filesystem :: path ( $path ) . parent_path ( ) ;");db.End();
            properties["Directory"]="process-executable-parent;capacity="+db["N_capacity"]+";failure-or-truncation=empty;ReadMode-second-path-unguarded";
            // Enum declarations are source-owned types. Aliases are allowed only when unambiguously
            // resolved within this scoped enum, not a suffix match to an unrelated constant.
            Dictionary<string,long> Enum(string type,string scope,string[] used){
                var defs=session.Index.Blocks.Where(b=>b.Kind=="enum"&&b.Name==type&&b.Scope==scope).ToArray();if(defs.Length!=1)throw new Open("EnumBinding:"+type);var e=defs[0];var header=new Cursor(e.Header);header.Take("enum class $type");header.End();if(header["type"]!=type)throw new Open("EnumTypeBinding");
                if(e.Conditions.Length!=0||e.Header.Concat(e.Body).Any(t=>t.Conditions.Length!=0))throw new Open("EnumBuildCondition");
                var values=new Dictionary<string,long>();long next=0;
                foreach(var item in CppContractIndex.Split(e.Body)){var c=new Cursor(item);c.Take("$name");long value=next;if(!c.Done){c.Take("=");var rest=c.Rest();var raw=Text(rest);if(values.TryGetValue(raw,out var alias))value=alias;else if(!Regex.IsMatch(raw,@"^-?(0|[1-9][0-9]*)$",RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(50))||!long.TryParse(raw,NumberStyles.Integer,CultureInfo.InvariantCulture,out value))throw new Open("EnumInitializerOutsideSubset");}c.End();if(!values.TryAdd(c["name"],value))throw new Open("DuplicateEnumMember");next=checked(value+1);}
                if(used.Any(v=>!values.ContainsKey(v)))throw new Open("MissingEnumValue");
                if(values.Values.Any(v=>v<int.MinValue||v>int.MaxValue))throw new Open("EnumUnderlyingIntRange");
                Fact("Type",type+":"+string.Join(";",used.Distinct().Select(v=>v+"="+values[v])),session.Region(e.Header[0].Source,e.End??e.Source,"ScopedEnum"));return values;
            }
            var kinds=Enum(kind,effective.Scope,[invalid,fallback,mc["xe"],..mapping.Select(m=>m[(m.IndexOf("=>",StringComparison.Ordinal)+2)..])]);
            var modes=Enum(modeType,mode.Scope,[mb["xeMode"],ma["xmx"],mn["dlss"]]);
            properties["Effective"]=kinds[invalid]+"->"+kinds[fallback]+";otherwise=argument";
            properties["ReadMode"]=kinds[mc["xe"]]+"->"+modes[mb["xeMode"]]+";otherwise=uint32-profile=="+intCondition["N_test"]+"?"+modes[ma["xmx"]]+":"+modes[mn["dlss"]];
            properties["Decode"]=string.Join(";",mapping.Select(m=>m[..m.IndexOf("=>",StringComparison.Ordinal)]+"=>"+kinds[m[(m.IndexOf("=>",StringComparison.Ordinal)+2)..]]))+";otherwise="+kinds[invalid]+";trim=guarded-current-locale-wide-space-both-ends;compare=UCRT-current-locale-case-insensitive-NUL-terminated";
            if(intCondition.Number("N_default")>int.MaxValue||intCondition.Number("N_test")>uint.MaxValue)throw new Open("ProfileIntegerConversionOutsideSubset");
            void Locals(Cursor cursor,params string[] roles){
                var names=roles.Select(r=>cursor[r]).ToArray();
                if(names.Distinct(StringComparer.Ordinal).Count()!=names.Length||names.Any(n=>External.Contains(n)||n=="std"||n==kind||n==modeType||selected.Values.Any(f=>f.Name==n)))throw new Open("LocalTypeOrApiBindingCollision");
            }
            Locals(ef,"arg");Locals(ph,"view");Locals(pb,"view","text");Locals(rb,"dir","buffer");Locals(db,"path","n");
            if(selected.Values.Any(f=>f.Scope!=mode.Scope))throw new Open("CrossScopeBindingOutsideSubset");
            if(selected.Values.Select(f=>f.Source.File).Distinct(StringComparer.Ordinal).Count()!=1)throw new Open("CrossFileHelperVisibilityOutsideSubset");
            foreach(var pair in new[]{(mode,read),(mode,directory),(read,directory),(read,parse)})if(!Before(pair.Item2.End,pair.Item1.Header[0].Source))throw new Open("HelperDeclarationOrderOutsideSubset");
            var included=new HashSet<string>();var external=new HashSet<string>();
            void Include(string path,int depth){
                if(depth>12||included.Count>32)throw new Open("IncludeBudget");if(!included.Add(path))return;
                if(!session.Index.Documents.TryGetValue(path,out var tokens))throw new Open("MissingInclude:"+path);
                if(path==mode.Source.File&&tokens.Any(t=>t.Text.StartsWith("#include",StringComparison.Ordinal)&&!Before(t.Source,selected.Values.MinBy(f=>f.Header[0].Source.Line)!.Header[0].Source)))throw new Open("InterfaceIncludeNotVisibleAtDefinition");
                if(tokens.Length>20000)throw new Open("SourceContextTokenBudget");
                var contextFunctions=session.Functions.Where(f=>f.Source.File==path).ToArray();
                foreach(var d in session.Diagnostics[path])if(d.Code is "UnbalancedSyntax" or "UnterminatedComment" or "UnterminatedLiteral" or "UnclosedPreprocessor" or "UnmatchedPreprocessor")throw new Open("MalformedSourceContext:"+d.Code);
                foreach(var token in tokens.Where(t=>t.Text.StartsWith('#'))){
                    if(token.Text=="#pragma once")continue;
                    var match=Regex.Match(token.Text,"^#include\\s+[<\"]([^>\"]+)[>\"]$",RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(50));
                    if(!match.Success)throw new Open("MacroOrBuildContext:"+token.Text);
                    var name=match.Groups[1].Value;
                    if(token.Text.Contains('<')){if(!Interfaces.Contains(name))throw new Open("UnknownExternalInclude:"+name);external.Add(name);Fact("Include","NamedInterface:"+name);}
                    else{var member=path[..(path.LastIndexOf('/')+1)]+name;if(!EvidencePolicy.SourcePath(member))throw new Open("UnsafeInclude");Fact("Include",member);Include(member,depth+1);}
                }
                // Names used for library/API lookup may not be redeclared or aliased by source.
                for(var i=0;i<tokens.Length;i++){
                    session.Index.Budget.Check();var t=tokens[i];if(t.Text is "using" or "typedef" or "operator")throw new Open("AliasOperatorOrStdShadowContext");
                    if(t.Text=="namespace"){
                        var stop=Array.FindIndex(tokens,i+1,n=>n.Text is "{" or ";");if(stop<0)throw new Open("NamespaceContextIncomplete");
                        if(tokens[(i+1)..stop].Any(n=>n.Text is "std" or "="))throw new Open("AliasOperatorOrStdShadowContext");
                    }
                    if(t.Text is "class" or "struct"&&(i==0||tokens[i-1].Text!="enum")&&i+1<tokens.Length&&(tokens[i+1].Text=="std"||tokens[i+1].Text==kind||tokens[i+1].Text==modeType))throw new Open("AmbiguousTypeBinding");
                    var inBody=contextFunctions.Any(f=>Before(f.Body.FirstOrDefault()?.Source,t.Source)&&Before(t.Source,f.End));
                    var selectedHeader=selected.Values.Any(f=>f.Source.File==path&&f.Header.Any(h=>h.Source==t.Source));
                    if(!inBody&&!selectedHeader&&selected.Values.Any(f=>f.Name==t.Text))throw new Open("UnresolvedOverloadDeclaration:"+t.Text);
                    if(External.Contains(t.Text)&&!inBody&&(t.Text is not("DWORD" or "wchar_t")||i+1<tokens.Length&&tokens[i+1].Text=="("))throw new Open("SourceExternalDeclarationOrBinding:"+t.Text);
                }
                Fact("Context","PostEntryOnly.UnreferencedWritersAndInitializersExcluded:"+path);
            }
            foreach(var f in selected.Values)Include(f.Source.File,0);
            if(!new[]{"windows.h","cwctype","filesystem","string","string_view"}.All(external.Contains))throw new Open("MissingExplicitInterfaceIncludes");
            var identifiers=selected.Values.SelectMany(f=>f.Header.Concat(f.Body)).Where(t=>t.Identifier).Select(t=>t.Text).Concat(External).ToHashSet(StringComparer.Ordinal);
            if(session.Index.ObjectMacros.Any(identifiers.Contains)||session.Index.Macros.Keys.Any(identifiers.Contains))throw new Open("SourceMacroBinding");
            if(session.Functions.Any(f=>External.Contains(f.Name)))throw new Open("ShadowedExternalApi");
            Fact("Binding","ReadMode->Read,Directory;Read->Directory,Parse;Effective->Kind;Parse->Kind;ReadMode->Kind,Mode");
            Fact("ExternalBinding","Native UCRT iswspace(wint_t)->int,_wcsicmp(const wchar_t*,const wchar_t*)->int;Cxx std::wstring_view/std::wstring;Win32 explicit W APIs and DWORD");
            foreach(var p in properties)Fact("Semantic",p.Key+"="+p.Value);
            foreach(var a in Assumptions)Fact("Assumption",a);
            Fact("Effect","SourceOwned.ReadOnlySelectedCalls.NoConfigWriterOrCallback");
            Fact("Effect","External.ReadProcessPathAndProfileValues.CurrentLocale.MayAllocateOrThrow");
            Fact("Exclusion","NoStartupWriterAtomicReadSnapshotBinaryBuildRuntimeOrHostedProof");
        }catch(Open e){open.Add(e.Message);}
        catch(Exception e)when(e is InvalidOperationException or ArgumentException or OverflowException){open.Add("UnsupportedOrAmbiguousStructure:"+e.GetType().Name);}
        var identity=EvidencePolicy.Id(JsonSerializer.SerializeToUtf8Bytes(new{Epoch,request.Island,Properties=properties,Assumptions,Scope="NormalReturnSelectedReaderCalls.NativeWindowsCpp.NotABuildAttestation"}));
        return create(identity,facts.ToImmutableArray(),open.ToImmutableArray(),selected.Select(p=>ImmutableArray.Create(ReviewAnalysisSession.Symbol(p.Value))).ToImmutableArray());
    }
    private static bool Before(ContractSpan? a,ContractSpan? b)=>a is not null&&b is not null&&(a.Line<b.Line||a.Line==b.Line&&a.Column<=b.Column);
    private static string Text(IEnumerable<CppToken> tokens)=>string.Concat(tokens.Select(t=>t.Text));
    private static CppToken[] Strip(CppToken[] t){while(t.Length>1&&t[0].Text=="("&&CppContractIndex.Matching(t,0)==t.Length-1)t=t[1..^1];return t;}
    private static (CppToken[] Condition,CppToken[] Yes,CppToken[] No) Ternary(CppToken[] tokens){var q=Top(tokens,"?");if(q<0)throw new Open("TernaryOutsideSubset");var colon=Top(tokens,":",q+1);if(colon<0)throw new Open("TernaryOutsideSubset");return(tokens[..q],tokens[(q+1)..colon],tokens[(colon+1)..]);}
    private static int Top(CppToken[] t,string value,int start=0){int depth=0;for(var i=0;i<t.Length;i++){if(i>=start&&depth==0&&t[i].Text==value)return i;if(t[i].Text is "(" or "[" or "{")depth++;if(t[i].Text is ")" or "]" or "}")depth--;}return -1;}
    // Only Boolean-use rewrites; &&/|| evaluation order is retained so a guarded front/back cannot
    // become an unguarded access. Unknown leaves still have to match the typed operation grammar.
    private static string Bool(CppToken[] input){
        var t=Strip(input);if(t.Length==0)return "?";
        foreach(var op in new[]{"||","&&","==","!=",">="}){var at=Top(t,op);if(at>0){var l=Bool(t[..at]);var r=Bool(t[(at+1)..]);if(op is "==" or "!="){
                    if(l=="0"||r=="0"){var other=l=="0"?r:l;return op=="=="?Not(other):other;}
                    return "("+string.Join(op,new[]{l,r}.Order(StringComparer.Ordinal))+")";
                }return "("+l+op+r+")";}}
        if(t[0].Text=="!")return Not(Bool(t[1..]));
        return t.Length==1&&t[0].Text=="false"?"0":Text(t);
    }
    private static string Not(string x)=>x.StartsWith("!(",StringComparison.Ordinal)&&x.EndsWith(')')?x[2..^1]:"!("+x+")";
    private static CppToken[] Comparison(CppToken[] input){
        var t=Strip(input);
        foreach(var op in new[]{"==","!="}){
            var at=Top(t,op);if(at<1)continue;var l=Strip(t[..at]);var r=Strip(t[(at+1)..]);
            bool Zero(CppToken[] x)=>x.Length==1&&x[0].Text is "0" or "false";
            if(Zero(l)||Zero(r)){var other=Zero(l)?r:l;return op=="=="?[new CppToken("!",null,t[at].Source,[]),..other]:other;}
            if(!l.Any(x=>x.Text=="(")&&r.Any(x=>x.Text=="("))return [..r,t[at],..l];
            return [..l,t[at],..r];
        }
        return t;
    }
    private static readonly HashSet<string> Keywords=("alignas alignof and and_eq asm auto bitand bitor bool break case catch char char8_t char16_t char32_t class compl concept const consteval constexpr constinit const_cast continue co_await co_return co_yield decltype default delete do double dynamic_cast else enum explicit export extern false float for friend goto if inline int long mutable namespace new noexcept not not_eq nullptr operator or or_eq private protected public register reinterpret_cast requires return short signed sizeof static static_assert static_cast struct switch template this thread_local throw true try typedef typeid typename union unsigned using virtual void volatile wchar_t while xor xor_eq").Split(' ').ToHashSet(StringComparer.Ordinal);
    private sealed class Cursor(CppToken[] tokens)
    {
        private int at;private readonly Dictionary<string,string> bindings=new(StringComparer.Ordinal);
        internal bool Done=>at==tokens.Length;
        internal string this[string key]=>bindings.TryGetValue(key,out var value)?value:throw new Open("MissingRole:"+key);
        internal void Set(string key,string value)=>bindings[key]=value;
        internal long Number(string key)=>long.Parse(this[key],CultureInfo.InvariantCulture);
        internal void Take(string pattern){
            foreach(var part in pattern.Split(' ',StringSplitOptions.RemoveEmptyEntries)){
                if(part.EndsWith('?')){if(at<tokens.Length&&tokens[at].Text==part[..^1])at++;continue;}
                if(at>=tokens.Length)throw new Open("MissingStatement:"+part);var t=tokens[at++];
                if(part.StartsWith('$')){var key=part[1..];string value;
                    if(key.StartsWith("L_",StringComparison.Ordinal)){if(t.Literal is null||!t.Text.StartsWith("L\"",StringComparison.Ordinal))throw new Open("WideLiteralBinding");value=t.Literal;}
                    else if(key.StartsWith("N_",StringComparison.Ordinal)){if(t.Text.Length>1&&t.Text[0]=='0'||!long.TryParse(t.Text,NumberStyles.None,CultureInfo.InvariantCulture,out _))throw new Open("IntegerLiteralBinding");value=t.Text;}
                    else{if(!t.Identifier||Keywords.Contains(t.Text))throw new Open("IdentifierBinding");value=t.Text;}
                    if(bindings.TryGetValue(key,out var previous)&&previous!=value)throw new Open("ChangedRoleBinding:"+key);bindings[key]=value;
                }else if(t.Text!=part)throw new Open("UnsupportedOperation:expected="+part+";observed="+t.Text);
            }
        }
        internal CppToken[] Until(string delimiter){var end=Top(tokens[at..],delimiter);if(end<0)throw new Open("MissingDelimiter:"+delimiter);var value=tokens[at..(at+end)];at+=end+1;return value;}
        internal CppToken[] Rest(){var value=tokens[at..];at=tokens.Length;return value;}
        internal CppToken[] Condition(string keyword){Take(keyword+" (");var start=at-1;var end=CppContractIndex.Matching(tokens,start);if(end<0)throw new Open("ConditionExtent");at=end+1;return Strip(tokens[(start+1)..end]);}
        internal void ExpectCondition(string keyword,string pattern){var actual=Condition(keyword);var expected=pattern.Split(' ',StringSplitOptions.RemoveEmptyEntries).Select(x=>new CppToken(x,null,new("compiled-pattern",1,1,1),[])).ToArray();if(Bool(actual)!=Bool(expected))throw new Open("ChangedOrUnsupportedPredicate:"+keyword);}
        internal (string Type,string Value) ReturnEnum(){Take("return $branchType :: $branchValue ;");var result=(this["branchType"],this["branchValue"]);bindings.Remove("branchType");bindings.Remove("branchValue");return result;}
        internal void End(){if(!Done)throw new Open("UnconsumedSourceOwnedEffect:"+tokens[at].Text);}
    }
}
