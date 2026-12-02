import { z } from "zod";
import type { Borrower } from "../../domain/borrowers/borrower.js";
import type { DateOnly } from "../../domain/common/dates.js";
import { Money } from "../../domain/common/money.js";
import { Amortisation, totalOf } from "../../domain/loans/amortisation.js";
import { ArrearsCalculator } from "../../domain/loans/arrears-calculator.js";
import { InstalmentPosition, type InstalmentState } from "../../domain/loans/instalment.js";
import { Loan, LoanStatuses, type LoanStatus } from "../../domain/loans/loan.js";
import { LoanTerms } from "../../domain/loans/loan-terms.js";
import {
  checkDateRange,
  date,
  dateProblem,
  id,
  integer,
  number,
  object,
  optionalText,
  pagingShape,
  query,
  text,
  type CrossCheck,
  type NumberRule,
} from "../common/validation.js";
import type { LoanListItem } from "../repositories.js";

export const MaxDaysAheadForStartDate = 366;

const principalRule: NumberRule = { min: 0, max: LoanTerms.MaxPrincipal, decimals: Money.decimals };
const rateRule: NumberRule = { min: 0, minInclusive: true, max: LoanTerms.MaxAnnualInterestRate, decimals: LoanTerms.InterestRateDecimals };
const filterAmountRule: NumberRule = { min: 0, minInclusive: true, max: LoanTerms.MaxPrincipal, decimals: Money.decimals };

export function onOrBefore(latest: DateOnly) {
  return (value: string | undefined, ctx: z.RefinementCtx) => {
    if (value !== undefined && dateProblem(value) === undefined && value > latest) {
      ctx.addIssue({ code: "custom", message: `Must be on or before ${latest}.` });
    }
  };
}

function numeric(value: unknown): number | undefined {
  if (typeof value === "number") {
    return Number.isFinite(value) ? value : undefined;
  }
  return typeof value === "string" && /^-?\d+(\.\d+)?$/.test(value.trim()) ? Number(value) : undefined;
}

/** Every instalment has to repay some capital, so the principal must cover at least 1.00 per month. */
export const principalPerMonth: CrossCheck = (raw, add) => {
  const principal = numeric(raw.principal);
  const term = numeric(raw.termMonths);
  if (principal === undefined || term === undefined || !Number.isInteger(term) || term < 1 || term > LoanTerms.MaxTermMonths) {
    return;
  }
  if (principal > 0 && principal < LoanTerms.MinPrincipalPerMonth * term) {
    add("principal", `Must be at least ${Money.format(LoanTerms.MinPrincipalPerMonth)} per month of the term.`);
  }
};

function termsShape(latestStart: DateOnly) {
  return {
    principal: number(principalRule),
    annualInterestRate: number(rateRule),
    termMonths: integer(1, LoanTerms.MaxTermMonths),
    startDate: date().superRefine(onOrBefore(latestStart)),
  };
}

export function createLoanRequest(latestStart: DateOnly) {
  return object({ borrowerId: id(), ...termsShape(latestStart), purpose: optionalText(Loan.PurposeMaxLength) });
}

export function updateLoanRequest(latestStart: DateOnly) {
  return object({ ...termsShape(latestStart), purpose: optionalText(Loan.PurposeMaxLength) });
}

export function schedulePreviewQuery(latestStart: DateOnly) {
  return z.object({
    principal: query.requiredNumber(principalRule),
    annualInterestRate: query.requiredNumber(rateRule),
    termMonths: query.requiredInteger(1, LoanTerms.MaxTermMonths),
    startDate: query.requiredDate().superRefine(onOrBefore(latestStart)),
  });
}

export const cancelLoanRequest = object({ reason: text(Loan.ReasonMaxLength) });

export const loanQuery = z
  .object({
    borrowerId: query.id(),
    status: query.oneOf(LoanStatuses),
    inArrears: query.boolean(),
    startedFrom: query.date(),
    startedTo: query.date(),
    minPrincipal: query.number(filterAmountRule),
    maxPrincipal: query.number(filterAmountRule),
    ...pagingShape,
  })
  .superRefine((value, ctx) => {
    checkDateRange(value.startedFrom, value.startedTo, ctx, "startedTo", "startedFrom");
    if (value.minPrincipal !== undefined && value.maxPrincipal !== undefined && value.maxPrincipal < value.minPrincipal) {
      ctx.addIssue({ code: "custom", message: "Must be at least minPrincipal.", path: ["maxPrincipal"] });
    }
  });

export interface LoanSummaryDto {
  id: number;
  borrowerId: number;
  borrowerNumber: string;
  borrowerName: string;
  principal: number;
  annualInterestRate: number;
  termMonths: number;
  startDate: DateOnly;
  status: LoanStatus;
  instalmentAmount: number;
  maturityDate: DateOnly | null;
  capitalOutstanding: number;
  arrearsSince: DateOnly | null;
}

export interface LoanBalanceDto {
  asOf: DateOnly;
  totalPaid: number;
  interestPaid: number;
  capitalPaid: number;
  capitalOutstanding: number;
  arrearsAmount: number;
  daysInArrears: number;
  instalmentsInArrears: number;
  instalmentsPaid: number;
  instalmentsRemaining: number;
  nextDueDate: DateOnly | null;
  nextAmountDue: number | null;
  lastPaymentDate: DateOnly | null;
}

export interface LoanDto {
  id: number;
  borrowerId: number;
  borrowerNumber: string;
  borrowerName: string;
  principal: number;
  annualInterestRate: number;
  termMonths: number;
  startDate: DateOnly;
  purpose: string | null;
  status: LoanStatus;
  allowedTransitions: LoanStatus[];
  instalmentAmount: number;
  maturityDate: DateOnly | null;
  balance: LoanBalanceDto | null;
  arrearsSince: DateOnly | null;
  createdBy: string;
  createdAt: Date;
  activatedBy: string | null;
  activatedAt: Date | null;
  settledOn: DateOnly | null;
  cancelledBy: string | null;
  cancelledAt: Date | null;
  cancellationReason: string | null;
}

export interface InstalmentDto {
  number: number;
  dueDate: DateOnly;
  principal: number;
  interest: number;
  total: number;
  principalPaid: number;
  interestPaid: number;
  outstanding: number;
  paidOn: DateOnly | null;
  state: InstalmentState;
}

export interface ScheduleDto {
  loanId: number | null;
  principal: number;
  annualInterestRate: number;
  termMonths: number;
  startDate: DateOnly;
  instalmentAmount: number;
  totalInterest: number;
  totalRepayable: number;
  maturityDate: DateOnly | null;
  instalments: InstalmentDto[];
}

export function toLoanSummary({ loan, borrowerNumber, borrowerName }: LoanListItem): LoanSummaryDto {
  return {
    id: loan.id,
    borrowerId: loan.borrowerId,
    borrowerNumber,
    borrowerName,
    principal: loan.principal,
    annualInterestRate: loan.annualInterestRate,
    termMonths: loan.termMonths,
    startDate: loan.startDate,
    status: loan.status,
    instalmentAmount: loan.instalmentAmount,
    maturityDate: loan.maturityDate,
    capitalOutstanding: loan.capitalOutstanding,
    arrearsSince: loan.arrearsSince,
  };
}

export function loanBalance(loan: Loan, today: DateOnly): LoanBalanceDto {
  const positions = loan.positions;
  const arrears = ArrearsCalculator.assess(positions, today);
  const next = positions.find((p) => !p.isPaid && p.dueDate >= today);
  return {
    asOf: today,
    totalPaid: loan.totalPaid,
    interestPaid: loan.interestPaid,
    capitalPaid: loan.capitalPaid,
    capitalOutstanding: loan.capitalOutstanding,
    arrearsAmount: arrears.amount,
    daysInArrears: arrears.daysInArrears,
    instalmentsInArrears: arrears.instalmentsInArrears,
    instalmentsPaid: positions.filter((p) => p.isPaid).length,
    instalmentsRemaining: positions.filter((p) => !p.isPaid).length,
    nextDueDate: next?.dueDate ?? null,
    nextAmountDue: next?.outstanding ?? null,
    lastPaymentDate: loan.lastPaymentDate,
  };
}

export function toLoanDto(loan: Loan, borrower: Borrower, today: DateOnly): LoanDto {
  return {
    id: loan.id,
    borrowerId: loan.borrowerId,
    borrowerNumber: borrower.borrowerNumber,
    borrowerName: borrower.displayName,
    principal: loan.principal,
    annualInterestRate: loan.annualInterestRate,
    termMonths: loan.termMonths,
    startDate: loan.startDate,
    purpose: loan.purpose,
    status: loan.status,
    allowedTransitions: loan.allowedTransitions,
    instalmentAmount: loan.instalmentAmount,
    maturityDate: loan.maturityDate,
    balance: loan.status === "Active" || loan.status === "Settled" ? loanBalance(loan, today) : null,
    arrearsSince: loan.arrearsSince,
    createdBy: loan.createdBy,
    createdAt: loan.createdAt,
    activatedBy: loan.activatedBy,
    activatedAt: loan.activatedAt,
    settledOn: loan.settledOn,
    cancelledBy: loan.cancelledBy,
    cancelledAt: loan.cancelledAt,
    cancellationReason: loan.cancellationReason,
  };
}

export function storedSchedule(loan: Loan, today: DateOnly): ScheduleDto {
  const instalments = loan.instalments.map((i): InstalmentDto => {
    const p = i.position;
    return {
      number: p.number,
      dueDate: p.dueDate,
      principal: p.principalDue,
      interest: p.interestDue,
      total: p.totalDue,
      principalPaid: p.principalPaid,
      interestPaid: p.interestPaid,
      outstanding: p.outstanding,
      paidOn: i.paidOn,
      state: p.stateOn(today),
    };
  });
  const totalInterest = Money.sum(instalments, (i) => i.interest);
  return {
    loanId: loan.id,
    principal: loan.principal,
    annualInterestRate: loan.annualInterestRate,
    termMonths: loan.termMonths,
    startDate: loan.startDate,
    instalmentAmount: loan.instalmentAmount,
    totalInterest,
    totalRepayable: Money.round(loan.principal + totalInterest),
    maturityDate: loan.maturityDate,
    instalments,
  };
}

export function previewSchedule(terms: LoanTerms, loanId: number | null, today: DateOnly): ScheduleDto {
  const schedule = Amortisation.schedule(terms);
  const summary = Amortisation.summarise(schedule);
  return {
    loanId,
    principal: terms.principal,
    annualInterestRate: terms.annualInterestRate,
    termMonths: terms.termMonths,
    startDate: terms.startDate,
    instalmentAmount: Amortisation.instalment(terms.principal, terms.monthlyRate, terms.termMonths),
    totalInterest: summary.totalInterest,
    totalRepayable: summary.totalRepayable,
    maturityDate: summary.lastDueDate,
    instalments: schedule.map((s) => ({
      number: s.number,
      dueDate: s.dueDate,
      principal: s.principal,
      interest: s.interest,
      total: totalOf(s),
      principalPaid: 0,
      interestPaid: 0,
      outstanding: totalOf(s),
      paidOn: null,
      state: new InstalmentPosition(s.number, s.dueDate, s.principal, s.interest).stateOn(today),
    })),
  };
}
