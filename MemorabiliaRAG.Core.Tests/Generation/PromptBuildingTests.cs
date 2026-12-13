using MemorabiliaRAG.Core.Models;

namespace MemorabiliaRAG.Core.Tests.Generation;

// AnswerGenerator calls OpenAI directly, so these tests cover the parts of the
// prompt it builds that don't need the network: the user message and the item text.
public class PromptBuildingTests
{
    [Fact]
    public void GetUserChatMessage_PutsContextBeforeQuestion()
    {
        string message = Constants.GetUserChatMessage("[1] Metallica signed CD", "What Metallica items do I have?");

        Assert.Equal(
            "Collection items:\n[1] Metallica signed CD\n\nQuestion: What Metallica items do I have?",
            message);
    }

    [Fact]
    public void ToEmbeddingText_IncludesAllFields_AndPrefersExactDateOverYear()
    {
        MemorabiliaItem item = new MemorabiliaItem
        {
            Id = "1",
            ItemDescription = "Fear Factory - Obsolete signed CD",
            ItemSource = "Meet & Greet",
            YearObtained = 2019,
            DateObtained = new DateOnly(2019, 6, 14),
            Notes = "Signed by the whole band"
        };

        Assert.Equal(
            "Fear Factory - Obsolete signed CD. Source: Meet & Greet. Date obtained: 2019-06-14. Signed by the whole band",
            item.ToEmbeddingText());
    }

    [Fact]
    public void ToEmbeddingText_WithOnlyDescription_ReturnsDescription()
    {
        MemorabiliaItem item = new MemorabiliaItem { Id = "1", ItemDescription = "Slayer signed LP" };

        Assert.Equal("Slayer signed LP", item.ToEmbeddingText());
    }

    [Fact]
    public void AnswerPrompt_AsksForSourcesLine()
    {
        Assert.Contains("Sources used:", Constants.PromptForAnswerGenerator);
    }
}
