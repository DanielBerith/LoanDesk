import { expect } from "vitest";
import { Borrower } from "../../../src/domain/borrowers/borrower.js";
import type { DateOnly } from "../../../src/domain/common/dates.js";
import { BusinessRuleError } from "../../../src/domain/common/errors.js";
import { InstalmentPosition } from "../../../src/domain/loans/instalment.js";
import { Loan } from "../../../src/domain/loans/loan.js";
import { LoanTerms } from "../../../src/domain/loans/loan-terms.js";
import type { Payment } from "../../../src/domain/loans/payment.js";
import type { OverpaymentOption } from "../../../src/domain/loans/payment-allocator.js";

export const Now = new Date("2026-03-16T09:00:00Z");
export const Today: DateOnly = "2026-03-16";
export const Start: DateOnly = "2025-01-15";

export function borrower(id = 1, active = true): Borrower {
  const number = String(id).padStart(3, "0");
  const created = Borrower.create(`B${number}`, `Borrower ${number}`, `borrower${id}@example.com`, Now);
  created.assignId(id);
  if (!active) {
    created.deactivate(0);
  }
  return created;
}

export interface TermsInput {
  principal?: number;
  rate?: number;
  term?: number;
  start?: DateOnly;
}

export function terms(input: TermsInput = {}): LoanTerms {
  return LoanTerms.create(input.principal ?? 12_000, input.rate ?? 12, input.term ?? 12, input.start ?? Start);
}

export function draft(input: TermsInput & { id?: number } = {}): Loan {
  const loan = Loan.create(1, terms(input), "Sample purpose", "officer1", Now);
  loan.assignId(input.id ?? 1);
  return loan;
}

/** A loan of 12,000 at 12% over 12 months from 15 January 2025, activated and with no payments. */
export function active(input: TermsInput & { id?: number } = {}): Loan {
  const loan = draft(input);
  loan.activate("officer1", Today, Now);
  loan.clearEvents();
  return loan;
}

export function pay(loan: Loan, date: DateOnly, amount: number, option: OverpaymentOption = "ReduceTerm", reference: string | null = null): Payment {
  return loan.recordPayment({ paymentDate: date, amount, reference, overpaymentOption: option, recordedBy: "cashier1" }, Today, Now);
}

export function payInstalments(loan: Loan, last: number): void {
  for (const instalment of loan.positions.filter((p) => p.number <= last && !p.isPaid)) {
    pay(loan, instalment.dueDate, instalment.outstanding);
  }
}

export function position(number: number, dueDate: DateOnly, principal: number, interest: number, principalPaid = 0, interestPaid = 0): InstalmentPosition {
  return new InstalmentPosition(number, dueDate, principal, interest, principalPaid, interestPaid);
}

export function ruleError(act: () => unknown): BusinessRuleError {
  try {
    act();
  } catch (error) {
    expect(error).toBeInstanceOf(BusinessRuleError);
    return error as BusinessRuleError;
  }
  throw new Error("Expected a business rule error.");
}
