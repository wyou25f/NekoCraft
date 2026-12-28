using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;

namespace NekoCraft.Launcher.Controls;

/// <summary>
/// Базовый компонент модального окна. Живёт внутри главного окна в слое ModalRoot
/// (над контентом приложения), а не в отдельном системном окне.
/// </summary>
public class ModalDialog : UserControl
{
    public static readonly StyledProperty<string> TitleProperty =
        AvaloniaProperty.Register<ModalDialog, string>(nameof(Title), string.Empty);

    public event EventHandler? CloseRequested;

    public string Title
    {
        get => GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    /// <summary>Можно ли закрыть кликом по пустой области затемнённого фона.</summary>
    public virtual bool CloseOnBackdrop => true;

    /// <summary>Можно ли закрыть клавишей Esc.</summary>
    public virtual bool CloseOnEscape => true;

    /// <summary>Запросить закрытие модального окна у главного окна.</summary>
    public void Close() => CloseRequested?.Invoke(this, EventArgs.Empty);

    internal void RaiseShown() => OnShown();

    internal void RaiseClosed() => OnClosed();

    protected virtual void OnShown() { }

    protected virtual void OnClosed() { }

    /// <summary>Совместимость с разметкой шапок диалогов: перетаскивание не требуется внутри окна.</summary>
    protected void Header_PointerPressed(object? sender, PointerPressedEventArgs e) { }

    /// <summary>Показать диалог в модальном слое главного окна и дождаться закрытия.</summary>
    public static async Task ShowAsync(Window owner, ModalDialog dialog)
    {
        if (TopLevel.GetTopLevel(owner) is Views.MainWindow main)
        {
            await main.ShowModalAsync(dialog);
            return;
        }
        throw new InvalidOperationException("Не найдено главное окно для модального слоя.");
    }
}
