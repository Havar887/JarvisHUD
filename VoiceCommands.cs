using System.Text.RegularExpressions;

namespace JarvisHUD;

internal enum VoiceAction
{
    None,
    OpenApplication,
    CloseApplication,
    Hide,
    Exit,
    NewConversation
}

internal enum VoiceApplication
{
    None,
    YouTube,
    Browser,
    Telegram,
    Terminal,
    Settings,
    Music,
    Vesktop,
    Modrinth,
    Steam
}

internal readonly record struct VoiceCommand(VoiceAction Action, VoiceApplication Application = VoiceApplication.None);

internal static class VoiceCommands
{
    private static readonly Regex Whitespace = new(@"\s+");
    private static readonly Regex Address = new(
        @"^(?:(?:джарвис|пожалуйста)(?:, *| +))+|(?:(?:, *| +)(?:джарвис|пожалуйста))+$");
    private static readonly Regex PoliteAside = new(@", *пожалуйста, *");

    public static string Normalize(string text)
    {
        string normalized = Whitespace.Replace(text.Trim(), " ")
            .TrimEnd('.', '!', '?', '…').TrimEnd().ToLowerInvariant().Replace('ё', 'е');
        return Address.Replace(PoliteAside.Replace(normalized, " "), "").Trim();
    }

    public static VoiceCommand Parse(string text)
    {
        if (text.Contains('?'))
            return default;

        string normalized = Normalize(text);
        switch (normalized)
        {
            case "полный выход" or "уничтожить процесс" or "выйди полностью":
                return new(VoiceAction.Exit);
            case "выход" or "отключись" or "спрячься":
                return new(VoiceAction.Hide);
            case "новый разговор" or "начни новый разговор":
                return new(VoiceAction.NewConversation);
        }

        int separator = normalized.IndexOf(' ');
        if (separator < 0)
            return default;

        VoiceAction action = normalized[..separator] switch
        {
            "открой" or "открыть" or "запусти" or "включи" => VoiceAction.OpenApplication,
            "закрой" or "закрыть" or "выключи" or "заверши" or "убей" => VoiceAction.CloseApplication,
            _ => VoiceAction.None
        };
        if (action == VoiceAction.None)
            return default;

        VoiceApplication application = normalized[(separator + 1)..] switch
        {
            "ютуб" or "youtube" => VoiceApplication.YouTube,
            "браузер" or "интернет" or "zen" or "зен" => VoiceApplication.Browser,
            "телеграм" or "телеграмм" or "telegram" => VoiceApplication.Telegram,
            "консоль" or "терминал" or "kitty" => VoiceApplication.Terminal,
            "настройки" => VoiceApplication.Settings,
            "яндекс" or "яндекс музыку" or "яндекс музыка" or "музыку" or "музыка" => VoiceApplication.Music,
            "дискорд" or "discord" or "весктоп" or "vesktop" => VoiceApplication.Vesktop,
            "модринс" or "модринт" or "майнкрафт" or "modrinth" => VoiceApplication.Modrinth,
            "стим" or "steam" or "клиент стим" or "клиент steam" when action == VoiceAction.OpenApplication =>
                VoiceApplication.Steam,
            _ => VoiceApplication.None
        };

        return application == VoiceApplication.None ? default : new(action, application);
    }
}
