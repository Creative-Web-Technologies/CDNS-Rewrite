namespace Cdns.Application.DTOs.Sync;

/// <summary>Counts returned by sync_ereg_master_members (one row per run).</summary>
public sealed record EregMasterMemberWriteResult(
    int CompaniesInserted,
    int CompaniesUpdated,
    int MembersInserted,
    int MemberUsersInserted,
    int MappingsInserted,
    int ExistingMembersSkipped,
    int CompaniesNotInEreg);