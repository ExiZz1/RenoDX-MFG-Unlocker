using System.Collections.Immutable;
using System.Text;
using System.Text.Json;

namespace RenoDXMfgUnlocker;

/// <summary>Conditional local predicate/latch observations, NOT a completed runtime/timing boundary.</summary>
internal static class ActivationWantedBoundary
{
    internal const string Epoch="activation-wanted-observation-v1";
    private sealed class Open(string reason):Exception(reason);
    internal static T Analyze<T>(ReviewAnalysisSession session,BoundaryRequest request,Func<string,ImmutableArray<BoundaryFact>,ImmutableArray<string>,ImmutableArray<ImmutableArray<string>>,T> create)
    {
        var facts=new List<BoundaryFact>();var open=new HashSet<string>(StringComparer.Ordinal);string? localIdentity=null;var consumers=new List<string>();
        void Fact(string category,string detail,params SemanticSourceWitness[] witnesses)=>facts.Add(new(category,EvidencePolicy.Id(Encoding.UTF8.GetBytes(category+":"+detail)),detail,witnesses.ToImmutableArray()));
        try{
            session.Index.Budget.Check();if(request.Roots.Length!=3)throw new Open("WantedAndTwoBackendRootsRequired");
            var root=request.Roots[0];var found=(root.Symbol.Contains("::",StringComparison.Ordinal)?session.Symbols[root.Symbol.TrimStart(':')]:session.Names[root.Symbol]).Where(f=>root.Member is null||f.Source.File==root.Member).ToArray();
            if(found.Length!=1)throw new Open("MissingOrAmbiguousWantedRoot");var wanted=found[0];
            if(wanted.Header.Concat(wanted.Body).Any(t=>t.Conditions.Length!=0||t.Text.StartsWith('#'))||wanted.Body.Length>400)throw new Open("WantedBuildConditionOrBudget");
            var h=new Cursor(wanted.Header);h.Take("inline? bool $fn ( )");h.End();
            var c=new Cursor(Nonzero(wanted.Body));
            c.Take("static const bool $latch = [ ] { const auto $ini = $ns :: $directory ( ) / $L_file ; return $ns :: $reader ( ) == $ns :: $kind :: $native && ( GetPrivateProfileIntW ( $L_firstSection , $L_firstKey , $N_firstDefault , $ini . c_str ( ) ) || GetPrivateProfileIntW ( $L_secondSection , $L_secondKey , $N_secondDefault , $ini . c_str ( ) ) ) ; } ( ) ; return $latch ;");c.End();
            var identifiers=wanted.Header.Concat(wanted.Body).Where(t=>t.Identifier).Select(t=>t.Text).ToHashSet(StringComparer.Ordinal);
            if(session.Index.ObjectMacros.Any(identifiers.Contains)||session.Index.Macros.Keys.Any(identifiers.Contains))throw new Open("WantedMacroBinding");
            if(new[]{c["latch"],c["ini"]}.Distinct().Count()!=2||new[]{c["latch"],c["ini"]}.Any(n=>n is "GetPrivateProfileIntW" or "std"||n==c["ns"]))throw new Open("WantedLocalBindingCollision");
            if(session.Functions.Any(f=>f.Name=="GetPrivateProfileIntW"))throw new Open("WantedShadowedProfileApi");
            // Already inside the session's Observe lease. Fresh sub-proof reuses its index/witnesses;
            // reentering Observe here would deadlock its non-recursive semaphore.
            var backend=IslandObservation.FromSession(session,new("Hosted.Backend.PreferenceReader",BoundaryAdapter.BackendPreferenceReader,[request.Roots[1],request.Roots[2]]));
            if(!backend.Closure.Complete)throw new Open("BackendSourceBoundaryOpen:"+string.Join(";",backend.Closure.OpenCriticalLinks));
            CppBlock Resolve(string name){
                var parts=wanted.Scope.Split("::",StringSplitOptions.RemoveEmptyEntries);
                for(var n=parts.Length;n>=0;n--){var prefix=string.Join("::",parts.Take(n));var values=session.Symbols[(prefix.Length==0?"":prefix+"::")+name].ToArray();if(values.Length==1)return values[0];if(values.Length>1)throw new Open("AmbiguousWantedBackendBinding");}
                throw new Open("MissingWantedBackendBinding");
            }
            var read=Resolve(c["ns"]+"::"+c["reader"]);var dir=Resolve(c["ns"]+"::"+c["directory"]);
            bool HasRole(string role,CppBlock f)=>backend.Closure.Inventory.Any(i=>i.Category=="Function"&&i.Detail==role+"="+ReviewAnalysisSession.Symbol(f));
            if(!HasRole("Read",read)||!HasRole("Directory",dir)||read.Scope!=dir.Scope)throw new Open("WantedBackendDependencyMismatch");
            var enumName=read.Scope+"::"+c["kind"]+"::"+c["native"];
            if(!session.Index.Constants.TryGetValue(enumName,out var enumTokens))throw new Open("WantedEnumBindingUnknown");
            var native=session.Index.Constant(enumTokens);if(native is null)throw new Open("WantedEnumValueUnknown");
            if(long.Parse(c["N_firstDefault"],System.Globalization.CultureInfo.InvariantCulture)>int.MaxValue||long.Parse(c["N_secondDefault"],System.Globalization.CultureInfo.InvariantCulture)>int.MaxValue)throw new Open("WantedDefaultConversion");
            var descriptor=new{Epoch,BackendSourceFact=backend.Closure.Identity,File=c["L_file"],SavedBackendTest=native,First=new{Section=c["L_firstSection"],Key=c["L_firstKey"],Default=c["N_firstDefault"]},Second=new{Section=c["L_secondSection"],Key=c["L_secondKey"],Default=c["N_secondDefault"]},EvaluationOrder="Directory;Read;FirstNonzeroOrShortCircuitedSecondNonzero",LatchSyntax="StaticConstBool.EmptyCaptureInitializer.ReturnLocalByValue"};
            localIdentity=EvidencePolicy.Id(JsonSerializer.SerializeToUtf8Bytes(descriptor));
            Fact("ConditionalPredicateDescriptor",JsonSerializer.Serialize(descriptor),session.Function(wanted));Fact("LocalDescriptorIdentity",localIdentity);
            Fact("SourceDependency","BackendSourceFact="+backend.Closure.Identity+";CertificateStatus=PendingAuthenticOwnerVerifier",session.Function(read),session.Function(dir));
            Fact("LatchSourceShape","Function-local static const bool; initialization can be retried after exception; no normal-call recomputation after successful initialization",session.Function(wanted));
            Fact("Assumption","Cxx.LocalStatic.InitializationOnFirstPass.SuccessCaching.ExceptionRetry.NoRecursiveInitialization.v1");
            Fact("Assumption","Win32.ProfileInt.UINT32.NonAtomicSeparateReads.v1");
            foreach(var call in session.Index.Calls.Where(call=>call.Owner!=wanted&&call.Name.Split("::").Last()==wanted.Name)){
                session.Index.Budget.Check();if(session.Functions.Any(f=>f.Header.Any(t=>t.Source==call.Source)))continue;var owner=call.Owner;
                if(owner is null){open.Add("UnresolvedWantedConsumerBinding");Fact("UnresolvedConsumer",call.Name,session.Region(call.Source,call.End??call.Source,"UnresolvedConsumerReference"));continue;}
                // Resolve lexical source symbols, not just the shared spelling Wanted. Unknown aliases
                // remain open; an unrelated Vulkan/diagnostics function cannot invalidate this island.
                CppBlock[] bindings=[];var absolute=call.Name.StartsWith("::",StringComparison.Ordinal);var name=call.Name.TrimStart(':');
                var scopes=owner.Scope.Split("::",StringSplitOptions.RemoveEmptyEntries);
                for(var n=absolute?0:scopes.Length;n>=0;n--){var prefix=string.Join("::",scopes.Take(n));bindings=session.Symbols[(prefix.Length==0?"":prefix+"::")+name].ToArray();if(bindings.Length>0)break;}
                var witness=session.Function(owner);
                if(bindings.Length==1&&bindings[0]!=wanted){Fact("ExcludedOtherConsumer",ReviewAnalysisSession.Symbol(owner)+" -> "+ReviewAnalysisSession.Symbol(bindings[0]),witness);continue;}
                if(bindings.Length!=1){open.Add("UnresolvedWantedConsumerBinding");Fact("UnresolvedConsumer",call.Name,witness);}
                consumers.Add(ReviewAnalysisSession.Symbol(owner)+":"+witness.TokenIdentity);
                Fact("PossibleConsumer",(bindings.Length==1?"ResolvedDirectSymbol:":"UnresolvedSymbol:")+ReviewAnalysisSession.Symbol(owner)+" calls "+call.Name,witness);
            }
            foreach(var header in session.Index.Documents[wanted.Source.File].Where(t=>t.Text.StartsWith("#include",StringComparison.Ordinal)))Fact("RequiredHeaderContext",header.Text);
            Fact("Exclusion","NoInitializationSuccessLoadedModulesFrameGenerationOrOperationalPermission");
            open.Add("ExternalHeaderAndNamespaceBindingClosureNotEstablished");
            open.Add("ActualThreadSafeStaticBuildContextUnknown");
            open.Add("FirstInvocationAndConsumerEventOrderNotProven");
            // Legacy reason ID denotes certificate authentication, not the separate unsigned human decision.
            open.Add("BackendOwnerApprovalStillPending");
        }catch(Open e){open.Add(e.Message);}
        catch(Exception e)when(e is InvalidOperationException or FormatException or OverflowException or ArgumentException){open.Add("UnsupportedWantedStructure:"+e.GetType().Name);}
        var id=EvidencePolicy.Id(JsonSerializer.SerializeToUtf8Bytes(new{Epoch,request.Island,Local=localIdentity,Consumers=consumers.Order(StringComparer.Ordinal).ToArray(),Open=open.Order(StringComparer.Ordinal).ToArray()}));
        return create(id,facts.ToImmutableArray(),open.Order(StringComparer.Ordinal).ToImmutableArray(),[]);
    }
    // Native integer reads are used in Boolean contexts here. Remove explicit !=0 without changing
    // the order or number of evaluations; never commute the two separate profile API calls.
    private static CppToken[] Nonzero(CppToken[] tokens){
        var output=new List<CppToken>();
        for(var i=0;i<tokens.Length;i++){
            var reverse=i+3<tokens.Length&&tokens[i].Text=="0"&&tokens[i+1].Text=="!="&&tokens[i+2].Text=="GetPrivateProfileIntW";
            var begin=reverse?i+2:i;
            if(begin+1<tokens.Length&&tokens[begin].Text=="GetPrivateProfileIntW"&&tokens[begin+1].Text=="("){
                var end=CppContractIndex.Matching(tokens,begin+1);if(end<0)throw new Open("ProfileCallExtent");output.AddRange(tokens[begin..(end+1)]);
                i=end;if(!reverse&&i+2<tokens.Length&&tokens[i+1].Text=="!="&&tokens[i+2].Text=="0")i+=2;continue;
            }
            output.Add(tokens[i]);
        }return output.ToArray();
    }
    private sealed class Cursor(CppToken[] tokens)
    {
        private int at;private readonly Dictionary<string,string> values=new(StringComparer.Ordinal);
        internal string this[string key]=>values[key];
        internal void Take(string pattern){foreach(var part in pattern.Split(' ',StringSplitOptions.RemoveEmptyEntries)){
            if(part.EndsWith('?')){if(at<tokens.Length&&tokens[at].Text==part[..^1])at++;continue;}
            if(at>=tokens.Length)throw new Open("WantedStatementMissing");var t=tokens[at++];
            if(!part.StartsWith('$')){if(t.Text!=part)throw new Open("UnsupportedWantedOperation:"+t.Text);continue;}
            var key=part[1..];string value;
            if(key.StartsWith("L_",StringComparison.Ordinal)){if(t.Literal is null||!t.Text.StartsWith("L\"",StringComparison.Ordinal))throw new Open("WantedWideLiteral");value=t.Literal;}
            else if(key.StartsWith("N_",StringComparison.Ordinal)){if(!t.Text.All(char.IsAsciiDigit)||t.Text.Length==0||t.Text.Length>1&&t.Text[0]=='0')throw new Open("WantedDecimalLiteral");value=t.Text;}
            else{if(!t.Identifier||t.Text is "static" or "const" or "auto" or "bool" or "return" or "if" or "switch" or "while" or "namespace")throw new Open("WantedIdentifierBinding");value=t.Text;}
            if(values.TryGetValue(key,out var previous)&&previous!=value)throw new Open("WantedRoleBinding");values[key]=value;
        }}
        internal void End(){if(at!=tokens.Length)throw new Open("UnconsumedWantedEffect");}
    }
}
