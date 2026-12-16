using System.Text.RegularExpressions;

namespace RenoDXMfgUnlocker;

/// <summary>Reads the indexed English text table as data. C++ initializers and includes are never executed.</summary>
internal static class UpstreamPanelStrings
{
    internal const string KeysPath = MfgUpstreamSettingsAnalyzer.Prefix + "i18n/string_keys.hpp";
    internal const string EnglishPath = MfgUpstreamSettingsAnalyzer.Prefix + "i18n/strings_en.inl";
    private static readonly TimeSpan MatchLimit = TimeSpan.FromMilliseconds(200);
    private static readonly Regex EnumBody = new(@"enum\s+class\s+Str\s*:\s*unsigned\s*\{(?<keys>[^{}]*)\}\s*;",RegexOptions.CultureInvariant,MatchLimit);
    private static readonly Regex Key = new(@"\Ak[A-Za-z0-9_]{1,119}\z",RegexOptions.CultureInvariant,MatchLimit);
    private static readonly Regex Row = new(@"\A\s*/\*\s*(?<key>k[A-Za-z0-9_]{1,119})\s*\*/\s*(?:\s*""(?<text>(?:[^""\\]|\\[""\\n0rt])*)"")+\s*,\s*\z",RegexOptions.CultureInvariant,MatchLimit);
    // Establish one initializer and its exact ordinal independently of decoding its escapes.
    // Missing/duplicate/reordered identities or extra initializers remain a whole-table failure.
    private static readonly Regex RowShape = new(@"\A\s*/\*\s*(?<key>k[A-Za-z0-9_]{1,119})\s*\*/\s*(?:\s*""(?:[^""\\]|\\[^\r\n])*"")+\s*,\s*\z",RegexOptions.CultureInvariant,MatchLimit);

    internal static IReadOnlyDictionary<string,string>? TryRead(IReadOnlyDictionary<string,string> files)
        =>TryRead(files,out _);
    internal static IReadOnlyDictionary<string,string>? TryRead(IReadOnlyDictionary<string,string> files,out IReadOnlyDictionary<string,string> invalidEntries)
    {
        var invalid=new Dictionary<string,string>(StringComparer.Ordinal);invalidEntries=invalid;
        if(!files.TryGetValue(KeysPath,out var keysSource)||!files.TryGetValue(EnglishPath,out var table))return null;
        var enums=EnumBody.Matches(keysSource);
        if(enums.Count!=1)return null;
        // Strip line comments before splitting on commas. C++ joins escaped lines before
        // comment removal, so a continuation could silently swallow the next identifier.
        var body = enums[0].Groups["keys"].Value;
        if (body.Contains('\\') || body.Contains("??/", StringComparison.Ordinal)) return null;
        var identifiers = string.Join('\n', body.Split('\n').Select(line =>
        {
            var comment = line.IndexOf("//", StringComparison.Ordinal);
            return comment < 0 ? line : line[..comment];
        }));
        var keys=identifiers.Split(',').Select(k=>k.Trim()).ToArray();
        if(keys.Length is <2 or >4096||keys[^1]!="kCount"||keys.Any(k=>!Key.IsMatch(k))
            ||keys.Distinct(StringComparer.Ordinal).Count()!=keys.Length)return null;

        var result=new Dictionary<string,string>(StringComparer.Ordinal);
        var ordinal=0;var lineNumber=0;
        foreach(var line in table.Split('\n')) {
            lineNumber++;
            var trimmed=line.Trim();
            if(trimmed.Length==0||trimmed.StartsWith("//",StringComparison.Ordinal))continue;
            var shape=RowShape.Match(trimmed);
            if(!shape.Success||ordinal>=keys.Length-1||shape.Groups["key"].Value!=keys[ordinal]){invalid.Clear();return null;}
            var id=keys[ordinal++];var row=Row.Match(trimmed);
            if(!row.Success){invalid.Add(id,"UnsupportedCppTextEscape@"+EnglishPath+":"+lineNumber);continue;}
            var value=Regex.Replace(string.Concat(row.Groups["text"].Captures.Select(c=>c.Value)),@"\\(.)",m=>m.Groups[1].Value switch {
                "0"=>"\0", "n"=>"\n", "r"=>"\r", "t"=>"\t", _=>m.Groups[1].Value
            },RegexOptions.CultureInvariant,MatchLimit);
            if(value.Length is 0 or >2000||value.Any(char.IsControl)){invalid.Add(id,"InvalidCppTextValue@"+EnglishPath+":"+lineNumber);continue;}
            result.Add(id,value);
        }
        if(ordinal!=keys.Length-1){invalid.Clear();return null;}
        return result;
    }
}
