namespace Atoll.Models;

public enum CodingAgent
{
    ClaudeCode,
    Codex,
    Antigravity,
    Cursor
}

public static class CodingAgents
{
    public static readonly CodingAgent[] All =
    [
        CodingAgent.ClaudeCode,
        CodingAgent.Codex,
        CodingAgent.Antigravity,
        CodingAgent.Cursor
    ];

    public static string Display(CodingAgent agent) => agent switch
    {
        CodingAgent.ClaudeCode => "Claude Code",
        CodingAgent.Codex => "Codex",
        CodingAgent.Antigravity => "Antigravity",
        CodingAgent.Cursor => "Cursor",
        _ => Throw(agent)
    };

    public static string Short(CodingAgent agent) => agent switch
    {
        CodingAgent.ClaudeCode => "Claude",
        CodingAgent.Codex => "Codex",
        CodingAgent.Antigravity => "Antigravity",
        CodingAgent.Cursor => "Cursor",
        _ => Throw(agent)
    };

    public static string Short(string? agentKind)
    {
        if (string.IsNullOrWhiteSpace(agentKind)) return "Agent";
        foreach (var agent in All)
        {
            if (string.Equals(agentKind, Display(agent), StringComparison.OrdinalIgnoreCase) ||
                string.Equals(agentKind, Short(agent), StringComparison.OrdinalIgnoreCase))
                return Short(agent);
        }
        return agentKind;
    }

    private static string Throw(CodingAgent agent) =>
        throw new ArgumentOutOfRangeException(nameof(agent), agent, "Unknown coding agent.");
}
