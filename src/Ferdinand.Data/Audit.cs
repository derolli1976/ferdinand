using System.Data;
using System.Data.Common;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Dapper;

namespace Ferdinand.Data;

/// <summary>
/// Wer eine Änderung vornimmt: Windows-Anmeldung (<c>DOMÄNE\Benutzer</c>) und Rechner. Auf dem Terminal Server ist der
/// Rechner der RDP-Client (<c>CLIENTNAME</c>), sonst der eigene Rechnername. Bei SQL Server setzt der Server Benutzer
/// und Rechner selbst (nicht fälschbar); dort wird dieser Wert nicht geschrieben.
/// </summary>
public sealed record AuditActor(string UserName, string? Machine)
{
    /// <summary>Angemeldeter Windows-Benutzer dieses Prozesses.</summary>
    public static AuditActor Current { get; } = new(
        string.IsNullOrEmpty(Environment.UserDomainName) ? Environment.UserName : $"{Environment.UserDomainName}\\{Environment.UserName}",
        Environment.GetEnvironmentVariable("CLIENTNAME") is { Length: > 0 } client && client != "Console" ? client : Environment.MachineName);
}

/// <summary>Art des protokollierten Datensatzes (Spalte <c>entity</c>).</summary>
public enum AuditEntity { Invoice, Sender, Recipient, Setting }

/// <summary>Protokollierte Aktionen (Spalte <c>action</c>); die Oberfläche übersetzt sie.</summary>
public static class AuditActions
{
    public const string Created = "created";
    public const string Duplicated = "duplicated";
    public const string CancellationCreated = "cancellation_created";
    public const string CorrectionCreated = "correction_created";
    public const string ExternalCorrectionCreated = "external_correction_created";
    public const string Updated = "updated";
    public const string Deleted = "deleted";
    public const string Finalized = "finalized";
    public const string Sent = "sent";
    public const string FileRestored = "file_restored";
    public const string TemplateSet = "template_set";
    public const string TemplateRemoved = "template_removed";
    public const string LayoutChanged = "layout_changed";
    public const string SettingChanged = "setting_changed";
    public const string ReviewSubmitted = "review_submitted";
    public const string ReviewApproved = "review_approved";
    public const string ReviewRejected = "review_rejected";
    public const string InvoiceFromOfferCreated = "invoice_from_offer_created";
    public const string OfferDecisionChanged = "offer_decision_changed";
    /// <summary>Freigabe zurückgenommen, weil sich Bankverbindung oder Steuerdaten der Absendefirma geändert haben.</summary>
    public const string ReviewWithdrawn = "review_withdrawn";
}

/// <summary>Ein geändertes Feld: neutraler Schlüssel (z. B. <c>Lines[0].Quantity</c>), alter und neuer Wert als Text.</summary>
public sealed record AuditChange(
    [property: JsonPropertyName("f")] string Field,
    [property: JsonPropertyName("o")] string? Old,
    [property: JsonPropertyName("n")] string? New);

/// <summary>Ein Eintrag des Bearbeitungsprotokolls.</summary>
public sealed record AuditEntry(
    long Id, DateTimeOffset At, string UserName, string? Machine, AuditEntity Entity, long? EntityId, string? Label,
    string Action, IReadOnlyList<AuditChange> Changes);

/// <summary>Feldgenaue Unterschiede zweier Stände (über ihre JSON-Form, Arrays mit Index).</summary>
public static class AuditDiff
{
    private static readonly JsonSerializerOptions Json = new()
    {
        Converters = { new JsonStringEnumConverter() },
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };

    /// <summary>
    /// Geänderte Felder von <paramref name="before"/> zu <paramref name="after"/> (je <c>null</c> = nicht vorhanden),
    /// ohne die Felder in <paramref name="ignore"/> (Pfade oder Anfang eines Pfads, z. B. <c>Id</c>).
    /// </summary>
    public static IReadOnlyList<AuditChange> Changes(object? before, object? after, params string[] ignore) =>
        Changes(before is null ? null : JsonSerializer.SerializeToNode(before, before.GetType(), Json),
                after is null ? null : JsonSerializer.SerializeToNode(after, after.GetType(), Json), ignore);

    /// <summary>Wie <see cref="Changes(object?, object?, string[])"/>, für schon vorliegendes JSON (z. B. Layout).</summary>
    public static IReadOnlyList<AuditChange> ChangesOfJson(string? before, string? after) =>
        Changes(before is null ? null : JsonNode.Parse(before), after is null ? null : JsonNode.Parse(after), []);

    /// <summary>
    /// Unterschiede in der Reihenfolge des Modells (Deklarationsreihenfolge der Eigenschaften). Ohne vorherigen Stand
    /// (Anlage) bzw. ohne neuen Stand (Löschen) entfallen leere Werte und „false“ – sie sagen nichts aus.
    /// </summary>
    private static List<AuditChange> Changes(JsonNode? before, JsonNode? after, string[] ignore)
    {
        var old = new Dictionary<string, string?>(StringComparer.Ordinal);
        var @new = new Dictionary<string, string?>(StringComparer.Ordinal);
        var order = new List<string>();
        Flatten(before, "", old, order);
        Flatten(after, "", @new, order);
        return order
            .Where(key => !ignore.Any(i => key == i || key.StartsWith(i + ".", StringComparison.Ordinal) || key.StartsWith(i + "[", StringComparison.Ordinal)))
            .Select(key => new AuditChange(key, old.GetValueOrDefault(key), @new.GetValueOrDefault(key)))
            .Where(c => c.Old != c.New)
            .Where(c => (before is not null && after is not null) || !IsEmpty(c.Old ?? c.New))
            .ToList();
    }

    private static bool IsEmpty(string? value) => string.IsNullOrEmpty(value) || value == "false";

    private static void Flatten(JsonNode? node, string path, IDictionary<string, string?> into, List<string> order)
    {
        switch (node)
        {
            case null:
                if (path.Length > 0) Add(path, null);
                break;
            case JsonObject obj:
                foreach (var (name, child) in obj) Flatten(child, path.Length == 0 ? name : $"{path}.{name}", into, order);
                break;
            case JsonArray array:
                for (var i = 0; i < array.Count; i++) Flatten(array[i], $"{path}[{i}]", into, order);
                break;
            case JsonValue value:
                Add(path, value.GetValueKind() == JsonValueKind.String ? value.GetValue<string>() : value.ToJsonString());
                break;
        }

        void Add(string key, string? value)
        {
            if (!into.ContainsKey(key) && !order.Contains(key)) order.Add(key);
            into[key] = value;
        }
    }
}

/// <summary>Schreibt Protokolleinträge in der Transaktion der Änderung (gleiche Verbindung, gleiche Transaktion).</summary>
internal static class AuditLog
{
    private static readonly JsonSerializerOptions Json = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static string EntityName(AuditEntity entity) => entity.ToString().ToLowerInvariant();

    /// <summary>
    /// Fügt einen Eintrag an. Bei SQLite mit Zeitpunkt, Benutzer und Rechner aus <see cref="Database.Actor"/>; bei SQL
    /// Server setzt der Server diese Werte (Vorgabewerte, Trigger erzwingt den echten Login).
    /// </summary>
    public static void Write(Database db, DbConnection c, IDbTransaction tx, AuditEntity entity, long? entityId, string? label,
        string action, IReadOnlyList<AuditChange>? changes = null)
    {
        var args = new
        {
            entity = EntityName(entity), entityId, label = Shorten(label), action,
            changes = changes is { Count: > 0 } ? JsonSerializer.Serialize(changes, Json) : null,
            // UTC wie bei SQL Server: als Text richtig sortiert (auch über die Zeitumstellung), Anzeige in Ortszeit
            at = DbText.Time(DateTimeOffset.UtcNow), user = db.Actor.UserName, machine = db.Actor.Machine,
        };
        c.Execute(db.Sql.ServerSetsAuditActor
            ? $"INSERT INTO {db.Sql.AuditLog} (entity, entity_id, label, action, changes) VALUES (@entity, @entityId, @label, @action, @changes);"
            : $"INSERT INTO {db.Sql.AuditLog} (at, user_name, machine, entity, entity_id, label, action, changes) " +
              "VALUES (@at, @user, @machine, @entity, @entityId, @label, @action, @changes);",
            args, tx);
    }

    /// <summary>Höchstlänge der Bezeichnung (Spalte <c>label</c>, SQL Server <c>nvarchar(400)</c>).</summary>
    public const int MaxLabelLength = 400;

    /// <summary>
    /// Kürzt eine zu lange Bezeichnung (z. B. Empfänger mit sehr langem Namen) mit „…“ – sonst würde der Eintrag und mit
    /// ihm die Änderung scheitern.
    /// </summary>
    internal static string? Shorten(string? label) =>
        label is { Length: > MaxLabelLength } ? label[..(MaxLabelLength - 1)] + "…" : label;

    internal static AuditEntry ToEntry(Row row) => new(
        row.Id, DateTimeOffset.Parse(row.At, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind), row.UserName, row.Machine,
        Enum.Parse<AuditEntity>(row.Entity, ignoreCase: true), row.EntityId, row.Label, row.Action,
        row.Changes is null ? [] : JsonSerializer.Deserialize<List<AuditChange>>(row.Changes) ?? []);

    internal sealed record Row(long Id, string At, string UserName, string? Machine, string Entity, long? EntityId, string? Label,
        string Action, string? Changes);
}

/// <summary>Filter für <see cref="AuditRepository.Search"/>; <c>null</c> bzw. leer = ohne Einschränkung.</summary>
/// <param name="To">Ende des Zeitraums (ausschließlich).</param>
public sealed record AuditFilter(DateTimeOffset? From = null, DateTimeOffset? To = null, string? UserName = null,
    AuditEntity? Entity = null, string? Text = null);

/// <summary>Liest das Bearbeitungsprotokoll.</summary>
public sealed class AuditRepository(Database db)
{
    private const string Columns =
        "id AS Id, at AS At, user_name AS UserName, machine AS Machine, entity AS Entity, entity_id AS EntityId, " +
        "label AS Label, action AS Action, changes AS Changes";

    /// <summary>
    /// Angemeldeter Benutzer, wie er im Protokoll steht: bei SQL Server der Login laut Server (<c>ORIGINAL_LOGIN()</c>),
    /// bei SQLite <see cref="Database.Actor"/>.
    /// </summary>
    public string CurrentUser()
    {
        if (!db.Sql.ServerSetsAuditActor) return db.Actor.UserName;
        using var c = db.Open();
        return c.ExecuteScalar<string>("SELECT ORIGINAL_LOGIN();") ?? "";
    }

    /// <summary>Alle Einträge eines Datensatzes, älteste zuerst.</summary>
    public IReadOnlyList<AuditEntry> ForEntity(AuditEntity entity, long id)
    {
        using var c = db.Open();
        return c.Query<AuditLog.Row>($"SELECT {Columns} FROM {db.Sql.AuditLog} WHERE entity = @entity AND entity_id = @id ORDER BY id;",
                new { entity = AuditLog.EntityName(entity), id })
            .Select(AuditLog.ToEntry).ToList();
    }

    /// <summary>Letzter Eintrag je Datensatz einer Art (z. B. Spalte „Zuletzt bearbeitet“ der Rechnungsliste).</summary>
    public IReadOnlyDictionary<long, AuditEntry> Latest(AuditEntity entity)
    {
        using var c = db.Open();
        return c.Query<AuditLog.Row>($"""
                SELECT {Columns} FROM {db.Sql.AuditLog}
                WHERE id IN (SELECT MAX(id) FROM {db.Sql.AuditLog} WHERE entity = @entity AND entity_id IS NOT NULL GROUP BY entity_id);
                """, new { entity = AuditLog.EntityName(entity) })
            .Select(AuditLog.ToEntry)
            .ToDictionary(e => e.EntityId!.Value);
    }

    /// <summary>
    /// Einträge nach Filter, neueste zuerst (Fenster „Protokoll“, Excel-Export). Zeitraum in UTC verglichen; der Text
    /// wird in Bezeichnung und Änderungen gesucht (ohne Groß-/Kleinschreibung).
    /// </summary>
    public IReadOnlyList<AuditEntry> Search(AuditFilter filter, int limit = 5000)
    {
        var where = new List<string>();
        var args = new DynamicParameters();
        // Zeitpunkte sind UTC-Text (ISO 8601): bis zur Sekunde gleich aufgebaut, daher als Text vergleichbar
        if (filter.From is { } from) { where.Add("at >= @from"); args.Add("from", Utc(from)); }
        if (filter.To is { } to) { where.Add("at < @to"); args.Add("to", Utc(to)); }
        if (!string.IsNullOrWhiteSpace(filter.UserName)) { where.Add("user_name = @user"); args.Add("user", filter.UserName); }
        if (filter.Entity is { } entity) { where.Add("entity = @entity"); args.Add("entity", AuditLog.EntityName(entity)); }
        if (!string.IsNullOrWhiteSpace(filter.Text))
        {
            where.Add($"({db.Sql.SearchText("label")} LIKE @pattern ESCAPE '\\' OR {db.Sql.SearchText("changes")} LIKE @pattern ESCAPE '\\')");
            args.Add("pattern", db.Sql.LikeContains(filter.Text));
        }
        args.Add("limit", SqlDialect.LimitValue(limit));
        using var c = db.Open();
        return c.Query<AuditLog.Row>($"""
                SELECT {Columns} FROM {db.Sql.AuditLog}
                {(where.Count > 0 ? "WHERE " + string.Join(" AND ", where) : "")}
                ORDER BY id DESC {db.Sql.Limit("@limit")};
                """, args)
            .Select(AuditLog.ToEntry).ToList();
    }

    private static string Utc(DateTimeOffset value) =>
        value.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture);

    /// <summary>Alle Benutzer, die im Protokoll vorkommen (Filter), alphabetisch.</summary>
    public IReadOnlyList<string> Users()
    {
        using var c = db.Open();
        return c.Query<string>($"SELECT DISTINCT user_name FROM {db.Sql.AuditLog};").Order(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Alle Einträge einer Art ohne Datensatz-Id (Einstellungen), älteste zuerst.</summary>
    public IReadOnlyList<AuditEntry> ForEntity(AuditEntity entity)
    {
        using var c = db.Open();
        return c.Query<AuditLog.Row>($"SELECT {Columns} FROM {db.Sql.AuditLog} WHERE entity = @entity ORDER BY id;",
                new { entity = AuditLog.EntityName(entity) })
            .Select(AuditLog.ToEntry).ToList();
    }
}
