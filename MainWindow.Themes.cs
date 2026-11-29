using System;
using System.IO;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;

namespace JarvisHUD;

public partial class MainWindow
{
    private enum HudTheme { System, Light, Dark, Violet }

    private static readonly string ThemePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.DoNotVerify),
        "jarvishud", "theme");

    private static readonly (string Key, string Dark, string Light, string Violet, string SystemDark)[] ThemeColors =
    [
        ("ButtonSurface", "#202D3B", "#E6ECF2", "#2B2544", "#28282B"),
        ("ButtonText", "#D0DCE6", "#243449", "#E1DCF2", "#E0E0E2"),
        ("ButtonBorder", "#354759", "#AABBC9", "#4E406D", "#39393D"),
        ("Accent", "#85EACB", "#156A56", "#BEA6FF", "#85EACB"),
        ("OnAccent", "#112720", "#FFFFFF", "#201435", "#112720"),
        ("HoverSurface", "#304455", "#D3DEE8", "#453361", "#39393D"),
        ("AccentHover", "#A3F5D9", "#0F5848", "#DAC8FF", "#A3F5D9"),
        ("AccentPressed", "#68D4B3", "#0B493B", "#A789F4", "#68D4B3"),
        ("ToolbarText", "#AABBCB", "#3C5267", "#C6B8DB", "#C7C7C8"),
        ("RecordingSurface", "#49333E", "#FCEBED", "#51364E", "#49333E"),
        ("RecordingBorder", "#805567", "#C98A9C", "#8F5E83", "#805567"),
        ("RecordingText", "#FFC4CE", "#8F234A", "#FFC8E9", "#FFC4CE"),
        ("FocusBorder", "#609C92", "#246D5F", "#AF8FE6", "#609C92"),
        ("ReplySurface", "#1B2532", "#FFFFFF", "#241D39", "#232326"),
        ("ControlBorder", "#394A5D", "#9CABBA", "#54466E", "#424246"),
        ("ListText", "#AFC5CB", "#334A55", "#C8BCD7", "#C7C7C8"),
        ("SelectedSurface", "#23413E", "#CFE8DD", "#392B53", "#36363A"),
        ("SelectedText", "#C4FFE9", "#164B3C", "#E7D9FF", "#F5F5F6"),
        ("ReplyBorder", "#2B3949", "#C9D5E1", "#3E3456", "#303033"),
        ("UserSurface", "#203A36", "#DDF0E8", "#392D57", "#303034"),
        ("UserBorder", "#33534D", "#A3CABB", "#574577", "#3E3E43"),
        ("WindowBorder", "#354555", "#AABBC9", "#4D3D67", "#363639"),
        ("WindowSurface", "#131C27", "#F2F6FA", "#171329", "#151517"),
        ("HeaderSurface", "#17202C", "#EAF0F6", "#1E1832", "#1D1D20"),
        ("HeaderBorder", "#293746", "#C9D5E1", "#382B51", "#2C2C2D"),
        ("TitleText", "#EDF5F9", "#172638", "#F3EBFF", "#F5F5F6"),
        ("StatusText", "#9AB0BE", "#40596B", "#B9AACD", "#B1B1B4"),
        ("AuthorText", "#9CB1C3", "#3B536A", "#BEB1D2", "#B8B8BC"),
        ("BodyText", "#EDF7F6", "#1D2B3A", "#F4ECFF", "#F1F1F3"),
        ("LinkText", "#8FE9CE", "#145F4C", "#D2B9FF", "#8FE9CE"),
        ("ProgressTrack", "#3A655F", "#8CB8A9", "#5D427D", "#4A4A50"),
        ("ProgressAccent", "#89F3D6", "#116B54", "#CFACFF", "#89F3D6"),
        ("WarningText", "#F4BA81", "#814315", "#F6B888", "#F4BA81"),
        ("TimerText", "#FFC56B", "#7B4703", "#FFD185", "#FFC56B"),
        ("ComposerSurface", "#101824", "#FFFFFF", "#151124", "#131315"),
        ("PlaceholderText", "#8EA2B5", "#465D73", "#AA9BC4", "#A6A6AB"),
        ("ChatBackdrop", "#9C090F12", "#7025303A", "#9C10091A", "#9C0B0B0C"),
        ("ChatMenuSurface", "#19292D", "#EDF5F4", "#251C3B", "#202023"),
        ("ChatMenuBorder", "#3A5759", "#A3BDBF", "#5F4882", "#38383D"),
        ("ErrorText", "#FBA8AA", "#9F2544", "#FFADCE", "#FBA8AA"),
        ("SecondaryText", "#B3C8CE", "#3A505E", "#CDBEE2", "#C7C7C8"),
        ("ModalBackdrop", "#B60A111A", "#8026313B", "#B6110A1E", "#B609090A"),
        ("ModalBorder", "#3C5264", "#A6B8C7", "#574476", "#424247"),
        ("HintText", "#AEC4D5", "#3A5268", "#CBBCE6", "#C7C7C8"),
        ("StatusNeutral", "#A2B5CB", "#63788D", "#BAB1D6", "#B8B8BC"),
        ("StatusInfo", "#81C3FF", "#19679D", "#A3BAFF", "#81C3FF"),
        ("StatusThinking", "#C0A9FF", "#6C44AA", "#C7A9FF", "#C0A9FF"),
        ("ModelIconSurface", "#202D3B", "#354759", "#32244B", "#28282B"),
    ];

    private HudTheme selectedTheme;
    private string stageBrush = "StatusNeutral";

    private void InitializeThemes()
    {
        var options = new ComboBoxItem[]
        {
            new() { Content = "Как в системе", Tag = HudTheme.System },
            new() { Content = "Светлая", Tag = HudTheme.Light },
            new() { Content = "Тёмная", Tag = HudTheme.Dark },
            new() { Content = "Фиолетовая", Tag = HudTheme.Violet }
        };
        try
        {
            if (File.Exists(ThemePath) &&
                Enum.TryParse(File.ReadAllText(ThemePath).Trim(), out HudTheme saved) && Enum.IsDefined(saved))
                selectedTheme = saved;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"Не удалось прочитать тему: {ex.Message}");
        }

        ThemePicker.ItemsSource = options;
        ThemePicker.SelectedIndex = (int)selectedTheme;
        ActualThemeVariantChanged += (_, _) => ApplyThemeColors();
        SetThemeVariant();
        ThemePicker.SelectionChanged += ThemeSelectionChanged;
    }

    private void ThemeSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (ThemePicker.SelectedItem is not ComboBoxItem { Tag: HudTheme theme })
            return;

        selectedTheme = theme;
        SetThemeVariant();
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ThemePath)!);
            File.WriteAllText(ThemePath, theme.ToString());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            SetStage(HudPhase.Error, "Не удалось сохранить тему.");
            Console.Error.WriteLine(ex.Message);
        }
    }

    private void SetThemeVariant()
    {
        RequestedThemeVariant = selectedTheme switch
        {
            HudTheme.Light => ThemeVariant.Light,
            HudTheme.Dark or HudTheme.Violet => ThemeVariant.Dark,
            _ => ThemeVariant.Default
        };
        ApplyThemeColors();
    }

    private void ApplyThemeColors()
    {
        bool light = ActualThemeVariant == ThemeVariant.Light;
        foreach (var entry in ThemeColors)
        {
            string color = selectedTheme switch
            {
                HudTheme.Violet => entry.Violet,
                HudTheme.System when !light => entry.SystemDark,
                _ => light ? entry.Light : entry.Dark
            };
            Resources[entry.Key] = new SolidColorBrush(Color.Parse(color));
        }
        ApplyStageColor();
    }

    private void ApplyStageColor() => StageDot.Fill = (IBrush)Resources[stageBrush]!;
}
