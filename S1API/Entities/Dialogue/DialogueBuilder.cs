using System;
using System.Collections.Generic;

namespace S1API.Entities.Dialogue
{
    /// <summary>
    /// Builder for composing an NPC-specific set of keyed dialogue lines without requiring asset bundles.
    /// Public surface only accepts strings and arrays; no game types exposed.
    /// </summary>
    /// <remarks>
    /// Game 0.4.8 deleted <c>ScheduleOne.Dialogue.DialogueDatabase</c> and with it the
    /// Module -&gt; Entry -&gt; DialogueChain model this builder used to populate. Dialogue lines now live in
    /// Unity Localization string tables, which resolve by a flat key with no module scoping, and a
    /// multi-line "chain" is expressed as variant keys (<c>key</c>, <c>key_1</c>, <c>key_2</c>, ...)
    /// produced by <c>DialogueTableValidator.MakeVariantKey</c>.
    /// <para>
    /// The builder therefore now collects plain string data. <see cref="Entities.NPCDialogue.BuildAndSetDatabase"/>
    /// writes it into the NPC's own custom dialogue table. The module name is retained for source
    /// compatibility and diagnostics only; it no longer participates in key resolution.
    /// </para>
    /// </remarks>
    public sealed class DialogueDatabaseBuilder
    {
        private readonly List<(string key, string[] lines)> _genericEntries = new List<(string, string[])>();
        private readonly Dictionary<string, List<(string key, string[] lines)>> _modules = new Dictionary<string, List<(string, string[])>>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Adds a generic entry (available under the Generic module).
        /// </summary>
        public DialogueDatabaseBuilder WithGeneric(string key, params string[] lines)
        {
            if (!string.IsNullOrEmpty(key) && lines != null)
                _genericEntries.Add((key, lines));
            return this;
        }

        /// <summary>
        /// Adds an entry to a named module (e.g., "Reactions", "SmallTalk").
        /// </summary>
        public DialogueDatabaseBuilder WithModuleEntry(string moduleName, string key, params string[] lines)
        {
            if (string.IsNullOrEmpty(moduleName) || string.IsNullOrEmpty(key) || lines == null)
                return this;
            if (!_modules.TryGetValue(moduleName, out var list))
            {
                list = new List<(string, string[])>();
                _modules[moduleName] = list;
            }
            list.Add((key, lines));
            return this;
        }

        /// <summary>
        /// INTERNAL: Produces the flat list of dialogue entries to write into a dialogue table.
        /// </summary>
        internal BuildResult BuildInternal()
        {
            var entries = new List<EntrySpec>();

            foreach (var (key, lines) in _genericEntries)
                entries.Add(new EntrySpec("Generic", key, lines));

            foreach (var kvp in _modules)
            {
                foreach (var (key, lines) in kvp.Value)
                    entries.Add(new EntrySpec(kvp.Key, key, lines));
            }

            return new BuildResult(entries);
        }

        /// <summary>
        /// INTERNAL: Result wrapper.
        /// </summary>
        internal sealed class BuildResult
        {
            internal readonly List<EntrySpec> Entries;

            internal BuildResult(List<EntrySpec> entries)
            {
                Entries = entries;
            }
        }

        /// <summary>
        /// INTERNAL: One keyed dialogue entry. <c>ModuleName</c> is diagnostic only - the game resolves
        /// dialogue by flat key since 0.4.8.
        /// </summary>
        internal sealed class EntrySpec
        {
            internal readonly string ModuleName;
            internal readonly string Key;
            internal readonly string[] Lines;

            internal EntrySpec(string moduleName, string key, string[] lines)
            {
                ModuleName = moduleName;
                Key = key;
                Lines = lines;
            }
        }
    }
}
