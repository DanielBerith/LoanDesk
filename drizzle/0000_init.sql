CREATE TABLE `audit_entries` (
	`id` integer PRIMARY KEY AUTOINCREMENT NOT NULL,
	`entity_type` text NOT NULL,
	`entity_id` text NOT NULL,
	`action` text NOT NULL,
	`summary` text NOT NULL,
	`changes` text NOT NULL,
	`actor` text NOT NULL,
	`occurred_at` text NOT NULL
);
--> statement-breakpoint
CREATE INDEX `ix_audit_entries_entity` ON `audit_entries` (`entity_type`,`entity_id`);--> statement-breakpoint
CREATE INDEX `ix_audit_entries_occurred_at` ON `audit_entries` (`occurred_at`);--> statement-breakpoint
CREATE TABLE `borrowers` (
	`id` integer PRIMARY KEY AUTOINCREMENT NOT NULL,
	`version` integer NOT NULL,
	`borrower_number` text NOT NULL,
	`display_name` text NOT NULL,
	`email` text NOT NULL,
	`is_active` integer NOT NULL,
	`created_at` text NOT NULL
);
--> statement-breakpoint
CREATE UNIQUE INDEX `ux_borrowers_borrower_number` ON `borrowers` (`borrower_number`);--> statement-breakpoint
CREATE UNIQUE INDEX `ux_borrowers_email` ON `borrowers` (`email`);--> statement-breakpoint
CREATE TABLE `instalments` (
	`id` integer PRIMARY KEY AUTOINCREMENT NOT NULL,
	`loan_id` integer NOT NULL,
	`number` integer NOT NULL,
	`due_date` text NOT NULL,
	`principal_due` real NOT NULL,
	`interest_due` real NOT NULL,
	`principal_paid` real NOT NULL,
	`interest_paid` real NOT NULL,
	`paid_on` text,
	`due_notice_raised` integer NOT NULL,
	FOREIGN KEY (`loan_id`) REFERENCES `loans`(`id`) ON UPDATE no action ON DELETE no action
);
--> statement-breakpoint
CREATE UNIQUE INDEX `ux_instalments_loan_number` ON `instalments` (`loan_id`,`number`);--> statement-breakpoint
CREATE TABLE `loans` (
	`id` integer PRIMARY KEY AUTOINCREMENT NOT NULL,
	`version` integer NOT NULL,
	`borrower_id` integer NOT NULL,
	`principal` real NOT NULL,
	`annual_interest_rate` real NOT NULL,
	`term_months` integer NOT NULL,
	`start_date` text NOT NULL,
	`purpose` text,
	`status` text NOT NULL,
	`instalment_amount` real NOT NULL,
	`maturity_date` text,
	`total_paid` real NOT NULL,
	`interest_paid` real NOT NULL,
	`capital_paid` real NOT NULL,
	`last_payment_date` text,
	`arrears_since` text,
	`created_by` text NOT NULL,
	`created_at` text NOT NULL,
	`activated_by` text,
	`activated_at` text,
	`settled_on` text,
	`cancelled_by` text,
	`cancelled_at` text,
	`cancellation_reason` text,
	FOREIGN KEY (`borrower_id`) REFERENCES `borrowers`(`id`) ON UPDATE no action ON DELETE no action
);
--> statement-breakpoint
CREATE INDEX `ix_loans_borrower_id` ON `loans` (`borrower_id`);--> statement-breakpoint
CREATE INDEX `ix_loans_status` ON `loans` (`status`);--> statement-breakpoint
CREATE INDEX `ix_loans_start_date` ON `loans` (`start_date`);--> statement-breakpoint
CREATE TABLE `payment_allocations` (
	`id` integer PRIMARY KEY AUTOINCREMENT NOT NULL,
	`payment_id` integer NOT NULL,
	`instalment_number` integer NOT NULL,
	`interest` real NOT NULL,
	`principal` real NOT NULL,
	FOREIGN KEY (`payment_id`) REFERENCES `payments`(`id`) ON UPDATE no action ON DELETE no action
);
--> statement-breakpoint
CREATE INDEX `ix_payment_allocations_payment_id` ON `payment_allocations` (`payment_id`);--> statement-breakpoint
CREATE TABLE `payments` (
	`id` integer PRIMARY KEY AUTOINCREMENT NOT NULL,
	`version` integer NOT NULL,
	`loan_id` integer NOT NULL,
	`payment_date` text NOT NULL,
	`amount` real NOT NULL,
	`reference` text,
	`interest_paid` real NOT NULL,
	`principal_paid` real NOT NULL,
	`capital_prepaid` real NOT NULL,
	`is_settlement` integer NOT NULL,
	`overpayment_option` text,
	`recorded_by` text NOT NULL,
	`recorded_at` text NOT NULL,
	FOREIGN KEY (`loan_id`) REFERENCES `loans`(`id`) ON UPDATE no action ON DELETE no action
);
--> statement-breakpoint
CREATE INDEX `ix_payments_loan_date` ON `payments` (`loan_id`,`payment_date`);--> statement-breakpoint
CREATE UNIQUE INDEX `ux_payments_loan_reference` ON `payments` (`loan_id`,`reference`);--> statement-breakpoint
CREATE TABLE `servicing_runs` (
	`id` integer PRIMARY KEY AUTOINCREMENT NOT NULL,
	`version` integer NOT NULL,
	`run_date` text NOT NULL,
	`trigger` text NOT NULL,
	`run_by` text NOT NULL,
	`ran_at` text NOT NULL,
	`loans_reviewed` integer NOT NULL,
	`instalments_fallen_due` integer NOT NULL,
	`loans_entered_arrears` integer NOT NULL,
	`loans_in_arrears` integer NOT NULL,
	`amount_in_arrears` real NOT NULL
);
--> statement-breakpoint
CREATE INDEX `ix_servicing_runs_run_date` ON `servicing_runs` (`run_date`);