using System.Text.RegularExpressions;


namespace MemorabiliaRAG.Core;

internal static partial class QueryRegexes
{
    private const RegexOptions Opts = RegexOptions.IgnoreCase;

    [GeneratedRegex(@"\b(how\s+many|number\s+of|count)\b", Opts)]
    public static partial Regex CountRx { get; }

    [GeneratedRegex(@"\b(oldest|earliest)\b", Opts)]
    public static partial Regex OldestRx { get; }

    [GeneratedRegex(@"\b(newest|latest|most\s+recent(ly)?)\b", Opts)]
    public static partial Regex NewestRx { get; }

    [GeneratedRegex(@"\b(obtain(ed|s|ing)?|acquir(e|ed|es|ing)|got(ten)?|get(s|ting)?|bought|buy(s|ing)?|purchas(e|ed|es|ing)|receiv(e|ed|es|ing)|add(ed|s|ing)?|collect(ed|s|ing)?)\b", Opts)]
    public static partial Regex ObtainRx { get; }

    [GeneratedRegex(@"\b(19|20)\d{2}\b", Opts)]
    public static partial Regex YearRx { get; }

    [GeneratedRegex(@"\s(or|and)\s", Opts)]
    public static partial Regex CompoundRx { get; }
}
