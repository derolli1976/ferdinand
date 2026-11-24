namespace Ferdinand.TestSupport;

/// <summary>Pfade im Repository (Muster-Briefbögen, Ausgabeordner für Sichtprüfungen).</summary>
public static class RepoPaths
{
    /// <summary>Wurzel des Repositorys (Ordner mit <c>Ferdinand.slnx</c>).</summary>
    public static string Root { get; } = FindRoot();

    /// <summary>Datei relativ zur Repo-Wurzel, z. B. <c>assets/vorlagen/briefbogen-muster-etiketten.pdf</c>.</summary>
    public static string File(string relative) => Path.Combine(Root, relative);

    /// <summary>Pfad des Muster-Briefbogens <c>assets/vorlagen/briefbogen-muster-{name}.pdf</c> (etiketten, service).</summary>
    public static string Letterhead(string name) => Path.Combine(Root, "assets", "vorlagen", $"briefbogen-muster-{name}.pdf");

    private static string FindRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !System.IO.File.Exists(Path.Combine(dir.FullName, "Ferdinand.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("Repo-Wurzel (Ferdinand.slnx) nicht gefunden.");
    }
}
