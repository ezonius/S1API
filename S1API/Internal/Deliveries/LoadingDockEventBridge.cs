#if IL2CPPMELON
using S1Delivery = Il2CppScheduleOne.Delivery;
using S1Vehicles = Il2CppScheduleOne.Vehicles;
#elif MONOMELON
using S1Delivery = ScheduleOne.Delivery;
using S1Vehicles = ScheduleOne.Vehicles;
#endif

using S1API.Deliveries;
using S1API.Vehicles;

namespace S1API.Internal.Deliveries
{
    /// <summary>
    /// Converts native loading-dock state transitions into managed wrapper events.
    /// </summary>
    internal static class LoadingDockEventBridge
    {
        // Every bridge below starts the same way: if the dock has already been torn down, or no
        // wrapper exists for it (nobody can have subscribed to a wrapper that does not exist), the
        // event is dropped. Nothing here calls into the native dock unless someone is listening.
        // Doing so on a destroyed dock is what crashed 0.4.8 with an AccessViolationException, which
        // the CLR cannot catch and which therefore kills the process without a log line.
        internal static void NotifyDynamicOccupantChanged(
            S1Delivery.LoadingDock native,
            S1Vehicles.LandVehicle? previous,
            S1Vehicles.LandVehicle? current)
        {
            if (previous == current || !LoadingDock.IsNativeAlive(native))
                return;

            var dock = LoadingDock.Find(native);
            if (dock == null || !dock.HasDynamicOccupantChangedSubscribers)
                return;

            dock.NotifyDynamicOccupantChanged(
                VehicleRegistry.Wrap(previous),
                VehicleRegistry.Wrap(current));
        }

        internal static void NotifyStaticOccupantChanged(
            S1Delivery.LoadingDock native,
            S1Vehicles.LandVehicle? previous,
            S1Vehicles.LandVehicle? current)
        {
            if (previous == current || !LoadingDock.IsNativeAlive(native))
                return;

            var dock = LoadingDock.Find(native);
            if (dock == null || !dock.HasStaticOccupantChangedSubscribers)
                return;

            dock.NotifyStaticOccupantChanged(
                VehicleRegistry.Wrap(previous),
                VehicleRegistry.Wrap(current));
        }

        internal static void NotifyAcceptingItemsChanged(
            S1Delivery.LoadingDock native,
            bool previous,
            bool current)
        {
            if (previous == current || !LoadingDock.IsNativeAlive(native))
                return;

            var dock = LoadingDock.Find(native);
            if (dock == null || !dock.HasAcceptingItemsChangedSubscribers)
                return;

            dock.NotifyAcceptingItemsChanged(previous, current);
        }
    }
}
