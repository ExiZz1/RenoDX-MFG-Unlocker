namespace RenoDXMfgUnlocker;

// Evidence for one direct integer preference read. A consumer witness is not a write grant.
internal sealed record DirectPreferenceRead(string File, string Section, string Key, string Default,
    ContractSpan Source, string Reader)
{
    internal string Id => File + "|" + Section + "|" + Key;

    // Cross-check the raw declaration independently of display strings and writer eligibility.
    internal bool MatchesDeclaration(ReviewAnalysisSession session)
    {
        var options = session.Index.Aggregates.Where(a => a.Type == "Option")
            .SelectMany(a => CppContractIndex.Split(a.Value).Select(row => (Container: a, Row: row)))
            .Where(item => item.Row.Length >= 4 && item.Row[1].Literal == Section && item.Row[3].Literal == Key)
            .Take(2).ToArray();
        if (options.Length != 1) return false;
        var (container, row) = options[0];
        if (container.Conditions.Length != 0 || row.Any(t => t.Conditions.Length != 0) ||
            row.Select(t => t.Text).ToArray() is not ["{", _, ",", _, ",", "Str", "::", _, ",", "Str", "::", _, ",",
                _, ",", "MFGUNLOCK_CHOICES", "(", var choices, ")", "}"] || row[13].Literal != Default) return false;
        var arrays = session.Index.Aggregates.Where(a => a.Scope == container.Scope && a.Name == choices).Take(2).ToArray();
        return arrays.Length == 1 && arrays[0].Type == "Choice" && arrays[0].Conditions.Length == 0 &&
            arrays[0].Value.All(t => t.Conditions.Length == 0) &&
            arrays[0].Value.Select(t => t.Text).ToArray() is
                ["{", "Str", "::", _, ",", "L\"0\"", "}", ",", "{", "Str", "::", _, ",", "L\"1\"", "}"];
    }

    internal static IReadOnlyList<DirectPreferenceRead> Discover(ReviewAnalysisSession session)
    {
        var results = new List<DirectPreferenceRead>();
        foreach (var function in session.Functions)
        {
            var tokens = function.Body;
            if (tokens.Length != 30 || function.Conditions.Length != 0 ||
                tokens.Any(t => t.Conditions.Length != 0) || session.Diagnostics[function.Source.File].Any()) continue;
            // Accept renamed locals, require a single path construction and consume the whole return expression.
            if (tokens.Select(t => t.Text).ToArray() is not
                ["const", "auto", var variable, "=", "backend", "::", "Directory", "(", ")", "/",
                 "L\"MFGAdaUnlock.ini\"", ";", "return", "GetPrivateProfileIntW", "(", _, ",", _, ",",
                 "0" or "1", ",", var reference, ".", "c_str", "(", ")", ")", "!=", "0", ";"]) continue;
            if (reference != variable || !tokens[2].Identifier || !tokens[15].Text.StartsWith("L\"", StringComparison.Ordinal) ||
                !tokens[17].Text.StartsWith("L\"", StringComparison.Ordinal) ||
                tokens[15].Literal is not { Length: > 0 } section || tokens[17].Literal is not { Length: > 0 } key ||
                tokens[15].Text != "L\"" + section + "\"" || tokens[17].Text != "L\"" + key + "\"" ||
                tokens.Any(t => session.Index.Macros.ContainsKey(t.Text) || session.Index.ObjectMacros.Contains(t.Text))) continue;
            results.Add(new("MFGAdaUnlock.ini", section, key, tokens[19].Text, tokens[13].Source, ReviewAnalysisSession.Symbol(function)));
        }
        return results;
    }
}
