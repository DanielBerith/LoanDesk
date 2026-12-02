import { afterAll, beforeAll, describe, expect, it } from "vitest";
import { fieldErrors, problem } from "./support/client.js";
import { FirstDue, Instalment, LoanStart, SecondDue, startApp, Today, type TestApp } from "./support/harness.js";

describe("settlement quote and statement API", () => {
  let t: TestApp;

  beforeAll(async () => {
    t = await startApp();
  });

  afterAll(() => t.close());

  it("quotes today's overdue amounts, the capital and the interest so far", async () => {
    const loan = await t.api.activeLoan();
    const quote = await t.api.quote(loan.id);

    expect([quote.loanId, quote.asOf, quote.interestDue, quote.capitalDue, quote.capitalNotYetDue, quote.accruedInterest]).toEqual([loan.id, Today, 230.54, 1_901.84, 10_098.16, 19.54]);
    expect(quote.settlementAmount).toBe(12_250.08);
    expect(quote.interestWaived).toBeGreaterThan(400);
  });

  it("accrues more interest for a later date", async () => {
    const loan = await t.api.activeLoan();
    const endOfMonth = await t.api.quote(loan.id, "2026-03-31");
    const nextDueDate = await t.api.quote(loan.id, "2026-04-10");

    expect([endOfMonth.accruedInterest, endOfMonth.settlementAmount]).toEqual([68.41, 12_298.95]);
    expect([nextDueDate.interestDue, nextDueDate.capitalDue, nextDueDate.capitalNotYetDue, nextDueDate.accruedInterest]).toEqual([331.52, 2_867.05, 9_132.95, 0]);
  });

  it("quotes only from today up to 90 days ahead", async () => {
    const loan = await t.api.activeLoan();
    const past = problem(await t.client.get(`/api/loans/${loan.id}/settlement-quote?asOf=2026-03-15`), 400);
    const far = problem(await t.client.get(`/api/loans/${loan.id}/settlement-quote?asOf=2026-06-15`), 400);

    expect(fieldErrors(past, "asOf")).toEqual(["Must be between 2026-03-16 and 2026-06-14."]);
    expect(fieldErrors(far, "asOf")).not.toHaveLength(0);
  });

  it("gives a draft no quote and no statement", async () => {
    const draft = await t.api.draft();
    expect(problem(await t.client.get(`/api/loans/${draft.id}/settlement-quote`), 422).code).toBe("loan_not_active");
    const statement = problem(await t.client.get(`/api/loans/${draft.id}/statement`), 422);
    expect([statement.code, statement.detail]).toEqual(["loan_not_activated", `Loan ${draft.id} is Draft and has no statement.`]);
    problem(await t.client.get("/api/loans/999999/statement"), 404);
  });

  it("shows the payout, interest and payments with the balance", async () => {
    const loan = await t.api.activeLoan();
    await t.api.pay(loan.id, Instalment, { date: FirstDue, reference: "P-1" });
    await t.api.pay(loan.id, Instalment, { date: SecondDue });

    const statement = await t.api.statement(loan.id);

    expect(statement.lines.map((l: any) => [l.kind, l.debit, l.credit, l.balance])).toEqual([
      ["Disbursement", 12_000, 0, 12_000],
      ["Interest", 120, 0, 12_120],
      ["Payment", 0, Instalment, 11_053.81],
      ["Interest", 110.54, 0, 11_164.35],
      ["Payment", 0, Instalment, 10_098.16],
    ]);
    expect([statement.from, statement.to, statement.openingBalance, statement.closingBalance]).toEqual([LoanStart, Today, 0, 10_098.16]);
    expect(statement.totals).toEqual({ disbursed: 12_000, interestCharged: 230.54, paid: 2_132.38 });
    expect(statement.lines[2].description).toBe("Payment P-1 (interest 120.00, capital 946.19)");
    expect([statement.loanId, statement.borrowerNumber, statement.status]).toEqual([loan.id, loan.borrowerNumber, "Active"]);
  });

  it("gives opening and closing balances for a range", async () => {
    const loan = await t.api.activeLoan();
    await t.api.pay(loan.id, Instalment, { date: FirstDue });
    await t.api.pay(loan.id, Instalment, { date: SecondDue });

    const march = await t.api.statement(loan.id, "from=2026-03-01");
    const february = await t.api.statement(loan.id, "to=2026-02-28");

    expect([march.openingBalance, march.closingBalance, march.lines.length]).toEqual([11_053.81, 10_098.16, 2]);
    expect([february.openingBalance, february.closingBalance, february.lines.length]).toEqual([0, 11_053.81, 3]);
  });

  it("shows the interest charged so far on an unpaid loan", async () => {
    const statement = await t.api.statement((await t.api.activeLoan()).id);
    expect([statement.closingBalance, statement.totals.paid]).toEqual([12_230.54, 0]);
  });

  it("ends at zero for a settled loan", async () => {
    const loan = await t.api.activeLoan();
    const quote = await t.api.quote(loan.id);
    await t.api.pay(loan.id, quote.settlementAmount);

    const statement = await t.api.statement(loan.id);
    const [interest, settlement] = statement.lines.slice(-2);

    expect([statement.status, statement.closingBalance]).toEqual(["Settled", 0]);
    expect(settlement.description).toMatch(/^Early settlement/);
    expect([interest.kind, interest.debit]).toEqual(["Interest", 19.54]);
  });

  it("cannot end a statement in the future", async () => {
    const loan = await t.api.activeLoan();
    const body = problem(await t.client.get(`/api/loans/${loan.id}/statement?to=2026-03-17`), 400);
    expect(fieldErrors(body, "to")).toEqual(["Must be on or before 2026-03-16."]);
  });
});
