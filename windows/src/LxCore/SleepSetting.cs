namespace Lx.Core;

/// <summary>
/// The system-wide <c>pmset disablesleep</c> flag, which keeps the Mac awake even with the lid
/// closed. Mac only: Windows keeps awake its own way (the app layer), so only the parsing is ported.
/// </summary>
public static class SleepSetting
{
    /// <summary>
    /// Whether <c>pmset -g</c> output says sleep is disabled. pmset lists <c>SleepDisabled</c> only
    /// while it is set, so a missing line means off.
    /// </summary>
    public static bool Disabled(string pmsetOutput)
    {
        foreach (var line in pmsetOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var words = SwiftText.Words(line);
            if (words.Count == 2 && words[0].Text == "SleepDisabled") return words[1].Text == "1";
        }
        return false;
    }
}
