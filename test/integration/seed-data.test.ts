import { afterAll, beforeAll, describe, expect, it } from "vitest";
import { LoanStatuses } from "../../src/domain/loans/loan.js";
import { seedSampleData } from "../../src/infrastructure/seeding/sample-data.js";
import { startApp, Today, type TestApp } from "./support/harness.js";

/** Every seeded loan has a different principal, so the tests find them by principal. */
describe("seed data at 16 March 2026", () => {
  let t: TestApp;

  beforeAll(async () => {
    t = await startApp({ seed: true });
  });

  afterAll(() => t.close());

  const loans = async () => (await t.client.getOk("/api/loans?pageSize=100")).items;
  const loanWith = async (principal: number) => t.api.loan((await loans()).find((l: any) => l.principal === principal).id);

  it("has loans in every status", async () => {
    const all = await loans();
    expect(all).toHaveLength(9);
    expect(LoanStatuses.map((s) => [s, all.filter((l: any) => l.status === s).length])).toEqual([
      ["Draft", 1],
      ["Active", 5],
      ["Settled", 2],
      ["Cancelled", 1],
    ]);
  });

  it("has an inactive fifth borrower and placeholder details only", async () => {
    const borrowers = (await t.client.getOk("/api/borrowers?pageSize=100")).items;
    expect(borrowers).toHaveLength(5);
    expect(borrowers.filter((b: any) => !b.isActive).map((b: any) => b.borrowerNumber)).toEqual(["B005"]);
    for (const b of borrowers) {
      expect(b.email).toMatch(/^borrower\d@example\.com$/);
      expect(b.displayName).toMatch(/^Borrower \d{3}$/);
    }
  });

  it("has an up-to-date loan with nothing overdue", async () => {
    const loan = await loanWith(12_000);
    expect([loan.status, loan.balance.arrearsAmount, loan.balance.instalmentsPaid, loan.arrearsSince]).toEqual(["Active", 0, 5, null]);
    expect(loan.balance.nextDueDate).toBe(Today);
  });

  it("lists a part-paid loan in arrears and one more than 90 days behind", async () => {
    const report = await t.client.getOk("/api/arrears");
    expect(report.loans.items.map((l: any) => [l.borrowerNumber, l.daysInArrears, l.bucket, l.instalmentsInArrears])).toEqual([
      ["B003", 120, "Over90Days", 4],
      ["B002", 59, "Days31To60", 2],
    ]);
    expect(report.totalInArrears).toBeCloseTo(report.loans.items.reduce((sum: number, l: any) => sum + l.arrearsAmount, 0), 2);
  });

  it("kept the instalment and ended sooner after an overpayment that reduced the term", async () => {
    const loan = await loanWith(10_000);
    const original = await t.client.getOk(`/api/loans/schedule-preview?principal=10000&annualInterestRate=12&termMonths=24&startDate=${loan.startDate}`);
    const schedule = await t.api.schedule(loan.id);

    expect(loan.instalmentAmount).toBe(original.instalmentAmount);
    expect(schedule.instalments.length).toBeLessThan(24);
    expect(loan.maturityDate < original.maturityDate).toBe(true);
    expect([loan.balance.arrearsAmount, loan.arrearsSince]).toEqual([0, null]);
  });

  it("kept the term after an overpayment that reduced the instalment", async () => {
    const loan = await loanWith(8_000);
    const original = await t.client.getOk(`/api/loans/schedule-preview?principal=8000&annualInterestRate=9&termMonths=18&startDate=${loan.startDate}`);
    const payments = (await t.client.getOk(`/api/loans/${loan.id}/payments`)).items;

    expect(loan.instalmentAmount).toBeLessThan(original.instalmentAmount);
    expect(loan.maturityDate).toBe(original.maturityDate);
    const overpayments = payments.filter((p: any) => p.capitalPrepaid > 0);
    expect(overpayments.map((p: any) => [p.capitalPrepaid, p.overpaymentOption])).toEqual([[1000, "ReduceInstalment"]]);
  });

  it("closed a loan early with a settlement", async () => {
    const loan = await loanWith(3_000);
    const payments = (await t.client.getOk(`/api/loans/${loan.id}/payments`)).items;
    const statement = await t.api.statement(loan.id);

    expect([loan.status, loan.settledOn]).toEqual(["Settled", "2026-02-26"]);
    expect(payments.filter((p: any) => p.isSettlement).map((p: any) => p.reference)).toEqual(["SETTLE-1"]);
    expect(statement.closingBalance).toBe(0);
  });

  it("repaid an interest-free loan on schedule", async () => {
    const loan = await loanWith(1_200);
    expect([loan.status, loan.settledOn, loan.maturityDate]).toEqual(["Settled", "2026-02-16", "2026-02-16"]);
    expect([loan.balance.totalPaid, loan.balance.interestPaid, loan.balance.instalmentsPaid]).toEqual([1200, 0, 6]);
  });

  it("has a draft and a cancelled loan that start in the future", async () => {
    const draft = await loanWith(15_000);
    const cancelled = await loanWith(2_500);
    expect([draft.status, draft.startDate]).toEqual(["Draft", "2026-03-30"]);
    expect([cancelled.status, cancelled.cancellationReason]).toEqual(["Cancelled", "Borrower withdrew the application"]);
  });

  it("ends with a servicing run that flags the arrears", async () => {
    const runs = (await t.client.getOk("/api/servicing/runs")).items;
    const flagged = (await t.client.getOk("/api/loans?inArrears=true")).items;

    expect(runs.map((r: any) => [r.trigger, r.runBy, r.loansReviewed, r.loansEnteredArrears, r.loansInArrears])).toEqual([["Manual", "system", 5, 2, 2]]);
    expect(flagged.sort((a: any, b: any) => b.capitalOutstanding - a.capitalOutstanding).map((l: any) => l.principal)).toEqual([20_000, 5_000]);
  });

  it("is not added twice", async () => {
    expect(await seedSampleData(t.app.services, t.clock)).toBe(false);
    expect(await loans()).toHaveLength(9);
  });
});
