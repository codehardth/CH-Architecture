function round(value: number) {
  return Math.round(value);
}

export function cents(amount: number) {
  return round(amount * 100);
}
