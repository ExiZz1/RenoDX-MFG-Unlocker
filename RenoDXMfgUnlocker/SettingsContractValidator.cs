using System.Collections.Immutable;
using System.Globalization;
using System.IO;
using System.Text.Json;

namespace RenoDXMfgUnlocker;

/// <summary>Fully consumed finite operation recognizers over the existing index, never a C++ evaluator.
/// All results are read-only, normal-return source slices under the enumerated external contracts.</summary>
internal static partial class SettingsContractValidator
{
    internal const string Epoch="settings-storage-consumer-v1";
    private sealed class Open(string reason):Exception(reason);
    private sealed class Proof(string id)
    {
        internal readonly string Id=id;
        internal readonly SortedDictionary<string,string> Properties=new(StringComparer.Ordinal);
        internal readonly List<string> Dependencies=[];
        internal readonly List<SemanticSourceWitness> References=[];
        internal readonly List<string> Assumptions=[];
        internal readonly List<string> Unresolved=[];
    }
    internal static SettingsContractObservations Analyze(ReviewAnalysisSession session,SemanticAnalysis semantic,CancellationToken token)
    {
        var output=new Dictionary<string,SettingsMechanismObservation>(StringComparer.Ordinal);
        var functions=new Dictionary<string,CppBlock>(StringComparer.Ordinal);
        var flows=new List<SettingsPresentationFlow>();var index=session.Index;
        if(semantic.InputIdentity!=session.InputIdentity)throw new InvalidDataException("Settings source identity mismatch");
        var declarations=semantic.Settings.Select(s=>new SettingsDeclarationObservation(s.File??"Unknown",s.Section,s.Key,s.Type,s.Default,s.Minimum,s.Maximum,
            s.Choices.Select(c=>c.Value).ToImmutableArray(),s.MetadataComplete,s.Identity,s.Sources.ToImmutableArray(),s.Unresolved.ToImmutableArray())).ToImmutableArray();
        if(declarations.Length>256)throw new InvalidDataException("Settings descriptor budget");
        void Run(string id,Action<Proof> run){
            token.ThrowIfCancellationRequested();index.Budget.Check();var p=new Proof(id);SettingsProofState state;
            try{run(p);state=p.Unresolved.Count==0?SettingsProofState.ProvenUnderAssumptions:SettingsProofState.Incomplete;}
            catch(Open e){p.Unresolved.Add(e.Message);state=p.Properties.Count>0||p.Dependencies.Count>0?SettingsProofState.Incomplete:SettingsProofState.Unknown;}
            var properties=p.Properties.ToImmutableSortedDictionary(StringComparer.Ordinal);var deps=p.Dependencies.Distinct().ToImmutableArray();
            var refs=p.References.Distinct().ToImmutableArray();if(refs.Length>128){state=SettingsProofState.Incomplete;p.Unresolved.Add("ReferenceBudget");refs=refs.Take(128).ToImmutableArray();}
            var identity=state==SettingsProofState.ProvenUnderAssumptions?EvidencePolicy.Id(JsonSerializer.SerializeToUtf8Bytes(new{Epoch,id,Properties=properties,Dependencies=deps.Select(d=>output[d].SemanticIdentity).ToArray(),Assumptions=p.Assumptions.Distinct().Order(StringComparer.Ordinal).ToArray()})):null;
            output.Add(id,new(id,state,identity,properties,deps,refs,p.Unresolved.Distinct().ToImmutableArray(),p.Assumptions.Distinct().ToImmutableArray()));
        }
        void Depend(Proof p,params string[] ids){foreach(var id in ids){p.Dependencies.Add(id);if(!output.TryGetValue(id,out var observed)||!observed.Complete)throw new Open("NeedsBoundaryEvidence:"+id);}}
        CppBlock Resolve(string name,string scope){
            var parts=scope.Split("::",StringSplitOptions.RemoveEmptyEntries);
            for(var n=parts.Length;n>=0;n--){var prefix=string.Join("::",parts.Take(n));var found=session.Symbols[(prefix.Length==0?"":prefix+"::")+name].ToArray();if(found.Length>1)throw new Open("AmbiguousBinding:"+name);if(found.Length==1)return found[0];}
            throw new Open("UnresolvedSourceBinding:"+name);
        }
        void Role(Proof p,string role,CppBlock f){
            if(f.Body.Length>2400)throw new Open("FunctionSubsetBudget:"+role);
            if(f.Header.Concat(f.Body).Any(t=>t.Conditions.Length>0||t.Text.StartsWith('#')))throw new Open("UnknownBuildCondition:"+role);
            if(session.Diagnostics[f.Source.File].Any(d=>d.Source.Line>=f.Source.Line&&d.Source.Line<=(f.End?.Line??f.Source.Line)&&d.Code!="RawLiteralUnsupported"))throw new Open("ParseDiagnosticInRegion:"+role);
            var identifiers=f.Header.Concat(f.Body).Where(t=>t.Identifier).Select(t=>t.Text).ToHashSet(StringComparer.Ordinal);
            if(index.Macros.Keys.Concat(index.ObjectMacros).Any(identifiers.Contains))throw new Open("MacroBinding:"+role);
            var witness=session.Function(f);p.References.Add(witness);functions[role]=f;
            p.Assumptions.Add("NativeWindowsCpp.ValidStandardTypes.NoForcedHeaderOrMacroInjection.NormalReturns.v1");
        }
        void Header(Proof p,CppBlock f,params string[] required){
            foreach(var wanted in required){var seen=new HashSet<string>(StringComparer.Ordinal);
                bool Search(string file,int depth){if(depth>8||!seen.Add(file)||!index.Documents.TryGetValue(file,out var tokens))return false;
                    foreach(var t in tokens.Where(t=>t.Text.StartsWith("#include ",StringComparison.Ordinal))){
                        if(t.Text=="#include <"+wanted+">"){if(t.Conditions.Length>0)throw new Open("ConditionalRequiredHeader:"+wanted);p.References.Add(session.Region(t.Source,t.Source,"RequiredExternalHeader"));return true;}
                        if(t.Text.StartsWith("#include \"",StringComparison.Ordinal)){
                            string relative;try{relative=JsonSerializer.Deserialize<string>(t.Text[9..].Trim())??"";}catch(JsonException){throw new Open("HeaderSyntax");}
                            if(relative.Contains('\\')||relative.Split('/').Any(s=>s is "." or ".."))continue;
                            var path=string.Join('/',file.Split('/').SkipLast(1).Append(relative));if(Search(path,depth+1)){if(t.Conditions.Length>0)throw new Open("ConditionalHeaderDependency:"+wanted);p.References.Add(session.Region(t.Source,t.Source,"SourceIncludeDependency"));return true;}
                        }
                    }return false;
                }
                if(!Search(f.Source.File,0))throw new Open("MissingHeader:"+wanted);p.Assumptions.Add("ExternalHeaderContract:"+wanted);
            }
        }
        CppBlock Type(string name,string scope){var parts=scope.Split("::",StringSplitOptions.RemoveEmptyEntries);for(var n=parts.Length;n>=0;n--){var ns=string.Join("::",parts.Take(n));var found=index.Blocks.Where(b=>b.Kind=="struct"&&b.Name==name&&b.Scope==ns).ToArray();if(found.Length>1)throw new Open("AmbiguousType:"+name);if(found.Length==1)return found[0];}throw new Open("MissingType:"+name);}
        void External(Proof p,params string[] names){foreach(var name in names){if(session.Functions.Any(f=>f.Name==name))throw new Open("SourceShadowedExternal:"+name);p.Assumptions.Add("ExternalNativeApi:"+name+":DocumentedNormalReturn.v1");}}
        CppBlock? current=null,store=null;string optionType="",scope="",section="",key="",fallback="",choices="",count="",minimum="",maximum="",choiceValue="";
        Run("Storage.Layout",p=>{
            var candidates=session.Functions.Where(f=>f.Body.Any(t=>t.Text=="GetPrivateProfileStringW")&&Cursor.Try(f.Header,"inline? std :: wstring & $fn ( const $O & $arg )",out _)).Take(9).ToArray();
            if(candidates.Length!=1)throw new Open("MissingOrAmbiguousCurrentRole");current=candidates[0];functions["CurrentRoot"]=current;var h=new Cursor(current.Header);h.Take("inline? std :: wstring & $fn ( const $O & $arg )");h.End();optionType=h["O"];scope=current.Scope;
            var layout=Type(optionType,scope);Role(p,"OptionType",layout);var c=new Cursor(layout.Body);
            c.Take("const wchar_t * $section ; const wchar_t * $key ; $TextType $label ; $TextType $help ; const wchar_t * $fallback ; const $C * $choices ; int $count ; int $min , $max ;");c.End();
            section=c["section"];key=c["key"];fallback=c["fallback"];choices=c["choices"];count=c["count"];minimum=c["min"];maximum=c["max"];
            if(new[]{section,key,fallback,choices,count,minimum,maximum,c["label"],c["help"]}.Distinct().Count()!=9)throw new Open("AliasedOptionFields");
            var choice=Type(c["C"],scope);Role(p,"ChoiceType",choice);var ch=new Cursor(choice.Body);ch.Take("$TextType $label ; const wchar_t * $value ;");ch.End();if(ch["TextType"]!=c["TextType"])throw new Open("ChoiceLabelTypeMismatch");choiceValue=ch["value"];
            p.Properties["Shape"]="Option:wide section,key,fallback;typed choice values,count;integer min,max";p.Properties["UnusedUIType"]="Label/help type is not read by this storage slice; build validity separate";
        });
        Run("Storage.Directory",p=>{
            Depend(p,"Storage.Layout");var c=new Cursor(current!.Body);c.Take("static std :: map < const $O * , std :: wstring > $cache ; const auto $found = $cache . find ( & $arg ) ; if ( $found != $cache . end ( ) ) return $found -> second ; wchar_t $buffer [ $N_capacity ] { } ; GetPrivateProfileStringW ( $arg . $section , $arg . $key , $arg . $fallback , $buffer , $N_count , ( $ns :: $dir ( ) / $L_file ) . c_str ( ) ) ; return $cache [ & $arg ] = $buffer ;");c.End();
            var directory=Resolve(c["ns"]+"::"+c["dir"],scope);Role(p,"Directory",directory);Header(p,directory,"windows.h","filesystem","string");External(p,"GetModuleFileNameW");
            var d=new Cursor(directory.Header);d.Take("inline? std :: filesystem :: path $fn ( )");d.End();d=new Cursor(directory.Body);
            d.Take("std :: wstring $path ( $N_capacity , L'\\0' ) ; const auto $size = GetModuleFileNameW ( nullptr , $path . data ( ) , DWORD ( $path . size ( ) ) ) ; if ( ! $size || $size >= $path . size ( ) ) return { } ; $path . resize ( $size ) ; return std :: filesystem :: path ( $path ) . parent_path ( ) ;");d.End();if(d.Number("N_capacity") is <2 or >32768)throw new Open("DirectoryCapacity");
            p.Properties["Root"]="ProcessExecutableParent";p.Properties["Failure"]="EmptyPathOnFailureOrTruncation";p.Properties["Capacity"]=d["N_capacity"];
        });
        Run("Storage.Current",p=>{
            Depend(p,"Storage.Layout","Storage.Directory");Role(p,"Current",current!);Header(p,current!,"map","string","windows.h");External(p,"GetPrivateProfileStringW");
            var h=new Cursor(current!.Header);h.Take("inline? std :: wstring & $fn ( const $O & $arg )");h.End();var c=new Cursor(current.Body);
            c.Take("static std :: map < const $O * , std :: wstring > $cache ; const auto $found = $cache . find ( & $arg ) ; if ( $found != $cache . end ( ) ) return $found -> second ; wchar_t $buffer [ $N_capacity ] { } ; GetPrivateProfileStringW ( $arg . $section , $arg . $key , $arg . $fallback , $buffer , $N_count , ( $ns :: $dir ( ) / $L_file ) . c_str ( ) ) ; return $cache [ & $arg ] = $buffer ;");c.End();
            if(c["O"]!=optionType||c["arg"]!=h["arg"]||c["section"]!=section||c["key"]!=key||c["fallback"]!=fallback||c.Number("N_capacity") is <1 or >32768||c["N_count"]!=c["N_capacity"])throw new Open("ReaderFieldOrDefaultOrBufferBinding");
            Distinct(c,"arg","cache","found","buffer");if(Resolve(c["ns"]+"::"+c["dir"],scope)!=functions["Directory"])throw new Open("ReaderDirectoryBinding");
            p.Properties["File"]=c["L_file"];p.Properties["ReadArguments"]="Option.section;Option.key;Option.fallback";p.Properties["Cache"]="FunctionStaticMapByOptionAddress;readFileOnlyOnMiss;returnStoredWideStringReference";p.Properties["Capacity"]=c["N_capacity"];p.Properties["DirectoryFailure"]="ReaderMayUseRelativePathWhenDirectoryEmpty;notAnInstallationPermission";
        });
        Run("Storage.State",p=>{
            Depend(p,"Storage.Layout");var candidates=session.Functions.Where(f=>f.Scope==scope&&Cursor.Try(f.Header,"inline? void $fn ( const $O & $arg , const std :: wstring & $value )",out var h)&&h["O"]==optionType).Take(9).ToArray();if(candidates.Length!=1)throw new Open("MissingOrAmbiguousStoreRole");store=candidates[0];functions["StoreRoot"]=store;
            var c=new Cursor(store.Body);c.Take("$failed ( ) = ! $ns :: $save ( $backend :: $dir ( ) / $L_file , { { $arg . $section , $arg . $key , $value . c_str ( ) } } ) ; if ( $failed ( ) ) return ; $current ( $arg ) = $value ; $changed ( ) = true ;");c.End();
            foreach(var (role,name) in new[]{("Failed",c["failed"]),("Changed",c["changed"])}){var f=Resolve(name,scope);Role(p,role,f);var h=new Cursor(f.Header);h.Take("inline? bool & $fn ( )");h.End();var b=new Cursor(f.Body);b.Take("static bool $value { } ; return $value ;");b.End();}
            if(functions["Failed"]==functions["Changed"])throw new Open("StateReferenceAliasing");p.Properties["State"]="DistinctFunctionLocalStaticBoolReferences;initialFalse";
        });
        Run("Storage.Save",p=>{
            Depend(p,"Storage.State");var s=new Cursor(store!.Body);s.Take("$failed ( ) = ! $ns :: $save ( $backend :: $dir ( ) / $L_file , { { $arg . $section , $arg . $key , $value . c_str ( ) } } ) ; if ( $failed ( ) ) return ; $current ( $arg ) = $value ; $changed ( ) = true ;");s.End();var save=Resolve(s["ns"]+"::"+s["save"],scope);Role(p,"Save",save);Header(p,save,"windows.h","filesystem","fstream","initializer_list","mutex","string","vector");
            External(p,"CreateFileW","CloseHandle","GetCurrentProcessId","GetCurrentThreadId","GetFileAttributesW","CopyFileW","WritePrivateProfileStringW","FlushFileBuffers","MoveFileExW","SetFileAttributesW","DeleteFileW");
            var h=new Cursor(save.Header);h.Take("inline? bool $fn ( const std :: filesystem :: path & $path , std :: initializer_list < $E > $entries )");h.End();var entry=Type(h["E"],save.Scope);Role(p,"Entry",entry);var et=new Cursor(entry.Body);et.Take("const wchar_t * $section ; const wchar_t * $key ; const wchar_t * $value ;");et.End();
            var c=new Cursor(save.Body);c.Take("std :: lock_guard $guard ( $lock ) ; if ( $path . empty ( ) || ! $path . is_absolute ( ) ) return false ; const auto $temp = $path . wstring ( ) + $L_prefix + std :: to_wstring ( GetCurrentProcessId ( ) ) + $L_sep + std :: to_wstring ( GetCurrentThreadId ( ) ) + $L_suffix ; const auto $file = CreateFileW ( $temp . c_str ( ) , GENERIC_WRITE , 0 , nullptr , CREATE_NEW , FILE_ATTRIBUTE_NORMAL , nullptr ) ; if ( $file == INVALID_HANDLE_VALUE ) return false ; CloseHandle ( $file ) ; struct $Cleanup { const wchar_t * $cleanupPath ; ~ $Cleanup ( ) { SetFileAttributesW ( $cleanupPath , FILE_ATTRIBUTE_NORMAL ) ; DeleteFileW ( $cleanupPath ) ; } } $cleanup { $temp . c_str ( ) } ; const bool $existed = GetFileAttributesW ( $path . c_str ( ) ) != INVALID_FILE_ATTRIBUTES ; std :: vector < char > $before , $now ; if ( $existed && ( ! $bytes ( $path , $before ) || ! CopyFileW ( $path . c_str ( ) , $temp . c_str ( ) , FALSE ) ) ) return false ; for ( const auto & $e : $entries ) if ( ! WritePrivateProfileStringW ( $e . $section , $e . $key , $e . $value , $temp . c_str ( ) ) ) return false ; WritePrivateProfileStringW ( nullptr , nullptr , nullptr , $temp . c_str ( ) ) ; const auto $staged = CreateFileW ( $temp . c_str ( ) , GENERIC_WRITE , FILE_SHARE_READ , nullptr , OPEN_EXISTING , 0 , nullptr ) ; if ( $staged == INVALID_HANDLE_VALUE ) return false ; const bool $flushed = FlushFileBuffers ( $staged ) != FALSE ; CloseHandle ( $staged ) ; if ( ! $flushed ) return false ; if ( $existed ? ( ! $bytes ( $path , $now ) || $before != $now ) : GetFileAttributesW ( $path . c_str ( ) ) != INVALID_FILE_ATTRIBUTES ) return false ; const bool $result = MoveFileExW ( $temp . c_str ( ) , $path . c_str ( ) , MOVEFILE_REPLACE_EXISTING | MOVEFILE_WRITE_THROUGH ) != FALSE ; if ( $result ) WritePrivateProfileStringW ( nullptr , nullptr , nullptr , $path . c_str ( ) ) ; return $result ;");c.End();
            if(c["path"]!=h["path"]||c["entries"]!=h["entries"]||new[]{"section","key","value"}.Any(k=>c[k]!=et[k]))throw new Open("SaveParameterOrEntryBinding");
            Distinct(c,"guard","lock","path","temp","file","cleanup","existed","before","now","staged","flushed","result","entries");
            if(new[]{c["L_prefix"],c["L_sep"],c["L_suffix"]}.Any(l=>l.Length is <1 or >32||l.IndexOfAny(['/', '\\', ':'])>=0))throw new Open("UnboundedTemporaryDestination");
            ProveGlobalMutex(session,p,save,c["lock"]);
            var bytes=Resolve(c["bytes"],save.Scope);Role(p,"Bytes",bytes);var bh=new Cursor(bytes.Header);bh.Take("inline? bool $fn ( const std :: filesystem :: path & $path , std :: vector < char > & $value )");bh.End();var b=new Cursor(bytes.Body);b.Take("std :: ifstream $in ( $path , std :: ios :: binary ) ; if ( ! $in ) return false ; $value . assign ( std :: istreambuf_iterator < char > ( $in ) , { } ) ; return ! $in . bad ( ) ;");b.End();if(b["path"]!=bh["path"]||b["value"]!=bh["value"])throw new Open("BytesParameterBinding");
            p.Properties["Effects"]="Lock;absoluteGuard;exclusiveTemp;copyOriginalIfPresent;allEntriesToTemp;profileFlush;fileFlush;originalUnchangedGuard;replaceMove;profileFlushOnSuccess;returnMoveResult;RAIITempCleanup";
            p.Properties["TempNaming"]=c["L_prefix"]+"PID"+c["L_sep"]+"TID"+c["L_suffix"];p.Properties["Limits"]="Normal-return source order only;not global filesystem atomicity or no-exception proof";
        });
        Run("Storage.Store",p=>{
            Depend(p,"Storage.Current","Storage.State","Storage.Save");Role(p,"Store",store!);var h=new Cursor(store!.Header);h.Take("inline? void $fn ( const $O & $arg , const std :: wstring & $value )");h.End();var c=new Cursor(store.Body);
            c.Take("$failed ( ) = ! $ns :: $save ( $backend :: $dir ( ) / $L_file , { { $arg . $section , $arg . $key , $value . c_str ( ) } } ) ; if ( $failed ( ) ) return ; $current ( $arg ) = $value ; $changed ( ) = true ;");c.End();
            if(c["arg"]!=h["arg"]||c["value"]!=h["value"]||c["section"]!=section||c["key"]!=key||c["L_file"]!=output["Storage.Current"].Properties["File"]||h["O"]!=optionType)throw new Open("StoreReaderFieldOrFileBinding");
            if(Resolve(c["current"],scope)!=current||Resolve(c["failed"],scope)!=functions["Failed"]||Resolve(c["changed"],scope)!=functions["Changed"]||Resolve(c["backend"]+"::"+c["dir"],scope)!=functions["Directory"]||Resolve(c["ns"]+"::"+c["save"],scope)!=functions["Save"])throw new Open("StoreDependencyBinding");
            p.Properties["Effects"]="SaveFailed=!Save(sameDirectory,sameFile,Option.section,Option.key,parameterWideValue);ifFailedReturn;Current(sameOption)=sameValue;Changed=true";p.Properties["Failure"]="CacheAndChangedNotWrittenOnSaveFalse";p.Properties["Scope"]="ThisStoreCallOnly;otherCurrentReferenceConsumersAndConcurrencyNotProven";
        });
        AnalyzePresentation(session,output,functions,flows,optionType,scope,choices,count,minimum,maximum,choiceValue,Role,Resolve,Run,Depend);
        Run("Application.Lifecycle",p=>{
            p.Properties["CacheObservation"]="CurrentReturnsMutableReference;StoreUpdatesAfterSaveSuccess";
            if(current is not null){var possible=session.Index.Calls.Where(c=>c.Name.Split("::").Last()==current.Name&&c.Owner!=store&&c.Owner!=current).Take(64).ToArray();p.Properties["PossibleCurrentConsumers"]=possible.Length.ToString(CultureInfo.InvariantCulture);foreach(var c in possible)if(c.Owner is {} owner)p.References.Add(session.Function(owner));}
            p.Unresolved.Add("StartupLiveConsumerEventOrderAndConcurrentCacheAccessNotProven");p.Unresolved.Add("NamedCustomSettersAndRuntimePrerequisitesRequireSeparateContract");
        });
        return new(Epoch,session.InputIdentity,declarations,output.Values.ToImmutableArray(),flows.ToImmutableArray(),session.ParseCount);
    }
    private static void ProveGlobalMutex(ReviewAnalysisSession session,Proof proof,CppBlock save,string name){
        // A bounded namespace-member walk over already indexed tokens, not a second source parser.
        // A matching spelling inside a class/function or another namespace cannot satisfy the binding.
        var matches=new List<(string Scope,CppToken[] Tokens)>();
        void Members(CppToken[] tokens,string scope,int depth){
            if(depth>16)throw new Open("MutexScopeDepth");var start=0;
            for(var i=0;i<tokens.Length;i++){
                session.Index.Budget.Check();if(tokens[i].Text.StartsWith('#')){if(i==start)start++;continue;}
                if(tokens[i].Text==";"){
                    var member=tokens[start..(i+1)];if(member.Any(t=>t.Text==name))matches.Add((scope,member));start=i+1;continue;
                }
                if(tokens[i].Text!="{")continue;
                var end=CppContractIndex.Matching(tokens,i);if(end<0)throw new Open("MutexScopeIncomplete");
                var header=tokens[start..i];if(header.Length>1&&header[0].Text=="namespace"&&header.Skip(1).All(t=>t.Identifier||t.Text=="::")){
                    var local=string.Concat(header.Skip(1).Select(t=>t.Text));Members(tokens[(i+1)..end],scope.Length==0?local:scope+"::"+local,depth+1);
                }else if(header.Any(t=>t.Text==name))matches.Add((scope,header));
                i=end;start=end+1;if(start<tokens.Length&&tokens[start].Text==";"){start++;i++;}
            }
        }
        foreach(var doc in session.Index.Documents.Values.Where(d=>d.Any(t=>t.Text==name)))Members(doc,"",0);
        var relevant=matches.Where(m=>m.Scope==save.Scope).ToArray();
        if(relevant.Length!=1||!Cursor.Try(relevant[0].Tokens,"inline std :: mutex $lock ;",out var declaration)||declaration["lock"]!=name)throw new Open("MissingOrAmbiguousWriteMutex");
        var source=relevant[0].Tokens;if(source.Any(t=>t.Conditions.Length>0)||session.Index.Macros.ContainsKey(name)||session.Index.ObjectMacros.Contains(name))throw new Open("MutexBuildOrMacroBinding");
        proof.References.Add(session.Region(source[0].Source,source[^1].Source,"NamespaceMutexDeclaration"));
    }
    private static void Distinct(Cursor c,params string[] names){if(names.Select(n=>c[n]).Distinct(StringComparer.Ordinal).Count()!=names.Length)throw new Open("LocalRoleCollision");}
    private sealed class Cursor(CppToken[] tokens)
    {
        private int at;private readonly Dictionary<string,string> bindings=new(StringComparer.Ordinal);
        internal string this[string name]=>bindings.TryGetValue(name,out var value)?value:throw new Open("UnboundRole:"+name);
        internal int Number(string name)=>int.Parse(this[name],CultureInfo.InvariantCulture);
        internal void Set(string name,string value)=>bindings[name]=value;
        internal bool Peek(string word)=>at<tokens.Length&&tokens[at].Text==word;
        internal bool TryTake(string shape){var saved=at;var old=bindings.ToArray();try{Take(shape);return true;}catch(Open){at=saved;bindings.Clear();foreach(var pair in old)bindings.Add(pair.Key,pair.Value);return false;}}
        internal string Float(string name)=>this[name];
        internal static bool Try(CppToken[] tokens,string shape,out Cursor cursor){cursor=new(tokens);try{cursor.Take(shape);cursor.End();return true;}catch(Open){return false;}}
        internal void Take(string shape){foreach(var part in shape.Split(' ',StringSplitOptions.RemoveEmptyEntries)){
            if(part.Length>1&&part.EndsWith('?')){if(Peek(part[..^1]))at++;continue;}if(at>=tokens.Length)throw new Open("MissingOperation:"+part);var token=tokens[at++];
            if(!part.StartsWith('$')){if(token.Text!=part)throw new Open("UnsupportedOperation:"+part+":"+token.Text);continue;}
            var name=part[1..];string value;
            if(name.StartsWith("L_",StringComparison.Ordinal)){if(token.Literal is null||!token.Text.StartsWith("L\"",StringComparison.Ordinal))throw new Open("WideLiteralRole");value=token.Literal;}
            else if(name.StartsWith("S_",StringComparison.Ordinal)){if(token.Literal is null||!token.Text.StartsWith('"'))throw new Open("TextLiteralRole");value=token.Literal;}
            else if(name.StartsWith("F_",StringComparison.Ordinal)){var number=token.Text.TrimEnd('f','F');if(!decimal.TryParse(number,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var v)||v<0||v>1000000)throw new Open("FiniteVisualScalarRole");value=token.Text;}
            else if(name.StartsWith("N_",StringComparison.Ordinal)){if(token.Text.Length>1&&token.Text[0]=='0'||!int.TryParse(token.Text,NumberStyles.None,CultureInfo.InvariantCulture,out _))throw new Open("IntegerRole");value=token.Text;}
            else {if(!token.Identifier||token.Text is "return" or "if" or "true" or "false" or "nullptr")throw new Open("IdentifierRole:"+name+":"+token.Text);value=token.Text;}
            if(bindings.TryGetValue(name,out var previous)&&previous!=value)throw new Open("RoleBindingChanged:"+name);bindings[name]=value;
        }}
        internal CppToken[] Rest(){var rest=tokens[at..];at=tokens.Length;return rest;}
        internal CppToken[] TakeStatement()
        {
            var end=Array.FindIndex(tokens,at,t=>t.Text==";");
            if(end<0)throw new Open("UnterminatedIndexedTransferStatement");
            var statement=tokens[at..(end+1)];
            at=end+1;
            return statement;
        }
        internal void End(){if(at!=tokens.Length)throw new Open("UnconsumedEffect:"+tokens[at].Text);}
    }
}
