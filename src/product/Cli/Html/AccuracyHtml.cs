using System.Globalization;
using static ChArch.HtmlReport;

namespace ChArch;

internal static class AccuracyHtml
{
    public static void Write(TextWriter output, AccuracyReport report, string json)
    {
        var script = Asset("dashboard.js") + Asset("accuracy.js");
        Start(output, "Analyzer accuracy", script, Asset("accuracy.css"));
        output.Write("<main class=\"wrap\">");
        Panel(output, report.Accuracy, true);
        if (report.Pilot is { } pilot)
            output.Write($"<section id=pilot><h2>Pilot decision</h2><p><b>{pilot.Decision}</b> &middot; {Text(pilot.Reason)}</p></section>");
        output.Write($"""
            <footer>CH.Architecture &middot; {report.Schema}<a href="#top">Back to top &uarr;</a></footer></main>
            <script type="application/json" id="report-data">{json}</script>
            <script>{script}</script></body></html>
            """);
    }

    public static void Panel(TextWriter output, Series[] groups, bool standalone)
    {
        var title = standalone ? "h1" : "h2";
        output.Write($"""
            <section id="accuracy" aria-labelledby="accuracy-title">
            <div class="label">Benchmark comparison</div>
            <{title} id="accuracy-title">Analyzer accuracy</{title}>
            <p>Compare each analyzer with the first run for the same fixture revision and policy.</p>
            <div class="bench-controls" hidden>
            <label>Fixture and revision<select id="fixture"><option value="">All fixtures</option>
            """);
        var fixtures = groups.Select(g => (g.Fixture, g.Revision)).Distinct().ToList();
        for (var i = 0; i < fixtures.Count; i++)
            output.Write($"<option value=\"{i}\">{Text(fixtures[i].Fixture)} &middot; {Text(fixtures[i].Revision)}</option>");
        output.Write("</select></label><label>Policy<select id=\"profile\"><option value=\"\">All policies</option>");
        var policies = groups.Select(g => g.Policy).Distinct().ToList();
        for (var i = 0; i < policies.Count; i++)
            output.Write($"<option value=\"{i}\">{Text(policies[i])}</option>");
        output.Write("</select></label><label>Analyzer vs reference<select id=\"analyzer\"><option value=\"\">All versions</option>");
        var versions = groups.SelectMany(g => g.Runs.Skip(1)).Select(r => r.Analyzer).Distinct().ToList();
        for (var i = 0; i < versions.Count; i++)
            output.Write($"<option value=\"{i}\">{Text(versions[i])}</option>");
        output.Write("""
            </select></label><button id="bench-reset">Reset</button><span role="status" id="bench-count"></span></div>
            <p class="bench-empty" hidden>No matching runs. Choose a different fixture or policy.</p>
            """);
        foreach (var group in groups)
            Table(output, group, fixtures.IndexOf((group.Fixture, group.Revision)), policies.IndexOf(group.Policy), versions);
        output.Write("""
            <p class="bench-note">False positives count alerted clean cases. Missed violations count required blocks without an error.
            Unresolved findings alone cannot establish accuracy. A dash means evidence is unavailable or the denominator is zero.
            Time and peak memory are medians. Changes use the same runner.</p></section>
            """);
    }

    private static void Table(TextWriter output, Series group, int fixture, int policy, List<string> versions)
    {
        var labels = group.Runs.Any(r => r.Labels != null);
        var unresolved = group.Runs.Any(r => r.Unresolved != null);
        var cost = group.Runs.Any(r => r.Performance != null);
        output.Write($"""
            <div class="bench" data-fixture="{fixture}" data-policy="{policy}">
            <div class="bench-head"><h3>{Text(group.Fixture)}</h3>
            <code>{Text(group.Revision)}</code><strong>{Text(group.Policy)}</strong></div>
            <table aria-label="{Text(group.Fixture)} &middot; {Text(group.Revision)} &middot; {Text(group.Policy)}">
            <thead><tr><th scope="col">Analyzer</th>
            """);
        if (labels) output.Write("<th scope=\"col\">Reviewed</th><th scope=\"col\">Exact matches</th><th scope=\"col\">False positives</th><th scope=\"col\">Missed violations</th>");
        if (unresolved) output.Write("<th scope=\"col\">Unresolved</th>");
        if (cost) output.Write("<th scope=\"col\">Time (ms)</th><th scope=\"col\">Peak RSS (MiB)</th>");
        output.Write("</tr></thead><tbody>");
        foreach (var row in group.Runs)
        {
            var delta = row.Change;
            var c = row.Labels;
            var version = delta == null ? -1 : versions.IndexOf(row.Analyzer);
            output.Write($"<tr data-version=\"{version}\"><th scope=\"row\">{Text(row.Analyzer)}");
            if (delta == null) output.Write("<span class=\"reference\">Reference</span>");
            if (row.Unavailable != null) output.Write($"<span class=\"absent\">Unavailable &middot; {Text(row.Unavailable)}</span>");
            if (row.Performance is { } perf)
                output.Write($"<span class=\"source\">{Text(perf.Runner)} &middot; {perf.Samples} scans</span>");
            output.Write("</th>");
            if (labels)
            {
                Cell(output, "Reviewed", c?.Reviewed);
                Cell(output, "Exact matches", c?.Exact, delta?.Exact, c?.Reviewed, true);
                Cell(output, "False positives", c?.FalsePositives, delta?.FalsePositives, c?.Clean);
                Cell(output, "Missed violations", c?.MissedViolations, delta?.MissedViolations, c?.RequiredBlocks);
            }
            if (unresolved) Cell(output, "Unresolved", row.Unresolved, delta?.Unresolved);
            if (cost)
            {
                Cell(output, "Time (ms)", row.Performance?.MedianMs, delta?.MedianMs);
                Cell(output, "Peak RSS (MiB)", row.Performance?.MedianPeakMiB, delta?.MedianPeakMiB);
            }
            output.Write("</tr>");
        }
        output.Write("</tbody></table>");
        var notes = new List<string>();
        if (!labels) notes.Add("No reviewed labels. False positives and missed violations are unknown.");
        if (!unresolved) notes.Add("Unresolved counts unavailable.");
        if (!cost) notes.Add("Performance unavailable.");
        if (group.Runs.Where(r => r.Labels != null).Select(r => (r.Labels!.Reviewed, r.Labels.Clean, r.Labels.RequiredBlocks)).Distinct().Count() > 1)
            notes.Add("Label changes omitted across different denominators.");
        if (group.Runs.Where(r => r.Performance != null).Select(r => r.Performance!.Runner).Distinct().Count() > 1)
            notes.Add("Performance changes omitted across runners.");
        if (notes.Count > 0) output.Write($"<p>{string.Join(" ", notes)}</p>");
        output.Write("</div>");
    }

    private static void Cell(TextWriter output, string label, decimal? value, decimal? delta = null,
        int? total = null, bool exact = false)
    {
        output.Write($"<td data-label=\"{label}\">");
        if (value == null || total == 0) output.Write("<span aria-label=\"Unavailable\">&mdash;</span>");
        else
        {
            output.Write($"<b>{value.Value.ToString(CultureInfo.InvariantCulture)}</b>");
            if (total != null)
            {
                var width = (value.Value * 100 / total.Value).ToString("0.##", CultureInfo.InvariantCulture);
                output.Write($"<span class=\"denom\"> / {total}</span><span aria-hidden=\"true\" class=\"track{(exact ? " exact" : "")}\"><span style=\"width:{width}%\"></span></span>");
            }
            if (delta != null)
            {
                var tone = delta == 0 || label == "Unresolved" ? "neutral" :
                    (delta > 0) == exact ? "better" : "worse";
                var change = (delta > 0 ? "+" : "") + delta.Value.ToString(CultureInfo.InvariantCulture);
                output.Write($"<span class=\"change {tone}\" title=\"Change from reference\">{change}</span>");
            }
        }
        output.Write("</td>");
    }
}
