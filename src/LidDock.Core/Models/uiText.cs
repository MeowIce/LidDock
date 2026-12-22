namespace LidDock.Core.Models;

public static class uiText
{
    private static volatile bool useVietnamese;
    public static event Action? languageChanged;

    public static bool vietnamese
    {
        get => useVietnamese;
        set
        {
            if (value == useVietnamese) return;
            useVietnamese = value;
            languageChanged?.Invoke();
        }
    }

    public static string pick(string english, string vietnamese) => useVietnamese ? vietnamese : english;
}
