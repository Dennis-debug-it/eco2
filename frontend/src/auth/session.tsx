import { createContext, useCallback, useContext, useEffect, useMemo, useState, type ReactNode } from "react";
import { onSessionExpired, TOKEN_KEY as STORAGE_KEY } from "../api/client";

export interface Session {
  token: string;
  userId: string;
  tenantId: string;
  permissions: string[];
  expiresAt: number;
}

interface SessionContextValue {
  session: Session | null;
  signIn: (token: string) => void;
  signOut: () => void;
  can: (permission: string) => boolean;
}

const SessionContext = createContext<SessionContextValue | null>(null);

/** Reads the claims of an access token. The API verifies the signature; the UI only uses them to shape the screens. */
export function decodeToken(token: string): Session | null {
  const part = token.split(".")[1];
  if (!part) return null;
  try {
    const json = atob(part.replace(/-/g, "+").replace(/_/g, "/").padEnd(Math.ceil(part.length / 4) * 4, "="));
    const claims = JSON.parse(decodeURIComponent(escape(json))) as Record<string, unknown>;
    const permission = claims.permission;
    const permissions = Array.isArray(permission) ? permission.map(String) : permission ? [String(permission)] : [];
    if (typeof claims.sub !== "string" || typeof claims.tenant_id !== "string") return null;
    return {
      token,
      userId: claims.sub,
      tenantId: claims.tenant_id,
      permissions,
      expiresAt: typeof claims.exp === "number" ? claims.exp * 1000 : Number.MAX_SAFE_INTEGER,
    };
  } catch {
    return null;
  }
}

function load(): Session | null {
  const token = sessionStorage.getItem(STORAGE_KEY);
  const session = token ? decodeToken(token) : null;
  return session && session.expiresAt > Date.now() ? session : null;
}

export function SessionProvider({ children }: { children: ReactNode }) {
  const [session, setSession] = useState<Session | null>(load);

  const signOut = useCallback(() => {
    sessionStorage.removeItem(STORAGE_KEY);
    setSession(null);
  }, []);

  const signIn = useCallback((token: string) => {
    const decoded = decodeToken(token);
    if (!decoded) throw new Error("This is not a valid Ecosys access token.");
    sessionStorage.setItem(STORAGE_KEY, token);
    setSession(decoded);
  }, []);

  useEffect(() => {
    onSessionExpired(signOut);
  }, [signOut]);

  const value = useMemo<SessionContextValue>(
    () => ({
      session,
      signIn,
      signOut,
      can: (permission) => !!session && (session.permissions.includes("finance.*") || session.permissions.includes(permission)),
    }),
    [session, signIn, signOut],
  );

  return <SessionContext.Provider value={value}>{children}</SessionContext.Provider>;
}

export function useSession(): SessionContextValue {
  const value = useContext(SessionContext);
  if (!value) throw new Error("useSession must be used inside SessionProvider.");
  return value;
}

/** Permission names, as in backend/src/Ecosys.Finance.Api/Auth/Permissions.cs. */
export const Permission = {
  SetupManage: "finance.setup.manage",
  AccountsManage: "finance.accounts.manage",
  PeriodsClose: "finance.periods.close",
  JournalsCreate: "finance.journals.create",
  JournalsApprove: "finance.journals.approve",
  JournalsReverse: "finance.journals.reverse",
  LedgerView: "finance.ledger.view",
  TaxManage: "finance.tax.manage",
  ReceivablesManage: "finance.receivables.manage",
  PayablesManage: "finance.payables.manage",
  PayablesApprove: "finance.payables.approve",
  CashManage: "finance.cash.manage",
  CashReconcile: "finance.cash.reconcile",
  MigrationManage: "finance.migration.manage",
} as const;
