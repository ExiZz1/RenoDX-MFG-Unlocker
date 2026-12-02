using System.IO;
using System.Globalization;
using System.Text.Json;

namespace RenoDXMfgUnlocker;

internal sealed record FiniteExpression(string Canonical,bool Complete,string[] Requirements,ContractSpan[] Sources,string ValueType="Unknown")
{
    internal static FiniteExpression Unknown(string reason)=>new("?",false,[reason],[]);
}

/// <summary>Pure expression/local-immutable subset. Unknown statements/calls/effects are never erased.</summary>
internal sealed class CppFiniteSemantics(CppContractIndex index)
{
    private static readonly string[][] Operators=[["||"],["&&"],["==","!="],["<=",">=","<",">"],["+","-"],["*","/","%"]];
    internal FiniteExpression Function(CppBlock function,CppToken[][]? arguments=null,int depth=0)
    {
        index.Budget.Check();if(depth>32)return FiniteExpression.Unknown("HelperDepthOrRecursion");
        if(function.Conditions.Length>0||function.Body.Any(t=>t.Text.StartsWith("#if",StringComparison.Ordinal)))return FiniteExpression.Unknown("BuildConditionUnresolved");
        var typeTokens=function.Header.TakeWhile(t=>t.Text!=function.Name).Where(t=>t.Text is not("inline" or "static" or "constexpr")).ToArray();
        var returnType=CppContractIndex.Text(typeTokens);if(returnType is not("bool" or "int" or "unsigned"))return FiniteExpression.Unknown("ReturnTypeOutsideSubset");
        if(index.Diagnostics.Any(d=>d.Source.File==function.Source.File&&d.Code is "UnbalancedSyntax" or "UnterminatedComment" or "UnterminatedLiteral"))return FiniteExpression.Unknown("MalformedOrUnsupportedSource");
        var values=new Dictionary<string,FiniteExpression>(StringComparer.Ordinal);
        var open=Array.FindIndex(function.Header,t=>t.Text=="(");var end=open>=0?CppContractIndex.Matching(function.Header,open):-1;
        if(arguments is not null&&end>open){var parameters=CppContractIndex.Split(function.Header[(open+1)..end]);if(parameters.Length!=arguments.Length)return FiniteExpression.Unknown("AmbiguousHelperArguments");
            for(var i=0;i<parameters.Length;i++){var name=parameters[i].LastOrDefault(t=>t.Identifier)?.Text;if(name is null)return FiniteExpression.Unknown("UnsupportedParameter");values[name]=Expression(arguments[i],values,function,depth+1);}}
        FiniteExpression? result=null;
        foreach(var statement in CppContractIndex.Split(function.Body,";")){
            if(statement.Length==0)continue;
            if(statement[0].Text=="return"){
                if(result is not null)return FiniteExpression.Unknown("MultipleReturnsOrEffects");
                result=Expression(statement[1..],values,function,depth+1);continue;
            }
            if(result is not null)return FiniteExpression.Unknown("StatementAfterReturn");
            var equals=Array.FindIndex(statement,t=>t.Text=="=");
            if(equals<2||!statement[equals-1].Identifier||!statement.Take(equals-1).Any(t=>t.Text is "const" or "constexpr"))return FiniteExpression.Unknown("StatementOrSideEffectOutsidePureSubset");
            var type=statement[..(equals-1)].Where(t=>t.Text is not("const" or "constexpr")).ToArray();
            if(type.Length!=1||type[0].Text is not("auto" or "int" or "bool" or "unsigned"))return FiniteExpression.Unknown("LocalTypeEffectsUnknown");
            var binding=Expression(statement[(equals+1)..],values,function,depth+1);
            if(!binding.Complete)return FiniteExpression.Unknown("InitializerEffectsOrValueUnknown");
            if(type[0].Text!="auto"&&binding.ValueType!=type[0].Text)return FiniteExpression.Unknown("ImplicitLocalConversionOutsideSubset");
            if(!values.TryAdd(statement[equals-1].Text,binding))return FiniteExpression.Unknown("MutableBindingOrDuplicate");
        }
        if(result is null)return FiniteExpression.Unknown("ReturnUnresolved");
        if(result.Complete&&result.ValueType!=returnType){
            if(returnType=="bool"&&result.ValueType is "int" or "unsigned")result=result with{Canonical="bool("+result.Canonical+")",ValueType="bool"};
            else return FiniteExpression.Unknown("ImplicitReturnConversionOutsideSubset");
        }
        return result with {Sources=result.Sources.Append(function.Source).Distinct().ToArray()};
    }
    private FiniteExpression Expression(CppToken[] expression,Dictionary<string,FiniteExpression> values,CppBlock owner,int depth)
    {
        index.Budget.Check();if(depth>32||expression.Length==0||expression.Length>4096)return FiniteExpression.Unknown("ExpressionDepthOrSize");
        while(expression.Length>1&&expression[0].Text=="("&&CppContractIndex.Matching(expression,0)==expression.Length-1)expression=expression[1..^1];
        if(expression.Length==1&&values.TryGetValue(expression[0].Text,out var variable))return variable;
        var constant=index.Constant(expression,owner.Scope);if(constant is not null){
            var valueType=expression.Length==1&&expression[0].Literal is not null?"string":expression.Length==1&&expression[0].Text is "true" or "false"?"bool":decimal.TryParse(constant,NumberStyles.Number,CultureInfo.InvariantCulture,out var n)&&n==decimal.Truncate(n)&&n>=int.MinValue&&n<=int.MaxValue?"int":"string";
            return new("constant:"+JsonSerializer.Serialize(constant),true,[],index.ConstantSources(expression,owner.Scope),valueType);
        }
        foreach(var precedence in Operators){var nesting=0;
            for(var i=expression.Length-1;i>0;i--){if(expression[i].Text is ")" or "]" or "}")nesting++;if(expression[i].Text is "(" or "[" or "{")nesting--;
                if(nesting!=0||!precedence.Contains(expression[i].Text))continue;
                var left=Expression(expression[..i],values,owner,depth+1);var right=Expression(expression[(i+1)..],values,owner,depth+1);
                if(precedence==Operators[4]||precedence==Operators[5])return FiniteExpression.Unknown("NonconstantArithmeticTypeRulesUnresolved");
                var canonical="("+left.Canonical+expression[i].Text+right.Canonical+")";
                return new(canonical,left.Complete&&right.Complete&&left.ValueType!="string"&&right.ValueType!="string",[..left.Requirements,..right.Requirements],[..left.Sources,..right.Sources],"bool");
            }}
        if(expression[0].Text=="!"){var inner=Expression(expression[1..],values,owner,depth+1);return inner with {Canonical="!("+inner.Canonical+")",Complete=inner.Complete&&inner.ValueType!="string",ValueType="bool"};}
        var open=Array.FindIndex(expression,t=>t.Text=="(");
        if(open>0&&CppContractIndex.Matching(expression,open)==expression.Length-1){
            var name=string.Concat(expression[..open].Select(t=>t.Text));var args=CppContractIndex.Split(expression[(open+1)..^1]);
            if((name is "GetPrivateProfileIntW" or "::GetPrivateProfileIntW")&&args.Length==4){
                if(index.Macros.ContainsKey(name)||index.ObjectMacros.Contains(name)||index.Blocks.Any(b=>b.Kind=="function"&&b.Name==name))return FiniteExpression.Unknown("ShadowedExternalApi");
                string? Scalar(CppToken[] t){var c=index.Constant(t,owner.Scope);if(c is not null)return c;if(t.Length==1&&values.TryGetValue(t[0].Text,out var local)&&local.Complete&&local.Canonical.StartsWith("constant:",StringComparison.Ordinal))return JsonSerializer.Deserialize<string>(local.Canonical[9..]);return null;}
                var section=Scalar(args[0]);var key=Scalar(args[1]);var fallback=Scalar(args[2]);
                var path=Scalar(args[3]);var file=path;
                if(file is null||section is null||key is null||fallback is null)return FiniteExpression.Unknown("ProfileReaderArgumentsUnresolved");
                if(args[2].Any(t=>t.Literal is not null)||!int.TryParse(fallback,NumberStyles.Integer,CultureInfo.InvariantCulture,out _))return FiniteExpression.Unknown("ProfileDefaultTypeUnresolved");
                return new("readInt:"+JsonSerializer.Serialize(new[]{file,section,key,fallback}),true,[],expression.Take(1).Select(t=>t.Source).Concat(args.SelectMany(a=>index.ConstantSources(a,owner.Scope))).Distinct().ToArray(),"unsigned");
            }
            var functions=index.Blocks.Where(b=>b.Kind=="function"&&(b.Scope+"::"+b.Name==name||b.Name==name)).ToArray();
            if(functions.Length!=1)return FiniteExpression.Unknown("UnknownOrOverloadedHelper:"+name);
            // Bind call arguments in the caller's environment before entering the pure helper.
            var parameters=functions[0].Header;var paramStart=Array.FindIndex(parameters,t=>t.Text=="(");var paramEnd=paramStart>=0?CppContractIndex.Matching(parameters,paramStart):-1;
            if(paramEnd<0)return FiniteExpression.Unknown("UnknownHelperSignature");
            var paramParts=CppContractIndex.Split(parameters[(paramStart+1)..paramEnd]);if(paramParts.Length!=args.Length)return FiniteExpression.Unknown("UnknownHelperArity");
            var substitutions=new Dictionary<string,CppToken[]>(StringComparer.Ordinal);
            for(var a=0;a<args.Length;a++){
                var value=Expression(args[a],values,owner,depth+1);var param=paramParts[a].LastOrDefault(t=>t.Identifier)?.Text;
                if(param is null||!value.Complete||!value.Canonical.StartsWith("constant:",StringComparison.Ordinal))return FiniteExpression.Unknown("NonconstantHelperArgument");
                var literal=JsonSerializer.Deserialize<string>(value.Canonical[9..])!;var token=args[a].FirstOrDefault()??expression[0];
                substitutions[param]=[token with{Text=literal,Literal=decimal.TryParse(literal,NumberStyles.Number,CultureInfo.InvariantCulture,out _)?null:literal}];
            }
            var expanded=functions[0] with {Body=functions[0].Body.SelectMany(t=>substitutions.GetValueOrDefault(t.Text)??[t]).ToArray()};
            return Function(expanded,null,depth+1);
        }
        return FiniteExpression.Unknown("ExpressionOutsideSupportedSubset");
    }
}
