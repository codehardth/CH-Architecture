using static ChArch.HtmlReport;

namespace ChArch;

internal static class AdoptionHtml
{
    internal static void Write(TextWriter output, AdoptionReport report, string json)
    {
        var script = Asset("report.js");
        var css = """
            #filters{margin-top:16px}.stats{display:grid;grid-template-columns:repeat(4,1fr);gap:12px;margin:20px 0}
            .stats div,.panel{background:white;border:1px solid var(--line);border-radius:12px;padding:16px 20px}
            .stats b{display:block;font-size:28px;line-height:1.2}
            .stats small{margin:0 0 6px}.stats div:first-child{color:var(--accent)}
            .tiles{display:grid;grid-template-columns:1fr 1fr;gap:14px}
            .meter{display:grid;grid-template-columns:minmax(0,1fr) 28% minmax(4ch,auto);align-items:center;gap:4px 10px;padding:6px 0}
            .meter b{text-align:right;white-space:nowrap;font-variant-numeric:tabular-nums}progress{width:100%;accent-color:var(--accent)}
            table{width:100%;border-collapse:collapse;margin:8px 0}th,td{text-align:left;padding:6px 10px 6px 0;border-bottom:1px solid var(--line);font-weight:400}
            td,th{overflow-wrap:normal;word-break:normal}thead th{color:var(--muted);font-size:13px}h3{margin:18px 0 0}
            .panel p+p,details,.list details p{margin-top:8px}
            summary{cursor:pointer;color:var(--accent)}.panel li+li{margin-top:10px}
            .panel ol{margin:0;padding-left:20px}
            pre{padding:14px 18px;background:#112338;color:#baf8e9;white-space:pre-wrap;border-radius:10px}
            .evidence{padding:12px 0}.evidence+.evidence{border-top:1px solid var(--line)}
            .evidence summary{display:flex;flex-wrap:wrap;gap:6px 16px;justify-content:space-between}
            .evidence summary:before{content:"+"}.evidence[open] summary:before{content:"-"}
            .evidence summary b{flex:1}.evidence small{margin:0}.evidence ul{margin-bottom:0}
            @media(max-width:700px){th,td,thead th{font-size:12px;padding-right:6px}.stats{grid-template-columns:1fr 1fr;gap:8px}.tiles{grid-template-columns:1fr}
                .meter{grid-template-columns:minmax(0,1fr) auto}.meter progress{grid-area:2/1/auto/span 2}
                .panel,.stats div{padding:12px}.evidence summary b{flex-basis:80%}.evidence small{margin-left:24px}}
            @media(max-width:480px){thead{display:none}tr{display:grid;grid-template-columns:1fr 1fr;gap:2px 12px;padding:8px 0;border-bottom:1px solid var(--line)}
                th,td{padding:0;border:0;font-size:14px}th{grid-column:span 2;font-weight:650}
                td:before{content:attr(data-label) " ";color:var(--muted);font-size:12px}}
            """;
        var a = report.Assessment;
        var b = report.Baseline;
        var discovery = report.Discovery;
        var current = report.Groups.Sum(g => g.Count);
        var initial = b.Mode == "initial";
        var label = b.Written ? "Baseline created" : "Read-only preview";
        var title = Text(a.Assembly);
        Start(output, title + " &middot; Adoption", script, css);
        output.Write($"""
            <main class="wrap"><div class="heading"><div><div class="label">Legacy adoption &middot; {label}</div>
            <h1>{title}</h1><code>{Text(report.Project)}</code></div>
            <div class="verdict {report.Status}"><strong>{report.Status}</strong><span>Full scan &middot; Exit {report.Exit}</span></div></div>
            <p>The full scan includes existing debt. The PR gate compares committed changes separately.</p>
            <nav><a href="#assessment">Project</a><a href="#findings">Findings <b>{current}</b></a>
            <a href="#entities">Entity review <b>{discovery.Entities.Length}</b></a>
            <a href="#next">Next steps &amp; PR gate</a></nav>
            <div class="stats"><div><small>{(initial ? "Initial findings" : "Existing debt")}</small><b>{(initial ? b.Pending : b.Total.Existing)}</b></div>
            <div><small>Added</small><b>{(initial ? "&mdash;" : b.Total.Added.ToString())}</b></div>
            <div><small>Resolved</small><b>{(initial ? "&mdash;" : b.Total.Resolved.ToString())}</b></div>
            <div><small>Entity candidates</small><b>{discovery.Entities.Count(t => t.Classification == "EntityCandidate")}</b></div></div>
            <section class="tiles" id="assessment"><div class="panel"><h2>Project readiness</h2>
            <p><b>{Text(a.Framework)}</b> &middot; Release &middot; {a.References.Length} direct references</p>
            <p>Analyzer {Text(a.AnalyzerVersion)} &middot; {(a.AnalyzerInstalled ? "installed" : "temporary")}</p>
            <p><code>{Text(report.Policy)}</code> &middot; {(a.PolicyPresent ? "configured" : "missing")}</p>
            <p>Purity <b>{a.Profile}</b> &middot; Unresolved <b>{a.Unresolved}</b></p>
            <p>Rules &middot; {Text(string.Join(", ", report.Covered))}</p>
            """);
        foreach (var reference in a.References) output.Write($"<p><code>{Text(reference)}</code></p>");
        output.Write("</div><div class=panel><h2>Current findings</h2>");
        if (current == 0) output.Write("<p>No current findings.</p>");
        foreach (var g in report.Groups)
            output.Write($"<div class=meter><span>{Text(g.Label)} &middot; {g.Severity}</span>" +
                $"<progress value='{g.Count}' max='{current}' aria-label='{Text(g.Label)}'></progress><b>{g.Count}</b></div>");
        foreach (var e in report.Exceptions) output.Write($"<p>{Text(e.ToString())}</p>");
        output.Write("</div></section>");
        output.Write($"<section id=findings><h2>Baseline review</h2><p><code>{Text(b.Path)}</code> &middot; " +
            (b.Written ? "Created from this scan." : initial ? "First snapshot proposed. Nothing has been accepted."
                : "Compared with the saved snapshot. No changes written.") + "</p>");
        if (b.Changes.Length > 0)
        {
            output.Write("""
                <div id="filters" hidden><input id="query" type="search" aria-label="Search findings" placeholder="Search file, member or change">
                <select id="rule" aria-label="Rule"><option value="">All rules</option>
                """);
            foreach (var rule in b.Changes.Select(c => c.Key.Rule).Distinct().Order(StringComparer.Ordinal))
                output.Write($"<option>{Text(rule)}</option>");
            output.Write("""
                </select><select id="severity" aria-label="Severity"><option value="">All severities</option>
                <option>error</option><option>warning</option></select><button id="clear">Clear</button></div>
                <p id="matches" role="status"></p><div class=list>
                """);
            foreach (var row in b.Changes)
            {
                var kinds = FindingGroup.Kinds(row);
                var delta = initial ? $"{row.Pending} in initial scan" : string.Join(" &middot; ",
                    new[] { (row.Existing, "existing"), (row.Added, "added"), (row.Resolved, "resolved") }
                        .Where(pair => pair.Item1 > 0).Select(pair => $"{pair.Item1} {pair.Item2}"));
                output.Write($"<article class='{row.Key.Severity}'><div class=tags><strong>{Text(row.Key.Rule)}</strong>" +
                    $"<span>{row.Key.Severity}</span></div><div><b>{delta}{(kinds == "" || kinds == row.Key.Rule ? "" : " &middot; " + Text(kinds))}</b><p>{Text(row.Message ?? row.Key.Subject)}</p>" +
                    $"<small><code>{Text(row.File ?? row.Key.File)}{(row.Line > 0 ? ":" + row.Line : "")} &middot; {Text(row.Key.Subject)}</code></small>");
                if (row.Guidance is { } g)
                    output.Write($"<details><summary>{Text(g.Category)} &middot; Suggested fix and test</summary>" +
                        $"<p>{Text(g.SuggestedFix)}</p><p>{Text(g.SuggestedTest)}</p></details>");
                output.Write("</div></article>");
            }
            output.Write("</div>");
        }
        output.Write("</section><section id=entities><h2>Entity review</h2><div class=panel>");
        foreach (var marker in discovery.Markers)
            output.Write($"<p>{Text(marker.Marker.Type)} &middot; {Text(marker.Status)}</p>");
        output.Write($"<p>Analyzed {Text(string.Join(", ", discovery.Scope.Analyzed))}{(discovery.Scope.NotAnalyzed.Length == 0 ? ""
            : " &middot; Referenced but not analyzed " + Text(string.Join(", ", discovery.Scope.NotAnalyzed)))}</p>");
        if (discovery.Entities.Length == 0) output.Write("<p>No supported classes found.</p>");
        var relationships = discovery.Ownership.SelectMany(e => new[] { e.Owner, e.Child }.Distinct()
            .Select(type => (type, edge: e))).ToLookup(p => p.type, p => p.edge);
        foreach (var t in discovery.Entities)
        {
            var note = t.Configured ? "Configured" : t.Selectable ? "Selectable" : "Evidence only";
            output.Write($"<details class=evidence><summary><b>{Text(t.Type)}</b>{t.Classification}<small>Score {t.Score} &middot; {t.RootStatus} &middot; {note}</small></summary>{(t.Review == null ? "" : $"<p><b>Review</b> {Text(t.Review)}</p>")}<p>{Text(string.Join(" ", t.Reasons))}</p><ul>");
            foreach (var f in t.Evidence)
                output.Write($"<li>{Text(f.Kind)} &middot; {Text(f.Detail)} <code>{Text(f.Site.File)}:{f.Site.Line}</code></li>");
            foreach (var edge in relationships[t.Type])
                output.Write($"<li>{Text(edge.Owner)}.{Text(edge.Field)} &rarr; {Text(edge.Child)} &middot; {edge.Status} {Text(string.Join(" ", edge.Reasons))}</li>");
            output.Write("</ul></details>");
        }
        if (discovery.Proposal is { } change)
        {
            output.Write($"<p class=notice>Policy preview only. The scan above uses the current policy. Pragmatic makes ordinary builds advisory. Enforce with ch-arch check.</p><pre>{Text(change.Diff)}</pre>");
            Impact(report.Impact!);
        }
        else output.Write("<p>Use <code>--entity</code> with an exact candidate name after setup to preview a policy change.</p>");
        output.Write("</div></section><section id=next><h2>Next steps &amp; PR gate</h2><div class=panel><ol>");
        foreach (var step in report.NextSteps) output.Write($"<li>{Text(step)}</li>");
        output.Write($"</ol><pre>{Text(report.GateCommand)}</pre></div></section></main>" +
            $"<script type=\"application/json\" id=\"report-data\">{json}</script><script>{script}</script></body></html>");

        void Impact(PolicyImpact i)
        {
            output.Write("<h3 id=impact>Effect on this revision</h3><table><thead><tr><th scope=col>Policy</th><th scope=col>Verdict</th>" +
                "<th scope=col>Blocking</th><th scope=col>Review</th><th scope=col>Unresolved</th></tr></thead><tbody>");
            foreach (var (name, v) in new[] { ("Current", i.Current), ("Proposed", i.Proposed) })
                output.Write($"<tr><th scope=row>{name} &middot; {v.Profile}</th><td data-label=Verdict>{v.Status}</td>" +
                    $"<td data-label=Blocking>{v.Blocking}</td><td data-label=Review>{v.Review}</td><td data-label=Unresolved>{v.Unresolved}</td></tr>");
            output.Write($"</tbody></table><p>{i.Changes.Length} changed severity &middot; {i.Added.Length} added &middot; {i.Removed.Length} removed &middot; {i.Unchanged} unchanged</p>");
            foreach (var e in i.Entities)
            {
                output.Write($"<p><b>{Text(e.Type)}</b> &middot; {e.ToReview} to review{(e.Removed > 0 ? $" &middot; {e.Removed} removed" : "")}</p>");
                if (e.Remaining.Length == 0) continue;
                output.Write("<ul>");
                foreach (var left in e.Remaining)
                    output.Write($"<li>Still {left.Severity} &middot; {left.Count} &times; {left.Rule} &middot; {Text(left.Category)}</li>");
                output.Write("</ul>");
            }
            void Rows(string title, IEnumerable<(PolicyImpact.Finding At, string Detail)> rows)
            {
                if (!rows.Any()) return;
                output.Write($"<details><summary>{title} ({rows.Count()})</summary><ul>");
                foreach (var (at, detail) in rows)
                    output.Write($"<li><code>{Text(at.File)}:{at.Line}</code> {Text(at.Subject)}<br>{Text(detail)}</li>");
                output.Write("</ul></details>");
            }
            Rows("Changed severity", i.Changes.Select(c => (c.Current,
                $"{c.Current.Rule} {c.Current.Severity} becomes {c.Proposed.Rule} {c.Proposed.Severity}. {c.Reason}")));
            Rows("Added", i.Added.Select(f => (f, $"{f.Rule} {f.Severity}. {f.Message}")));
            Rows("Removed", i.Removed.Select(f => (f, $"{f.Rule} {f.Severity}. {f.Message}")));
        }
    }
}
