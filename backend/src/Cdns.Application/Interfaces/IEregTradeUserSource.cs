using Cdns.Application.DTOs.Sync;

namespace Cdns.Application.Interfaces;

/// <summary>
/// Reads active users from eReg (customs_web_db.trade_users, status = 1).
/// Full reload every run: eReg has no "last changed" column (spec A7).
/// Only id, username, company and tin are read: the table also holds passwords (spec A1/B15).
/// </summary>
public interface IEregTradeUserSource
{
    Task<IReadOnlyList<EregTradeUserRow>> ReadActiveUsersAsync(CancellationToken cancellationToken);
}