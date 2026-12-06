#if IL2CPPMELON
using S1NPC = Il2CppScheduleOne.NPCs.NPC;
#elif MONOMELON
using S1NPC = ScheduleOne.NPCs.NPC;
#endif

namespace S1API.Internal.Utils
{
    /// <summary>
    /// INTERNAL: Composes an NPC's display name.
    /// </summary>
    /// <remarks>
    /// Game 0.4.8 removed <c>NPC.FullName</c>, and with it <c>NPC.SaveFolderName</c> which returned it.
    /// The two component strings (<c>FirstName</c> / <c>LastName</c>) are still settable, so every caller
    /// that used either member now composes the same value here.
    /// </remarks>
    internal static class NpcNameCompat
    {
        internal static string Full(S1NPC? npc)
        {
            if (npc == null)
                return string.Empty;

            string first = npc.FirstName ?? string.Empty;
            string last = npc.LastName ?? string.Empty;
            return (first + " " + last).Trim();
        }

        internal static string SaveFolder(S1NPC? npc) => Full(npc);
    }
}
