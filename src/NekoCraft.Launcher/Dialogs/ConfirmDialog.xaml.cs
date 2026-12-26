using System.Windows;
using System.Windows.Media;

namespace NekoCraft.Launcher.Dialogs;

public partial class ConfirmDialog : Controls.DialogBase
{
    public ConfirmDialog(string title, string message, string confirmText = "Удалить", bool danger = true)
    {
        InitializeComponent();
        TitleText.Text = title;
        MessageText.Text = message;
        ConfirmText.Text = confirmText;

        if (!danger)
        {
            IconBox.Background = (Brush)FindResource("InfoSoftBrush");
            IconPath.Fill = (Brush)FindResource("InfoBrush");
            IconPath.Data = (Geometry)FindResource("IconInfo");
            ConfirmButton.Style = (Style)FindResource("AccentButtonStyle");
            ConfirmIcon.Fill = (Brush)FindResource("OnAccentBrush");
        }
    }

    public override bool CloseOnScrimClick => true;

    private void Confirm_Click(object sender, RoutedEventArgs e) => Finish(true);

    private void Cancel_Click(object sender, RoutedEventArgs e) => Finish(false);

    private void Close_Click(object sender, RoutedEventArgs e) => Finish(false);
}
