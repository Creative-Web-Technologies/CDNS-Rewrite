namespace Cdns.Application.Feature.Support;

/// <summary>
/// Serves the guided-help (Q&amp;A) tree for the current member. The tree is
/// chosen by the member's type (member vs master) and loaded from the bundled
/// JSON once, then cached.
/// </summary>
public interface ISupportService
{
    ChatNode GetSupportTree();
}
