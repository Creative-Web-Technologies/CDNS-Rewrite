using System.Text.Json;
using Cdns.Application.Feature.Support;
using Cdns.Domain.Enums;
using Microsoft.Extensions.Hosting;

namespace Cdns.Infrastructure.Services.Support;

/// <summary>
/// Loads and caches the two support trees (member / master) once, from the JSON
/// bundled under the app's content root. Registered as a singleton so the files
/// are read and parsed a single time, not per request.
/// </summary>
public sealed class SupportContentCache
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    private readonly Lazy<ChatNode> _member;
    private readonly Lazy<ChatNode> _master;

    public SupportContentCache(IHostEnvironment env)
    {
        var dir = Path.Combine(env.ContentRootPath, "Support");
        _member = new Lazy<ChatNode>(() => Load(Path.Combine(dir, "member_support.json")));
        _master = new Lazy<ChatNode>(() => Load(Path.Combine(dir, "master_member_support.json")));
    }

    public ChatNode Get(MemberType memberType) =>
        memberType == MemberType.CompanyMasterMember ? _master.Value : _member.Value;

    private static ChatNode Load(string path)
    {
        var json = File.ReadAllText(path);
        return JsonSerializer.Deserialize<ChatNode>(json, JsonOptions) ?? new ChatNode();
    }
}
