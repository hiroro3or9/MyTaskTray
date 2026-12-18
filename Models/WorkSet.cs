using System.Text.Json.Serialization;

namespace MyTaskTray.Models;

[JsonConverter(typeof(JsonStringEnumConverter<WorkStepKind>))]
public enum WorkStepKind { Clipboard, Collect, Split, Transform, Join, Template, Item, Append, Paste, Copy, Memory }

public sealed record WorkStep
{
    public string Id { get; init; } = ClipItem.NewId();
    public WorkStepKind Kind { get; set; }
    public string Argument { get; set; } = "";
    public string Reference { get; set; } = "";
    public bool FromWork { get; set; }
    public bool Unique { get; set; }
    public bool Trim { get; set; }
    [JsonIgnore] public bool Final => Kind is WorkStepKind.Copy or WorkStepKind.Memory or WorkStepKind.Paste;
}

public sealed record WorkSet
{
    public string Id { get; init; } = ClipItem.NewId();
    public int Version { get; init; } = 1;
    public string Name { get; set; } = "新しい作業セット";
    public List<WorkStep> Steps { get; set; } = [];

    public WorkSet Copy(bool duplicate = false) => this with
    {
        Id = duplicate ? ClipItem.NewId() : Id,
        Name = duplicate ? Name + " のコピー" : Name,
        Steps = Steps.Select(s => s with { Id = duplicate ? ClipItem.NewId() : s.Id }).ToList()
    };
}
