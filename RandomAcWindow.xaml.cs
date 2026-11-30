using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using SnapHook.Models;
using SnapHook.Services;

namespace SnapHook;

/// <summary>Edits the global timing experiments without changing profile data.</summary>
public partial class TimingWindow : Window
{
    private const double CompactDialogHeight = 172;
    private const double ExpandedDialogHeight = 216;
    private const double DetailHeight = 44;

    private enum TimingSection
    {
        None,
        Gap,
        Overlap,
        Cadence
    }

    public TimingOptions Options { get; }
    private readonly Action<TimingOptions> _onChanged;
    private bool _loading;
    private TimingSection _expandedSection;
    private TextBox? _dragBox;
    private Point _dragOrigin;
    private int _dragStartValue;
    private bool _isDraggingValue;
    private bool _dragValueChanged;

    private const double DragPixelsPerStep = 4;
    private const double DragStartThreshold = 3;
    private static readonly Color ChevronIdleColor = Color.FromRgb(0x8A, 0x8A, 0x8A);
    private static readonly Color ChevronHoverColor = Color.FromRgb(0xD0, 0xD0, 0xD0);

    public TimingWindow(TimingOptions options, Action<TimingOptions> onChanged)
    {
        InitializeComponent();

        // Each switch and value is live: there is intentionally no pending copy
        // or Apply button. Closing this compact panel only closes the panel.
        Options = options;
        _onChanged = onChanged;

        _loading = true;
        CadenceToggle.IsChecked = Options.Cadence;
        OverlapToggle.IsChecked = Options.Overlap;
        GapToggle.IsChecked = Options.Gap;
        ShowTimingValues();
        _loading = false;

        foreach (var box in TimingBoxes())
        {
            DataObject.AddPastingHandler(box, TimingValue_Pasting);
            box.PreviewMouseLeftButtonDown += TimingValue_MouseLeftButtonDown;
            box.PreviewMouseMove += TimingValue_MouseMove;
            box.PreviewMouseLeftButtonUp += TimingValue_MouseLeftButtonUp;
            box.LostMouseCapture += TimingValue_LostMouseCapture;
        }

        SetExpandedSection(TimingSection.None, animate: false);
        Loaded += OnLoaded;
    }

    public void CoverOwnerBeforeShow(Window owner)
    {
        Left = owner.Left;
        Top = owner.Top;
        Width = owner.ActualWidth;
        Height = owner.ActualHeight;

        var radius = FindResource("WindowRadius") is CornerRadius corners ? corners.TopLeft : 8;
        RoundedRoot.Clip = new RectangleGeometry(new Rect(0, 0, Width, Height), radius, radius);
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        Dialog.Opacity = 0;
        ContentRendered += (_, _) => Dispatcher.BeginInvoke(() =>
            Dialog.BeginAnimation(OpacityProperty,
                Motion.Value(1, Motion.Move(Motion.Normal), EasingMode.EaseOut)),
            System.Windows.Threading.DispatcherPriority.Render);
    }

    private void TimingToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading)
        {
            return;
        }

        Options.Cadence = CadenceToggle.IsChecked == true;
        Options.Overlap = OverlapToggle.IsChecked == true;
        Options.Gap = GapToggle.IsChecked == true;

        // Let the toggle storyboard render its first frames before the owner
        // saves the profile and restarts the worker. Doing that synchronously
        // made the short animation appear to run at a very low frame rate.
        Dispatcher.BeginInvoke(
            System.Windows.Threading.DispatcherPriority.ContextIdle,
            new Action(() => _onChanged(Options)));
    }

    private void TimingSection_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string tag })
        {
            return;
        }

        var requested = tag switch
        {
            "Gap" => TimingSection.Gap,
            "Overlap" => TimingSection.Overlap,
            "Cadence" => TimingSection.Cadence,
            _ => TimingSection.None
        };

        SetExpandedSection(_expandedSection == requested ? TimingSection.None : requested, animate: true);
    }

    private void TimingRow_MouseEnter(object sender, MouseEventArgs e)
    {
        if (sender is Border row)
        {
            SetChevronHighlight(row.Tag as string, highlighted: true);
        }
    }

    private void TimingRow_MouseLeave(object sender, MouseEventArgs e)
    {
        if (sender is Border row)
        {
            SetChevronHighlight(row.Tag as string, highlighted: false);
        }
    }

    private void SetChevronHighlight(string? section, bool highlighted)
    {
        var target = highlighted ? ChevronHoverColor : ChevronIdleColor;

        switch (section)
        {
            case "Gap":
                AnimateChevron(GapChevronGlyph, target);
                break;
            case "Overlap":
                AnimateChevron(OverlapChevronGlyph, target);
                break;
            case "Cadence":
                AnimateChevron(CadenceChevronGlyph, target);
                break;
        }
    }

    private static void AnimateChevron(Path glyph, Color target)
    {
        var current = glyph.Stroke is SolidColorBrush existing
            ? existing.Color
            : ChevronIdleColor;
        var brush = new SolidColorBrush(current);
        glyph.Stroke = brush;
        brush.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation
        {
            From = current,
            To = target,
            Duration = TimeSpan.FromMilliseconds(140),
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
        }, HandoffBehavior.SnapshotAndReplace);
    }

    private void SetExpandedSection(TimingSection section, bool animate)
    {
        _expandedSection = section;
        SetDetailVisibility(GapDetails, GapChevron, section == TimingSection.Gap, animate);
        SetDetailVisibility(OverlapDetails, OverlapChevron, section == TimingSection.Overlap, animate);
        SetDetailVisibility(CadenceDetails, CadenceChevron, section == TimingSection.Cadence, animate);

        var height = section == TimingSection.None ? CompactDialogHeight : ExpandedDialogHeight;
        if (!animate)
        {
            Dialog.BeginAnimation(HeightProperty, null);
            Dialog.Height = height;
            return;
        }

        Dialog.BeginAnimation(HeightProperty,
            Motion.Value(height, Motion.Move(Motion.Normal), EasingMode.EaseInOut));
    }

    private static void SetDetailVisibility(Border details, RotateTransform chevron, bool visible, bool animate)
    {
        details.IsHitTestVisible = visible;
        var height = visible ? DetailHeight : 0;
        var opacity = visible ? 1 : 0;
        // Closed points right; expanded rotates once clockwise to point down.
        var angle = visible ? 90 : 0;

        if (!animate)
        {
            details.BeginAnimation(HeightProperty, null);
            details.BeginAnimation(OpacityProperty, null);
            chevron.BeginAnimation(RotateTransform.AngleProperty, null);
            details.Height = height;
            details.Opacity = opacity;
            chevron.Angle = angle;
            return;
        }

        var duration = Motion.Move(Motion.Normal);
        details.BeginAnimation(HeightProperty, Motion.Value(height, duration, EasingMode.EaseInOut));
        details.BeginAnimation(OpacityProperty, Motion.Value(opacity, duration, EasingMode.EaseOut));
        chevron.BeginAnimation(RotateTransform.AngleProperty,
            Motion.Value(angle, duration, EasingMode.EaseInOut));
    }

    private void TimingValue_PreviewTextInput(object sender, TextCompositionEventArgs e)
    {
        foreach (var character in e.Text)
        {
            if (!char.IsAsciiDigit(character))
            {
                e.Handled = true;
                return;
            }
        }
    }

    private void TimingValue_Pasting(object sender, DataObjectPastingEventArgs e)
    {
        if (!e.DataObject.GetDataPresent(DataFormats.UnicodeText) ||
            e.DataObject.GetData(DataFormats.UnicodeText) is not string text)
        {
            e.CancelCommand();
            return;
        }

        foreach (var character in text)
        {
            if (!char.IsAsciiDigit(character))
            {
                e.CancelCommand();
                return;
            }
        }
    }

    private void TimingValue_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter)
        {
            return;
        }

        CommitTimingValues();
        Keyboard.ClearFocus();
        e.Handled = true;
    }

    private void TimingValue_LostFocus(object sender, RoutedEventArgs e) => CommitTimingValues();

    private void TimingValue_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not TextBox box)
        {
            return;
        }

        var range = GetValueRange(box);
        _dragBox = box;
        _dragOrigin = e.GetPosition(this);
        _dragStartValue = ReadNumber(box, range.Fallback, range.Minimum, range.Maximum);
        _isDraggingValue = false;
        _dragValueChanged = false;
    }

    private void TimingValue_MouseMove(object sender, MouseEventArgs e)
    {
        if (sender is not TextBox box || _dragBox != box || e.LeftButton != MouseButtonState.Pressed)
        {
            return;
        }

        var horizontalDistance = e.GetPosition(this).X - _dragOrigin.X;
        if (!_isDraggingValue && Math.Abs(horizontalDistance) < DragStartThreshold)
        {
            return;
        }

        if (!_isDraggingValue)
        {
            _isDraggingValue = true;
            box.CaptureMouse();
            box.Cursor = Cursors.SizeWE;
        }

        var range = GetValueRange(box);
        var delta = (int)Math.Round(horizontalDistance / DragPixelsPerStep, MidpointRounding.AwayFromZero);
        var value = Math.Clamp(_dragStartValue + delta, range.Minimum, range.Maximum);
        if (box.Text != value.ToString())
        {
            box.Text = value.ToString();
            // Applying settings starts work outside this dialog (saving and sending a
            // profile update to the worker). Doing that on every mouse-move message
            // made the UI queue lag behind the cursor. Keep the edit local until the
            // drag ends, then apply its final value once.
            _dragValueChanged |= CommitTimingValues(notify: false);
        }

        e.Handled = true;
    }

    private void TimingValue_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is not TextBox box || _dragBox != box)
        {
            return;
        }

        var wasDragging = _isDraggingValue;
        FinishValueDrag(box);
        e.Handled = wasDragging;
    }

    private void TimingValue_LostMouseCapture(object sender, MouseEventArgs e)
    {
        if (sender is TextBox box && _dragBox == box)
        {
            FinishValueDrag(box);
        }
    }

    private void FinishValueDrag(TextBox box)
    {
        var applyFinalValue = _dragValueChanged;
        box.Cursor = null;
        _dragBox = null;
        _isDraggingValue = false;
        _dragValueChanged = false;

        if (box.IsMouseCaptured)
        {
            box.ReleaseMouseCapture();
        }

        if (applyFinalValue)
        {
            _onChanged(Options);
        }
    }

    private (int Fallback, int Minimum, int Maximum) GetValueRange(TextBox box) =>
        box == GapChanceBox ? (Options.GapChancePercent, 0, 100) :
        box == GapMinimumBox ? (Options.GapDelayMinMs, 1, 250) :
        box == GapMaximumBox ? (Options.GapDelayMaxMs, 1, 250) :
        box == OverlapEveryBox ? (Options.OverlapEverySwitches, 1, 1_000) :
        box == OverlapMinimumBox ? (Options.OverlapDelayMinMs, 1, 250) :
        box == OverlapMaximumBox ? (Options.OverlapDelayMaxMs, 1, 250) :
        box == CadenceMinimumBox ? (Options.CadenceDelayMinMs, 1, 250) :
        (Options.CadenceDelayMaxMs, 1, 250);

    private void ResetTiming_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string section })
        {
            return;
        }

        switch (section)
        {
        case "Gap":
            Options.GapChancePercent = 50;
            Options.GapDelayMinMs = 5;
            Options.GapDelayMaxMs = 15;
            break;
        case "Overlap":
            Options.OverlapEverySwitches = 5;
            Options.OverlapDelayMinMs = 15;
            Options.OverlapDelayMaxMs = 35;
            break;
        case "Cadence":
            Options.CadenceDelayMinMs = 15;
            Options.CadenceDelayMaxMs = 30;
            break;
        default:
            return;
        }

        PlayResetAnimation(section);
        ShowTimingValues();
        _onChanged(Options);
        Keyboard.ClearFocus();
    }

    private void PlayResetAnimation(string section)
    {
        RotateTransform? rotation = section switch
        {
            "Gap" => GapResetRotation,
            "Overlap" => OverlapResetRotation,
            "Cadence" => CadenceResetRotation,
            _ => null
        };

        if (rotation is null)
        {
            return;
        }

        rotation.BeginAnimation(RotateTransform.AngleProperty, null);
        rotation.Angle = 0;
        rotation.BeginAnimation(RotateTransform.AngleProperty,
            new DoubleAnimation(0, 360, TimeSpan.FromMilliseconds(560))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
                FillBehavior = FillBehavior.Stop
            });
    }

    private bool CommitTimingValues(bool notify = true)
    {
        if (_loading)
        {
            return false;
        }

        var gapChance = ReadNumber(GapChanceBox, Options.GapChancePercent, 0, 100);
        var gapMinimum = ReadNumber(GapMinimumBox, Options.GapDelayMinMs, 1, 250);
        var gapMaximum = ReadNumber(GapMaximumBox, Options.GapDelayMaxMs, 1, 250);
        NormalizeRange(ref gapMinimum, ref gapMaximum);

        var overlapEvery = ReadNumber(OverlapEveryBox, Options.OverlapEverySwitches, 1, 1_000);
        var overlapMinimum = ReadNumber(OverlapMinimumBox, Options.OverlapDelayMinMs, 1, 250);
        var overlapMaximum = ReadNumber(OverlapMaximumBox, Options.OverlapDelayMaxMs, 1, 250);
        NormalizeRange(ref overlapMinimum, ref overlapMaximum);
        var cadenceMinimum = ReadNumber(CadenceMinimumBox, Options.CadenceDelayMinMs, 1, 250);
        var cadenceMaximum = ReadNumber(CadenceMaximumBox, Options.CadenceDelayMaxMs, 1, 250);
        NormalizeRange(ref cadenceMinimum, ref cadenceMaximum);

        var changed = gapChance != Options.GapChancePercent ||
                      gapMinimum != Options.GapDelayMinMs || gapMaximum != Options.GapDelayMaxMs ||
                      overlapEvery != Options.OverlapEverySwitches ||
                      overlapMinimum != Options.OverlapDelayMinMs || overlapMaximum != Options.OverlapDelayMaxMs ||
                      cadenceMinimum != Options.CadenceDelayMinMs || cadenceMaximum != Options.CadenceDelayMaxMs;

        Options.GapChancePercent = gapChance;
        Options.GapDelayMinMs = gapMinimum;
        Options.GapDelayMaxMs = gapMaximum;
        Options.OverlapEverySwitches = overlapEvery;
        Options.OverlapDelayMinMs = overlapMinimum;
        Options.OverlapDelayMaxMs = overlapMaximum;
        Options.CadenceDelayMinMs = cadenceMinimum;
        Options.CadenceDelayMaxMs = cadenceMaximum;

        ShowTimingValues();
        if (changed && notify)
        {
            _onChanged(Options);
        }

        return changed;
    }

    private static int ReadNumber(TextBox box, int fallback, int minimum, int maximum) =>
        int.TryParse(box.Text, out var value) ? Math.Clamp(value, minimum, maximum) : fallback;

    private static void NormalizeRange(ref int minimum, ref int maximum)
    {
        if (maximum < minimum)
        {
            maximum = minimum;
        }
    }

    private void ShowTimingValues()
    {
        GapChanceBox.Text = Options.GapChancePercent.ToString();
        GapMinimumBox.Text = Options.GapDelayMinMs.ToString();
        GapMaximumBox.Text = Options.GapDelayMaxMs.ToString();
        OverlapEveryBox.Text = Options.OverlapEverySwitches.ToString();
        OverlapMinimumBox.Text = Options.OverlapDelayMinMs.ToString();
        OverlapMaximumBox.Text = Options.OverlapDelayMaxMs.ToString();
        CadenceMinimumBox.Text = Options.CadenceDelayMinMs.ToString();
        CadenceMaximumBox.Text = Options.CadenceDelayMaxMs.ToString();
    }

    private IEnumerable<TextBox> TimingBoxes()
    {
        yield return GapChanceBox;
        yield return GapMinimumBox;
        yield return GapMaximumBox;
        yield return OverlapEveryBox;
        yield return OverlapMinimumBox;
        yield return OverlapMaximumBox;
        yield return CadenceMinimumBox;
        yield return CadenceMaximumBox;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => Close();

    private void Backdrop_MouseDown(object sender, MouseButtonEventArgs e)
    {
        // Do not interpret an unused part of the dialog as its backdrop: routed
        // mouse events bubble from the dialog to the containing grid.
        if (Dialog.IsMouseOver)
        {
            return;
        }

        e.Handled = true;
        Close();
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        // Keep title-bar clicks inside this fixed dialog.
        e.Handled = true;
    }
}
