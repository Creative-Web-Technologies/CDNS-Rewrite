using Cdns.Api.Controllers;
using Cdns.Infrastructure.Services.Members;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;

namespace Cdns.Infrastructure.Tests.Members;

/// <summary>Status codes for the scope rules, using the real service over the shared seed.</summary>
public class MasterMembersControllerTests
{
    private static MasterMembersController ControllerFor(Cdns.Infrastructure.Persistence.CdnsDbContext db, long masterId)
        => new(new MasterMemberService(db, new FakeMasterUser(masterId), new FakeBusinessClock(MasterMemberSeed.Now), NullLogger<MasterMemberService>.Instance));

    [Fact]
    public async Task Member_OfAnotherCompany_Returns404()
    {
        await using var db = await MasterMemberSeed.SeedAsync();
        var c = ControllerFor(db, MasterMemberSeed.MasterA);

        Assert.IsType<NotFoundResult>(await c.GetMember(MasterMemberSeed.Bob));
        Assert.IsType<NotFoundResult>(await c.GetSubscriptions(MasterMemberSeed.Bob));
        Assert.IsType<NotFoundResult>(await c.GetLogins(MasterMemberSeed.Bob));
        Assert.IsType<NotFoundResult>(await c.GetActivity(MasterMemberSeed.Bob));
    }

    [Fact]
    public async Task PendingOnlyMember_Returns404_ForLoginsAndActivity_ButDetailIsVisible()
    {
        await using var db = await MasterMemberSeed.SeedAsync();
        var c = ControllerFor(db, MasterMemberSeed.MasterA);

        Assert.IsType<OkObjectResult>(await c.GetMember(MasterMemberSeed.Carol));
        Assert.IsType<NotFoundResult>(await c.GetLogins(MasterMemberSeed.Carol));
        Assert.IsType<NotFoundResult>(await c.GetActivity(MasterMemberSeed.Carol));
    }

    [Fact]
    public async Task ConnectedMember_Returns200()
    {
        await using var db = await MasterMemberSeed.SeedAsync();
        var c = ControllerFor(db, MasterMemberSeed.MasterA);

        Assert.IsType<OkObjectResult>(await c.GetMember(MasterMemberSeed.Alice));
        Assert.IsType<OkObjectResult>(await c.GetLogins(MasterMemberSeed.Alice));
        Assert.IsType<OkObjectResult>(await c.GetActivity(MasterMemberSeed.Alice));
        Assert.IsType<OkObjectResult>(await c.GetSubscriptions(MasterMemberSeed.Alice));
    }

    [Fact]
    public async Task DeletedMasterOrUnknownId_Returns404()
    {
        await using var db = await MasterMemberSeed.SeedAsync();
        var c = ControllerFor(db, MasterMemberSeed.MasterA);

        Assert.IsType<NotFoundResult>(await c.GetMember(MasterMemberSeed.Eve));
        Assert.IsType<NotFoundResult>(await c.GetMember(MasterMemberSeed.MasterC));
        Assert.IsType<NotFoundResult>(await c.GetMember(9999));
    }
}
