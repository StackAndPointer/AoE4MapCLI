using System;
using System.ComponentModel.Composition;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;
using System.Windows.Media;

namespace AoE4MapCLI.BridgeHost
{
    public abstract class HostConfiguration
    {
        public virtual string Title => "AoE4MapCLI";
        public virtual string LogFileName => "AoE4MapCLIBridge.log";
        public virtual string SettingsPathName => "AoE4MapCLI";
        public virtual ImageSource Icon => null;
        public virtual Stream GetDefaultLayoutStream() =>
            Assembly.Load("EssenceEditor").GetManifestResourceStream("Essence.Editor.DefaultLayout.xml");

        // MEF needs the installed interface's exact type identity. Attach it to an
        // empty derived class; the inherited virtual members implement the contract.
        internal static Type Bind(Type contract)
        {
            const string name = "AoE4MapCLI.EditorConfiguration";
            var assembly = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName(name), AssemblyBuilderAccess.Run);
            var type = assembly.DefineDynamicModule(name).DefineType(name,
                TypeAttributes.Public | TypeAttributes.Sealed, typeof(HostConfiguration), new[] { contract });
            type.SetCustomAttribute(new CustomAttributeBuilder(
                typeof(ExportAttribute).GetConstructor(new[] { typeof(Type) }), new object[] { contract }));
            type.SetCustomAttribute(new CustomAttributeBuilder(
                typeof(PartCreationPolicyAttribute).GetConstructor(new[] { typeof(CreationPolicy) }),
                new object[] { CreationPolicy.Shared }));
            return type.CreateType();
        }
    }
}
