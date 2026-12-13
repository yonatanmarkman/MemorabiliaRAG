using MemorabiliaRAG.Core.Models;
using MemorabiliaRAG.Core.Retrieval;

namespace MemorabiliaRAG.Core.Tests.Retrieval;

public class SearchTests
{
    private static EmbeddedItem MakeItem(string id, string description, params float[] vector)
    {
        return new EmbeddedItem
        {
            Item = new MemorabiliaItem { Id = id, ItemDescription = description },
            Vector = vector
        };
    }

    [Fact]
    public void SimilaritySearch_OrdersByCosine_AndDropsItemsBelowThreshold()
    {
        EmbeddedItem exact = MakeItem("1", "Exact", 1f, 0f);
        EmbeddedItem orthogonal = MakeItem("2", "Orthogonal", 0f, 1f);  // cosine 0
        EmbeddedItem diagonal = MakeItem("3", "Diagonal", 1f, 1f);      // cosine ~0.707
        float[] query = [1f, 0f];

        List<EmbeddedItem> result = new SimilaritySearch()
            .FindTopMatches(query, [orthogonal, diagonal, exact], topK: 5, minSimilarity: 0.4);

        Assert.Equal(["1", "3"], result.Select(r => r.Item.Id));
    }

    [Fact]
    public void HybridSearch_KeywordMatch_BreaksTieBetweenEquallySimilarItems()
    {
        EmbeddedItem slayer = MakeItem("1", "Slayer signed CD", 1f, 0f);
        EmbeddedItem metallica = MakeItem("2", "Metallica signed CD", 1f, 0f);
        float[] query = [1f, 0f];
        List<string> keywords = ["metallica"];

        List<EmbeddedItem> result = new HybridSearch()
            .FindTopMatches(keywords, query, [slayer, metallica]);

        Assert.Equal(["2", "1"], result.Select(r => r.Item.Id));
    }

    [Fact]
    public void ExtractKeywords_RemovesStopWordsPunctuationAndShortWords()
    {
        List<string> keywords = HybridSearch.ExtractKeywords("Which Fear Factory items do I have?");

        Assert.Equal(["fear", "factory"], keywords);
    }

    [Fact]
    public void CandidateWithMultipleScores_CombinesScoresWithConfiguredWeights()
    {
        CandidateWithMultipleScores candidate = new CandidateWithMultipleScores
        {
            Candidate = MakeItem("1", "Any", 1f),
            SemanticScore = 0.5,
            KeywordScore = 1.0
        };

        double expected = (0.5 * Constants.SemanticWeight) + (1.0 * Constants.KeywordWeight);
        Assert.Equal(expected, candidate.FinalScore, precision: 10);
    }
}
