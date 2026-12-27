namespace DexX.Input.Models;

public enum InputMode
{
    Edit,
    Play
}

public enum MappingControlType
{
    SingleTap,
    PressAndHold,
    RepeatedTap,
    DirectionalPad
}

public sealed record NormalizedPoint(double X, double Y)
{
    public NormalizedPoint Clamp() => new(Math.Clamp(X, 0.0, 1.0), Math.Clamp(Y, 0.0, 1.0));
}

public sealed class MappingControl
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Label { get; set; } = "Control";
    public MappingControlType Type { get; set; } = MappingControlType.SingleTap;
    /// <summary>Normalized X coordinate [0.0..1.0] relative to active phone display area.</summary>
    public double X { get; set; } = 0.5;
    /// <summary>Normalized Y coordinate [0.0..1.0] relative to active phone display area.</summary>
    public double Y { get; set; } = 0.5;
    /// <summary>Normalized radius (used for touch badge size and joystick throw).</summary>
    public double Radius { get; set; } = 0.06;
    /// <summary>Physical key or mouse button binding token, e.g. "Key.Space", "Mouse.Left".</summary>
    public string Binding { get; set; } = string.Empty;
    /// <summary>Interval in milliseconds for RepeatedTap controls (min 40 ms).</summary>
    public int RepeatIntervalMs { get; set; } = 120;

    // DirectionalPad bindings
    public string UpBinding { get; set; } = "Key.W";
    public string DownBinding { get; set; } = "Key.S";
    public string LeftBinding { get; set; } = "Key.A";
    public string RightBinding { get; set; } = "Key.D";

    public MappingControl Clone() => new()
    {
        Id = Id,
        Label = Label,
        Type = Type,
        X = X,
        Y = Y,
        Radius = Radius,
        Binding = Binding,
        RepeatIntervalMs = RepeatIntervalMs,
        UpBinding = UpBinding,
        DownBinding = DownBinding,
        LeftBinding = LeftBinding,
        RightBinding = RightBinding
    };

    public string DisplayBadge => Type == MappingControlType.DirectionalPad
        ? FormatDpadBadge()
        : FormatBindingShort(Binding);

    public IEnumerable<string> GetActiveBindings()
    {
        if (Type == MappingControlType.DirectionalPad)
        {
            if (!string.IsNullOrWhiteSpace(UpBinding)) yield return UpBinding.Trim();
            if (!string.IsNullOrWhiteSpace(DownBinding)) yield return DownBinding.Trim();
            if (!string.IsNullOrWhiteSpace(LeftBinding)) yield return LeftBinding.Trim();
            if (!string.IsNullOrWhiteSpace(RightBinding)) yield return RightBinding.Trim();
        }
        else if (!string.IsNullOrWhiteSpace(Binding))
        {
            yield return Binding.Trim();
        }
    }

    private string FormatDpadBadge()
        => $"{FormatBindingShort(UpBinding)}/{FormatBindingShort(LeftBinding)}/{FormatBindingShort(DownBinding)}/{FormatBindingShort(RightBinding)}";

    public static string FormatBindingShort(string? binding)
    {
        if (string.IsNullOrWhiteSpace(binding))
        {
            return "?";
        }

        var trimmed = binding.Trim();
        if (trimmed.StartsWith("Key.", StringComparison.OrdinalIgnoreCase))
        {
            return trimmed[4..];
        }

        if (trimmed.StartsWith("Mouse.", StringComparison.OrdinalIgnoreCase))
        {
            return $"M-{trimmed[6..]}";
        }

        return trimmed;
    }
}

public sealed class ControlProfile
{
    public const int CurrentSchemaVersion = 1;

    public int SchemaVersion { get; set; } = CurrentSchemaVersion;
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "Custom Profile";
    public string? PackageName { get; set; }
    public string? Notes { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public List<MappingControl> Controls { get; set; } = new();

    public ControlProfile Clone(bool newId = false) => new()
    {
        SchemaVersion = SchemaVersion,
        Id = newId ? Guid.NewGuid().ToString("N") : Id,
        Name = newId ? $"{Name} (Copy)" : Name,
        PackageName = PackageName,
        Notes = Notes,
        CreatedAt = newId ? DateTimeOffset.UtcNow : CreatedAt,
        UpdatedAt = DateTimeOffset.UtcNow,
        Controls = Controls.Select(c => c.Clone()).ToList()
    };
}

public sealed record BindingConflict(string Binding, IReadOnlyList<string> ControlLabels);
