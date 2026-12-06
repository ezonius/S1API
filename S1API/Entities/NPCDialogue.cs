#if (IL2CPPMELON)
using Il2CppInterop.Runtime;
using S1Dialogue = Il2CppScheduleOne.Dialogue;
using S1NPCFramework = Il2CppScheduleOne.NPCs.Framework;
using NativeAction = Il2CppSystem.Action;
#elif MONOMELON
using S1Dialogue = ScheduleOne.Dialogue;
using S1NPCFramework = ScheduleOne.NPCs.Framework;
using NativeAction = System.Action;
#endif

using System;
using System.Collections.Generic;
using System.Reflection;
using Object = UnityEngine.Object;
using S1API.Entities.Dialogue;
using S1API.Internal.Abstraction;
using S1API.Internal.Entities;
using S1API.Internal.Utils;
using S1API.Logging;

namespace S1API.Entities
{
    /// <summary>
    /// Modder-facing dialogue wrapper for an NPC. Provides helpers to create interactive conversations with branching dialogue trees,
    /// choice-based interactions, and dynamic responses. Use <see cref="BuildAndRegisterContainer"/> to define custom conversations.
    /// </summary>
    /// <remarks>
    /// Dialogue configuration is done in <see cref="NPC.OnCreated"/>. Use <see cref="BuildAndSetDatabase"/> for dialogue entries and <see cref="BuildAndRegisterContainer"/> for conversation flows.
    /// Subscribe to choice, node, and completion events for dynamic dialogue behavior.
    /// </remarks>
    public sealed class NPCDialogue
    {
        /// <summary>
        /// INTERNAL: Reference to the NPC on API side.
        /// </summary>
        internal readonly NPC NPC;

        internal NPCDialogue(NPC npc)
        {
            NPC = npc;
        }

        /// <summary>
        /// Whether a dialogue is currently in progress for this NPC.
        /// </summary>
        public bool IsDialogueInProgress => Handler != null && Handler.IsDialogueInProgress;

        /// <summary>
        /// Register a callback to run when a choice with the given label is selected.
        /// Label must match the DialogueChoiceData.ChoiceLabel in your container.
        /// </summary>
        public NPCDialogue OnChoiceSelected(string choiceLabel, Action callback)
        {
            if (string.IsNullOrEmpty(choiceLabel) || callback == null)
                return this;
            EnsureHandler();
            EnsureEventHooks();
            _choiceCallbacks.Add(choiceLabel, callback);
            return this;
        }

        /// <summary>
        /// Register a callback to run when a dialogue node with the given label is displayed.
        /// </summary>
        public NPCDialogue OnNodeDisplayed(string nodeLabel, Action callback)
        {
            if (string.IsNullOrEmpty(nodeLabel) || callback == null)
                return this;
            EnsureHandler();
            EnsureEventHooks();
            _nodeCallbacks.Add(nodeLabel, callback);
            return this;
        }

        /// <summary>
        /// Register a callback to run when a conversation starts with this NPC.
        /// This fires before the dialogue is displayed, allowing you to prepare or rebuild dialogue containers.
        /// </summary>
        public NPCDialogue OnConversationStart(Action callback)
        {
            if (callback == null)
                return this;
            EnsureHandler();
            EnsureEventHooks();
            _conversationStartCallbacks.Add(callback);
            return this;
        }

        /// <summary>
        /// Register a callback to run when any dialogue interaction handled by this NPC ends.
        /// </summary>
        /// <remarks>
        /// The callback is handler-wide and does not identify the ending container. It runs when the native
        /// handler ends an interaction, including explicit calls to <see cref="End"/>. Register it against
        /// the active NPC handler; it does not persist through destruction and recreation of the handler.
        /// </remarks>
        /// <param name="callback">The callback to invoke when the dialogue handler ends an interaction.</param>
        /// <returns>This dialogue wrapper.</returns>
        public NPCDialogue OnDialogueEnded(Action callback)
        {
            if (callback == null)
                return this;
            EnsureHandler();
            EnsureEventHooks();
            _dialogueEndedCallbacks.Add(callback);
            return this;
        }

        /// <summary>
        /// Removes all registered dialogue callbacks for this NPC.
        /// </summary>
        public void ClearCallbacks()
        {
            _choiceCallbacks.Clear();
            _nodeCallbacks.Clear();
            _conversationStartCallbacks.Clear();
            _dialogueEndedCallbacks.Clear();
            RemoveEventHooks();
        }

        /// <summary>
        /// Enables or disables a controller-level dialogue choice by its destination container name.
        /// </summary>
        /// <remarks>
        /// This changes only the live <c>DialogueController</c> choice state. It does not modify node choices,
        /// save data, or network state. The name is matched case-insensitively against the choice's destination
        /// container, and the method returns <see langword="false"/> when that controller choice is unavailable.
        /// </remarks>
        /// <param name="dialogueContainerName">The name of the dialogue container opened by the choice.</param>
        /// <param name="enabled">Whether the choice should be enabled.</param>
        /// <returns><see langword="true"/> when a matching controller choice was updated; otherwise <see langword="false"/>.</returns>
        public bool SetChoiceEnabled(string dialogueContainerName, bool enabled)
        {
            if (string.IsNullOrEmpty(dialogueContainerName))
                return false;

            var controller = Handler?.GetComponent<S1Dialogue.DialogueController>();
            var choices = controller?.Choices;
            if (choices == null)
                return false;

            for (int i = 0; i < choices.Count; i++)
            {
                var choice = choices[i];
                if (choice == null || choice.Conversation == null)
                    continue;

                if (!NPCDialoguePolicy.MatchesChoiceContainer(choice.Conversation.name, dialogueContainerName))
                    continue;

                choice.Enabled = enabled;
                return true;
            }

            return false;
        }

        /// <summary>
        /// Starts a dialogue by container name present on the NPC's handler.
        /// </summary>
        public void Start(string containerName, bool enableBehaviour = true, string entryNodeLabel = "ENTRY")
        {
            if (string.IsNullOrEmpty(containerName))
                return;
            EnsureHandler();
            StartDialogueCompat(containerName, enableBehaviour, entryNodeLabel);
        }

        /// <summary>
        /// Ends any active dialogue.
        /// </summary>
        public void End()
        {
            Handler?.EndDialogue();
        }

        /// <summary>
        /// Keeps this NPC's dialogue from advancing or ending on continue while <paramref name="hold"/> returns true.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Applies to the player's continue key and to
        /// <see cref="global::S1API.Dialogues.DialogueFlow.TryContinue"/> at the continue prompt; skipping the text
        /// rollout still works, and so do choices. The continue prompt stays while held, and the first press after
        /// <paramref name="hold"/> returns false advances the dialogue.
        /// </para>
        /// <para>
        /// The hold applies only to conversations with this NPC, and only on this client: the dialogue canvas is local
        /// UI and holds are not synchronized. Several holds may be active at once; any one returning true holds the
        /// dialogue. A hold that throws is logged once and removed. Holds are removed when a save loads or the game
        /// exits to the menu; dispose the result to remove the hold earlier.
        /// </para>
        /// </remarks>
        /// <param name="hold">Asked on every continue press at this NPC's continue prompt; return true to hold.</param>
        /// <returns>A handle that removes the hold when disposed. Disposing it more than once has no effect.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="hold"/> is null.</exception>
        public IDisposable HoldContinue(Func<bool> hold)
        {
            if (hold == null)
                throw new ArgumentNullException(nameof(hold));
            return global::S1API.Internal.Dialogues.DialogueHolds.Add(this, NPC?.ID ?? "an NPC", hold);
        }

        /// <summary>
        /// Shows worldspace dialogue text at the NPC for a duration.
        /// </summary>
        public void ShowWorldText(string text, float durationSeconds)
        {
            if (string.IsNullOrEmpty(text))
                return;
            EnsureHandler();
            Handler?.ShowWorldspaceDialogue(text, durationSeconds);
        }

        /// <summary>
        /// Plays a reaction by key. If duration is -1 the underlying system decides duration.
        /// </summary>
        public void PlayReaction(string key, float durationSeconds = -1f, bool network = false)
        {
            if (string.IsNullOrEmpty(key))
            {
                Handler?.HideWorldspaceDialogue();
                return;
            }
            EnsureHandler();
            // Game 0.4.8 removed DialogueHandler.PlayReaction; there is no direct replacement for a
            // keyed reaction line, so this stays a documented no-op rather than guessing a subtitle path.
            WarnOnce("PlayReaction is unavailable on game 0.4.8; reaction lines are not shown.");
        }

        /// <summary>
        /// Overrides the shown dialogue text (e.g., for temporary notifications).
        /// You generally won't want to use this
        /// </summary>
        public void OverrideText(string text)
        {
            EnsureHandler();
            // Game 0.4.8 removed DialogueHandler.OverrideShownDialogue.
            WarnOnce("OverrideText is unavailable on game 0.4.8; the override text is not shown.");
        }

        /// <summary>
        /// Stops any active override and resumes normal dialogue display.
        /// </summary>
        public void StopOverride()
        {
            // Game 0.4.8 removed DialogueHandler.StopOverride; the controller still exposes the
            // override container teardown that StopOverride used to perform.
            Handler?.GetComponent<S1Dialogue.DialogueController>().ClearOverrideContainer();
        }

        /// <summary>
        /// INTERNAL: Returns the DialogueHandler instance, if present.
        /// </summary>
        internal S1Dialogue.DialogueHandler? Handler
        {
            get
            {
                var handler = FindHandler();
                if (handler != null && HasCallbacks)
                    EnsureEventHooks(handler);
                return handler;
            }
        }

        /// <summary>
        /// INTERNAL: Ensures there is a DialogueHandler component attached.
        /// </summary>
        internal void EnsureHandler()
        {
            if (Handler == null)
                NPC.gameObject.AddComponent<S1Dialogue.DialogueHandler>();
        }

        private void EnsureEventHooks()
        {
            EnsureEventHooks(FindHandler());
        }

        private void EnsureEventHooks(S1Dialogue.DialogueHandler? handler)
        {
            if (handler == null)
                return;

            if (_hookedHandler == handler)
                return;

            RemoveEventHooks();

            NativeAction? dialogueEndedDispatcher = CreateDialogueEndedDispatcher();
            if (dialogueEndedDispatcher == null)
                return;

            _hookedHandler = handler;
            _nativeDialogueEndedDispatcher = dialogueEndedDispatcher;

            // Handler events are invoked from DialogueHandler.ChoiceCallback and DialogueCallback
            try
            {
                global::S1API.Utils.EventHelper.AddListener(Internal_OnChoice, handler.onDialogueChoiceChosen);
                global::S1API.Utils.EventHelper.AddListener(Internal_OnNode, handler.onDialogueNodeDisplayed);
                global::S1API.Utils.EventHelper.AddListener(Internal_OnConversationStart, handler.onConversationStart);
                handler.OnDialogueEnd += dialogueEndedDispatcher;
            }
            catch
            {
                RemoveEventHooks();
            }
        }

        private S1Dialogue.DialogueHandler? FindHandler() =>
            NPC.gameObject.GetComponentInChildren<S1Dialogue.DialogueHandler>(true);

        private bool HasCallbacks =>
            _choiceCallbacks.HasCallbacks
            || _nodeCallbacks.HasCallbacks
            || _conversationStartCallbacks.HasCallbacks
            || _dialogueEndedCallbacks.HasCallbacks;

        private static readonly Log Logger = new Log("NPCDialogue");

        private static readonly System.Collections.Generic.HashSet<string> WarnedOnce =
            new System.Collections.Generic.HashSet<string>();

        private static void WarnOnce(string message)
        {
            if (WarnedOnce.Add(message))
                Logger.Warning(message);
        }

        /// <summary>
        /// Builds keyed dialogue lines at runtime and writes them into this NPC's own dialogue table.
        /// Does not require asset bundles.
        /// </summary>
        /// <remarks>
        /// Game 0.4.8 deleted <c>DialogueDatabase</c>, <c>DialogueModule</c>, <c>Entry</c> and
        /// <c>DialogueChain</c>. Lines now live in a Unity Localization <c>StringTable</c> reached through
        /// <c>NPCData.Dialogue.CustomCommonDialogueTable</c>, keyed flat and with alternative lines expressed
        /// as variant keys (<c>key</c>, <c>key_1</c>, ...) via <c>DialogueTableValidator.MakeVariantKey</c>.
        /// <para>
        /// A <c>StringTable</c> cannot be created or registered at runtime - <c>TableCollectionName</c> is
        /// read-only and <c>LocalizedDatabase</c> exposes no registration hook - so lines can only be written
        /// into a table the NPC already references. When this NPC has no <c>CustomCommonDialogueTable</c> the
        /// call logs a warning and does nothing, rather than mutating a table shared with vanilla NPCs.
        /// The module name in <see cref="DialogueDatabaseBuilder.WithModuleEntry"/> is diagnostic only; the
        /// game resolves dialogue by flat key since 0.4.8.
        /// </para>
        /// </remarks>
        public void BuildAndSetDatabase(Action<DialogueDatabaseBuilder> configure)
        {
            if (configure == null)
                return;

            var builder = new DialogueDatabaseBuilder();
            configure(builder);
            var built = builder.BuildInternal();
            if (built.Entries.Count == 0)
                return;

            EnsureHandler();
            if (Handler == null)
                return;

            UnityEngine.Localization.Tables.StringTable? table = ResolveCustomDialogueTable(out string? reason);
            if (table == null)
            {
                Logger.Warning(
                    $"BuildAndSetDatabase skipped for '{NPC.ID}': {reason}. Under game 0.4.8 custom "
                    + "dialogue lines can only be written into a LocalizedStringTable the NPC already "
                    + "references; set NPCData.Dialogue.CustomCommonDialogueTable (with CommonDialogueMode = "
                    + "Custom) to enable this.");
                return;
            }

            int written = 0;
            for (int i = 0; i < built.Entries.Count; i++)
            {
                var entry = built.Entries[i];
                if (string.IsNullOrEmpty(entry.Key) || entry.Lines == null)
                    continue;

                for (int lineIndex = 0; lineIndex < entry.Lines.Length; lineIndex++)
                {
                    string lineKey = lineIndex == 0
                        ? entry.Key
                        : S1Dialogue.DialogueTableValidator.MakeVariantKey(entry.Key, lineIndex);
                    table.AddEntry(lineKey, entry.Lines[lineIndex] ?? string.Empty);
                    written++;
                }
            }

            Logger.Debug($"BuildAndSetDatabase wrote {written} line(s) for '{NPC.ID}'.");
        }

        /// <summary>
        /// INTERNAL: Resolves the <c>StringTable</c> that custom keyed lines are written into.
        /// </summary>
        private UnityEngine.Localization.Tables.StringTable? ResolveCustomDialogueTable(out string? reason)
        {
            reason = null;

            try
            {
                S1NPCFramework.BaseNPCDataObject? dataObject = NPCDataAccess.GetDataObject(NPC.S1NPC);
                S1NPCFramework.NPCData? data = dataObject?.GetRuntimeData();
                S1NPCFramework.Dialogue? dialogue = data?.Dialogue;
                if (dialogue == null)
                {
                    reason = "the NPC has no framework dialogue data";
                    return null;
                }

                var localizedTable = dialogue.CustomCommonDialogueTable;
                if (localizedTable == null)
                {
                    reason =
                        $"CommonDialogueMode is {dialogue.CommonDialogueMode} and "
                        + "CustomCommonDialogueTable is null";
                    return null;
                }

                if (dialogue.CommonDialogueMode != S1NPCFramework.Dialogue.ECommonDialogueMode.Custom)
                    dialogue.CommonDialogueMode = S1NPCFramework.Dialogue.ECommonDialogueMode.Custom;

                var table = localizedTable.GetTable();
                if (table == null)
                {
                    reason = "the custom dialogue table has no loaded StringTable for the active locale";
                    return null;
                }

                // Add the table to the handler's live lookup so the lines resolve without a re-init.
                try { Handler?._runtimeDialogueCollection?.AddTable(localizedTable); } catch { }

                return table;
            }
            catch (Exception ex)
            {
                reason = ex.Message;
                return null;
            }
        }

        /// <summary>
        /// Builds a DialogueContainer with choice-based flow and registers it by name.
        /// Use this to define custom conversations for this NPC entirely from code.
        /// 
        /// If a custom NPC, you must also call <see cref="BuildAndSetDatabase(Action{DialogueDatabaseBuilder})">BuildAndSetDatabase</see>
        /// for this to work
        /// </summary>
        public void BuildAndRegisterContainer(string containerName, Action<DialogueContainerBuilder> configure)
        {
            if (string.IsNullOrEmpty(containerName) || configure == null)
                return;
            EnsureHandler();
            if (Handler == null)
                return;

            var contBuilder = new DialogueContainerBuilder();
            configure(contBuilder);
            var container = contBuilder.Build(containerName);

#if MONOMELON
            var list = dialogueContainersField?.GetValue(Handler) as List<S1Dialogue.Conversation>;
#else
            var list = Handler.dialogueContainers;
#endif
            if (list != null)
            {
                int idx = -1;
                for (int i = 0; i < list.Count; i++)
                {
                    var item = list[i];
                    if (item != null && item.name == containerName)
                    {
                        idx = i;
                        break;
                    }
                }
                if (idx >= 0)
                    list[idx] = container;
                else
                    list.Add(container);
            }
        }

        /// <summary>
        /// When the player interacts with this NPC, force using the named container for the next dialogue.
        /// Returns true if the container was found and applied.
        /// </summary>
        public bool UseContainerOnInteract(string containerName)
        {
            if (string.IsNullOrEmpty(containerName))
                return false;
            EnsureHandler();
            if (Handler == null)
                return false;

#if MONOMELON
            var list = dialogueContainersField?.GetValue(Handler) as List<S1Dialogue.Conversation>;
#else
            var list = Handler.dialogueContainers;
#endif
            if (list == null)
                return false;
            S1Dialogue.Conversation? container = null;
            for (int i = 0; i < list.Count; i++)
            {
                var item = list[i];
                if (item != null && item.name == containerName)
                {
                    container = item;
                    break;
                }
            }
            if (container == null)
                return false;

            var controller = Handler.GetComponent<S1Dialogue.DialogueController>();
            if (controller == null)
                return false;

            controller.SetOverrideContainer(container);
            return true;
        }

        /// <summary>
        /// When the player interacts with this NPC, force using the named container once for the next dialogue.
        /// After the conversation begins, the override is automatically cleared so subsequent interactions use normal flow.
        /// Returns true if the container was found and applied.
        /// </summary>
        public bool UseContainerOnInteractOnce(string containerName)
        {
            if (string.IsNullOrEmpty(containerName))
                return false;
            EnsureHandler();
            if (Handler == null)
                return false;

#if MONOMELON
            var list = dialogueContainersField?.GetValue(Handler) as List<S1Dialogue.Conversation>;
#else
            var list = Handler.dialogueContainers;
#endif
            if (list == null)
                return false;
            S1Dialogue.Conversation? container = null;
            for (int i = 0; i < list.Count; i++)
            {
                var item = list[i];
                if (item != null && item.name == containerName)
                {
                    container = item;
                    break;
                }
            }
            if (container == null)
                return false;

            var controller = Handler.GetComponent<S1Dialogue.DialogueController>();
            if (controller == null)
                return false;

            controller.SetOverrideContainer(container);

            // Clear the override as soon as the conversation actually starts
            void ClearOnce()
            {
                try { controller.ClearOverrideContainer(); } catch { }
                try { global::S1API.Utils.EventHelper.RemoveListener((System.Action)ClearOnce, Handler.onConversationStart); } catch { }
            }
            try { global::S1API.Utils.EventHelper.AddListener((System.Action)ClearOnce, Handler.onConversationStart); } catch { }

            return true;
        }

        /// <summary>
        /// Immediately navigates this NPC's dialogue to a specific container and entry node.
        /// Returns true on success.
        /// </summary>
        public bool JumpTo(string containerName, string entryNodeLabel, bool enableBehaviour = false)
        {
            if (string.IsNullOrEmpty(containerName) || string.IsNullOrEmpty(entryNodeLabel))
                return false;
            EnsureHandler();
            if (Handler == null)
                return false;
#if MONOMELON
            var list = dialogueContainersField?.GetValue(Handler) as List<S1Dialogue.Conversation>;
#else
            var list = Handler.dialogueContainers;
#endif
            if (list == null)
                return false;
            S1Dialogue.Conversation? container = null;
            for (int i = 0; i < list.Count; i++)
            {
                var item = list[i];
                if (item != null && item.name == containerName)
                {
                    container = item;
                    break;
                }
            }
            if (container == null)
                return false;
            return StartDialogueCompat(container, enableBehaviour, entryNodeLabel);
        }

        private void Internal_OnChoice(string choiceLabel)
        {
            _choiceCallbacks.Invoke(choiceLabel);
        }

        private void Internal_OnNode(string nodeLabel)
        {
            _nodeCallbacks.Invoke(nodeLabel);
        }

        private void Internal_OnConversationStart()
        {
            _conversationStartCallbacks.InvokeAll();
        }

        private void Internal_OnDialogueEnded()
        {
            _dialogueEndedCallbacks.InvokeAll();
        }

        private NativeAction? CreateDialogueEndedDispatcher()
        {
#if IL2CPPMELON
            return DelegateSupport.ConvertDelegate<NativeAction>(new Action(Internal_OnDialogueEnded));
#else
            return Internal_OnDialogueEnded;
#endif
        }

        private void RemoveEventHooks()
        {
            var handler = _hookedHandler;
            var dialogueEndedDispatcher = _nativeDialogueEndedDispatcher;

            _hookedHandler = null;
            _nativeDialogueEndedDispatcher = null;

            if (handler == null)
                return;

            try { global::S1API.Utils.EventHelper.RemoveListener(Internal_OnChoice, handler.onDialogueChoiceChosen); } catch { }
            try { global::S1API.Utils.EventHelper.RemoveListener(Internal_OnNode, handler.onDialogueNodeDisplayed); } catch { }
            try { global::S1API.Utils.EventHelper.RemoveListener(Internal_OnConversationStart, handler.onConversationStart); } catch { }
            if (dialogueEndedDispatcher != null)
            {
                try { handler.OnDialogueEnd -= dialogueEndedDispatcher; } catch { }
            }
        }

#if MONOMELON
        private FieldInfo dialogueContainersField = typeof(S1Dialogue.DialogueHandler).GetField("dialogueContainers", BindingFlags.NonPublic | BindingFlags.Instance);
        private PropertyInfo dialogueContainersField = typeof(S1Dialogue.DialogueHandler).GetField("dialogueContainers", BindingFlags.NonPublic | BindingFlags.Instance);
#else
        // In IL2CPP, dialogueContainers is a property, not a field
#endif
        private readonly NPCDialogueCallbackRegistry _choiceCallbacks = new NPCDialogueCallbackRegistry();
        private readonly NPCDialogueCallbackRegistry _nodeCallbacks = new NPCDialogueCallbackRegistry();
        private readonly NPCDialogueCallbackRegistry _conversationStartCallbacks = new NPCDialogueCallbackRegistry();
        private readonly NPCDialogueCallbackRegistry _dialogueEndedCallbacks = new NPCDialogueCallbackRegistry();
        private S1Dialogue.DialogueHandler? _hookedHandler;
        private NativeAction? _nativeDialogueEndedDispatcher;

        private bool StartDialogueCompat(string containerName, bool enableBehaviour = true, string entryNodeLabel = "ENTRY")
        {
            if (Handler == null || string.IsNullOrEmpty(containerName))
                return false;

            Handler.StartDialogue(containerName, enableBehaviour, entryNodeLabel);
            return true;
        }

        private bool StartDialogueCompat(S1Dialogue.Conversation container, bool enableBehaviour = true, string entryNodeLabel = "ENTRY")
        {
            if (Handler == null || container == null)
                return false;

            Handler.StartDialogue(container, enableBehaviour, entryNodeLabel);
            return true;
        }

    }
}
