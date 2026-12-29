using Menlo.Ui.Layouts;

namespace Menlo.Api.Ui.Settings;

/// <summary>
/// The sections of the Settings page. Each is a page of its own under <c>/settings</c>; the first one opens when a
/// person chooses Settings.
/// </summary>
internal static class SettingsSections
{
    /// <summary>The address of the global variables.</summary>
    public const string GlobalVariables = "/settings/global-variables";

    /// <summary>Every section, in the order shown.</summary>
    public static IReadOnlyList<MnlSettingsSection> All { get; } = [new("Global variables", GlobalVariables)];
}
