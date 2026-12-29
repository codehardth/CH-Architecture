using Architecture.Discovery;
using static ChArch.HtmlReport;

namespace ChArch;

internal static class DiscoveryHtml
{
    public static void Write(TextWriter output, DiscoveryReport report, string json)
    {
        var script = Asset("report.js");
        var entities = report.Entities;
        var markers = report.Markers;
        var edges = report.Ownership;
        var title = Text(report.Assembly);
        var change = report.Proposal;
        var status = change?.Applied == true ? "Applied" : change == null ? "Read only" : "Preview";
        Start(output, title + " &middot; Discovery", script,
            "pre{white-space:pre-wrap;background:#112338;color:#bcf7e8;padding:18px;border-radius:10px}" +
            "summary{cursor:pointer;color:var(--accent)}.list li{margin:6px 0}.tags strong{font-size:14px}" +
            "@media(min-width:651px){.project>:first-child{grid-column:1}article{grid-template-columns:165px minmax(0,1fr)}}");
        output.Write($"""
            <main class="wrap"><div class="heading"><div><div class="label">Domain discovery</div>
            <h1>{title}</h1><code>{Text(report.Project)}</code></div>
            <div class="verdict review"><strong>{status}</strong></div></div>
            <p>Review the compiler evidence before changing policy. Ownership is inferred from source. Persistence is unverified.</p>
            <p id="scope">Analyzed <code>{Text(string.Join(", ", report.Scope.Analyzed))}</code>{(report.Scope.NotAnalyzed.Length == 0 ? ""
                : " &middot; Referenced but not analyzed <code>" + Text(string.Join(", ", report.Scope.NotAnalyzed)) + "</code>")}</p>
            <nav><a href="#types">Types <b>{entities.Length}</b></a>
            <a href="#types">Candidates <b>{entities.Count(t => t.Classification == "EntityCandidate")}</b></a>
            <a href="#types">Value objects <b>{entities.Count(t => t.Classification == "ValueObject")}</b></a>
            <a href="#graph">Ownership <b>{edges.Length}</b></a>
            <a href="#types">Conflicts <b>{entities.Count(t => t.RootStatus == "Conflict")}</b></a>
            <a href="#policy">Policy</a></nav>
            """);
        if (markers.Length > 0)
        {
            output.Write("<section><h2>Aggregate root markers</h2><div class=list>");
            foreach (var m in markers)
                output.Write($"<div class=project><div><code>{Text(m.Marker.Type)}</code> &middot; {m.Status}</div>" +
                    $"<span>{Text(string.Join(", ", m.Matches))} &middot; {Text(report.Policy)}:{m.Marker.Line}</span></div>");
            output.Write("</div></section>");
        }
        void Evidence(Fact[] facts)
        {
            output.Write($"<details><summary>Evidence ({facts.Length})</summary><ul>");
            foreach (var f in facts)
                output.Write($"<li>{Text(f.Kind)} &middot; <code>{Text(f.Detail)}</code><small><code>{Text(f.Site.File)}:{f.Site.Line}:{f.Site.Column}</code></small></li>");
            output.Write("</ul></details>");
        }
        output.Write("<section id=graph><h2>Ownership graph</h2><div class=list>");
        if (edges.Length == 0) output.Write("<p class=empty>No supported collections observed.</p>");
        foreach (var e in edges)
        {
            output.Write($"<div class=project><div><b>{Text(e.Owner)}</b> <code>{Text(e.Field)}</code> &rarr; <b>{Text(e.Child)}</b></div><div>{e.Status}");
            if (e.Reasons.Length > 0) output.Write($"<small>{Text(string.Join(" ", e.Reasons))}</small>");
            Evidence(e.Evidence);
            output.Write("</div></div>");
        }
        output.Write("""
            </div></section><section id=types><h2>Types and root status</h2>
            <div id="filters" hidden><input id="query" type="search" aria-label="Search types and evidence" placeholder="Search types and evidence">
            <select id="rule" aria-label="Classification"><option value="">All classifications</option>
            <option>EntityCandidate</option><option>ValueObject</option><option>Review</option><option>Uncertain</option></select>
            <select id="severity" aria-label="Root status"><option value="">All root statuses</option>
            <option value="error">Conflict</option><option>Declared</option><option>Candidate</option>
            <option>Inferred</option><option>Uncertain</option></select><button id="clear">Clear</button></div>
            <p id="matches" role="status"></p><div class=list>
            """);
        foreach (var t in entities)
        {
            var level = t.RootStatus == "Conflict" ? "error" : t.RootStatus;
            var label = t.Configured ? "Already in policy" : t.Selectable ? "Candidate for preview" : "Evidence only";
            output.Write($"<article class='{level}'><div class=tags><strong>{t.Classification}</strong><span>{t.RootStatus}</span></div>" +
                $"<div><b>{Text(t.Type)}</b> &middot; Score {t.Score}<small>{label}</small>" +
                (t.Review == null ? "" : $"<p><b>Review</b> {Text(t.Review)}</p>") + $"<p>{Text(string.Join(" ", t.Reasons))}</p>");
            Evidence(t.Evidence);
            output.Write("</div></article>");
        }
        output.Write("</div></section><section id=policy><h2>Policy</h2>");
        if (change != null)
        {
            output.Write($"<p>{Text(report.Policy)} &middot; Pragmatic moves eligible self-writes to review. Ordinary builds become advisory. Enforce with ch-arch check.</p><pre>{Text(change.Diff)}</pre>");
            if (!change.Applied) output.Write($"<p>After review, repeat the command with <code>--approve {change.Approval}</code></p>");
        }
        else output.Write("<p>No change requested. Use <code>--entity</code> with a candidate to preview the exact change.</p>");
        output.Write($"</section></main><script type=\"application/json\" id=\"report-data\">{json}</script><script>{script}</script></body></html>");
    }
}
