using System;

namespace SimAddonPlugin
{
    /// <summary>
    /// Aide au chargement des plugins (S-37) : dit si un type exporté d'une DLL
    /// est un plugin que SimAddon peut instancier.
    /// </summary>
    public static class PluginTypes
    {
        /// <summary>
        /// Vrai si le type est une classe concrète qui implémente ISimAddonPluginCtrl
        /// et possède un constructeur public sans paramètre.
        /// Les autres types (dépendances, classes utilitaires) ne sont pas instanciés.
        /// </summary>
        public static bool EstUnPlugin(Type type)
        {
            if (type == null) return false;
            if (!type.IsClass || type.IsAbstract || type.ContainsGenericParameters) return false;
            if (!typeof(ISimAddonPluginCtrl).IsAssignableFrom(type)) return false;
            return type.GetConstructor(Type.EmptyTypes) != null;
        }
    }
}
