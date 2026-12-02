import { index, integer, real, sqliteTable, text, uniqueIndex } from "drizzle-orm/sqlite-core";

export const auditEntries = sqliteTable(
  "audit_entries",
  {
    id: integer("id").primaryKey({ autoIncrement: true }),
    entityType: text("entity_type").notNull(),
    entityId: text("entity_id").notNull(),
    action: text("action").notNull(),
    summary: text("summary").notNull(),
    changes: text("changes").notNull(),
    actor: text("actor").notNull(),
    occurredAt: text("occurred_at").notNull(),
  },
  (t) => [index("ix_audit_entries_entity").on(t.entityType, t.entityId), index("ix_audit_entries_occurred_at").on(t.occurredAt)],
);

export const borrowers = sqliteTable(
  "borrowers",
  {
    id: integer("id").primaryKey({ autoIncrement: true }),
    version: integer("version").notNull(),
    borrowerNumber: text("borrower_number").notNull(),
    displayName: text("display_name").notNull(),
    email: text("email").notNull(),
    isActive: integer("is_active", { mode: "boolean" }).notNull(),
    createdAt: text("created_at").notNull(),
  },
  (t) => [uniqueIndex("ux_borrowers_borrower_number").on(t.borrowerNumber), uniqueIndex("ux_borrowers_email").on(t.email)],
);

export const loans = sqliteTable(
  "loans",
  {
    id: integer("id").primaryKey({ autoIncrement: true }),
    version: integer("version").notNull(),
    borrowerId: integer("borrower_id")
      .notNull()
      .references(() => borrowers.id),
    principal: real("principal").notNull(),
    annualInterestRate: real("annual_interest_rate").notNull(),
    termMonths: integer("term_months").notNull(),
    startDate: text("start_date").notNull(),
    purpose: text("purpose"),
    status: text("status").notNull(),
    instalmentAmount: real("instalment_amount").notNull(),
    maturityDate: text("maturity_date"),
    totalPaid: real("total_paid").notNull(),
    interestPaid: real("interest_paid").notNull(),
    capitalPaid: real("capital_paid").notNull(),
    lastPaymentDate: text("last_payment_date"),
    arrearsSince: text("arrears_since"),
    createdBy: text("created_by").notNull(),
    createdAt: text("created_at").notNull(),
    activatedBy: text("activated_by"),
    activatedAt: text("activated_at"),
    settledOn: text("settled_on"),
    cancelledBy: text("cancelled_by"),
    cancelledAt: text("cancelled_at"),
    cancellationReason: text("cancellation_reason"),
  },
  (t) => [index("ix_loans_borrower_id").on(t.borrowerId), index("ix_loans_status").on(t.status), index("ix_loans_start_date").on(t.startDate)],
);

export const instalments = sqliteTable(
  "instalments",
  {
    id: integer("id").primaryKey({ autoIncrement: true }),
    loanId: integer("loan_id")
      .notNull()
      .references(() => loans.id),
    number: integer("number").notNull(),
    dueDate: text("due_date").notNull(),
    principalDue: real("principal_due").notNull(),
    interestDue: real("interest_due").notNull(),
    principalPaid: real("principal_paid").notNull(),
    interestPaid: real("interest_paid").notNull(),
    paidOn: text("paid_on"),
    dueNoticeRaised: integer("due_notice_raised", { mode: "boolean" }).notNull(),
  },
  (t) => [uniqueIndex("ux_instalments_loan_number").on(t.loanId, t.number)],
);

export const payments = sqliteTable(
  "payments",
  {
    id: integer("id").primaryKey({ autoIncrement: true }),
    version: integer("version").notNull(),
    loanId: integer("loan_id")
      .notNull()
      .references(() => loans.id),
    paymentDate: text("payment_date").notNull(),
    amount: real("amount").notNull(),
    reference: text("reference"),
    interestPaid: real("interest_paid").notNull(),
    principalPaid: real("principal_paid").notNull(),
    capitalPrepaid: real("capital_prepaid").notNull(),
    isSettlement: integer("is_settlement", { mode: "boolean" }).notNull(),
    overpaymentOption: text("overpayment_option"),
    recordedBy: text("recorded_by").notNull(),
    recordedAt: text("recorded_at").notNull(),
  },
  (t) => [index("ix_payments_loan_date").on(t.loanId, t.paymentDate), uniqueIndex("ux_payments_loan_reference").on(t.loanId, t.reference)],
);

export const paymentAllocations = sqliteTable(
  "payment_allocations",
  {
    id: integer("id").primaryKey({ autoIncrement: true }),
    paymentId: integer("payment_id")
      .notNull()
      .references(() => payments.id),
    instalmentNumber: integer("instalment_number").notNull(),
    interest: real("interest").notNull(),
    principal: real("principal").notNull(),
  },
  (t) => [index("ix_payment_allocations_payment_id").on(t.paymentId)],
);

export const servicingRuns = sqliteTable(
  "servicing_runs",
  {
    id: integer("id").primaryKey({ autoIncrement: true }),
    version: integer("version").notNull(),
    runDate: text("run_date").notNull(),
    trigger: text("trigger").notNull(),
    runBy: text("run_by").notNull(),
    ranAt: text("ran_at").notNull(),
    loansReviewed: integer("loans_reviewed").notNull(),
    instalmentsFallenDue: integer("instalments_fallen_due").notNull(),
    loansEnteredArrears: integer("loans_entered_arrears").notNull(),
    loansInArrears: integer("loans_in_arrears").notNull(),
    amountInArrears: real("amount_in_arrears").notNull(),
  },
  (t) => [index("ix_servicing_runs_run_date").on(t.runDate)],
);
