using System.Windows.Controls;

namespace NekoCraft.Launcher.Controls;

public class DialogBase : UserControl
{
    private int _finished;

    public event EventHandler<bool>? Completed;

    public virtual bool CloseOnScrimClick => false;

    public bool IsFinished => Volatile.Read(ref _finished) != 0;

    protected void Finish(bool result)
    {
        if (Interlocked.Exchange(ref _finished, 1) != 0) return;
        Completed?.Invoke(this, result);
    }

    public void Cancel() => Finish(false);
}
