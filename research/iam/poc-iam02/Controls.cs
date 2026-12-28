using AuthenticationBoundary;
using AuthorizationCoverage;
using AuthorizationCoverage.AspNetCore;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Tokens;
using static AuthenticationBoundary.Verdict;
using static Experiment;

public sealed record Control(string Name, string Outcome);

public static class Controls
{
    private sealed class ClaimHandler : AuthorizationHandler<ClaimsAuthorizationRequirement>
    {
        protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, ClaimsAuthorizationRequirement requirement)
            => Task.CompletedTask;
    }

    public static async Task<Control[]> Run(Snapshot snapshot, Expectations rules, string yaml, SecurityKey[] keys)
    {
        var tests = new List<Control>();
        void Verify(string test, bool ok, string result)
        {
            Require(ok, test);
            tests.Add(new(test, result));
        }
        var orders = snapshot.Endpoints.Single(e => e.Endpoint == "GET /api/orders");
        var status = snapshot.Endpoints.Single(e => e.Anonymous);
        var approval = rules.Exceptions.Single();
        void Expect(string test, Evidence e, Expectations config, Verdict verdict, string code)
        {
            var outcome = Coverage.Evaluate(new([e], []), config).Endpoints.Single();
            Verify(test, outcome.Verdict == verdict && outcome.Code == code, $"{verdict} ({code})");
        }
        var noExceptions = rules with { Exceptions = [] };
        Expect("Anonymous override without approval", status, noExceptions, Block, "AllowAnonymous");
        Expect("Approval valid through its last day", status, rules with { AsOf = approval.Expires },
            Configured, "ReviewedAnonymous");
        Expect("Expired approval", status, rules with { AsOf = approval.Expires.AddDays(1) }, Block, "ExpiredException");
        Expect("Different method cannot reuse approval", status with { Method = "POST" }, rules, Block, "AllowAnonymous");
        Expect("Different path cannot reuse approval", status with { Path = status.Path + "/other" }, rules, Block, "AllowAnonymous");
        Expect("Approval cannot hide missing authorization", status with { Anonymous = false, Source = Source.None,
            Issues = ["NoPolicy"], AllOf = [] }, rules, Block, "NoPolicy");
        Expect("Approval for a protected path", orders with { Path = status.Path }, rules, Review, "ExceptionMismatch");
        Expect("Unknown evidence remains unresolved", status with { Issues = ["AllowAnonymous", "DuplicateRoute"] },
            rules, Review, "UnresolvedEvidence");
        var remaining = Coverage.Evaluate(new([orders], []), rules);
        Verify("Unmatched exception", remaining.Verdict == Review && remaining.Issues is ["UnusedException"], "Review");
        Expect("No implicit plural conversion", orders, rules with { Resources = [] }, Block, "PermissionNotRequired");
        Expect("Unknown verb", orders with { Method = "PATCH" }, rules, Review, "NoConventionMatch");
        Expect("Parameterized resource", orders with { Path = "/api/{resource}/item" }, rules, Review, "NoConventionMatch");
        Expect("Prefix segment boundary", orders with { Path = "/api2/orders" }, rules, Review, "NoConventionMatch");
        Expect("Authentication block takes precedence", orders with { Authentication = Block }, rules, Block, "AuthenticationFinding");
        Expect("Missing policy stays a failure", orders with { Authentication = CheckFailed, Issues = ["MissingPolicy"] },
            rules, CheckFailed, "AuthenticationFinding");
        var broad = new Requirement(Check.Permission, ["order.read", "order.write"]);
        Expect("Single-value clause alongside alternatives", orders with { AllOf = [.. orders.AllOf, broad] },
            rules, Configured, "PermissionRequired");
        Expect("Two broader clauses can accept different values", orders with
        {
            AllOf = [new(Check.Identity, []), broad, new(Check.Permission, ["order.read", "order.audit"])]
        }, rules, Block, "PermissionIsOptional");
        Expect("Permission value case differs", orders with
        {
            AllOf = [new(Check.Identity, []), new(Check.Permission, ["Order.Read"])]
        }, rules, Block, "PermissionNotRequired");

        void Invalid(string label, string value)
        {
            try { ConventionFile.Parse(value, rules.AsOf); }
            catch (InvalidDataException) { tests.Add(new(label, "Rejected")); return; }
            throw new InvalidOperationException("Accepted invalid configuration for " + label);
        }
        Invalid("Unknown field", yaml + "  unknown: value\n");
        Invalid("Duplicate convention", yaml.Replace("    POST:", "    GET:"));
        Invalid("YAML alias", yaml.Replace("sample-team", "*owner"));
        Invalid("Invalid template", yaml.Replace("{resource}", "{name}"));
        Invalid("Unbounded exception", yaml.Replace("/orders/status", "/orders/*"));
        Invalid("Missing owner", yaml.Replace("      owner: sample-team\n", ""));
        Invalid("Missing reason", yaml.Replace("      reason: Public status check\n", ""));
        Invalid("Invalid expiry date", yaml.Replace("2027-03-31", "2027-02-30"));
        Invalid("Duplicate exception", yaml + yaml[yaml.IndexOf("    - method:", StringComparison.Ordinal)..]);
        Invalid("Second document", yaml + "---\n" + yaml);

        await using var custom = new Sample(Profiles.Issuer, keys, true, extra: s =>
            s.AddSingleton<IAuthorizationHandler, ClaimHandler>());
        var customSnapshot = await custom.Discover();
        var customRow = customSnapshot.Endpoints.Single(e => e.Endpoint == orders.Endpoint);
        Verify("Typed custom handler", customRow.Issues.Contains("CustomAuthorizationHandler") &&
            Coverage.Evaluate(customSnapshot, rules).Endpoints.Single(r => r.Endpoint == orders.Endpoint).Verdict == Review,
            "Review");
        var builder = WebApplication.CreateBuilder(Array.Empty<string>());
        builder.Logging.ClearProviders();
        builder.Services.AddAuthentication().AddCookie();
        builder.Services.AddAuthorization();
        await using var blank = builder.Build();
        Verify("Empty app", (await Inspector.InspectAsync(blank)).Verdict == Review, "Review");
        blank.MapGet("/api/conflict", () => "a").RequireHost("a.example.invalid").RequireAuthorization();
        blank.MapGet("/api/conflict", () => "b").RequireHost("b.example.invalid").RequireAuthorization();
        var duplicates = await Inspector.DiscoverAsync(blank);
        Verify("Same method and template across hosts", duplicates.Endpoints.Length == 2 &&
            duplicates.Endpoints.All(e => e.Issues.Contains("AmbiguousEndpoint")) &&
            Coverage.Evaluate(duplicates, rules).Endpoints.All(d => d.Verdict == Review), "Both retained for review");
        return tests.ToArray();
    }
}
