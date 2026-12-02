import { daysBetween, type DateOnly } from "../common/dates.js";
import { Money } from "../common/money.js";
import type { InstalmentPosition } from "./instalment.js";

export const ArrearsBuckets = ["Days1To30", "Days31To60", "Days61To90", "Over90Days"] as const;
export type ArrearsBucket = (typeof ArrearsBuckets)[number];

export class ArrearsStatus {
  readonly asOf: DateOnly;
  readonly interestInArrears: number;
  readonly capitalInArrears: number;
  readonly instalmentsInArrears: number;
  readonly oldestDueDate: DateOnly | null;

  constructor(asOf: DateOnly, interestInArrears: number, capitalInArrears: number, instalmentsInArrears: number, oldestDueDate: DateOnly | null) {
    this.asOf = asOf;
    this.interestInArrears = interestInArrears;
    this.capitalInArrears = capitalInArrears;
    this.instalmentsInArrears = instalmentsInArrears;
    this.oldestDueDate = oldestDueDate;
  }

  get amount(): number {
    return Money.round(this.interestInArrears + this.capitalInArrears);
  }

  get isInArrears(): boolean {
    return this.instalmentsInArrears > 0;
  }

  /** Days since the oldest unpaid instalment fell due. */
  get daysInArrears(): number {
    return this.oldestDueDate === null ? 0 : daysBetween(this.oldestDueDate, this.asOf);
  }

  get bucket(): ArrearsBucket | null {
    return this.isInArrears ? ArrearsCalculator.bucketFor(this.daysInArrears) : null;
  }
}

export const ArrearsCalculator = {
  assess(instalments: readonly InstalmentPosition[], asOf: DateOnly): ArrearsStatus {
    const overdue = instalments
      .filter((i) => i.isOverdueOn(asOf))
      .sort((a, b) => (a.dueDate === b.dueDate ? a.number - b.number : a.dueDate < b.dueDate ? -1 : 1));
    return new ArrearsStatus(
      asOf,
      Money.sum(overdue, (i) => i.interestOutstanding),
      Money.sum(overdue, (i) => i.principalOutstanding),
      overdue.length,
      overdue[0]?.dueDate ?? null,
    );
  },

  bucketFor(daysInArrears: number): ArrearsBucket {
    if (daysInArrears <= 0) {
      throw new RangeError("A loan in arrears is at least one day behind.");
    }
    return daysInArrears <= 30 ? "Days1To30" : daysInArrears <= 60 ? "Days31To60" : daysInArrears <= 90 ? "Days61To90" : "Over90Days";
  },

  daysIn(bucket: ArrearsBucket): { minDays: number; maxDays: number } {
    switch (bucket) {
      case "Days1To30":
        return { minDays: 1, maxDays: 30 };
      case "Days31To60":
        return { minDays: 31, maxDays: 60 };
      case "Days61To90":
        return { minDays: 61, maxDays: 90 };
      case "Over90Days":
        return { minDays: 91, maxDays: Number.MAX_SAFE_INTEGER };
    }
  },
};
