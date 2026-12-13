using System.Text.RegularExpressions;
using MemorabiliaRAG.Core.Models;
using MemorabiliaRAG.Core.Retrieval;

namespace MemorabiliaRAG.Core.Structured;

public enum StructuredKind { Count, Oldest, Newest, List }

/// <summary>
/// A question that must be answered by computing over the data, not by embedding search.
/// If UnsupportedReason is set, it means that the question 'looks structured'
/// but the parser cannot answer it safely,
/// so the caller should say so instead of falling back to RAG.
/// </summary>
public record StructuredQuery(
    StructuredKind Kind,
    int? Year,
    List<string> Keywords,
    string? UnsupportedReason = null);

public static class StructuredQueryParser
{
    /// <summary>Returns null when the question is not a structured one (use the RAG pipeline).</summary>
    public static StructuredQuery? Parse(string question)
    {
        // A year in query only counts as "year obtained" when the question says so.
        // Otherwise it stays a text keyword (it may be part of a name, like "Graspop 2015").
        int? year = null;
        string? yearText = null;
        if (QueryRegexes.ObtainRx.IsMatch(question))
        {
            Match m = QueryRegexes.YearRx.Match(question);
            if (m.Success)
            {
                year = int.Parse(m.Value);
                yearText = m.Value;
            }
        }

        StructuredKind? kind =
            QueryRegexes.CountRx.IsMatch(question) ? StructuredKind.Count :
            QueryRegexes.OldestRx.IsMatch(question) ? StructuredKind.Oldest :
            QueryRegexes.NewestRx.IsMatch(question) ? StructuredKind.Newest :
            QueryRegexes.ObtainRx.IsMatch(question) && year is not null ? StructuredKind.List :
            null;

        if (kind is null)
            return null;

        // Identify case where a compund structured query is asked.
        if (QueryRegexes.CompoundRx.IsMatch(question))
        {
            return new StructuredQuery(kind.Value, null, [],
                StructuredConstants.ErrorUnsupportedCountingOfSeveralParts);
        }

        List<string> keywords = HybridSearch.ExtractKeywords(question)
            .Where(w => !StructuredConstants.IntentWords.Contains(w)
                     && !QueryRegexes.ObtainRx.IsMatch(w)
                     && w != yearText)
            .ToList();

        return new StructuredQuery(kind.Value, year, keywords);
    }
}

public record StructuredAnswer(string Text, List<MemorabiliaItem> Items);

public static class StructuredQueryExecutor
{
    private const int MaxItemsReturned = 10;

    public static StructuredAnswer Execute(StructuredQuery q, IEnumerable<MemorabiliaItem> allItems)
    {
        List<MemorabiliaItem> matches = allItems
            .Where(i => q.Year is null || EffectiveYear(i) == q.Year)
            .Where(i => ContainsAllWords(i, q.Keywords))
            .ToList();

        string filter = Describe(q);

        if (q.Kind == StructuredKind.Count)
        {
            return new StructuredAnswer(
                $"{matches.Count} item(s) {filter}.",
                matches.Take(MaxItemsReturned).ToList());
        }

        if (q.Kind == StructuredKind.List)
        {
            string listText = matches.Count switch
            {
                0 => $"No items {filter}.",
                <= MaxItemsReturned => $"{matches.Count} item(s) {filter}:",
                _ => $"{matches.Count} item(s) {filter}. Showing the first {MaxItemsReturned}:"
            };

            return new StructuredAnswer(listText, matches.Take(MaxItemsReturned).ToList());
        }

        List<MemorabiliaItem> dated = matches
            .Where(i => EffectiveYear(i) is not null)
            .ToList();
        
        if (dated.Count == 0)
        {
            return new StructuredAnswer(
                $"No items {filter} have an obtained year, so they cannot be ordered.",
                []);
        }

        bool oldest = q.Kind == StructuredKind.Oldest;
        int target = oldest
            ? dated.Min(i => EffectiveYear(i)!.Value)
            : dated.Max(i => EffectiveYear(i)!.Value);

        List<MemorabiliaItem> inTargetYear = dated
            .Where(i => EffectiveYear(i) == target)
            .ToList();
        
        int undated = matches.Count - dated.Count;

        string text =
            $"Among items {filter}, the {(oldest ? "oldest" : "newest")} year obtained is {target} " +
            $"({inTargetYear.Count} item(s)). Order within a year is not available for items recorded by year only.";
        
        if (undated > 0)
            text += $" {undated} matching item(s) have no obtained date and were ignored.";

        return new StructuredAnswer(text, inTargetYear.Take(MaxItemsReturned).ToList());
    }

    // Year obtained: the explicit year if present, otherwise the year of the exact date.
    private static int? EffectiveYear(MemorabiliaItem i)
        => i.YearObtained ?? i.DateObtained?.Year;

    // Adjust the fields here if the name of the item lives elsewhere.
    private static string SearchableText(MemorabiliaItem i)
        => $"{i.ItemDescription} {i.ItemSource} {i.Notes}".ToLowerInvariant();

    private static bool ContainsAllWords(MemorabiliaItem item, List<string> keywords)
    {
        if (keywords.Count == 0)
            return true;

        HashSet<string> words = Regex
            .Matches(SearchableText(item), @"\b[\w']+\b")
            .Select(m => m.Value)
            .ToHashSet();

        return keywords.All(words.Contains);
    }

    // Always echo the interpreted filter, so a mis-parsed question is visible in the answer.
    private static string Describe(StructuredQuery q)
    {
        List<string> parts = [];
        if (q.Year is not null)
            parts.Add($"obtained in {q.Year}");
        if (q.Keywords.Count > 0)
            parts.Add($"containing all of the words \"{string.Join("\", \"", q.Keywords)}\" (exact word match)");

        return parts.Count == 0 ? "in the collection" : string.Join(" and ", parts);
    }
}