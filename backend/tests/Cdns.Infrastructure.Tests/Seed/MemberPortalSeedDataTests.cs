using Cdns.Infrastructure.Persistence;
using Cdns.Infrastructure.Persistence.Seed;
using Cdns.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;

namespace Cdns.Infrastructure.Tests.Seed;

/// <summary>
/// The Development seed runs on every API start. It must add nothing to a database that is
/// already seeded, whether its statuses are the old numbers or the words.
/// </summary>
public class MemberPortalSeedDataTests
{
    private static async Task SeedAsync(CdnsDbContext db)
    {
        await AuthSeedData.SeedAsync(db, new Pbkdf2PasswordHasher());
        await MemberPortalSeedData.SeedAsync(db);
    }

    private static async Task<int[]> CountsAsync(CdnsDbContext db) =>
    [
        await db.CusDecs.CountAsync(),
        await db.CusDecStatuses.CountAsync(),
        await db.CusDecStatusMappings.CountAsync(),
        await db.CusDecContainers.CountAsync(),
        await db.CusDecContainerStatuses.CountAsync(),
    ];

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Second_run_adds_nothing(bool oldNumberStatuses)
    {
        await using var db = TestHelpers.CreateDb($"{nameof(Second_run_adds_nothing)}_{oldNumberStatuses}");
        await SeedAsync(db);
        if (oldNumberStatuses)
        {
            // A database seeded before the change to words.
            foreach (var s in db.CusDecStatuses) s.Status = "200";
            foreach (var m in db.CusDecStatusMappings) m.AsycudaStatus = "200";
            foreach (var c in db.CusDecContainers) c.CurrentStatus = "DISC";
            await db.SaveChangesAsync();
        }

        var before = await CountsAsync(db);
        Assert.All(before, n => Assert.True(n > 0));

        await SeedAsync(db);

        Assert.Equal(before, await CountsAsync(db));
    }

    [Fact]
    public async Task Statuses_are_words_and_every_row_has_a_matching_mapping_with_a_real_label()
    {
        await using var db = TestHelpers.CreateDb(
            nameof(Statuses_are_words_and_every_row_has_a_matching_mapping_with_a_real_label));
        await SeedAsync(db);

        var mappings = await db.CusDecStatusMappings.ToListAsync();
        var rows = await db.CusDecStatuses.ToListAsync();

        Assert.All(rows, s => Assert.DoesNotMatch("^[0-9]+$", s.Status!));
        Assert.All(rows, s => Assert.Single(mappings,
            m => m.AsycudaStatus == s.Status && m.AsycudaDescription == s.Description));
        Assert.All(mappings, m =>
        {
            Assert.Equal(m.AsycudaStatus, m.CdnsStatus);
            Assert.Equal(m.AsycudaStatus, m.CdnsDescription);
        });
        Assert.All(await db.CusDecContainers.ToListAsync(), c => Assert.Equal("RELEASE", c.CurrentStatus));
    }
}
