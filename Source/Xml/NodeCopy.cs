#if RW17
using System.Collections.Generic;
using System.Linq;
using System.Xml;

namespace RimWorldLoadingOptimizer
{
    internal static class NodeCopy
    {
        public static XmlNode Of(XmlElement node)
        {
            var document = new XmlDocument();
            var copy = document.ImportNode(node, true);
            var top = copy;
            for (var parent = node.ParentNode as XmlElement; parent != null; parent = parent.ParentNode as XmlElement)
            {
                var shell = document.ImportNode(parent, false);
                shell.AppendChild(top);
                top = shell;
            }
            document.AppendChild(top);
            return copy;
        }

        public static XmlDocument Reduce(XmlDocument document, HashSet<string> paths)
        {
            var root = document.DocumentElement;
            var used = new HashSet<XmlNode>();
            foreach (var path in paths)
            {
                foreach (XmlNode found in document.SelectNodes(path))
                {
                    var node = found;
                    while (node != null && node.ParentNode != root)
                    {
                        node = node is XmlAttribute attribute ? attribute.OwnerElement : node.ParentNode;
                    }
                    if (node != null)
                    {
                        used.Add(node);
                    }
                }
            }
            var reduced = new XmlDocument();
            var copy = reduced.AppendChild(reduced.ImportNode(root, false));
            foreach (var node in root.ChildNodes.Cast<XmlNode>().Where(used.Contains))
            {
                copy.AppendChild(reduced.ImportNode(node, true));
            }
            return reduced;
        }
    }
}
#endif
