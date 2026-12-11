using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Soffritto.Desktop.ViewModels;

namespace Soffritto.Desktop;

public partial class PullRequestsPanel : UserControl
{
    public PullRequestsPanel()
    {
        InitializeComponent();
    }

    /// <summary>The panel's X: the host decides how to hide it.</summary>
    public event Action? CloseRequested;

    /// <summary>“Switch side”: the host decides where to move it.</summary>
    public event Action? SwitchSideRequested;

    private void Close_Click(object sender, RoutedEventArgs e) => CloseRequested?.Invoke();

    private void SwitchSide_Click(object sender, RoutedEventArgs e) => SwitchSideRequested?.Invoke();

    /// <summary>Scrolls the panel to the group's card, if any. Call it once layout is done.</summary>
    public void Reveal(PullRequestGroup group)
    {
        var card = CreatedList.ItemContainerGenerator.ContainerFromItem(group) as FrameworkElement
            ?? ToReviewList.ItemContainerGenerator.ContainerFromItem(group) as FrameworkElement;
        card?.BringIntoView();
    }

    // The environments menu is built on click: the ContextMenu is not in the visual tree and
    // would not inherit the group's DataContext.
    private void OpenIn_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: PullRequestGroup group } button)
        {
            return;
        }

        var itemStyle = (Style)FindResource("CardMenuItem");
        var menu = new ContextMenu { PlacementTarget = button, Placement = PlacementMode.Bottom, Style = (Style)FindResource("CardMenu") };
        foreach (var target in group.Targets)
        {
            menu.Items.Add(new MenuItem { Header = Header(target), Command = target.Command, ToolTip = target.ToolTip, Style = itemStyle });
        }

        if (group.NewDockerTarget is { } docker)
        {
            if (menu.Items.Count > 0)
            {
                menu.Items.Add(new Separator { Style = (Style)FindResource("CardMenuSeparator") });
            }

            menu.Items.Add(new MenuItem { Header = docker.Label, Command = docker.Command, ToolTip = docker.ToolTip, Style = itemStyle });
        }

        menu.IsOpen = true;
    }

    // The label, and under it the muted line of what the environment is on now (none when free).
    private static object Header(CheckoutTarget target)
    {
        if (target.Detail.Length == 0)
        {
            return target.Label;
        }

        var detail = new TextBlock
        {
            Text = target.Detail,
            FontSize = 11,
            FontWeight = FontWeights.Normal,
            Opacity = target.IsHere ? 1 : 0.6,
            MaxWidth = 300,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new Thickness(0, 1, 0, 0),
        };
        if (target.IsHere)
        {
            detail.SetResourceReference(TextBlock.ForegroundProperty, "Theme.InfoText");
        }

        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = target.Label });
        panel.Children.Add(detail);
        return panel;
    }
}
