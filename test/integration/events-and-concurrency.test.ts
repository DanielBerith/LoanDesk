import { eq } from "drizzle-orm";
import { afterEach, beforeEach, describe, expect, it } from "vitest";
import { ConflictError } from "../../src/application/common/errors.js";
import type { LoanSettled } from "../../src/domain/loans/loan.js";
import { ChangeTracker } from "../../src/infrastructure/persistence/change-tracker.js";
import { createRepositories } from "../../src/infrastructure/persistence/repositories.js";
import { loans } from "../../src/infrastructure/persistence/schema.js";
import { problem } from "./support/client.js";
import { startApp, Today, type TestApp } from "./support/harness.js";

describe("domain events", () => {
  let t: TestApp;

  beforeEach(async () => {
    t = await startApp();
  });

  afterEach(() => t.close());

  it("publish LoanSettled for an early settlement", async () => {
    const loan = await t.api.activeLoan();
    const quote = await t.api.quote(loan.id);
    await t.api.pay(loan.id, quote.settlementAmount);

    expect(t.events.received<LoanSettled>("LoanSettled")).toEqual([
      {
        type: "LoanSettled",
        loanId: loan.id,
        borrowerId: loan.borrowerId,
        settledOn: Today,
        early: true,
        totalPaid: quote.settlementAmount,
        interestPaid: expect.any(Number),
        occurredAt: t.clock.now(),
      },
    ]);
  });

  it("publish LoanSettled at maturity when repaid on schedule", async () => {
    const loan = await t.api.activeLoan({ principal: 3_000, rate: 0, term: 3, start: "2025-11-01" });
    for (const date of ["2025-12-01", "2026-01-01", "2026-02-01"]) {
      await t.api.pay(loan.id, 1_000, { date });
    }

    const settled = t.events.received<LoanSettled>("LoanSettled");
    expect(settled.map((e) => [e.loanId, e.settledOn, e.early, e.totalPaid, e.interestPaid])).toEqual([[loan.id, "2026-02-01", false, 3_000, 0]]);
  });

  it("publish nothing for a refused payment", async () => {
    const loan = await t.api.activeLoan();
    problem(await t.api.postPayment(loan.id, 99_999), 422);
    expect(t.events.events).toEqual([]);
  });

  it("are published after the change is saved, so a failing subscriber does not undo it", async () => {
    t.app.events.register("LoanSettled", () => {
      throw new Error("Subscriber failed");
    });
    const loan = await t.api.activeLoan();
    const quote = await t.api.quote(loan.id);
    await t.api.pay(loan.id, quote.settlementAmount);

    expect((await t.api.loan(loan.id)).status).toBe("Settled");
    expect(t.events.received<LoanSettled>("LoanSettled")).toHaveLength(1);
  });
});

describe("concurrency", () => {
  let t: TestApp;

  beforeEach(async () => {
    t = await startApp();
  });

  afterEach(() => t.close());

  function session(actor: string) {
    const tracker = new ChangeTracker(t.database.db, actor, t.clock.now());
    return { tracker, repositories: createRepositories({ db: t.database.db, tracker, now: t.clock.now() }) };
  }

  const versionOf = (id: number) => t.database.db.select({ version: loans.version }).from(loans).where(eq(loans.id, id)).get()?.version;
  const details = { paymentDate: Today, amount: 1_000, reference: null, overpaymentOption: "ReduceTerm" as const, recordedBy: "cashier1" };

  it("refuses two payments on the same copy of a loan", async () => {
    const loan = await t.api.activeLoan();
    const first = session("cashier1");
    const second = session("cashier2");
    const firstCopy = first.repositories.loans.get(loan.id);
    const secondCopy = second.repositories.loans.get(loan.id);

    first.repositories.payments.add(firstCopy!.recordPayment(details, Today, t.clock.now()));
    first.tracker.flush();
    second.repositories.payments.add(secondCopy!.recordPayment(details, Today, t.clock.now()));

    expect(() => second.tracker.flush()).toThrow(ConflictError);
    expect((await t.api.loan(loan.id)).balance.totalPaid).toBe(1_000);
  });

  it("refuses a stale cancellation after activation", async () => {
    const draft = await t.api.draft();
    const stale = session("officer2");
    const copy = stale.repositories.loans.get(draft.id);
    await t.client.post(`/api/loans/${draft.id}/activate`);

    copy!.cancel("officer2", "Changed mind", t.clock.now());

    expect(() => stale.tracker.flush()).toThrow(`Loan ${draft.id} was changed by someone else; reload it and try again.`);
    expect((await t.api.loan(draft.id)).status).toBe("Active");
  });

  it("serialises competing payments so the second sees the first", async () => {
    const loan = await t.api.activeLoan();
    const quote = await t.api.quote(loan.id);
    const [first, second] = await Promise.all([t.api.postPayment(loan.id, quote.settlementAmount), t.api.postPayment(loan.id, quote.settlementAmount)]);

    expect(first.status).toBe(201);
    expect(problem(second, 422).code).toBe("loan_not_active");
  });

  it("raises the loan version with every payment", async () => {
    const loan = await t.api.activeLoan();
    const before = versionOf(loan.id) as number;
    await t.api.pay(loan.id, 100);
    expect(versionOf(loan.id)).toBe(before + 1);
  });
});
