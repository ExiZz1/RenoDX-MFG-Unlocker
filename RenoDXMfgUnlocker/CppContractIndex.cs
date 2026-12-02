using System.IO;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace RenoDXMfgUnlocker;

internal sealed record ContractSpan(string File,int Line,int Column,int Length);
internal sealed record ContractDiagnostic(string Code,ContractSpan Source,string Detail);
internal sealed class ContractBudget
{
    private readonly Stopwatch watch=Stopwatch.StartNew();
    private long initialHeap=GC.GetTotalMemory(false);
    private CancellationToken cancellation;
    private readonly int milliseconds;
    private int tokens,checks;
    internal ContractBudget(CancellationToken cancellation,int milliseconds=20000){this.cancellation=cancellation;this.milliseconds=milliseconds;}
    // Shared sessions serialize operations; each gets its own cooperative budget, not a hard timeout.
    internal void BeginOperation(CancellationToken token){cancellation=token;tokens=checks=0;initialHeap=GC.GetTotalMemory(false);watch.Restart();token.ThrowIfCancellationRequested();}
    internal void Check(int add=0){tokens+=add;cancellation.ThrowIfCancellationRequested();if(tokens>1000000)throw new InvalidDataException("SemanticTokenBudgetExceeded:"+tokens);if(watch.ElapsedMilliseconds>milliseconds)throw new InvalidDataException("SemanticTimeBudgetExceeded");
        if((++checks&1023)==0&&GC.GetTotalMemory(false)-initialHeap>512L*1024*1024)throw new InvalidDataException("SemanticManagedHeapBudgetExceeded");}
}
internal sealed record CppToken(string Text,string? Literal,ContractSpan Source,string[] Conditions)
{
    internal bool Identifier {get {if(Text.Length==0||!char.IsLetter(Text[0])&&Text[0]!='_')return false;foreach(var c in Text)if(!char.IsLetterOrDigit(c)&&c!='_')return false;return true;}}
}
internal sealed record CppBlock(string Kind,string Name,string Scope,CppToken[] Header,CppToken[] Body,ContractSpan Source,string[] Conditions,ContractSpan? End=null);
internal sealed record CppAggregate(string Type,string Name,string Scope,CppToken[] Value,ContractSpan Source,string[] Conditions);
internal sealed record CppCall(string Name,CppToken[][] Arguments,ContractSpan Source,CppBlock? Owner,ContractSpan? End=null);

/// <summary>Bounded structural C++ index, not a compiler. Every unresolved body remains observable.</summary>
internal sealed class CppContractIndex
{
    private static readonly HashSet<string> PairedTokens=["::","->","&&","||","==","!=","<=",">=","++","--","+=","-=","*=","/=","<<",">>"];
    private static readonly string[][] ArithmeticOperators=[["+","-"],["*","/","%"]];
    private readonly HashSet<string> ambiguousConstants=new(StringComparer.Ordinal);
    private readonly HashSet<string> ambiguousMacros=new(StringComparer.Ordinal);
    private readonly Dictionary<string,string?> resolvedConstants=new(StringComparer.Ordinal);
    private readonly Dictionary<string,string> constantTypes=new(StringComparer.Ordinal);
    private bool indexed;
    internal readonly List<CppBlock> Blocks=[];
    internal readonly List<CppAggregate> Aggregates=[];
    internal readonly List<CppCall> Calls=[];
    internal readonly List<ContractDiagnostic> Diagnostics=[];
    internal readonly Dictionary<string,CppToken[]> Constants=new(StringComparer.Ordinal);
    internal readonly Dictionary<string,(string[] Parameters,CppToken[] Body)> Macros=new(StringComparer.Ordinal);
    internal readonly Dictionary<string,ContractSpan> MacroSources=new(StringComparer.Ordinal);
    internal readonly HashSet<string> ObjectMacros=new(StringComparer.Ordinal);
    internal readonly Dictionary<string,CppToken[]> Documents=new(StringComparer.Ordinal);
    internal readonly Dictionary<string,string> Texts=new(StringComparer.Ordinal);
    internal readonly ContractBudget Budget;
    internal CppContractIndex(IReadOnlyDictionary<string,string> files,ContractBudget budget)
    {
        Budget=budget;long total=0;
        if(files.Count is <1 or >384)throw new InvalidDataException("SemanticSourceFileLimit");
        foreach(var (path,text) in files.OrderBy(x=>x.Key,StringComparer.Ordinal)){
            if(Path.IsPathRooted(path)||path.Contains('\\')||path.Split('/').Any(p=>p is ".." or "." or "")||text is null)
                throw new InvalidDataException("UnsafeSemanticSourcePath");
            var bytes=Encoding.UTF8.GetByteCount(text);if(bytes>512*1024||(total+=bytes)>6*1024*1024)throw new InvalidDataException("SemanticSourceSizeLimit");
            Texts[path]=text;if(path.EndsWith(".json",StringComparison.OrdinalIgnoreCase))continue;
            var tokens=Lex(path,text);Documents[path]=tokens;var projection=StructuralProjection(tokens);ValidateBalance(projection);Index(projection,"",0);Budget.Check();
        }
        indexed=true;foreach(var file in Documents.Values)IndexCalls(file);
    }
    private CppToken[] Lex(string path,string text,int macroDepth=0)
    {
        if(macroDepth>16)throw new InvalidDataException("SemanticMacroLexDepthLimit");
        var output=new List<CppToken>();var conditions=new List<string>();var line=1;var column=1;var i=0;
        void Advance(){if(text[i++]=='\n'){line++;column=1;}else column++;}
        while(i<text.Length){
            Budget.Check();if(char.IsWhiteSpace(text[i])){Advance();continue;}
            if(i+1<text.Length&&text[i]=='/'&&text[i+1]=='/'){while(i<text.Length&&text[i]!='\n')Advance();continue;}
            if(i+1<text.Length&&text[i]=='/'&&text[i+1]=='*'){
                var start=new ContractSpan(path,line,column,2);Advance();Advance();var closed=false;
                while(i<text.Length){if(i+1<text.Length&&text[i]=='*'&&text[i+1]=='/'){Advance();Advance();closed=true;break;}Advance();}
                if(!closed)Diagnostics.Add(new("UnterminatedComment",start,"Source is incomplete."));continue;
            }
            var begin=i;var at=new ContractSpan(path,line,column,0);
            var lineBegin=text.LastIndexOf('\n',Math.Max(0,i-1));
            if(macroDepth==0&&text[i]=='#'&&text.AsSpan(lineBegin+1,i-lineBegin-1).Trim().Length==0){
                bool continued;
                do{while(i<text.Length&&text[i]!='\n')Advance();var last=i-1;if(last>=begin&&text[last]=='\r')last--;continued=last>=begin&&text[last]=='\\';if(continued&&i<text.Length)Advance();}while(continued&&i<text.Length);
                var directive=text[begin..i].Replace("\\\r\n","").Replace("\\\n","").Trim();
                if(directive.StartsWith("#if",StringComparison.Ordinal))conditions.Add(directive);
                else if(directive.StartsWith("#else",StringComparison.Ordinal)||directive.StartsWith("#elif",StringComparison.Ordinal)){
                    if(conditions.Count==0)Diagnostics.Add(new("UnmatchedPreprocessor",at,directive));else conditions[^1]+=" | "+directive;
                }else if(directive.StartsWith("#endif",StringComparison.Ordinal)){
                    if(conditions.Count==0)Diagnostics.Add(new("UnmatchedPreprocessor",at,directive));else conditions.RemoveAt(conditions.Count-1);
                }
                output.Add(new(directive,null,at with{Length=i-begin},conditions.ToArray()));Budget.Check(1);continue;
            }
            if(macroDepth>0&&text.AsSpan(i).StartsWith("#define "))throw new InvalidDataException("InvalidNestedMacroDirective");
            var quote=i;
            var rawPrefix=text.AsSpan(i).StartsWith("R\"")?2:text.AsSpan(i).StartsWith("LR\"")?3:0;
            if(rawPrefix>0){
                var delimiterEnd=text.IndexOf('(',i+rawPrefix);
                if(delimiterEnd<0||delimiterEnd-i-rawPrefix>16){Diagnostics.Add(new("UnterminatedLiteral",at,"Invalid raw literal delimiter."));while(i<text.Length)Advance();continue;}
                var delimiter=text[(i+rawPrefix)..delimiterEnd];var suffix=")"+delimiter+"\"";
                var rawEnd=text.IndexOf(suffix,delimiterEnd+1,StringComparison.Ordinal);
                if(rawEnd<0){Diagnostics.Add(new("UnterminatedLiteral",at,"Unclosed raw literal."));while(i<text.Length)Advance();continue;}
                rawEnd+=suffix.Length;while(i<rawEnd)Advance();
                output.Add(new("<opaque-raw-literal>",null,at with{Length=i-begin},conditions.ToArray()));Budget.Check(1);
                Diagnostics.Add(new("RawLiteralUnsupported",at,"Balanced raw payload retained as opaque; never evaluated."));continue;
            }
            if(text.AsSpan(i).StartsWith("u8\""))quote+=2;
            else if(i+1<text.Length&&text[i] is 'L' or 'u' or 'U'&&text[i+1] is '"' or '\'')quote++;
            string? literal=null;
            if(quote<text.Length&&text[quote] is '"' or '\''){
                while(i<=quote)Advance();var escaped=false;var closed=false;var delimiter=text[quote];
                while(i<text.Length){var ch=text[i];Advance();if(!escaped&&ch==delimiter){closed=true;break;}if(ch=='\\'&&!escaped)escaped=true;else escaped=false;}
                if(!closed)Diagnostics.Add(new("UnterminatedLiteral",at,"Source is incomplete."));
                if(closed&&delimiter=='"')try{literal=JsonSerializer.Deserialize<string>(text[quote..i]);}catch(JsonException){Diagnostics.Add(new("UnsupportedEscape",at,"C++ escape outside literal subset."));}
            }else if(char.IsLetter(text[i])||text[i]=='_'){while(i<text.Length&&(char.IsLetterOrDigit(text[i])||text[i]=='_'))Advance();}
            else if(char.IsDigit(text[i])){while(i<text.Length&&(char.IsLetterOrDigit(text[i])||text[i] is '.' or '_'||text[i]=='\''&&i+1<text.Length&&char.IsLetterOrDigit(text[i+1])))Advance();}
            else{
                var pair=i+1<text.Length?text.Substring(i,2):"";
                if(PairedTokens.Contains(pair)){Advance();Advance();}else Advance();
            }
            output.Add(new(text[begin..i],literal,at with{Length=i-begin},conditions.ToArray()));Budget.Check(1);
        }
        if(conditions.Count>0)Diagnostics.Add(new("UnclosedPreprocessor",new(path,line,column,0),string.Join(";",conditions)));
        var array=output.ToArray();ReadMacros(array,macroDepth);return array;
    }
    private CppToken[] StructuralProjection(CppToken[] tokens)
    {
        // A projection is for discovery only. Conditions stay attached; no selected variant is asserted to be built.
        var selected=new Stack<bool>();var output=new List<CppToken>();
        foreach(var token in tokens){
            if(token.Text.StartsWith("#if",StringComparison.Ordinal)){selected.Push(true);output.Add(token);Diagnostics.Add(new("BuildVariantUnresolved",token.Source,"Structural first-branch projection only; not an active build assumption."));}
            else if(token.Text.StartsWith("#else",StringComparison.Ordinal)||token.Text.StartsWith("#elif",StringComparison.Ordinal)){if(selected.Count>0){selected.Pop();selected.Push(false);}output.Add(token);}
            else if(token.Text.StartsWith("#endif",StringComparison.Ordinal)){if(selected.Count>0)selected.Pop();output.Add(token);}
            else if(selected.All(s=>s))output.Add(token);
        }
        return output.ToArray();
    }
    private void ValidateBalance(CppToken[] t)
    {
        var stack=new Stack<CppToken>();
        foreach(var n in t){if(n.Text.StartsWith('#'))continue;if(n.Text is "(" or "[" or "{")stack.Push(n);
            if(n.Text is ")" or "]" or "}"){
                if(stack.Count==0||Close(stack.Peek().Text)!=n.Text)Diagnostics.Add(new("UnbalancedSyntax",n.Source,n.Text));else stack.Pop();
            }}
        foreach(var n in stack)Diagnostics.Add(new("UnbalancedSyntax",n.Source,n.Text));
    }
    private void ReadMacros(CppToken[] tokens,int macroDepth)
    {
        foreach(var token in tokens.Where(t=>t.Text.StartsWith("#define ",StringComparison.Ordinal))){
            var value=token.Text[8..].Trim();var objectName=new string(value.TakeWhile(c=>char.IsLetterOrDigit(c)||c=='_').ToArray());
            if(objectName.Length==0)continue;
            var open=value.IndexOf('(');if(open!=objectName.Length){ObjectMacros.Add(objectName);MacroSources[objectName]=token.Source;continue;}
            var close=value.IndexOf(')',open);if(close<open)continue;
            var name=value[..open].Trim();if(name.Any(c=>!char.IsLetterOrDigit(c)&&c!='_'))continue;
            var args=value[(open+1)..close].Split(',').Select(x=>x.Trim()).ToArray();
            var body=Lex(token.Source.File+"-macro",value[(close+1)..],macroDepth+1);
            MacroSources[name]=token.Source;
            if(token.Conditions.Length>0||!Macros.TryAdd(name,(args,body))){ambiguousMacros.Add(name);Diagnostics.Add(new("AmbiguousMacro",token.Source,name));}
        }
    }
    internal static string Close(string text)=>text switch{"("=>")","["=>"]","{"=>"}",_=>""};
    internal static int Matching(CppToken[] t,int start)
    {
        var close=Close(t[start].Text);if(close.Length==0)return -1;var stack=new Stack<string>();stack.Push(close);
        for(var i=start+1;i<t.Length;i++){if(t[i].Text.StartsWith('#'))continue;
            if(Close(t[i].Text) is {Length:>0} next)stack.Push(next);
            else if(t[i].Text is ")" or "]" or "}"){if(stack.Count==0||stack.Pop()!=t[i].Text)return -1;if(stack.Count==0)return i;}}
        return -1;
    }
    internal static CppToken[][] Split(CppToken[] t,string delimiter=",")
    {
        var result=new List<CppToken[]>();var start=0;
        for(var i=0;i<t.Length;i++){
            if(Close(t[i].Text).Length>0){var end=Matching(t,i);if(end<0)return [t];i=end;}
            else if(t[i].Text==delimiter){result.Add(t[start..i]);start=i+1;}
        }
        if(start<t.Length)result.Add(t[start..]);return result.ToArray();
    }
    internal static string Text(IEnumerable<CppToken> t)=>string.Join(" ",t.Select(n=>n.Text));
    private void Index(CppToken[] t,string scope,int level)
    {
        if(level>32)throw new InvalidDataException("SemanticNestingLimit");var start=0;
        for(var i=0;i<t.Length;i++){
            Budget.Check();if(t[i].Text==";"){ReadDeclaration(t[start..i],scope);start=i+1;continue;}
            if(t[i].Text!="{")continue;
            var end=Matching(t,i);if(end<0){Diagnostics.Add(new("IncompleteBlock",t[i].Source,"Cannot index critical region."));return;}
            var header=t[start..i].Where(n=>!n.Text.StartsWith('#')).ToArray();var body=t[(i+1)..end];
            var ns=Array.FindIndex(header,n=>n.Text=="namespace");var structure=Array.FindIndex(header,n=>n.Text is "struct" or "class" or "enum");
            var assignment=Array.FindIndex(header,n=>n.Text=="=");
            if(ns>=0){var name=string.Concat(header[(ns+1)..].Select(n=>n.Text));Index(body,Join(scope,name),level+1);}
            else if(structure>=0&&assignment<0){var kind=header[structure].Text;var name=header.Skip(structure+1).FirstOrDefault(n=>n.Identifier&&n.Text is not("class" or "struct"))?.Text??"";
                Blocks.Add(new(kind,name,scope,header,body,t[i].Source,t[i].Conditions,t[end].Source));if(kind!="enum")Index(body,Join(scope,name),level+1);else ReadEnum(name,scope,body);}
            else if(FunctionHeader(header,out var name)){
                Blocks.Add(new("function",name,scope,header,body,t[i].Source,t[i].Conditions,t[end].Source));
            }else if(header.Length>0){ReadAggregate(header,body,scope,t[i]);}
            if(Blocks.Count+Aggregates.Count>10000)throw new InvalidDataException("SemanticDeclarationLimit");
            i=end;start=i+1;if(start<t.Length&&t[start].Text==";"){i=start;start++;}
        }
    }
    private static string Join(string scope,string name)=>scope.Length==0?name:scope+"::"+name;
    private static bool FunctionHeader(CppToken[] h,out string name)
    {
        name="";if(h.Length==0||h.Any(n=>n.Text=="=")||h[0].Text is "if" or "for" or "while" or "switch" or "catch")return false;
        var open=Array.FindIndex(h,n=>n.Text=="(");if(open<1||!h[open-1].Identifier)return false;
        name=h[open-1].Text;return true;
    }
    private void ReadDeclaration(CppToken[] t,string scope)
    {
        t=t.Where(n=>!n.Text.StartsWith('#')).ToArray();if(t.Length==0)return;
        var eq=Array.FindIndex(t,n=>n.Text=="=");
        if(eq<0||!t.Take(eq).Any(n=>n.Text is "const" or "constexpr")||t.Take(eq).Any(n=>n.Text is "volatile"))return;
        if(eq>0){var n=eq-1;if(t[n].Text=="]"){var open=Array.FindIndex(t,x=>x.Text=="[");if(open>0)n=open-1;}
            if(t[n].Identifier){var name=t[n].Text;var key=Join(scope,name);if(!Constants.TryAdd(key,t[(eq+1)..]))ambiguousConstants.Add(key);else constantTypes[key]=Text(t[..n]);}}
    }
    private void ReadAggregate(CppToken[] header,CppToken[] body,string scope,CppToken at)
    {
        var h=header.Where(n=>n.Text is not("inline" or "static" or "constexpr" or "const")).ToArray();
        var stop=Array.FindIndex(h,n=>n.Text is "[" or "=");if(stop<0)stop=h.Length;
        if(stop<2||!h[stop-1].Identifier)return;
        var name=h[stop-1].Text;var type=h[stop-2].Text;
        Aggregates.Add(new(type,name,scope,body,at.Source,at.Conditions));
        if(body.Length==1)Constants.TryAdd(Join(scope,name),body);
    }
    private void ReadEnum(string name,string scope,CppToken[] body)
    {
        decimal value=0;
        foreach(var item in Split(body)){
            if(item.Length==0||!item[0].Identifier)continue;
            var eq=Array.FindIndex(item,t=>t.Text=="=");
            if(eq>=0){var known=Constant(item[(eq+1)..],scope);if(known is null||!decimal.TryParse(known,NumberStyles.Number,CultureInfo.InvariantCulture,out value))continue;}
            var tok=item[0] with{Text=value.ToString(CultureInfo.InvariantCulture),Literal=null};
            Constants.TryAdd(Join(Join(scope,name),item[0].Text),[tok]);value++;
        }
    }
    private void IndexCalls(CppToken[] t)
    {
        for(var i=0;i<t.Length-1;i++){
            if(!t[i].Identifier||t[i+1].Text!="("||t[i].Text is "if" or "for" or "while" or "switch" or "sizeof" or "return")continue;
            var end=Matching(t,i+1);if(end<0)continue;var start=i;
            while(start>=2&&t[start-1].Text=="::"&&t[start-2].Identifier)start-=2;
            static bool Before(ContractSpan a,ContractSpan b)=>a.Line<b.Line||a.Line==b.Line&&a.Column<=b.Column;
            var owner=Blocks.Where(b=>b.Kind=="function"&&b.Source.File==t[i].Source.File&&b.Body.Length>0
                &&Before(b.Body[0].Source,t[i].Source)&&Before(t[i].Source,b.Body[^1].Source)).OrderBy(b=>b.Body.Length).FirstOrDefault();
            Calls.Add(new(string.Concat(t[start..(i+1)].Select(n=>n.Text)),Split(t[(i+2)..end]),t[i].Source,owner,t[end].Source));
        }
    }
    internal string? Constant(CppToken[] input,string scope="",int nesting=0)
    {
        Budget.Check();if(nesting>32||input.Length==0)return null;
        while(input.Length>1&&input[0].Text=="("&&Matching(input,0)==input.Length-1)input=input[1..^1];
        if(input.Length==1){if(input[0].Literal is {} literal)return literal;
            var text=input[0].Text;if(text=="true")return "1";if(text=="false")return "0";
            if(decimal.TryParse(text,NumberStyles.Number,CultureInfo.InvariantCulture,out var n))return n.ToString(CultureInfo.InvariantCulture);}
        if(input.All(t=>t.Identifier||t.Text=="::")){
            var name=string.Concat(input.Select(n=>n.Text));var key=ResolveConstant(name,scope);
            if(key is not null){
                if(ambiguousConstants.Contains(key)||Constants[key].Any(t=>t.Conditions.Length>0))return null;
                var value=Constant(Constants[key],scope,nesting+1);
                if(constantTypes.TryGetValue(key,out var declared)&&declared.Split(' ',StringSplitOptions.RemoveEmptyEntries).Contains("bool"))
                    return decimal.TryParse(value,NumberStyles.Number,CultureInfo.InvariantCulture,out var boolean)?boolean==0?"0":"1":null;
                return value;
            }
        }
        foreach(var operators in ArithmeticOperators)
            for(var i=input.Length-1;i>0;i--){if(input[i].Text==")"||input[i].Text=="]")break;
                if(!operators.Contains(input[i].Text))continue;
                var l=Constant(input[..i],scope,nesting+1);var r=Constant(input[(i+1)..],scope,nesting+1);
                if(!decimal.TryParse(l,NumberStyles.Number,CultureInfo.InvariantCulture,out var a)||!decimal.TryParse(r,NumberStyles.Number,CultureInfo.InvariantCulture,out var b))return null;
                if(a!=decimal.Truncate(a)||b!=decimal.Truncate(b))return null;
                try{return (input[i].Text switch{"+"=>checked(a+b),"-"=>checked(a-b),"*"=>checked(a*b),"/"=>decimal.Truncate(a/b),"%"=>a%b,_=>0}).ToString(CultureInfo.InvariantCulture);}catch(ArithmeticException){return null;}
            }
        if(input.Length>1&&input[0].Text is "-" or "+"){var v=Constant(input[1..],scope,nesting+1);if(decimal.TryParse(v,NumberStyles.Number,CultureInfo.InvariantCulture,out var n))return (input[0].Text=="-"?-n:n).ToString(CultureInfo.InvariantCulture);}
        return null;
    }
    private string? ResolveConstant(string name,string scope)
    {
        var cacheKey=scope+"\0"+name;if(indexed&&resolvedConstants.TryGetValue(cacheKey,out var cached))return cached;
        var candidates=new[]{Join(scope,name),name}.Where(Constants.ContainsKey).Distinct().ToArray();
        if(candidates.Length==0){var suffix="::"+name;candidates=Constants.Keys.Where(k=>k.EndsWith(suffix,StringComparison.Ordinal)).Take(2).ToArray();}
        var result=candidates.Length==1?candidates[0]:null;if(indexed)resolvedConstants[cacheKey]=result;return result;
    }
    internal string? WideString(CppToken[] input,string scope,int depth=0)
    {
        if(depth>32||input.Length==0)return null;
        while(input.Length>1&&input[0].Text=="("&&Matching(input,0)==input.Length-1)input=input[1..^1];
        if(input.Length==1&&input[0].Text.StartsWith("L\"",StringComparison.Ordinal))return input[0].Literal;
        if(!input.All(t=>t.Identifier||t.Text=="::"))return null;
        var key=ResolveConstant(string.Concat(input.Select(t=>t.Text)),scope);
        if(key is null||ambiguousConstants.Contains(key)||!constantTypes.TryGetValue(key,out var type)||Constants[key].Any(t=>t.Conditions.Length>0))return null;
        var words=type.Split(' ',StringSplitOptions.RemoveEmptyEntries);
        if(!(words.Contains("auto")||words.Contains("wchar_t")&&words.Contains("*")))return null;
        return WideString(Constants[key],scope,depth+1);
    }
    internal ContractSpan[] ConstantSources(CppToken[] input,string scope="",int depth=0)
    {
        if(depth>32)return [];
        var result=input.Take(1).Select(t=>t.Source).ToList();
        if(input.All(t=>t.Identifier||t.Text=="::")){
            var key=ResolveConstant(string.Concat(input.Select(t=>t.Text)),scope);
            if(key is not null&&!ambiguousConstants.Contains(key))result.AddRange(ConstantSources(Constants[key],scope,depth+1));
        }
        return result.Distinct().ToArray();
    }
    internal CppToken[] Expand(CppToken[] input,int nesting=0)
    {
        if(nesting>16)throw new InvalidDataException("SemanticMacroDepthLimit");var output=new List<CppToken>();
        for(var i=0;i<input.Length;i++){
            if(i+1<input.Length&&input[i+1].Text=="("&&Macros.TryGetValue(input[i].Text,out var macro)){
                if(ambiguousMacros.Contains(input[i].Text)){output.Add(input[i]);continue;}
                var end=Matching(input,i+1);if(end<0){output.Add(input[i]);continue;}var args=Split(input[(i+2)..end]);
                if(args.Length!=macro.Parameters.Length){output.Add(input[i]);continue;}
                foreach(var n in macro.Body){var p=Array.IndexOf(macro.Parameters,n.Text);output.AddRange(p>=0?args[p]:[n with{Source=input[i].Source}]);}
                i=end;
            }else output.Add(input[i]);
        }
        var result=output.ToArray();return result.Any((n)=>Macros.ContainsKey(n.Text))&&Text(result)!=Text(input)?Expand(result,nesting+1):result;
    }
}
