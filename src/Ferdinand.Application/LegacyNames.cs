namespace Ferdinand.Application;

/// <summary>
/// Übergang von den Namen bis Version 0.2.0 („ERechnung“/„erechnung“) auf „Ferdinand“/„ferdinand“ (Phase 8):
/// Einstellungen werden an den alten Orten weiter gelesen, die Datendateien im Datenordner beim Start umbenannt.
/// </summary>
public static class LegacyNames
{
    /// <summary>Alter Ordnername unter %APPDATA%, %ProgramData%, %LOCALAPPDATA% und %TEMP%.</summary>
    public const string Folder = "ERechnung";
    /// <summary>Alter Name der Vorgabedatei im Programmordner und unter %ProgramData%.</summary>
    public const string SettingsFile = "erechnung.settings.json";
    public const string Database = "erechnung.db";

    // Begleitdateien der SQLite-Datenbank – ein „heißes“ Journal gehört zwingend zur Datei
    private static readonly string[] DatabaseSuffixes = ["", "-journal", "-wal", "-shm"];

    /// <summary>
    /// Benennt <c>erechnung.db</c> (mit Journal/WAL und den Sicherungen <c>erechnung.db.v&lt;N&gt;.bak</c>) in
    /// <c>ferdinand.db</c> um, sofern es noch keine <c>ferdinand.db</c> gibt, und entfernt die alte Sperrdatei.
    /// Aufruf bei gehaltener Sitzungssperre, vor dem Öffnen der Datenbank.
    /// </summary>
    /// <returns><c>true</c>, wenn die Datenbank umbenannt wurde.</returns>
    public static bool MigrateDataDirectory(string dataDirectory, string newDatabaseFileName)
    {
        var oldDb = Path.Combine(dataDirectory, Database);
        var newDb = Path.Combine(dataDirectory, newDatabaseFileName);
        if (!File.Exists(oldDb) || File.Exists(newDb)) return false;

        // Journal/WAL zuerst: Bricht das Umbenennen danach ab, liegt die Datei mit ihrem Journal noch unter altem Namen
        foreach (var suffix in DatabaseSuffixes.Reverse())
            if (File.Exists(oldDb + suffix) && !File.Exists(newDb + suffix)) File.Move(oldDb + suffix, newDb + suffix);

        foreach (var backup in Directory.GetFiles(dataDirectory, Database + ".v*.bak"))
        {
            var target = Path.Combine(dataDirectory, newDatabaseFileName + Path.GetFileName(backup)[Database.Length..]);
            if (!File.Exists(target)) File.Move(backup, target);
        }

        foreach (var name in new[] { "erechnung.lock", "erechnung.lock.info" })
        {
            try { File.Delete(Path.Combine(dataDirectory, name)); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } // z. B. noch von 0.2.0 geöffnet
        }
        return true;
    }

    /// <summary>Löscht einen alten Arbeitsordner (Vorschau, WebView2-Profil) – Fehler werden ignoriert.</summary>
    public static void TryDeleteFolder(string path)
    {
        try { if (Directory.Exists(path)) Directory.Delete(path, recursive: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
