import { daysBetween, type DateOnly } from "../common/dates.js";
import { Money } from "../common/money.js";
import type { InstalmentPosition } from "./instalment.js";

/** What it costs to repay a loan in full on a date. "Due" covers every instalment due on or before that date. */
export class SettlementQuote {
  readonly asOf: DateOnly;
  readonly interestDue: number;
  readonly capitalDue: number;
  readonly capitalNotYetDue: number;
  readonly accruedInterest: number;
  readonly interestWaived: number;
  readonly currentInstalmentNumber: number | null;

  constructor(values: Omit<SettlementQuote, "amountDue" | "amountNotYetDue" | "total">) {
    this.asOf = values.asOf;
    this.interestDue = values.interestDue;
    this.capitalDue = values.capitalDue;
    this.capitalNotYetDue = values.capitalNotYetDue;
    this.accruedInterest = values.accruedInterest;
    this.interestWaived = values.interestWaived;
    this.currentInstalmentNumber = values.currentInstalmentNumber;
  }

  get amountDue(): number {
    return Money.round(this.interestDue + this.capitalDue);
  }

  /** The capital not yet due plus the interest earned on it so far this month. */
  get amountNotYetDue(): number {
    return Money.round(this.capitalNotYetDue + this.accruedInterest);
  }

  get total(): number {
    return Money.round(this.amountDue + this.amountNotYetDue);
  }
}

export const SettlementCalculator = {
  quote(instalments: readonly InstalmentPosition[], loanStart: DateOnly, asOf: DateOnly): SettlementQuote {
    const ordered = [...instalments].sort((a, b) => a.number - b.number);
    const due = ordered.filter((i) => i.dueDate <= asOf);
    const notDue = ordered.filter((i) => i.dueDate > asOf);

    let accrued = 0;
    let current: number | null = null;
    const next = notDue[0];
    if (next) {
      const index = ordered.indexOf(next);
      const periodStart = index === 0 ? loanStart : (ordered[index - 1] as InstalmentPosition).dueDate;
      accrued = SettlementCalculator.accruedInterest(next.interestOutstanding, periodStart, next.dueDate, asOf);
      current = next.number;
    }

    return new SettlementQuote({
      asOf,
      interestDue: Money.sum(due, (i) => i.interestOutstanding),
      capitalDue: Money.sum(due, (i) => i.principalOutstanding),
      capitalNotYetDue: Money.sum(notDue, (i) => i.principalOutstanding),
      accruedInterest: accrued,
      interestWaived: Money.round(Money.sum(notDue, (i) => i.interestOutstanding) - accrued),
      currentInstalmentNumber: current,
    });
  },

  /** The share of a month's interest for the days from the start of the period to <asOf>. */
  accruedInterest(periodInterest: number, periodStart: DateOnly, periodEnd: DateOnly, asOf: DateOnly): number {
    const days = daysBetween(periodStart, periodEnd);
    if (days <= 0) {
      return periodInterest;
    }
    const elapsed = Math.min(Math.max(daysBetween(periodStart, asOf), 0), days);
    return Money.round((periodInterest * elapsed) / days);
  },
};
