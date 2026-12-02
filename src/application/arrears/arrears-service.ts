import { z } from "zod";
import { addDays, dateOf, type DateOnly } from "../../domain/common/dates.js";
import { Money } from "../../domain/common/money.js";
import { ArrearsBuckets, ArrearsCalculator, type ArrearsBucket } from "../../domain/loans/arrears-calculator.js";
import { pageOf, type Paged } from "../common/paging.js";
import type { Clock } from "../common/ports.js";
import { pagingShape, parse, query } from "../common/validation.js";
import { between } from "../payments/payment-contracts.js";
import type { AppUnitOfWork } from "../repositories.js";

export const MaxDaysAhead = 366;

export function arrearsQuery(today: DateOnly) {
  return z.object({
    asOf: query.date().superRefine(between(today, addDays(today, MaxDaysAhead))),
    minDaysInArrears: query.integer(1, 100_000),
    bucket: query.oneOf(ArrearsBuckets),
    borrowerId: query.id(),
    ...pagingShape,
  });
}

export interface ArrearsLoanDto {
  loanId: number;
  borrowerId: number;
  borrowerNumber: string;
  borrowerName: string;
  instalmentAmount: number;
  capitalOutstanding: number;
  arrearsAmount: number;
  interestInArrears: number;
  capitalInArrears: number;
  instalmentsInArrears: number;
  oldestDueDate: DateOnly;
  daysInArrears: number;
  bucket: ArrearsBucket;
  lastPaymentDate: DateOnly | null;
}

export interface ArrearsBucketDto {
  bucket: ArrearsBucket;
  loans: number;
  amount: number;
}

export interface ArrearsReportDto {
  asOf: DateOnly;
  loansInArrears: number;
  totalInArrears: number;
  buckets: ArrearsBucketDto[];
  loans: Paged<ArrearsLoanDto>;
}

/** Active loans past due, most days behind first. A later asOf shows what will be overdue if nothing is paid. */
export class ArrearsService {
  readonly #uow: AppUnitOfWork;
  readonly #clock: Clock;

  constructor(uow: AppUnitOfWork, clock: Clock) {
    this.#uow = uow;
    this.#clock = clock;
  }

  report(input: unknown): ArrearsReportDto {
    const today = dateOf(this.#clock.now());
    const request = parse(arrearsQuery(today), input);
    const asOf = request.asOf ?? today;
    const range = request.bucket === undefined ? { minDays: 1, maxDays: Number.MAX_SAFE_INTEGER } : ArrearsCalculator.daysIn(request.bucket);
    const minDays = Math.max(range.minDays, request.minDaysInArrears ?? 1);

    const inArrears = this.#uow.read((tx) => {
      const items: ArrearsLoanDto[] = [];
      for (const loan of tx.loans.active(request.borrowerId)) {
        const status = loan.arrearsOn(asOf);
        if (!status.isInArrears || status.daysInArrears < minDays || status.daysInArrears > range.maxDays) {
          continue;
        }
        const borrower = tx.borrowers.get(loan.borrowerId);
        items.push({
          loanId: loan.id,
          borrowerId: loan.borrowerId,
          borrowerNumber: borrower?.borrowerNumber ?? "",
          borrowerName: borrower?.displayName ?? "",
          instalmentAmount: loan.instalmentAmount,
          capitalOutstanding: loan.capitalOutstanding,
          arrearsAmount: status.amount,
          interestInArrears: status.interestInArrears,
          capitalInArrears: status.capitalInArrears,
          instalmentsInArrears: status.instalmentsInArrears,
          oldestDueDate: status.oldestDueDate as DateOnly,
          daysInArrears: status.daysInArrears,
          bucket: status.bucket as ArrearsBucket,
          lastPaymentDate: loan.lastPaymentDate,
        });
      }
      return items;
    });

    inArrears.sort((a, b) => b.daysInArrears - a.daysInArrears || b.arrearsAmount - a.arrearsAmount || a.loanId - b.loanId);
    return {
      asOf,
      loansInArrears: inArrears.length,
      totalInArrears: Money.sum(inArrears, (a) => a.arrearsAmount),
      buckets: ArrearsBuckets.map((bucket) => {
        const inBucket = inArrears.filter((a) => a.bucket === bucket);
        return { bucket, loans: inBucket.length, amount: Money.sum(inBucket, (a) => a.arrearsAmount) };
      }),
      loans: pageOf(inArrears, request),
    };
  }
}
