type UsdCents = number;

export interface Quote {
  amountCents: UsdCents;
  requiresReview: boolean;
}

export function render(quote: Quote) {
  const cents = BigInt(quote.amountCents);
  const fraction = String(cents % 100n).padStart(2, "0");
  return {
    display: "$" + String(cents / 100n) + "." + fraction,
    review: quote.requiresReview,
  };
}
