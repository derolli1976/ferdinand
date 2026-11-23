using ERechnung.Core.Model;

namespace ERechnung.Core.Tests;

/// <summary>Phase 7: Kundennummer – Eingabe bereinigen und „deutlich geänderter Name“.</summary>
public class CustomerNumbersTests
{
    [Theory]
    [InlineData("Müller GmbH", "Müler GmbH")]          // Tippfehler
    [InlineData("Müller GmbH", "müller gmbh")]         // Groß-/Kleinschreibung
    [InlineData("Müller  GmbH ", "Müller GmbH")]       // Leerraum
    [InlineData("Beispielkunde Handels GmbH", "Beispielkunde Handels mbH")]
    public void SmallChanges_AreNotSignificant(string before, string after) =>
        Assert.False(CustomerNumbers.NameChangedSignificantly(before, after));

    [Theory]
    [InlineData("Kunde AG", "Andere GmbH")]
    [InlineData("Kunde AG", "Kunde GmbH")]             // „AG“ → „GmbH“: 4 Änderungen bei kurzem Namen
    [InlineData("Müller GmbH", "Schulze GmbH")]
    [InlineData("A", "B C D")]
    public void OtherCustomer_IsSignificant(string before, string after) =>
        Assert.True(CustomerNumbers.NameChangedSignificantly(before, after));

    [Fact]
    public void Normalize_TrimsAndCleans_EmptyMeansAutomatic()
    {
        Assert.Null(CustomerNumbers.Normalize(null));
        Assert.Null(CustomerNumbers.Normalize("   "));
        Assert.Equal("K-0815", CustomerNumbers.Normalize("  K-0815\t"));
        Assert.Equal("K 1", CustomerNumbers.Normalize("K\v1"));
    }

    [Fact]
    public void Problem_OnlyForTooLongNumbers()
    {
        Assert.Null(CustomerNumbers.Problem(null));
        Assert.Null(CustomerNumbers.Problem(new string('1', CustomerNumbers.MaxLength)));
        Assert.Contains("zu lang", CustomerNumbers.Problem(new string('1', CustomerNumbers.MaxLength + 1)));
    }

    [Fact]
    public void Same_IgnoresCaseAndWhitespace()
    {
        Assert.True(CustomerNumbers.Same("k-0815", " K-0815 "));
        Assert.False(CustomerNumbers.Same("10001", "10002"));
    }
}
