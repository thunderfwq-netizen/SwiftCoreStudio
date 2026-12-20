using System.Net;
using System.Text;
using System.Text.Json;
using SwiftCoreStudio.Models;

namespace SwiftCoreStudio.Services;

public sealed class ReportService
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public string CreateReportDirectory()
    {
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SwiftCoreStudio", "Reports");
        Directory.CreateDirectory(path);
        return path;
    }

    public string ExportJson(ScanSummary summary)
    {
        var path = Path.Combine(CreateReportDirectory(), $"SwiftCore-{DateTime.Now:yyyyMMdd-HHmmss}.json");
        File.WriteAllText(path, JsonSerializer.Serialize(summary, JsonOptions), new UTF8Encoding(false));
        return path;
    }

    public string ExportHtml(ScanSummary summary)
    {
        var path = Path.Combine(CreateReportDirectory(), $"SwiftCore-{DateTime.Now:yyyyMMdd-HHmmss}.html");
        var rows = new StringBuilder();
        foreach (var item in summary.Findings.OrderByDescending(f => SeverityRank(f.Severity)))
        {
            rows.Append("<tr><td><span class='sev ").Append(Css(item.Severity)).Append("'>")
                .Append(E(item.Severity)).Append("</span></td><td>").Append(E(item.Title))
                .Append("<small>").Append(E(item.RuleId)).Append(" · ").Append(E(item.Category)).Append("</small></td><td><code>")
                .Append(E(item.Location)).Append("</code></td><td>").Append(E(item.Description))
                .Append("<small><b>Öneri:</b> ").Append(E(item.Recommendation)).Append("</small></td></tr>");
        }

        var template = """
        <!doctype html>
        <html lang="tr"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
        <title>SwiftCore Studio · Analiz Raporu</title><style>
        :root{color-scheme:dark}body{margin:0;background:#0a0e16;color:#e7edf7;font:14px/1.55 Segoe UI,Arial,sans-serif}main{max-width:1200px;margin:42px auto;padding:0 28px}.hero{background:linear-gradient(135deg,#17243a,#111827);border:1px solid #26354d;border-radius:18px;padding:30px}h1{font-size:30px;margin:8px 0}.muted{color:#9bacbf}.cards{display:grid;grid-template-columns:repeat(4,1fr);gap:12px;margin:18px 0}.card{background:#121c2b;border:1px solid #25334a;border-radius:14px;padding:18px}.num{font-size:28px;font-weight:700}table{width:100%;border-collapse:collapse;margin-top:22px;background:#111927;border-radius:14px;overflow:hidden}th,td{text-align:left;padding:14px;border-bottom:1px solid #243146;vertical-align:top}th{color:#91a4bf;background:#172235}small{display:block;color:#9bacbf;margin-top:5px;max-width:700px}code{color:#b8c6ff}.sev{padding:4px 8px;border-radius:20px;background:#263449}.critical,.high{background:#542d3a;color:#ffb9c6}.medium{background:#574629;color:#ffdc9f}.low{background:#263f52;color:#b7e3ff}.info{background:#30364a;color:#cbd1f7}footer{margin:28px 0;color:#8394ac}@media(max-width:760px){.cards{grid-template-columns:repeat(2,1fr)}main{padding:0 14px}}
        </style></head><body><main><section class="hero"><div class="muted">SWIFTCORE STUDIO · PROFESSIONAL EDITION</div><h1>Swift proje analiz raporu</h1><div class="muted">__PROJECT_NAME__ · __COMPLETED_AT__</div><p class="muted">__PROJECT_PATH__</p></section>
        <section class="cards"><div class="card"><div class="muted">Sezgisel tarama endeksi</div><div class="num">__SCORE__/100</div></div><div class="card"><div class="muted">Swift dosyası</div><div class="num">__SWIFT_FILES__</div></div><div class="card"><div class="muted">Kod satırı</div><div class="num">__LINES_OF_CODE__</div></div><div class="card"><div class="muted">Toplam bulgu</div><div class="num">__FINDING_COUNT__</div></div></section>
        <p class="muted">Kritik: __CRITICAL__ · Yüksek: __HIGH__ · Orta: __MEDIUM__ · Düşük: __LOW__ · Bilgi: __INFO__</p>
        <h2>Bulgular</h2><table><thead><tr><th>Önem</th><th>Bulgu</th><th>Konum</th><th>Açıklama ve öneri</th></tr></thead><tbody>__FINDING_ROWS__</tbody></table>
        <h2>Çalıştırma günlüğü</h2><pre>__RUN_LOG__</pre>
        <footer>Bu rapor otomatik ve sezgisel analiz sonuçlarını içerir. Tek başına güvenlik sertifikası, kod incelemesi veya yazılım kalitesi garantisi değildir. Analiz edilmeyen platform davranışları hakkında sonuç çıkarmaz.</footer></main></body></html>
        """;

        var html = template
            .Replace("__PROJECT_NAME__", E(summary.ProjectName), StringComparison.Ordinal)
            .Replace("__COMPLETED_AT__", E(summary.FinishedAt.ToLocalTime().ToString("dd.MM.yyyy HH:mm:ss")), StringComparison.Ordinal)
            .Replace("__PROJECT_PATH__", E(summary.ProjectPath), StringComparison.Ordinal)
            .Replace("__SCORE__", summary.HeuristicIndex.ToString(), StringComparison.Ordinal)
            .Replace("__SWIFT_FILES__", summary.SwiftFiles.ToString("N0"), StringComparison.Ordinal)
            .Replace("__LINES_OF_CODE__", summary.LinesOfCode.ToString("N0"), StringComparison.Ordinal)
            .Replace("__FINDING_COUNT__", summary.Findings.Count.ToString("N0"), StringComparison.Ordinal)
            .Replace("__CRITICAL__", summary.CriticalCount.ToString("N0"), StringComparison.Ordinal)
            .Replace("__HIGH__", summary.HighCount.ToString("N0"), StringComparison.Ordinal)
            .Replace("__MEDIUM__", summary.MediumCount.ToString("N0"), StringComparison.Ordinal)
            .Replace("__LOW__", summary.LowCount.ToString("N0"), StringComparison.Ordinal)
            .Replace("__INFO__", summary.InfoCount.ToString("N0"), StringComparison.Ordinal)
            .Replace("__FINDING_ROWS__", rows.ToString(), StringComparison.Ordinal)
            .Replace("__RUN_LOG__", E(string.Join(Environment.NewLine + Environment.NewLine, summary.Log)), StringComparison.Ordinal);

        File.WriteAllText(path, html, new UTF8Encoding(false));
        return path;
    }

    private static string E(string? value) => WebUtility.HtmlEncode(value ?? "");
    private static string Css(string severity) => severity.ToLowerInvariant() switch
    {
        "critical" => "critical", "high" => "high", "medium" => "medium", "low" => "low", _ => "info"
    };
    private static int SeverityRank(string severity) => severity switch
    {
        "Critical" => 5, "High" => 4, "Medium" => 3, "Low" => 2, _ => 1
    };
}
