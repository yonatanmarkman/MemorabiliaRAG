
namespace MemorabiliaRAG.Core;

internal static class StructuredConstants
{
    // Words that express the intent of the question, not what to look for.
    public static readonly HashSet<string> IntentWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "how", "many", "number", "count", "did", "does", "have", "has", "own",
        "oldest", "earliest", "newest", "latest", "most", "recent", "recently",
        "acquire", "acquired", "got", "bought", "received", "added",
        "collected", "item", "items", "collection", "year", "from", "the", "which", "what", "was", "were",
        "show", "list", "all", "give", "find", "me", "by"
    };

    public static readonly string ErrorUnsupportedCountingOfSeveralParts = 
        "This looks like a counting or ordering question with more than one part " +
        "(\"or\" / \"and\"). Counting across several parts is not supported yet. " +
        "Ask about one band, item type or year at a time.";
}