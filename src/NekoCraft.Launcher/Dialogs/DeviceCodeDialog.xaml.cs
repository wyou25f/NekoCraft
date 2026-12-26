using System.Windows;
using System.Windows.Media;
using NekoCraft.Launcher.Controls;
using NekoCraft.Launcher.Services;

namespace NekoCraft.Launcher.Dialogs;

/// <summary>Универсальное окно device-code входа (Microsoft и GitHub).</summary>
public partial class DeviceCodeDialog : DialogBase
{
    private readonly CancellationTokenSource _cts = new();
    private readonly string _url;
    private readonly string _code;

    public CancellationToken Token => _cts.Token;

    public DeviceCodeDialog(
        string title,
        string intro,
        string userCode,
        string url,
        string statusInitial,
        bool isGitHub = false)
    {
        InitializeComponent();
        TitleText.Text = title;
        IntroText.Text = intro;
        CodeText.Text = userCode;
        LinkText.Text = url;
        StatusText.Text = statusInitial;
        _url = url;
        _code = userCode;
        if (isGitHub)
            IconPath.Data = (Geometry)Application.Current.FindResource("IconCode");
    }

    public void SetStatus(string text)
    {
        void Apply()
        {
            StatusText.Text = text;
            ErrorText.Visibility = Visibility.Collapsed;
        }
        if (Dispatcher.CheckAccess()) Apply(); else Dispatcher.BeginInvoke(Apply);
    }

    public void SetError(string message)
    {
        void Apply()
        {
            StatusText.Text = "Не получилось";
            ErrorText.Text = message;
            ErrorText.Visibility = Visibility.Visible;
            StatusDot.Fill = (Brush)Application.Current.FindResource("DangerBrush");
        }
        if (Dispatcher.CheckAccess()) Apply(); else Dispatcher.BeginInvoke(Apply);
    }

    public void CompleteSuccess(string message)
    {
        void Apply()
        {
            StatusText.Text = message;
            ErrorText.Visibility = Visibility.Collapsed;
            StatusDot.Fill = (Brush)Application.Current.FindResource("SuccessBrush");
            Finish(true);
        }
        if (Dispatcher.CheckAccess()) Apply(); else Dispatcher.BeginInvoke(Apply);
    }

    private void OpenLink_Click(object sender, RoutedEventArgs e) => UIService.OpenUrl(_url);

    private void CopyCode_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Clipboard.SetText(_code);
            SetStatus("Код скопирован в буфер обмена.");
        }
        catch
        {
            SetStatus("Не удалось скопировать — введите код вручную.");
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e)
    {
        _cts.Cancel();
        Cancel();
    }

    public void DisposeToken()
    {
        try { _cts.Dispose(); } catch { /* ignored */ }
    }
}
