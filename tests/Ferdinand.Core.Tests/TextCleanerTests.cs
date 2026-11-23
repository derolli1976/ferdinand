using Ferdinand.Core.Model;

namespace Ferdinand.Core.Tests;

public class TextCleanerTests
{
    [Fact]
    public void NullAndEmpty_Unchanged()
    {
        Assert.Null(TextCleaner.Clean(null));
        Assert.Equal("", TextCleaner.Clean(""));
    }

    [Fact]
    public void ValidText_IsReturnedAsIs()
    {
        var text = "Etiketten 50×30 mm – weiß\r\nZeile 2\nZeile 3 äöüß €";
        Assert.Same(text, TextCleaner.Clean(text));
    }

    [Fact]
    public void Tab_BecomesSpace()
    {
        Assert.Equal("a b", TextCleaner.Clean("a\tb"));
    }

    [Theory]
    [InlineData("Zeile 1\vZeile 2")]
    [InlineData("Zeile 1\fZeile 2")]
    public void VerticalTabAndFormFeed_BecomeLineBreak(string input)
    {
        Assert.Equal("Zeile 1\nZeile 2", TextCleaner.Clean(input));
    }

    [Fact]
    public void LineBreaks_AreKept()
    {
        Assert.Equal("a\r\nb\nc\rd", TextCleaner.Clean("a\r\nb\nc\rd\u0001"));
    }

    [Fact]
    public void OtherControlCharacters_AreRemoved()
    {
        Assert.Equal("abcde", TextCleaner.Clean("a\u0000b\u0001c\u001Fd￾e￿"));
    }

    [Fact]
    public void ValidSurrogatePairs_AreKept_LoneSurrogatesRemoved()
    {
        Assert.Equal("Smiley 😀 !", TextCleaner.Clean("Smiley 😀\t!"));
        Assert.Equal("ab", TextCleaner.Clean("a\uD83Db"));
        Assert.Equal("ab", TextCleaner.Clean("a\uDE00b"));
        Assert.Equal("😀", TextCleaner.Clean("\uDE00😀\uD83D"));
    }
}
