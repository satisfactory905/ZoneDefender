namespace ZoneDefender.Core.Models;

public class Rule
{
    public int Id { get; set; }
    public string ProcessPath { get; set; } = string.Empty;
    public RuleAction Action { get; set; } = RuleAction.Block;
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }

    public bool Matches(string processPath) =>
        string.Equals(ProcessPath, processPath, StringComparison.OrdinalIgnoreCase);
}
