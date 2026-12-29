using static ChArch.HtmlReport;

namespace ChArch;

internal static class DashboardHtml
{
    private static readonly (string Status, string Label, string Icon)[] Cards =
    [
        ("pass", "Pass", "M5 12l5 5L20 7"),
        ("block", "Block", "M6 12h12"),
        ("review", "Review", "M12 5v8m0 4v1"),
        ("check-failed", "Check failed", "M7 7l10 10M7 17 17 7")
    ];

    public static void Write(TextWriter output, TeamResult team, string json)
    {
        var script = Asset("dashboard.js") + (team.Accuracy == null ? "" : Asset("accuracy.js"));
        var rows = team.Repositories;
        Start(output, "Team dashboard", script, Asset("dashboard.css") + (team.Accuracy == null ? "" : Asset("accuracy.css")));
        output.Write($"""
            <main class="wrap"><div class="heading"><div><div class="label">Team dashboard</div>
            <h1>Repository overview</h1>
            <p>{rows.Length} repositories &nbsp;&middot;&nbsp; {team.ReportCount} reports &nbsp;&middot;&nbsp; {Number(team.Findings)} check findings &nbsp;&middot;&nbsp; {Number(team.Added)} PR additions</p></div>
            <div class="verdict {team.Status}"><strong>{team.Status}</strong><span>Exit {team.Exit}</span></div></div>
            <div class="cards" aria-label="Filter repositories by status">
            """);
        foreach (var (status, label, icon) in Cards)
        {
            var n = rows.Count(r => r.Status == status);
            output.Write($"""
                <button class="card" data-status="{status}" aria-pressed="false" disabled>
                <span class="symbol {status}"><svg width="20" height="20" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-linecap="round" stroke-width="2" aria-hidden="true"><path d="{icon}"/></svg></span>
                <span>{label}</span><b>{n}</b></button>
                """);
        }
        output.Write("""
            </div><div class="toolbar"><h2>Repositories</h2>
            <div id="filters" hidden><input id="query" type="search" placeholder="Search repo, rule or file" aria-label="Search reports">
            <button id="clear">Reset</button></div></div>
            <p id="matches" role="status"></p>
            <div class="list"><div class="columns labels" aria-hidden="true">
            <span>Repository / revision</span><span>Status</span><span>Reports</span><span>Check findings</span><span>PR additions</span></div>
            """);
        foreach (var row in rows)
        {
            var rev = row.Revision;
            output.Write($"""
                <details data-status="{row.Status}"><summary class="columns">
                <span class="repo"><strong>{Text(row.Repository)}</strong>
                <code>{Text(rev.Length is 40 or 64 && rev.All(char.IsAsciiHexDigit) ? rev[..10] : rev)}</code></span>
                <span class="badge {row.Status}">{row.Status}</span>
                <span><i>Reports </i>{row.Reports.Length}</span>
                <span><i>Findings </i>{Number(row.Findings)}</span>
                <span><i>Added </i>{Number(row.Added)}</span>
                <svg width="16" height="16" viewBox="0 0 16 16" aria-hidden="true"><path d="m3 6 5 5 5-5" fill="none" stroke="currentColor" stroke-width="1.8"/></svg>
                </summary><div class="detail"><div>Revision <code>{Text(rev)}</code></div>
                """);
            foreach (var entry in row.Reports) Evidence(output, entry);
            output.Write("</div></details>");
        }
        output.Write($"""
            <div id="empty" hidden>No matching repositories. Try another search or reset filters.</div></div>
            <p class="hint">Counts include completed reports only. A dash means no completed report for that column. A passing PR gate can still have existing findings.</p>
            """);
        if (team.Accuracy != null) AccuracyHtml.Panel(output, team.Accuracy, false);
        output.Write($"""
            <footer>CH.Architecture &middot; {team.Schema}<a href="#top">Back to top &uarr;</a></footer></main>
            <script type="application/json" id="report-data">{json}</script>
            <script>{script}</script></body></html>
            """);
    }

    private static string Number(long? value) => value?.ToString() ?? "&mdash;";

    private static void Evidence(TextWriter output, SourceReport source)
    {
        var r = source.Report;
        var failed = r.Diagnostics.Any(d => d.Id == "DASH002");
        var title = failed ? "Import failed" : r.Operation == "gate" ? "PR gate" : "Full check";
        output.Write($"""
            <section><div class="title"><span class="badge {r.Status}">{r.Status}</span>
            <strong>{title}</strong><code>{Text(source.File)}</code></div>
            """);
        if (!failed)
        {
            // A check can fail before it knows its project.
            var target = r.Project ?? r.Solution;
            output.Write($"<p>{(target == null ? "" : Text(target) + " &middot; ")}{Text(r.Policy ?? Configuration.FileName)}</p>");
            if (r.Covered.Length > 0) output.Write($"<p>Rules &nbsp; <code>{Text(string.Join("  ", r.Covered))}</code></p>");
        }
        if (r.Gate is { } gate)
            output.Write($"<p>Head <b>{Text(gate.HeadStatus)}</b> &middot; {gate.Total.Existing} existing &middot; {gate.Total.Added} added &middot; {gate.Total.Resolved} resolved &middot; {gate.Moved} moved</p>");
        foreach (var d in r.Diagnostics)
        {
            var location = d.File == null ? "" : d.Line > 0 ? $"{d.File}:{d.Line}:{d.Column}" : d.File;
            output.Write($"<div class=\"issue\"><b>{Text(d.Id)}</b> {Text(d.Severity)} &middot; {Text(d.Message)}");
            if (d.Count > 1) output.Write($" &times; {d.Count}");
            if (location.Length > 0) output.Write($"<code>{Text(location)}</code>");
            WriteGuidance(output, d);
            output.Write("</div>");
        }
        foreach (var e in r.Exceptions ?? []) output.Write($"<div class=\"issue\">Exception &middot; {Text(e.ToString())}</div>");
        output.Write("</section>");
    }
}
