# LoanDesk

Loan servicing. Borrowers take out loans with a principal, an annual interest rate, a term in
months and a start date. Activating a loan fixes an equal-instalment repayment schedule. Payments
are allocated to interest first and then capital, oldest instalment first, and can be part-payments
or overpayments. The API also quotes early settlement, lists loans in arrears and produces a
statement per loan.

Backend only: a TypeScript HTTP API on Node.js with Fastify, Drizzle ORM and SQLite
(better-sqlite3), split into domain, application, infrastructure and api layers, with Vitest
unit and integration tests.

## What is built

- **Borrowers**: create, update, deactivate and activate.
  - A borrower has a number (letters, digits and dashes, stored in upper case), a name and an email
    address (stored in lower case). Numbers and email addresses are unique.
  - A borrower cannot be deactivated while they have a draft or active loan, and an inactive
    borrower cannot take out a new loan.
- **Loans**: `Draft → Active → Settled`, and `Draft → Cancelled`. Any other change is refused with
  `409 Conflict`.
  - Principal up to 10,000,000 in cents, and at least 1.00 per month of the term.
  - Annual interest rate from 0 to 100% with up to 4 decimals.
  - Term of 1 to 480 months.
  - Start date at most a year ahead.
  - Terms can only be changed while the loan is a draft.
  - A loan can be activated from 30 days before its start date.
  - Cancelling needs a reason.
- **Repayment schedule**: equal monthly instalments (an annuity), worked out and stored when the
  loan is activated.
  - Instalments fall due monthly on the day of the start date. A start on the 31st falls on the
    last day of shorter months.
  - Each month's interest is the capital still owed × the annual rate / 12, rounded to cents.
  - The last instalment absorbs the rounding, so the capital adds up exactly.
  - An interest-free loan repays the principal in equal parts.
  - `GET /api/loans/schedule-preview` shows the schedule for any terms without saving anything,
    and a draft loan's schedule is a preview of its current terms.
- **Payments**: a payment first pays the instalments that have fallen due, oldest first. Within each
  instalment, interest is paid before capital.
  - **Part-payments** leave the rest of the instalment outstanding.
  - **Overpayments**: anything above what is due repays capital early. It can either keep the
    instalment and shorten the term (`ReduceTerm`, the default), or keep the term and lower the
    instalment (`ReduceInstalment`). The remaining schedule is then recalculated.
  - **Settlement**: a payment equal to the settlement amount settles the loan. A larger payment is
    refused, and so is an overpayment that would repay all the capital but not the interest
    accrued so far.
  - Payments are recorded in date order, not before the start date and not in the future.
  - A reference can only be used once per loan.
  - The receipt shows the new instalment, maturity date, outstanding capital and arrears.
  - Paying the last instalment settles the loan.
- **Early settlement quote**: for today or a date up to 90 days ahead. The quote is made up of:
  - the interest and capital that have fallen due;
  - the capital not yet due;
  - the interest of the current instalment, accrued day by day since the previous due date (or
    the start date).

  The interest of later instalments is waived, and the quote shows how much that saves.
- **Arrears list**: loans with instalments that are past their due date and not fully paid. For
  each loan it shows:
  - the overdue interest and capital;
  - the number of overdue instalments;
  - the oldest due date and the days in arrears;
  - a bucket: 1–30, 31–60, 61–90 or more than 90 days.

  The list is sorted by days in arrears and has totals per bucket. It can be filtered by bucket,
  minimum days and borrower. It can also be run for a future date, to see what will be overdue if
  nothing is paid.
- **Statement per loan**: the payout, the interest charged on each instalment's due date and every
  payment with its split, with a running balance owed. An optional date range gives the opening
  and closing balances.
- **Daily servicing**: a background job checks every hour (configurable) whether today's review
  has run, and reviews every active loan once a day. The review is also available as
  `POST /api/servicing/run`.
  - It raises `InstalmentDue` once for each instalment that has fallen due.
  - It raises `LoanInArrears` when a loan falls behind, and flags the loan until it catches up.
  - Each run is stored with its totals. Runs of the job are recorded with the trigger `Scheduled`
    and the actor `system`.
- **Audit trail**: every insert, update and delete of every record is written to an audit table
  in the same transaction, with the changed values, the actor (from the `X-Actor` header) and
  the time. Status changes are summarised as "Status changed from X to Y".
- **Domain events**: `InstalmentDue`, `LoanInArrears` and `LoanSettled` are raised by the loan.
  They are published after the transaction commits to any handler registered on the event
  dispatcher. No handlers are registered yet; they are the hook for the features below.
- **Lists**: every list endpoint supports filters plus `page` and `pageSize` (max 100) and
  returns `items`, `page`, `pageSize`, `totalCount`, `totalPages`, `hasPreviousPage` and
  `hasNextPage`.
- **Concurrency**: every write runs in one SQLite transaction that takes the write lock before
  it reads, and every record has a version number that is checked on update. Two payments
  against the same loan are handled one after the other, so the second sees the first.
- **Seed data** covering each case above. It is built relative to today's date:
  - five borrowers, B001 to B005, with B005 inactive;
  - loan 1: up to date;
  - loan 2: part-paid and in arrears;
  - loan 3: more than 90 days behind;
  - loan 4: an overpayment that shortened the term;
  - loan 5: an overpayment that lowered the instalment;
  - loan 6: settled early;
  - loan 7: interest-free and repaid at maturity;
  - loan 8: a draft that starts in two weeks;
  - loan 9: cancelled;
  - a servicing run that flags the loans in arrears.

## Not built yet

These are deliberately left for later. The domain events above leave room for them, and so does
the design: payments are split per instalment, and schedules are recalculated in place.

- Fees and penalties
- Variable rates
- Restructuring
- Payment holidays
- Credit scoring
- Accounting export

Authentication is also outside the current scope: the `X-Actor` header only labels audit
entries, payments and decisions.

## Requirements

- Node.js 22 or later, with npm

## Build, run and test

From the repository root:

```bash
npm install
npm run build
npm test
npm start
```

`npm test` runs the unit and integration tests; `npm run test:unit` and
`npm run test:integration` run one group, and `npm run typecheck` checks the types of the
source and the tests. `npm run dev` starts the API from the TypeScript sources without a build.

The API listens on `http://localhost:5082`. On start-up it:

1. Applies the migrations in `drizzle/` to a SQLite file named `loandesk.db` in the current
   folder.
2. Loads the seed data if the database is empty.
3. Starts the servicing job.

Delete the file to start over.

Settings are read from environment variables:

| Variable | Default | Meaning |
| --- | --- | --- |
| `PORT` | `5082` | Port to listen on |
| `HOST` | `127.0.0.1` | Address to listen on |
| `DATABASE_PATH` | `loandesk.db` | SQLite database file |
| `SEED_SAMPLE_DATA` | `true` | Load sample data into an empty database |
| `SERVICING_JOB_ENABLED` | `true` | Run the daily servicing review in the background |
| `SERVICING_JOB_INTERVAL_MINUTES` | `60` | How often the job checks whether today's review has run (1 to 1440) |
| `LOG_LEVEL` | `info` | Log level (`fatal`, `error`, `warn`, `info`, `debug`) |

To add a migration after changing `src/infrastructure/persistence/schema.ts`:

```bash
npm run db:generate
```

## Example requests

The ids below are those of the seed data (see the list above).

```bash
# A schedule for any terms, without saving anything
curl "http://localhost:5082/api/loans/schedule-preview?principal=10000&annualInterestRate=7.5&termMonths=24&startDate=2027-01-15"

# Activate the draft loan, then look at its schedule
curl -X POST http://localhost:5082/api/loans/8/activate -H "X-Actor: officer1"
curl "http://localhost:5082/api/loans/8/schedule"

# The part-paid loan in arrears: its balance, a payment and its payments
curl "http://localhost:5082/api/loans/2"
curl -X POST http://localhost:5082/api/loans/2/payments -H "X-Actor: cashier1" \
     -H "Content-Type: application/json" -d '{"amount":500,"reference":"BANK-1001"}'
curl "http://localhost:5082/api/loans/2/payments"

# Pay a loan off early: quote, then pay the settlement amount from the quote
curl "http://localhost:5082/api/loans/1/settlement-quote"
curl "http://localhost:5082/api/loans/1/settlement-quote?asOf=2027-01-31"

# Statement of the loan that was settled early
curl "http://localhost:5082/api/loans/6/statement"

# Loans in arrears, and those more than 90 days behind
curl "http://localhost:5082/api/arrears"
curl "http://localhost:5082/api/arrears?bucket=Over90Days"

# Run today's servicing review by hand, and list the runs
curl -X POST http://localhost:5082/api/servicing/run -H "X-Actor: officer1"
curl "http://localhost:5082/api/servicing/runs"

# Audit history of one loan
curl "http://localhost:5082/api/audit?entityType=Loan&entityId=2"
```

## Endpoints

| Method | Path | Purpose |
| --- | --- | --- |
| GET | `/api/borrowers` | List (`search`, `isActive`, paging) |
| GET | `/api/borrowers/{id}` | Get one |
| POST | `/api/borrowers` | Create |
| PUT | `/api/borrowers/{id}` | Update name and email |
| POST | `/api/borrowers/{id}/deactivate`, `/activate` | Change the active flag |
| GET | `/api/loans` | List (`borrowerId`, `status`, `inArrears`, `startedFrom`, `startedTo`, `minPrincipal`, `maxPrincipal`, paging) |
| GET | `/api/loans/{id}` | Loan with its balance and allowed next statuses |
| GET | `/api/loans/schedule-preview` | Schedule for any terms (`principal`, `annualInterestRate`, `termMonths`, `startDate`) |
| POST | `/api/loans` | Create a draft |
| PUT | `/api/loans/{id}` | Change a draft's terms |
| POST | `/api/loans/{id}/activate` | Pay out and store the schedule |
| POST | `/api/loans/{id}/cancel` | Cancel a draft (`reason` required) |
| GET | `/api/loans/{id}/schedule` | Repayment schedule with what has been paid |
| GET | `/api/loans/{loanId}/payments` | Payments (`from`, `to`, paging) |
| GET | `/api/loans/{loanId}/payments/{paymentId}` | One payment with its allocations |
| POST | `/api/loans/{loanId}/payments` | Record a payment (`amount`, optional `paymentDate`, `reference`, `overpaymentOption`) |
| GET | `/api/loans/{loanId}/settlement-quote` | Early settlement amount (`asOf`, default today) |
| GET | `/api/loans/{loanId}/statement` | Statement with running balance (`from`, `to`) |
| GET | `/api/arrears` | Loans in arrears (`asOf`, `minDaysInArrears`, `bucket`, `borrowerId`, paging) |
| POST | `/api/servicing/run` | Run today's servicing review |
| GET | `/api/servicing/runs` | Servicing runs (`from`, `to`, `trigger`, paging) |
| GET | `/api/servicing/runs/{id}` | Get one run |
| GET | `/api/audit` | Audit entries (`entityType`, `entityId`, `action`, `actor`, `from`, `to`, paging) |

Errors use problem details (`application/problem+json`): `400` for invalid input (with field
errors), `404` for unknown records and routes, `409` for invalid status changes, duplicates and
stale updates, and `422` for broken business rules (with a `code`).

## Project layout

```
src/
  domain/          Borrowers, loans, schedules, payment allocation, settlement, arrears, statements, servicing runs
  application/     Use cases, request validation, paging, DTOs, repository ports
  infrastructure/  Drizzle schema and repositories, change tracking with audit, events, servicing job, seed data
  api/             Fastify routes, error mapping, settings, server start-up
drizzle/           Generated SQL migrations
test/
  unit/            Domain and validation rules, no database
  integration/     The HTTP API and the servicing job against an in-memory SQLite database
```

The calculation and rule logic lives in plain classes without database access:

- `Amortisation`
- `PaymentAllocator`
- `SettlementCalculator`
- `ArrearsCalculator`
- `LoanStatementBuilder`
- the status transition table

Routes only read the request and call an application service. Times come from a `Clock`, so
tests use a manual clock.

## License

Released under the MIT License. See [LICENSE](LICENSE).
