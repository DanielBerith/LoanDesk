import { afterAll, beforeAll, describe, expect, it } from "vitest";
import { created, fieldErrors, ok, problem } from "./support/client.js";
import { Instalment, LoanStart, startApp, type TestApp } from "./support/harness.js";

const sum = (values: number[]) => Math.round(values.reduce((a, b) => a + b, 0) * 100) / 100;

describe("loan API", () => {
  let t: TestApp;

  beforeAll(async () => {
    t = await startApp({ actor: "officer1" });
  });

  afterAll(() => t.close());

  it("creates a draft with a location", async () => {
    const borrower = await t.api.createBorrower();
    const response = await t.api.postLoan(borrower.id, { principal: 7_500, rate: 9.5, term: 18 });
    const loan = created(response);

    expect(response.location).toBe(`/api/loans/${loan.id}`);
    expect([loan.status, loan.principal, loan.annualInterestRate, loan.termMonths, loan.borrowerNumber, loan.createdBy]).toEqual([
      "Draft",
      7_500,
      9.5,
      18,
      borrower.borrowerNumber,
      "officer1",
    ]);
    expect(loan.allowedTransitions).toEqual(["Active", "Cancelled"]);
    expect(loan.balance).toBeNull();
  });

  it("reports invalid terms as field errors", async () => {
    const borrower = await t.api.createBorrower();
    const body = problem(await t.api.postLoan(borrower.id, { principal: 0, rate: 101, term: 0 }), 400);
    for (const field of ["principal", "annualInterestRate", "termMonths"]) {
      expect(fieldErrors(body, field), field).not.toHaveLength(0);
    }
  });

  it("needs a known, active borrower", async () => {
    const inactive = await t.api.createBorrower();
    ok(await t.client.post(`/api/borrowers/${inactive.id}/deactivate`));

    problem(await t.api.postLoan(999999), 404);
    expect(problem(await t.api.postLoan(inactive.id), 422).code).toBe("borrower_inactive");
  });

  it("changes a draft's terms", async () => {
    const draft = await t.api.draft();
    const updated = ok(await t.client.put(`/api/loans/${draft.id}`, { principal: 9_000, annualInterestRate: 8, termMonths: 6, startDate: LoanStart, purpose: "Equipment" }));
    expect([updated.principal, updated.annualInterestRate, updated.termMonths, updated.purpose]).toEqual([9_000, 8, 6, "Equipment"]);
  });

  it("keeps an active loan's terms", async () => {
    const loan = await t.api.activeLoan();
    const body = problem(await t.client.put(`/api/loans/${loan.id}`, { principal: 9_000, annualInterestRate: 8, termMonths: 6, startDate: LoanStart }), 422);
    expect(body.code).toBe("loan_not_draft");
  });

  it("stores the schedule on activation", async () => {
    const loan = await t.api.activeLoan();
    const schedule = await t.api.schedule(loan.id);

    expect([loan.status, loan.instalmentAmount, loan.maturityDate, loan.activatedBy]).toEqual(["Active", Instalment, "2027-01-10", "officer1"]);
    expect(schedule.instalments).toHaveLength(12);
    expect([schedule.loanId, sum(schedule.instalments.map((i: any) => i.principal))]).toEqual([loan.id, 12_000]);
    expect(schedule.totalRepayable).toBe(sum([12_000, schedule.totalInterest]));
    expect(schedule.instalments.slice(0, 3).map((i: any) => i.state)).toEqual(["Overdue", "Overdue", "Upcoming"]);
    expect([schedule.instalments[0].interest, schedule.instalments[0].principal]).toEqual([120, 946.19]);
  });

  it("shows the arrears in the balance of a new active loan", async () => {
    const { balance } = await t.api.activeLoan();
    expect([balance.capitalOutstanding, balance.arrearsAmount, balance.daysInArrears, balance.instalmentsInArrears]).toEqual([12_000, 2_132.38, 34, 2]);
    expect([balance.nextDueDate, balance.nextAmountDue, balance.instalmentsRemaining, balance.asOf]).toEqual(["2026-04-10", Instalment, 12, "2026-03-16"]);
  });

  it("will not activate a loan starting more than 30 days ahead", async () => {
    const draft = await t.api.draft({ start: "2026-04-30" });
    const body = problem(await t.client.post(`/api/loans/${draft.id}/activate`), 422);
    expect(body.code).toBe("start_date_too_far");
    expect(body.detail).toBe(`Loan ${draft.id} starts on 2026-04-30 and can be activated from 2026-03-31.`);
  });

  it("treats activating twice as an invalid transition", async () => {
    const loan = await t.api.activeLoan();
    expect(problem(await t.client.post(`/api/loans/${loan.id}/activate`), 409).code).toBe("invalid_status_transition");
  });

  it("cancels a draft with a reason", async () => {
    const draft = await t.api.draft();
    const missing = problem(await t.client.post(`/api/loans/${draft.id}/cancel`, {}), 400);
    const cancelled = ok(await t.client.post(`/api/loans/${draft.id}/cancel`, { reason: "Borrower withdrew" }));

    expect(fieldErrors(missing, "reason")).toEqual(["Required."]);
    expect([cancelled.status, cancelled.cancelledBy, cancelled.cancellationReason, cancelled.allowedTransitions]).toEqual(["Cancelled", "officer1", "Borrower withdrew", []]);
  });

  it("cannot cancel an active loan", async () => {
    const loan = await t.api.activeLoan();
    problem(await t.client.post(`/api/loans/${loan.id}/cancel`, { reason: "Too late" }), 409);
  });

  it("shows a draft's schedule as the preview of its terms", async () => {
    const draft = await t.api.draft();
    const schedule = await t.api.schedule(draft.id);
    const preview = await t.client.getOk("/api/loans/schedule-preview?principal=12000&annualInterestRate=12&termMonths=12&startDate=2026-01-10");

    expect(schedule.loanId).toBe(draft.id);
    expect(preview.loanId).toBeNull();
    expect(preview.instalments).toEqual(schedule.instalments);
    expect([preview.instalmentAmount, preview.maturityDate]).toEqual([Instalment, "2027-01-10"]);
  });

  it("validates the preview terms", async () => {
    const tooSmall = problem(await t.client.get("/api/loans/schedule-preview?principal=100&annualInterestRate=5&termMonths=120&startDate=2026-01-10"), 400);
    const missing = problem(await t.client.get("/api/loans/schedule-preview?principal=abc"), 400);

    expect(fieldErrors(tooSmall, "principal")).toEqual(["Must be at least 1.00 per month of the term."]);
    expect(Object.keys(missing.errors).sort()).toEqual(["annualInterestRate", "principal", "startDate", "termMonths"]);
  });

  it("filters the list by borrower, status, dates and principal", async () => {
    const borrower = await t.api.createBorrower();
    const small = await t.api.draft({ borrowerId: borrower.id, principal: 1_000, start: "2026-01-05" });
    const large = await t.api.activeLoan({ borrowerId: borrower.id, principal: 50_000, start: "2026-02-05" });
    const ids = async (query: string) => (await t.client.getOk(`/api/loans?borrowerId=${borrower.id}${query}`)).items.map((l: any) => l.id);

    expect(await ids("")).toEqual([large.id, small.id]);
    expect(await ids("&status=Active")).toEqual([large.id]);
    expect(await ids("&startedFrom=2026-02-01&startedTo=2026-02-28")).toEqual([large.id]);
    expect(await ids("&minPrincipal=500&maxPrincipal=1000")).toEqual([small.id]);
    expect(await ids("&inArrears=true")).toEqual([]);
    const all = await t.client.getOk(`/api/loans?borrowerId=${borrower.id}`);
    expect([all.items[0].capitalOutstanding, all.items[0].borrowerName]).toEqual([50_000, borrower.displayName]);
  });

  it("rejects an invalid list query", async () => {
    const body = problem(await t.client.get("/api/loans?minPrincipal=10&maxPrincipal=5&startedFrom=2026-02-01&startedTo=2026-01-01"), 400);
    expect(fieldErrors(body, "maxPrincipal")).not.toHaveLength(0);
    expect(fieldErrors(body, "startedTo")).not.toHaveLength(0);
  });

  it("returns 404 for an unknown loan", async () => {
    problem(await t.client.get("/api/loans/999999"), 404);
    problem(await t.client.post("/api/loans/999999/activate"), 404);
    problem(await t.client.get("/api/loans/999999/schedule"), 404);
  });
});
