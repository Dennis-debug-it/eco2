using Ecosys.Finance.Domain.Common;

namespace Ecosys.Finance.Domain.Documents;

/// <summary>
/// A supporting document (a supplier's invoice scan, a receipt photo, a contract) attached to a record. Removing one hides
/// it but keeps the file: Kenyan tax law requires books and their source documents to be kept for five years, and the audit
/// trail must still show what the record was approved on.
/// </summary>
public sealed class Attachment : ITenantOwned
{
    public const long MaxBytes = 10 * 1024 * 1024;
    public const int MaxPerRecord = 50;

    private Attachment() { }

    public static Attachment Create(Guid companyId, string entityType, Guid entityId, string fileName, string contentType, long size,
        string sha256, Guid storageId, string userId, DateTimeOffset now)
    {
        if (!AttachmentTargets.All.Contains(entityType))
            throw new DomainException("validation", $"Files cannot be attached to '{entityType}'.");
        if (size <= 0) throw new DomainException("validation", "The file is empty.");
        if (size > MaxBytes) throw new DomainException("file_too_large", "Files may be at most 10 MB.");
        return new Attachment
        {
            Id = Guid.NewGuid(),
            CompanyId = companyId,
            EntityType = entityType,
            EntityId = entityId,
            FileName = SafeFileName(fileName),
            ContentType = contentType,
            Size = size,
            Sha256 = sha256,
            StorageId = storageId,
            UploadedBy = userId,
            UploadedAt = now,
        };
    }

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid CompanyId { get; private set; }
    public string EntityType { get; private set; } = null!;
    public Guid EntityId { get; private set; }
    public string FileName { get; private set; } = null!;

    /// <summary>Detected from the file's contents, never taken from the upload.</summary>
    public string ContentType { get; private set; } = null!;

    public long Size { get; private set; }

    /// <summary>Hex SHA-256 of the content, for integrity checks and to spot the same file attached twice.</summary>
    public string Sha256 { get; private set; } = null!;

    /// <summary>Where the content lives in the file store.</summary>
    public Guid StorageId { get; private set; }

    public string UploadedBy { get; private set; } = null!;
    public DateTimeOffset UploadedAt { get; private set; }
    public string? RemovedBy { get; private set; }
    public DateTimeOffset? RemovedAt { get; private set; }
    public string? RemovalReason { get; private set; }
    public bool IsRemoved => RemovedAt is not null;

    public void Remove(string userId, string reason, DateTimeOffset now)
    {
        if (IsRemoved) throw new ConflictException("already_removed", "This attachment was already removed.");
        RemovalReason = Guard.Required(reason, "Reason", 500);
        RemovedBy = userId;
        RemovedAt = now;
    }

    /// <summary>Keeps the name only: no path, no control characters, at most 200 characters.</summary>
    public static string SafeFileName(string name)
    {
        var bare = Path.GetFileName((name ?? "").Replace('\\', '/'));
        var clean = new string(bare.Where(c => !char.IsControl(c) && c is not ('"' or '<' or '>' or '|' or ':' or '*' or '?')).ToArray()).Trim();
        if (clean.Length == 0) clean = "file";
        if (clean.Length > 200)
        {
            var ext = Path.GetExtension(clean);
            clean = clean[..(200 - ext.Length)] + ext;
        }
        return clean;
    }
}

/// <summary>The records files can be attached to, as they appear in the API path.</summary>
public static class AttachmentTargets
{
    public const string Journal = "journals";
    public const string TradeDocument = "documents";
    public const string Settlement = "settlements";
    public const string CashbookEntry = "cashbook-entries";
    public const string Party = "parties";
    public const string BankReconciliation = "bank-reconciliations";
    public const string FixedAsset = "fixed-assets";
    public const string ExpenseClaim = "expense-claims";
    public const string Budget = "budgets";

    public static readonly IReadOnlySet<string> All = new HashSet<string>
    {
        Journal, TradeDocument, Settlement, CashbookEntry, Party, BankReconciliation, FixedAsset, ExpenseClaim, Budget,
    };
}

/// <summary>The bytes of a stored file, in the database file store.</summary>
public sealed class StoredFile : ITenantOwned
{
    private StoredFile() { }

    public StoredFile(Guid id, byte[] content)
    {
        Id = id;
        Content = content;
    }

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public byte[] Content { get; private set; } = null!;
}
