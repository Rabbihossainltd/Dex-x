using DexX.Core.Models;
using DexX.Input.Mapping;
using DexX.Input.Models;
using DexX.Input.Profiles;
using DexX.Input.Runtime;
using DexX.Input.Transform;
using DexX.Streaming.Protocol;
using Xunit;

namespace DexX.Input.Tests;

public sealed class ViewportTransformTests
{
    [Fact]
    public void FitMode_CentersLetterboxedPhoneDisplay_AndMapsBidirectionally()
    {
        // Landscape host 1600x900 showing portrait 1080x1920 phone
        var rect = ViewportTransform.ComputeDisplayRect(1600, 900, 1080, 1920, DisplayScaleMode.Fit);
        Assert.Equal(900, rect.Height, 1);
        Assert.Equal(506.25, rect.Width, 1);
        Assert.True(rect.X > 0); // pillarboxed

        // Click outside phone area must return false
        Assert.False(ViewportTransform.TryViewportToNormalized(50, 450, rect, out _));

        // Center click maps to (0.5, 0.5) -> device center
        Assert.True(ViewportTransform.TryViewportToNormalized(800, 450, rect, out var norm));
        Assert.Equal(0.5, norm.X, 3);
        Assert.Equal(0.5, norm.Y, 3);

        var (dx, dy) = ViewportTransform.NormalizedToDevice(norm, 1080, 1920);
        Assert.InRange(dx, 539, 540);
        Assert.InRange(dy, 959, 960);
    }

    [Fact]
    public void StretchMode_FillsEntireViewport()
    {
        var rect = ViewportTransform.ComputeDisplayRect(1280, 720, 1080, 1920, DisplayScaleMode.Stretch);
        Assert.Equal(0, rect.X);
        Assert.Equal(0, rect.Y);
        Assert.Equal(1280, rect.Width);
        Assert.Equal(720, rect.Height);
    }
}

public sealed class MappingAndProfileTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"dexx-input-tests-{Guid.NewGuid():N}");

    public MappingAndProfileTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    [Fact]
    public void DetectConflicts_FindsDuplicateBindingsAcrossControlsAndDpad()
    {
        var profile = new ControlProfile
        {
            Name = "Conflict Test",
            Controls = new()
            {
                new MappingControl { Label = "Move", Type = MappingControlType.DirectionalPad, UpBinding = "Key.W" },
                new MappingControl { Label = "Jump", Type = MappingControlType.SingleTap, Binding = "Key.W" }
            }
        };

        var conflicts = MappingValidator.DetectConflicts(profile);
        Assert.Single(conflicts);
        Assert.Equal("Key.W", conflicts[0].Binding);
        Assert.Equal(2, conflicts[0].ControlLabels.Count);
    }

    [Fact]
    public void ProfileStore_RoundTripsValidProfile_AndRejectsMalformedOrUnsafeJson()
    {
        var store = new ProfileStore(_dir);
        var profile = new ControlProfile
        {
            Name = "My Game",
            PackageName = "com.example.mygame",
            Controls = new()
            {
                new MappingControl { Label = "Fire", Type = MappingControlType.SingleTap, X = 0.85, Y = 0.72, Binding = "Mouse.Left" },
                new MappingControl { Label = "Move", Type = MappingControlType.DirectionalPad, X = 0.2, Y = 0.75, Radius = 0.1 }
            }
        };

        store.Save(profile);
        var loaded = store.LoadAll(out var warnings);
        Assert.Empty(warnings);
        Assert.Single(loaded);
        Assert.Equal(2, loaded[0].Controls.Count);

        var badFile = Path.Combine(_dir, "malformed.json");
        File.WriteAllText(badFile, "{ \"name\": \"Evil\", \"schemaVersion\": 1, \"controls\": [ { \"id\": \"1\", \"x\": 99, \"y\": 0, \"radius\": 0.05, \"binding\": \"exec:cmd.exe\" } ] }");
        Assert.Throws<DexXException>(() => store.ImportProfile(badFile));
    }

    [Fact]
    public void UndoRedoStack_RestoresControlChanges()
    {
        var undo = new MappingUndoStack();
        var p = new ControlProfile { Name = "P" };
        undo.RecordSnapshot(p);
        p.Controls.Add(new MappingControl { Label = "A", Binding = "Key.A" });

        var undone = undo.Undo(p);
        Assert.NotNull(undone);
        Assert.Empty(undone!.Controls);

        var redone = undo.Redo(undone);
        Assert.NotNull(redone);
        Assert.Single(redone!.Controls);
    }
}

public sealed class InputRuntimeEngineTests
{
    [Fact]
    public void EditMode_NeverEmitsControlMessages()
    {
        var sent = new List<byte[]>();
        using var engine = new InputRuntimeEngine(sent.Add);
        engine.SetStreamDimensions(1080, 1920);
        engine.IsEnabled = true;
        engine.Mode = InputMode.Edit;

        Assert.False(engine.HandleBindingDown("Key.W"));
        engine.HandleDirectMouseDown(new NormalizedPoint(0.5, 0.5), AndroidMotionButtons.Primary);
        Assert.Empty(sent);
    }

    [Fact]
    public void ReleaseAllActiveInputs_SendsUpForEveryHeldKeyAndTouch()
    {
        var sent = new List<byte[]>();
        using var engine = new InputRuntimeEngine(sent.Add);
        engine.SetStreamDimensions(1080, 1920);
        engine.IsEnabled = true;
        engine.Mode = InputMode.Play;
        engine.SetActiveProfile(new ControlProfile
        {
            Name = "Test",
            Controls = new()
            {
                new MappingControl { Label = "Fire", Type = MappingControlType.PressAndHold, X = 0.8, Y = 0.8, Binding = "Key.F" },
                new MappingControl { Label = "Stick", Type = MappingControlType.DirectionalPad, X = 0.2, Y = 0.7, Radius = 0.1 }
            }
        });

        engine.HandleBindingDown("Key.F"); // mapped pointer down
        engine.HandleBindingDown("Key.W"); // dpad down + move
        engine.HandleBindingDown("Key.Space"); // raw Android key down

        Assert.True(engine.ActivePointerCount >= 2);
        Assert.Equal(1, engine.HeldKeyCount);

        engine.ReleaseAllActiveInputs();

        Assert.Equal(0, engine.ActivePointerCount);
        Assert.Equal(0, engine.HeldKeyCount);

        // Verify UP packets exist for both touch and keycode channels
        Assert.Contains(sent, m => m[0] == (byte)ScrcpyControlMessageType.InjectTouchEvent && m[1] == (byte)AndroidMotionAction.Up);
        Assert.Contains(sent, m => m[0] == (byte)ScrcpyControlMessageType.InjectKeycode && m[1] == (byte)AndroidKeyAction.Up);
    }

    [Fact]
    public void HandleDirectMouseUp_WithoutPriorDown_EmitsNoPacket()
    {
        var sent = new List<byte[]>();
        using var engine = new InputRuntimeEngine(sent.Add);
        engine.SetStreamDimensions(1080, 1920);
        engine.IsEnabled = true;
        engine.Mode = InputMode.Play;

        engine.HandleDirectMouseUp(new NormalizedPoint(0.5, 0.5), AndroidMotionButtons.Primary);
        Assert.Empty(sent);
    }

    [Fact]
    public void MouseAuxButtons_TriggerMappedTouchControls()
    {
        var sent = new List<byte[]>();
        using var engine = new InputRuntimeEngine(sent.Add);
        engine.SetStreamDimensions(1080, 1920);
        engine.IsEnabled = true;
        engine.Mode = InputMode.Play;
        engine.SetActiveProfile(new ControlProfile
        {
            Name = "MouseAux",
            Controls = new()
            {
                new MappingControl { Label = "Ping", Type = MappingControlType.SingleTap, X = 0.5, Y = 0.5, Binding = "Mouse.Middle" },
                new MappingControl { Label = "Dash", Type = MappingControlType.PressAndHold, X = 0.8, Y = 0.7, Binding = "Mouse.X1" }
            }
        });

        Assert.True(engine.HandleBindingDown("Mouse.Middle"));
        Assert.True(engine.HandleBindingUp("Mouse.Middle"));
        Assert.True(engine.HandleBindingDown("Mouse.X1"));
        Assert.True(engine.HandleBindingUp("Mouse.X1"));

        Assert.Equal(2, sent.Count(m => m[0] == (byte)ScrcpyControlMessageType.InjectTouchEvent && m[1] == (byte)AndroidMotionAction.Down));
        Assert.Equal(2, sent.Count(m => m[0] == (byte)ScrcpyControlMessageType.InjectTouchEvent && m[1] == (byte)AndroidMotionAction.Up));
    }

    [Theory]
    [InlineData("Key.CapsLock", "Key.Capital")]
    [InlineData("Key.PageUp", "Key.Prior")]
    [InlineData("Key.PageDown", "Key.Next")]
    [InlineData("Key.LeftShift", "Key.ShiftLeft")]
    [InlineData("Key.LeftCtrl", "Key.ControlLeft")]
    [InlineData("Key.LeftAlt", "Key.AltLeft")]
    [InlineData("Key.Back", "Key.BackSpace")]
    public void AndroidKeyCodes_WpfAndAvaloniaAliasesMapIdentically(string wpfToken, string avaloniaToken)
    {
        Assert.True(AndroidKeyCodes.TryMapBindingToKeyCode(wpfToken, out var wpfCode));
        Assert.True(AndroidKeyCodes.TryMapBindingToKeyCode(avaloniaToken, out var avCode));
        Assert.Equal(wpfCode, avCode);
    }
}
