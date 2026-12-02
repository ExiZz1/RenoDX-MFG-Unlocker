using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;

namespace RenoDXMfgUnlocker;

internal static partial class SettingsContractValidator
{
    // Finite source-effect templates, not a renderer emulator. ImGui's documented normal-return
    // rendering operations are an explicit external assumption; source-owned calls are closed below.
    private static ImmutableArray<SettingsMechanismObservation> ConsumerBoundaries(ReviewAnalysisSession session,SettingsContractObservations storage)
    {
        var results=new List<SettingsMechanismObservation>();var refs=new List<SemanticSourceWitness>();
        CppBlock Unique(IEnumerable<CppBlock> candidates,string reason){var found=candidates.Take(2).ToArray();return found.Length==1?found[0]:throw new Open(reason);}
        var assumptions=new[]{"ImGui.StandardRenderingApi.NormalReturns.NoHooksOrSourceOverrides.v1","NativeWindowsCpp.ValidStandardTypes.NoForcedHeaderOrMacroInjection.v1"};
        CppBlock Resolve(string name,string scope){
            var all=session.Index.Blocks.Where(b=>b.Kind=="function"||b.Header.FirstOrDefault()?.Text=="template").ToArray();
            string Name(CppBlock b){var n=Array.FindIndex(b.Header,t=>t.Text=="(");return n>0?b.Header[n-1].Text:b.Name;}
            var parts=scope.Split("::",StringSplitOptions.RemoveEmptyEntries);
            for(var n=parts.Length;n>=0;n--){var owner=string.Join("::",parts.Take(n));var qualified=(owner.Length==0?"":owner+"::")+name;
                var found=all.Where(b=>(b.Scope.Length==0?"":b.Scope+"::")+Name(b)==qualified).ToArray();
                if(found.Length>1)throw new Open("AmbiguousConsumerSymbol:"+name);if(found.Length==1)return found[0];
                var imports=UsingImports(session,owner,name);if(imports.Length>1)throw new Open("AmbiguousConsumerUsing:"+name);
                if(imports.Length==1){var target=(owner.Length==0?"":owner+"::")+imports[0];var imported=all.Where(b=>b.Scope+"::"+Name(b)==target).ToArray();if(imported.Length==1)return imported[0];throw new Open("UnresolvedConsumerUsing:"+name);}
            }throw new Open("UnresolvedConsumerSymbol:"+name);
        }
        Cursor Body(CppBlock f){
            if(f.Body.Length>2400||f.Header.Concat(f.Body).Any(t=>t.Conditions.Length>0||t.Text.StartsWith('#')))throw new Open("ConsumerBuildOrSize:"+f.Name);
            if(session.Diagnostics[f.Source.File].Any(d=>d.Source.Line>=f.Header[0].Source.Line&&d.Source.Line<=(f.End?.Line??f.Source.Line)))throw new Open("ConsumerParseDiagnostic:"+f.Name);
            var tokens=f.Header.Concat(f.Body).ToArray();
            if(tokens.Where((t,i)=>session.Index.ObjectMacros.Contains(t.Text)||session.Index.Macros.ContainsKey(t.Text)&&i+1<tokens.Length&&tokens[i+1].Text=="(").Any())throw new Open("ConsumerMacro:"+f.Name);
            refs.Add(session.Region(f.Header[0].Source,f.End??f.Source,"ConsumerEffectRegion"));return new(f.Body);
        }
        Cursor Match(CppBlock f,string header,string body){var h=new Cursor(f.Header);h.Take(header);h.End();var b=Body(f);foreach(var parameter in new[]{"id","value","text","key","language","title","description","control","count","labels","Str","Language"}){try{b.Set(parameter,h[parameter]);}catch(Open){}}b.Take(body);b.End();return b;}
        Cursor AggregateHeader(CppAggregate aggregate,string shape){
            var tokens=session.Index.Documents[aggregate.Source.File].Where(t=>t.Source.Line==aggregate.Source.Line&&t.Source.Column<aggregate.Source.Column).ToArray();
            if(tokens.Any(t=>t.Conditions.Length>0||session.Index.ObjectMacros.Contains(t.Text)))throw new Open("ConditionalOrMacroDataDeclaration");
            var c=new Cursor(tokens);c.Take(shape);c.End();refs.Add(session.Region(tokens[0].Source,aggregate.Value.LastOrDefault()?.Source??aggregate.Source,"TypedConsumerData"));return c;
        }
        CppAggregate Data(string name,string scope){var a=session.Index.Aggregates.Where(a=>a.Name==name&&a.Scope==scope).ToArray();if(a.Length!=1||a[0].Conditions.Length>0)throw new Open("AmbiguousConsumerData:"+name);return a[0];}
        void Observe(string id,Action<SortedDictionary<string,string>> action){refs.Clear();var p=new SortedDictionary<string,string>(StringComparer.Ordinal);var open=new List<string>();var dependencies=id switch{"Consumer.Wrapper.ConfigurationEffects"=>new[]{"Consumer.TextLookup.ConfigurationEffects"},"Consumer.Segmented.ConfigurationEffects"=>new[]{"Consumer.Toggle.ConfigurationEffects"},_=>Array.Empty<string>()};try{
                foreach(var dependency in dependencies){var required=results.Single(r=>r.Id==dependency);refs.AddRange(required.References);if(!required.Complete)throw new Open("NeedsConsumerEvidence:"+dependency);p["DependencyIdentity:"+dependency]=required.SemanticIdentity!;}
                if(session.Functions.Any(f=>f.Scope=="ImGui"||f.Scope.EndsWith("::ImGui",StringComparison.Ordinal))||session.Index.Blocks.Any(b=>b.Name is "ImVec2" or "ImVec4"))throw new Open("SourceOwnedRenderingApiOverride");
                action(p);
            }catch(Open e){open.Add(e.Message);}
            var complete=open.Count==0;if(refs.Distinct().Count()>128){open.Add("ConsumerReferenceBudget");complete=false;}results.Add(new(id,complete?SettingsProofState.ProvenUnderAssumptions:SettingsProofState.Incomplete,complete?EvidencePolicy.Id(JsonSerializer.SerializeToUtf8Bytes(new{Epoch="consumer-isolation-v1",id,Properties=p,Assumptions=assumptions})):null,p.ToImmutableSortedDictionary(StringComparer.Ordinal),dependencies.ToImmutableArray(),refs.Distinct().Take(128).ToImmutableArray(),open.ToImmutableArray(),assumptions.ToImmutableArray()));
        }
        var current=storage.Mechanism("Storage.Current").References.FirstOrDefault(r=>r.Role=="FunctionDefinition");
        var root=current is null?null:session.Functions.FirstOrDefault(f=>f.Header[0].Source==current.Start);
        string scope=root?.Scope??"";
        Observe("Consumer.TextLookup.ConfigurationEffects",p=>{
            var draw=Unique(session.Functions.Where(f=>f.Scope==scope&&Cursor.Try(f.Header,"inline? void $fn ( const $O & $arg )",out _)),"ConsumerRootUnknownOrAmbiguous");
            var d=Body(draw);d.Take("ImGui :: PushID ( & $arg ) ; $wrapper ( $S_id , $translator (");
            var t=Resolve(d["translator"],scope);var tBody=Body(t);var th=new Cursor(t.Header);th.Take("inline? const char * $fn ( $Type $key )");th.End();tBody.Set("key",th["key"]);tBody.Take("return $lookup ( $effective ( ) , $key ) ;");tBody.End();
            var lookup=Resolve(tBody["lookup"],t.Scope);var effective=Resolve(tBody["effective"],t.Scope);
            var lookupBody=Match(lookup,"inline? const char * $fn ( $Language $language , $Str $key )","const auto $index = static_cast < size_t > ( $key ) ; if ( $index >= static_cast < size_t > ( $Str :: $count ) ) return $S_empty ; const auto $table = static_cast < size_t > ( $language ) ; const char * $text = $table < std :: size ( $tables ) ? $tables [ $table ] [ $index ] : nullptr ; return $text != nullptr && $text [ 0 ] != '\\0' ? $text : $english [ $index ] ;");
            var eh=new Cursor(effective.Header);eh.Take("inline? $Language $fn ( )");eh.End();var e=Body(effective);e.Take("return static_cast < $Language > ( $state . load ( std :: memory_order_relaxed ) ) ;");e.End();if(e["Language"]!=eh["Language"])throw new Open("LanguageReturnBinding");
            if(th["Type"]!=lookupBody["Str"]||e["Language"]!=lookupBody["Language"])throw new Open("TextLookupTypeBinding");
            foreach(var type in new[]{lookupBody["Str"],lookupBody["Language"]}){
                var enums=session.Index.Blocks.Where(b=>b.Kind=="enum"&&b.Name==type&&b.Scope==lookup.Scope).ToArray();
                if(enums.Length!=1||enums[0].Header.Concat(enums[0].Body).Any(t=>t.Conditions.Length>0||t.Text.StartsWith('#')||session.Index.ObjectMacros.Contains(t.Text)))throw new Open("ConsumerIntegralEnumTypeNotBound:"+type);
                var header=new Cursor(enums[0].Header);if(!header.TryTake("enum class $type : unsigned")){header=new(enums[0].Header);header.Take("enum class $type : int");}header.End();
                refs.Add(session.Region(enums[0].Header[0].Source,enums[0].End??enums[0].Source,"IntegralConsumerEnumType"));
            }
            var at=Array.FindIndex(lookup.Body,t=>t.Text==lookupBody["Str"]);if(at<0||at+2>=lookup.Body.Length||!int.TryParse(session.Index.Constant(lookup.Body[at..(at+3)],lookup.Scope),out var textCount)||textCount is <1 or >2048)throw new Open("TextOrdinalBoundUnknown");
            var state=Data(e["state"],effective.Scope);var sh=AggregateHeader(state,"inline std :: atomic < int > $state");if(sh["state"]!=e["state"])throw new Open("LanguageStateBinding");var initial=new Cursor(state.Value);initial.Take("static_cast < int > ( $Language :: $default )");initial.End();if(initial["Language"]!=e["Language"]||session.Index.Blocks.Any(b=>b.Scope=="std"&&b.Name=="atomic"))throw new Open("LanguageAtomicTypeUnresolved");
            var tables=Data(lookupBody["tables"],lookup.Scope);AggregateHeader(tables,"inline constexpr const char * const * $table [ ] =");
            var tableNames=CppContractIndex.Split(tables.Value);if(tableNames.Length is <1 or >32||tableNames.Any(v=>v.Length!=1||!v[0].Identifier))throw new Open("TextTableInitializerOutsideSubset");
            foreach(var name in tableNames.Select(t=>t[0].Text).Append(lookupBody["english"]).Distinct()){
                var array=Data(name,lookup.Scope);AggregateHeader(array,"inline constexpr const char * $array [ ] =");var payload=array.Value;
                if(payload.Length==1&&payload[0].Text.StartsWith("#include \"",StringComparison.Ordinal)){
                    var relative=JsonSerializer.Deserialize<string>(payload[0].Text[9..])??"";if(relative.Contains('\\')||relative.Split('/').Any(s=>s is ".." or "." or ""))throw new Open("UnsafeTextInclude");var path=string.Join('/',array.Source.File.Split('/').SkipLast(1).Append(relative));if(!session.Index.Documents.TryGetValue(path,out payload!))throw new Open("MissingTextPayload");
                }
                if(payload.Length==0||payload.Any(t=>t.Conditions.Length>0||t.Text!=","&&!t.Text.StartsWith('"'))||session.Diagnostics[payload[0].Source.File].Any(d=>d.Code!="UnsupportedEscape"))throw new Open("NonliteralTextPayload");
                if(CppContractIndex.Split(payload).Length!=textCount)throw new Open("TextTableOrdinalLengthMismatch");
                refs.Add(session.Region(payload[0].Source,payload[^1].Source,"LiteralTextDataOnlyNotDecodedMetadata"));
            }
            // Read-only lookup expressions and load; no interpretation of text as code or INI data.
            p["EffectScope"]="LanguageLoadAndConstTextLookupOnly;NoCurrentStoreOrIniCalls;labelsDoNotSupplyPrelaunchValues";
            p["Limit"]="NormalExecutionOfLookup;tablePayloadValidityAndRendererMemorySafetyAreNotFullUIProof";
            p["DataClosure"]="TypedAtomicIntLoad;constexprLiteralTablePointersAndStringPayloads;noCallableInitializers";
        });
        Observe("Consumer.Wrapper.ConfigurationEffects",p=>{
            var candidates=session.Index.Blocks.Where(f=>Cursor.Try(f.Header,"template < class $F > void $fn ( const char * $id , const char * $title , const char * $description , $F $control )",out _)&&scope.StartsWith(f.Scope+"::",StringComparison.Ordinal)).ToArray();if(candidates.Length!=1)throw new Open("WrapperTemplateBinding");
            var f=candidates[0];var c=Body(f);var h=new Cursor(f.Header);h.Take("template < class $F > void $fn ( const char * $id , const char * $title , const char * $description , $F $control )");h.End();foreach(var k in new[]{"id","title","description","control"})c.Set(k,h[k]);
            c.Take("const auto $label = [ & ] { ImGui :: AlignTextToFramePadding ( ) ; ImGui :: PushTextWrapPos ( ImGui :: GetCursorPosX ( ) + ( std :: max ) ( 1.f , ImGui :: GetContentRegionAvail ( ) . x ) ) ; ImGui :: TextUnformatted ( $title ) ; ImGui :: PopTextWrapPos ( ) ; $tooltip ( $description ) ; } ; if ( ImGui :: GetContentRegionAvail ( ) . x < ImGui :: GetFontSize ( ) * $F_width ) { $label ( ) ; ImGui :: SetNextItemWidth ( - 1 ) ; $control ( ) ; $tooltip ( $description ) ; return ; } if ( ImGui :: BeginTable ( $id , 2 , ImGuiTableFlags_SizingStretchSame | ImGuiTableFlags_NoPadOuterX ) ) { ImGui :: TableSetupColumn ( $translator ( $Str :: $settingText ) , ImGuiTableColumnFlags_WidthStretch ) ; ImGui :: TableSetupColumn ( $translator ( $Str :: $controlText ) , ImGuiTableColumnFlags_WidthStretch ) ; ImGui :: TableNextColumn ( ) ; $label ( ) ; ImGui :: TableNextColumn ( ) ; ImGui :: SetNextItemWidth ( - 1 ) ; $control ( ) ; $tooltip ( $description ) ; ImGui :: EndTable ( ) ; }");c.End();
            Match(Resolve(c["tooltip"],f.Scope),"inline? void $fn ( const char * $text )","if ( ! $text || ! $text [ 0 ] || ! ImGui :: IsItemHovered ( ImGuiHoveredFlags_ForTooltip | ImGuiHoveredFlags_AllowWhenDisabled ) ) return ; if ( ImGui :: BeginTooltip ( ) ) { ImGui :: PushTextWrapPos ( ImGui :: GetFontSize ( ) * $F_width ) ; ImGui :: TextUnformatted ( $text ) ; ImGui :: PopTextWrapPos ( ) ; ImGui :: EndTooltip ( ) ; }");
            var translator=Resolve(c["translator"],f.Scope);Body(translator);if(!results.Single(m=>m.Id=="Consumer.TextLookup.ConfigurationEffects").Complete)throw new Open("TranslatorEffectClosure");
            p["EffectScope"]="LayoutAndTooltipOnly;ControlInvokedOnlyInVisibleBranch;NoImplicitStore;ControlEffectsRemainSeparate";
        });
        Observe("Consumer.Toggle.ConfigurationEffects",p=>{
            var fs=session.Functions.Where(f=>f.Scope.Length>0&&scope.StartsWith(f.Scope+"::",StringComparison.Ordinal)&&Cursor.Try(f.Header,"inline? bool $fn ( const char * $id , bool & $value )",out _)).ToArray();if(fs.Length!=1)throw new Open("ToggleRoleBinding");
            // Do not certify the renderer tail by its name. A bounded effect screen below excludes
            // source-owned configuration access and records every open call/assignment dependency.
            var f=fs[0];var c=Body(f);c.Take("const float $height = ImGui :: GetFrameHeight ( ) * . 8f , $width = $height * 1.85f ; const float $y = ImGui :: GetCursorPosY ( ) ; ImGui :: SetCursorPosY ( $y + ( ImGui :: GetFrameHeight ( ) - $height ) * . 5f ) ; const auto $at = ImGui :: GetCursorScreenPos ( ) ; const bool $pressed = ImGui :: InvisibleButton ( $id , ImVec2 ( $width , $height ) ) ; if ( $pressed ) $value = ! $value ;");
            var h=new Cursor(f.Header);h.Take("inline? bool $fn ( const char * $id , bool & $value )");h.End();if(c["id"]!=h["id"]||c["value"]!=h["value"])throw new Open("ToggleArgumentBinding");
            c.Take("auto * $draw = ImGui :: GetWindowDrawList ( ) ; const bool $hovered = ImGui :: IsItemHovered ( ) ; const ImVec4 $track = $value ? $selected : $controlBg ; $draw -> AddRectFilled ( $at , ImVec2 ( $at . x + $width , $at . y + $height ) , ImGui :: GetColorU32 ( $track ) , $height * . 5f ) ; $draw -> AddRect ( $at , ImVec2 ( $at . x + $width , $at . y + $height ) , ImGui :: GetColorU32 ( $hovered ? $selectedLine : $line ) , $height * . 5f , 0 , $border ( ) * . 75f ) ; const float $radius = $height * . 5f - 3.f * $scale ( ) ; const float $cx = $value ? $at . x + $width - $height * . 5f : $at . x + $height * . 5f ; $draw -> AddCircleFilled ( ImVec2 ( $cx , $at . y + $height * . 5f ) , $radius , ImGui :: GetColorU32 ( $value ? $bright : ImVec4 ( . 42f , . 44f , . 47f , 1 ) ) ) ; return $pressed ;");c.End();
            Match(Resolve(c["scale"],f.Scope),"inline? float $fn ( )","return ImGui :: GetFontSize ( ) / $F_scale ;");
            var border=Resolve(c["border"],f.Scope);var b=Body(border);b.Take("return ( std :: max ) ( $F_low , $F_width * $scale ( ) ) ;");b.End();if(Resolve(b["scale"],border.Scope)!=Resolve(c["scale"],f.Scope))throw new Open("StyleHelperBinding");
            foreach(var name in new[]{"selected","controlBg","selectedLine","line","bright"}){
                var values=session.Index.Aggregates.Where(a=>a.Scope==f.Scope&&a.Name==c[name]).ToArray();if(values.Length!=1||values[0].Type!="ImVec4"||values[0].Conditions.Length>0||values[0].Value.Any(t=>t.Identifier)||!session.Source[values[0].Source.File].Split('\n')[values[0].Source.Line-1].Contains("constexpr",StringComparison.Ordinal))throw new Open("StyleGlobalNotConstant:"+c[name]);
                refs.Add(session.Region(values[0].Source,values[0].Value[^1].Source,"ConstantStyleInitializer"));
            }
            p["EffectScope"]="OnlyPressedBoolReferenceMutationAndLocalRendering;NoConfigurationOrCacheWrites";
        });
        Observe("Consumer.Segmented.ConfigurationEffects",p=>{
            var f=Unique(session.Functions.Where(f=>scope.StartsWith(f.Scope+"::",StringComparison.Ordinal)&&Cursor.Try(f.Header,"inline? bool $fn ( const char * $id , int & $value , const char * const * $labels , int $count )",out _)),"SegmentedRoleBinding");
            var h=new Cursor(f.Header);h.Take("inline? bool $fn ( const char * $id , int & $value , const char * const * $labels , int $count )");h.End();var c=Body(f);foreach(var name in new[]{"id","value","labels","count"})c.Set(name,h[name]);
            c.Take("ImGui :: PushID ( $id ) ; ImGui :: BeginGroup ( ) ; ImGui :: PushStyleVar ( ImGuiStyleVar_ItemSpacing , ImVec2 ( 0 , 0 ) ) ; ImGui :: PushStyleVar ( ImGuiStyleVar_FrameBorderSize , 0.f ) ; const float $available = ( std :: max ) ( 1.f , ImGui :: GetContentRegionAvail ( ) . x ) , $pad = ImGui :: GetStyle ( ) . FramePadding . x * 2.f ; float $widths [ 16 ] { } , $needed = 0.f ; for ( int $i = 0 ; $i < $count && $i < 16 ; ++ $i ) { $widths [ $i ] = ImGui :: CalcTextSize ( $labels [ $i ] , nullptr , true ) . x + $pad ; $needed += $widths [ $i ] ; } const float $extra = ( $available - $needed ) / float ( $count ) , $scale = $needed > $available ? $available / $needed : 1.f ; float $offsets [ 17 ] { } ; for ( int $i = 0 ; $i < $count && $i < 16 ; ++ $i ) { $widths [ $i ] = $extra > 0.f ? $widths [ $i ] + $extra : $widths [ $i ] * $scale ; $offsets [ $i + 1 ] = $offsets [ $i ] + $widths [ $i ] ; } const float $rounding = ImGui :: GetStyle ( ) . FrameRounding , $height = ImGui :: GetFrameHeight ( ) ; const auto $start = ImGui :: GetCursorScreenPos ( ) ; const ImVec2 $end ( $start . x + $offsets [ ( std :: min ) ( $count , 16 ) ] , $start . y + $height ) ; auto * $draw = ImGui :: GetWindowDrawList ( ) ; $draw -> AddRectFilled ( $start , $end , ImGui :: GetColorU32 ( ImGuiCol_FrameBg ) , $rounding ) ; bool $changed = false ; for ( int $i = 0 ; $i < $count ; ++ $i ) { if ( $i ) ImGui :: SameLine ( ) ; const bool $on = $i == $value ; if ( $on ) { const ImVec2 $min ( $start . x + $offsets [ $i ] , $start . y ) ; const ImDrawFlags $corners = $count == 1 ? ImDrawFlags_RoundCornersAll : $i == 0 ? ImDrawFlags_RoundCornersLeft : $i == $count - 1 ? ImDrawFlags_RoundCornersRight : ImDrawFlags_RoundCornersNone ; $draw -> AddRectFilled ( $min , ImVec2 ( $min . x + $widths [ $i ] , $end . y ) , ImGui :: GetColorU32 ( $selected ) , $rounding , $corners ) ; } ImGui :: PushStyleColor ( ImGuiCol_Button , ImVec4 ( 0 , 0 , 0 , 0 ) ) ; ImGui :: PushStyleColor ( ImGuiCol_ButtonHovered , $on ? ImVec4 ( 0 , 0 , 0 , 0 ) : ImVec4 ( 1 , 1 , 1 , . 07f ) ) ; ImGui :: PushStyleColor ( ImGuiCol_ButtonActive , $on ? ImVec4 ( 0 , 0 , 0 , 0 ) : ImVec4 ( 1 , 1 , 1 , . 12f ) ) ; ImGui :: PushStyleColor ( ImGuiCol_Text , $on ? $bright : $muted ) ; if ( ImGui :: Button ( $labels [ $i ] , ImVec2 ( $widths [ $i ] , $height ) ) && ! $on ) { $value = $i ; $changed = true ; } ImGui :: PopStyleColor ( 4 ) ; } ImGui :: PopStyleVar ( 2 ) ; ImGui :: EndGroup ( ) ; $draw -> AddRect ( $start , $end , ImGui :: GetColorU32 ( ImGuiCol_Border ) , $rounding , 0 , $border ( ) ) ; ImGui :: PopID ( ) ; return $changed ;");c.End();
            if(!results.Single(r=>r.Id=="Consumer.Toggle.ConfigurationEffects").Complete)throw new Open("SharedStyleHelpersNotClosed");
            // Same actual style helper/global objects as the fully consumed Toggle closure.
            foreach(var name in new[]{"selected","bright","muted"}){var a=Data(c[name],f.Scope);AggregateHeader(a,"inline constexpr ImVec4 $name");if(a.Value.Any(t=>t.Identifier))throw new Open("SegmentedStyleInitializerEffect");}
            var border=Resolve(c["border"],f.Scope);var bp=Match(border,"inline? float $fn ( )","return ( std :: max ) ( $F_low , $F_width * $scale ( ) ) ;");Match(Resolve(bp["scale"],border.Scope),"inline? float $fn ( )","return ImGui :: GetFontSize ( ) / $F_size ;");
            p["EffectScope"]="OnlyButtonEventAssignsIndex;NoStoreCurrentOrConfigurationEffects";
            p["Precondition"]="ValidLabelsAndCount1To4;initialValueInRange;matchesBoundedDrawOptionChoiceRoute";
            p["IndexPostcondition"]="WhenChangedReturnTrueAssignedLoopIndexIs0ToCountMinus1;otherwiseInitialIndexUnchanged";
        });
        // The full segmented renderer has several pointer/index paths. Keep them explicit rather
        // than treating a familiar loop or helper name as an all-path postcondition.
        Observe("Consumer.Segmented.IndexAndEffects",p=>{
            var f=Unique(session.Functions.Where(f=>scope.StartsWith(f.Scope+"::",StringComparison.Ordinal)&&Cursor.Try(f.Header,"inline? bool $fn ( const char * $id , int & $value , const char * const * $labels , int $count )",out _)),"SegmentedRoleBinding");Body(f);
            p["Observed"]="IntReferenceAndLabelsCountConsumer;full source retained";throw new Open("AllPathRendererIndexBoundsAndGlobalsNeedDedicatedClosure");
        });
        return results.ToImmutableArray();
    }
    private static string[] UsingImports(ReviewAnalysisSession session,string wantedScope,string name)
    {
        var found=new List<string>();
        void Walk(CppToken[] t,string scope,int depth){if(depth>16)throw new Open("UsingScopeDepth");var start=0;
            for(var i=0;i<t.Length;i++){session.Index.Budget.Check();if(t[i].Text.StartsWith('#')){if(start==i)start++;continue;}if(t[i].Text==";"){
                var s=t[start..i];if(scope==wantedScope&&s.Length>=4&&s[0].Text=="using"&&s[^1].Text==name&&s.Skip(1).All(n=>n.Identifier||n.Text=="::")){if(s.Any(n=>n.Conditions.Length>0))throw new Open("ConditionalUsing");found.Add(string.Concat(s.Skip(1).Select(n=>n.Text)));}start=i+1;continue;}
                if(t[i].Text!="{")continue;var end=CppContractIndex.Matching(t,i);if(end<0)return;var h=t[start..i];if(h.Length>1&&h[0].Text=="namespace"&&h.Skip(1).All(n=>n.Identifier||n.Text=="::")){var local=string.Concat(h.Skip(1).Select(n=>n.Text));Walk(t[(i+1)..end],scope.Length==0?local:scope+"::"+local,depth+1);}i=end;start=end+1;if(start<t.Length&&t[start].Text==";"){start++;i++;}
            }
        }
        foreach(var t in session.Index.Documents.Values.Where(t=>t.Any(n=>n.Text=="using")&&t.Any(n=>n.Text==name)))Walk(t,"",0);
        return found.Distinct(StringComparer.Ordinal).ToArray();
    }
}
