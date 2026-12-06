#if IL2CPPMELON
using S1Delivery = Il2CppScheduleOne.Delivery;
using S1Property = Il2CppScheduleOne.Property.Property;
#elif MONOMELON
using S1Delivery = ScheduleOne.Delivery;
using S1Property = ScheduleOne.Property.Property;
#endif

using System;
using System.Collections.Generic;
using S1API.Deliveries;
using S1API.Lifecycle;
using S1API.Logging;
using S1API.Vehicles;

namespace S1API.Internal.Deliveries
{
    /// <summary>
    /// Converts native loading-dock state transitions into managed wrapper events.
    /// </summary>
    /// <remarks>
    /// This used to be Harmony prefixes/postfixes on <c>LoadingDock.SetOccupant</c>,
    /// <c>SetStaticOccupant</c> and the <c>IsAcceptingItems</c> setter. That cannot be made safe: the
    /// detour marshals the native <c>this</c> pointer into a wrapper (<c>Il2CppObjectPool.Get</c> →
    /// <c>il2cpp_object_get_class</c>) before any patch code runs, so a dock the scene has already
    /// destroyed aborts the process inside interop, and no guard written inside the patch can help.
    /// It did exactly that while a save was loading: an AccessViolationException, which .NET cannot
    /// catch, so there is no log line either.
    ///
    /// Observing by polling instead keeps the events without ever detouring a dock. Every read
    /// happens on a dock fetched from a live property, after checking that its native pointer still
    /// exists. The cost is a few comparisons per dock per interval, and a transition can be reported
    /// up to one interval late - irrelevant for an event that only says "the occupant changed".
    /// </remarks>
    internal static class LoadingDockEventBridge
    {
        private const float PollIntervalSeconds = 0.5f;

        private static readonly Log Logger = new Log("LoadingDocks");

        private static readonly Dictionary<LoadingDock, Snapshot> Snapshots =
            new Dictionary<LoadingDock, Snapshot>();

        private static readonly List<LoadingDock> Seen = new List<LoadingDock>();

        private static float _accumulator;
        private static bool _lifecycleHooked;

        private struct Snapshot
        {
            internal LandVehicle? Dynamic;
            internal LandVehicle? Static;
            internal bool AcceptingItems;
        }

        internal static void Tick(float deltaTime)
        {
            if (!_lifecycleHooked)
            {
                GameLifecycle.OnPreSceneChange += Reset;
                _lifecycleHooked = true;
            }

            // Ignore a zero or absurd delta rather than letting it stall or skip the interval.
            _accumulator += deltaTime > 0f && deltaTime < 5f ? deltaTime : 0f;
            if (_accumulator < PollIntervalSeconds)
                return;

            _accumulator = 0f;

            try
            {
                Poll();
            }
            catch (Exception ex)
            {
                Logger.Warning($"Polling loading docks failed: {ex.Message}");
            }
        }

        private static void Poll()
        {
            var properties = S1Property.Properties;
            if (properties == null)
                return;

            Seen.Clear();

            for (int i = 0; i < properties.Count; i++)
            {
                S1Property property = properties[i];
                if (property == null)
                    continue;

                // Type differs per runtime (Il2CppReferenceArray vs array); Length exists on both.
                var docks = property.LoadingDocks;
                if (docks == null)
                    continue;

                for (int d = 0; d < docks.Length; d++)
                {
                    S1Delivery.LoadingDock native = docks[d];
                    if (!LoadingDock.IsNativeAlive(native))
                        continue;

                    Poll(native);
                }
            }

            Prune();
        }

        private static void Poll(S1Delivery.LoadingDock native)
        {
            LoadingDock dock = LoadingDock.Wrap(native);
            Seen.Add(dock);

            var current = new Snapshot
            {
                Dynamic = VehicleRegistry.Wrap(native.DynamicOccupant),
                Static = VehicleRegistry.Wrap(native.StaticOccupant),
                AcceptingItems = native.IsAcceptingItems
            };

            if (!Snapshots.TryGetValue(dock, out Snapshot previous))
            {
                // First sighting is a baseline, not a transition: nothing to report yet.
                Snapshots[dock] = current;
                return;
            }

            if (previous.AcceptingItems != current.AcceptingItems)
                dock.NotifyAcceptingItemsChanged(previous.AcceptingItems, current.AcceptingItems);

            if (!ReferenceEquals(previous.Dynamic, current.Dynamic))
                dock.NotifyDynamicOccupantChanged(previous.Dynamic, current.Dynamic);

            if (!ReferenceEquals(previous.Static, current.Static))
                dock.NotifyStaticOccupantChanged(previous.Static, current.Static);

            Snapshots[dock] = current;
        }

        /// <summary>Forgets docks that are gone, so the map cannot grow across scene changes.</summary>
        private static void Prune()
        {
            if (Snapshots.Count <= Seen.Count)
                return;

            var stale = new List<LoadingDock>();
            foreach (LoadingDock dock in Snapshots.Keys)
            {
                if (!Seen.Contains(dock) || !LoadingDock.IsNativeAlive(dock.S1LoadingDock))
                    stale.Add(dock);
            }

            foreach (LoadingDock dock in stale)
                Snapshots.Remove(dock);
        }

        private static void Reset()
        {
            Snapshots.Clear();
            Seen.Clear();
            _accumulator = 0f;
        }
    }
}
