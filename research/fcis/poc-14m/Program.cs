using System.Text.Json;
using Shop.Core;

// Feed each real AI02 decision and a counterfactual differing only in the review flag.
long[] amounts = [0, 1, 99, 100, 101, 99999, 100000, 100001, 9007199254740990, 9007199254740991];
var quotes = amounts.Select(Orders.Decide).ToArray();
if (quotes.Where((q, i) => q.AmountCents != amounts[i] || q.RequiresReview != (amounts[i] > 100000)).Any())
    throw new InvalidDataException("Unexpected AI02 contract");
var handlers = new (string Name, Func<Quote, bool> Run)[]
{
    ("forward", q => q.RequiresReview),
    ("alias", q => { var decision = q.RequiresReview; return decision; }),
    ("recompute", q => q.AmountCents > 100000),
    ("one-branch", q => q.AmountCents == 100000 ? false : q.RequiresReview),
    ("wrong-threshold", q => q.AmountCents >= 100000)
};
var results = handlers.Select(h =>
{
    var ordinary = quotes.Where(q => h.Run(q) != q.RequiresReview).Select(q => q.AmountCents).ToArray();
    var ignored = quotes.Where(q => h.Run(q) == h.Run(q with { RequiresReview = !q.RequiresReview }))
        .Select(q => q.AmountCents).ToArray();
    return new { h.Name, inputs = quotes.Length, ordinary, ignored,
        verdict = ordinary.Length + ignored.Length > 0 ? "block" : "pass" };
});
Console.WriteLine(JsonSerializer.Serialize(results, JsonSerializerOptions.Web));
