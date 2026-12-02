import { z } from "zod";
import { Borrower } from "../../domain/borrowers/borrower.js";
import { ConflictError } from "../common/errors.js";
import { mapPage, type Paged } from "../common/paging.js";
import { code, email, object, pagingShape, parse, query, text } from "../common/validation.js";
import { found, type AppUnitOfWork, type Repositories } from "../repositories.js";

export const BorrowerEntity = "Borrower";

export interface BorrowerDto {
  id: number;
  borrowerNumber: string;
  displayName: string;
  email: string;
  isActive: boolean;
  createdAt: Date;
}

export function toBorrowerDto(borrower: Borrower): BorrowerDto {
  return {
    id: borrower.id,
    borrowerNumber: borrower.borrowerNumber,
    displayName: borrower.displayName,
    email: borrower.email,
    isActive: borrower.isActive,
    createdAt: borrower.createdAt,
  };
}

const details = {
  displayName: text(Borrower.DisplayNameMaxLength),
  email: email(Borrower.EmailMaxLength),
};

export const createBorrowerRequest = object({ borrowerNumber: code(Borrower.NumberMaxLength), ...details });

export const updateBorrowerRequest = object(details);

export const borrowerQuery = z.object({
  search: query.text(100),
  isActive: query.boolean(),
  ...pagingShape,
});

export class BorrowerService {
  readonly #uow: AppUnitOfWork;

  constructor(uow: AppUnitOfWork) {
    this.#uow = uow;
  }

  list(input: unknown): Paged<BorrowerDto> {
    const filter = parse(borrowerQuery, input);
    return this.#uow.read((tx) => mapPage(tx.borrowers.list(filter), toBorrowerDto));
  }

  get(id: number): BorrowerDto {
    return this.#uow.read((tx) => toBorrowerDto(found(tx.borrowers.get(id), BorrowerEntity, id)));
  }

  create(actor: string, input: unknown): Promise<BorrowerDto> {
    const request = parse(createBorrowerRequest, input);
    return this.#uow.write(actor, (tx) => {
      const borrower = Borrower.create(request.borrowerNumber, request.displayName, request.email, tx.now);
      if (tx.borrowers.numberTaken(borrower.borrowerNumber)) {
        throw new ConflictError(`Borrower number ${borrower.borrowerNumber} is already in use.`);
      }
      ensureEmailIsFree(tx, borrower.email, null);
      tx.borrowers.add(borrower);
      tx.save();
      return toBorrowerDto(borrower);
    });
  }

  update(actor: string, id: number, input: unknown): Promise<BorrowerDto> {
    const request = parse(updateBorrowerRequest, input);
    return this.#uow.write(actor, (tx) => {
      const borrower = found(tx.borrowers.get(id), BorrowerEntity, id);
      borrower.updateDetails(request.displayName, request.email);
      ensureEmailIsFree(tx, borrower.email, borrower.id);
      return toBorrowerDto(borrower);
    });
  }

  deactivate(actor: string, id: number): Promise<BorrowerDto> {
    return this.#uow.write(actor, (tx) => {
      const borrower = found(tx.borrowers.get(id), BorrowerEntity, id);
      borrower.deactivate(tx.loans.openCount(id));
      return toBorrowerDto(borrower);
    });
  }

  activate(actor: string, id: number): Promise<BorrowerDto> {
    return this.#uow.write(actor, (tx) => {
      const borrower = found(tx.borrowers.get(id), BorrowerEntity, id);
      borrower.activate();
      return toBorrowerDto(borrower);
    });
  }
}

function ensureEmailIsFree(tx: Repositories, address: string, exceptBorrowerId: number | null): void {
  if (tx.borrowers.emailTaken(address, exceptBorrowerId)) {
    throw new ConflictError(`Email ${address} is already used by another borrower.`);
  }
}
