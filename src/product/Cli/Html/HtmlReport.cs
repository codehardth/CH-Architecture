using System.Net;
using System.Security.Cryptography;
using System.Text;

namespace ChArch;

// The CLI renders an existing decision. It never opens a reported path or re-runs the scan.
internal static class HtmlReport
{
    // Windows consoles and some locales redirect output in a legacy encoding, while the page declares UTF-8.
    // Write ASCII only, like the JSON report, so that Thai paths and names survive any of them.
    internal static string Text(string? value)
    {
        var text = new StringBuilder();
        foreach (var rune in (value ?? "").EnumerateRunes())
            if (Rune.IsControl(rune) && rune.Value is not ('\n' or '\r' or '\t')) text.Append("&#xFFFD;");
            else if (rune.IsAscii) text.Append(WebUtility.HtmlEncode(rune.ToString()));
            else text.Append($"&#{rune.Value};");
        return text.ToString();
    }

    internal static string Asset(string name)
    {
        using var reader = new StreamReader(typeof(HtmlReport).Assembly.GetManifestResourceStream(name)!);
        return reader.ReadToEnd().ReplaceLineEndings("\n");
    }

    internal static void Start(TextWriter output, string encodedTitle, string script, string css = "")
    {
        var hash = Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(script)));
        output.Write($"""
            <!doctype html>
            <html lang="en"><head><meta charset="utf-8">
            <meta name="viewport" content="width=device-width, initial-scale=1">
            <meta http-equiv="Content-Security-Policy" content="default-src 'none'; style-src 'unsafe-inline'; script-src 'sha256-{hash}'; base-uri 'none'; form-action 'none'">
            <title>{encodedTitle} &middot; CH.Architecture</title>
            <style>{Asset("report.css")}{css}</style></head>
            <body id="top"><header><div class="wrap bar">
            <strong class="brand"><svg width="27" height="27" viewBox="0 0 28 28" fill="none" aria-hidden="true">
            <path d="M14 2 26 9 14 16 2 9Z" fill="#45e0c0"/><path d="m3 15 11 6 11-6M3 20l11 6 11-6" stroke="#45e0c0" stroke-width="2.5"/></svg>CH.Architecture</strong>
            <button id="download" hidden>&darr; Download JSON</button></div></header>
            """);
    }

    public static void Write(TextWriter output, Report report, string publicJson)
    {
        var script = Asset("report.js");
        var operation = report.Operation ?? "check";
        var target = report.Project ?? report.Solution ?? report.Policy ?? Configuration.FileName;
        var policy = report.Policy ?? Configuration.FileName;
        var status = Text(report.Status);
        var issues = report.Diagnostics;
        var title = operation switch
        {
            "gate" => "Pull request gate",
            "adopt" => "Legacy adoption",
            "validate" => "Policy validation",
            _ => "Architecture check"
        };
        var explanation = report.Exit == 2 ? "The operation could not finish. Coverage may be incomplete."
            : operation == "validate" ? "Configuration only. No build or architecture checks ran."
            : operation == "gate" ? "Only additions and policy changes appear in the diagnostics below."
            : report.Exceptions?.Any(e => e.Status == "applied") == true
                ? issues.Length == 0 ? "Temporary exceptions applied. Review the evidence below."
                    : "Review the diagnostics below. The evidence lists the temporary exceptions applied."
            : issues.Length == 0 ? "No diagnostics from the rules checked." : "Review the diagnostics below.";
        Start(output, $"{status} &middot; {Text(target)}", script);
        output.Write($"""
            <main class="wrap"><div class="heading"><div><div class="label">{title}</div>
            <h1>{Text(Path.GetFileName(target))}</h1><code>{Text(target)}</code></div>
            <div class="verdict {status}"><strong>{status}</strong> <span>Exit {report.Exit}</span></div></div>
            <p>{explanation}</p>
            <nav aria-label="Report">
            """);
        if (report.Gate != null) output.Write("<a href=\"#comparison\">Comparison</a>");
        output.Write($"<a href=\"#diagnostics\">Diagnostics <b>{issues.Length}</b></a>");
        if (report.Projects != null) output.Write($"<a href=\"#projects\">Projects <b>{report.Projects.Length}</b></a>");
        output.Write("<a href=\"#evidence\">Evidence</a></nav>");
        if (report.Gate is { } gate) Comparison(output, gate);
        Diagnostics(output, report);
        if (report.Projects is { } projects) Projects(output, projects);
        output.Write($"""
            <section id="evidence"><h2>Evidence</h2><dl>
            <dt>Policy</dt><dd><code>{Text(policy)}</code></dd>
            <dt>Rules checked</dt><dd>{(report.Covered.Length == 0 ? "None" : string.Join(" &middot; ", report.Covered.Select(Text)))}</dd>
            <dt>CLI version</dt><dd>{Text(Configuration.Version)}</dd>
            """);
        if (report.Purity is { } purity)
            output.Write($"<dt>Purity</dt><dd>{Text(purity.Profile)} &middot; scan build exit {purity.ScanBuildExit}</dd>");
        foreach (var e in report.Exceptions ?? [])
            output.Write($"<dt>Exception</dt><dd>{Text(e.ToString())}</dd>");
        foreach (var g in report.Generated ?? [])
            output.Write($"<dt>Generator</dt><dd>{Text(g.Generator)} &middot; {g.Findings} findings &middot; {g.Forbidden} forbidden &middot; {(g.Accepted ? "accepted" : "unaccepted")}</dd>");
        output.Write($"""
            </dl></section><footer>CH.Architecture &middot; {Text(report.Schema)}<a href="#top">Back to top &uarr;</a></footer></main>
            <script type="application/json" id="report-data">{publicJson}</script>
            <script>{script}</script></body></html>
            """);
    }

    private static void Comparison(TextWriter output, GateResult gate)
    {
        output.Write($"""
            <section id="comparison"><h2>Comparison</h2>
            <div class="counts"><span>Added <b>{gate.Total.Added}</b></span><span>Existing <b>{gate.Total.Existing}</b></span>
            <span>Resolved <b>{gate.Total.Resolved}</b></span><span>Moved <b>{gate.Moved}</b></span></div>
            <dl><dt>Merge base</dt><dd><code>{Text(gate.Base)}</code> &middot; {Text(gate.BaseStatus)}</dd>
            <dt>Head</dt><dd><code>{Text(gate.Head)}</code> &middot; {Text(gate.HeadStatus)}</dd>
            """);
        if (gate.RequestedBase != gate.Base)
            output.Write($"<dt>Requested base</dt><dd><code>{Text(gate.RequestedBase)}</code></dd>");
        output.Write($"<dt>Policy</dt><dd>{(gate.PolicyChanged ? "Changed &middot; review required" : "Unchanged")}</dd></dl></section>");
    }

    private static void Diagnostics(TextWriter output, Report report)
    {
        var issues = report.Diagnostics;
        output.Write("<section id=\"diagnostics\"><h2>Diagnostics</h2>");
        if (report.Summary is { } summary)
            output.Write($"<p class=\"notice\">Summarized &middot; {summary.Findings} source findings in {summary.Entries} entries. Only the first location in each group is shown.</p>");
        if (issues.Length == 0)
        {
            output.Write("<p class=\"empty\">No diagnostic entries.</p></section>");
            return;
        }
        output.Write("""
            <div id="filters" hidden>
            <input type="search" id="query" aria-label="Search diagnostics" placeholder="Search files, rules or messages">
            <select id="severity" aria-label="Severity"><option value="">All severities</option>
            """);
        foreach (var severity in issues.Select(d => d.Severity).Distinct().Order(StringComparer.Ordinal))
            output.Write($"<option value=\"{Text(severity)}\">{Text(severity)}</option>");
        output.Write("</select><select id=\"rule\" aria-label=\"Rule\"><option value=\"\">All rules</option>");
        foreach (var rule in issues.Select(d => d.Id).Distinct().Order(StringComparer.Ordinal))
            output.Write($"<option>{Text(rule)}</option>");
        output.Write("</select><button id=\"clear\">Reset</button></div><p id=\"matches\" role=\"status\"></p><div class=\"list\">");
        for (var i = 0; i < issues.Length; i++)
        {
            var d = issues[i];
            var location = d.File == null ? "No file" : d.Line <= 0 ? d.File :
                d.Column <= 0 ? $"{d.File}:{d.Line}" : $"{d.File}:{d.Line}:{d.Column}";
            output.Write($"""
                <article id="d-{i + 1}" class="{Text(d.Severity)}">
                <div class="tags"><strong>{Text(d.Id)}</strong><span>{Text(d.Severity)}</span></div>
                <div><a href="#d-{i + 1}"><code>{Text(location)}</code></a><p>{Text(d.Message)}</p>
                """);
            if (d.SelfType != null) output.Write($"<small>Type &middot; <code>{Text(d.SelfType)}</code></small>");
            if (d.Count is { } count) output.Write($"<small>Occurrences &middot; {count}</small>");
            WriteGuidance(output, d);
            output.Write("</div></article>");
        }
        output.Write("</div></section>");
    }

    internal static void WriteGuidance(TextWriter output, Diagnostic diagnostic)
    {
        if (diagnostic.Guidance is not { } guide) return;
        var sample = diagnostic.Count > 1 ? "First occurrence · " : "";
        output.Write($"""
            <div class="guidance">
            <strong>{Text(sample)}{Text(guide.Category)}</strong>
            <code>{Text(guide.Member)} &rarr; {Text(guide.Operation)}</code>
            <p><b>Evidence</b> {Text(guide.Evidence)}</p>
            <p><b>Possible impact</b> {Text(guide.PossibleImpact)}</p>
            <p><b>Suggested fix</b> {Text(guide.SuggestedFix)}</p>
            <code class="example">{Text(guide.Example)}</code>
            <p><b>Suggested test</b> {Text(guide.SuggestedTest)}</p>
            </div>
            """);
    }

    private static void Projects(TextWriter output, ProjectEdges[] projects)
    {
        var index = projects.Select((p, i) => (p.Project, i)).ToDictionary(x => x.Project, x => x.i, StringComparer.Ordinal);
        output.Write("<section id=\"projects\"><h2>Projects</h2><div class=\"list\">");
        for (var i = 0; i < projects.Length; i++)
        {
            var project = projects[i];
            output.Write($"<div class=\"project\" id=\"project-{i}\"><strong>{Text(project.Project)}</strong>");
            if (project.References.Length == 0) output.Write("<span>No direct references</span>");
            foreach (var reference in project.References)
            {
                var link = index.TryGetValue(reference, out var j)
                    ? $"<a href=\"#project-{j}\">{Text(reference)}</a>" : Text(reference);
                output.Write($"<div>&rarr; {link}</div>");
            }
            output.Write("</div>");
        }
        output.Write("</div></section>");
    }
}
