using System.Windows;
using Ferdinand.Application;
using Microsoft.Win32;

namespace Ferdinand.App.Views;

public partial class SettingsWindow : Window
{
    public SettingsWindow(AppSettings current)
    {
        InitializeComponent();
        DataDirectory.Text = current.DataDirectory;
        ArchiveDirectory.Text = current.ArchiveDirectory ?? "";
        Result = current;
    }

    public AppSettings Result { get; private set; }

    private void BrowseData(object sender, RoutedEventArgs e) => Browse(DataDirectory);

    private void BrowseArchive(object sender, RoutedEventArgs e) => Browse(ArchiveDirectory);

    private void Browse(System.Windows.Controls.TextBox target)
    {
        var dialog = new OpenFolderDialog { Title = "Ordner auswählen" };
        if (Directory.Exists(target.Text)) dialog.InitialDirectory = target.Text;
        if (dialog.ShowDialog(this) == true) target.Text = dialog.FolderName;
    }

    private void Accept(object sender, RoutedEventArgs e)
    {
        var data = DataDirectory.Text.Trim();
        var archive = ArchiveDirectory.Text.Trim();
        if (data.Length == 0) { ErrorText.Text = "Bitte einen Datenordner angeben."; return; }

        foreach (var dir in new[] { data, archive }.Where(d => d.Length > 0))
        {
            if (!IsWritable(dir, out var problem))
            {
                ErrorText.Text = $"Ordner „{dir}“ ist nicht beschreibbar: {problem}";
                return;
            }
        }

        // übrige Einstellungen (Datenbankart, SQL-Server-Verbindung) unverändert übernehmen
        Result = Result with { DataDirectory = data, ArchiveDirectory = archive.Length == 0 ? null : archive };
        DialogResult = true;
    }

    private static bool IsWritable(string dir, out string problem)
    {
        try
        {
            Directory.CreateDirectory(dir);
            var probe = Path.Combine(dir, $".schreibtest-{Guid.NewGuid():N}");
            File.WriteAllText(probe, "ok");
            File.Delete(probe);
            problem = "";
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            problem = ex.Message;
            return false;
        }
    }
}
