import { afterEach, beforeEach, describe, expect, it } from "vitest";
import { problem } from "./support/client.js";
import { startApp, type TestApp } from "./support/harness.js";

describe("problem details", () => {
  let t: TestApp;

  beforeEach(async () => {
    t = await startApp();
  });

  afterEach(() => t.close());

  it("answers 404 for an unknown route", async () => {
    expect(problem(await t.client.get("/api/does-not-exist"), 404).detail).toBe("No endpoint answers GET /api/does-not-exist.");
  });

  it("answers 400 for malformed JSON", async () => {
    expect(problem(await t.client.raw("POST", "/api/loans", '{ "borrowerId": '), 400).title).toBe("The request could not be read.");
  });

  it("answers 415 for a body that is not JSON", async () => {
    problem(await t.client.raw("POST", "/api/borrowers", "displayName=x", "application/x-www-form-urlencoded"), 415);
  });

  it("does not match a route with an id that is not a positive whole number", async () => {
    problem(await t.client.get("/api/loans/abc"), 404);
    problem(await t.client.get("/api/loans/0/schedule"), 404);
    problem(await t.client.get("/api/loans/1/payments/1.5"), 404);
  });

  it("answers 400 for an unknown value in a query", async () => {
    const body = problem(await t.client.get("/api/loans?status=Archived"), 400);
    expect(body.errors).toEqual({ status: ["Must be one of: Draft, Active, Settled, Cancelled."] });
  });

  it("uses the standard shape for validation problems", async () => {
    const body = problem(await t.client.post("/api/borrowers", { displayName: "" }), 400);
    expect(body).toMatchObject({ status: 400, title: "One or more validation errors occurred." });
    expect(body.type).toContain("rfc9110");
    expect(Object.keys(body.errors)).toEqual(["borrowerNumber", "displayName", "email"]);
  });

  it("treats a body that is not an object as a validation problem", async () => {
    expect(problem(await t.client.raw("POST", "/api/loans", "[1, 2]"), 400).errors.body).toEqual(["Must be an object."]);
  });

  it("uses 422 with a code for broken business rules", async () => {
    const draft = await t.api.draft();
    const body = problem(await t.client.get(`/api/loans/${draft.id}/settlement-quote`), 422);
    expect(body).toMatchObject({ status: 422, title: "A business rule was broken.", code: "loan_not_active" });
    expect(body.type).toContain("rfc4918");
  });

  it("uses 409 with a code for invalid status transitions", async () => {
    const loan = await t.api.activeLoan();
    const body = problem(await t.client.post(`/api/loans/${loan.id}/cancel`, { reason: "Too late" }), 409);
    expect(body).toMatchObject({ status: 409, code: "invalid_status_transition", detail: "Loan cannot move from Active to Cancelled." });
  });
});
