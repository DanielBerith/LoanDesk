import { and, asc, desc, eq, gte, inArray, isNotNull, isNull, lte, ne, or, type SQL } from "drizzle-orm";
import { paged, pageWindow, type Paged } from "../../application/common/paging.js";
import type {
  BorrowerFilter,
  BorrowerRepository,
  LoanFilter,
  LoanListItem,
  LoanRepository,
  PaymentFilter,
  PaymentRepository,
  Repositories,
  ServicingRunFilter,
  ServicingRunRepository,
} from "../../application/repositories.js";
import type { Borrower } from "../../domain/borrowers/borrower.js";
import type { DateOnly } from "../../domain/common/dates.js";
import type { Loan } from "../../domain/loans/loan.js";
import type { Payment } from "../../domain/loans/payment.js";
import type { ServicingRun, ServicingTrigger } from "../../domain/servicing/servicing-run.js";
import { SqliteAuditRepository } from "./audit-repository.js";
import {
  borrowerMapping,
  loanMapping,
  paymentMapping,
  restoreBorrower,
  restoreLoan,
  restorePayment,
  restoreRun,
  runMapping,
} from "./mappings.js";
import { contains, countRows, groupBy, Repository } from "./repository.js";
import { borrowers, instalments, loans, paymentAllocations, payments, servicingRuns } from "./schema.js";
import type { RepositoryContext } from "./unit-of-work.js";

type LoanRow = typeof loans.$inferSelect;
type PaymentRow = typeof payments.$inferSelect;

function where(conditions: (SQL | undefined)[]): SQL | undefined {
  const present = conditions.filter((c): c is SQL => c !== undefined);
  return present.length > 0 ? and(...present) : undefined;
}

export class SqliteBorrowerRepository extends Repository<Borrower> implements BorrowerRepository {
  protected readonly mapping = borrowerMapping;

  get(id: number): Borrower | undefined {
    const row = this.db.select().from(borrowers).where(eq(borrowers.id, id)).get();
    return row ? this.loaded(row.id, () => restoreBorrower(row)) : undefined;
  }

  numberTaken(borrowerNumber: string): boolean {
    return countRows(this.db, borrowers, eq(borrowers.borrowerNumber, borrowerNumber)) > 0;
  }

  emailTaken(email: string, exceptBorrowerId: number | null): boolean {
    const filter = where([eq(borrowers.email, email), exceptBorrowerId === null ? undefined : ne(borrowers.id, exceptBorrowerId)]);
    return countRows(this.db, borrowers, filter) > 0;
  }

  list(filter: BorrowerFilter): Paged<Borrower> {
    const search = filter.search;
    const condition = where([
      search ? or(contains(borrowers.displayName, search), contains(borrowers.borrowerNumber, search), contains(borrowers.email, search)) : undefined,
      filter.isActive === undefined ? undefined : eq(borrowers.isActive, filter.isActive),
    ]);
    const { page, size, offset } = pageWindow(filter);
    const rows = this.db.select().from(borrowers).where(condition).orderBy(asc(borrowers.borrowerNumber)).limit(size).offset(offset).all();
    const items = rows.map((row) => this.loaded(row.id, () => restoreBorrower(row)));
    return paged(items, page, size, countRows(this.db, borrowers, condition));
  }
}

export class SqliteLoanRepository extends Repository<Loan> implements LoanRepository {
  protected readonly mapping = loanMapping;

  get(id: number): Loan | undefined {
    const row = this.db.select().from(loans).where(eq(loans.id, id)).get();
    return row ? this.#restore([row])[0] : undefined;
  }

  exists(id: number): boolean {
    return countRows(this.db, loans, eq(loans.id, id)) > 0;
  }

  list(filter: LoanFilter): Paged<LoanListItem> {
    const condition = where([
      filter.borrowerId === undefined ? undefined : eq(loans.borrowerId, filter.borrowerId),
      filter.status === undefined ? undefined : eq(loans.status, filter.status),
      filter.inArrears === undefined ? undefined : filter.inArrears ? isNotNull(loans.arrearsSince) : isNull(loans.arrearsSince),
      filter.startedFrom ? gte(loans.startDate, filter.startedFrom) : undefined,
      filter.startedTo ? lte(loans.startDate, filter.startedTo) : undefined,
      filter.minPrincipal === undefined ? undefined : gte(loans.principal, filter.minPrincipal),
      filter.maxPrincipal === undefined ? undefined : lte(loans.principal, filter.maxPrincipal),
    ]);
    const { page, size, offset } = pageWindow(filter);
    const rows = this.db
      .select({ loan: loans, borrowerNumber: borrowers.borrowerNumber, borrowerName: borrowers.displayName })
      .from(loans)
      .innerJoin(borrowers, eq(borrowers.id, loans.borrowerId))
      .where(condition)
      .orderBy(desc(loans.startDate), desc(loans.id))
      .limit(size)
      .offset(offset)
      .all();
    const restored = this.#restore(rows.map((r) => r.loan));
    const items = rows.map((r, i) => ({ loan: restored[i] as Loan, borrowerNumber: r.borrowerNumber, borrowerName: r.borrowerName }));
    return paged(items, page, size, countRows(this.db, loans, condition));
  }

  active(borrowerId?: number): Loan[] {
    const condition = where([eq(loans.status, "Active"), borrowerId === undefined ? undefined : eq(loans.borrowerId, borrowerId)]);
    return this.#restore(this.db.select().from(loans).where(condition).orderBy(asc(loans.id)).all());
  }

  openCount(borrowerId: number): number {
    return countRows(this.db, loans, and(eq(loans.borrowerId, borrowerId), inArray(loans.status, ["Draft", "Active"])));
  }

  #restore(rows: readonly LoanRow[]): Loan[] {
    if (rows.length === 0) {
      return [];
    }
    const ids = rows.map((r) => r.id);
    const byLoan = groupBy(
      this.db.select().from(instalments).where(inArray(instalments.loanId, ids)).orderBy(asc(instalments.number)).all(),
      (i) => i.loanId,
    );
    return rows.map((row) => this.loaded(row.id, () => restoreLoan(row, byLoan.get(row.id) ?? [])));
  }
}

export class SqlitePaymentRepository extends Repository<Payment> implements PaymentRepository {
  protected readonly mapping = paymentMapping;

  get(loanId: number, paymentId: number): Payment | undefined {
    const row = this.db
      .select()
      .from(payments)
      .where(and(eq(payments.loanId, loanId), eq(payments.id, paymentId)))
      .get();
    return row ? this.#restore([row])[0] : undefined;
  }

  list(loanId: number, filter: PaymentFilter): Paged<Payment> {
    const condition = where([
      eq(payments.loanId, loanId),
      filter.from ? gte(payments.paymentDate, filter.from) : undefined,
      filter.to ? lte(payments.paymentDate, filter.to) : undefined,
    ]);
    const { page, size, offset } = pageWindow(filter);
    const rows = this.db.select().from(payments).where(condition).orderBy(desc(payments.paymentDate), desc(payments.id)).limit(size).offset(offset).all();
    return paged(this.#restore(rows), page, size, countRows(this.db, payments, condition));
  }

  ofLoan(loanId: number): Payment[] {
    return this.#restore(this.db.select().from(payments).where(eq(payments.loanId, loanId)).orderBy(asc(payments.id)).all());
  }

  referenceUsed(loanId: number, reference: string): boolean {
    return countRows(this.db, payments, and(eq(payments.loanId, loanId), eq(payments.reference, reference))) > 0;
  }

  #restore(rows: readonly PaymentRow[]): Payment[] {
    if (rows.length === 0) {
      return [];
    }
    const byPayment = groupBy(
      this.db
        .select()
        .from(paymentAllocations)
        .where(
          inArray(
            paymentAllocations.paymentId,
            rows.map((r) => r.id),
          ),
        )
        .all(),
      (a) => a.paymentId,
    );
    return rows.map((row) => this.loaded(row.id, () => restorePayment(row, byPayment.get(row.id) ?? [])));
  }
}

export class SqliteServicingRunRepository extends Repository<ServicingRun> implements ServicingRunRepository {
  protected readonly mapping = runMapping;

  get(id: number): ServicingRun | undefined {
    const row = this.db.select().from(servicingRuns).where(eq(servicingRuns.id, id)).get();
    return row ? this.loaded(row.id, () => restoreRun(row)) : undefined;
  }

  list(filter: ServicingRunFilter): Paged<ServicingRun> {
    const condition = where([
      filter.from ? gte(servicingRuns.runDate, filter.from) : undefined,
      filter.to ? lte(servicingRuns.runDate, filter.to) : undefined,
      filter.trigger === undefined ? undefined : eq(servicingRuns.trigger, filter.trigger),
    ]);
    const { page, size, offset } = pageWindow(filter);
    const rows = this.db.select().from(servicingRuns).where(condition).orderBy(desc(servicingRuns.id)).limit(size).offset(offset).all();
    const items = rows.map((row) => this.loaded(row.id, () => restoreRun(row)));
    return paged(items, page, size, countRows(this.db, servicingRuns, condition));
  }

  hasRun(date: DateOnly, trigger: ServicingTrigger): boolean {
    return countRows(this.db, servicingRuns, and(eq(servicingRuns.runDate, date), eq(servicingRuns.trigger, trigger))) > 0;
  }
}

export function createRepositories(context: RepositoryContext): Repositories {
  return {
    borrowers: new SqliteBorrowerRepository(context),
    loans: new SqliteLoanRepository(context),
    payments: new SqlitePaymentRepository(context),
    servicingRuns: new SqliteServicingRunRepository(context),
    audit: new SqliteAuditRepository(context.db),
  };
}
