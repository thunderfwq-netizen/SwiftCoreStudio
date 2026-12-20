namespace SwiftCoreStudio.Models;

public sealed record AnalysisFinding(
    string Severity,
    string Category,
    string RuleId,
    string Title,
    string File,
    int Line,
    string Description,
    string Recommendation,
    string Snippet = "")
{
    public string Location => Line > 0 ? $"{File}:{Line}" : File;

    public string SeverityLabel => Severity switch
    {
        "Critical" => "Kritik",
        "High" => "Yüksek",
        "Medium" => "Orta",
        "Low" => "Düşük",
        "Info" => "Bilgi",
        _ => Severity
    };
}