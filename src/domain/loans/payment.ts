import type { DateOnly } from "../common/dates.js";
import { AggregateRoot, Entity } from "../common/entity.js";
import { Guard } from "../common/guard.js";
import type { OverpaymentOption, PaymentPlan } from "./payment-allocator.js";

export class PaymentAllocation extends Entity {
  readonly instalmentNumber: number;
  readonly interest: number;
  readonly principal: number;

  constructor(id: number, instalmentNumber: number, interest: number, principal: number) {
    super(id);
    this.instalmentNumber = instalmentNumber;
    this.interest = interest;
    this.principal = principal;
  }
}

export interface PaymentDetails {
  paymentDate: DateOnly;
  amount: number;
  reference: string | null;
  overpaymentOption: OverpaymentOption;
  recordedBy: string;
}

export interface PaymentState {
  id: number;
  version: number;
  loanId: number;
  paymentDate: DateOnly;
  amount: number;
  reference: string | null;
  interestPaid: number;
  principalPaid: number;
  capitalPrepaid: number;
  isSettlement: boolean;
  overpaymentOption: OverpaymentOption | null;
  recordedBy: string;
  recordedAt: Date;
}

/** Money received for a loan and how it was used. Payments are never changed once recorded. */
export class Payment extends AggregateRoot {
  static readonly ReferenceMaxLength = 50;
  static readonly RecordedByMaxLength = 100;

  readonly loanId: number;
  readonly paymentDate: DateOnly;
  readonly amount: number;
  readonly reference: string | null;
  /** Interest paid on instalments, including the accrued interest of an early settlement. */
  readonly interestPaid: number;
  readonly principalPaid: number;
  /** Capital repaid ahead of the schedule by an overpayment. */
  readonly capitalPrepaid: number;
  readonly isSettlement: boolean;
  readonly overpaymentOption: OverpaymentOption | null;
  readonly recordedBy: string;
  readonly recordedAt: Date;
  readonly allocations: readonly PaymentAllocation[];

  private constructor(state: PaymentState, allocations: readonly PaymentAllocation[]) {
    super(state.id, state.version);
    this.loanId = state.loanId;
    this.paymentDate = state.paymentDate;
    this.amount = state.amount;
    this.reference = state.reference;
    this.interestPaid = state.interestPaid;
    this.principalPaid = state.principalPaid;
    this.capitalPrepaid = state.capitalPrepaid;
    this.isSettlement = state.isSettlement;
    this.overpaymentOption = state.overpaymentOption;
    this.recordedBy = state.recordedBy;
    this.recordedAt = state.recordedAt;
    this.allocations = [...allocations].sort((a, b) => a.instalmentNumber - b.instalmentNumber);
  }

  static record(loanId: number, details: PaymentDetails, plan: PaymentPlan, now: Date): Payment {
    return new Payment(
      {
        id: 0,
        version: 0,
        loanId,
        paymentDate: details.paymentDate,
        amount: details.amount,
        reference: Guard.optionalText(details.reference, "Reference", Payment.ReferenceMaxLength),
        interestPaid: plan.interestPaid,
        principalPaid: plan.instalmentPrincipalPaid,
        capitalPrepaid: plan.capitalPrepaid,
        isSettlement: plan.isSettlement,
        overpaymentOption: plan.capitalPrepaid > 0 ? details.overpaymentOption : null,
        recordedBy: Guard.text(details.recordedBy, "Recorded by", Payment.RecordedByMaxLength),
        recordedAt: now,
      },
      plan.allocations.map((a) => new PaymentAllocation(0, a.instalmentNumber, a.interest, a.principal)),
    );
  }

  static restore(state: PaymentState, allocations: readonly PaymentAllocation[]): Payment {
    return new Payment(state, allocations);
  }
}
