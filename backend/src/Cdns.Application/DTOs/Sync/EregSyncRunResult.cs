namespace Cdns.Application.DTOs.Sync;

public enum EregSyncRunStatus
{
    Succeeded,
    Failed,
    SkippedAlreadyRunning
}

/// <summary>Everything one eReg sync run did. Counts only, no personal data.</summary>
public sealed record EregSyncRunResult(
    EregSyncRunStatus Status,
    int RowsRead,
    int RowsValid,
    int SkippedEmptyUsername,
    int RejectedInvalidTin,
    int FlaggedRiskyTin,
    EregMasterMemberWriteResult? Write,
    string? Error);