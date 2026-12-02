import { addDays, dateOf } from "../../domain/common/dates.js";
import { Loan } from "../../domain/loans/loan.js";
import { LoanTerms } from "../../domain/loans/loan-terms.js";
import { BorrowerEntity } from "../borrowers/borrower-service.js";
import { mapPage, type Paged } from "../common/paging.js";
import type { Clock } from "../common/ports.js";
import { parse } from "../common/validation.js";
import { found, type AppUnitOfWork, type Repositories } from "../repositories.js";
import {
  cancelLoanRequest,
  createLoanRequest,
  loanQuery,
  MaxDaysAheadForStartDate,
  previewSchedule,
  principalPerMonth,
  schedulePreviewQuery,
  storedSchedule,
  toLoanDto,
  toLoanSummary,
  updateLoanRequest,
  type LoanDto,
  type LoanSummaryDto,
  type ScheduleDto,
} from "./loan-contracts.js";

export const LoanEntity = Loan.EntityName;

export function loadLoan(tx: Repositories, id: number): Loan {
  return found(tx.loans.get(id), LoanEntity, id);
}

export class LoanService {
  readonly #uow: AppUnitOfWork;
  readonly #clock: Clock;

  constructor(uow: AppUnitOfWork, clock: Clock) {
    this.#uow = uow;
    this.#clock = clock;
  }

  list(input: unknown): Paged<LoanSummaryDto> {
    const filter = parse(loanQuery, input);
    return this.#uow.read((tx) => mapPage(tx.loans.list(filter), toLoanSummary));
  }

  get(id: number): LoanDto {
    return this.#uow.read((tx) => this.#toDto(tx, loadLoan(tx, id), tx.now));
  }

  create(actor: string, input: unknown): Promise<LoanDto> {
    const request = parse(createLoanRequest(this.#latestStart()), input, principalPerMonth);
    return this.#uow.write(actor, (tx) => {
      const borrower = found(tx.borrowers.get(request.borrowerId), BorrowerEntity, request.borrowerId);
      borrower.ensureCanBorrow();
      const terms = LoanTerms.create(request.principal, request.annualInterestRate, request.termMonths, request.startDate);
      const loan = tx.loans.add(Loan.create(borrower.id, terms, request.purpose, tx.actor, tx.now));
      tx.save();
      return toLoanDto(loan, borrower, dateOf(tx.now));
    });
  }

  update(actor: string, id: number, input: unknown): Promise<LoanDto> {
    const request = parse(updateLoanRequest(this.#latestStart()), input, principalPerMonth);
    return this.#uow.write(actor, (tx) => {
      const loan = loadLoan(tx, id);
      loan.changeTerms(LoanTerms.create(request.principal, request.annualInterestRate, request.termMonths, request.startDate), request.purpose);
      return this.#toDto(tx, loan, tx.now);
    });
  }

  /** Its borrower is active: one with a draft loan cannot be deactivated. */
  activate(actor: string, id: number): Promise<LoanDto> {
    return this.#uow.write(actor, (tx) => {
      const loan = loadLoan(tx, id);
      loan.activate(tx.actor, dateOf(tx.now), tx.now);
      return this.#toDto(tx, loan, tx.now);
    });
  }

  cancel(actor: string, id: number, input: unknown): Promise<LoanDto> {
    const request = parse(cancelLoanRequest, input);
    return this.#uow.write(actor, (tx) => {
      const loan = loadLoan(tx, id);
      loan.cancel(tx.actor, request.reason, tx.now);
      return this.#toDto(tx, loan, tx.now);
    });
  }

  schedule(id: number): ScheduleDto {
    return this.#uow.read((tx) => {
      const loan = loadLoan(tx, id);
      const today = dateOf(tx.now);
      return loan.instalments.length > 0 ? storedSchedule(loan, today) : previewSchedule(loan.terms, loan.id, today);
    });
  }

  preview(input: unknown): ScheduleDto {
    const request = parse(schedulePreviewQuery(this.#latestStart()), input, principalPerMonth);
    const terms = LoanTerms.create(request.principal, request.annualInterestRate, request.termMonths, request.startDate);
    return previewSchedule(terms, null, dateOf(this.#clock.now()));
  }

  #latestStart() {
    return addDays(dateOf(this.#clock.now()), MaxDaysAheadForStartDate);
  }

  #toDto(tx: Repositories, loan: Loan, now: Date): LoanDto {
    const borrower = found(tx.borrowers.get(loan.borrowerId), BorrowerEntity, loan.borrowerId);
    return toLoanDto(loan, borrower, dateOf(now));
  }
}
