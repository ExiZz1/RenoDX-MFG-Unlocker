using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;

namespace RenoDXMfgUnlocker;

internal sealed record IndexedScalarObservation(string InputIdentity, string Section, string Key, int OptionOrdinal,
    string Field, string Default, int Minimum, int Maximum, string LocalContractIdentity,
    string PresetEffect, ImmutableArray<SemanticSourceWitness> References)
{
    public SettingsProofState PrelaunchState => SettingsProofState.Incomplete;
    public bool AuthorizesWrite => false;
    public ImmutableArray<string> Open =>
        ["InitialReadOrderingAndAllCacheWritersNotClosed", "RuntimeRouteAndBuildApplicabilityNotProven"];
}

internal sealed record IndexedOptionRead(string File, string Section, string Key, string Reader,
    string Enumerator, int Ordinal, ContractSpan Declaration, ContractSpan Consumer);

internal sealed record IndexedScalarAnalysis(ImmutableArray<IndexedScalarObservation> Rows, ImmutableArray<string> Open)
{
    internal ImmutableArray<IndexedOptionRead> Reads { get; init; } = [];
}

internal static partial class SettingsContractValidator
{
    internal const string IndexedScalarEpoch = "indexed-look-scalar-v2";

    // This observes the local transfer only. Nothing here issues a phase 6.4 receipt or a writer descriptor.
    internal static IndexedScalarAnalysis AnalyzeIndexedScalars(ReviewAnalysisSession session, SemanticAnalysis semantic,
        SettingsContractObservations storage)
    {
        if (semantic.InputIdentity != session.InputIdentity || storage.InputIdentity != session.InputIdentity)
            throw new InvalidOperationException("IndexedScalarSourceMismatch");
        var index = session.Index;
        try
        {
            var current = storage.Mechanism("Storage.Current");
            var store = storage.Mechanism("Storage.Store");
            if (!current.Complete || !store.Complete)
                throw new Open("StorageReaderOrWriterNotClosed");
            var currentSource = current.References.First(r => r.Role == "FunctionDefinition");
            var currentFunction = One(session.Functions.Where(f => f.Header[0].Source == currentSource.Start), "CurrentBinding");
            var storeSource = store.References.First(r => r.Role == "FunctionDefinition");
            var storeFunction = One(session.Functions.Where(f => f.Header[0].Source == storeSource.Start), "StoreBinding");
            var candidateReaders = session.Functions.Where(f =>
                Cursor.Try(f.Header, "inline? int $reader ( $indexType $i )", out var signature) &&
                index.Blocks.Any(b => b.Kind == "enum" && b.Scope == f.Scope && b.Name == signature["indexType"]) &&
                Cursor.Try(f.Body, "return _wtoi ( $alias :: $current ( $alias :: $table [ $i ] ) . c_str ( ) ) ;", out _));
            var readers = candidateReaders.Take(33).ToArray();
            if (readers.Length is 0 or > 32) throw new Open("IndexedReaderMissingOrBudgetExceeded");
            var observed = new List<IndexedScalarObservation>();
            var reads = new List<IndexedOptionRead>();
            var open = new List<string>();
            foreach (var reader in readers)
            {
                try { Inspect(reader); }
                catch (Open error) { open.Add(ReviewAnalysisSession.Symbol(reader) + ":" + error.Message); }
            }
            return new(observed.OrderBy(r => r.OptionOrdinal).ToImmutableArray(), open.Distinct().ToImmutableArray())
                { Reads = reads.ToImmutableArray() };

            void Inspect(CppBlock reader)
            {
                var body = Body(reader);
                body.Take("return _wtoi ( $alias :: $current ( $alias :: $table [ $i ] ) . c_str ( ) ) ;");
                body.End();
                var header = new Cursor(reader.Header);
                header.Take("inline? int $reader ( $indexType $i )");
                header.End();
                if (header["i"] != body["i"] || currentFunction.Name != body["current"] ||
                    session.Functions.Any(f => f.Name == "_wtoi"))
                    throw new Open("IndexedReaderArgumentOrConversionBinding");
                if (session.Symbols[ReviewAnalysisSession.Symbol(reader)].Count() != 1 ||
                    session.Symbols[ReviewAnalysisSession.Symbol(currentFunction)].Count() != 1)
                    throw new Open("OverloadedIndexedReader");
                var sourceTokens = index.Documents[reader.Source.File];
                var aliases = sourceTokens.Select((t, i) => (t, i))
                    .Where(x => x.t.Text == "namespace" && x.i + 2 < sourceTokens.Length &&
                        sourceTokens[x.i + 1].Text == body["alias"] && sourceTokens[x.i + 2].Text == "=").ToArray();
                if (aliases.Length != 1)
                    throw new Open("IndexedReaderNamespaceAliasAmbiguous");
                var aliasStart = aliases[0].i;
                var aliasEnd = Array.FindIndex(sourceTokens, aliasStart, t => t.Text == ";");
                if (aliasEnd < 0 || !Before(sourceTokens[aliasStart].Source, reader.Header[0].Source) ||
                    sourceTokens[aliasStart..aliasEnd].Any(Untrusted) ||
                    string.Concat(sourceTokens[(aliasStart + 3)..aliasEnd].Select(t => t.Text)) != currentFunction.Scope)
                    throw new Open("IndexedReaderNamespaceAliasUnresolved");
                var aliasWitness = session.Region(sourceTokens[aliasStart].Source, sourceTokens[aliasEnd].Source, "IndexedReaderNamespaceAlias");

                var type = One(index.Blocks.Where(b => b.Kind == "enum" && b.Scope == reader.Scope &&
                    b.Name == header["indexType"]), "IndexEnumMissingOrAmbiguous");
                var enumHeader = new Cursor(type.Header);
                enumHeader.Take("enum $name : size_t");
                enumHeader.End();
                var indices = CppContractIndex.Split(type.Body);
                if (type.Conditions.Length > 0 || indices.Length is < 1 or > 128 ||
                    indices.Any(row => row.Length != 1 || !row[0].Identifier || Untrusted(row[0])) ||
                    indices.Select(row => row[0].Text).Distinct(StringComparer.Ordinal).Count() != indices.Length)
                    throw new Open("IndexEnumNotSequential");
                var indexWitness = session.Region(type.Header[0].Source, type.End ?? type.Source, "SequentialOptionIndex");
                var table = One(index.Aggregates.Where(a => a.Name == body["table"] && a.Scope == currentFunction.Scope &&
                    currentFunction.Header.Any(h => h.Text == a.Type)), "OptionArrayNotBound");
                var optionRows = CppContractIndex.Split(table.Value);
                if (table.Conditions.Length > 0 || optionRows.Length != indices.Length ||
                    table.Value.Any(t => t.Conditions.Length > 0 || t.Text.StartsWith('#')))
                    throw new Open("OptionArrayAndIndexDomainsDiffer");

                // Resolve each ordinal within this reader's own namespace and table. An observed
                // mapping does not establish when the consumer runs or whether it is writable.
                for (var ordinal = 0; ordinal < indices.Length; ordinal++)
                {
                    var row = optionRows[ordinal];
                    if (row.Length < 3 || row[0].Text != "{" || row[^1].Text != "}") continue;
                    var fields = CppContractIndex.Split(row[1..^1]);
                    if (fields.Length != 6 || fields[0].Length != 1 || fields[1].Length != 1 ||
                        fields[0][0].Literal is not string section || fields[1][0].Literal is not string key) continue;
                    var matches = semantic.Settings.Where(s => s.MetadataComplete && s.Sources.Length > 0 &&
                        s.Sources[0] == row[0].Source && s.File == current.Properties["File"] &&
                        s.Section == section && s.Key == key && s.BuildConditions.Length == 0).Take(2).ToArray();
                    if (matches.Length != 1) continue;
                    reads.Add(new(current.Properties["File"], section, key, ReviewAnalysisSession.Symbol(reader),
                        indices[ordinal][0].Text, ordinal, row[0].Source, reader.Header[0].Source));
                }

                var consumers = session.Functions.Where(f => f.Scope == reader.Scope &&
                    f.Body.Any(t => t.Text == "clamp") && f.Body.Any(t => t.Text == reader.Name)).ToArray();


                foreach (var consumer in consumers)
                {
                    try
                    {
                        ReadTransfer(consumer, observed, open);
                    }
                    catch (Open error)
                    {
                        open.Add("Consumer:" + consumer.Name + ":" + error.Message);
                    }
                }


                void ReadTransfer(CppBlock consumer, List<IndexedScalarObservation> result, List<string> errors)
                {
                    var consumerHeader = new Cursor(consumer.Header);
                    consumerHeader.Take("inline? $n1 :: $n2 :: $record $fn ( )");
                    consumerHeader.End();
                    var c = Body(consumer);
                    c.Take("$n1 :: $n2 :: $record $out ;");
                    if (new[] { "n1", "n2", "record" }.Any(k => c[k] != consumerHeader[k]))
                        throw new Open("LocalOutputRecordMismatch");
                    var record = One(index.Blocks.Where(b => b.Kind == "struct" && b.Name == c["record"] &&
                        b.Scope == c["n1"] + "::" + c["n2"]), "OutputRecordBinding");
                    if (record.Conditions.Length > 0 || record.Body.Any(Untrusted))
                        throw new Open("OutputRecordBuildOrMacro");
                    var memberTypes = new Dictionary<string, string>(StringComparer.Ordinal);
                    foreach (var statement in CppContractIndex.Split(record.Body, ";"))
                    {
                        if (Cursor.Try(statement, "bool operator == ( const $T & ) const = default", out var equality) &&
                            equality["T"] == record.Name)
                            continue;
                        if (statement.Length < 4 || statement[0].Text is not ("int" or "unsigned" or "bool"))
                            throw new Open("OutputRecordInitializerEffect");
                        foreach (var member in CppContractIndex.Split(statement[1..]))
                        {
                            if (member.Length != 3 || !member[0].Identifier || member[1].Text != "=" ||
                                !int.TryParse(member[2].Text, NumberStyles.None, CultureInfo.InvariantCulture, out _) &&
                                member[2].Text is not ("true" or "false") ||
                                !memberTypes.TryAdd(member[0].Text, statement[0].Text))
                                throw new Open("OutputRecordInitializerEffect");
                        }
                    }
                    var output = c["out"];
                    var transfers = new List<Cursor>();
                    var assignments = new HashSet<string>(StringComparer.Ordinal);
                    while (!c.Peek("return"))
                    {
                        var statement = c.TakeStatement();
                        var s = new Cursor(statement);
                        s.Set("out", output);
                        s.Set("read", reader.Name);
                        if (s.TryTake("$out . $field = std :: clamp ( $read ( $ordinal ) , $N_low , $N_high ) ;"))
                        {
                            s.End();
                            if (!assignments.Add(s["field"]))
                                throw new Open("RepeatedOutputFieldAssignment");
                            transfers.Add(s);
                            continue;
                        }
                        var knownNeighbor = s.TryTake("$out . $field = $read ( $ordinal ) == 1 ? 1u : 0u ;") ||
                            s.TryTake("$out . $field = static_cast < unsigned > ( std :: clamp ( $read ( $ordinal ) , 0 , 2 ) ) ;") ||
                            s.TryTake("$out . $field = $read ( $ordinal ) != 0 ;");
                        if (!knownNeighbor)
                            throw new Open("UnknownNeighborEffectInLookTransfer");
                        s.End();
                        if (!assignments.Add(s["field"]))
                            throw new Open("RepeatedOutputFieldAssignment");
                    }
                    c.Take("return $out ;");
                    c.End();
                    foreach (var transfer in transfers)
                    {
                        try
                        {
                            var ordinal = Array.FindIndex(indices, x => x[0].Text == transfer["ordinal"]);
                            if (ordinal < 0)
                                throw new Open("OptionIndexNotBound");
                            var option = optionRows[ordinal];
                            if (option.Length < 3 || option[0].Text != "{" || option[^1].Text != "}")
                                throw new Open("OptionInitializerShape");
                            var fields = CppContractIndex.Split(index.Expand(option[1..^1]));
                            if (fields.Length != 9 || fields.Any(tokens => tokens.Any(Untrusted)) ||
                                fields[5].Length != 1 || fields[5][0].Text != "nullptr")
                                throw new Open("FixedIntegerDomainUnresolved");
                            var low = transfer.Number("N_low");
                            var high = transfer.Number("N_high");
                            if (low >= high || index.Constant(fields[6], table.Scope) != "0" ||
                                index.Constant(fields[7], table.Scope) != low.ToString(CultureInfo.InvariantCulture) ||
                                index.Constant(fields[8], table.Scope) != high.ToString(CultureInfo.InvariantCulture))
                                throw new Open("DeclarationAndClampDiffer");
                            var setting = One(semantic.Settings.Where(s => s.Sources.Length > 0 &&
                                s.Sources[0] == option[0].Source), "IndependentOptionMetadataMissing");
                            if (!setting.MetadataComplete || setting.File != current.Properties["File"] ||
                                setting.Type != "Integer" || setting.Minimum != low || setting.Maximum != high ||
                                setting.Default is not {} fallback || fields[4].Length != 1 || fields[4][0].Literal != fallback)
                                throw new Open("OptionDomainOrReaderDefaultMismatch");
                            if (semantic.Writers.Any(w => (w.File is null || w.File.Equals(setting.File, StringComparison.OrdinalIgnoreCase)) &&
                                w.Assignments.Select(a => a.Split('|')).Any(a => a.Length >= 3 &&
                                    a[0].Equals(setting.Section, StringComparison.OrdinalIgnoreCase) &&
                                    a[1].Equals(setting.Key, StringComparison.OrdinalIgnoreCase))))
                                throw new Open("CompetingLiteralWriterForScalar");
                            var field = transfer["field"];
                            if (memberTypes.GetValueOrDefault(field) != "int")
                                throw new Open("OutputFieldIsNotInt");
                            var witness = session.Region(option[0].Source, option[^1].Source, "IndexedScalarDeclaration");
                            var identity = EvidencePolicy.Id(JsonSerializer.SerializeToUtf8Bytes(new {
                                IndexedScalarEpoch, setting.File, setting.Section, setting.Key, fallback, low, high, field,
                                Conversion = "WideDecimalToIntThenClamp", Current = current.SemanticIdentity }));
                            var preset = ObservePreset(session, table, type, body["alias"] + "::" + storeFunction.Name, transfer["ordinal"]);
                            result.Add(new(session.InputIdentity, setting.Section, setting.Key, ordinal, field, fallback, low, high,
                                identity, preset.Effect, [currentSource, aliasWitness, indexWitness, witness, session.Function(reader),
                                    session.Function(consumer), session.Region(record.Header[0].Source, record.End ?? record.Source, "OutputFieldType"), ..preset.References]));
                        }
                        catch (Open error)
                        {
                            errors.Add("Option:" + transfer["ordinal"] + ":" + error.Message);
                        }
                    }
                }
            }

            Cursor Body(CppBlock f)
            {
                index.Budget.Check();
                if (f.Body.Length > 512 || f.Conditions.Length > 0 || f.Header.Concat(f.Body).Any(Untrusted) ||
                    session.Diagnostics[f.Source.File].Any(d => d.Source.Line >= f.Header[0].Source.Line &&
                        d.Source.Line <= (f.End?.Line ?? f.Source.Line)))
                    throw new Open("SourceRegionNotClosed");
                return new(f.Body);
            }

            bool Untrusted(CppToken t) => t.Conditions.Length > 0 || t.Text.StartsWith('#') ||
                index.ObjectMacros.Contains(t.Text) || index.Macros.ContainsKey(t.Text);
        }
        catch (Open error)
        {
            return new([], [error.Message]);
        }
    }

    private static (string Effect, ImmutableArray<SemanticSourceWitness> References) ObservePreset(
        ReviewAnalysisSession session, CppAggregate table, CppBlock indexType, string storeCall, string ordinal)
    {
        var groups = session.Index.Aggregates.Where(a => a.Type == indexType.Name && a.Source.File == indexType.Source.File &&
            CppContractIndex.Split(a.Value).Any(v => v.Length == 1 && v[0].Text == ordinal)).ToArray();
        foreach (var group in groups)
        foreach (var use in session.Functions.Where(f => f.Source.File == group.Source.File && f.Body.Any(t => t.Text == group.Name)))
        {
            var calls = session.Calls[use];
            if (!calls.Any(c => c.Name == storeCall && c.Arguments.Length == 2 &&
                c.Arguments[0].Any(t => t.Text == group.Name) && c.Arguments[0].Any(t => t.Text == table.Name)))
                continue;
            return ("IndexedGroupCanStoreSameOption;OrderBeforeFirstReadNotProven",
                [session.Region(group.Source, group.Value[^1].Source, "PresetIndexGroup"), session.Function(use)]);
        }
        return ("NoMatchedPresetWrite;AbsenceNotProven", []);
    }

    private static bool Before(ContractSpan left, ContractSpan right) =>
        left.Line < right.Line || left.Line == right.Line && left.Column < right.Column;

    private static T One<T>(IEnumerable<T> items, string failure)
    {
        var candidates = items.Take(2).ToArray();
        return candidates.Length == 1 ? candidates[0] : throw new Open(failure);
    }
}
