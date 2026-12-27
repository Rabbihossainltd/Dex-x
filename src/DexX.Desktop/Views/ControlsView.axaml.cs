using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using DexX.Core.Models;
using DexX.Input.Mapping;
using DexX.Input.Models;
using DexX.Input.Profiles;
using DexX.Input.Transform;
using DexX.Platform.Services;

namespace DexX.Desktop.Views;

public partial class ControlsView : UserControl
{
    private SharedAppController? _controller;
    private Func<Bitmap?>? _liveFrameProvider;
    private readonly MappingUndoStack _undo = new();
    private List<ControlProfile> _profiles = new();
    private ControlProfile? _currentProfile;
    private MappingControl? _selectedControl;
    private MappingControl? _draggingControl;
    private bool _capturingKey;
    private bool _suppressEvents;
    private int _previewW = 1080;
    private int _previewH = 1920;

    public ControlsView()
    {
        InitializeComponent();
        AddHandler(KeyDownEvent, ControlsView_KeyDown, RoutingStrategies.Tunnel);
    }

    public void Initialize(SharedAppController controller, Func<Bitmap?>? liveFrameProvider = null)
    {
        _controller = controller;
        _liveFrameProvider = liveFrameProvider;
        LoadProfiles(controller.Settings.Input.LastSelectedProfileId);
    }

    public void RefreshPreviewIfNeeded() => RenderCanvas();

    private void LoadProfiles(string? preserveProfileId = null)
    {
        if (_controller is null) return;
        _profiles = _controller.ProfileStore.LoadAll(out var warnings).ToList();
        if (warnings.Count > 0) _controller.RaiseToast(string.Join(" ", warnings));

        _suppressEvents = true;
        try
        {
            ProfilesListBox.Items.Clear();
            foreach (var p in _profiles)
            {
                ProfilesListBox.Items.Add(new ListBoxItem { Content = $"{p.Name} ({p.Controls.Count})", Tag = p });
            }

            if (_profiles.Count > 0)
            {
                var idx = 0;
                if (!string.IsNullOrEmpty(preserveProfileId))
                {
                    var found = _profiles.FindIndex(p => p.Id == preserveProfileId);
                    if (found >= 0) idx = found;
                }

                ProfilesListBox.SelectedIndex = idx;
                SelectProfile(_profiles[idx]);
            }
            else
            {
                SelectProfile(null);
            }
        }
        finally
        {
            _suppressEvents = false;
        }
    }

    private void SelectProfile(ControlProfile? profile)
    {
        _currentProfile = profile;
        _selectedControl = null;
        _undo.Clear();
        UpdateUndoButtons();
        ProfileNameBox.Text = profile?.Name ?? string.Empty;
        ProfilePackageBox.Text = profile?.PackageName ?? string.Empty;
        UpdateInspector();
        RenderCanvas();
    }

    private void ProfilesListBox_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_suppressEvents) return;
        SelectProfile((ProfilesListBox.SelectedItem as ListBoxItem)?.Tag as ControlProfile);
    }

    private void NewProfile_Click(object? sender, RoutedEventArgs e)
    {
        if (_controller is null) return;
        var profile = new ControlProfile { Name = $"Custom Profile {_profiles.Count + 1}", Notes = "User-created profile." };
        _controller.ProfileStore.Save(profile);
        LoadProfiles(profile.Id);
    }

    private void DuplicateProfile_Click(object? sender, RoutedEventArgs e)
    {
        if (_controller is null || _currentProfile is null) return;
        var copy = _currentProfile.Clone(newId: true);
        _controller.ProfileStore.Save(copy);
        LoadProfiles(copy.Id);
    }

    private async void DeleteProfile_Click(object? sender, RoutedEventArgs e)
    {
        if (_controller is null || _currentProfile is null) return;
        var ok = await UiDialogs.ConfirmAsync(this, "Confirm Delete", $"Delete profile '{_currentProfile.Name}'?", "Delete");
        if (!ok) return;
        _controller.ProfileStore.Delete(_currentProfile.Id);
        LoadProfiles();
    }

    private async void SaveProfile_Click(object? sender, RoutedEventArgs e)
    {
        if (_controller is null || _currentProfile is null) return;
        try
        {
            var id = _currentProfile.Id;
            _currentProfile.Name = ProfileNameBox.Text?.Trim() ?? string.Empty;
            _currentProfile.PackageName = string.IsNullOrWhiteSpace(ProfilePackageBox.Text) ? null : ProfilePackageBox.Text.Trim();
            _controller.ProfileStore.Save(_currentProfile);
            _controller.SetActiveProfile(_currentProfile);
            _controller.RaiseToast($"Saved profile '{_currentProfile.Name}'.");
            LoadProfiles(id);
        }
        catch (Exception ex)
        {
            await UiDialogs.ShowMessageAsync(this, "Save Failed", ex.Message);
        }
    }

    private async void ImportProfile_Click(object? sender, RoutedEventArgs e)
    {
        if (_controller is null) return;
        var top = TopLevel.GetTopLevel(this);
        if (top is null) return;
        var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Import JSON Profile",
            FileTypeFilter = new[] { new FilePickerFileType("JSON Profile") { Patterns = new[] { "*.json" } } }
        });
        if (files.Count == 0) return;

        try
        {
            var imported = _controller.ProfileStore.ImportProfile(files[0].Path.LocalPath);
            _controller.RaiseToast($"Imported profile '{imported.Name}'.");
            LoadProfiles(imported.Id);
        }
        catch (Exception ex)
        {
            await UiDialogs.ShowMessageAsync(this, "Import Rejected", ex.Message);
        }
    }

    private async void ExportProfile_Click(object? sender, RoutedEventArgs e)
    {
        if (_controller is null || _currentProfile is null) return;
        var top = TopLevel.GetTopLevel(this);
        if (top is null) return;
        var file = await top.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Export JSON Profile",
            SuggestedFileName = $"{_currentProfile.Name}.json",
            FileTypeChoices = new[] { new FilePickerFileType("JSON Profile") { Patterns = new[] { "*.json" } } }
        });
        if (file is null) return;

        try
        {
            _controller.ProfileStore.ExportProfile(_currentProfile, file.Path.LocalPath);
            _controller.RaiseToast($"Exported profile to {Path.GetFileName(file.Path.LocalPath)}.");
        }
        catch (Exception ex)
        {
            await UiDialogs.ShowMessageAsync(this, "Export Failed", ex.Message);
        }
    }

    private async void CapturePreview_Click(object? sender, RoutedEventArgs e)
    {
        var liveBmp = _liveFrameProvider?.Invoke();
        if (liveBmp is not null)
        {
            _previewW = liveBmp.PixelSize.Width;
            _previewH = liveBmp.PixelSize.Height;
            PreviewImage.Source = liveBmp;
            NoPreviewText.IsVisible = false;
            PhoneOutlineGuide.IsVisible = false;
            RenderCanvas();
            _controller?.RaiseToast("Captured preview from live stream.");
            return;
        }

        if (_controller?.SessionManager.SelectedDevice is not { State: AdbDeviceState.Device } dev)
        {
            await UiDialogs.ShowMessageAsync(this, "No Device", "Connect an authorized Android phone to capture a real screen preview.");
            return;
        }

        try
        {
            var png = await _controller.AdbClient.CaptureScreenshotPngAsync(dev.Serial);
            using var ms = new MemoryStream(png);
            var bmp = new Bitmap(ms);
            _previewW = bmp.PixelSize.Width;
            _previewH = bmp.PixelSize.Height;
            PreviewImage.Source = bmp;
            NoPreviewText.IsVisible = false;
            PhoneOutlineGuide.IsVisible = false;
            RenderCanvas();
        }
        catch (Exception ex)
        {
            await UiDialogs.ShowMessageAsync(this, "Preview Capture Failed", ex.Message);
        }
    }

    private async void AddControl(MappingControlType type)
    {
        if (_currentProfile is null)
        {
            await UiDialogs.ShowMessageAsync(this, "No Profile Selected", "Create or select a profile first.");
            return;
        }

        RecordUndo();
        var control = new MappingControl
        {
            Type = type,
            Label = type switch
            {
                MappingControlType.DirectionalPad => "Move Stick",
                MappingControlType.RepeatedTap => "Rapid Tap",
                MappingControlType.PressAndHold => "Hold Action",
                _ => "Tap"
            },
            X = type == MappingControlType.DirectionalPad ? 0.2 : 0.5,
            Y = type == MappingControlType.DirectionalPad ? 0.72 : 0.5,
            Radius = type == MappingControlType.DirectionalPad ? 0.11 : 0.055,
            Binding = type == MappingControlType.DirectionalPad ? string.Empty : "Key.Space"
        };

        _currentProfile.Controls.Add(control);
        _selectedControl = control;
        UpdateInspector();
        RenderCanvas();
    }

    private void AddSingleTap_Click(object? sender, RoutedEventArgs e) => AddControl(MappingControlType.SingleTap);
    private void AddHold_Click(object? sender, RoutedEventArgs e) => AddControl(MappingControlType.PressAndHold);
    private void AddRepeat_Click(object? sender, RoutedEventArgs e) => AddControl(MappingControlType.RepeatedTap);
    private void AddDpad_Click(object? sender, RoutedEventArgs e) => AddControl(MappingControlType.DirectionalPad);

    private void DeleteControl_Click(object? sender, RoutedEventArgs e)
    {
        if (_currentProfile is null || _selectedControl is null) return;
        RecordUndo();
        _currentProfile.Controls.Remove(_selectedControl);
        _selectedControl = null;
        UpdateInspector();
        RenderCanvas();
    }

    private async void ResetControls_Click(object? sender, RoutedEventArgs e)
    {
        if (_currentProfile is null) return;
        var ok = await UiDialogs.ConfirmAsync(this, "Reset Profile", "Remove all controls from this profile?", "Reset");
        if (!ok) return;
        RecordUndo();
        _currentProfile.Controls.Clear();
        _selectedControl = null;
        UpdateInspector();
        RenderCanvas();
    }

    private void Undo_Click(object? sender, RoutedEventArgs e)
    {
        if (_currentProfile is null) return;
        var prev = _undo.Undo(_currentProfile);
        if (prev is null) return;
        _currentProfile = prev;
        _selectedControl = null;
        UpdateUndoButtons();
        UpdateInspector();
        RenderCanvas();
    }

    private void Redo_Click(object? sender, RoutedEventArgs e)
    {
        if (_currentProfile is null) return;
        var next = _undo.Redo(_currentProfile);
        if (next is null) return;
        _currentProfile = next;
        _selectedControl = null;
        UpdateUndoButtons();
        UpdateInspector();
        RenderCanvas();
    }

    private void RecordUndo()
    {
        if (_currentProfile is null) return;
        _undo.RecordSnapshot(_currentProfile);
        UpdateUndoButtons();
    }

    private void UpdateUndoButtons()
    {
        UndoButton.IsEnabled = _undo.CanUndo;
        RedoButton.IsEnabled = _undo.CanRedo;
    }

    private void UpdateInspector()
    {
        _suppressEvents = true;
        try
        {
            InspectorPanel.IsEnabled = _selectedControl is not null;
            if (_selectedControl is null)
            {
                ControlLabelBox.Text = string.Empty;
                ControlBindingBox.Text = string.Empty;
                RepeatIntervalBox.Text = string.Empty;
                InspectorHintText.Text = string.Empty;
                CoordsText.Text = "No control selected";
                return;
            }

            ControlLabelBox.Text = _selectedControl.Label;
            ControlBindingBox.Text = _selectedControl.Type == MappingControlType.DirectionalPad ? "WASD" : _selectedControl.Binding;
            RepeatIntervalBox.Text = _selectedControl.RepeatIntervalMs.ToString();
            RepeatIntervalBox.IsEnabled = _selectedControl.Type == MappingControlType.RepeatedTap;
            RadiusSlider.Value = _selectedControl.Radius;
            CoordsText.Text = $"Normalized: X={_selectedControl.X:F3}, Y={_selectedControl.Y:F3}";
        }
        finally
        {
            _suppressEvents = false;
        }
    }

    private void InspectorField_Changed(object? sender, TextChangedEventArgs e)
    {
        if (_suppressEvents || _selectedControl is null) return;
        _selectedControl.Label = ControlLabelBox.Text ?? string.Empty;
        InspectorHintText.Text = string.Empty;
        if (_selectedControl.Type == MappingControlType.RepeatedTap)
        {
            if (int.TryParse(RepeatIntervalBox.Text, out var ms) && ms is >= 40 and <= 5000)
                _selectedControl.RepeatIntervalMs = ms;
            else
                InspectorHintText.Text = "Enter an interval between 40 and 5000 ms.";
        }

        RenderCanvas();
    }

    private void RadiusSlider_Changed(object? sender, Avalonia.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        if (_suppressEvents || _selectedControl is null) return;
        _selectedControl.Radius = RadiusSlider.Value;
        RenderCanvas();
    }

    private void BindMouseButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_selectedControl is null || _selectedControl.Type == MappingControlType.DirectionalPad) return;
        if (sender is Button { Tag: string token })
        {
            RecordUndo();
            _selectedControl.Binding = token;
            _capturingKey = false;
            CaptureKeyButton.Content = "Capture";
            UpdateInspector();
            RenderCanvas();
        }
    }

    private void CaptureKey_Click(object? sender, RoutedEventArgs e)
    {
        if (_selectedControl is null || _selectedControl.Type == MappingControlType.DirectionalPad) return;
        _capturingKey = true;
        CaptureKeyButton.Content = "Press key (Esc cancel)";
        Focus();
    }

    private void ControlsView_KeyDown(object? sender, KeyEventArgs e)
    {
        if (!_capturingKey || _selectedControl is null) return;
        if (e.Key == Key.Escape)
        {
            _capturingKey = false;
            CaptureKeyButton.Content = "Capture";
            e.Handled = true;
            return;
        }

        RecordUndo();
        _selectedControl.Binding = $"Key.{e.Key}";
        _capturingKey = false;
        CaptureKeyButton.Content = "Capture";
        UpdateInspector();
        RenderCanvas();
        e.Handled = true;
    }

    private void EditorHost_SizeChanged(object? sender, SizeChangedEventArgs e) => RenderCanvas();

    private void RenderCanvas()
    {
        MappingCanvas.Children.Clear();
        var rect = ViewportTransform.ComputeDisplayRect(EditorHost.Bounds.Width, EditorHost.Bounds.Height, _previewW, _previewH, DisplayScaleMode.Fit);
        PhoneOutlineGuide.Width = Math.Max(0, rect.Width);
        PhoneOutlineGuide.Height = Math.Max(0, rect.Height);
        if (_currentProfile is null)
        {
            ConflictBanner.IsVisible = false;
            return;
        }

        foreach (var ctrl in _currentProfile.Controls)
        {
            var (vx, vy) = ViewportTransform.NormalizedToViewport(new NormalizedPoint(ctrl.X, ctrl.Y), rect);
            var diameter = Math.Max(46, ctrl.Radius * Math.Min(rect.Width, rect.Height) * 2.0);
            var isSelected = ReferenceEquals(ctrl, _selectedControl);

            var badge = new Border
            {
                Width = ctrl.Type == MappingControlType.DirectionalPad ? diameter * 1.35 : diameter,
                Height = ctrl.Type == MappingControlType.DirectionalPad ? diameter * 1.35 : diameter,
                CornerRadius = new CornerRadius(diameter),
                Background = new SolidColorBrush(isSelected ? Color.FromArgb(190, 37, 99, 235) : Color.FromArgb(150, 15, 23, 42)),
                BorderBrush = new SolidColorBrush(isSelected ? Colors.White : Color.FromArgb(220, 96, 165, 250)),
                BorderThickness = new Thickness(isSelected ? 2.5 : 1.5),
                Cursor = new Cursor(StandardCursorType.SizeAll),
                Child = new StackPanel
                {
                    VerticalAlignment = VerticalAlignment.Center,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Children =
                    {
                        new TextBlock { Text = ctrl.DisplayBadge, Foreground = Brushes.White, FontSize = 9.5, FontWeight = FontWeight.Bold, HorizontalAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center },
                        new TextBlock { Text = ctrl.Label, Foreground = Brushes.LightGray, FontSize = 8.5, HorizontalAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center }
                    }
                }
            };

            badge.PointerPressed += (_, args) =>
            {
                _selectedControl = ctrl;
                _draggingControl = ctrl;
                RecordUndo();
                args.Pointer.Capture(MappingCanvas);
                UpdateInspector();
                RenderCanvas();
                args.Handled = true;
            };

            Canvas.SetLeft(badge, vx - badge.Width / 2.0);
            Canvas.SetTop(badge, vy - badge.Height / 2.0);
            MappingCanvas.Children.Add(badge);
        }

        var conflicts = MappingValidator.DetectConflicts(_currentProfile);
        if (conflicts.Count > 0)
        {
            ConflictBanner.IsVisible = true;
            ConflictText.Text = "Conflicting bindings detected: " +
                                string.Join(" | ", conflicts.Select(c => $"{c.Binding} ({string.Join(", ", c.ControlLabels)})"));
        }
        else
        {
            ConflictBanner.IsVisible = false;
        }
    }

    private void MappingCanvas_PointerMoved(object? sender, PointerEventArgs e)
    {
        if (_draggingControl is null || _currentProfile is null) return;
        var pos = e.GetPosition(MappingCanvas);
        var rect = ViewportTransform.ComputeDisplayRect(EditorHost.Bounds.Width, EditorHost.Bounds.Height, _previewW, _previewH, DisplayScaleMode.Fit);
        if (ViewportTransform.TryViewportToNormalized(pos.X, pos.Y, rect, out var norm))
        {
            _draggingControl.X = norm.X;
            _draggingControl.Y = norm.Y;
            CoordsText.Text = $"Normalized: X={norm.X:F3}, Y={norm.Y:F3}";
            RenderCanvas();
        }
    }

    private void MappingCanvas_PointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_draggingControl is null) return;
        _draggingControl = null;
        e.Pointer.Capture(null);
        MappingCanvas.Cursor = Cursor.Default;
    }
}
