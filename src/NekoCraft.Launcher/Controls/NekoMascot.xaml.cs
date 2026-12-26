using System.Windows.Controls;

namespace NekoCraft.Launcher.Controls;

public partial class NekoMascot : UserControl
{
    public NekoMascot() => InitializeComponent();

    /// <summary>Котик остаётся статичным: бесконечные анимации нагружали отрисовку всего окна.</summary>
    public void StartAmbient() { }

    public void StopAmbient() { }
}
