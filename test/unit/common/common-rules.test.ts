import { describe, expect, it } from "vitest";
import { pageOf, paged } from "../../../src/application/common/paging.js";
import { summarize } from "../../../src/domain/auditing/audit-entry.js";
import {
  addDays,
  addMonths,
  dateOf,
  daysBetween,
  isDateOnly,
} from "../../../src/domain/common/dates.js";
import { BusinessRuleError, InvalidStatusTransitionError } from "../../../src/domain/common/errors.js";
import { Guard } from "../../../src/domain/common/guard.js";
import { hasAtMostDecimals, round, sum } from "../../../src/domain/common/numbers.js";
import { StatusTransitions } from "../../../src/domain/common/status-transitions.js";
import { containsPattern, escapeLike } from "../../../src/infrastructure/persistence/repository.js";

describe("rounding", () => {
  it.each([
    [1.005, 2, 1.01],
    [2.675, 2, 2.68],
    [1.004, 2, 1],
    [-1.005, 2, -1.01],
    [0.125, 2, 0.13],
    [9.5238095, 2, 9.52],
    [97.895, 2, 97.9],
    [0.05, 1, 0.1],
    [-0.004, 2, 0],
  ])("rounds %d to %d decimals, half away from zero, as %d", (value, decimals, expected) => {
    expect(round(value, decimals)).toBe(expected);
  });

  it("adds amounts without binary noise", () => {
    expect(sum([0.1, 0.2])).toBe(0.3);
    expect(sum([1_000_000.01, 0.02, 0.03])).toBe(1_000_000.06);
  });

  it("counts decimals", () => {
    expect(hasAtMostDecimals(12.5, 2)).toBe(true);
    expect(hasAtMostDecimals(12.505, 2)).toBe(false);
    expect(hasAtMostDecimals(Number.NaN, 2)).toBe(false);
  });
});

describe("dates", () => {
  it("are checked as real calendar dates", () => {
    expect(isDateOnly("2028-02-29")).toBe(true);
    expect(isDateOnly("2026-02-29")).toBe(false);
    expect(isDateOnly("2026-3-1")).toBe(false);
  });

  it("move by days and months, keeping the end of the month", () => {
    expect(addDays("2026-02-27", 3)).toBe("2026-03-02");
    expect(addMonths("2026-01-31", 1)).toBe("2026-02-28");
    expect(addMonths("2026-03-31", -1)).toBe("2026-02-28");
    expect(addMonths("2026-11-15", 3)).toBe("2027-02-15");
  });

  it("count the days between them", () => {
    expect(daysBetween("2026-03-01", "2026-03-16")).toBe(15);
    expect(daysBetween("2026-03-16", "2026-03-01")).toBe(-15);
  });

  it("take the date of a moment in UTC", () => {
    expect(dateOf(new Date("2026-03-16T23:59:59.999Z"))).toBe("2026-03-16");
  });
});

describe("status transitions", () => {
  const statuses = ["Draft", "Open", "Closed", "Cancelled"] as const;
  const transitions = new StatusTransitions<(typeof statuses)[number]>("Order", statuses)
    .allow("Draft", "Open", "Cancelled")
    .allow("Open", "Closed", "Cancelled");

  it("list the allowed moves in declared order", () => {
    expect(transitions.allowedFrom("Draft")).toEqual(["Open", "Cancelled"]);
    expect(transitions.allowedFrom("Closed")).toEqual([]);
    expect(transitions.isFinal("Cancelled")).toBe(true);
  });

  it("reject any other move", () => {
    expect(() => transitions.ensureCanTransition("Draft", "Open")).not.toThrow();
    const error = (() => {
      try {
        transitions.ensureCanTransition("Closed", "Open");
      } catch (caught) {
        return caught;
      }
      return undefined;
    })();
    expect(error).toBeInstanceOf(InvalidStatusTransitionError);
    expect((error as InvalidStatusTransitionError).message).toBe("Order cannot move from Closed to Open.");
    expect((error as InvalidStatusTransitionError).code).toBe("invalid_status_transition");
  });
});

describe("guards", () => {
  it("trim text and treat blank optional text as missing", () => {
    expect(Guard.text("  Borrower 001 ", "Name", 20)).toBe("Borrower 001");
    expect(Guard.optionalText("   ", "Notes", 20)).toBeNull();
    expect(Guard.optionalText(" Vehicle ", "Notes", 20)).toBe("Vehicle");
    expect(Guard.positiveAmount(12.5, "Amount")).toBe(12.5);
  });

  it.each([
    [() => Guard.text(" ", "Name", 20), "required", "Name is required."],
    [() => Guard.text("x".repeat(21), "Name", 20), "too_long", "Name must be at most 20 characters."],
    [() => Guard.positiveAmount(0, "Amount"), "invalid_amount", "Amount must be greater than zero."],
    [() => Guard.positiveAmount(1.005, "Amount"), "invalid_amount", "Amount can have at most 2 decimals."],
  ])("raise a coded rule error %#", (act, code, message) => {
    expect(act).toThrow(BusinessRuleError);
    expect(act).toThrow(message);
    try {
      act();
    } catch (error) {
      expect((error as BusinessRuleError).code).toBe(code);
    }
  });
});

describe("paging and search", () => {
  it("works out the pages", () => {
    expect(paged([1, 2], 1, 2, 5)).toEqual({ items: [1, 2], page: 1, pageSize: 2, totalCount: 5, totalPages: 3, hasPreviousPage: false, hasNextPage: true });
    expect(paged([], 1, 20, 0)).toMatchObject({ totalPages: 0, hasNextPage: false });
  });

  it("pages a list in memory with the default page size", () => {
    const numbers = Array.from({ length: 45 }, (_, i) => i + 1);
    expect(pageOf(numbers, {}).items).toHaveLength(20);
    expect(pageOf(numbers, { page: 3 })).toMatchObject({ items: [41, 42, 43, 44, 45], totalPages: 3, hasNextPage: false, hasPreviousPage: true });
  });

  it("takes wildcards in a search literally", () => {
    expect(escapeLike("50%_off\\")).toBe("50\\%\\_off\\\\");
    expect(containsPattern("  chairs ")).toBe("%chairs%");
  });
});

describe("audit summaries", () => {
  it("describe what happened", () => {
    expect(summarize("Supplier", "Created", { code: "SUP-A" })).toBe("Supplier created");
    expect(summarize("Supplier", "Deleted", {})).toBe("Supplier deleted");
    expect(summarize("Tender", "Updated", { status: { from: "Draft", to: "Open" }, openedAt: { from: null, to: "x" } })).toBe(
      "Status changed from Draft to Open",
    );
    expect(summarize("Category", "Updated", { isActive: { from: true, to: false } })).toBe("Category deactivated");
    expect(summarize("Tender", "Updated", { deadline: { from: 1, to: 2 }, deadlineExtensions: { from: 0, to: 1 } })).toBe(
      "Changed deadline, deadlineExtensions",
    );
  });
});
