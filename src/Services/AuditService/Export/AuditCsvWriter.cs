using System.Globalization;
using System.Text;
using AuditService.Domain;

namespace AuditService.Export;

/// <summary>Writes audit records as RFC 4180 CSV that is safe to open in a spreadsheet.</summary>
internal static class AuditCsvWriter
{
    private static readonly string[] Header =
    [
        "Timestamp", "TenantId", "UserId", "ServiceName", "EntityType", "EntityId", "Action", "Outcome",
        "OldValues", "NewValues", "IPAddress", "UserAgent", "CorrelationId", "TraceId", "Hash"
    ];

    public static string Write(IEnumerable<AuditLog> logs)
    {
        var csv = new StringBuilder();
        AppendRow(csv, Header);

        foreach (var log in logs)
        {
            AppendRow(csv,
            [
                log.Timestamp.ToString("O", CultureInfo.InvariantCulture), log.TenantId.ToString(), log.UserId.ToString(),
                log.ServiceName, log.EntityType, log.EntityId, log.Action, log.Outcome,
                log.OldValues, log.NewValues, log.IPAddress, log.UserAgent, log.CorrelationId, log.TraceId, log.Hash
            ]);
        }

        return csv.ToString();
    }

    private static void AppendRow(StringBuilder csv, IReadOnlyList<string?> cells)
    {
        for (var i = 0; i < cells.Count; i++)
        {
            if (i > 0)
            {
                csv.Append(',');
            }

            csv.Append(Escape(cells[i]));
        }

        csv.Append("\r\n");
    }

    /// <summary>
    /// Audit values include text users typed (case titles, notes, e-mail addresses). A cell that starts with = + - @ is run
    /// as a formula by Excel and similar tools, so such a cell is prefixed with an apostrophe to make it plain text, then
    /// the cell is quoted when it contains a delimiter, a quote or a line break.
    /// </summary>
    internal static string Escape(string? value)
    {
        value ??= string.Empty;

        if (value.Length > 0 && "=+-@\t\r".Contains(value[0]))
        {
            value = "'" + value;
        }

        return value.IndexOfAny([',', '"', '\r', '\n']) >= 0
            ? "\"" + value.Replace("\"", "\"\"") + "\""
            : value;
    }
}
