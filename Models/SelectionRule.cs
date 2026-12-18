namespace MyTaskTray.Models;

public sealed record SelectionRule(string Id, string Name, bool Visible = true,
    string Search = "", string Replacement = "", bool Regex = false)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Custom => Id.StartsWith("user-", StringComparison.Ordinal);
}
