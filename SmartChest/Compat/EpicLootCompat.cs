using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using SmartChest.Catalog;
using UnityEngine;

namespace SmartChest.Compat
{
    /// <summary>
    /// Intégration optionnelle avec Epic Loot : au rangement par catégorie (touche L),
    /// les objets tagués EpicLoot partent d'abord dans le stash de la table
    /// d'enchantement la plus proche (dans le rayon de rangement), avant les coffres.
    /// Tout passe par réflexion, comme les autres intégrations.
    ///
    /// Le dépôt utilise le DepositAll d'Epic Loot lui-même (il vérifie accès/ward/place
    /// et refuse proprement). Pendant cet appel, un préfixe sur StashCatalog.IsStashable
    /// refuse les objets que Smart Chest ne doit jamais bouger (équipés, barre de
    /// raccourcis, favoris, emplacements protégés, tag EpicLoot retiré à la main) —
    /// même garde que le rangement classique. Ce préfixe ne doit jamais appeler
    /// IsStashable/EpicLootRules.IsEpicLoot : récursion.
    /// </summary>
    public static class EpicLootCompat
    {
        private static bool _depositing;
        private static Func<ItemDrop.ItemData, bool> _accept;

        public static void TryInit(Harmony harmony)
        {
            if (!ModCompat.Has(Plugin.EpicLootGuid)) return;

            try
            {
                Type stashCatalog = EpicLootRules.FindType("StashCatalog");
                MethodInfo isStashable = stashCatalog?.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
                    .FirstOrDefault(m => m.Name == "IsStashable" && m.GetParameters().Length == 1);

                if (EpicLootRules.FindType("EnchantingTable") == null || isStashable == null)
                {
                    Plugin.Log.LogWarning("Epic Loot : table d'enchantement ou StashCatalog.IsStashable introuvable, dépôt au stash désactivé.");
                    return;
                }

                harmony.Patch(isStashable, prefix: new HarmonyMethod(typeof(EpicLootCompat), nameof(SkipProtected)));
                Plugin.Log.LogInfo("Intégration Epic Loot : active (les objets EpicLoot vont au stash de la table d'enchantement).");
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"Intégration Epic Loot désactivée : {e.Message}");
            }
        }

        // Consulté uniquement pendant notre DepositAll : les dépôts manuels dans l'UI
        // d'enchantement gardent le comportement d'origine d'Epic Loot.
        private static bool SkipProtected(ItemDrop.ItemData __0, ref bool __result)
        {
            if (!_depositing) return true;
            if (_accept != null && _accept(__0)) return true;
            __result = false;
            return false;
        }

        /// <summary>Dépose les objets acceptés dans la table la plus proche à portée. Renvoie la quantité déposée.</summary>
        public static int TryDepositNearby(Player player, float radius, Func<ItemDrop.ItemData, bool> accept)
        {
            if (player == null || accept == null || !Plugin.EpicLootStash.Value) return 0;
            Type tableType = EpicLootRules.FindType("EnchantingTable");
            if (tableType == null) return 0;

            Inventory inv = player.GetInventory();
            if (inv == null) return 0;

            int before = TotalStack(inv);
            _accept = accept;
            try
            {
                Vector3 pos = player.transform.position;
                var tables = UnityEngine.Object.FindObjectsOfType(tableType)
                    .OfType<Component>()
                    .Where(c => Vector3.Distance(pos, c.transform.position) <= radius)
                    .OrderBy(c => Vector3.Distance(pos, c.transform.position));
                foreach (Component table in tables)
                {
                    object stash = table.GetType().GetProperty("Stash")?.GetValue(table);
                    if (stash == null || !BoolProp(stash, "CanDeposit")) continue;
                    if (!HasAccess(stash) || !HasSomethingFor(stash, inv, accept)) continue;

                    _depositing = true;
                    try { stash.GetType().GetMethod("DepositAll")?.Invoke(stash, null); }
                    finally { _depositing = false; }
                }
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"Epic Loot : dépôt au stash interrompu : {e.Message}");
            }
            finally
            {
                _accept = null;
                _depositing = false;
            }
            return before - TotalStack(inv);
        }

        private static bool HasSomethingFor(object stash, Inventory inv, Func<ItemDrop.ItemData, bool> accept)
        {
            MethodInfo getRoom = stash.GetType().GetMethods(BindingFlags.Public | BindingFlags.Instance)
                .FirstOrDefault(m => m.Name == "GetRoom" && m.GetParameters().Length == 1);
            foreach (ItemDrop.ItemData item in inv.m_inventory)
            {
                if (item == null || !accept(item) || !EpicLootRules.IsStashable(item)) continue;
                if (getRoom == null) return true;
                try
                {
                    if (getRoom.Invoke(stash, new object[] { CatalogManager.GetPrefabName(item) }) is int room && room > 0)
                        return true;
                }
                catch { /* DepositAll revérifiera la place */ return true; }
            }
            return false;
        }

        private static bool BoolProp(object obj, string name)
        {
            try { return obj.GetType().GetProperty(name)?.GetValue(obj) is bool b && b; }
            catch { return false; }
        }

        private static bool HasAccess(object stash)
        {
            try
            {
                MethodInfo m = stash.GetType().GetMethods(BindingFlags.Public | BindingFlags.Instance)
                    .FirstOrDefault(x => x.Name == "HasAccess" && x.GetParameters().Length == 1);
                // Absent ou illisible : DepositAll revérifie l'accès de son côté.
                return m == null || !(m.Invoke(stash, new object[] { false }) is bool ok) || ok;
            }
            catch { return true; }
        }

        private static int TotalStack(Inventory inv)
        {
            int total = 0;
            foreach (ItemDrop.ItemData item in inv.m_inventory)
                if (item != null) total += item.m_stack;
            return total;
        }
    }
}
