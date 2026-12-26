using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using NekoCraft.Launcher.Models;
using NekoCraft.Launcher.Services;

namespace NekoCraft.Launcher.Dialogs;

public partial class InstanceSettingsDialog : Controls.DialogBase
{
    private readonly AppServices _services;
    private readonly GameInstance _instance;
    private bool _loading = true;
    private bool _argsSetting;
    private bool _busy;
    private bool _javaLoaded;
    private int _iconStyle;
    private int _javaCount;

    public InstanceSettingsDialog(AppServices services, GameInstance instance)
    {
        _services = services;
        _instance = instance;
        InitializeComponent();

        HeaderInitials.Text = instance.Initials;
        HeaderVersionText.Text = instance.FullVersionText;
        SetIcon(instance.IconStyleIndex);

        NameBox.Text = instance.Name;
        NoteBox.Text = instance.Note ?? string.Empty;
        VersionText.Text = instance.MinecraftVersion;
        LoaderText.Text = instance.LoaderText;

        MemorySlider.Minimum = HardwareInfo.MinMemoryMb;
        MemorySlider.Maximum = HardwareInfo.MaxMemoryMb;
        MemorySlider.Value = Math.Clamp(
            instance.MemoryMb ?? services.Settings.Current.MemoryMb,
            HardwareInfo.MinMemoryMb,
            HardwareInfo.MaxMemoryMb);
        MemoryOverrideCheck.IsChecked = instance.MemoryMb is not null;
        MemorySlider.IsEnabled = instance.MemoryMb is not null;
        UpdateMemoryText();

        var settings = services.Settings.Current;
        var preset = JvmPresets.Find(instance.UseGlobalJvm
            ? settings.JvmPresetId
            : instance.JvmPresetId ?? settings.JvmPresetId);
        PresetCombo.ItemsSource = JvmPresets.All;
        PresetCombo.SelectedItem = preset;
        ArgsBox.Text = instance.UseGlobalJvm ? settings.JvmArgs : instance.JvmArgsOverride ?? settings.JvmArgs;
        JvmOverrideCheck.IsChecked = !instance.UseGlobalJvm;
        PresetCombo.IsEnabled = !instance.UseGlobalJvm;
        ArgsBox.IsEnabled = !instance.UseGlobalJvm;
        JvmGlobalHint.Visibility = instance.UseGlobalJvm ? Visibility.Visible : Visibility.Collapsed;
        PresetDescriptionText.Text = preset.Description;

        _loading = false;
        Loaded += OnLoaded;
        UpdateSaveState();
    }

    public override bool CloseOnScrimClick => false;

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_javaLoaded) return;
        _javaLoaded = true;
        JavaHintText.Text = "Ищем установленные версии Java…";
        try
        {
            var runtimes = await _services.Java.DetectAsync();
            if (IsFinished) return;
            _javaCount = runtimes.Count;
            var choices = new List<JavaChoice>
            {
                new("Автоматически", "Подходящая Java выбирается по версии игры", null)
            };
            choices.AddRange(runtimes.Select(r => new JavaChoice(r.DisplayName, r.ShortPath, r.Path)));

            var explicitPath = JavaService.NormalizeJavaPath(_instance.JavaPath);
            if (!string.IsNullOrWhiteSpace(explicitPath) &&
                !choices.Any(c => string.Equals(c.Path, explicitPath, StringComparison.OrdinalIgnoreCase)))
            {
                choices.Add(new JavaChoice("Своя Java", explicitPath, explicitPath));
            }

            _loading = true;
            JavaCombo.ItemsSource = choices;
            JavaCombo.SelectedItem = choices.FirstOrDefault(c =>
                string.Equals(c.Path, explicitPath, StringComparison.OrdinalIgnoreCase)) ?? choices[0];
            _loading = false;
            UpdateJavaHint();
        }
        catch (Exception ex)
        {
            JavaHintText.Text = "Не удалось проверить Java: " + Fmt.WithoutCodes(ex.Message);
        }
    }

    private void SetIcon(int index)
    {
        _iconStyle = Math.Clamp(index, 0, 4);
        var buttons = new[] { Icon0, Icon1, Icon2, Icon3, Icon4 };
        if (_iconStyle < buttons.Length) buttons[_iconStyle].IsChecked = true;
        HeaderIcon.Background = (Brush)FindResource("InstanceGradient" + _iconStyle);
    }

    private void Icon_Checked(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        if (sender is RadioButton { Tag: string tag } && int.TryParse(tag, out var index))
        {
            _iconStyle = Math.Clamp(index, 0, 4);
            HeaderIcon.Background = (Brush)FindResource("InstanceGradient" + _iconStyle);
        }
    }

    private void NameBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        ErrorText.Visibility = Visibility.Collapsed;
        var name = NameBox.Text.Trim();
        HeaderInitials.Text = name.Length >= 2 ? name[..2].ToUpperInvariant() : name.ToUpperInvariant();
        if (string.IsNullOrEmpty(HeaderInitials.Text)) HeaderInitials.Text = "MC";
        UpdateSaveState();
    }

    private void MemoryOverride_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        MemorySlider.IsEnabled = MemoryOverrideCheck.IsChecked == true;
        UpdateSaveState();
    }

    private void MemorySlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        UpdateMemoryText();
        UpdateSaveState();
    }

    private void UpdateMemoryText()
    {
        if (MemoryValueText is null) return;
        MemoryValueText.Text = $"{MemorySlider.Value / 1024d:0.#} ГБ";
    }

    private void JvmOverride_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var enabled = JvmOverrideCheck.IsChecked == true;
        PresetCombo.IsEnabled = enabled;
        ArgsBox.IsEnabled = enabled;
        JvmGlobalHint.Visibility = enabled ? Visibility.Collapsed : Visibility.Visible;

        if (enabled)
        {
            if (string.IsNullOrWhiteSpace(ArgsBox.Text)) ArgsBox.Text = _services.Settings.Current.JvmArgs;
            if (PresetCombo.SelectedItem is null)
                PresetCombo.SelectedItem = JvmPresets.Find(_services.Settings.Current.JvmPresetId);
        }
        else
        {
            var preset = JvmPresets.Find(_services.Settings.Current.JvmPresetId);
            _argsSetting = true;
            PresetCombo.SelectedItem = preset;
            ArgsBox.Text = _services.Settings.Current.JvmArgs;
            _argsSetting = false;
            PresetDescriptionText.Text = preset.Description;
        }
        UpdateSaveState();
    }

    private void PresetCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || _argsSetting) return;
        if (PresetCombo.SelectedItem is not JvmPreset preset) return;
        PresetDescriptionText.Text = preset.Description;
        if (preset.Id != JvmPresets.Custom.Id)
        {
            _argsSetting = true;
            ArgsBox.Text = preset.Args;
            _argsSetting = false;
        }
        UpdateSaveState();
    }

    private void ArgsBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_loading || _argsSetting) return;
        if (PresetCombo.SelectedItem is JvmPreset preset && preset.Id != JvmPresets.Custom.Id &&
            !string.Equals(preset.Args, ArgsBox.Text, StringComparison.Ordinal))
        {
            _argsSetting = true;
            PresetCombo.SelectedItem = JvmPresets.Custom;
            _argsSetting = false;
        }
        PresetDescriptionText.Text = JvmPresets.Custom.Description;
        UpdateSaveState();
    }

    private void JavaCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        UpdateJavaHint();
        UpdateSaveState();
    }

    private void UpdateJavaHint()
    {
        if (JavaCombo.SelectedItem is not JavaChoice choice)
        {
            JavaHintText.Text = "Java подберётся автоматически под версию игры.";
            return;
        }
        if (choice.Path is null)
        {
            JavaHintText.Text = _javaCount == 0
                ? "Java не найдена — установите её в разделе «Настройки»."
                : "Лаунчер выберет подходящую Java автоматически.";
        }
        else
        {
            JavaHintText.Text = choice.Path;
        }
    }

    private void UpdateSaveState()
    {
        if (SaveButton is null) return;
        SaveButton.IsEnabled = !_busy && NameBox.Text.Trim().Length >= 2;
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        var name = NameBox.Text.Trim();
        if (name.Length < 2)
        {
            ShowError("Название должно содержать хотя бы 2 символа.");
            return;
        }

        _busy = true;
        SaveButton.IsEnabled = false;
        SaveButtonText.Text = "Сохраняем…";
        try
        {
            _instance.Name = name;
            _instance.Note = string.IsNullOrWhiteSpace(NoteBox.Text) ? null : NoteBox.Text.Trim();
            _instance.IconStyle = _iconStyle;
            _instance.MemoryMb = MemoryOverrideCheck.IsChecked == true ? (int)MemorySlider.Value : null;
            _instance.JavaPath = (JavaCombo.SelectedItem as JavaChoice)?.Path;
            _instance.UseGlobalJvm = JvmOverrideCheck.IsChecked != true;
            if (_instance.UseGlobalJvm)
            {
                _instance.JvmPresetId = null;
                _instance.JvmArgsOverride = null;
            }
            else
            {
                _instance.JvmPresetId = (PresetCombo.SelectedItem as JvmPreset)?.Id;
                _instance.JvmArgsOverride = ArgsBox.Text;
            }

            await _services.Instances.UpdateAsync(_instance);
            Finish(true);
        }
        catch (Exception ex)
        {
            _busy = false;
            SaveButton.IsEnabled = true;
            SaveButtonText.Text = "Сохранить";
            ShowError("Не удалось сохранить настройки: " + Fmt.WithoutCodes(ex.Message));
        }
    }

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorText.Visibility = Visibility.Visible;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => Finish(false);

    private void Close_Click(object sender, RoutedEventArgs e) => Finish(false);

    private sealed record JavaChoice(string Label, string Detail, string? Path);
}
