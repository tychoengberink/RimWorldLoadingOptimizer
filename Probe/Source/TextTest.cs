using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Verse;

namespace MenuProbe
{
    public static class TextTest
    {
        public static void Write(string path)
        {
            var lines = new List<string>();
            foreach (var type in GenDefDatabase.AllDefTypesWithDatabases())
            {
                var fields = type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).Where(f => f.FieldType == typeof(string) || f.FieldType == typeof(List<string>)).ToArray();
                foreach (var def in GenDefDatabase.GetAllDefsInDatabaseForDef(type))
                {
                    foreach (var field in fields)
                    {
                        var value = field.GetValue(def);
                        if (value == null) continue;
                        lines.Add($"{type.FullName}|{def.defName}|{field.Name}|{(value is string s ? s : string.Join("~", (List<string>)value))}".Replace("\n", "\\n"));
                    }
                }
            }
            foreach (var language in new[] { LanguageDatabase.activeLanguage, LanguageDatabase.defaultLanguage })
            {
                foreach (var pair in language.keyedReplacements) lines.Add($"{language.folderName}|{pair.Key}|{pair.Value.value}|{pair.Value.fileSource}".Replace("\n", "\\n"));
                foreach (var package in language.defInjections)
                    foreach (var pair in package.injections)
                        lines.Add($"{language.folderName}|{package.defType}|{pair.Key}|{pair.Value.injection}|{(pair.Value.fullListInjection == null ? "" : string.Join("~", pair.Value.fullListInjection))}|{pair.Value.injected}|{pair.Value.fileSource}".Replace("\n", "\\n"));
                lines.Add($"{language.folderName}|strings|{string.Join(",", ((IDictionary)typeof(LoadedLanguage).GetField("stringFiles", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public).GetValue(language)).Keys.Cast<object>().Select(k => k.ToString()).OrderBy(k => k, StringComparer.Ordinal))}");
            }
            File.WriteAllLines(path, lines);
            Log.Message($"[TextTest] {lines.Count} lines, language {LanguageDatabase.activeLanguage.folderName}");
        }
    }
}
