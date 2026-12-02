import type { DateOnly } from "../common/dates.js";
import { Money } from "../common/money.js";
import type { LoanTerms } from "./loan-terms.js";

export interface ScheduledInstalment {
  readonly number: number;
  readonly dueDate: DateOnly;
  readonly openingCapital: number;
  readonly principal: number;
  readonly interest: number;
}

export interface DueDateSlot {
  readonly number: number;
  readonly dueDate: DateOnly;
}

export interface ScheduleSummary {
  instalment: number;
  totalInterest: number;
  totalRepayable: number;
  lastDueDate: DateOnly | null;
}

export function totalOf(instalment: ScheduledInstalment): number {
  return Money.round(instalment.principal + instalment.interest);
}

/**
 * Equal-instalment (annuity) schedules. Each instalment pays the interest on the capital still owed for that month and
 * repays the rest as capital. The last instalment absorbs the rounding, so the capital always comes to exactly zero.
 */
export const Amortisation = {
  instalment(capital: number, monthlyRate: number, periods: number): number {
    if (!Number.isInteger(periods) || periods <= 0) {
      throw new RangeError("The number of periods must be a positive whole number.");
    }
    if (monthlyRate < 0) {
      throw new RangeError("The monthly rate cannot be negative.");
    }
    if (capital <= 0) {
      return 0;
    }
    if (monthlyRate === 0) {
      return Money.round(capital / periods);
    }
    const growth = (1 + monthlyRate) ** periods;
    return Money.round((capital * monthlyRate * growth) / (growth - 1));
  },

  interestFor(capital: number, monthlyRate: number): number {
    return Money.round(capital * monthlyRate);
  },

  schedule(terms: LoanTerms): ScheduledInstalment[] {
    return Amortisation.equalInstalments(terms.principal, terms.monthlyRate, Amortisation.slots(terms, 1, terms.termMonths));
  },

  slots(terms: LoanTerms, first: number, last: number): DueDateSlot[] {
    const slots: DueDateSlot[] = [];
    for (let number = first; number <= last; number++) {
      slots.push({ number, dueDate: terms.dueDate(number) });
    }
    return slots;
  },

  equalInstalments(capital: number, monthlyRate: number, slots: readonly DueDateSlot[]): ScheduledInstalment[] {
    if (slots.length === 0) {
      return [];
    }
    return Amortisation.withInstalment(capital, monthlyRate, Amortisation.instalment(capital, monthlyRate, slots.length), slots);
  },

  /** Keeps the instalment and uses as few due dates as needed; the last one used repays what is left. */
  withInstalment(capital: number, monthlyRate: number, instalment: number, slots: readonly DueDateSlot[]): ScheduledInstalment[] {
    if (capital < 0) {
      throw new RangeError("The capital cannot be negative.");
    }
    const schedule: ScheduledInstalment[] = [];
    let remaining = capital;
    for (let i = 0; i < slots.length && remaining > 0; i++) {
      const slot = slots[i] as DueDateSlot;
      const interest = Amortisation.interestFor(remaining, monthlyRate);
      const principal = i === slots.length - 1 ? remaining : Math.min(Math.max(Money.round(instalment - interest), 0), remaining);
      schedule.push({ number: slot.number, dueDate: slot.dueDate, openingCapital: remaining, principal, interest });
      remaining = Money.round(remaining - principal);
    }
    return schedule;
  },

  summarise(schedule: readonly ScheduledInstalment[]): ScheduleSummary {
    const first = schedule[0];
    const last = schedule[schedule.length - 1];
    return {
      instalment: first ? totalOf(first) : 0,
      totalInterest: Money.sum(schedule, (i) => i.interest),
      totalRepayable: Money.sum(schedule, totalOf),
      lastDueDate: last ? last.dueDate : null,
    };
  },
};
