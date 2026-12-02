import { afterAll, afterEach, beforeAll, beforeEach, describe, expect, it } from "vitest";
import type { InstalmentDue, LoanInArrears } from "../../src/domain/loans/loan.js";
import { createServicingJob } from "../../src/infrastructure/jobs/servicing-job.js";
import { created, problem } from "./support/client.js";
import { FirstDue, Instalment, SecondDue, startApp, Today, type TestApp } from "./support/harness.js";

describe("servicing API", () => {
  let t: TestApp;

  beforeAll(async () => {
    t = await startApp({ actor: "officer9" });
  });

  afterAll(() => t.close());

  it("reviews active loans and records the totals", async () => {
    await t.api.activeLoan();
    await t.api.draft();

    const response = await t.client.post("/api/servicing/run");
    const run = created(response);

    expect(response.location).toBe(`/api/servicing/runs/${run.id}`);
    expect([run.runDate, run.trigger, run.runBy]).toEqual([Today, "Manual", "officer9"]);
    expect(run.loansReviewed).toBeGreaterThanOrEqual(1);
    expect(run.loansInArrears).toBeGreaterThanOrEqual(1);
    expect(run.amountInArrears).toBeGreaterThanOrEqual(2_132.38);
  });

  it("raises each event once however often the review runs", async () => {
    const loan = await t.api.activeLoan();
    await t.api.runServicing();
    await t.api.runServicing();

    const due = t.events.received<InstalmentDue>("InstalmentDue").filter((e) => e.loanId === loan.id);
    expect(due.map((e) => [e.instalmentNumber, e.dueDate, e.amountDue, e.borrowerId])).toEqual([
      [1, FirstDue, Instalment, loan.borrowerId],
      [2, SecondDue, Instalment, loan.borrowerId],
    ]);
    const arrears = t.events.received<LoanInArrears>("LoanInArrears").filter((e) => e.loanId === loan.id);
    expect(arrears.map((e) => [e.arrearsAmount, e.oldestDueDate, e.daysInArrears])).toEqual([[2_132.38, FirstDue, 34]]);
  });

  it("raises nothing for a loan paid up to date", async () => {
    const loan = await t.api.activeLoan({ start: "2026-02-16" });
    await t.api.pay(loan.id, Instalment);
    await t.api.runServicing();

    expect(t.events.received<InstalmentDue>("InstalmentDue").some((e) => e.loanId === loan.id)).toBe(false);
    expect(t.events.received<LoanInArrears>("LoanInArrears").some((e) => e.loanId === loan.id)).toBe(false);
  });

  it("lists loans flagged in arrears until they are paid", async () => {
    const loan = await t.api.activeLoan();
    await t.api.runServicing();

    const flagged = await t.client.getOk(`/api/loans?borrowerId=${loan.borrowerId}&inArrears=true`);
    await t.api.pay(loan.id, 2_132.38);
    const cleared = await t.client.getOk(`/api/loans?borrowerId=${loan.borrowerId}&inArrears=false`);

    expect(flagged.items.map((l: any) => l.arrearsSince)).toEqual([FirstDue]);
    expect(cleared.items.map((l: any) => l.id)).toEqual([loan.id]);
  });

  it("lists, filters and reads runs", async () => {
    const run = await t.api.runServicing();

    const manual = await t.client.getOk("/api/servicing/runs?trigger=Manual&from=2026-03-16&to=2026-03-16");
    const scheduled = await t.client.getOk("/api/servicing/runs?trigger=Scheduled");

    expect(manual.items.map((r: any) => r.id)).toContain(run.id);
    expect(manual.items[0].id).toBe(run.id);
    expect(scheduled.items).toEqual([]);
    expect(await t.client.getOk(`/api/servicing/runs/${run.id}`)).toEqual(run);
    expect(problem(await t.client.get("/api/servicing/runs/999999"), 404).detail).toBe("Servicing run 999999 was not found.");
    problem(await t.client.get("/api/servicing/runs?trigger=Hourly"), 400);
  });
});

describe("daily servicing job", () => {
  let t: TestApp;

  beforeEach(async () => {
    t = await startApp();
  });

  afterEach(() => t.close());

  const hour = 60 * 60_000;

  it("reviews loans on start-up and then once a day", async () => {
    const loan = await t.api.activeLoan();
    const messages: string[] = [];
    const job = createServicingJob({
      servicing: t.app.services.servicing,
      clock: t.clock,
      intervalMs: hour,
      logger: { info: (message) => messages.push(message), error: (message) => messages.push(message) },
    });

    job.start();
    await t.clock.advance(0);
    await t.clock.advance(hour);
    t.clock.set(new Date("2026-04-11T09:00:00Z"));
    await t.clock.advance(hour);
    job.stop();

    const runs = (await t.client.getOk("/api/servicing/runs")).items;
    expect(runs.map((r: any) => [r.runDate, r.trigger, r.runBy, r.instalmentsFallenDue])).toEqual([
      ["2026-04-11", "Scheduled", "system", 1],
      [Today, "Scheduled", "system", 2],
    ]);
    expect(messages).toContain("Reviewed loans for 2026-03-16: 1 loans, 2 instalments fell due, 1 loans entered arrears.");
    expect(t.events.received<InstalmentDue>("InstalmentDue").some((e) => e.loanId === loan.id && e.instalmentNumber === 3)).toBe(true);
    expect(t.clock.pendingTimers).toBe(0);
  });

  it("runs alongside manual runs and skips a day already run", async () => {
    await t.api.runServicing();
    expect(await t.app.services.servicing.runDue()).not.toBeNull();
    expect(await t.app.services.servicing.runDue()).toBeNull();
  });

  it("keeps running after a failure", async () => {
    const errors: string[] = [];
    const job = createServicingJob({
      servicing: t.app.services.servicing,
      clock: t.clock,
      intervalMs: hour,
      logger: { info: () => {}, error: (message) => errors.push(message) },
    });
    t.database.close();

    job.start();
    await t.clock.advance(0);

    expect(errors).toEqual(["Daily servicing job failed; it will try again at its next run."]);
    expect(t.clock.pendingTimers).toBe(1);
    job.stop();
  });
});
