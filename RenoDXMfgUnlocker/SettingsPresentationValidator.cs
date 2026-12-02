using System.Collections.Immutable;

namespace RenoDXMfgUnlocker;

internal static partial class SettingsContractValidator
{
    private static void AnalyzePresentation(ReviewAnalysisSession session,Dictionary<string,SettingsMechanismObservation> output,
        Dictionary<string,CppBlock> functions,List<SettingsPresentationFlow> flows,string optionType,string scope,string choices,string count,
        string minimum,string maximum,string choiceValue,Action<Proof,string,CppBlock> role,Func<string,string,CppBlock> resolve,
        Action<string,Action<Proof>> run,Action<Proof,string[]> depend)
    {
        CppBlock? draw=null;string? wrapperName=null,translatorName=null,uiTable=null,toggleName=null,segmentedName=null;
        var mappings=new List<string>();
        void Dep(Proof p,params string[] ids)=>depend(p,ids);
        void Bind(Proof p,string label,CppBlock f)=>role(p,label,f);
        run("Presentation.ValueFlow",p=>{
            Dep(p,"Storage.Layout");
            var candidates=session.Functions.Where(f=>f.Scope==scope&&Cursor.Try(f.Header,"inline? void $fn ( const $O & $arg )",out var h)&&h["O"]==optionType).Take(9).ToArray();
            if(candidates.Length!=1)throw new Open("MissingOrAmbiguousPresentationRole");draw=candidates[0];Bind(p,"DrawOption",draw);
            var h=new Cursor(draw.Header);h.Take("inline? void $fn ( const $O & $arg )");h.End();var c=new Cursor(draw.Body);
            c.Take("ImGui :: PushID ( & $arg ) ; $wrapper ( $S_row , $translator ( $arg . $label ) , $translator ( $arg . $help ) , [ & ] { ");
            if(c["arg"]!=h["arg"])throw new Open("PresentationOptionBinding");wrapperName=c["wrapper"];translatorName=c["translator"];
            var layout=new Cursor(functions["OptionType"].Body);layout.Take("const wchar_t * $section ; const wchar_t * $key ; $TextType $label ; $TextType $help ; const wchar_t * $fallback ; const $C * $choices ; int $count ; int $min , $max ;");layout.End();
            if(c["label"]!=layout["label"]||c["help"]!=layout["help"])throw new Open("PresentationLabelFieldBinding");
            if(c.TryTake("if ( $arg . $choices == $booleanTable ) {")){
                if(c["choices"]!=choices)throw new Open("BooleanGuardBinding");uiTable=c["booleanTable"];
                c.Take("bool $on = $current ( $arg ) == $L_true ; if ( $toggle ( $S_switch , $on ) ) $store ( $arg , $on ? $L_true : $L_false ) ; return ; }");
                if(c["L_true"]!="1"||c["L_false"]!="0")throw new Open("BooleanValueMappingChanged");toggleName=c["toggle"];
                var tables=session.Index.Aggregates.Where(a=>a.Name==uiTable&&a.Scope==scope).ToArray();if(tables.Length!=1||tables[0].Conditions.Length>0)throw new Open("BooleanChoiceTableBinding");
                var values=CppContractIndex.Split(tables[0].Value).Select(row=>row.Length>1?CppContractIndex.Split(row[1..^1]):[]).ToArray();
                if(values.Length!=2||values.Any(v=>v.Length!=2)||session.Index.Constant(values[0][1],scope)!="0"||session.Index.Constant(values[1][1],scope)!="1")throw new Open("BooleanTableDomainChanged");
                mappings.Add("Boolean:guarded-specific-choice-table;read==1;boolRef;Store(true?1:0)");
            }
            if(c.TryTake("if ( $arg . $choices && $arg . $count <= $N_short ) {")){
                if(c["choices"]!=choices||c["count"]!=count||c.Number("N_short") is <1 or >4)throw new Open("ShortChoiceGuard");
                c.Take("const char * $labels [ $N_labelCapacity ] { } ; float $needed = 0.f ; int $selected = 0 ; for ( int $i = 0 ; $i < $arg . $count ; ++ $i ) { $labels [ $i ] = $translator ( $arg . $choices [ $i ] . $label ) ; $needed += ImGui :: CalcTextSize ( $labels [ $i ] ) . x + ImGui :: GetStyle ( ) . FramePadding . x * 2.f ; if ( ! _wcsicmp ( $arg . $choices [ $i ] . $choiceValue , $current ( $arg ) . c_str ( ) ) ) $selected = $i ; } if ( $needed <= ImGui :: GetContentRegionAvail ( ) . x ) { if ( $segmented ( $S_segments , $selected , $labels , $arg . $count ) ) $store ( $arg , $arg . $choices [ $selected ] . $choiceValue ) ; return ; } }");
                if(c.Number("N_labelCapacity")<c.Number("N_short")||c["choiceValue"]!=choiceValue)throw new Open("SegmentedIndexOrChoiceValueBinding");segmentedName=c["segmented"];
                mappings.Add("Segmented:count<=4;localIndexSelectedByChoiceValue;helper(index,count);Store(choices[index].value),notOrdinalNumber");
            }
            // Classic enum and bounded integer branches. Every operation is consumed, including the exits.
            c.Take("if ( $arg . $choices ) { int $comboSelected = 0 ; for ( int $j = 0 ; $j < $arg . $count ; ++ $j ) if ( ! _wcsicmp ( $arg . $choices [ $j ] . $comboValue , $comboCurrent ( $arg ) . c_str ( ) ) ) $comboSelected = $j ; if ( ImGui :: BeginCombo ( $S_combo , $translator ( $arg . $choices [ $comboSelected ] . $label ) ) ) { for ( int $k = 0 ; $k < $arg . $count ; ++ $k ) if ( ImGui :: Selectable ( $translator ( $arg . $choices [ $k ] . $label ) , $k == $comboSelected ) && $k != $comboSelected ) $comboStore ( $arg , $arg . $choices [ $k ] . $comboValue ) ; ImGui :: EndCombo ( ) ; } return ; } static std :: map < const $O * , int > $edited ; const auto $found = $edited . find ( & $arg ) ; int & $number = $found != $edited . end ( ) ? $found -> second : ( $edited [ & $arg ] = std :: clamp ( _wtoi ( $numberCurrent ( $arg ) . c_str ( ) ) , $arg . $min , $arg . $max ) ) ; ImGui :: SliderInt ( $S_slider , & $number , $arg . $min , $arg . $max , $S_format , $arg . $max >= $N_logThreshold ? ImGuiSliderFlags_Logarithmic : ImGuiSliderFlags_None ) ; if ( ImGui :: IsItemDeactivatedAfterEdit ( ) ) { $number = std :: clamp ( $number , $arg . $min , $arg . $max ) ; $numberStore ( $arg , std :: to_wstring ( $number ) ) ; } } ) ; ImGui :: PopID ( ) ;");c.End();
            if(c["choices"]!=choices||c["count"]!=count||c["comboValue"]!=choiceValue||c["min"]!=minimum||c["max"]!=maximum||c["O"]!=optionType)throw new Open("PresentationDeclarationFieldBinding");
            foreach(var name in new[]{c["comboCurrent"],c["numberCurrent"]}.Concat(uiTable is null?[]:new[]{c["current"]}))if(!functions.TryGetValue("CurrentRoot",out var actual)||resolve(name,scope)!=actual)throw new Open("PresentationCurrentBinding");
            foreach(var name in new[]{c["comboStore"],c["numberStore"]}.Concat(uiTable is null&&segmentedName is null?[]:new[]{c["store"]}))if(!functions.TryGetValue("StoreRoot",out var actual)||resolve(name,scope)!=actual)throw new Open("PresentationStoreBinding");
            Distinct(c,"arg","comboSelected","j");Distinct(c,"arg","comboSelected","k");Distinct(c,"arg","edited","found","number");
            mappings.Add("Combo:boundedLoop;Store(choices[loopIndex].value)");mappings.Add("Number:clamp(min,max)beforeWideDecimalStore;validDeclarationRangeRequired");
            p.Properties["Scope"]="ArgumentExpressionBindingOnly;helperPostconditionsAndValueDomainClosureAreSeparate";p.Properties["Mappings"]=string.Join(";",mappings);p.Properties["DisplayKind"]="BooleanOnlyForGuardedTable;otherTwoValueChoiceTablesRemainEnums";
            p.Assumptions.Add("ImGui.DocumentedControls.NormalReturns.NoSourceOverrides.v1");p.Assumptions.Add("Std.Clamp.WithValidDeclaredBounds.WideConversion.v1");
            if(session.Functions.Any(f=>f.Name is "BeginCombo" or "Selectable" or "SliderInt" or "IsItemDeactivatedAfterEdit" or "_wcsicmp" or "_wtoi"))throw new Open("ShadowedPresentationApi");
        });
        run("Presentation.ToggleHelper",p=>{
            if(toggleName is null){if(!output["Presentation.ValueFlow"].Complete)throw new Open("ToggleApplicabilityNotEstablished");p.Properties["Applicability"]="NoToggleBranch";return;}
            var f=resolve(toggleName,scope);Bind(p,"Toggle",f);var h=new Cursor(f.Header);h.Take("inline? bool $fn ( const char * $id , bool & $value )");h.End();var b=new Cursor(f.Body);
            // Exact operational core. The remaining renderer/source helpers are kept open; never
            // silently thrown away as supposedly harmless UI. This is not a full helper effect proof.
            b.Take("const float $height = ImGui :: GetFrameHeight ( ) * . 8f , $width = $height * 1.85f ; const float $y = ImGui :: GetCursorPosY ( ) ; ImGui :: SetCursorPosY ( $y + ( ImGui :: GetFrameHeight ( ) - $height ) * . 5f ) ; const auto $at = ImGui :: GetCursorScreenPos ( ) ; const bool $pressed = ImGui :: InvisibleButton ( $id , ImVec2 ( $width , $height ) ) ; if ( $pressed ) $value = ! $value ;");
            if(b["id"]!=h["id"]||b["value"]!=h["value"])throw new Open("ToggleReferenceBinding");
            p.Properties["LocalValueFlow"]="PressedButtonTogglesSameBoolReference";p.Unresolved.Add("ToggleRendererTailAndStyleHelpersNeedEffectClosure");
            p.Properties["UnconsumedTailTokens"]=b.Rest().Length.ToString(System.Globalization.CultureInfo.InvariantCulture);
        });
        run("Presentation.SegmentedHelper",p=>{
            if(segmentedName is null){if(!output["Presentation.ValueFlow"].Complete)throw new Open("SegmentedApplicabilityNotEstablished");p.Properties["Applicability"]="NoSegmentedBranch";return;}
            var f=resolve(segmentedName,scope);Bind(p,"Segmented",f);var h=new Cursor(f.Header);h.Take("inline? bool $fn ( const char * $id , int & $value , const char * const * $labels , int $count )");h.End();
            // Do not infer the index range merely from the signature or a familiar helper name.
            p.Properties["Signature"]="IntegerReference;labelsArray;count";p.Unresolved.Add("SegmentedAllPathsIndexRangeAndRendererEffectsNotClosed");
        });
        run("Presentation.Consumer",p=>{
            Dep(p,"Storage.Store","Presentation.ValueFlow");
            foreach(var id in new[]{"Presentation.ToggleHelper","Presentation.SegmentedHelper"}){p.Dependencies.Add(id);if(!output[id].Complete)p.Unresolved.Add("NeedsBoundaryEvidence:"+id);}
            if(draw is null||wrapperName is null||translatorName is null)throw new Open("MissingPresentationDependency");
            p.Properties["SourceOwnedHelpers"]=string.Join(";",new[]{wrapperName,translatorName,toggleName,segmentedName}.Where(n=>n is not null));
            foreach(var (kind,name) in new[]{("LayoutWrapper",wrapperName),("TextTranslator",translatorName)}){
                try{var f=resolve(name,scope);Bind(p,kind,f);p.Unresolved.Add("SourceOwnedHelperEffectClosureNotEstablished:"+kind);}
                catch(Open e){p.Unresolved.Add(kind+":"+e.Message);}
            }
            p.Properties["LocalMappingIdentity"]=output["Presentation.ValueFlow"].SemanticIdentity??"Unknown";
        });
        foreach(var mapping in mappings)flows.Add(new(mapping.Split(':')[0],mapping,output["Presentation.Consumer"].Complete?SettingsProofState.ProvenUnderAssumptions:SettingsProofState.Incomplete,
            ["Presentation.ValueFlow","Presentation.Consumer"],output["Presentation.Consumer"].Open));
    }
}
