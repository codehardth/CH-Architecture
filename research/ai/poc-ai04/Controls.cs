using Drift;
using History;
using Permissions;

public static class Controls
{
    // Frames 0 to 3 are Trusted, Accepted, Reorder and Expiry.
    public static int Verify(Frame[] frames, Edge[] required, ExceptionGrant[] ledger)
    {
        var count = 0;
        void Require(bool ok, string name)
        {
            if (!ok) throw new InvalidDataException("Control " + name);
            count++;
        }
        Step[] Run(Frame[] series, ExceptionGrant[]? approvals = null) => Timeline.Trace(series, required, approvals ?? ledger);
        Frame[] open = frames[..3];
        var write = ledger.Single(a => a.Key.Source == "Keycloak");

        // No commit is needed for an approval to expire.
        var later = Run([.. open, frames[2] with { Day = 4 }]);
        Require(later is [.., { Verdict: "Block" } last] && last.Revision == later[2].Revision &&
            last.Assessment.Difference.Verdict == "Stable" && last.Risks.Single(r => r.Key == write.Key) is
                { State: "Continued", Disposition: "Expired", Episodes: 1 }, "expiry without a commit");
        Require(Run([.. open, frames[2]]).Length == 0, "repeat on the same day");
        Require(Run([.. open, frames[2] with { Day = 4, PolicyEdited = true }]).Length == 0, "repeat with another ledger");
        Require(Run([.. open, frames[2] with { Day = 4, Parent = frames[0].Snapshot.Revision }]).Length == 0, "repeat with another parent");
        Require(Run([.. open, frames[2] with { Day = 4, Snapshot = open[2].Snapshot with { Facts = [] } }]).Length == 0,
            "repeat with other facts");
        Require(Run([.. open, frames[3] with { Snapshot = frames[0].Snapshot }]).Length == 0, "return to an old revision");

        Require(Run([frames[0]]).Length == 0 && Run([]).Length == 0, "too short");
        Require(Run([frames[0] with { Parent = "unknown" }, frames[1]]).Length == 0, "missing root");
        Require(Run([frames[0] with { PolicyEdited = true }, frames[1]]).Length == 0, "edited root");
        Require(Run([frames[0], frames[1] with { Snapshot = frames[1].Snapshot with { Dataset = "other" } }]).Length == 0,
            "other dataset");

        // Neither the first capture nor one after a gap shows which revision added the risk.
        var start = frames[1] with { Parent = "" };
        Require(Run([start, frames[2]])[0].Risks.All(r => r.State == "FirstObserved"), "risk at the start");
        var blind = frames[0] with
        {
            Snapshot = frames[0].Snapshot with { Sources = frames[0].Snapshot.Sources.Select(s => s with { Complete = false }).ToArray() }
        };
        Require(Run([blind, frames[1]])[1].Risks.All(r => r.State == "FirstObserved"), "risk after a gap");

        // Inferred evidence neither continues nor closes a risk.
        var guess = frames[2] with
        {
            Snapshot = frames[2].Snapshot with
            {
                Facts = frames[2].Snapshot.Facts.Select(f => f.Key == write.Key ? f with { Observed = false } : f).ToArray()
            }
        };
        Require(Run([frames[0], frames[1], guess])[2] is { Verdict: "Review" } unsure &&
            unsure.Risks.Single(r => r.Key == write.Key) is { State: "Unconfirmed", Disposition: "Unknown" }, "inferred risk");
        Require(Run([frames[0], frames[1]], [write with { Dataset = "other", Through = 1, From = 1 }])[1].Risks
            .All(r => r.Disposition == "Unapproved"), "expired approval of another dataset");
        return count;
    }
}
