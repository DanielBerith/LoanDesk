import type { DateOnly } from "../common/dates.js";
import { Money } from "../common/money.js";
import type { InstalmentPosition } from "./instalment.js";

export const StatementLineKinds = ["Disbursement", "Interest", "Payment"] as const;
export type StatementLineKind = (typeof StatementLineKinds)[number];

export interface StatementPayment {
  paymentId: number;
  paymentDate: DateOnly;
  amount: number;
  interestPaid: number;
  capitalPaid: number;
  capitalPrepaid: number;
  isSettlement: boolean;
  reference: string | null;
}

export interface StatementLine {
  date: DateOnly;
  kind: StatementLineKind;
  description: string;
  debit: number;
  credit: number;
  balance: number;
  instalmentNumber: number | null;
  paymentId: number | null;
}

export interface StatementTotals {
  disbursed: number;
  interestCharged: number;
  paid: number;
}

export interface LoanStatement {
  from: DateOnly;
  to: DateOnly;
  openingBalance: number;
  closingBalance: number;
  lines: StatementLine[];
  totals: StatementTotals;
}

interface Movement extends Omit<StatementLine, "balance"> {
  order: number;
}

/** The amount lent, the interest of each instalment on its due date and every payment, with the balance owed. */
export const LoanStatementBuilder = {
  build(
    principal: number,
    startDate: DateOnly,
    instalments: readonly InstalmentPosition[],
    payments: readonly StatementPayment[],
    from: DateOnly,
    to: DateOnly,
  ): LoanStatement {
    if (to < from) {
      throw new RangeError("The statement cannot end before it starts.");
    }

    const movements: Movement[] = [
      { date: startDate, kind: "Disbursement", order: 0, description: "Loan paid out", debit: principal, credit: 0, instalmentNumber: null, paymentId: null },
    ];
    for (const i of instalments) {
      if (i.interestDue > 0 && i.dueDate <= to) {
        movements.push({
          date: i.dueDate,
          kind: "Interest",
          order: i.number,
          description: `Interest on instalment ${i.number}`,
          debit: i.interestDue,
          credit: 0,
          instalmentNumber: i.number,
          paymentId: null,
        });
      }
    }
    for (const p of payments) {
      if (p.paymentDate <= to) {
        movements.push({
          date: p.paymentDate,
          kind: "Payment",
          order: p.paymentId,
          description: LoanStatementBuilder.describe(p),
          debit: 0,
          credit: p.amount,
          instalmentNumber: null,
          paymentId: p.paymentId,
        });
      }
    }
    movements.sort(
      (a, b) =>
        (a.date < b.date ? -1 : a.date > b.date ? 1 : 0) || StatementLineKinds.indexOf(a.kind) - StatementLineKinds.indexOf(b.kind) || a.order - b.order,
    );

    let opening = 0;
    let balance = 0;
    const lines: StatementLine[] = [];
    for (const { order: _order, ...movement } of movements) {
      balance = Money.round(balance + movement.debit - movement.credit);
      if (movement.date < from) {
        opening = balance;
        continue;
      }
      lines.push({ ...movement, balance });
    }

    return {
      from,
      to,
      openingBalance: opening,
      closingBalance: balance,
      lines,
      totals: {
        disbursed: Money.sum(
          lines.filter((l) => l.kind === "Disbursement"),
          (l) => l.debit,
        ),
        interestCharged: Money.sum(
          lines.filter((l) => l.kind === "Interest"),
          (l) => l.debit,
        ),
        paid: Money.sum(lines, (l) => l.credit),
      },
    };
  },

  describe(payment: StatementPayment): string {
    let label = payment.isSettlement ? "Early settlement" : "Payment";
    if (payment.reference !== null) {
      label += ` ${payment.reference}`;
    }
    let split = `interest ${Money.format(payment.interestPaid)}, capital ${Money.format(payment.capitalPaid)}`;
    if (payment.capitalPrepaid > 0) {
      split += `, overpayment ${Money.format(payment.capitalPrepaid)}`;
    }
    return `${label} (${split})`;
  },
};
