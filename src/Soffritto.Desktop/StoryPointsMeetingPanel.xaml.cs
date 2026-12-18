using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Soffritto.Desktop.ViewModels;

namespace Soffritto.Desktop;

public partial class StoryPointsMeetingPanel : UserControl
{
    public StoryPointsMeetingPanel()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
    }

    /// <summary>The panel's X: the host decides how to hide it.</summary>
    public event Action? CloseRequested;

    private void Close_Click(object sender, RoutedEventArgs e) => CloseRequested?.Invoke();

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.OldValue is StoryPointsMeetingViewModel old)
        {
            old.PropertyChanged -= OnMeetingChanged;
        }

        if (e.NewValue is StoryPointsMeetingViewModel meeting)
        {
            meeting.PropertyChanged += OnMeetingChanged;
            ApplyTheme(meeting);
        }
    }

    private void OnMeetingChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(StoryPointsMeetingViewModel.IsLight) && sender is StoryPointsMeetingViewModel meeting)
        {
            ApplyTheme(meeting);
        }
    }

    // The panel's dynamic resources: neutral backgrounds and texts here, accents from the
    // ViewModel's palette, which also uses them for the phase color.
    private void ApplyTheme(StoryPointsMeetingViewModel meeting)
    {
        var light = meeting.IsLight;
        var palette = meeting.Palette;

        // The app's neutrals (ThemeLight/ThemeDark), a step stronger where the TV needs it:
        // the borders of boxes and pills at least 3:1 on the card, text at least 4.5:1.
        Set("Bg", light ? "#F3F5F9" : "#131314");
        Set("Card", light ? "#FFFFFF" : "#1E1F20");
        Set("CardLine", light ? "#D3DAE3" : "#3C4043");
        Set("Tile", light ? "#E7ECF3" : "#2D2F31");
        Set("Theme.Control", light ? "#E7ECF3" : "#2D2F31");
        Set("Theme.ChipOutline", light ? "#1A000000" : "#24FFFFFF");
        Set("Theme.ButtonOutline", light ? "#24000000" : "#24FFFFFF");
        Set("Theme.ButtonGlow", light ? "#2E2A6FF0" : "#338AB4F8");
        Set("Theme.TextSoft", light ? "#444746" : "#C4C7C5");
        Set("Field", light ? "#FAFBFD" : "#18191A");
        Set("Line", light ? "#8A929E" : "#80868B");
        Set("Text", light ? "#1F1F1F" : "#F1F3F4");
        Set("Dim", light ? "#5F6368" : "#9AA0A6");
        Set("Body", light ? "#303134" : "#C4C7C5");
        Set("ScrollBarThumbBrush", light ? "#A65F6368" : "#809AA0A6");
        Set("ExpertBrush", palette.Expert);
        Set("DescriptionBrush", palette.Description);
        Set("ThinkingBrush", palette.Thinking);
        Set("VotesBrush", palette.Votes);
        Set("ExpiredBrush", palette.Expired);
        Set("OnAccent", palette.OnAccent);
    }

    private void Set(string key, string color)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
        brush.Freeze();
        Resources[key] = brush;
    }
}
