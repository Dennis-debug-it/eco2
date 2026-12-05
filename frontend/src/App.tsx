import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { createBrowserRouter, Navigate, Outlet, RouterProvider, type RouteObject } from "react-router";
import { ApiError } from "./api/client";
import { SessionProvider, useSession } from "./auth/session";
import { CompanyLayout } from "./components/Layout";
import { AccountLedgerPage, Accounts } from "./pages/Accounts";
import { BankAccountDetail, BankAccounts, Mpesa } from "./pages/Banking";
import { Companies } from "./pages/Companies";
import { Dashboard } from "./pages/Dashboard";
import { DocumentDetail, DocumentForm, Documents } from "./pages/Documents";
import { JournalDetail, JournalForm, Journals } from "./pages/Journals";
import { Parties, PartyDetail } from "./pages/Parties";
import { AgeingPage, BalanceSheetPage, ProfitAndLossPage, TrialBalancePage } from "./pages/Reports";
import { SettlementDetail, SettlementForm, Settlements } from "./pages/Settlements";
import { Etims, Imports, Periods } from "./pages/Setup";
import { AuthCallback } from "./pages/AuthCallback";
import { SignIn } from "./pages/SignIn";
import { documentTypes } from "./pages/trade";

const queryClient = new QueryClient({
  defaultOptions: {
    queries: {
      // Business errors will not fix themselves on retry; network blips may.
      retry: (count, error) => !(error instanceof ApiError && error.status < 500) && count < 2,
      refetchOnWindowFocus: false,
    },
  },
});

function RequireSession() {
  const { session } = useSession();
  return session ? <Outlet /> : <SignIn />;
}

const documentRoutes: RouteObject[] = Object.values(documentTypes).flatMap((type) => [
  { path: type.resource, element: <Documents key={type.resource} type={type} /> },
  { path: `${type.resource}/new`, element: <DocumentForm key={type.resource} type={type} /> },
  { path: `${type.resource}/:documentId`, element: <DocumentDetail key={type.resource} type={type} /> },
]);

export const routes: RouteObject[] = [
  { path: "/auth/callback", element: <AuthCallback /> },
  {
    element: <RequireSession />,
    children: [
      { path: "/", element: <Companies /> },
      {
        path: "/c/:companyId",
        element: <CompanyLayout />,
        children: [
          { index: true, element: <Dashboard /> },
          { path: "accounts", element: <Accounts /> },
          { path: "accounts/:accountId", element: <AccountLedgerPage /> },
          { path: "journals", element: <Journals /> },
          { path: "journals/new", element: <JournalForm /> },
          { path: "journals/:journalId", element: <JournalDetail /> },
          { path: "customers", element: <Parties key="c" ledger="Receivables" /> },
          { path: "customers/:partyId", element: <PartyDetail key="c" ledger="Receivables" /> },
          { path: "suppliers", element: <Parties key="s" ledger="Payables" /> },
          { path: "suppliers/:partyId", element: <PartyDetail key="s" ledger="Payables" /> },
          ...documentRoutes,
          { path: "receipts", element: <Settlements key="r" ledger="Receivables" /> },
          { path: "receipts/new", element: <SettlementForm key="r" ledger="Receivables" /> },
          { path: "receipts/:settlementId", element: <SettlementDetail key="r" ledger="Receivables" /> },
          { path: "payments", element: <Settlements key="p" ledger="Payables" /> },
          { path: "payments/new", element: <SettlementForm key="p" ledger="Payables" /> },
          { path: "payments/:settlementId", element: <SettlementDetail key="p" ledger="Payables" /> },
          { path: "receivables/ageing", element: <AgeingPage key="r" ledger="Receivables" /> },
          { path: "payables/ageing", element: <AgeingPage key="p" ledger="Payables" /> },
          { path: "bank-accounts", element: <BankAccounts /> },
          { path: "bank-accounts/:bankAccountId", element: <BankAccountDetail /> },
          { path: "mpesa", element: <Mpesa /> },
          { path: "reports/trial-balance", element: <TrialBalancePage /> },
          { path: "reports/profit-and-loss", element: <ProfitAndLossPage /> },
          { path: "reports/balance-sheet", element: <BalanceSheetPage /> },
          { path: "etims", element: <Etims /> },
          { path: "periods", element: <Periods /> },
          { path: "imports", element: <Imports /> },
        ],
      },
      { path: "*", element: <Navigate to="/" replace /> },
    ],
  },
];

const router = createBrowserRouter(routes);

export function App() {
  return (
    <SessionProvider>
      <QueryClientProvider client={queryClient}>
        <RouterProvider router={router} />
      </QueryClientProvider>
    </SessionProvider>
  );
}
