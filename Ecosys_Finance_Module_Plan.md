# Ecosys Finance Module: Feature Plan

## Purpose

Ecosys Finance is a full financial management module. It runs standalone or as the financial engine of the Ecosys platform. Initial target: Kenyan SMEs and large organisations, with an architecture that supports other markets.

## Platform foundations

- Multiple companies, branches and tenants, with data isolation between them
- Fiscal years and accounting periods, with period close and controlled reopening
- Users, roles and permissions, with maker-checker approvals and segregation of duties
- Approval limits by transaction type and value, and delegated approvals with an audit record
- Full audit trail, and attachments on any transaction
- Multi-currency with stored exchange rates and revaluation
- Import and export of data (CSV and Excel), and PDF output for statements and invoices
- Notifications and email for reminders, approvals and statements

## Core modules

### General Ledger
- Chart of accounts with configurable hierarchy and account types
- Manual and system-generated journals, with double-entry validation
- Recurring and reversing journals, opening balances, year-end closing
- Trial balance, and drill-down from the general ledger to source documents

### Accounts Payable
- Supplier master, supplier bills and credit notes
- Payment runs, full and partial payments, allocations
- Approval workflow for bills, supplier statements, ageing

### Accounts Receivable
- Customer master, invoices (manual and recurring), credit and debit notes
- Receipts, partial payments, allocations
- Customer statements, ageing, credit limits, automated payment reminders

### Cash and Banking
- Multiple bank and cash accounts, petty cash, cashbooks
- Bank statement import and matching, reconciliation
- Bank charges and transfers, cash position report
- Mobile money reconciliation (M-Pesa Paybill and Till)

### Tax
- Configurable tax codes and rates
- VAT input and output, exempt and zero-rated treatment
- Withholding tax on payables and receivables, with certificates
- Tax periods, tax reconciliation, return preparation and export
- KRA eTIMS integration as its own validated feature set

### Budgeting and Planning
- Annual and periodic budgets by department, branch, project and contract
- Budget submission, approval and revision
- Rolling forecasts and budget-versus-actual reports with variance analysis

### Cost and Project Accounting
- Cost centres, departments and allocations, including overheads
- Project and contract budgets, with cost capture for labour, materials, transport and subcontractors
- Work-in-progress and project revenue tracking
- Profitability by customer, contract, project, work order, department and site

### Fixed Assets
- Asset register with categories, tags, location and custodian
- Capitalisation, depreciation (book and tax wear-and-tear), transfers and revaluation
- Impairment, disposal and depreciation reports

### Financial Reporting
- Profit and loss, balance sheet, cash flow and trial balance
- AR and AP ageing, VAT and tax reports, bank reconciliation
- Budget versus actual, project profitability, cost centre performance
- Filters by date range, company and branch, with drill-down and controlled access

### Financial Intelligence (later)
- Cash flow forecasting and expense anomaly detection
- Transaction categorisation suggestions and budget variance explanations
- AI-assisted queries and summaries, with human review before any posting. AI does not post or alter transactions.

## Ecosys integrations

- **HRMIS:** payroll journals, employer costs, statutory deductions
- **ServiceOps:** work-order revenue, contract billing, operational expenses
- **CMMS:** maintenance expenditure and asset-related costs
- **CRM:** customers, approved quotations, sales invoicing
- **Procurement:** purchase orders, goods received, supplier invoices and payments
- **Projects:** project budgets, costs, revenue and profitability

Every integrated transaction keeps its source system, source reference and processing status. Failed events can be retried without duplicate postings.

## Editions

| Edition | Features |
|---|---|
| Essentials | General Ledger, AP, AR, cash and banking, VAT, withholding tax, basic reports, core controls |
| Professional | Essentials plus budgets, fixed assets, cost centres, project accounting, full tax reports |
| Enterprise | Professional plus consolidation, intercompany, advanced controls, integrations, financial intelligence |

All editions share one codebase. Features are switched on by subscription or licence entitlement.

## Non-negotiable design principles

- Double-entry accounting; total debits equal total credits for every posted journal
- Posted transactions are immutable. Corrections happen only by reversal.
- Tenant and company data isolation
- Transactional integrity when posting, with idempotent integration and posting
- Complete audit history
- Controlled period close and reopening
- Backups, restore testing and disaster recovery procedures

## Open decisions

These features are not yet placed in an edition or release. Each needs a decision.

- **Data migration:** importing customers, suppliers, open items, asset registers and history from existing systems
- **Consolidation and intercompany:** required for Enterprise, but not yet designed
- **Inventory valuation:** costing method (FIFO or weighted average) and stock-to-ledger links
- **Employee expense claims:** claims, receipts and approval flow
- **Multi-currency:** whether it ships in the first edition or later
- **Reporting framework:** full IFRS or IFRS for SMEs
- **Tenant isolation mechanism:** row-level security, separate schemas, or separate databases
- **Money handling:** decimal or integer minor units, and rounding rules
- **Journal numbering:** gap-free numbering under concurrent posting
- **Ownership of master data:** which Ecosys product is the system of record for customers, suppliers, employees and items

## Compliance

- Kenyan tax compliance, including VAT, withholding tax and eTIMS. Tax rules are configurable and maintained against current legislation.
- Review by qualified accounting and tax professionals before production use. Name the reviewer and the milestone.
- Data Protection Act 2019 for personal and payroll data
- Record-retention periods under Kenyan tax law. Confirm with a tax adviser.
