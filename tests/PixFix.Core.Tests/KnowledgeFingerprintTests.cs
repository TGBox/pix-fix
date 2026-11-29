using PixFix.Core.Knowledge;

namespace PixFix.Core.Tests;

/// <summary>Inhalts-Fingerabdruck für die Wissensübernahme (SPEC F18).</summary>
public sealed class KnowledgeFingerprintTests
{
    private static string Compute(
        string title = "Konnektor",
        string tags = "ti",
        string format = "xaml",
        string? content = "<FlowDocument />",
        string? contentAsset = null,
        params string[] images) =>
        KnowledgeFingerprint.Compute(title, tags, format, content, contentAsset, images);

    [Fact]
    public void SameContentGivesTheSameValue()
    {
        Assert.Equal(Compute(images: ["a", "b"]), Compute(images: ["a", "b"]));
        Assert.Equal(64, Compute().Length);
    }

    [Fact]
    public void SurroundingWhitespaceInTitleAndTagsDoesNotCount()
    {
        Assert.Equal(Compute(), Compute(title: " Konnektor ", tags: "ti "));
    }

    [Theory]
    [InlineData("Anderer Titel", "ti", "xaml", "<FlowDocument />", null)]
    [InlineData("Konnektor", "andere", "xaml", "<FlowDocument />", null)]
    [InlineData("Konnektor", "ti", "rtf", "<FlowDocument />", null)]
    [InlineData("Konnektor", "ti", "xaml", "<FlowDocument>x</FlowDocument>", null)]
    [InlineData("Konnektor", "ti", "xaml", "<FlowDocument />", "datei")]
    public void EveryContentFieldCounts(string title, string tags, string format, string content, string? contentAsset)
    {
        Assert.NotEqual(Compute(), Compute(title, tags, format, content, contentAsset));
    }

    [Fact]
    public void ImagesAndTheirOrderCount()
    {
        Assert.NotEqual(Compute(images: ["a", "b"]), Compute(images: ["b", "a"]));
        Assert.NotEqual(Compute(images: ["a"]), Compute());
    }

    [Fact]
    public void FieldBoundariesCannotBeShifted()
    {
        Assert.NotEqual(Compute(title: "ab", tags: "c"), Compute(title: "a", tags: "bc"));
        Assert.NotEqual(Compute(images: ["ab", "c"]), Compute(images: ["a", "bc"]));
    }
}
