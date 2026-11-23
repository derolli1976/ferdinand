// Füllt einen Datenordner mit den fiktiven Demodaten (DemoSeeder – dieselben Daten wie „Ferdinand.exe --demo“):
// zwei Musterfirmen (Etiketten mit Brutto-, Service mit Nettopreisen), Empfänger, Rechnungen in allen Status.
// Aufruf: dotnet run --project tools/DemoData -- <Datenordner>
using Ferdinand.Application;
using Ferdinand.Application.Demo;

if (args.Length != 1)
{
    Console.Error.WriteLine("Aufruf: DemoData <Datenordner>");
    return 1;
}

var settings = new AppSettings { DataDirectory = Path.GetFullPath(args[0]) };
if (File.Exists(settings.DatabasePath))
{
    Console.Error.WriteLine($"Im Ordner existiert bereits eine Datenbank: {settings.DatabasePath}");
    return 1;
}

Directory.CreateDirectory(settings.DataDirectory);
DemoSeeder.Seed(settings, DateOnly.FromDateTime(DateTime.Today));
Console.WriteLine($"Demodaten angelegt in {settings.DataDirectory}");
return 0;
