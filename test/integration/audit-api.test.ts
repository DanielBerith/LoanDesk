import { afterEach, beforeEach, describe, expect, it } from "vitest";
import { created, ok, problem } from "./support/client.js";
import { startApp, type TestApp } from "./support/harness.js";

describe("audit trail", () => {
  let t: TestApp;

  beforeEach(async () => {
    t = await startApp({ actor: "auditor1" });
  });

  afterEach(() => t.close());

  const count = async (query: string) => (await t.client.getOk(`/api/audit?${query}&pageSize=1`)).totalCount;

  it("records the creation of a borrower with the actor and time", async () => {
    const borrower = await t.api.createBorrower();
    const [entry] = await t.api.auditOf("Borrower", borrower.id);
    expect(entry).toMatchObject({
      entityType: "Borrower",
      entityId: String(borrower.id),
      action: "Created",
      summary: "Borrower created",
      actor: "auditor1",
      occurredAt: "2026-03-16T09:00:00.000Z",
    });
    expect(entry.changes).toMatchObject({ borrowerNumber: borrower.borrowerNumber, email: borrower.email, isActive: true });
  });

  it("records every status change of a loan", async () => {
    const loan = await t.api.activeLoan();
    const quote = await t.api.quote(loan.id);
    await t.client.as("cashier1").post(`/api/loans/${loan.id}/payments`, { amount: quote.settlementAmount });

    const entries = (await t.api.auditOf("Loan", loan.id)).reverse();
    expect(entries.map((e) => [e.summary, e.actor])).toEqual([
      ["Loan created", "auditor1"],
      ["Status changed from Draft to Active", "auditor1"],
      ["Status changed from Active to Settled", "cashier1"],
    ]);
    expect(entries[1].changes.activatedBy).toEqual({ from: null, to: "auditor1" });
  });

  it("records each stored instalment on activation", async () => {
    await t.api.activeLoan({ principal: 6_000, term: 6 });
    expect(await count("entityType=Instalment&action=Created")).toBe(6);
  });

  it("records a payment with its split and allocations", async () => {
    const loan = await t.api.activeLoan();
    const receipt = await t.api.pay(loan.id, 500, { reference: "AUD-1" });

    const [entry] = await t.api.auditOf("Payment", receipt.payment.id);
    expect(entry).toMatchObject({ action: "Created", occurredAt: "2026-03-16T09:00:00.000Z" });
    expect(entry.changes).toMatchObject({ amount: 500, interestPaid: 120, reference: "AUD-1" });
    const allocations = (await t.client.getOk("/api/audit?entityType=PaymentAllocation&pageSize=100")).items;
    expect(allocations.map((a: any) => a.changes)).toEqual([expect.objectContaining({ paymentId: receipt.payment.id, instalmentNumber: 1, interest: 120, principal: 380 })]);
  });

  it("records the instalments removed when the term is shortened", async () => {
    const loan = await t.api.activeLoan();
    await t.api.pay(loan.id, 5_132.38, { option: "ReduceTerm" });
    expect(await count("entityType=Instalment&action=Deleted")).toBe(3);
    expect(await count("entityType=Instalment&action=Updated")).toBeGreaterThan(0);
  });

  it("records servicing runs", async () => {
    const run = await t.api.runServicing();
    const [entry] = await t.api.auditOf("ServicingRun", run.id);
    expect(entry).toMatchObject({ summary: "ServicingRun created", actor: "auditor1" });
    expect(entry.changes).toMatchObject({ trigger: "Manual", runDate: "2026-03-16" });
  });

  it("records anonymous when no actor is given", async () => {
    const borrower = created(await t.client.as(" ").post("/api/borrowers", { borrowerNumber: "B-900", displayName: "Borrower 900", email: "borrower900@example.com" }));
    expect((await t.api.auditOf("Borrower", borrower.id))[0].actor).toBe("anonymous");
  });

  it("leaves no entries for refused requests", async () => {
    const loan = await t.api.activeLoan();
    const before = await count("action=Created");
    const updatesBefore = await count("action=Updated");

    problem(await t.api.postPayment(loan.id, 50_000), 422);
    problem(await t.client.post(`/api/loans/${loan.id}/activate`), 409);

    expect([await count("action=Created"), await count("action=Updated")]).toEqual([before, updatesBefore]);
  });

  it("filters by action, actor and dates", async () => {
    const borrower = await t.api.createBorrower();
    ok(await t.client.as("auditor2").put(`/api/borrowers/${borrower.id}`, { displayName: "Borrower Renamed", email: borrower.email }));

    const updates = (await t.client.getOk(`/api/audit?entityType=Borrower&action=Updated&actor=auditor2`)).items;
    expect(updates.map((e: any) => [e.entityId, e.summary])).toEqual([[String(borrower.id), "Changed displayName"]]);
    expect((await t.client.getOk("/api/audit?from=2026-03-17")).items).toEqual([]);
    problem(await t.client.get("/api/audit?action=Renamed"), 400);
  });
});
