import { addDays, dateOf, maxDate } from "../../domain/common/dates.js";
import { BusinessRuleError, NotFoundError } from "../../domain/common/errors.js";
import { LoanStatementBuilder } from "../../domain/loans/loan-statement.js";
import { BorrowerEntity } from "../borrowers/borrower-service.js";
import { ConflictError } from "../common/errors.js";
import { mapPage, type Paged } from "../common/paging.js";
import type { Clock } from "../common/ports.js";
import { parse } from "../common/validation.js";
import { LoanEntity, loadLoan } from "../loans/loan-service.js";
import { found, type AppUnitOfWork, type Repositories } from "../repositories.js";
import {
  MaxQuoteDaysAhead,
  paymentQuery,
  recordPaymentRequest,
  settlementQuoteQuery,
  statementQuery,
  toPaymentDto,
  toQuoteDto,
  type LoanStatementDto,
  type PaymentDto,
  type PaymentReceiptDto,
  type SettlementQuoteDto,
} from "./payment-contracts.js";

export const PaymentEntity = "Payment";

export class PaymentService {
  readonly #uow: AppUnitOfWork;
  readonly #clock: Clock;

  constructor(uow: AppUnitOfWork, clock: Clock) {
    this.#uow = uow;
    this.#clock = clock;
  }

  record(actor: string, loanId: number, input: unknown): Promise<PaymentReceiptDto> {
    const request = parse(recordPaymentRequest, input);
    return this.#uow.write(actor, (tx) => {
      const loan = loadLoan(tx, loanId);
      const reference = request.reference;
      if (reference !== null && tx.payments.referenceUsed(loanId, reference)) {
        throw new ConflictError(`A payment with reference ${reference} has already been recorded for loan ${loanId}.`);
      }
      const today = dateOf(tx.now);
      const payment = loan.recordPayment(
        {
          paymentDate: request.paymentDate ?? today,
          amount: request.amount,
          reference,
          overpaymentOption: request.overpaymentOption ?? "ReduceTerm",
          recordedBy: tx.actor,
        },
        today,
        tx.now,
      );
      tx.payments.add(payment);
      tx.save();
      return {
        payment: toPaymentDto(payment),
        loanStatus: loan.status,
        instalmentAmount: loan.instalmentAmount,
        maturityDate: loan.maturityDate,
        instalmentsRemaining: loan.positions.filter((p) => !p.isPaid).length,
        capitalOutstanding: loan.capitalOutstanding,
        arrearsAmount: loan.arrearsOn(today).amount,
      };
    });
  }

  list(loanId: number, input: unknown): Paged<PaymentDto> {
    const filter = parse(paymentQuery, input);
    return this.#uow.read((tx) => {
      ensureLoanExists(tx, loanId);
      return mapPage(tx.payments.list(loanId, filter), toPaymentDto);
    });
  }

  get(loanId: number, paymentId: number): PaymentDto {
    return this.#uow.read((tx) => {
      ensureLoanExists(tx, loanId);
      return toPaymentDto(found(tx.payments.get(loanId, paymentId), PaymentEntity, paymentId));
    });
  }

  /** What it would cost to repay the loan in full on a date from today up to 90 days ahead. */
  quote(loanId: number, input: unknown): SettlementQuoteDto {
    const today = dateOf(this.#clock.now());
    const request = parse(settlementQuoteQuery(today, addDays(today, MaxQuoteDaysAhead)), input);
    return this.#uow.read((tx) => {
      const loan = loadLoan(tx, loanId);
      return toQuoteDto(loan.id, loan.quoteSettlement(request.asOf ?? today));
    });
  }

  statement(loanId: number, input: unknown): LoanStatementDto {
    const today = dateOf(this.#clock.now());
    const request = parse(statementQuery(today), input);
    return this.#uow.read((tx) => {
      const loan = loadLoan(tx, loanId);
      if (loan.status !== "Active" && loan.status !== "Settled") {
        throw new BusinessRuleError("loan_not_activated", `Loan ${loan.id} is ${loan.status} and has no statement.`);
      }
      const borrower = found(tx.borrowers.get(loan.borrowerId), BorrowerEntity, loan.borrowerId);
      const payments = tx.payments.ofLoan(loanId).map((p) => ({
        paymentId: p.id,
        paymentDate: p.paymentDate,
        amount: p.amount,
        interestPaid: p.interestPaid,
        capitalPaid: p.principalPaid,
        capitalPrepaid: p.capitalPrepaid,
        isSettlement: p.isSettlement,
        reference: p.reference,
      }));
      const from = request.from ?? loan.startDate;
      const to = request.to ?? maxDate(today, from);
      const statement = LoanStatementBuilder.build(loan.principal, loan.startDate, loan.positions, payments, from, to);
      return {
        loanId: loan.id,
        borrowerNumber: borrower.borrowerNumber,
        borrowerName: borrower.displayName,
        principal: loan.principal,
        annualInterestRate: loan.annualInterestRate,
        status: loan.status,
        from: statement.from,
        to: statement.to,
        openingBalance: statement.openingBalance,
        closingBalance: statement.closingBalance,
        totals: statement.totals,
        lines: statement.lines,
      };
    });
  }
}

function ensureLoanExists(tx: Repositories, loanId: number): void {
  if (!tx.loans.exists(loanId)) {
    throw new NotFoundError(LoanEntity, loanId);
  }
}
