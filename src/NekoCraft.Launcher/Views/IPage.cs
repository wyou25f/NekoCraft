namespace NekoCraft.Launcher.Views;

/// <summary>Общий контракт страниц: при входе на вкладку можно обновить данные.</summary>
public interface IPage
{
    Task OnActivatedAsync();
}
