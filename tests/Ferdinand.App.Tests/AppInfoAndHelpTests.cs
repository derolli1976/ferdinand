using System.Resources;
using System.Windows.Media.Imaging;
using Ferdinand.App.Services;
using Ferdinand.App.ViewModels;
using Ferdinand.Application;

namespace Ferdinand.App.Tests;

/// <summary>Programmname, Version, Symbol, Hilfe-PDFs und Fenster „Über“.</summary>
public sealed class AppInfoAndHelpTests : AppTestContext
{
    public AppInfoAndHelpTests() : base(withSender: false) { }

    // ------------------------------------------------------------------ Name, Version, Symbol

    [Fact]
    public void AppInfo_NameIsFerdinand_InAcronymSpelling()
    {
        Assert.Equal("FERDInAND", AppInfo.Name);
        Assert.Equal($"FERDInAND {AppInfo.Version}", AppInfo.Title);
        Assert.Equal("E-Rechnungen für kleine Firmengruppen", AppInfo.Subtitle);
        Assert.Equal("Ferdinand", typeof(AppInfo).Assembly.GetName().Name);   // Ferdinand.exe (Vertrag mit dem Installer)
        Assert.EndsWith(Path.Combine("Hilfe"), AppInfo.HelpDirectory);
    }

    [Fact]
    public void AppInfo_AcronymMatchesNameAndInitials()
    {
        Assert.Equal(AppInfo.Name, AppInfo.Acronym, ignoreCase: true);
        var words = AppInfo.AcronymMeaning[..AppInfo.AcronymMeaning.IndexOf(" EN 16931", StringComparison.Ordinal)].Split(' ');
        var initials = string.Concat(words.Select(w => w[0]));
        Assert.Equal(string.Concat(AppInfo.Acronym.Where(char.IsUpper)), initials);   // FERDIAND – das kleine n zählt nicht
        Assert.Equal("FERDInAND – Fakturierung Elektronischer Rechnungen Durch Integrierte Ausgabe Nach DIN EN 16931", AppInfo.AcronymLine);
        Assert.EndsWith("Nach DIN EN 16931", new AboutViewModel(new AppSettings()).AcronymLine);   // Norm bricht nicht um
    }

    [Theory]
    [InlineData("0.1.0+017231d3e22229e1e5135b208b4ce6a0453713c7", "0.1.0")]
    [InlineData("0.2.0-rc1+abc", "0.2.0-rc1")]
    [InlineData("1.0.0", "1.0.0")]
    [InlineData(null, "0.0.0")]
    public void Clean_RemovesBuildMetadata(string? informational, string expected) =>
        Assert.Equal(expected, Ferdinand.App.Services.AppInfo.Clean(informational));

    [Fact]
    public void Version_ComesFromAssembly() => Assert.Matches(@"^\d+\.\d+\.\d+", Ferdinand.App.Services.AppInfo.Version);

    [Fact]
    public void Icon_IsEmbeddedWithAllSizes()
    {
        var assembly = typeof(AppInfo).Assembly;
        using var stream = assembly.GetManifestResourceStream("Ferdinand.g.resources");
        Assert.NotNull(stream);
        using var reader = new ResourceReader(stream);
        reader.GetResourceData("assets/ferdinand.ico", out _, out var data);
        // Ressourcen-Stream: 4 Byte Länge, dann die Datei
        using var ico = new MemoryStream(data, 4, data.Length - 4);
        var decoder = BitmapDecoder.Create(ico, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        var sizes = decoder.Frames.Select(f => f.PixelWidth).Order().ToArray();
        Assert.Equal([16, 24, 32, 48, 64, 128, 256], sizes);
    }

    // ------------------------------------------------------------------ Hilfe, Über

    [Fact]
    public void Help_MissingPdf_NamesExpectedPath()
    {
        var main = Main();
        main.HelpDirectory = Path.Combine(Dir, "Hilfe");
        main.OpenManualCommand.Execute(null);

        Assert.Empty(Ui.OpenedFiles);
        var expected = Path.Combine(Dir, "Hilfe", "Ferdinand-Bedienung.pdf");
        Assert.Contains(Ui.Messages, m => m.StartsWith("INFO:") && m.Contains(expected));
    }

    [Fact]
    public void Help_OpensInstalledPdfs()
    {
        var help = Directory.CreateDirectory(Path.Combine(Dir, "Hilfe")).FullName;
        File.WriteAllText(Path.Combine(help, AppInfo.ManualFile), "%PDF");
        File.WriteAllText(Path.Combine(help, AppInfo.SetupGuideFile), "%PDF");
        var main = Main();
        main.HelpDirectory = help;

        main.OpenManualCommand.Execute(null);
        main.OpenSetupGuideCommand.Execute(null);
        Assert.Equal([Path.Combine(help, "Ferdinand-Bedienung.pdf"), Path.Combine(help, "Ferdinand-Einrichtung.pdf")], Ui.OpenedFiles);

        Ui.FailOpenFile = true;
        main.OpenManualCommand.Execute(null);
        Assert.Contains(Ui.Messages, m => m.StartsWith("ERROR: Die Anleitung konnte nicht geöffnet werden"));
    }

    [Fact]
    public void About_ShowsNameVersionPathsAndLibraries()
    {
        Main().AboutCommand.Execute(null);
        var about = Assert.IsType<AboutViewModel>(Assert.Single(Ui.OpenedWindows));
        Assert.Equal("FERDInAND", about.Name);
        Assert.Contains(AppInfo.Version, about.Version);
        Assert.Equal(Services.Settings.DataDirectory, about.DataDirectory);
        Assert.Equal(Services.Settings.EffectiveArchiveDirectory, about.ArchiveDirectory);
        Assert.Contains("keine Garantie", about.Disclaimer);
        Assert.Contains(about.Libraries, l => l.Name == "ZUGFeRD-csharp" && l.License == "Apache-2.0");
        Assert.All(about.Libraries, l => Assert.False(string.IsNullOrWhiteSpace(l.License)));
    }
}
