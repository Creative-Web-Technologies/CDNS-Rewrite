using Cdns.Infrastructure.Services.Support;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;

namespace Cdns.Infrastructure.Tests;

public class SupportServiceTests
{
    // Points the cache at a temp "Support" folder holding two distinguishable trees.
    private sealed class FakeHostEnvironment(string contentRoot) : IHostEnvironment
    {
        public string ApplicationName { get; set; } = "Tests";
        public string EnvironmentName { get; set; } = "Development";
        public string ContentRootPath { get; set; } = contentRoot;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private static SupportContentCache CacheWithTrees(string memberQuestion, string masterQuestion)
    {
        var root = Path.Combine(Path.GetTempPath(), "cdns-support-tests", Guid.NewGuid().ToString("N"));
        var dir = Path.Combine(root, "Support");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "member_support.json"),
            $"{{ \"question\": \"{memberQuestion}\", \"options\": [] }}");
        File.WriteAllText(Path.Combine(dir, "master_member_support.json"),
            $"{{ \"question\": \"{masterQuestion}\", \"options\": [] }}");
        return new SupportContentCache(new FakeHostEnvironment(root));
    }

    [Fact]
    public void GetSupportTree_ReturnsMemberTree_ForMember()
    {
        var cache = CacheWithTrees("MEMBER Q", "MASTER Q");
        var svc = new SupportService(cache, new FakeCurrentUser(1));

        Assert.Equal("MEMBER Q", svc.GetSupportTree().Question);
    }

    [Fact]
    public void GetSupportTree_ReturnsMasterTree_ForMaster()
    {
        var cache = CacheWithTrees("MEMBER Q", "MASTER Q");
        var svc = new SupportService(cache, new FakeMasterUser(1));

        Assert.Equal("MASTER Q", svc.GetSupportTree().Question);
    }
}
