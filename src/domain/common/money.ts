import { hasAtMostDecimals, round } from "./numbers.js";

/** Amounts are in one currency with two decimals; every calculated amount is rounded half away from zero. */
export const Money = {
  decimals: 2,

  round(amount: number): number {
    return round(amount, Money.decimals);
  },

  hasValidScale(amount: number): boolean {
    return hasAtMostDecimals(amount, Money.decimals);
  },

  sum<T>(items: Iterable<T>, select: (item: T) => number): number {
    let total = 0;
    for (const item of items) {
      total += select(item);
    }
    return Money.round(total);
  },

  format(amount: number): string {
    return Money.round(amount).toFixed(Money.decimals);
  },
};
