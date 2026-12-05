import { NavLink, Outlet, useNavigate } from "react-router";
import { useCompany, useCompanyId } from "../api/hooks";
import { Permission, useSession } from "../auth/session";
import { cx } from "./ui";

interface NavItem {
  to: string;
  label: string;
  permission?: string;
}

const sections: { title: string; items: NavItem[] }[] = [
  { title: "", items: [{ to: "", label: "Overview" }] },
  {
    title: "General ledger",
    items: [
      { to: "accounts", label: "Chart of accounts" },
      { to: "journals", label: "Journals" },
      { to: "reports/trial-balance", label: "Trial balance" },
    ],
  },
  {
    title: "Receivables",
    items: [
      { to: "customers", label: "Customers" },
      { to: "sales-invoices", label: "Sales invoices" },
      { to: "sales-credit-notes", label: "Credit notes" },
      { to: "receipts", label: "Receipts" },
      { to: "receivables/ageing", label: "Ageing" },
    ],
  },
  {
    title: "Payables",
    items: [
      { to: "suppliers", label: "Suppliers" },
      { to: "bills", label: "Bills" },
      { to: "supplier-credit-notes", label: "Credit notes" },
      { to: "payments", label: "Payments" },
      { to: "payables/ageing", label: "Ageing" },
    ],
  },
  {
    title: "Cash and bank",
    items: [
      { to: "bank-accounts", label: "Bank accounts" },
      { to: "mpesa", label: "M-Pesa" },
    ],
  },
  {
    title: "Reports",
    items: [
      { to: "reports/profit-and-loss", label: "Profit and loss" },
      { to: "reports/balance-sheet", label: "Balance sheet" },
    ],
  },
  {
    title: "Tax and setup",
    items: [
      { to: "etims", label: "KRA eTIMS" },
      { to: "periods", label: "Periods" },
      { to: "imports", label: "Data migration", permission: Permission.MigrationManage },
    ],
  },
];

export function CompanyLayout() {
  const companyId = useCompanyId();
  const company = useCompany();
  const { session, signOut, can } = useSession();
  const navigate = useNavigate();

  return (
    <div className="flex min-h-screen">
      <aside className="sticky top-0 print:hidden flex h-screen w-60 shrink-0 flex-col overflow-y-auto border-r border-slate-200 bg-white">
        <div className="border-b border-slate-200 px-4 py-4">
          <p className="text-xs font-semibold tracking-wide text-brand-700 uppercase">Ecosys Finance</p>
          <button
            type="button"
            onClick={() => navigate("/")}
            className="mt-1 w-full truncate text-left text-sm font-semibold text-slate-900 hover:underline"
            title="Switch company"
          >
            {company.data?.name ?? "…"}
          </button>
          {company.data && <p className="text-xs text-slate-500">{company.data.code} · {company.data.baseCurrency}</p>}
        </div>
        <nav className="flex-1 px-2 py-3" aria-label="Main">
          {sections.map((section) => (
            <div key={section.title || "home"} className="mb-3">
              {section.title && <p className="px-2 pb-1 text-xs font-semibold text-slate-500">{section.title}</p>}
              <ul>
                {section.items
                  .filter((item) => !item.permission || can(item.permission))
                  .map((item) => (
                    <li key={item.to}>
                      <NavLink
                        to={`/c/${companyId}/${item.to}`}
                        end={item.to === ""}
                        className={({ isActive }) =>
                          cx(
                            "block rounded-md px-2 py-1.5 text-sm",
                            isActive ? "bg-brand-50 font-medium text-brand-800" : "text-slate-700 hover:bg-slate-100",
                          )
                        }
                      >
                        {item.label}
                      </NavLink>
                    </li>
                  ))}
              </ul>
            </div>
          ))}
        </nav>
        <div className="border-t border-slate-200 px-4 py-3 text-xs text-slate-500">
          <p className="truncate" title={session?.userId}>{session?.userId}</p>
          <button type="button" onClick={signOut} className="mt-1 font-medium text-slate-700 hover:underline">
            Sign out
          </button>
        </div>
      </aside>
      <main className="min-w-0 flex-1 px-8 py-6 print:p-0">
        <Outlet />
      </main>
    </div>
  );
}
