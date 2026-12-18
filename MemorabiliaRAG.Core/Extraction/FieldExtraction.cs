using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using OpenAI.Chat;
using MemorabiliaRAG.Core.Models;

namespace MemorabiliaRAG.Core.Extraction;

// ============================================================================
// Constants
// ============================================================================

public static class FieldExtractionConstants
{
    // ---- Extraction ----

    // Change this when the prompt or the allowed types change: every row is then re-extracted.
    public const string PromptVersion = "v2";

    // Number of rows sent to the LLM in one request.
    public const int BatchSize = 25;

    // One retry per batch: this runs once at index time, so fail loudly after that.
    public const int MaxAttemptsPerBatch = 2;

    // Must be declared before SystemPrompt, which embeds it.
    public static readonly string[] AllowedTypes =
    [
        "CD", "Vinyl", "DVD", "Cassette", "Poster", "Photo", "Print", "Card", "Book",
        "Magazine", "Booklet", "Setlist", "LyricSheet", "Drumhead", "Drumsticks",
        "Pick", "Ticket", "Flag", "Other"
    ];

    public const string FallbackType = "Other";

    // Values the LLM sometimes returns as text instead of a JSON null.
    public static readonly string[] NullLikeValues = ["null", "n/a"];

    public const string EmptyNotesPlaceholder = "(none)";

public static readonly string SystemPrompt = $$"""
        You extract structured fields from rows of a collection of autographed items.
        Each input row looks like: [n] Item: <description> | Notes: <notes>
        Return one JSON object: {"items":[{"n":1,"band":...,"title":...,"signers":[...],"signedByWholeBand":true,"itemTypes":[...],"eventOrTour":...,"signatureCondition":...}]}
        Return exactly one entry per input row, using the same n.

        Rules:
        - Use only what the text says. Do not add outside knowledge, such as who is a member of which band.
        - band: the band or artist the item is about. A solo artist listed by name is the band. If several bands are named, use the first one. If a band and then an individual is named, use the band name.
        - title: the name of the album, single, DVD, book or other product, without the band name and without the format word (CD, vinyl, poster).
          For a bundle, use the title of the main item. Null when no title is stated.
        - signers: the individual people the text says signed this item, spelled as in the text. Use [] when none are named.
          Do not list people who only sold the item, confirmed its authenticity, or signed a different copy.
          Do not list band members who are not named in the text.
        - signedByWholeBand: true when the text says the band, all members, or a number of members signed ("the four members", "three original members").
          This field is false when the text names specific individuals, or says nothing about who signed.
          This field is true when the item title mentions one individual and the text names the same individual as in the item title.
        - itemTypes: every kind of physical item included, main item first.
          Allowed values only: {{string.Join(", ", AllowedTypes)}}.
          Mapping:
          LP, record, box set of records -> Vinyl;
          CD, digipak, box set of CDs -> CD;
          print, litho, lithograph -> Print;
          photo, photograph, glossy -> Photo;
          signed card, art card, postcard -> Card;
          Magazine, Kerrang, Metal Hammer, Outburn issues -> Magazine;
          guitar pick -> Pick.
          The word "bundle" is not a type. Use 'Other' for anything else.
        - eventOrTour: a named tour, festival, concert or meet and greet the item is tied to (for example "European Tour 2025"). Otherwise null.
        - signatureCondition: only when the notes describe a problem or oddity of the signature itself (smudged, faded, different placement).
          Use a short phrase. Otherwise null.
          Do not mention sealing, packaging or where the item was obtained.
        - Spell names exactly as in the text, and spell the same name the same way every time.
        - If a field is not stated, use null (or [] for signers). Do not guess.

        Examples (invented bands):
        [1] Item: Iron Meadow - Night Roads signed CD | Notes: (none)
        {"n":1,"band":"Iron Meadow","title":"Night Roads","signers":[],"signedByWholeBand":false,"itemTypes":["CD"],"eventOrTour":null,"signatureCondition":null}
        [2] Item: Iron Meadow - Night Roads autographed CD and poster | Notes: Signed by Dana and the three other members.
        {"n":2,"band":"Iron Meadow","title":"Night Roads","signers":["Dana"],"signedByWholeBand":true,"itemTypes":["CD","Poster"],"eventOrTour":null,"signatureCondition":null}
        [3] Item: Mara Voss - Glass Rooms autographed vinyl LP | Notes: Signed at the Glass Rooms Tour 2024 meet and greet. Signature is faded on the left.
        {"n":3,"band":"Mara Voss","title":"Glass Rooms","signers":[],"signedByWholeBand":false,"itemTypes":["Vinyl"],"eventOrTour":"Glass Rooms Tour 2024 meet and greet","signatureCondition":"faded"}
        [4] Item: Rotem Smotri - The 'No Regrets' Solo Sessions CD | Notes: Signed by Rotem Smotri after the acoustic show Meet & Greet.
        {"n":1,"band":"Rotem Smotri","title":"The 'No Regrets' Solo Sessions","signers":["Rotem Smotri"],"signedByWholeBand":true,"itemTypes":["CD"],"eventOrTour":null,"signatureCondition":null}
        """;

    // ---- JSON property names in the LLM response ----

    public const string ItemsProperty = "items";
    public const string IndexProperty = "n";
    public const string BandProperty = "band";
    public const string TitleProperty = "title";
    public const string SignersProperty = "signers";
    public const string SignedByWholeBandProperty = "signedByWholeBand";
    public const string ItemTypesProperty = "itemTypes";
    public const string EventOrTourProperty = "eventOrTour";
    public const string SignatureConditionProperty = "signatureCondition";

    // ---- Cache ----

    public static readonly JsonSerializerOptions CacheJsonOptions = new() { WriteIndented = true };

    // ---- Validation report ----

    // Many rows are written as "Band - Item".
    public const string BandSeparator = " - ";

    public const string MissingValuePlaceholder = "(none)";
}

// ============================================================================
// Models
// ============================================================================

/// <summary>Structured fields extracted once from an item's description and notes.</summary>
public record ItemFields
{
    public required string Id { get; init; }
    public string? Band { get; init; }
    public string? Title { get; init; }                  // album or product name, without band or format
    public List<string> Signers { get; init; } = [];     // individuals the text names as signers
    public bool SignedByWholeBand { get; init; }         // the text says the band or its members signed
    public List<string> ItemTypes { get; init; } = [];   // main item first; bundles can have several
    public string? EventOrTour { get; init; }
    public string? SignatureCondition { get; init; }

    /// <summary>
    /// Everyone to match for "signed by" questions: the band (or solo artist) when the whole band
    /// signed or no individual is named, plus the named individuals. Computed, not stored.
    /// For a group this means "the band as listed", not a verified member list.
    /// </summary>
    [JsonIgnore]
    public List<string> SignedBy
    {
        get
        {
            List<string> result = [];
            if (Band is not null && (SignedByWholeBand || Signers.Count == 0))
                result.Add(Band);

            result.AddRange(Signers);
            return [.. result.Distinct(StringComparer.OrdinalIgnoreCase)];
        }
    }
}

public record FieldsCacheEntry(string Hash, ItemFields Fields);

// ============================================================================
// Step 1: Extraction (LLM)
// ============================================================================

/// <summary>One-time LLM extraction. Run from the console app, never at API startup.</summary>
public class FieldExtractor
{
    private readonly ChatClient _client;
    private readonly ChatCompletionOptions _options = new()
    {
        ResponseFormat = ChatResponseFormat.CreateJsonObjectFormat()
    };

    public FieldExtractor(string apiKey, string model)
    {
        _client = new ChatClient(model, apiKey);
    }

    /// <summary>Identifies the input an item was extracted from, so changed rows can be detected.</summary>
    public static string HashOf(MemorabiliaItem item)
        => Convert.ToHexString(SHA256.HashData(
            Encoding.UTF8.GetBytes($"{FieldExtractionConstants.PromptVersion}|{item.ItemDescription}|{item.Notes}")));

    public async Task<List<ItemFields>> ExtractAsync(
        List<MemorabiliaItem> items, IProgress<int>? progress = null)
    {
        List<ItemFields> results = [];
        int batchSize = FieldExtractionConstants.BatchSize;

        for (int start = 0; start < items.Count; start += batchSize)
        {
            List<MemorabiliaItem> batch = [.. items.Skip(start).Take(batchSize)];
            results.AddRange(await ExtractBatchAsync(batch));
            progress?.Report(Math.Min(start + batchSize, items.Count));
        }

        return results;
    }

    private async Task<List<ItemFields>> ExtractBatchAsync(List<MemorabiliaItem> batch)
    {
        List<ChatMessage> messages =
        [
            new SystemChatMessage(FieldExtractionConstants.SystemPrompt),
            new UserChatMessage(FormatBatch(batch))
        ];

        for (int attempt = 1; ; attempt++)
        {
            ChatCompletion completion = await _client.CompleteChatAsync(messages, _options);
            try
            {
                return ParseResponse(completion.Content[0].Text, batch);
            }
            catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
            {
                if (attempt >= FieldExtractionConstants.MaxAttemptsPerBatch)
                    throw new InvalidOperationException(
                        $"Field extraction failed for the batch starting at item '{batch[0].Id}': {ex.Message}", ex);
            }
        }
    }

    /// <summary>Formats the batch as numbered rows: "[n] Item: ... | Notes: ...".</summary>
    private static string FormatBatch(List<MemorabiliaItem> batch)
        => string.Join("\n", batch.Select((item, i) =>
            $"[{i + 1}] Item: {item.ItemDescription} | Notes: {FormatNotes(item.Notes)}"));

    private static string FormatNotes(string? notes)
        => string.IsNullOrWhiteSpace(notes) ? FieldExtractionConstants.EmptyNotesPlaceholder : notes;

    private static List<ItemFields> ParseResponse(string json, List<MemorabiliaItem> batch)
    {
        using JsonDocument doc = JsonDocument.Parse(json);
        Dictionary<int, ItemFields> fieldsByRowNumber = [];

        foreach (JsonElement element in doc.RootElement
            .GetProperty(FieldExtractionConstants.ItemsProperty)
            .EnumerateArray())
        {
            int rowNumber = element.GetProperty(FieldExtractionConstants.IndexProperty).GetInt32();
            if (rowNumber < 1 || rowNumber > batch.Count)
                continue;

            fieldsByRowNumber[rowNumber] = ParseItem(element, batch[rowNumber - 1].Id);
        }

        if (fieldsByRowNumber.Count != batch.Count)
            throw new InvalidOperationException($"Expected {batch.Count} results, got {fieldsByRowNumber.Count}.");

        return [.. batch.Select((_, i) => fieldsByRowNumber[i + 1])];
    }

    private static ItemFields ParseItem(JsonElement element, string id)
        => new()
        {
            Id = id,
            Band = ReadString(element, FieldExtractionConstants.BandProperty),
            Title = ReadString(element, FieldExtractionConstants.TitleProperty),
            Signers = ReadStringList(element, FieldExtractionConstants.SignersProperty),
            SignedByWholeBand = ReadBool(element, FieldExtractionConstants.SignedByWholeBandProperty),
            ItemTypes = ReadItemTypes(element),
            EventOrTour = ReadString(element, FieldExtractionConstants.EventOrTourProperty),
            SignatureCondition = ReadString(element, FieldExtractionConstants.SignatureConditionProperty)
        };

    /// <summary>Reads a trimmed string property, treating empty and null-like text as null.</summary>
    private static string? ReadString(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out JsonElement property) || property.ValueKind != JsonValueKind.String)
            return null;

        return NormalizeText(property.GetString());
    }

    /// <summary>Reads an array of strings. Empty and null-like entries are dropped, duplicates removed.</summary>
    private static List<string> ReadStringList(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out JsonElement array) || array.ValueKind != JsonValueKind.Array)
            return [];

        return array.EnumerateArray()
            .Where(v => v.ValueKind == JsonValueKind.String)
            .Select(v => NormalizeText(v.GetString()))
            .OfType<string>()
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static bool ReadBool(JsonElement element, string name)
        => element.TryGetProperty(name, out JsonElement property) && property.ValueKind == JsonValueKind.True;

    private static string? NormalizeText(string? text)
    {
        string value = text?.Trim() ?? "";
        bool isNullLike = value.Length == 0
            || FieldExtractionConstants.NullLikeValues.Any(n => value.Equals(n, StringComparison.OrdinalIgnoreCase));

        return isNullLike ? null : value;
    }

    /// <summary>Reads the item types, mapping each to its allowed spelling, or to the fallback type.</summary>
    private static List<string> ReadItemTypes(JsonElement element)
    {
        if (!element.TryGetProperty(FieldExtractionConstants.ItemTypesProperty, out JsonElement array)
            || array.ValueKind != JsonValueKind.Array)
            return [];

        return array.EnumerateArray()
            .Where(t => t.ValueKind == JsonValueKind.String)
            .Select(t => ToAllowedType(t.GetString()))
            .Distinct()
            .ToList();
    }

    private static string ToAllowedType(string? type)
        => FieldExtractionConstants.AllowedTypes.FirstOrDefault(allowed =>
               allowed.Equals(type?.Trim(), StringComparison.OrdinalIgnoreCase))
           ?? FieldExtractionConstants.FallbackType;
}

// ============================================================================
// Step 2: Cache (build from the console app, load from the API)
// ============================================================================

public static class FieldStore
{
    /// <summary>For the console app: extract only new or changed items, then save.</summary>
    public static async Task<Dictionary<string, ItemFields>> BuildAsync(
        List<MemorabiliaItem> items, FieldExtractor extractor, string path,
        IProgress<int>? progress = null)
    {
        Dictionary<string, FieldsCacheEntry> cache = File.Exists(path) 
                                                    ? ReadCache(path) 
                                                    : [];

        await ExtractStaleItemsAsync(items, extractor, cache, progress);
        RemoveDeletedItems(items, cache);
        Canonicalize(cache);

        File.WriteAllText(path, JsonSerializer.Serialize(cache, FieldExtractionConstants.CacheJsonOptions));

        return ToFieldsById(cache);
    }

    /// <summary>For the API: load the finished cache. Does not call the LLM.</summary>
    public static Dictionary<string, ItemFields> Load(string path)
    {
        if (!File.Exists(path))
            throw new FileNotFoundException(
                $"Field cache '{path}' not found. Build it with the console app first.");

        return ToFieldsById(ReadCache(path));
    }

    private static Dictionary<string, FieldsCacheEntry> ReadCache(string path)
        => JsonSerializer.Deserialize<Dictionary<string, FieldsCacheEntry>>(File.ReadAllText(path)) ?? [];

    /// <summary>Re-extracts items that are missing from the cache or whose input has changed.</summary>
    private static async Task ExtractStaleItemsAsync(
        List<MemorabiliaItem> items, FieldExtractor extractor,
        Dictionary<string, FieldsCacheEntry> cache, IProgress<int>? progress)
    {
        List<MemorabiliaItem> stale = [.. items.Where(item =>
            !cache.TryGetValue(item.Id, out FieldsCacheEntry? entry) || entry.Hash != FieldExtractor.HashOf(item))];

        if (stale.Count == 0)
            return;

        List<ItemFields> fresh = await extractor.ExtractAsync(stale, progress);
        for (int i = 0; i < stale.Count; i++)
            cache[stale[i].Id] = new FieldsCacheEntry(FieldExtractor.HashOf(stale[i]), fresh[i]);
    }

    /// <summary>Forgets items that are no longer in the spreadsheet.</summary>
    private static void RemoveDeletedItems(List<MemorabiliaItem> items, Dictionary<string, FieldsCacheEntry> cache)
    {
        HashSet<string> ids = [.. items.Select(item => item.Id)];
        foreach (string key in cache.Keys.Where(k => !ids.Contains(k)).ToList())
            cache.Remove(key);
    }

    // The same name can come back with different casing from different batches.
    // Keep the most frequent spelling of each, case-insensitively.
    private static void Canonicalize(Dictionary<string, FieldsCacheEntry> cache)
    {
        Dictionary<string, string> bandsCommonSpelling = MostCommonSpelling(cache.Values.Select(e => e.Fields.Band));
        Dictionary<string, string> signersCommonSpelling = MostCommonSpelling(cache.Values.SelectMany(e => e.Fields.Signers));

        foreach ((string id, FieldsCacheEntry entry) in cache.ToList())
        {
            ItemFields canonical = entry.Fields with
            {
                Band = ToCanonicalSpelling(bandsCommonSpelling, entry.Fields.Band),
                Signers = [.. entry.Fields.Signers
                    .Select(signer => signersCommonSpelling[signer.ToLowerInvariant()])
                    .Distinct()]
            };
            cache[id] = entry with { Fields = canonical };
        }
    }

    /// <summary>Maps each lower-cased name to its most frequent original spelling.</summary>
    private static Dictionary<string, string> MostCommonSpelling(IEnumerable<string?> values)
        => values
            .OfType<string>()
            .GroupBy(value => value.ToLowerInvariant())
            .ToDictionary(
                group => group.Key,
                group => group.GroupBy(spelling => spelling)
                              .MaxBy(spellingGroup => spellingGroup.Count())!
                              .Key);

    private static string? ToCanonicalSpelling(Dictionary<string, string> spellings, string? value)
        => value is null ? null : spellings[value.ToLowerInvariant()];

    private static Dictionary<string, ItemFields> ToFieldsById(Dictionary<string, FieldsCacheEntry> cache)
        => cache.ToDictionary(kv => kv.Key, kv => kv.Value.Fields);
}

// ============================================================================
// Step 3: Validation report
// ============================================================================

public static class FieldValidation
{
    /// <summary>
    /// Text report for the console. For rows written as "Band - Item", the text before the
    /// separator is compared with the extracted band. Review the disagreements by hand.
    /// </summary>
    public static string BuildReport(
        List<MemorabiliaItem> items, IReadOnlyDictionary<string, ItemFields> fields)
    {
        StringBuilder sb = new();

        AppendSeparatorAgreement(sb, items, fields);
        sb.AppendLine();
        AppendSignersNotInText(sb, items, fields);
        sb.AppendLine();
        AppendCoverage(sb, fields.Values);
        sb.AppendLine();
        AppendItemTypeCounts(sb, fields.Values);

        return sb.ToString();
    }

    private static void AppendSeparatorAgreement(
        StringBuilder sb, List<MemorabiliaItem> items, IReadOnlyDictionary<string, ItemFields> fields)
    {
        string separator = FieldExtractionConstants.BandSeparator;

        List<(MemorabiliaItem Item, string Prefix, string? Band)> withSeparator = [.. items
            .Where(i => i.ItemDescription
                         .Contains(separator))
            .Select(i => (i,                                                 // Item
                          i.ItemDescription.Split(separator, 2)[0].Trim(),   // Prefix
                          fields[i.Id].Band))];                              // Band

        List<(MemorabiliaItem Item, string Prefix, string? Band)> disagreements = withSeparator
            .Where(x => !string.Equals(x.Prefix, x.Band, StringComparison.OrdinalIgnoreCase))
            .ToList();

        int agreements = withSeparator.Count - disagreements.Count;
        sb.AppendLine($"Rows with '{separator}': {withSeparator.Count}. Band agrees with the text before the separator: " +
                      $"{agreements} ({100.0 * agreements / Math.Max(1, withSeparator.Count):F1}%).");

        sb.AppendLine();
        sb.AppendLine("Disagreements to review by hand (prefix | extracted band | description):");
        foreach ((MemorabiliaItem item, string prefix, string? band) in disagreements)
            sb.AppendLine($"  {prefix} | {band ?? FieldExtractionConstants.MissingValuePlaceholder} | {item.ItemDescription}");
    }

    /// <summary>A signer that is not written in the item's own text was probably invented by the model.</summary>
    private static void AppendSignersNotInText(
        StringBuilder sb, List<MemorabiliaItem> items, IReadOnlyDictionary<string, ItemFields> fields)
    {
        List<(MemorabiliaItem Item, string Signer)> notInText = [.. items
            .SelectMany(item => fields[item.Id].Signers
                .Where(signer => !TextContains(item, signer))
                .Select(signer => (item, signer)))];

        sb.AppendLine($"Signers not found in the item text or notes: {notInText.Count}");
        foreach ((MemorabiliaItem item, string signer) in notInText)
            sb.AppendLine($"  [{item.Id}] {signer} | {item.ItemDescription}");
    }

    private static bool TextContains(MemorabiliaItem item, string value)
        => $"{item.ItemDescription} {item.Notes}".Contains(value, StringComparison.OrdinalIgnoreCase);

    private static void AppendCoverage(StringBuilder sb, IEnumerable<ItemFields> fields)
    {
        List<ItemFields> all = [.. fields];

        int distinctBands = all
            .Where(f => f.Band is not null)
            .Select(f => f.Band!.ToLowerInvariant())
            .Distinct()
            .Count();

        sb.AppendLine($"Items with no band: {all.Count(f => f.Band is null)}");
        sb.AppendLine($"Items with no item type: {all.Count(f => f.ItemTypes.Count == 0)}");
        sb.AppendLine($"Items with a title: {all.Count(f => f.Title is not null)}");
        sb.AppendLine($"Distinct bands: {distinctBands}");
        sb.AppendLine($"With named signers: {all.Count(f => f.Signers.Count > 0)}, " +
                      $"signed by the whole band: {all.Count(f => f.SignedByWholeBand)}");
        sb.AppendLine($"With event or tour: {all.Count(f => f.EventOrTour is not null)}, " +
                      $"with signature condition: {all.Count(f => f.SignatureCondition is not null)}");
    }

    private static void AppendItemTypeCounts(StringBuilder sb, IEnumerable<ItemFields> fields)
    {
        sb.AppendLine("Item types:");
        foreach (IGrouping<string, string> group in fields
                     .SelectMany(f => f.ItemTypes)
                     .GroupBy(t => t)
                     .OrderByDescending(g => g.Count()))
            sb.AppendLine($"  {group.Key}: {group.Count()}");
    }
}
