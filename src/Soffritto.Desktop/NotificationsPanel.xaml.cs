using System.Windows;
using System.Windows.Controls;

namespace Soffritto.Desktop;

public partial class NotificationsPanel : UserControl
{
    public NotificationsPanel()
    {
        InitializeComponent();
        Shell.CloseRequested += () => CloseRequested?.Invoke();
    }

    /// <summary>The panel's X: the host decides how to hide it.</summary>
    public event Action? CloseRequested;

    /// <summary>The panel's paper, which the window gives its frame to.</summary>
    public PanelPage Page => Shell.Page;

}
