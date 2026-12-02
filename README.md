# LoanDesk

Loan servicing. Borrowers take out loans with a principal, an annual interest rate, a term in
months and a start date. Activating a loan fixes an equal-instalment repayment schedule. Payments
are allocated to interest first and then capital, oldest instalment first, and can be part-payments
or overpayments. The API also quotes early settlement, lists loans in arrears and produces a
statement per loan.

Backend only: a .NET 10 minimal API with EF Core and SQLite, split into Domain, Application,
Infrastructure and Api projects, with xUnit unit and integration tests.

## What is built

- **Borrowers**: create, update, deactivate and activate.
  - A borrower has a number (letters, digits and dashes, stored in upper case), a name and an email
    address (stored in lower case). Numbers and email addresses are unique.
  - A borrower cannot be deactivated while they have a draft or active loan, and an inactive
    borrower cannot take out a new loan.
- **Loans**: `Draft → Active → Settled`, and `Draft → Cancelled`. Any other change is rejected with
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
- **Daily servicing**: a background job, also available as `POST /api/servicing/run`, reviews every
  active loan once a day.
  - It raises `InstalmentDue` once for each instalment that has fallen due.
  - It raises `LoanInArrears` when a loan falls behind, and flags the loan until it catches up.
  - Each run is stored with its totals.
- **Audit trail**: every insert, update and delete of every entity is written to an audit table
  in the same transaction. Each entry records the changed values, the actor (from the `X-Actor`
  header) and the time. Status changes are summarised as "Status changed from X to Y".
- **Domain events**: `InstalmentDue`, `LoanInArrears` and `LoanSettled` are raised by the loan.
  They are dispatched after the transaction commits to any registered
  `IDomainEventHandler<TEvent>`. No handlers are registered yet; they are the hook for the
  features below.
- **Lists**: every list endpoint supports filters plus `page` and `pageSize` (max 100). Each
  returns `items`, `page`, `pageSize`, `totalCount`, `totalPages`, `hasPreviousPage` and
  `hasNextPage`.
- **Optimistic concurrency**: every aggregate has a version number. Saving a stale copy, such as
  two payments recorded against the same loan at once, returns `409 Conflict`.
- **Seed data** covering each case above:
  - five borrowers, one of them inactive;
  - a loan that is up to date;
  - a part-paid loan in arrears;
  - a loan more than 90 days behind;
  - an overpayment that shortened the term, and one that lowered the instalment;
  - an early settlement;
  - an interest-free loan repaid at maturity;
  - a draft and a cancelled loan;
  - a servicing run.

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

- .NET 10 SDK (10.0.100 or later)

## Build, run and test

From the repository root:

```bash
dotnet build
dotnet test
dotnet run --project src/LoanDesk.Api --launch-profile http
```

The API listens on `http://localhost:5082`. On start-up it:

- applies the EF Core migrations to a SQLite file named `loandesk.db`, created in
  `src/LoanDesk.Api` when started with `dotnet run`;
- loads the seed data if the database is empty, with dates relative to today.

Delete the file to start over. The OpenAPI document is at `http://localhost:5082/openapi/v1.json`.

Settings in `src/LoanDesk.Api/appsettings.json`:

| Setting | Default | Meaning |
| --- | --- | --- |
| `ConnectionStrings:LoanDesk` | `Data Source=loandesk.db` | SQLite database file |
| `Database:ApplyMigrations` | `true` | Apply migrations on start-up |
| `Database:SeedSampleData` | `true` | Load sample data into an empty database |
| `ServicingJob:Enabled` | `true` | Run the daily servicing review in the background |
| `ServicingJob:CheckInterval` | `01:00:00` | How often the job checks whether today's review has run |

To add a migration after changing the model:

```bash
dotnet tool restore
dotnet ef migrations add <Name> -p src/LoanDesk.Infrastructure -s src/LoanDesk.Api -o Persistence/Migrations
```

## Example requests

The ids refer to the seed data in a new database.

```bash
# Repayment schedule for some terms, without saving anything
curl "http://localhost:5082/api/loans/schedule-preview?principal=10000&annualInterestRate=12&termMonths=24&startDate=2027-01-01"

# Active loans, and one loan with its balance
curl "http://localhost:5082/api/loans?status=Active"
curl "http://localhost:5082/api/loans/1"

# Activate the seeded draft and look at its schedule
curl -X POST http://localhost:5082/api/loans/8/activate -H "X-Actor: officer1"
curl "http://localhost:5082/api/loans/8/schedule"

# A part-payment on a loan in arrears
curl -X POST http://localhost:5082/api/loans/2/payments -H "X-Actor: cashier1" \
     -H "Content-Type: application/json" -d '{"amount":500,"reference":"BANK-001"}'

# An overpayment that lowers the instalment
curl -X POST http://localhost:5082/api/loans/1/payments -H "X-Actor: cashier1" \
     -H "Content-Type: application/json" \
     -d '{"amount":3000,"reference":"BANK-002","overpaymentOption":"ReduceInstalment"}'

# Settlement quote for today, then pay the quoted settlementAmount to settle the loan
curl "http://localhost:5082/api/loans/3/settlement-quote"

# Loans more than 90 days behind
curl "http://localhost:5082/api/arrears?bucket=Over90Days"

# Statement of the loan that was settled early
curl "http://localhost:5082/api/loans/6/statement"

# Run the daily review by hand, then read the audit history of a loan
curl -X POST http://localhost:5082/api/servicing/run -H "X-Actor: officer1"
curl "http://localhost:5082/api/audit?entityType=Loan&entityId=6"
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
| GET | `/api/loans/schedule-preview` | Schedule for `principal`, `annualInterestRate`, `termMonths`, `startDate` |
| POST | `/api/loans` | Create a draft |
| PUT | `/api/loans/{id}` | Change the terms of a draft |
| POST | `/api/loans/{id}/activate` | Activate and store the schedule |
| POST | `/api/loans/{id}/cancel` | Cancel a draft (`reason` required) |
| GET | `/api/loans/{id}/schedule` | Instalments with what has been paid and their state |
| GET | `/api/loans/{loanId}/payments` | List (`from`, `to`, paging) |
| GET | `/api/loans/{loanId}/payments/{paymentId}` | One payment with its allocation |
| POST | `/api/loans/{loanId}/payments` | Record a payment (`amount`, optional `paymentDate`, `reference`, `overpaymentOption`) |
| GET | `/api/loans/{loanId}/settlement-quote` | Early settlement quote (`asOf`) |
| GET | `/api/loans/{loanId}/statement` | Statement (`from`, `to`) |
| GET | `/api/arrears` | Arrears list (`asOf`, `bucket`, `minDaysInArrears`, `borrowerId`, paging) |
| POST | `/api/servicing/run` | Run the daily review now |
| GET | `/api/servicing/runs` | List runs (`from`, `to`, `trigger`, paging) |
| GET | `/api/servicing/runs/{id}` | One run |
| GET | `/api/audit` | Audit entries (`entityType`, `entityId`, `action`, `actor`, `from`, `to`, paging) |

Errors use problem details:

- `400` for invalid input, with field errors.
- `404` for unknown records.
- `409` for invalid status changes, duplicates and stale updates.
- `422` for broken business rules, with a `code` such as `payment_exceeds_settlement`.

## Project layout

```
src/
  LoanDesk.Domain          Loans, schedule, allocation, settlement, arrears and statement calculations
  LoanDesk.Application     Use cases, validation, paging, DTOs
  LoanDesk.Infrastructure  EF Core context, audit trail, event dispatch, servicing job, migrations, seed data
  LoanDesk.Api             Minimal API endpoints and error mapping
tests/
  LoanDesk.UnitTests         Domain and validation rules, no database
  LoanDesk.IntegrationTests  The HTTP API against a real SQLite database
```

Calculation and rule logic lives in plain classes without database access: `Amortisation`,
`PaymentAllocator`, `SettlementCalculator`, `ArrearsCalculator`, `LoanStatementBuilder`, `LoanTerms`
and the status transition table. Endpoints only bind the request and call an application service.
Times come from `TimeProvider`, so tests use a fake clock.

## License

Released under the MIT License. See [LICENSE](LICENSE).
