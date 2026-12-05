using Ecosys.Finance.Domain.Trade;

namespace Ecosys.Finance.Infrastructure.Services.Trade;

/// <summary>Number series, idempotency keys and journal descriptions for sub-ledger documents.</summary>
internal static class TradeNaming
{
    public static string Series(TradeLedger ledger, TradeDocumentKind kind) => (ledger, kind) switch
    {
        (TradeLedger.Receivables, TradeDocumentKind.Invoice) => DocumentNumbering.SalesInvoice,
        (TradeLedger.Receivables, TradeDocumentKind.CreditNote) => DocumentNumbering.SalesCreditNote,
        (TradeLedger.Payables, TradeDocumentKind.Invoice) => DocumentNumbering.SupplierBill,
        _ => DocumentNumbering.SupplierCreditNote,
    };

    public static string SettlementSeries(TradeLedger ledger) =>
        ledger == TradeLedger.Receivables ? DocumentNumbering.CustomerReceipt : DocumentNumbering.SupplierPayment;

    public static string DocumentName(TradeLedger ledger, TradeDocumentKind kind) => (ledger, kind) switch
    {
        (TradeLedger.Receivables, TradeDocumentKind.Invoice) => "Sales invoice",
        (TradeLedger.Receivables, TradeDocumentKind.CreditNote) => "Sales credit note",
        (TradeLedger.Payables, TradeDocumentKind.Invoice) => "Supplier bill",
        _ => "Supplier credit note",
    };

    public static string SettlementName(TradeLedger ledger) => ledger == TradeLedger.Receivables ? "Receipt" : "Payment";

    private static string Prefix(TradeLedger ledger) => ledger.SourceSystem().ToLowerInvariant();

    public static string DocumentKey(TradeDocument d) => $"{Prefix(d.Ledger)}:{d.Kind.ToString().ToLowerInvariant()}:{d.Id}";

    public static string SettlementKey(Settlement s) => $"{Prefix(s.Ledger)}:{SettlementName(s.Ledger).ToLowerInvariant()}:{s.Id}";

    public static string AllocationKey(Allocation a) => $"{Prefix(a.Ledger)}:allocation:{a.Id}";
}
