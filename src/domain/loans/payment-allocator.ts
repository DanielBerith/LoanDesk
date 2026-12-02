import type { DateOnly } from "../common/dates.js";
import { BusinessRuleError } from "../common/errors.js";
import { Money } from "../common/money.js";
import type { InstalmentAllocation, InstalmentPosition } from "./instalment.js";
import { SettlementCalculator, type SettlementQuote } from "./settlement-calculator.js";

export const OverpaymentOptions = ["ReduceTerm", "ReduceInstalment"] as const;
export type OverpaymentOption = (typeof OverpaymentOptions)[number];

/** How a payment is split. <settlement> is set when the payment repays the loan early. */
export class PaymentPlan {
  readonly allocations: readonly InstalmentAllocation[];
  readonly capitalPrepaid: number;
  readonly settlement: SettlementQuote | null;

  constructor(allocations: readonly InstalmentAllocation[], capitalPrepaid: number, settlement: SettlementQuote | null) {
    this.allocations = allocations;
    this.capitalPrepaid = capitalPrepaid;
    this.settlement = settlement;
  }

  get interestPaid(): number {
    return Money.sum(this.allocations, (a) => a.interest);
  }

  get instalmentPrincipalPaid(): number {
    return Money.sum(this.allocations, (a) => a.principal);
  }

  get capitalPaid(): number {
    return Money.round(this.instalmentPrincipalPaid + this.capitalPrepaid);
  }

  get total(): number {
    return Money.round(this.interestPaid + this.capitalPaid);
  }

  get isSettlement(): boolean {
    return this.settlement !== null;
  }
}

/** Pays due instalments oldest first, interest before capital. The rest settles the loan or repays capital early. */
export const PaymentAllocator = {
  plan(instalments: readonly InstalmentPosition[], loanStart: DateOnly, amount: number, paymentDate: DateOnly): PaymentPlan {
    if (!(amount > 0)) {
      throw new RangeError("The amount must be greater than zero.");
    }

    let remaining = amount;
    const allocations: InstalmentAllocation[] = [];
    const due = instalments.filter((i) => i.dueDate <= paymentDate && !i.isPaid).sort((a, b) => a.number - b.number);
    for (const instalment of due) {
      if (remaining === 0) {
        break;
      }
      const interest = Math.min(remaining, instalment.interestOutstanding);
      remaining = Money.round(remaining - interest);
      const principal = Math.min(remaining, instalment.principalOutstanding);
      remaining = Money.round(remaining - principal);
      allocations.push({ instalmentNumber: instalment.number, interest, principal });
    }

    if (remaining === 0) {
      return new PaymentPlan(allocations, 0, null);
    }

    const quote = SettlementCalculator.quote(instalments, loanStart, paymentDate);
    const settlementTotal = Money.round(amount - remaining + quote.amountNotYetDue);
    if (remaining === quote.amountNotYetDue && quote.currentInstalmentNumber !== null) {
      allocations.push({ instalmentNumber: quote.currentInstalmentNumber, interest: quote.accruedInterest, principal: quote.capitalNotYetDue });
      return new PaymentPlan(allocations, 0, quote);
    }

    if (remaining > quote.amountNotYetDue) {
      throw new BusinessRuleError(
        "payment_exceeds_settlement",
        `The payment of ${Money.format(amount)} is more than the ${Money.format(settlementTotal)} needed to settle the loan on ${paymentDate}.`,
      );
    }

    if (remaining >= quote.capitalNotYetDue) {
      throw new BusinessRuleError(
        "overpayment_covers_capital",
        `The overpayment of ${Money.format(remaining)} repays all the capital but not the ${Money.format(quote.accruedInterest)} interest ` +
          `accrued this month. Pay ${Money.format(settlementTotal)} to settle the loan on ${paymentDate}.`,
      );
    }

    return new PaymentPlan(allocations, remaining, null);
  },
};
