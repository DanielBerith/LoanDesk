import type { DateOnly } from "../common/dates.js";
import { Entity } from "../common/entity.js";
import { Money } from "../common/money.js";
import type { ScheduledInstalment } from "./amortisation.js";

export const InstalmentStates = ["Upcoming", "Due", "Overdue", "Paid"] as const;
export type InstalmentState = (typeof InstalmentStates)[number];

export interface InstalmentAllocation {
  readonly instalmentNumber: number;
  readonly interest: number;
  readonly principal: number;
}

export class InstalmentPosition {
  readonly number: number;
  readonly dueDate: DateOnly;
  readonly principalDue: number;
  readonly interestDue: number;
  readonly principalPaid: number;
  readonly interestPaid: number;

  constructor(number: number, dueDate: DateOnly, principalDue: number, interestDue: number, principalPaid = 0, interestPaid = 0) {
    this.number = number;
    this.dueDate = dueDate;
    this.principalDue = principalDue;
    this.interestDue = interestDue;
    this.principalPaid = principalPaid;
    this.interestPaid = interestPaid;
  }

  get totalDue(): number {
    return Money.round(this.principalDue + this.interestDue);
  }

  get totalPaid(): number {
    return Money.round(this.principalPaid + this.interestPaid);
  }

  get interestOutstanding(): number {
    return Money.round(this.interestDue - this.interestPaid);
  }

  get principalOutstanding(): number {
    return Money.round(this.principalDue - this.principalPaid);
  }

  get outstanding(): number {
    return Money.round(this.totalDue - this.totalPaid);
  }

  get isPaid(): boolean {
    return this.outstanding === 0;
  }

  /** Overdue means not fully paid after its due date; on the due date itself it is only due. */
  isOverdueOn(date: DateOnly): boolean {
    return !this.isPaid && this.dueDate < date;
  }

  stateOn(date: DateOnly): InstalmentState {
    if (this.isPaid) {
      return "Paid";
    }
    return this.dueDate < date ? "Overdue" : this.dueDate === date ? "Due" : "Upcoming";
  }
}

export interface InstalmentRecord {
  id: number;
  number: number;
  dueDate: DateOnly;
  principalDue: number;
  interestDue: number;
  principalPaid: number;
  interestPaid: number;
  paidOn: DateOnly | null;
  dueNoticeRaised: boolean;
}

export class Instalment extends Entity {
  readonly #number: number;
  #dueDate: DateOnly;
  #principalDue: number;
  #interestDue: number;
  #principalPaid: number;
  #interestPaid: number;
  #paidOn: DateOnly | null;
  #dueNoticeRaised: boolean;

  private constructor(state: InstalmentRecord) {
    super(state.id);
    this.#number = state.number;
    this.#dueDate = state.dueDate;
    this.#principalDue = state.principalDue;
    this.#interestDue = state.interestDue;
    this.#principalPaid = state.principalPaid;
    this.#interestPaid = state.interestPaid;
    this.#paidOn = state.paidOn;
    this.#dueNoticeRaised = state.dueNoticeRaised;
  }

  static schedule(scheduled: ScheduledInstalment): Instalment {
    return new Instalment({
      id: 0,
      number: scheduled.number,
      dueDate: scheduled.dueDate,
      principalDue: scheduled.principal,
      interestDue: scheduled.interest,
      principalPaid: 0,
      interestPaid: 0,
      paidOn: null,
      dueNoticeRaised: false,
    });
  }

  static restore(state: InstalmentRecord): Instalment {
    return new Instalment(state);
  }

  get number(): number { return this.#number; }
  get dueDate(): DateOnly { return this.#dueDate; }
  get principalDue(): number { return this.#principalDue; }
  get interestDue(): number { return this.#interestDue; }
  get principalPaid(): number { return this.#principalPaid; }
  get interestPaid(): number { return this.#interestPaid; }
  get paidOn(): DateOnly | null { return this.#paidOn; }
  /** Set once the daily review has noticed that the instalment fell due. */
  get dueNoticeRaised(): boolean { return this.#dueNoticeRaised; }

  get position(): InstalmentPosition {
    return new InstalmentPosition(this.#number, this.#dueDate, this.#principalDue, this.#interestDue, this.#principalPaid, this.#interestPaid);
  }

  apply(allocation: InstalmentAllocation, paymentDate: DateOnly): void {
    if (allocation.instalmentNumber !== this.#number) {
      throw new Error(`Allocation for instalment ${allocation.instalmentNumber} applied to instalment ${this.#number}.`);
    }
    const position = this.position;
    if (allocation.interest > position.interestOutstanding || allocation.principal > position.principalOutstanding) {
      throw new Error(`Allocation is more than instalment ${this.#number} still asks for.`);
    }
    this.#interestPaid = Money.round(this.#interestPaid + allocation.interest);
    this.#principalPaid = Money.round(this.#principalPaid + allocation.principal);
    if (this.position.isPaid) {
      this.#paidOn = paymentDate;
    }
  }

  /** Changes an instalment that nothing has been paid towards yet. */
  reschedule(scheduled: ScheduledInstalment): void {
    if (this.#principalPaid !== 0 || this.#interestPaid !== 0) {
      throw new Error(`Instalment ${this.#number} has payments and cannot be rescheduled.`);
    }
    this.#dueDate = scheduled.dueDate;
    this.#principalDue = scheduled.principal;
    this.#interestDue = scheduled.interest;
  }

  markDueNoticeRaised(): void {
    this.#dueNoticeRaised = true;
  }
}
