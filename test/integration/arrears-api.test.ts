import { afterAll, beforeAll, describe, expect, it } from "vitest";
import { fieldErrors, problem } from "./support/client.js";
import { FirstDue, Instalment, startApp, Today, type TestApp } from "./support/harness.js";

describe("arrears API", () => {
  let t: TestApp;

  beforeAll(async () => {
    t = await startApp();
  });

  afterAll(() => t.close());

  /** One borrower with a loan 34 days behind, one 6 days behind and one up to date. */
  async function borrowerWithLoans() {
    const borrower = await t.api.createBorrower();
    const older = await t.api.activeLoan({ borrowerId: borrower.id });
    const newer = await t.api.activeLoan({ borrowerId: borrower.id, start: "2026-02-10" });
    const upToDate = await t.api.activeLoan({ borrowerId: borrower.id, start: "2026-02-16" });
    await t.api.pay(upToDate.id, Instalment);
    return { borrowerId: borrower.id, older: older.id, newer: newer.id, upToDate: upToDate.id };
  }

  const report = (borrowerId: number, query = "") => t.client.getOk(`/api/arrears?borrowerId=${borrowerId}&${query}`);
  const loanIds = (result: any) => result.loans.items.map((l: any) => l.loanId);

  it("lists the loans behind, most days first", async () => {
    const { borrowerId, older, newer } = await borrowerWithLoans();
    const result = await report(borrowerId);

    expect(loanIds(result)).toEqual([older, newer]);
    const [first, second] = result.loans.items;
    expect([first.arrearsAmount, first.interestInArrears, first.capitalInArrears, first.instalmentsInArrears, first.oldestDueDate, first.daysInArrears, first.bucket]).toEqual([
      2_132.38,
      230.54,
      1_901.84,
      2,
      FirstDue,
      34,
      "Days31To60",
    ]);
    expect([first.capitalOutstanding, first.instalmentAmount, first.lastPaymentDate]).toEqual([12_000, Instalment, null]);
    expect([second.daysInArrears, second.bucket, second.arrearsAmount]).toEqual([6, "Days1To30", Instalment]);
  });

  it("totals the buckets", async () => {
    const { borrowerId } = await borrowerWithLoans();
    const result = await report(borrowerId);

    expect([result.asOf, result.loansInArrears, result.totalInArrears]).toEqual([Today, 2, 3_198.57]);
    expect(result.buckets.map((b: any) => [b.bucket, b.loans, b.amount])).toEqual([
      ["Days1To30", 1, Instalment],
      ["Days31To60", 1, 2_132.38],
      ["Days61To90", 0, 0],
      ["Over90Days", 0, 0],
    ]);
  });

  it("filters by bucket and minimum days", async () => {
    const { borrowerId, older, newer } = await borrowerWithLoans();
    expect(loanIds(await report(borrowerId, "bucket=Days1To30"))).toEqual([newer]);
    expect(loanIds(await report(borrowerId, "minDaysInArrears=10"))).toEqual([older]);
    expect(loanIds(await report(borrowerId, "bucket=Days1To30&minDaysInArrears=10"))).toEqual([]);
  });

  it("shows what will be behind on a later date if nothing is paid", async () => {
    const { borrowerId, older, upToDate } = await borrowerWithLoans();
    const result = await report(borrowerId, "asOf=2026-04-17");
    const first = result.loans.items[0];

    expect([first.loanId, first.daysInArrears, first.instalmentsInArrears, first.bucket]).toEqual([older, 66, 3, "Days61To90"]);
    expect(loanIds(result)).toContain(upToDate);
  });

  it("takes a loan off the list once the arrears are paid", async () => {
    const { borrowerId, older, newer } = await borrowerWithLoans();
    const receipt = await t.api.pay(older, 2_132.38);
    expect(receipt.arrearsAmount).toBe(0);
    expect(loanIds(await report(borrowerId))).toEqual([newer]);
  });

  it("pages the loans but totals all of them", async () => {
    const { borrowerId, newer } = await borrowerWithLoans();
    const page = await report(borrowerId, "pageSize=1&page=2");
    expect(loanIds(page)).toEqual([newer]);
    expect([page.loans.totalCount, page.loansInArrears]).toEqual([2, 2]);
  });

  it("refuses past dates, zero days and unknown buckets", async () => {
    const body = problem(await t.client.get("/api/arrears?asOf=2026-03-15&minDaysInArrears=0"), 400);
    expect(fieldErrors(body, "asOf")).not.toHaveLength(0);
    expect(fieldErrors(body, "minDaysInArrears")).not.toHaveLength(0);
    expect(fieldErrors(problem(await t.client.get("/api/arrears?bucket=Days5"), 400), "bucket")).not.toHaveLength(0);
  });
});
