#if RW17
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Xml;
using System.Xml.Linq;

namespace RimWorldLoadingOptimizer
{
    internal sealed class StatTemplateReader
    {
        private readonly ConcurrentDictionary<string, bool> withoutStats = new ConcurrentDictionary<string, bool>(StringComparer.Ordinal);

        internal int Scanned => withoutStats.Count;

        internal void Scan(IEnumerable<string> folders)
        {
            var names = new NameTable();
            foreach (var folder in folders)
            {
                if (!Directory.Exists(folder)) continue;
                foreach (var path in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
                {
                    if (path.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) && HasNoStats(path, names))
                        withoutStats[new FileInfo(path).FullName] = true;
                }
            }
        }

        internal void Clear() => withoutStats.Clear();

        internal XDocument Load(string path) => withoutStats.ContainsKey(path) ? new XDocument() : XDocument.Load(path);

        internal static bool HasNoStats(string path, XmlNameTable names)
        {
            try
            {
                using var stream = File.OpenRead(path);
                using var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, NameTable = names });
                while (!reader.EOF)
                {
                    if (reader.NodeType == XmlNodeType.Element && reader.Depth == 1)
                    {
                        if (reader.LocalName == "StatDef" && reader.NamespaceURI.Length == 0) return false;
                        reader.Skip();
                    }
                    else reader.Read();
                }
                return true;
            }
            catch (Exception e) when (e is XmlException || e is IOException || e is UnauthorizedAccessException)
            {
                return false;
            }
        }
    }
}
#endif
