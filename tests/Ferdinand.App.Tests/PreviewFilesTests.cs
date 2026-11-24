using Ferdinand.App.Services;

namespace Ferdinand.App.Tests;

/// <summary>Vorschaudateien: eigener Ordner, nur eigene Dateien im Browser-Steuerelement, Aufräumen alter Dateien.</summary>
public sealed class PreviewFilesTests : AppTestContext
{
    [Fact]
    public void PreviewFiles_DeleteOld_RemovesOnlyOldPreviews()
    {
        var folder = Path.Combine(Dir, "temp");
        Directory.CreateDirectory(folder);
        var now = new DateTime(2026, 11, 22, 12, 0, 0, DateTimeKind.Utc);
        string Make(string name, TimeSpan age)
        {
            var path = Path.Combine(folder, name);
            File.WriteAllText(path, "x");
            File.SetLastWriteTimeUtc(path, now - age);
            return path;
        }
        var old = Make("vorschau-alt.pdf", TimeSpan.FromHours(13));
        var fresh = Make("vorschau-neu.pdf", TimeSpan.FromHours(1));
        var foreign = Make("andere.pdf", TimeSpan.FromDays(3));

        Assert.Equal(1, PreviewFiles.DeleteOld(PreviewFiles.MaxAge, now, folder));
        Assert.False(File.Exists(old));
        Assert.True(File.Exists(fresh));
        Assert.True(File.Exists(foreign));
        Assert.Equal(0, PreviewFiles.DeleteOld(PreviewFiles.MaxAge, now, Path.Combine(Dir, "fehlt")));
    }

    [Fact]
    public void PreviewFiles_IsPreviewUri_AllowsOnlyOwnPreviewFiles()
    {
        var path = PreviewFiles.NewPath();
        Assert.StartsWith(PreviewFiles.Folder, path);
        Assert.True(PreviewFiles.IsPreviewUri(new Uri(new Uri(path).AbsoluteUri + "#toolbar=0&view=FitH")));
        Assert.False(PreviewFiles.IsPreviewUri(new Uri("https://example.com/vorschau-1.pdf")));
        Assert.False(PreviewFiles.IsPreviewUri(new Uri(Path.Combine(PreviewFiles.Folder, "andere.pdf"))));
        Assert.False(PreviewFiles.IsPreviewUri(new Uri(Path.Combine(Path.GetTempPath(), "vorschau-1.pdf"))));
        Assert.False(PreviewFiles.IsPreviewUri(new Uri(Path.Combine(PreviewFiles.Folder, "vorschau-1.exe"))));
    }

    [Fact]
    public void Editor_PreviewFile_IsWritten_InPreviewFolder()
    {
        var vm = NewEditor();
        FillValid(vm);
        var path = vm.WritePreviewFile()!;
        try
        {
            Assert.True(File.Exists(path));
            Assert.True(PreviewFiles.IsPreviewUri(new Uri(path)));
        }
        finally { File.Delete(path); }
    }
}
