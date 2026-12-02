import type { Borrower } from "../domain/borrowers/borrower.js";
import type { DateOnly } from "../domain/common/dates.js";
import { NotFoundError } from "../domain/common/errors.js";
import type { Loan, LoanStatus } from "../domain/loans/loan.js";
import type { Payment } from "../domain/loans/payment.js";
import type { ServicingRun, ServicingTrigger } from "../domain/servicing/servicing-run.js";
import type { AuditRepositories } from "./audit/audit-service.js";
import type { PageRequest, Paged } from "./common/paging.js";
import type { UnitOfWork } from "./common/ports.js";

export interface BorrowerFilter extends PageRequest {
  search?: string | undefined;
  isActive?: boolean | undefined;
}

export interface BorrowerRepository {
  get(id: number): Borrower | undefined;
  numberTaken(borrowerNumber: string): boolean;
  emailTaken(email: string, exceptBorrowerId: number | null): boolean;
  list(filter: BorrowerFilter): Paged<Borrower>;
  add(borrower: Borrower): Borrower;
}

export interface LoanFilter extends PageRequest {
  borrowerId?: number | undefined;
  status?: LoanStatus | undefined;
  inArrears?: boolean | undefined;
  startedFrom?: DateOnly | undefined;
  startedTo?: DateOnly | undefined;
  minPrincipal?: number | undefined;
  maxPrincipal?: number | undefined;
}

export interface LoanListItem {
  loan: Loan;
  borrowerNumber: string;
  borrowerName: string;
}

export interface LoanRepository {
  get(id: number): Loan | undefined;
  exists(id: number): boolean;
  /** Latest start date first. */
  list(filter: LoanFilter): Paged<LoanListItem>;
  active(borrowerId?: number): Loan[];
  /** Draft and active loans of the borrower. */
  openCount(borrowerId: number): number;
  add(loan: Loan): Loan;
}

export interface PaymentFilter extends PageRequest {
  from?: DateOnly | undefined;
  to?: DateOnly | undefined;
}

export interface PaymentRepository {
  get(loanId: number, paymentId: number): Payment | undefined;
  /** Latest payment date first. */
  list(loanId: number, filter: PaymentFilter): Paged<Payment>;
  ofLoan(loanId: number): Payment[];
  referenceUsed(loanId: number, reference: string): boolean;
  add(payment: Payment): Payment;
}

export interface ServicingRunFilter extends PageRequest {
  from?: DateOnly | undefined;
  to?: DateOnly | undefined;
  trigger?: ServicingTrigger | undefined;
}

export interface ServicingRunRepository {
  get(id: number): ServicingRun | undefined;
  list(filter: ServicingRunFilter): Paged<ServicingRun>;
  hasRun(date: DateOnly, trigger: ServicingTrigger): boolean;
  add(run: ServicingRun): ServicingRun;
}

export interface Repositories extends AuditRepositories {
  borrowers: BorrowerRepository;
  loans: LoanRepository;
  payments: PaymentRepository;
  servicingRuns: ServicingRunRepository;
}

export type AppUnitOfWork = UnitOfWork<Repositories>;

export function found<T>(value: T | undefined, entityName: string, id: number): T {
  if (value === undefined) {
    throw new NotFoundError(entityName, id);
  }
  return value;
}
