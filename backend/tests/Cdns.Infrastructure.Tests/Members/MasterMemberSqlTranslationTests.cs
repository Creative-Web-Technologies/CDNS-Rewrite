using Cdns.Infrastructure.Persistence;
using Cdns.Infrastructure.Services.Members;
using Microsoft.EntityFrameworkCore;

namespace Cdns.Infrastructure.Tests.Members;

/// <summary>
/// The activity feed's real query builders, translated by the Npgsql provider. No connection is
/// opened: ToQueryString only translates. The in-memory provider used by the other member tests
/// evaluates LINQ in memory, so it cannot catch queries that PostgreSQL would refuse.
/// </summary>
public class MasterMemberSqlTranslationTests
{
    private static CdnsDbContext CreateNpgsqlContext() =>
        new(new DbContextOptionsBuilder<CdnsDbContext>()
            .UseNpgsql("Host=placeholder;Database=placeholder")
            .Options);

    [Fact]
    public void ActivitySources_TranslateToOneOrderedAndLimitedStatementEach()
    {
        using var db = CreateNpgsqlContext();
        const long memberId = 7;
        const int take = 20;
        var companyIds = new List<int> { 1, 2 };

        var statements = new List<string>
        {
            MasterMemberService.AccountSource(db, memberId).Newest(take).ToQueryString(),
            MasterMemberService.RequestedSource(db, memberId, companyIds).Newest(take).ToQueryString(),
            MasterMemberService.RespondedSource(db, memberId, companyIds).Newest(take).ToQueryString(),
            MasterMemberService.DeactivatedSource(db, memberId, companyIds).Newest(take).ToQueryString(),
            MasterMemberService.ReleasedSource(db, memberId, companyIds).Newest(take).ToQueryString(),
        };
        statements.AddRange(MasterMemberService.CusDecSources(db, memberId, companyIds)
            .Select(s => s.Source.Newest(take).ToQueryString()));

        Assert.Equal(11, statements.Count);
        foreach (var sql in statements)
        {
            Assert.Contains("ORDER BY", sql);
            Assert.Contains("LIMIT", sql);
        }
    }

    [Fact]
    public void AccountSource_OrdersOnTheEntityTimeColumn_ThenIdAscending()
    {
        using var db = CreateNpgsqlContext();
        var sql = MasterMemberService.AccountSource(db, 7).Newest(5).ToQueryString();

        var orderBy = sql[sql.IndexOf("ORDER BY", StringComparison.Ordinal)..];
        Assert.StartsWith("ORDER BY", orderBy);
        Assert.Contains("\"LogDateTime\" DESC", orderBy);
        Assert.Contains("\"MemberActivityLogId\"", orderBy);
        Assert.DoesNotContain("\"MemberActivityLogId\" DESC", orderBy);
    }
}
