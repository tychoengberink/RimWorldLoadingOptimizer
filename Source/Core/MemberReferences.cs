#if RW17
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;

namespace RimWorldLoadingOptimizer
{
    internal static class MemberReferences
    {
        internal static unsafe List<int> Tokens(Assembly assembly, params string[] names)
        {
            if (assembly.IsDynamic || assembly.GetModules().Length != 1 || !assembly.TryGetRawMetadata(out var blob, out var length))
            {
                return null;
            }
            try
            {
                var reader = new MetadataReader(blob, length);
                return reader.MemberReferences
                    .Where(handle => names.Any(name => reader.StringComparer.Equals(reader.GetMemberReference(handle).Name, name)))
                    .Select(handle => MetadataTokens.GetToken(handle)).ToList();
            }
            catch (BadImageFormatException)
            {
                return null;
            }
        }

        internal static bool Contains(byte[] il, List<int> tokens)
        {
            Span<byte> bytes = stackalloc byte[4];
            foreach (var token in tokens)
            {
                System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(bytes, token);
                if (il.AsSpan().IndexOf(bytes) >= 0)
                {
                    return true;
                }
            }
            return false;
        }
    }
}
#endif
