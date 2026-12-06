#if IL2CPPMELON
using S1Product = Il2CppScheduleOne.Product;
using S1Localization = UnityEngine.Localization;
using EffectArray = Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<Il2CppScheduleOne.Product.DrugTypeInfo>;
#elif MONOMELON
using S1Product = ScheduleOne.Product;
using S1Localization = UnityEngine.Localization;
using EffectArray = ScheduleOne.Product.DrugTypeInfo[];
#endif

using System;
using System.Collections.Generic;
using S1API.Logging;
using S1API.Products;

namespace S1API.Internal.Products
{
    /// <summary>
    /// INTERNAL: Registers fallback native metadata for custom product kinds whose compatibility
    /// drug type the game does not know about.
    /// </summary>
    /// <remarks>
    /// Game 0.4.8 removed the <c>ProductUtility</c> singleton that used to hold
    /// <c>DrugTypeDatas</c> (a <c>List&lt;DrugTypeData&gt;</c> with a plain settable <c>Name</c> string).
    /// The data now lives in <c>ProductManager._drugTypeInfos</c>, and <c>DrugTypeInfo</c> derives its
    /// <c>Name</c> from a <c>LocalizedString _commonName</c> rather than accepting a raw string.
    /// A literal cannot be expressed through Unity's <c>LocalizedString</c>, so a fallback entry gets
    /// its drug type and colour but no custom display name; the empty (non-null) localized string
    /// keeps the game's formatting code from dereferencing null.
    /// </remarks>
    internal static class ProductKindNativeMetadataRuntime
    {
        private static readonly Log Logger = new Log("ProductKindNativeMetadata");

        private static readonly HashSet<S1Product.EDrugType> WarnedDrugTypes =
            new HashSet<S1Product.EDrugType>();

        internal static void Apply(IReadOnlyList<ProductKindMetadata> metadata)
        {
            if (metadata == null || metadata.Count == 0)
                return;

            try
            {
                S1Product.ProductManager manager = S1Product.ProductManager.Instance;
                if (manager == null)
                    return;

#if IL2CPPMELON
                EffectArray infos = manager._drugTypeInfos;
#else
                if (ReflectionUtils.TryGetFieldOrProperty(manager, "_drugTypeInfos")
                    is not S1Product.DrugTypeInfo[] infos)
                    return;
#endif
                if (infos == null)
                    return;

                bool changed = false;
                for (int i = 0; i < metadata.Count; i++)
                {
                    ProductKindMetadata item = metadata[i];
                    if (!item.ProductKind.CompatibilityDrugType.HasValue)
                        continue;

                    DrugType compatibilityType =
                        item.ProductKind.CompatibilityDrugType.Value;
                    if (!ProductKindNativeMetadataTypes.RequiresFallback(
                            compatibilityType))
                    {
                        continue;
                    }

                    S1Product.EDrugType nativeType =
                        compatibilityType.ToInternal();
                    if (Contains(infos, nativeType))
                        continue;

                    infos = Append(
                        infos,
                        new S1Product.DrugTypeInfo
                        {
                            _drugType = nativeType,
                            _color = item.Color,
                            _commonName = new S1Localization.LocalizedString()
                        });
                    changed = true;

                    if (WarnedDrugTypes.Add(nativeType))
                    {
                        Logger.Warning(
                            $"Custom drug type '{nativeType}' registered without a display "
                            + "name: 0.4.8 resolves DrugTypeInfo.Name from a LocalizedString, "
                            + "which cannot hold a literal.");
                    }
                }

                if (!changed)
                    return;

#if IL2CPPMELON
                manager._drugTypeInfos = infos;
#else
                ReflectionUtils.TrySetFieldOrProperty(manager, "_drugTypeInfos", infos);
#endif
            }
            catch (Exception ex)
            {
                Logger.Error($"Failed to register fallback drug types: {ex}");
            }
        }

        private static bool Contains(EffectArray infos, S1Product.EDrugType drugType)
        {
            for (int i = 0; i < infos.Length; i++)
            {
                S1Product.DrugTypeInfo info = infos[i];
                if (info != null && info._drugType == drugType)
                    return true;
            }

            return false;
        }

        private static EffectArray Append(
            EffectArray infos,
            S1Product.DrugTypeInfo value)
        {
#if IL2CPPMELON
            var grown =
                new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<S1Product.DrugTypeInfo>(
                    infos.Length + 1);
            for (int i = 0; i < infos.Length; i++)
                grown[i] = infos[i];
            grown[infos.Length] = value;
            return grown;
#else
            var grown = new S1Product.DrugTypeInfo[infos.Length + 1];
            Array.Copy(infos, grown, infos.Length);
            grown[infos.Length] = value;
            return grown;
#endif
        }
    }
}
