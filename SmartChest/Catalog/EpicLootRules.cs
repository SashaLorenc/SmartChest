using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using BepInEx.Bootstrap;

namespace SmartChest.Catalog
{
    /// <summary>
    /// Détection des objets Epic Loot par réflexion (aucune référence à l'assembly EpicLoot).
    /// Un objet porte le tag « EpicLoot » s'il est déposable dans le stash de la table
    /// d'enchantement (StashCatalog.IsStashable : matériaux Epic Loot, objets magiques
    /// non identifiés...) ou s'il est un objet magique Epic Loot (API.IsMagicItem).
    /// Calculé par instance, jamais mis en cache par prefab : un même prefab peut être
    /// banal, non identifié (stashable) ou identifié enchanté (non stashable).
    /// </summary>
    public static class EpicLootRules
    {
        private static bool _lookupDone;
        private static Assembly _assembly;
        private static MethodInfo _isStashable;
        private static MethodInfo _isMagicItem;

        public static bool Available
        {
            get { EnsureLookup(); return _assembly != null; }
        }

        /// <summary>Epic Loot est-il installé (découvert par BepInEx, même avant son Awake) ?</summary>
        public static bool IsInstalled => Chainloader.PluginInfos.ContainsKey(Plugin.EpicLootGuid);

        internal static Type FindType(string shortName)
        {
            EnsureLookup();
            try
            {
                return _assembly?.GetTypes().FirstOrDefault(t => t.IsClass && t.Name == shortName);
            }
            catch (ReflectionTypeLoadException e)
            {
                return e.Types.FirstOrDefault(t => t != null && t.IsClass && t.Name == shortName);
            }
            catch
            {
                return null;
            }
        }

        public static bool IsEpicLoot(ItemDrop.ItemData item)
        {
            if (item?.m_shared == null) return false;
            EnsureLookup();
            try
            {
                if (_isStashable != null
                    && _isStashable.Invoke(null, new object[] { item }) is bool stashable && stashable)
                    return true;
                return _isMagicItem != null
                    && _isMagicItem.Invoke(null, new object[] { item }) is bool magic && magic;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>À n'appeler qu'hors dépôt (jamais pendant DepositAll : le préfixe sur IsStashable bouclerait).</summary>
        public static bool IsStashable(ItemDrop.ItemData item)
        {
            if (item?.m_shared == null) return false;
            EnsureLookup();
            try
            {
                return _isStashable != null
                    && _isStashable.Invoke(null, new object[] { item }) is bool ok && ok;
            }
            catch
            {
                return false;
            }
        }

        private static void EnsureLookup()
        {
            if (_lookupDone) return;
            _lookupDone = true;
            try
            {
                if (!Chainloader.PluginInfos.TryGetValue(Plugin.EpicLootGuid, out var info) || info.Instance == null)
                    return;
                _assembly = info.Instance.GetType().Assembly;
                _isStashable = FindMethod("StashCatalog", "IsStashable");
                _isMagicItem = FindMethod("API", "IsMagicItem");
            }
            catch
            {
                _assembly = null;
            }
        }

        private static MethodInfo FindMethod(string typeName, string methodName)
        {
            Type type = null;
            try
            {
                type = _assembly.GetTypes().FirstOrDefault(t => t.IsClass && t.Name == typeName);
            }
            catch (ReflectionTypeLoadException e)
            {
                type = e.Types.FirstOrDefault(t => t != null && t.IsClass && t.Name == typeName);
            }
            return type?.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
                .FirstOrDefault(m => m.Name == methodName && m.GetParameters().Length == 1);
        }
    }
}
