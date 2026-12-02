import { ArrearsService } from "./arrears/arrears-service.js";
import { AuditService } from "./audit/audit-service.js";
import { BorrowerService } from "./borrowers/borrower-service.js";
import type { Clock } from "./common/ports.js";
import { LoanService } from "./loans/loan-service.js";
import { PaymentService } from "./payments/payment-service.js";
import type { AppUnitOfWork, Repositories } from "./repositories.js";
import { ServicingService } from "./servicing/servicing-service.js";

export interface Services {
  borrowers: BorrowerService;
  loans: LoanService;
  payments: PaymentService;
  arrears: ArrearsService;
  servicing: ServicingService;
  audit: AuditService<Repositories>;
}

export function createServices(uow: AppUnitOfWork, clock: Clock): Services {
  return {
    borrowers: new BorrowerService(uow),
    loans: new LoanService(uow, clock),
    payments: new PaymentService(uow, clock),
    arrears: new ArrearsService(uow, clock),
    servicing: new ServicingService(uow),
    audit: new AuditService(uow),
  };
}
