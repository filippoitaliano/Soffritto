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
        Set("Bg", light ? "#F0F4F9" : "#131314");
        Set("Card", light ? "#FFFFFF" : "#1E1F20");
        Set("CardLine", light ? "#DDE3EA" : "#2D2F31");
        Set("Tile", light ? "#E9EEF6" : "#282A2C");
        Set("Theme.Control", light ? "#E9EEF6" : "#282A2C");
        Set("Theme.ChipOutline", light ? "#00000000" : "#00FFFFFF");
        Set("Theme.ButtonOutline", light ? "#00000000" : "#00FFFFFF");
        Set("Theme.ButtonGlow", light ? "#141F1F1F" : "#14E3E3E3");
        Set("Theme.TextSoft", light ? "#444746" : "#C4C7C5");
        Set("Field", light ? "#F8FAFD" : "#18191A");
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
