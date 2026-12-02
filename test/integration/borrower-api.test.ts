import { afterAll, beforeAll, describe, expect, it } from "vitest";
import { created, fieldErrors, ok, problem, uniqueCode } from "./support/client.js";
import { startApp, type TestApp } from "./support/harness.js";

describe("borrower API", () => {
  let t: TestApp;

  beforeAll(async () => {
    t = await startApp();
  });

  afterAll(() => t.close());

  it("creates an active borrower with a location", async () => {
    const response = await t.client.post("/api/borrowers", { borrowerNumber: "b-501", displayName: "Borrower 501", email: "Borrower501@Example.com" });
    const borrower = created(response);
    expect(response.location).toBe(`/api/borrowers/${borrower.id}`);
    expect([borrower.borrowerNumber, borrower.email, borrower.isActive]).toEqual(["B-501", "borrower501@example.com", true]);
    expect(await t.client.getOk(`/api/borrowers/${borrower.id}`)).toEqual(borrower);
  });

  it("reports missing fields together", async () => {
    const body = problem(await t.client.post("/api/borrowers", { email: "bad" }), 400);
    expect(fieldErrors(body, "borrowerNumber")).toEqual(["Required."]);
    expect(fieldErrors(body, "displayName")).toEqual(["Required."]);
    expect(fieldErrors(body, "email")).toEqual(["Must be a valid email address."]);
  });

  it("keeps numbers and emails unique", async () => {
    const existing = await t.api.createBorrower();
    const sameNumber = await t.client.post("/api/borrowers", { borrowerNumber: existing.borrowerNumber.toLowerCase(), displayName: "Other", email: "other502@example.com" });
    const sameEmail = await t.client.post("/api/borrowers", { borrowerNumber: uniqueCode("B"), displayName: "Other", email: existing.email.toUpperCase() });

    expect(problem(sameNumber, 409).detail).toBe(`Borrower number ${existing.borrowerNumber} is already in use.`);
    expect(problem(sameEmail, 409).detail).toBe(`Email ${existing.email} is already used by another borrower.`);
  });

  it("updates name and email, but not to an email in use", async () => {
    const first = await t.api.createBorrower();
    const second = await t.api.createBorrower();

    const updated = ok(await t.client.put(`/api/borrowers/${second.id}`, { displayName: "Borrower Renamed", email: "renamed503@example.com" }));
    const clash = await t.client.put(`/api/borrowers/${second.id}`, { displayName: "Borrower Renamed", email: first.email });
    const same = await t.client.put(`/api/borrowers/${second.id}`, { displayName: "Borrower Renamed Again", email: "renamed503@example.com" });

    expect([updated.displayName, updated.email]).toEqual(["Borrower Renamed", "renamed503@example.com"]);
    problem(clash, 409);
    expect(ok(same).displayName).toBe("Borrower Renamed Again");
  });

  it("keeps a borrower with an open loan active", async () => {
    const borrower = await t.api.createBorrower();
    await t.api.draft({ borrowerId: borrower.id });
    const body = problem(await t.client.post(`/api/borrowers/${borrower.id}/deactivate`), 422);
    expect(body.code).toBe("borrower_has_open_loans");
  });

  it("deactivates and activates a borrower whose loans are closed", async () => {
    const borrower = await t.api.createBorrower();
    const draft = await t.api.draft({ borrowerId: borrower.id });
    ok(await t.client.post(`/api/loans/${draft.id}/cancel`, { reason: "Withdrawn" }));

    const inactive = ok(await t.client.post(`/api/borrowers/${borrower.id}/deactivate`));
    const again = problem(await t.client.post(`/api/borrowers/${borrower.id}/deactivate`), 422);
    const active = ok(await t.client.post(`/api/borrowers/${borrower.id}/activate`));

    expect(inactive.isActive).toBe(false);
    expect(again.code).toBe("borrower_already_inactive");
    expect(active.isActive).toBe(true);
  });

  it("searches, filters and pages the list", async () => {
    const first = await t.api.createBorrower();
    const second = await t.api.createBorrower();
    ok(await t.client.post(`/api/borrowers/${second.id}/deactivate`));

    const found = await t.client.getOk(`/api/borrowers?search=${first.borrowerNumber.slice(1).toLowerCase()}`);
    const inactive = await t.client.getOk("/api/borrowers?isActive=false&pageSize=100");
    const page = await t.client.getOk("/api/borrowers?pageSize=1&page=2");

    expect(found.items.map((b: any) => b.id)).toEqual([first.id]);
    expect(inactive.items.map((b: any) => b.id)).toContain(second.id);
    expect(inactive.items.map((b: any) => b.id)).not.toContain(first.id);
    expect(page.items).toHaveLength(1);
    expect(page.hasPreviousPage).toBe(true);
  });

  it("returns 404 for an unknown borrower", async () => {
    expect(problem(await t.client.get("/api/borrowers/999999"), 404).detail).toBe("Borrower 999999 was not found.");
    problem(await t.client.put("/api/borrowers/999999", { displayName: "Borrower X", email: "x@example.com" }), 404);
  });
});
