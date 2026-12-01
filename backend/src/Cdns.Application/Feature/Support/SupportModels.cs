namespace Cdns.Application.Feature.Support;

// Mirrors the legacy ChatNode/ChatOption model: a recursive guided-help tree.
// Serialised camelCase to the support endpoint and walked by the frontend.

public sealed class ChatNode
{
    public string? Question { get; set; }
    public List<ChatOption>? Options { get; set; }
}

public sealed class ChatOption
{
    public string? Label { get; set; }

    /// <summary>Drill-down to a follow-up question, or <c>null</c> for a leaf.</summary>
    public ChatNode? NextNode { get; set; }

    /// <summary>Terminal answer text (may contain simple inline HTML), or <c>null</c>.</summary>
    public string? Response { get; set; }
}
