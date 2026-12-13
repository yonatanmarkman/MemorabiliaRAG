using MemorabiliaRAG.Core.Models;
using MemorabiliaRAG.Core.Structured;

namespace MemorabiliaRAG.Core.Tests.Structured;

public class StructuredQueryParserTests
{
    // Questions that must NOT be handled by the structured route (they go to RAG).
    [Theory]
    [InlineData("Items by Metallica")]
    [InlineData("What items do I have signed by Fear Factory?")]
    [InlineData("Which Metallica items do I have?")]
    [InlineData("Accept or UDO")]
    [InlineData("Items from Graspop 2015")]
    public void Parse_NonStructuredQuestion_ReturnsNull(string question)
    {
        Assert.Null(StructuredQueryParser.Parse(question));
    }

    [Theory]
    [InlineData("How many items do I have?", StructuredKind.Count)]
    [InlineData("How many Metallica items?", StructuredKind.Count)]
    [InlineData("How many Drowning Pool items do I have?", StructuredKind.Count)]
    [InlineData("What is my oldest item?", StructuredKind.Oldest)]
    [InlineData("What is my most recent item?", StructuredKind.Newest)]
    [InlineData("What did I get in 2016?", StructuredKind.List)]
    [InlineData("Items obtained in 2023 by Drowning Pool", StructuredKind.List)]
    public void Parse_StructuredQuestion_DetectsKind(string question, StructuredKind expectedKind)
    {
        StructuredQuery? query = StructuredQueryParser.Parse(question);

        Assert.NotNull(query);
        Assert.Equal(expectedKind, query.Kind);
        Assert.Null(query.UnsupportedReason);
    }

    [Theory]
    [InlineData("How many items did I obtain in 2022?", 2022)]
    [InlineData("What did I get in 2016?", 2016)]
    [InlineData("Items obtained in 2023 by Drowning Pool", 2023)]
    public void Parse_ObtainWordWithYear_BecomesYearFilter(string question, int expectedYear)
    {
        StructuredQuery? query = StructuredQueryParser.Parse(question);

        Assert.NotNull(query);
        Assert.Equal(expectedYear, query.Year);
    }

    // Without an obtain word the year may be part of a name, so it must stay a keyword.
    [Theory]
    [InlineData("How many Graspop 2015 items?", "2015")]
    [InlineData("How many items from Graspop 2015?", "2015")]
    public void Parse_YearWithoutObtainWord_StaysAKeyword(string question, string expectedYearKeyword)
    {
        StructuredQuery? query = StructuredQueryParser.Parse(question);

        Assert.NotNull(query);
        Assert.Null(query.Year);
        Assert.Contains(expectedYearKeyword, query.Keywords);
    }

    [Theory]
    [InlineData("How many Metallica items?", new[] { "metallica" })]
    [InlineData("Items obtained in 2023 by Drowning Pool", new[] { "drowning", "pool" })]
    [InlineData("How many items from Graspop 2015?", new[] { "graspop", "2015" })]
    [InlineData("What did I get in 2016?", new string[] { })]
    public void Parse_ExtractsKeywords_WithoutIntentWordsOrYearFilter(string question, string[] expectedKeywords)
    {
        StructuredQuery? query = StructuredQueryParser.Parse(question);

        Assert.NotNull(query);
        Assert.Equal(expectedKeywords, query.Keywords);
    }

    [Theory]
    [InlineData("How many Accept or UDO items do I have?")]
    [InlineData("How many Metallica or Megadeth items?")]
    [InlineData("Items obtained in 2023 or 2024")]
    public void Parse_CompoundStructuredQuestion_IsMarkedUnsupported(string question)
    {
        StructuredQuery? query = StructuredQueryParser.Parse(question);

        Assert.NotNull(query);
        Assert.NotNull(query.UnsupportedReason);
    }
}

// Runs hand-built queries through the executor, without the parser.
public class StructuredQueryExecutorTests
{
    private static readonly List<MemorabiliaItem> Items =
    [
        new MemorabiliaItem { Id = "1", ItemDescription = "Metallica signed CD", YearObtained = 2012 },
        new MemorabiliaItem { Id = "2", ItemDescription = "Metallica signed drumhead", DateObtained = new DateOnly(2018, 5, 1) },
        new MemorabiliaItem { Id = "3", ItemDescription = "Slayer signed LP", YearObtained = 2010 },
        new MemorabiliaItem { Id = "4", ItemDescription = "Metallica signed poster" } // no date
    ];

    [Fact]
    public void Execute_Count_CountsOnlyItemsContainingKeyword()
    {
        string keyword = "metallica";
        string[] expectedIds = ["1", "2", "4"];
        StructuredQuery query = new StructuredQuery(StructuredKind.Count, null, [keyword]);

        StructuredAnswer answer = StructuredQueryExecutor.Execute(query, Items);

        Assert.StartsWith($"{expectedIds.Length} item(s)", answer.Text);
        Assert.Equal(expectedIds, answer.Items.Select(i => i.Id));
    }

    // Item 2 only has an exact date, so this also checks that its year is used.
    [Theory]
    [InlineData(StructuredKind.Oldest, "1", 2012)]
    [InlineData(StructuredKind.Newest, "2", 2018)]
    public void Execute_OldestOrNewest_PicksTargetYear_AndReportsUndatedItems(
        StructuredKind kind, string expectedId, int expectedYear)
    {
        string keyword = "metallica";
        string expectedUndatedNote = "1 matching item(s) have no obtained date";
        StructuredQuery query = new StructuredQuery(kind, null, [keyword]);

        StructuredAnswer answer = StructuredQueryExecutor.Execute(query, Items);

        MemorabiliaItem picked = Assert.Single(answer.Items);
        Assert.Equal(expectedId, picked.Id);
        Assert.Contains($"year obtained is {expectedYear}", answer.Text);
        Assert.Contains(expectedUndatedNote, answer.Text);
    }

    [Fact]
    public void Execute_List_WithNoMatches_SaysSo()
    {
        int yearWithNoItems = 1999;
        string expectedText = $"No items obtained in {yearWithNoItems}.";
        StructuredQuery query = new StructuredQuery(StructuredKind.List, yearWithNoItems, []);

        StructuredAnswer answer = StructuredQueryExecutor.Execute(query, Items);

        Assert.Equal(expectedText, answer.Text);
        Assert.Empty(answer.Items);
    }
}

// Parses a question and executes the result, covering both steps together.
public class StructuredQueryParseAndExecuteTests
{
    private static MemorabiliaItem Item(string id, string description, int? year)
        => new MemorabiliaItem { Id = id, ItemDescription = description, YearObtained = year };

    private static readonly List<MemorabiliaItem> Items =
    [
        Item("1", "Drowning Pool - Sinner signed CD", 2023),
        Item("2", "Drowning Pool - Resilience signed CD", 2023),
        Item("3", "Drowning Pool - Full Circle signed CD", 2021),
        Item("4", "Metallica - Black Album signed", 2023),
        Item("5", "Metal Hammer magazine signed by Metallica fans", 2019),
        Item("6", "Fear Factory - Obsolete signed CD", 2015),
    ];

    private static StructuredAnswer Run(string question)
        => StructuredQueryExecutor.Execute(StructuredQueryParser.Parse(question)!, Items);

    [Theory]
    [InlineData("How many items did I obtain in 2023?", 3)]
    [InlineData("How many Drowning Pool items do I have?", 3)]
    [InlineData("Items obtained in 2023 by Drowning Pool", 2)]
    [InlineData("How many Slayer items do I have?", 0)]
    public void Run_CountsMatchingItems(string question, int expectedCount)
    {
        StructuredAnswer answer = Run(question);

        Assert.StartsWith($"{expectedCount} item(s)", answer.Text);
        Assert.Equal(expectedCount, answer.Items.Count);
    }

    [Theory]
    [InlineData("What is my oldest item?", 2015)]
    [InlineData("What is my newest item?", 2023)]
    public void Run_OldestOrNewest_ReportsTargetYear(string question, int expectedYear)
    {
        StructuredAnswer answer = Run(question);

        Assert.Contains($"year obtained is {expectedYear}", answer.Text);
    }

    [Fact]
    public void Run_ZeroMatches_StillEchoesInterpretedFilter()
    {
        string question = "How many Slayer items do I have?";
        string expectedKeyword = "slayer";
        int expectedCount = 0;

        StructuredAnswer answer = Run(question);

        Assert.StartsWith($"{expectedCount} item(s)", answer.Text);
        Assert.Contains(expectedKeyword, answer.Text);
    }
}
