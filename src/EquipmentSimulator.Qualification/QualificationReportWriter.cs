using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace EquipmentSimulator.Qualification;

/// <summary>
/// Renders a <see cref="QualificationRun"/> as JSON (the machine-readable
/// record) and as a self-contained HTML report in the layout of a signed-off
/// qualification document: header block, per-phase test tables with
/// pass/fail, PQ metrics, a SHA-256 of the JSON record, and blank
/// signature lines for a human reviewer and approver.
/// </summary>
public static class QualificationReportWriter
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() }
    };

    public static string ToJson(QualificationRun run) => JsonSerializer.Serialize(run, JsonOptions);

    public static QualificationRun FromJson(string json) =>
        JsonSerializer.Deserialize<QualificationRun>(json, JsonOptions) ?? throw new InvalidDataException("Empty qualification record.");

    /// <summary>SHA-256 of the JSON record, lowercase hex. Printed on the report so the HTML can be tied to its data.</summary>
    public static string RecordHash(string json) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(json))).ToLowerInvariant();

    public static string ToHtml(QualificationRun run, string recordHash)
    {
        ArgumentNullException.ThrowIfNull(run);
        static string E(string? s) => WebUtility.HtmlEncode(s ?? string.Empty);
        var inv = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();
        sb.Append("<!DOCTYPE html>\n<html lang=\"en\"><head><meta charset=\"utf-8\">");
        sb.Append("<title>").Append(E(run.ReportNumber)).Append(" rev ").Append(run.Revision).Append(" - Equipment Qualification Report</title>");
        sb.Append("<style>body{font-family:Segoe UI,Arial,sans-serif;max-width:1100px;margin:24px auto;color:#1b1b1b;font-size:14px}")
          .Append("h1{font-size:22px;margin:0}h2{font-size:17px;border-bottom:2px solid #333;padding-bottom:4px;margin-top:28px}")
          .Append("table{border-collapse:collapse;width:100%;margin-top:8px}th,td{border:1px solid #999;padding:5px 7px;text-align:left;vertical-align:top}")
          .Append("th{background:#eee}.pass{color:#0a6b2d;font-weight:600}.fail{color:#b00020;font-weight:600}")
          .Append(".banner{background:#fff4ce;border:1px solid #c9a400;padding:8px 10px;margin:12px 0}.mono{font-family:Consolas,monospace;font-size:12px;word-break:break-all}")
          .Append(".sig td{height:42px}</style></head><body>\n");

        sb.Append("<h1>Equipment Qualification Report (IQ / OQ / PQ)</h1>\n");
        sb.Append("<div class=\"banner\"><strong>SIMULATED EQUIPMENT.</strong> This report qualifies the Parikshan wafer-handling robot <em>simulator</em>, not a physical tool. ")
          .Append("Throughput is computed from a simulated cycle-time model. Signature lines are blank placeholders for a human reviewer; this is not a 21 CFR Part 11 electronic signature.</div>\n");

        sb.Append("<table><tr><th>Report number</th><td>").Append(E(run.ReportNumber)).Append("</td><th>Revision</th><td>").Append(run.Revision).Append("</td></tr>")
          .Append("<tr><th>Equipment ID</th><td>").Append(E(run.EquipmentId)).Append("</td><th>Software version</th><td>").Append(E(run.SoftwareVersion)).Append("</td></tr>")
          .Append("<tr><th>Source revision</th><td class=\"mono\">").Append(E(run.SourceRevision ?? "not recorded")).Append("</td><th>Executed (UTC)</th><td>").Append(E(run.ExecutedUtc.ToString("yyyy-MM-dd HH:mm:ss", inv))).Append("</td></tr>")
          .Append("<tr><th>Executed by</th><td>").Append(E(run.ExecutedBy)).Append("</td><th>Overall result</th><td class=\"").Append(run.OverallPassed ? "pass\">PASS" : "fail\">FAIL").Append("</td></tr>")
          .Append("<tr><th>Tests</th><td colspan=\"3\">").Append(run.Results.Count).Append(" executed, ").Append(run.PassedCount).Append(" passed, ").Append(run.FailedCount).Append(" failed</td></tr></table>\n");

        foreach (var phase in Enum.GetValues<QualificationPhase>())
        {
            var rows = run.Results.Where(r => r.Phase == phase).ToList();
            sb.Append("<h2>").Append(phase).Append(" - ").Append(PhaseName(phase)).Append(": <span class=\"").Append(run.PhasePassed(phase) ? "pass\">PASS" : "fail\">FAIL").Append("</span></h2>\n");
            if (rows.Count == 0)
            {
                sb.Append("<p class=\"fail\">Not executed.</p>\n");
                continue;
            }

            sb.Append("<table><tr><th>ID</th><th>Test</th><th>Acceptance criterion</th><th>Expected</th><th>Actual</th><th>Result</th></tr>\n");
            foreach (var r in rows)
            {
                sb.Append("<tr><td>").Append(E(r.TestId)).Append("</td><td>").Append(E(r.Title)).Append("</td><td>").Append(E(r.AcceptanceCriterion))
                  .Append("</td><td class=\"mono\">").Append(E(r.Expected)).Append("</td><td class=\"mono\">").Append(E(r.Actual))
                  .Append("</td><td class=\"").Append(r.Passed ? "pass\">PASS" : "fail\">FAIL").Append("</td></tr>\n");
            }

            sb.Append("</table>\n");

            if (phase == QualificationPhase.PQ && run.PqMetrics is { } m)
            {
                sb.Append("<table><tr><th>Cycles</th><th>Completed</th><th>Process faults</th><th>Self-test faults</th><th>Recoveries</th><th>Simulated hours</th><th>Wall clock (ms)</th></tr><tr>")
                  .Append("<td>").Append(m.CyclesAttempted).Append("</td><td>").Append(m.WafersCompleted).Append("</td><td>").Append(m.ProcessFaults)
                  .Append("</td><td>").Append(m.InitializationFaults).Append("</td><td>").Append(m.Recoveries)
                  .Append("</td><td>").Append(m.SimulatedHours.ToString(inv)).Append("</td><td>").Append(m.WallClockMilliseconds.ToString(inv)).Append("</td></tr></table>\n");
            }
        }

        sb.Append("<h2>Record integrity</h2><p>SHA-256 of the JSON record (<code>").Append(E(run.ReportNumber)).Append(".json</code>):</p><p class=\"mono\">").Append(E(recordHash)).Append("</p>\n");
        sb.Append("<h2>Sign-off</h2><table class=\"sig\"><tr><th>Role</th><th>Name</th><th>Signature</th><th>Date</th></tr>")
          .Append("<tr><td>Executed by (automated protocol)</td><td>").Append(E(run.ExecutedBy)).Append("</td><td>n/a - automated</td><td>").Append(E(run.ExecutedUtc.ToString("yyyy-MM-dd", inv))).Append("</td></tr>")
          .Append("<tr><td>Reviewed by</td><td></td><td></td><td></td></tr><tr><td>Approved by (Quality)</td><td></td><td></td><td></td></tr></table>\n");
        sb.Append("</body></html>\n");
        return sb.ToString();
    }

    private static string PhaseName(QualificationPhase phase) => phase switch
    {
        QualificationPhase.IQ => "Installation Qualification",
        QualificationPhase.OQ => "Operational Qualification",
        _ => "Performance Qualification"
    };
}
