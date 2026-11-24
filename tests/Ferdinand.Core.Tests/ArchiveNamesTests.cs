using Ferdinand.Core.Model;
using static Ferdinand.Core.Tests.TestData;

namespace Ferdinand.Core.Tests;

/// <summary>Datei- und Ordnernamen in der Ablage: reservierte Windows-Namen, ungültige Zeichen, Längenbegrenzung.</summary>
public class ArchiveNamesTests
{
    [Theory]
    [InlineData("CON", "_CON")]
    [InlineData("nul", "_nul")]
    [InlineData("Com1", "_Com1")]
    [InlineData("COM1", "_COM1")]
    [InlineData("LPT9", "_LPT9")]
    [InlineData("aux.2026", "_aux.2026")]
    [InlineData("PRN .x", "_PRN .x")]
    [InlineData("CON.", "_CON")]
    [InlineData("COM0", "COM0")]
    [InlineData("CONTOR", "CONTOR")]
    [InlineData("RE/2026:01", "RE_2026_01")]
    [InlineData("  . ", "_")]
    public void SafeName_HandlesReservedAndInvalidNames(string input, string expected) =>
        Assert.Equal(expected, ArchiveNames.SafeName(input));

    [Fact]
    public void SafeName_LimitsLength_WithoutTrailingDot()
    {
        Assert.Equal(new string('A', ArchiveNames.MaxSegmentLength), ArchiveNames.SafeName(new string('A', 100)));
        var dotted = new string('A', ArchiveNames.MaxSegmentLength - 1) + ".B";
        Assert.Equal(new string('A', ArchiveNames.MaxSegmentLength - 1), ArchiveNames.SafeName(dotted));
    }

    [Fact]
    public void SafeName_Shortening_NeverSplitsSurrogatePair()
    {
        // Emoji (zwei UTF-16-Einheiten) beginnt an Position 60 → fällt ganz weg statt halbiert zu werden
        var cut = ArchiveNames.SafeName(new string('A', ArchiveNames.MaxSegmentLength - 1) + "😀" + "Rest");
        Assert.Equal(new string('A', ArchiveNames.MaxSegmentLength - 1), cut);
        Assert.DoesNotContain(cut, char.IsSurrogate);

        // passt das Emoji ganz hinein, bleibt es erhalten
        var kept = new string('A', ArchiveNames.MaxSegmentLength - 2) + "😀" + "Rest";
        Assert.Equal(new string('A', ArchiveNames.MaxSegmentLength - 2) + "😀", ArchiveNames.SafeName(kept));
    }

    [Fact]
    public void SenderFolder_UsesShortName_OrCompanyName()
    {
        Assert.Equal("Etiketten", ArchiveNames.SenderFolder(Sender()));
        Assert.Equal("Muster Etiketten GmbH", ArchiveNames.SenderFolder(Sender() with { ShortName = " " }));
        Assert.True(SenderRules.MaxShortNameLength <= ArchiveNames.MaxSegmentLength);
    }
}
