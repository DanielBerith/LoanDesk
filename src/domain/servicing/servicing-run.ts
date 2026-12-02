import type { DateOnly } from "../common/dates.js";
import { AggregateRoot } from "../common/entity.js";
import { Guard } from "../common/guard.js";
import { Money } from "../common/money.js";
import type { LoanReview } from "../loans/loan.js";

export const ServicingTriggers = ["Manual", "Scheduled"] as const;
export type ServicingTrigger = (typeof ServicingTriggers)[number];

export interface ServicingSummary {
  loansReviewed: number;
  instalmentsFallenDue: number;
  loansEnteredArrears: number;
  loansInArrears: number;
  amountInArrears: number;
}

export function summarise(reviews: readonly LoanReview[]): ServicingSummary {
  return {
    loansReviewed: reviews.length,
    instalmentsFallenDue: reviews.reduce((total, r) => total + r.instalmentsFallenDue, 0),
    loansEnteredArrears: reviews.filter((r) => r.enteredArrears).length,
    loansInArrears: reviews.filter((r) => r.arrears.isInArrears).length,
    amountInArrears: Money.sum(reviews, (r) => r.arrears.amount),
  };
}

export interface ServicingRunState extends ServicingSummary {
  id: number;
  version: number;
  runDate: DateOnly;
  trigger: ServicingTrigger;
  runBy: string;
  ranAt: Date;
}

export class ServicingRun extends AggregateRoot {
  static readonly RunByMaxLength = 100;

  readonly runDate: DateOnly;
  readonly trigger: ServicingTrigger;
  readonly runBy: string;
  readonly ranAt: Date;
  readonly summary: ServicingSummary;

  private constructor(state: ServicingRunState) {
    super(state.id, state.version);
    this.runDate = state.runDate;
    this.trigger = state.trigger;
    this.runBy = state.runBy;
    this.ranAt = state.ranAt;
    this.summary = {
      loansReviewed: state.loansReviewed,
      instalmentsFallenDue: state.instalmentsFallenDue,
      loansEnteredArrears: state.loansEnteredArrears,
      loansInArrears: state.loansInArrears,
      amountInArrears: state.amountInArrears,
    };
  }

  static record(runDate: DateOnly, trigger: ServicingTrigger, runBy: string, summary: ServicingSummary, now: Date): ServicingRun {
    return new ServicingRun({ id: 0, version: 0, runDate, trigger, runBy: Guard.text(runBy, "Run by", ServicingRun.RunByMaxLength), ranAt: now, ...summary });
  }

  static restore(state: ServicingRunState): ServicingRun {
    return new ServicingRun(state);
  }
}
