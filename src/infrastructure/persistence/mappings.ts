import { Borrower } from "../../domain/borrowers/borrower.js";
import { Instalment } from "../../domain/loans/instalment.js";
import { Loan, type LoanStatus } from "../../domain/loans/loan.js";
import { Payment, PaymentAllocation } from "../../domain/loans/payment.js";
import type { OverpaymentOption } from "../../domain/loans/payment-allocator.js";
import { ServicingRun, type ServicingTrigger } from "../../domain/servicing/servicing-run.js";
import type { AggregateMapping, ChildMapping } from "./change-tracker.js";
import { borrowers, instalments, loans, paymentAllocations, payments, servicingRuns } from "./schema.js";

type BorrowerRow = typeof borrowers.$inferSelect;
type LoanRow = typeof loans.$inferSelect;
type InstalmentRow = typeof instalments.$inferSelect;
type PaymentRow = typeof payments.$inferSelect;
type AllocationRow = typeof paymentAllocations.$inferSelect;
type RunRow = typeof servicingRuns.$inferSelect;

function iso(moment: Date | null): string | null {
  return moment === null ? null : moment.toISOString();
}

function moment(value: string | null): Date | null {
  return value === null ? null : new Date(value);
}

export const borrowerMapping: AggregateMapping<Borrower> = {
  entityType: "Borrower",
  table: borrowers,
  row: (b) => ({
    borrowerNumber: b.borrowerNumber,
    displayName: b.displayName,
    email: b.email,
    isActive: b.isActive,
    createdAt: b.createdAt.toISOString(),
  }),
};

export function restoreBorrower(row: BorrowerRow): Borrower {
  return Borrower.restore({ ...row, createdAt: new Date(row.createdAt) });
}

const instalmentMapping: ChildMapping<Loan> = {
  entityType: "Instalment",
  table: instalments,
  rows: (loan) =>
    loan.instalments.map((i) => ({
      entity: i,
      row: {
        loanId: loan.id,
        number: i.number,
        dueDate: i.dueDate,
        principalDue: i.principalDue,
        interestDue: i.interestDue,
        principalPaid: i.principalPaid,
        interestPaid: i.interestPaid,
        paidOn: i.paidOn,
        dueNoticeRaised: i.dueNoticeRaised,
      },
    })),
};

export const loanMapping: AggregateMapping<Loan> = {
  entityType: "Loan",
  table: loans,
  row: (l) => ({
    borrowerId: l.borrowerId,
    principal: l.principal,
    annualInterestRate: l.annualInterestRate,
    termMonths: l.termMonths,
    startDate: l.startDate,
    purpose: l.purpose,
    status: l.status,
    instalmentAmount: l.instalmentAmount,
    maturityDate: l.maturityDate,
    totalPaid: l.totalPaid,
    interestPaid: l.interestPaid,
    capitalPaid: l.capitalPaid,
    lastPaymentDate: l.lastPaymentDate,
    arrearsSince: l.arrearsSince,
    createdBy: l.createdBy,
    createdAt: l.createdAt.toISOString(),
    activatedBy: l.activatedBy,
    activatedAt: iso(l.activatedAt),
    settledOn: l.settledOn,
    cancelledBy: l.cancelledBy,
    cancelledAt: iso(l.cancelledAt),
    cancellationReason: l.cancellationReason,
  }),
  children: [instalmentMapping],
};

export function restoreLoan(row: LoanRow, instalmentRows: readonly InstalmentRow[]): Loan {
  return Loan.restore(
    {
      ...row,
      status: row.status as LoanStatus,
      createdAt: new Date(row.createdAt),
      activatedAt: moment(row.activatedAt),
      cancelledAt: moment(row.cancelledAt),
    },
    instalmentRows.map((i) => Instalment.restore(i)),
  );
}

const allocationMapping: ChildMapping<Payment> = {
  entityType: "PaymentAllocation",
  table: paymentAllocations,
  rows: (payment) =>
    payment.allocations.map((a) => ({
      entity: a,
      row: { paymentId: payment.id, instalmentNumber: a.instalmentNumber, interest: a.interest, principal: a.principal },
    })),
};

export const paymentMapping: AggregateMapping<Payment> = {
  entityType: "Payment",
  table: payments,
  row: (p) => ({
    loanId: p.loanId,
    paymentDate: p.paymentDate,
    amount: p.amount,
    reference: p.reference,
    interestPaid: p.interestPaid,
    principalPaid: p.principalPaid,
    capitalPrepaid: p.capitalPrepaid,
    isSettlement: p.isSettlement,
    overpaymentOption: p.overpaymentOption,
    recordedBy: p.recordedBy,
    recordedAt: p.recordedAt.toISOString(),
  }),
  children: [allocationMapping],
};

export function restorePayment(row: PaymentRow, allocationRows: readonly AllocationRow[]): Payment {
  return Payment.restore(
    { ...row, overpaymentOption: row.overpaymentOption as OverpaymentOption | null, recordedAt: new Date(row.recordedAt) },
    allocationRows.map((a) => new PaymentAllocation(a.id, a.instalmentNumber, a.interest, a.principal)),
  );
}

export const runMapping: AggregateMapping<ServicingRun> = {
  entityType: "ServicingRun",
  table: servicingRuns,
  row: (r) => ({ runDate: r.runDate, trigger: r.trigger, runBy: r.runBy, ranAt: r.ranAt.toISOString(), ...r.summary }),
};

export function restoreRun(row: RunRow): ServicingRun {
  return ServicingRun.restore({ ...row, trigger: row.trigger as ServicingTrigger, ranAt: new Date(row.ranAt) });
}
