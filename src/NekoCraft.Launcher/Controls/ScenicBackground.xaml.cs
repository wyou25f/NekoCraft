using System.Windows.Controls;

namespace NekoCraft.Launcher.Controls;

/// <summary>Статичный атмосферный фон. Постоянные анимации убраны ради отзывчивости интерфейса.</summary>
public partial class ScenicBackground : UserControl
{
    public ScenicBackground() => InitializeComponent();

    /// <summary>Оставлено для совместимости: фон статичен и не зависит от уровня анимаций.</summary>
    public void RefreshMotion() { }

    public void Start() { }

    public void Stop() { }
}
