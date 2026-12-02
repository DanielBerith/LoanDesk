import { z } from "zod";
import { dateProblem } from "../common/validation.js";
import type { DateOnly } from "../../domain/common/dates.js";
import { Money } from "../../domain/common/money.js";
import type { LoanStatus } from "../../domain/loans/loan.js";
import type { StatementLine, StatementTotals } from "../../domain/loans/loan-statement.js";
import { Payment } from "../../domain/loans/payment.js";
import { OverpaymentOptions, type OverpaymentOption } from "../../domain/loans/payment-allocator.js";
import type { SettlementQuote } from "../../domain/loans/settlement-calculator.js";
import { checkDateRange, number, object, oneOf, optionalDate, optionalText, pagingShape, query } from "../common/validation.js";
import { onOrBefore } from "../loans/loan-contracts.js";

export const MaxPaymentAmount = 100_000_000;
export const MaxQuoteDaysAhead = 90;

export const recordPaymentRequest = object({
  paymentDate: optionalDate(),
  amount: number({ min: 0, max: MaxPaymentAmount, decimals: Money.decimals }),
  reference: optionalText(Payment.ReferenceMaxLength),
  overpaymentOption: oneOf(OverpaymentOptions)
    .nullish()
    .transform((value) => value ?? null),
});

export const paymentQuery = z
  .object({ from: query.date(), to: query.date(), ...pagingShape })
  .superRefine((value, ctx) => checkDateRange(value.from, value.to, ctx, "to", "from"));

export function between(earliest: DateOnly, latest: DateOnly) {
  return (value: string | undefined, ctx: z.RefinementCtx) => {
    if (value !== undefined && dateProblem(value) === undefined && (value < earliest || value > latest)) {
      ctx.addIssue({ code: "custom", message: `Must be between ${earliest} and ${latest}.` });
    }
  };
}

export function settlementQuoteQuery(today: DateOnly, latest: DateOnly) {
  return z.object({ asOf: query.date().superRefine(between(today, latest)) });
}

export function statementQuery(today: DateOnly) {
  return z
    .object({ from: query.date(), to: query.date().superRefine(onOrBefore(today)) })
    .superRefine((value, ctx) => checkDateRange(value.from, value.to, ctx, "to", "from"));
}

export interface PaymentAllocationDto {
  instalmentNumber: number;
  interest: number;
  principal: number;
}

export interface PaymentDto {
  id: number;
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
  allocations: PaymentAllocationDto[];
}

export interface PaymentReceiptDto {
  payment: PaymentDto;
  loanStatus: LoanStatus;
  instalmentAmount: number;
  maturityDate: DateOnly | null;
  instalmentsRemaining: number;
  capitalOutstanding: number;
  arrearsAmount: number;
}

export interface SettlementQuoteDto {
  loanId: number;
  asOf: DateOnly;
  interestDue: number;
  capitalDue: number;
  capitalNotYetDue: number;
  accruedInterest: number;
  settlementAmount: number;
  interestWaived: number;
}

export interface LoanStatementDto {
  loanId: number;
  borrowerNumber: string;
  borrowerName: string;
  principal: number;
  annualInterestRate: number;
  status: LoanStatus;
  from: DateOnly;
  to: DateOnly;
  openingBalance: number;
  closingBalance: number;
  totals: StatementTotals;
  lines: StatementLine[];
}

export function toPaymentDto(payment: Payment): PaymentDto {
  return {
    id: payment.id,
    loanId: payment.loanId,
    paymentDate: payment.paymentDate,
    amount: payment.amount,
    reference: payment.reference,
    interestPaid: payment.interestPaid,
    principalPaid: payment.principalPaid,
    capitalPrepaid: payment.capitalPrepaid,
    isSettlement: payment.isSettlement,
    overpaymentOption: payment.overpaymentOption,
    recordedBy: payment.recordedBy,
    recordedAt: payment.recordedAt,
    allocations: payment.allocations.map((a) => ({ instalmentNumber: a.instalmentNumber, interest: a.interest, principal: a.principal })),
  };
}

export function toQuoteDto(loanId: number, quote: SettlementQuote): SettlementQuoteDto {
  return {
    loanId,
    asOf: quote.asOf,
    interestDue: quote.interestDue,
    capitalDue: quote.capitalDue,
    capitalNotYetDue: quote.capitalNotYetDue,
    accruedInterest: quote.accruedInterest,
    settlementAmount: quote.total,
    interestWaived: quote.interestWaived,
  };
}
