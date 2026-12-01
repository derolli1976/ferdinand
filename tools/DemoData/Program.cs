// Füllt einen Datenordner mit den fiktiven Demodaten (DemoSeeder – dieselben Daten wie „Ferdinand.exe --demo“):
// zwei Musterfirmen (Etiketten mit Brutto-, Service mit Nettopreisen), Empfänger, Rechnungen in allen Status.
// Aufruf:
//   dotnet run --project tools/DemoData -- <Datenordner>
//   dotnet run --project tools/DemoData -- --sqlserver <Server> <Datenbank> <Ablage>   (legt die Datenbank neu an!)
//   dotnet run --project tools/DemoData -- --sqlserver-touch <Server> <Datenbank> <Rechnungsnr>
//   dotnet run --project tools/DemoData -- --sqlserver-drop <Server> <Datenbank>
// Die SQL-Server-Varianten sind für die Bildschirmfotos (tools/DocBuild/screenshots.ps1) gegen LocalDB gedacht.
using Dapper;
using Ferdinand.Application;
using Ferdinand.Application.Demo;
using Ferdinand.Data;
using Microsoft.Data.SqlClient;

switch (args)
{
    case [var folder] when !folder.StartsWith("--", StringComparison.Ordinal):
    {
        var settings = new AppSettings { DataDirectory = Path.GetFullPath(folder) };
        if (File.Exists(settings.DatabasePath))
        {
            Console.Error.WriteLine($"Im Ordner existiert bereits eine Datenbank: {settings.DatabasePath}");
            return 1;
        }
        Directory.CreateDirectory(settings.DataDirectory);
        DemoSeeder.Seed(settings, DateOnly.FromDateTime(DateTime.Today));
        Console.WriteLine($"Demodaten angelegt in {settings.DataDirectory}");
        return 0;
    }

    case ["--sqlserver", var server, var database, var archive]:
    {
        Drop(server, database);
        using (var master = new SqlConnection(Cs(server, "master")))
        {
            master.Open();
            master.Execute($"CREATE DATABASE [{database}];", commandTimeout: 300);
        }
        using (var c = new SqlConnection(Cs(server, database)))
        {
            c.Open();
            var script = File.ReadAllText(Path.Combine(RepoRoot(), "installer", "sqlserver", "ferdinand-einrichtung.sql"));
            foreach (var batch in script.Replace("\r\n", "\n").Split("\nGO\n").Where(b => !string.IsNullOrWhiteSpace(b)))
                c.Execute(batch, commandTimeout: 300);
        }
        Directory.CreateDirectory(archive);
        var settings = new AppSettings
        {
            DatabaseKind = DatabaseKind.SqlServer, SqlServerConnectionString = Cs(server, database), ArchiveDirectory = Path.GetFullPath(archive),
        };
        DemoSeeder.Seed(settings, DateOnly.FromDateTime(DateTime.Today));
        Console.WriteLine(settings.SqlServerConnectionString);
        return 0;
    }

    case ["--sqlserver-touch", var server, var database, var number]:
    {
        // „andere Sitzung“ ändert einen Entwurf (Konfliktrückfrage für die Bildschirmfotos)
        var invoices = new InvoiceRepository(new SqlServerDatabase(Cs(server, database)));
        var draft = invoices.List(search: number).Select(s => invoices.Get(s.Id)!).Single(i => i.Number == number);
        invoices.UpdateDraft(draft with { FreeText = (draft.FreeText ?? "") + " (geändert)" });
        return 0;
    }

    case ["--sqlserver-drop", var server, var database]:
        Drop(server, database);
        return 0;

    default:
        Console.Error.WriteLine("Aufruf: DemoData <Datenordner> | --sqlserver <Server> <Datenbank> <Ablage> | " +
                                "--sqlserver-touch <Server> <Datenbank> <Rechnungsnr> | --sqlserver-drop <Server> <Datenbank>");
        return 1;
}

// Schutz vor Tippfehlern: Die SQL-Server-Varianten legen Datenbanken an und löschen sie – nur LocalDB und einfache
// Namen (der Name steht auch wörtlich in CREATE/DROP DATABASE)
static string Cs(string server, string database)
{
    if (!server.StartsWith(@"(localdb)\", StringComparison.OrdinalIgnoreCase))
        throw new ArgumentException($"Nur LocalDB-Server sind erlaubt (z. B. (localdb)\\MSSQLLocalDB), nicht „{server}“.");
    if (database != "master" && (database.Length == 0 || !database.All(c => char.IsAsciiLetterOrDigit(c) || c == '_')))
        throw new ArgumentException($"Ungültiger Datenbankname „{database}“ (nur Buchstaben, Ziffern und _).");
    return new SqlServerConnection(server, database, SqlServerEncryption.None).ToConnectionString();
}

static void Drop(string server, string database)
{
    _ = Cs(server, database); // prüft Server und Namen, der unten wörtlich im SQL steht
    SqlConnection.ClearAllPools();
    using var master = new SqlConnection(Cs(server, "master"));
    master.Open();
    master.Execute($"""
        IF DB_ID(N'{database}') IS NOT NULL
        BEGIN
            ALTER DATABASE [{database}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
            DROP DATABASE [{database}];
        END
        """, commandTimeout: 300);
}

static string RepoRoot()
{
    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Ferdinand.slnx"))) dir = dir.Parent;
    return dir?.FullName ?? throw new DirectoryNotFoundException("Repo-Ordner nicht gefunden.");
}
