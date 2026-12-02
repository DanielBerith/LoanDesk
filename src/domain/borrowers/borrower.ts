import { AggregateRoot } from "../common/entity.js";
import { BusinessRuleError } from "../common/errors.js";
import { Guard } from "../common/guard.js";

export interface BorrowerState {
  id: number;
  version: number;
  borrowerNumber: string;
  displayName: string;
  email: string;
  isActive: boolean;
  createdAt: Date;
}

export class Borrower extends AggregateRoot {
  static readonly NumberMaxLength = 20;
  static readonly DisplayNameMaxLength = 100;
  static readonly EmailMaxLength = 254;

  readonly borrowerNumber: string;
  readonly createdAt: Date;
  #displayName: string;
  #email: string;
  #isActive: boolean;

  private constructor(state: BorrowerState) {
    super(state.id, state.version);
    this.borrowerNumber = state.borrowerNumber;
    this.createdAt = state.createdAt;
    this.#displayName = state.displayName;
    this.#email = state.email;
    this.#isActive = state.isActive;
  }

  static create(borrowerNumber: string, displayName: string, email: string, now: Date): Borrower {
    const borrower = new Borrower({
      id: 0,
      version: 0,
      borrowerNumber: Guard.text(borrowerNumber, "Borrower number", Borrower.NumberMaxLength).toUpperCase(),
      displayName: "",
      email: "",
      isActive: true,
      createdAt: now,
    });
    borrower.updateDetails(displayName, email);
    return borrower;
  }

  static restore(state: BorrowerState): Borrower {
    return new Borrower(state);
  }

  get displayName(): string { return this.#displayName; }
  get email(): string { return this.#email; }
  get isActive(): boolean { return this.#isActive; }

  updateDetails(displayName: string, email: string): void {
    const name = Guard.text(displayName, "Display name", Borrower.DisplayNameMaxLength);
    const address = Guard.text(email, "Email", Borrower.EmailMaxLength).toLowerCase();
    this.#displayName = name;
    this.#email = address;
  }

  ensureCanBorrow(): void {
    if (!this.#isActive) {
      throw new BusinessRuleError("borrower_inactive", `Borrower ${this.borrowerNumber} is inactive and cannot take out a loan.`);
    }
  }

  /** The caller says how many draft or active loans the borrower still has. */
  deactivate(openLoans: number): void {
    if (!this.#isActive) {
      throw new BusinessRuleError("borrower_already_inactive", `Borrower ${this.borrowerNumber} is already inactive.`);
    }
    if (openLoans > 0) {
      throw new BusinessRuleError(
        "borrower_has_open_loans",
        `Borrower ${this.borrowerNumber} has ${openLoans} open loan${openLoans === 1 ? "" : "s"} and cannot be deactivated.`,
      );
    }
    this.#isActive = false;
  }

  activate(): void {
    if (this.#isActive) {
      throw new BusinessRuleError("borrower_already_active", `Borrower ${this.borrowerNumber} is already active.`);
    }
    this.#isActive = true;
  }
}
