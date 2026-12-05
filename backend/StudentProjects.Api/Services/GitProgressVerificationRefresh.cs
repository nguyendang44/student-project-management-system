using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace StudentProjects.Api.Services;

public static partial class GitProgressFeatureReport
{
    // Recommendations are not additional completion requirements for application
    // behavior already supported by Git. Do not apply this to a feature whose
    // actual purpose is testing or changing a database schema.
    private static bool IsOptionalVerificationRequirement(string detail, string name)
    {
        var text = NormalizeVerification(detail);
        var title = NormalizeVerification(name);
        if (text.Contains("chua co quy tac doi chieu du cu the")) return true;
        var test = Regex.IsMatch(text, @"\btests?\b|kiem thu");
        var testFeature = Regex.IsMatch(title, @"\btests?\b|kiem thu");
        if (test && !testFeature) return true;
        var schemaFeature = Regex.IsMatch(title, @"\bcot\b|\bbang\b|schema|migration|co so du lieu|database");
        var schemaSetup = Regex.IsMatch(text, @"(?:them|tao|bo sung|cap nhat|nang cap).{0,70}(?:\bcot\b|\btruong\b|\bbang\b|schema|migration)");
        return schemaSetup && !schemaFeature;
    }

    // Existing reports keep their content and original stored result. Upgrade
    // only a yellow assessment whose blockers are these optional requirements;
    // exact evidence and operation checks are run again before it can turn green.
    public static string RefreshVerification(string publicEvidence)
    {
        JsonArray? rows;
        try { rows = JsonNode.Parse(publicEvidence) as JsonArray; }
        catch (JsonException) { return publicEvidence; }
        if (rows is null) return publicEvidence;
        var changed = false;
        foreach (var row in rows.OfType<JsonObject>())
        {
            try
            {
                if (row["verification"] is not JsonObject verification || verification["level"]?.GetValue<string>() != "yellow" ||
                    row["source"]?.GetValue<string>() == "verification-review") continue;
                var name = row["title"]?.GetValue<string>() ?? "";
                var summary = row["description"]?.GetValue<string>() ?? "";
                var missing = (verification["missing"] as JsonArray)?.Select(v => v?.GetValue<string>() ?? "").Where(v => v.Length > 0).ToArray() ?? [];
                if (missing.Length == 0 || !missing.All(m => IsOptionalVerificationRequirement(m, name))) continue;
                ProgressFeatureCitation[] Citations(JsonNode? node) => (node as JsonArray)?.OfType<JsonObject>()
                    .Where(c => c["file"] is JsonValue && c["evidence"] is JsonValue)
                    .Select(c => new ProgressFeatureCitation(c["file"]!.GetValue<string>(), c["evidence"]!.GetValue<string>())).ToArray() ?? [];
                var citations = Citations(row["citations"]);
                var steps = (row["steps"] as JsonArray)?.OfType<JsonObject>()
                    .Select(s => new ProgressFeatureReportStep(s["detail"]?.GetValue<string>() ?? "", Citations(s["citations"]))).ToArray() ?? [];
                var feature = new ProgressAiFeature(name, summary, steps, citations, [], [], "", "") { UnverifiedSteps = missing };
                var result = VerifyFeature(feature);
                if (result.Level != "green") continue;
                row["verification"] = JsonSerializer.SerializeToNode(result);
                row["verificationStatus"] = result.Reason;
                changed = true;
            }
            catch (Exception e) when (e is InvalidOperationException or FormatException) { /* Historical rows remain readable. */ }
        }
        return changed ? rows.ToJsonString() : publicEvidence;
    }
}
