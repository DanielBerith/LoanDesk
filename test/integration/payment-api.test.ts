import { afterAll, beforeAll, describe, expect, it } from "vitest";
import { created, fieldErrors, problem } from "./support/client.js";
import { FirstDue, Instalment, SecondDue, startApp, Today, type TestApp } from "./support/harness.js";

const TwoInstalments = 2_132.38;
const plus = (a: number, b: number) => Math.round((a + b) * 100) / 100;

/** Payments against 12,000 at 12% over 12 months from 10 January 2026; on the test date two instalments are overdue. */
describe("payment API", () => {
  let t: TestApp;

  beforeAll(async () => {
    t = await startApp({ actor: "cashier1" });
  });

  afterAll(() => t.close());

  it("clears the oldest instalment, interest first", async () => {
    const loan = await t.api.activeLoan();
    const response = await t.api.postPayment(loan.id, TwoInstalments, { reference: "PAY-1" });
    const receipt = created(response);

    expect(response.location).toBe(`/api/loans/${loan.id}/payments/${receipt.payment.id}`);
    expect(receipt.payment.allocations).toEqual([
      { instalmentNumber: 1, interest: 120, principal: 946.19 },
      { instalmentNumber: 2, interest: 110.54, principal: 955.65 },
    ]);
    const { payment } = receipt;
    expect([payment.paymentDate, payment.interestPaid, payment.principalPaid, payment.recordedBy, payment.reference]).toEqual([Today, 230.54, 1_901.84, "cashier1", "PAY-1"]);
    expect([receipt.loanStatus, receipt.capitalOutstanding, receipt.arrearsAmount, receipt.instalmentsRemaining]).toEqual(["Active", 10_098.16, 0, 10]);
  });

  it("leaves arrears and a part-paid instalment after a part payment", async () => {
    const loan = await t.api.activeLoan();
    const receipt = await t.api.pay(loan.id, 500, { date: FirstDue });

    expect(receipt.payment.allocations).toEqual([{ instalmentNumber: 1, interest: 120, principal: 380 }]);
    expect(receipt.arrearsAmount).toBe(TwoInstalments - 500);
    const first = (await t.api.schedule(loan.id)).instalments[0];
    expect([first.outstanding, first.state, first.paidOn]).toEqual([566.19, "Overdue", null]);
  });

  it("records when an instalment was paid", async () => {
    const loan = await t.api.activeLoan();
    await t.api.pay(loan.id, Instalment, { date: FirstDue });
    const first = (await t.api.schedule(loan.id)).instalments[0];
    expect([first.state, first.paidOn]).toEqual(["Paid", FirstDue]);
  });

  it("ends the loan sooner after an overpayment that reduces the term", async () => {
    const loan = await t.api.activeLoan();
    const receipt = await t.api.pay(loan.id, plus(TwoInstalments, 3_000), { option: "ReduceTerm" });

    expect([receipt.payment.capitalPrepaid, receipt.payment.overpaymentOption]).toEqual([3_000, "ReduceTerm"]);
    expect([receipt.instalmentAmount, receipt.maturityDate, receipt.instalmentsRemaining, receipt.capitalOutstanding]).toEqual([Instalment, "2026-10-10", 7, 7_098.16]);
    const schedule = await t.api.schedule(loan.id);
    expect(schedule.instalments).toHaveLength(9);
    expect([schedule.instalments[2].interest, schedule.instalments[2].principal]).toEqual([70.98, 995.21]);
    expect(schedule.instalments[8].total).toBe(985.39);
  });

  it("keeps the term after an overpayment that reduces the instalment", async () => {
    const loan = await t.api.activeLoan();
    const receipt = await t.api.pay(loan.id, plus(TwoInstalments, 3_000), { option: "ReduceInstalment" });

    expect([receipt.maturityDate, receipt.instalmentsRemaining]).toEqual(["2027-01-10", 10]);
    expect(receipt.instalmentAmount).toBeGreaterThan(740);
    expect(receipt.instalmentAmount).toBeLessThan(760);
    const schedule = await t.api.schedule(loan.id);
    for (const instalment of schedule.instalments.slice(2, -1)) {
      expect(instalment.total).toBe(receipt.instalmentAmount);
    }
  });

  it("reduces the term when no overpayment option is given", async () => {
    const loan = await t.api.activeLoan();
    const receipt = await t.api.pay(loan.id, plus(TwoInstalments, 500));
    expect([receipt.payment.overpaymentOption, receipt.instalmentAmount]).toEqual(["ReduceTerm", Instalment]);
  });

  it("records no overpayment option when nothing is prepaid", async () => {
    const loan = await t.api.activeLoan();
    const receipt = await t.api.pay(loan.id, 100, { option: "ReduceInstalment" });
    expect([receipt.payment.capitalPrepaid, receipt.payment.overpaymentOption]).toEqual([0, null]);
  });

  it("settles the loan when the quote is paid", async () => {
    const loan = await t.api.activeLoan();
    const quote = await t.api.quote(loan.id);
    const receipt = await t.api.pay(loan.id, quote.settlementAmount, { reference: "SETTLE" });

    expect(receipt.payment.isSettlement).toBe(true);
    expect([receipt.loanStatus, receipt.capitalOutstanding, receipt.instalmentsRemaining]).toEqual(["Settled", 0, 0]);
    const settled = await t.api.loan(loan.id);
    expect([settled.settledOn, settled.maturityDate, settled.balance.totalPaid, settled.allowedTransitions]).toEqual([Today, Today, quote.settlementAmount, []]);
    expect((await t.api.schedule(loan.id)).instalments).toHaveLength(3);
    expect(problem(await t.api.postPayment(loan.id, 1), 422).code).toBe("loan_not_active");
  });

  it("refuses more than the settlement amount", async () => {
    const loan = await t.api.activeLoan();
    const body = problem(await t.api.postPayment(loan.id, 12_250.09), 422);
    expect(body.code).toBe("payment_exceeds_settlement");
    expect(body.detail).toBe("The payment of 12250.09 is more than the 12250.08 needed to settle the loan on 2026-03-16.");
  });

  it("refuses an overpayment that repays all the capital but not the interest", async () => {
    const loan = await t.api.activeLoan();
    expect(problem(await t.api.postPayment(loan.id, 12_240.54), 422).code).toBe("overpayment_covers_capital");
  });

  it.each([
    ["2026-03-17", "payment_in_future"],
    ["2026-01-09", "payment_before_start"],
  ])("checks the payment date %s", async (date, code) => {
    const loan = await t.api.activeLoan();
    expect(problem(await t.api.postPayment(loan.id, 100, { date }), 422).code).toBe(code);
  });

  it("records payments in date order", async () => {
    const loan = await t.api.activeLoan();
    await t.api.pay(loan.id, 100, { date: SecondDue });
    expect(problem(await t.api.postPayment(loan.id, 100, { date: FirstDue }), 422).code).toBe("payment_out_of_order");
  });

  it("takes no payment on a draft", async () => {
    const draft = await t.api.draft();
    expect(problem(await t.api.postPayment(draft.id, 100), 422).code).toBe("loan_not_active");
  });

  it("refuses a reference already recorded for the loan", async () => {
    const loan = await t.api.activeLoan();
    const other = await t.api.activeLoan();
    await t.api.pay(loan.id, 100, { reference: "BANK-77" });

    const duplicate = problem(await t.api.postPayment(loan.id, 100, { reference: " BANK-77 " }), 409);
    expect(duplicate.detail).toBe(`A payment with reference BANK-77 has already been recorded for loan ${loan.id}.`);
    await t.api.pay(other.id, 100, { reference: "BANK-77" });
  });

  it("needs an amount", async () => {
    const loan = await t.api.activeLoan();
    const body = problem(await t.client.post(`/api/loans/${loan.id}/payments`, { reference: "X" }), 400);
    expect(fieldErrors(body, "amount")).toEqual(["Required."]);
  });

  it("lists payments newest first and filters them by date", async () => {
    const loan = await t.api.activeLoan();
    const first = await t.api.pay(loan.id, 100, { date: FirstDue });
    const second = await t.api.pay(loan.id, 200, { date: SecondDue });
    const third = await t.api.pay(loan.id, 300);

    const all = await t.client.getOk(`/api/loans/${loan.id}/payments`);
    const march = await t.client.getOk(`/api/loans/${loan.id}/payments?from=2026-03-01&to=2026-03-10`);

    expect(all.items.map((p: any) => p.id)).toEqual([third.payment.id, second.payment.id, first.payment.id]);
    expect(march.items.map((p: any) => p.id)).toEqual([second.payment.id]);
    expect(await t.client.getOk(`/api/loans/${loan.id}/payments/${second.payment.id}`)).toEqual(second.payment);
  });

  it("finds a payment only under its own loan", async () => {
    const loan = await t.api.activeLoan();
    const other = await t.api.activeLoan();
    const receipt = await t.api.pay(loan.id, 100);

    problem(await t.client.get(`/api/loans/${other.id}/payments/${receipt.payment.id}`), 404);
    problem(await t.client.get("/api/loans/999999/payments"), 404);
    problem(await t.api.postPayment(999999, 100), 404);
  });
});
