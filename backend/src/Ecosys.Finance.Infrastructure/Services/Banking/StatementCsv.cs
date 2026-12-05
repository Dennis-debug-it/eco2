using System.Globalization;
using System.Text;
using Ecosys.Finance.Domain.Common;

namespace Ecosys.Finance.Infrastructure.Services.Banking;

public sealed record ParsedStatementLine(int Row, DateOnly Date, string? Description, string? Reference, decimal Amount, decimal? Balance);

/// <summary>
/// Reads bank and M-Pesa statement CSV files by their column headings. Recognised headings (any case):
/// date or completion time; description, narration, details or particulars; reference, receipt no. or
/// cheque no.; amount (signed), or money in and money out columns (credit/paid in, debit/withdrawn); balance.
/// </summary>
public static class StatementCsv
{
    public const int MaxRows = 50_000;

    private static readonly string[] DateNames = ["date", "transaction date", "value date", "completion time", "posting date"];
    private static readonly string[] DescriptionNames = ["description", "narration", "details", "particulars", "narrative"];
    private static readonly string[] ReferenceNames = ["reference", "ref", "receipt no.", "receipt no", "receipt", "cheque no", "cheque no.", "transaction id"];
    private static readonly string[] AmountNames = ["amount"];
    private static readonly string[] InNames = ["money in", "credit", "credits", "paid in", "deposit", "deposits"];
    private static readonly string[] OutNames = ["money out", "debit", "debits", "withdrawn", "withdrawal", "withdrawals"];
    private static readonly string[] BalanceNames = ["balance", "running balance", "closing balance"];

    private static readonly string[] DateFormats =
    [
        "yyyy-MM-dd", "yyyy-MM-dd HH:mm:ss", "yyyy-MM-ddTHH:mm:ss", "dd/MM/yyyy", "dd/MM/yyyy HH:mm:ss", "dd/MM/yyyy HH:mm",
        "d/M/yyyy", "dd-MM-yyyy", "dd.MM.yyyy", "dd MMM yyyy", "d MMM yyyy", "dd-MMM-yyyy", "dd-MMM-yy",
    ];

    public static List<ParsedStatementLine> Parse(string text)
    {
        var rows = ReadRows(text);
        if (rows.Count < 2) throw new DomainException("validation", "The file has no statement lines.");
        if (rows.Count > MaxRows + 1) throw new DomainException("validation", $"A file can have at most {MaxRows} lines.");

        var header = rows[0].Select(h => h.Trim().ToLowerInvariant()).ToList();
        int Find(string[] names) => header.FindIndex(names.Contains);
        var date = Find(DateNames);
        var description = Find(DescriptionNames);
        var reference = Find(ReferenceNames);
        var amount = Find(AmountNames);
        var moneyIn = Find(InNames);
        var moneyOut = Find(OutNames);
        var balance = Find(BalanceNames);
        if (date < 0) throw new DomainException("validation", "The file needs a date column.");
        if (amount < 0 && (moneyIn < 0 || moneyOut < 0))
            throw new DomainException("validation", "The file needs an amount column, or money in and money out columns.");

        var lines = new List<ParsedStatementLine>();
        var errors = new List<string>();
        for (var i = 1; i < rows.Count; i++)
        {
            var row = rows[i];
            if (row.All(string.IsNullOrWhiteSpace)) continue;
            string? Cell(int index) => index >= 0 && index < row.Count && !string.IsNullOrWhiteSpace(row[index]) ? row[index].Trim() : null;
            try
            {
                var value = amount >= 0
                    ? Number(Cell(amount)) ?? 0m
                    : (Number(Cell(moneyIn)) ?? 0m) - Math.Abs(Number(Cell(moneyOut)) ?? 0m);
                if (value == 0) continue;
                lines.Add(new ParsedStatementLine(i + 1, Date(Cell(date)), Cell(description), Cell(reference), value, Number(Cell(balance))));
            }
            catch (FormatException ex)
            {
                errors.Add($"Row {i + 1}: {ex.Message}");
                if (errors.Count == 20) break;
            }
        }
        if (errors.Count > 0) throw new DomainException("validation", "The file has errors and nothing was imported. " + string.Join(" ", errors));
        return lines;
    }

    private static DateOnly Date(string? text)
    {
        if (text is null) throw new FormatException("the date is empty.");
        if (DateTime.TryParseExact(text, DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out var value))
            return DateOnly.FromDateTime(value);
        throw new FormatException($"'{text}' is not a date.");
    }

    private static decimal? Number(string? text)
    {
        if (text is null) return null;
        var cleaned = text.Replace(",", "").Replace(" ", "").Replace("KES", "", StringComparison.OrdinalIgnoreCase);
        var negative = cleaned.StartsWith('(') && cleaned.EndsWith(')');
        if (negative) cleaned = cleaned[1..^1];
        if (cleaned.EndsWith("CR", StringComparison.OrdinalIgnoreCase)) cleaned = cleaned[..^2];
        if (cleaned.EndsWith("DR", StringComparison.OrdinalIgnoreCase)) { cleaned = cleaned[..^2]; negative = !negative; }
        if (!decimal.TryParse(cleaned, NumberStyles.Number, CultureInfo.InvariantCulture, out var value))
            throw new FormatException($"'{text}' is not an amount.");
        return negative ? -value : value;
    }

    /// <summary>RFC 4180: commas, quoted fields with doubled quotes, line breaks inside quotes.</summary>
    private static List<List<string>> ReadRows(string text)
    {
        var rows = new List<List<string>>();
        var row = new List<string>();
        var field = new StringBuilder();
        var quoted = false;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (quoted)
            {
                if (c == '"' && i + 1 < text.Length && text[i + 1] == '"') { field.Append('"'); i++; }
                else if (c == '"') quoted = false;
                else field.Append(c);
                continue;
            }
            switch (c)
            {
                case '"': quoted = true; break;
                case ',': row.Add(field.ToString()); field.Clear(); break;
                case '\r': break;
                case '\n': row.Add(field.ToString()); field.Clear(); rows.Add(row); row = []; break;
                case '﻿' when i == 0: break;
                default: field.Append(c); break;
            }
        }
        if (field.Length > 0 || row.Count > 0) { row.Add(field.ToString()); rows.Add(row); }
        return rows;
    }
}
