using System.Windows;
using System.Windows.Input;
using Soffritto.Presentation;

namespace Soffritto.Desktop;

public partial class ConfirmDialog : Window
{
    private ConfirmDialog(Confirmation confirmation, string cancelText, bool canConfirm)
    {
        InitializeComponent();
        Title = confirmation.Title;
        TitleText.Text = confirmation.Title;
        DescriptionText.Text = confirmation.Description;
        ListsControl.ItemsSource = confirmation.Lists.Where(l => l.Rows.Count > 0).ToList();
        ConfirmButton.Content = confirmation.ConfirmText;
        ConfirmButton.Visibility = canConfirm ? Visibility.Visible : Visibility.Collapsed;
        CancelButton.Content = cancelText;
        Loaded += (_, _) => CancelButton.Focus();
    }

    /// <summary>
    /// Asks for confirmation with a modal window over <paramref name="owner"/>. True only when the
    /// confirm button is clicked: Esc, Enter and closing the window count as cancel.
    /// </summary>
    public static bool Ask(Window? owner, Confirmation confirmation, string cancelText = "Annulla")
        => Show(owner, new ConfirmDialog(confirmation, cancelText, canConfirm: true));

    /// <summary>
    /// The same window with only the close button, for an action that was refused before its
    /// confirmation: the reason stays on screen until it is read. The confirm text is ignored.
    /// </summary>
    public static void Inform(Window? owner, Confirmation notice, string closeText = "OK")
        => Show(owner, new ConfirmDialog(notice, closeText, canConfirm: false));

    private static bool Show(Window? owner, ConfirmDialog dialog)
    {

        // A window never shown cannot be an owner; a hidden or minimized one gives no center.
        if (owner is { IsLoaded: true })
        {
            dialog.Owner = owner;
        }

        dialog.WindowStartupLocation = dialog.Owner is { IsVisible: true } visible && visible.WindowState != WindowState.Minimized
            ? WindowStartupLocation.CenterOwner
            : WindowStartupLocation.CenterScreen;

        return dialog.ShowDialog() == true;
    }

    private void Confirm_Click(object sender, RoutedEventArgs e) => DialogResult = true;

    private void Card_MouseLeftButtonDown(object sender, MouseButtonEventArgs e) => DragMove();
}
