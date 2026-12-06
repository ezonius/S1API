#if IL2CPPMELON
using S1Localizable = Il2CppScheduleOne.Core.Localization.LocalizableString;
#elif MONOMELON
using S1Localizable = ScheduleOne.Core.Localization.LocalizableString;
#endif

namespace S1API.Internal.Utils
{
    /// <summary>
    /// INTERNAL: Helpers for writing plain text into the game's localization wrappers.
    /// </summary>
    /// <remarks>
    /// Game 0.4.8 replaced several settable display strings (shop description, stash location
    /// description, unlock hints) with <c>LocalizableString</c>, which has a <c>LocalizedString</c>
    /// mode and a non-localized literal mode. Mods supply literals, so every write goes through
    /// <c>SetNonLocalizedString</c>; the localized mode cannot be populated at runtime because a
    /// <c>StringTable</c> cannot be created or registered.
    /// </remarks>
    internal static class LocalizationCompat
    {
        internal static S1Localizable Set(S1Localizable? target, string? value)
        {
            target ??= new S1Localizable();
            target.SetNonLocalizedString(value ?? string.Empty);
            return target;
        }
    }
}
