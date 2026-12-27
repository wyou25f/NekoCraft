using Avalonia.Controls;
using Avalonia.Interactivity;
using NekoCraft.Launcher.Controls;
using NekoCraft.Launcher.Models;
using NekoCraft.Launcher.Services;

namespace NekoCraft.Launcher.Dialogs;

public partial class InstanceSettingsDialog : DialogWindow
{
    private sealed record MemoryOption(string Label, int? Value)
    {
        public override string ToString() => Label;
    }

    private sealed record JavaOption(string Label, string Detail, string? Path);

    private readonly AppServices _services;
    private readonly GameInstance _instance;
    private readonly List<MemoryOption> _memoryOptions = new();
    private readonly List<JavaOption> _javaOptions = new();
    private readonly List<Button> _iconButtons = new();
    private int _iconStyle;
    private bool _ready;
    private bool _presetChanging;

    public bool Result { get; private set; }

    public InstanceSettingsDialog() : this(App.Services, new GameInstance { Name = "Demo" }) { }

    public InstanceSettingsDialog(AppServices services, GameInstance instance)
    {
        _services = services;
        _instance = instance;
        InitializeComponent();
    }

    public static async Task<bool> ShowAsync(Window owner, AppServices services, GameInstance instance)
    {
        var dialog = new InstanceSettingsDialog(services, instance);
        await dialog.ShowDialog(owner);
        return dialog.Result;
    }

    private async void Window_Opened(object? sender, EventArgs e)
    {
        var inst = _instance;
        Title = "Настройки · " + inst.Name;
        VersionInfoText.Text = inst.FullVersionText + " · загрузчик задаётся при создании сборки";
        NameBox.Text = inst.Name;
        NoteBox.Text = inst.Note ?? string.Empty;

        _memoryOptions.Add(new MemoryOption("Как в лаунчере", null));
        foreach (var gb in new[] { 2, 3, 4, 6, 8, 12, 16 })
        {
            var mb = gb * 1024;
            if (mb <= Math.Max(HardwareInfo.MaxMemoryMb, 2048)) _memoryOptions.Add(new MemoryOption($"{gb} ГБ", mb));
        }
        MemoryCombo.ItemsSource = _memoryOptions;
        MemoryCombo.SelectedItem = _memoryOptions.FirstOrDefault(m => m.Value == inst.MemoryMb) ?? _memoryOptions[0];

        BuildJavaOptions();
        JavaCombo.ItemsSource = _javaOptions;
        JavaCombo.SelectedItem = _javaOptions.FirstOrDefault(j => string.Equals(j.Path, inst.JavaPath, StringComparison.OrdinalIgnoreCase)) ?? _javaOptions[0];
        JavaHint.Text = "«Автоматически» — лаунчер сам подберёт подходящую Java и скачает её при необходимости. Свой путь можно ввести вручную в поле ниже.";
        CustomJavaBox.Text = inst.JavaPath ?? string.Empty;
        CustomJavaBox.IsVisible = true;

        for (var i = 0; i < 5; i++)
        {
            var style = i;
            var button = new Button { Content = (i + 1).ToString(), Tag = style };
            button.Classes.Add("isw");
            button.Click += (_, _) => { _iconStyle = style; UpdateIconButtons(); };
            _iconButtons.Add(button);
            IconPanel.Children.Add(button);
        }
        _iconStyle = Math.Clamp(inst.IconStyle, 0, 4);
        UpdateIconButtons();

        UseGlobalJvmCheck.IsChecked = inst.UseGlobalJvm;
        JvmPresetCombo.ItemsSource = JvmPresets.All.Select(p => p.Name).ToList();
        var preset = JvmPresets.Find(inst.JvmPresetId ?? _services.Settings.Current.JvmPresetId);
        _presetChanging = true;
        JvmPresetCombo.SelectedItem = preset.Name;
        _presetChanging = false;
        JvmArgsBox.Text = inst.UseGlobalJvm
            ? _services.Settings.Current.JvmArgs
            : (inst.JvmArgsOverride ?? preset.Args);
        UpdateJvmUi();

        _ready = true;
        try
        {
            var runtimes = await _services.Java.DetectAsync();
            if (runtimes.Count != _javaOptions.Count - 1)
            {
                BuildJavaOptions();
                JavaCombo.ItemsSource = _javaOptions;
                JavaCombo.SelectedItem = _javaOptions.FirstOrDefault(j => string.Equals(j.Path, inst.JavaPath, StringComparison.OrdinalIgnoreCase)) ?? _javaOptions[0];
            }
        }
        catch { /* не критично */ }
    }

    private void BuildJavaOptions()
    {
        _javaOptions.Clear();
        _javaOptions.Add(new JavaOption("Автоматически", "Подберём подходящую версию", null));
        foreach (var rt in _services.Java.Runtimes)
            _javaOptions.Add(new JavaOption(rt.DisplayName, rt.ShortPath, rt.Path));
    }

    private void Java_Changed(object? sender, SelectionChangedEventArgs e)
    {
        if (!_ready) return;
        if (JavaCombo.SelectedItem is JavaOption { Path: not null } option)
            CustomJavaBox.Text = option.Path;
    }

    private void JvmMode_Click(object? sender, RoutedEventArgs e) => UpdateJvmUi();

    private void UpdateJvmUi()
    {
        var global = UseGlobalJvmCheck.IsChecked == true;
        JvmPanel.IsEnabled = !global;
        JvmPanel.Opacity = global ? 0.55 : 1;
        JvmHint.Text = global
            ? "Используются глобальные настройки из раздела «Настройки → Java и JVM»."
            : "Свои аргументы только для этой сборки. Выберите пресет или напишите собственные флаги.";
    }

    private void JvmPreset_Changed(object? sender, SelectionChangedEventArgs e)
    {
        if (!_ready || _presetChanging) return;
        if (JvmPresetCombo.SelectedIndex is var idx && idx >= 0 && idx < JvmPresets.All.Count)
            JvmArgsBox.Text = JvmPresets.All[idx].Args;
    }

    private void UpdateIconButtons()
    {
        foreach (var b in _iconButtons)
            b.Classes.Set("active", b.Tag is int i && i == _iconStyle);
    }

    private async void Save_Click(object? sender, RoutedEventArgs e)
    {
        var name = NameBox.Text?.Trim() ?? string.Empty;
        if (name.Length < 2)
        {
            ShowError("Название должно быть длиннее одного символа.");
            NameBox.Focus();
            return;
        }
        var inst = _instance;
        inst.Name = name;
        inst.Note = string.IsNullOrWhiteSpace(NoteBox.Text) ? null : NoteBox.Text.Trim();
        inst.MemoryMb = (MemoryCombo.SelectedItem as MemoryOption)?.Value;
        inst.IconStyle = _iconStyle;
        var selectedJava = (JavaCombo.SelectedItem as JavaOption)?.Path;
        var customJava = CustomJavaBox.Text?.Trim();
        inst.JavaPath = string.IsNullOrWhiteSpace(customJava) ? selectedJava : customJava;

        var global = UseGlobalJvmCheck.IsChecked == true;
        inst.UseGlobalJvm = global;
        if (global)
        {
            inst.JvmPresetId = null;
            inst.JvmArgsOverride = null;
        }
        else
        {
            var preset = JvmPresets.All[Math.Clamp(JvmPresetCombo.SelectedIndex, 0, JvmPresets.All.Count - 1)];
            var args = (JvmArgsBox.Text ?? string.Empty).Trim();
            inst.JvmPresetId = preset.Id;
            inst.JvmArgsOverride = string.Equals(args, preset.Args.Trim(), StringComparison.Ordinal) ? null : args;
        }

        try
        {
            await _services.Instances.UpdateAsync(inst);
            Result = true;
            _services.Ui.ShowToast("Сборка сохранена", inst.Name, ToastKind.Success);
            Close();
        }
        catch (Exception ex)
        {
            ShowError("Не удалось сохранить: " + ex.Message);
        }
    }

    private void OpenFolder_Click(object? sender, RoutedEventArgs e)
    {
        _services.Instances.EnsureFolders(_instance);
        UIService.OpenFolder(_instance.GameRoot);
    }

    private void Cancel_Click(object? sender, RoutedEventArgs e) => Close();

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorBox.IsVisible = true;
    }
}
