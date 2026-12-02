using System.Globalization;
using System.Text;
using System.Text.Json;

namespace RenoDXMfgUnlocker;

internal sealed record ConfigReadOperand(string File,string Section,string Key,int Default,ContractSpan Source)
{
    internal string Address=>File+"|"+Section+"|"+Key;
}
internal sealed record ConfigWriteAttempt(string File,string Section,string Key,string? Value,ContractSpan Source);
internal sealed record ConfigOperationProof(string Scope,bool Complete,string Identity,ConfigReadOperand[] Readers,
    ConfigWriteAttempt[] Attempts,ContractSpan Source,string[] Unresolved,int PartitionAssignments,ContractSpan? End=null);

/// <summary>Finite, typed Win32 profile predicates and ordered write attempts. Never a startup/filesystem success proof.</summary>
internal static class ConfigOperationSemantics
{
    private sealed record Value(bool Unsigned,long Number);
    private abstract record Expr
    {
        internal abstract Value Evaluate(IReadOnlyDictionary<string,uint?> values);
    }
    private sealed record Literal(long Number):Expr
    {internal override Value Evaluate(IReadOnlyDictionary<string,uint?> values)=>new(false,Number);}
    private sealed record Read(ConfigReadOperand Operand):Expr
    {internal override Value Evaluate(IReadOnlyDictionary<string,uint?> values)=>new(true,values[Operand.Address]??unchecked((uint)Operand.Default));}
    private sealed record Unary(Expr Inner):Expr
    {internal override Value Evaluate(IReadOnlyDictionary<string,uint?> values)=>new(false,Inner.Evaluate(values).Number==0?1:0);}
    private sealed record Binary(string Op,Expr Left,Expr Right):Expr
    {
        internal override Value Evaluate(IReadOnlyDictionary<string,uint?> values){
            var l=Left.Evaluate(values);if(Op=="&&"&&l.Number==0)return new(false,0);if(Op=="||"&&l.Number!=0)return new(false,1);
            var r=Right.Evaluate(values);var a=l.Number;var b=r.Number;
            if(l.Unsigned||r.Unsigned){a=unchecked((uint)a);b=unchecked((uint)b);}
            return new(false,(Op switch{"&&"=>a!=0&&b!=0,"||"=>a!=0||b!=0,"=="=>a==b,"!="=>a!=b,"<"=>a<b,">"=>a>b,"<="=>a<=b,">="=>a>=b,_=>false})?1:0);
        }
    }
    internal static ConfigOperationProof[] ReadOperations(CppContractIndex index)
    {
        var proofs=new List<ConfigOperationProof>();
        foreach(var owner in index.Blocks.Where(b=>b.Kind=="function")){
            var body=owner.Body;
            for(var p=0;p+2<body.Length;p++){
                index.Budget.Check();if(body[p].Text!="if"||body[p+1].Text!="(")continue;
                var end=CppContractIndex.Matching(body,p+1);if(end<0||end+1>=body.Length||body[end+1].Text!="{")continue;
                var close=CppContractIndex.Matching(body,end+1);if(close<0)continue;
                var statements=CppContractIndex.Split(body[(end+2)..close],";");
                if(!statements.Any(s=>s.Any(t=>t.Text=="WritePrivateProfileStringW")))continue;
                var attempts=new List<ConfigWriteAttempt>();var errors=new List<string>();var reads=new List<ConfigReadOperand>();var boundaries=new HashSet<uint>{0,1,uint.MaxValue};
                string? Scalar(CppToken[] t)=>index.Constant(t,owner.Scope);
                foreach(var statement in statements){
                    if(statement.Length==0)continue;
                    var open=Array.FindIndex(statement,t=>t.Text=="(");var name=open>0?string.Concat(statement[..open].Select(t=>t.Text)):"";
                    if(name is not("WritePrivateProfileStringW" or "::WritePrivateProfileStringW")||CppContractIndex.Matching(statement,open)!=statement.Length-1){errors.Add("WriterStatementOutsideSubset");continue;}
                    var args=CppContractIndex.Split(statement[(open+1)..^1]);if(args.Length!=4){errors.Add("WriterArityUnknown");continue;}
                    if(Shadowed(index,"WritePrivateProfileStringW")){errors.Add("ShadowedWriterIntrinsic");continue;}
                    var section=index.WideString(args[0],owner.Scope);var key=index.WideString(args[1],owner.Scope);var value=index.WideString(args[2],owner.Scope);var deletion=args[2].Length==1&&args[2][0].Text=="nullptr";
                    var file=AdaptiveSemanticAnalyzer.ResolveFile(index,args[3],owner);
                    if(section is null||key is null||file is null||value is null&&!deletion){errors.Add("WriterOperandUnresolved");continue;}
                    attempts.Add(new(file!,section!,key!,deletion?null:value,statement[0].Source));
                }
                Expr? Parse(CppToken[] t,int depth=0){
                    index.Budget.Check();if(depth>32||t.Length==0||t.Length>4096)return null;
                    while(t.Length>1&&t[0].Text=="("&&CppContractIndex.Matching(t,0)==t.Length-1)t=t[1..^1];
                    foreach(var ops in new[]{new[]{"||"},new[]{"&&"},new[]{"==","!="},new[]{"<",">","<=",">="}}){
                        var nesting=0;for(var n=t.Length-1;n>0;n--){if(t[n].Text is ")" or "]" or "}")nesting++;if(t[n].Text is "(" or "[" or "{")nesting--;
                            if(nesting!=0||!ops.Contains(t[n].Text))continue;
                            var left=Parse(t[..n],depth+1);var right=Parse(t[(n+1)..],depth+1);
                            if(left is null||right is null)return null;
                            if(t[n].Text is not("&&" or "||")&&(!(left is Literal or Read)||!(right is Literal or Read)||left is Read&&right is Read))return null;
                            return new Binary(t[n].Text,left,right);
                        }
                    }
                    if(t[0].Text=="!"){var inner=Parse(t[1..],depth+1);return inner is null?null:new Unary(inner);}
                    if(int.TryParse(Scalar(t),NumberStyles.Integer,CultureInfo.InvariantCulture,out var number)&&!t.Any(x=>x.Literal is not null)){
                        var boundary=unchecked((uint)number);boundaries.Add(boundary);if(boundary>0)boundaries.Add(boundary-1);if(boundary<uint.MaxValue)boundaries.Add(boundary+1);return new Literal(number);
                    }
                    var open=Array.FindIndex(t,x=>x.Text=="(");if(open<1||CppContractIndex.Matching(t,open)!=t.Length-1)return null;
                    var name=string.Concat(t[..open].Select(x=>x.Text));if(name is not("GetPrivateProfileIntW" or "::GetPrivateProfileIntW")||Shadowed(index,"GetPrivateProfileIntW"))return null;
                    var args=CppContractIndex.Split(t[(open+1)..^1]);if(args.Length!=4)return null;
                    var section=index.WideString(args[0],owner.Scope);var key=index.WideString(args[1],owner.Scope);var file=AdaptiveSemanticAnalyzer.ResolveFile(index,args[3],owner);
                    if(section is null||key is null||file is null||args[2].Any(x=>x.Literal is not null)||!int.TryParse(Scalar(args[2]),NumberStyles.Integer,CultureInfo.InvariantCulture,out var fallback))return null;
                    var operand=new ConfigReadOperand(file,section,key,fallback,t[0].Source);reads.Add(operand);return new Read(operand);
                }
                var expression=Parse(body[(p+2)..end]);if(expression is null)errors.Add("GuardExpressionOutsideTypedSubset");
                if(body[p].Conditions.Length>0||body[p..(close+1)].Any(t=>t.Text.StartsWith('#')))errors.Add("OperationBuildConditionUnresolved");
                if(close+1<body.Length&&body[close+1].Text=="else")errors.Add("ElseEffectsOutsideOperationScope");
                var files=reads.Select(r=>r.File).Concat(attempts.Select(a=>a.File)).Distinct().ToArray();if(files.Length!=1)errors.Add("MultipleOrUnknownLogicalFiles");
                var addresses=reads.Select(r=>r.Address).Distinct().Order(StringComparer.Ordinal).ToArray();if(addresses.Length is <1 or >4)errors.Add("PredicateKeyBudget");
                if(index.Diagnostics.Any(d=>d.Source.File==owner.Source.File&&d.Code is "UnbalancedSyntax" or "IncompleteBlock" or "UnterminatedLiteral" or "UnterminatedComment"))errors.Add("MalformedOperationSource");
                var count=0;var reduced="";
                if(errors.Count==0){
                    uint?[] domain=[null,..boundaries.Order()];long assignments=1;foreach(var _ in addresses)assignments*=domain.Length;
                    if(assignments>65536)errors.Add("PredicatePartitionBudget");
                    else{
                        var values=new Dictionary<string,uint?>(StringComparer.Ordinal);
                        string Enumerate(int at){index.Budget.Check();if(at==addresses.Length){count++;return expression!.Evaluate(values).Number==0?"F":"T";}
                            values[addresses[at]]=null;var missing=Enumerate(at+1);var intervals=new List<(uint Start,string Result)>();
                            foreach(var value in domain.Skip(1)){values[addresses[at]]=value;var child=Enumerate(at+1);if(intervals.Count==0||intervals[^1].Result!=child)intervals.Add((value!.Value,child));}
                            if(intervals.Count==1&&intervals[0].Result==missing)return missing;
                            return JsonSerializer.Serialize(new{Key=addresses[at],Missing=missing,Intervals=intervals.Select(i=>new{i.Start,i.Result})});}
                        reduced=Enumerate(0);
                    }
                }
                var canonical=JsonSerializer.Serialize(new{Addresses=addresses,ReaderDefaults=reads.Select(r=>r.Address+":"+r.Default.ToString(CultureInfo.InvariantCulture)).Distinct().Order(StringComparer.Ordinal),Predicate=reduced,Writes=attempts.Select(a=>new{a.File,a.Section,a.Key,a.Value})});
                proofs.Add(new("ConditionalProfileWriteAttempts",errors.Count==0,errors.Count==0?EvidencePolicy.Id(Encoding.UTF8.GetBytes(canonical)):"",reads.ToArray(),attempts.ToArray(),body[p].Source,
                    [..errors,"LogicalFileResolverAndEntryContextNotProven","StableConfigurationReadModel","WriteSuccessNotGuaranteed","NotACompleteHostedContract","NoOperationPermission"],count,body[close].Source));
            }
        }
        return proofs.ToArray();
    }
    private static bool Shadowed(CppContractIndex index,string name)=>index.Macros.ContainsKey(name)||index.ObjectMacros.Contains(name)||index.Blocks.Any(b=>b.Kind=="function"&&b.Name==name);
}
