using Billing;
using Phase5;
using System.Text.Json;

var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
if (args is ["ownership"])
{
    Contract[] contracts = [new("billing.invoice-issued.v1", "Billing", "invoice.issued",
        new Subscription("payments", "Payments", "invoice.issued"))];
    var trials = JsonSerializer.Deserialize<Snapshot[]>(Console.In.ReadToEnd(), options)
        ?? throw new InvalidDataException("missing deliveries");
    Console.WriteLine(JsonSerializer.Serialize(trials.Select(t => Policy.Evaluate(contracts, t)), options));
}
else if (args is [])
{
    var draft = Lifecycle.Apply(null, new("create", "create", 41, 50), 202603).Save!;
    var edited = Lifecycle.Apply(draft, new("edit", "edit", draft.Id, 60), draft.Period).Save!;
    var issued = Issue.Decide(draft, "issue-41", draft.Period);
    var rejected = Issue.Decide(issued.Save!, "issue-again", draft.Period);
    Console.WriteLine(JsonSerializer.Serialize(new { draft, edited, issued, rejected, handlers = Handlers.Compare(draft) }, options));
}
else throw new ArgumentException("Expected no arguments or ownership");
