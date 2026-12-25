#if RW17
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;

namespace RimWorldLoadingOptimizer
{
    public static class AssemblyReferences
    {
        private const string Name = "RimWorldLoadingOptimizer.References";

        private static bool LoadsAlone(MetadataReader reader, TypeDefinition type) =>
            type.GetDeclaringType().IsNil && type.GetGenericParameters().Count == 0 && type.GetInterfaceImplementations().Count == 0
            && type.BaseType.Kind == HandleKind.TypeReference && reader.GetTypeReference((TypeReferenceHandle)type.BaseType) is var parent
            && reader.StringComparer.Equals(parent.Name, "Object") && reader.StringComparer.Equals(parent.Namespace, "System");

        public static unsafe MethodBase MethodNaming(IEnumerable<Assembly> assemblies, out int named)
        {
            var made = new MetadataBuilder();
            var types = new List<EntityHandle>();
            foreach (var assembly in assemblies)
            {
                if (!assembly.TryGetRawMetadata(out var start, out var length))
                {
                    continue;
                }
                var reader = new MetadataReader(start, length);
                var first = reader.TypeDefinitions.Skip(1).FirstOrDefault(t => LoadsAlone(reader, reader.GetTypeDefinition(t)));
                var definition = reader.GetAssemblyDefinition();
                if (first.IsNil || !definition.PublicKey.IsNil)
                {
                    continue;
                }
                var type = reader.GetTypeDefinition(first);
                var reference = made.AddAssemblyReference(made.GetOrAddString(reader.GetString(definition.Name)), definition.Version,
                    made.GetOrAddString(reader.GetString(definition.Culture)), default, default, default);
                types.Add(made.AddTypeReference(reference, made.GetOrAddString(reader.GetString(type.Namespace)), made.GetOrAddString(reader.GetString(type.Name))));
            }
            named = types.Count;
            var signature = new BlobBuilder();
            new BlobEncoder(signature).MethodSignature(isInstanceMethod: true).Parameters(types.Count, r => r.Void(), parameters => types.ForEach(t => parameters.AddParameter().Type().Type(t, false)));
            var name = made.GetOrAddString(Name);
            made.AddModule(0, name, made.GetOrAddGuid(Guid.NewGuid()), default, default);
            made.AddAssembly(name, new Version(1, 0, 0, 0), default, default, default, AssemblyHashAlgorithm.None);
            made.AddTypeDefinition(default, default, made.GetOrAddString("<Module>"), default, MetadataTokens.FieldDefinitionHandle(1), MetadataTokens.MethodDefinitionHandle(1));
            made.AddTypeDefinition(TypeAttributes.Interface | TypeAttributes.Abstract, default, made.GetOrAddString("References"), default, MetadataTokens.FieldDefinitionHandle(1), MetadataTokens.MethodDefinitionHandle(1));
            made.AddMethodDefinition(MethodAttributes.Public | MethodAttributes.Abstract | MethodAttributes.Virtual | MethodAttributes.HideBySig | MethodAttributes.NewSlot,
                MethodImplAttributes.IL, made.GetOrAddString("To"), made.GetOrAddBlob(signature), -1, default);
            var file = new BlobBuilder();
            new ManagedPEBuilder(PEHeaderBuilder.CreateLibraryHeader(), new MetadataRootBuilder(made), new BlobBuilder()).Serialize(file);
            return Assembly.Load(file.ToArray()).ManifestModule.ResolveMethod(0x06000001);
        }
    }
}
#endif
