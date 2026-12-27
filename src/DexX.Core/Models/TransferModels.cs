namespace DexX.Core.Models;

public enum TransferDirection
{
    PcToPhone,
    PhoneToPc
}

public enum TransferStatus
{
    Pending,
    InProgress,
    Completed,
    Cancelled,
    Failed
}

public enum TransferConflictPolicy
{
    Ask,
    Rename,
    Overwrite,
    Skip
}

public sealed record TransferRequest
{
    public required string Id { get; init; }
    public required string Serial { get; init; }
    public required TransferDirection Direction { get; init; }
    public required string SourcePath { get; init; }
    public required string DestinationPath { get; init; }
    public TransferConflictPolicy ConflictPolicy { get; init; } = TransferConflictPolicy.Ask;
}

public sealed record TransferProgress
{
    public required string TransferId { get; init; }
    public required TransferDirection Direction { get; init; }
    public required string SourcePath { get; init; }
    public required string DestinationPath { get; init; }
    public required TransferStatus Status { get; init; }
    public int? PercentComplete { get; init; }
    public long BytesTransferred { get; init; }
    public long? TotalBytes { get; init; }
    public double? SpeedBytesPerSecond { get; init; }
    public string? Message { get; init; }
    public DexXErrorCode? ErrorCode { get; init; }
    public DateTimeOffset UpdatedAt { get; init; } = DateTimeOffset.UtcNow;
}
