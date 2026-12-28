using System.IO;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

namespace SailSim.EditorTools
{
    /// <summary>
    /// Keeps Logs/ and PNG files visible in VS Code: sets "Logs/", "logs/" and "**/*.png" to false under
    /// files.exclude in .vscode/settings.json (the IDE package's template hides them) whenever Unity
    /// regenerates the project files, and once when the editor loads. The file is JSON with comments and
    /// trailing commas, so it is edited in place by pattern, not parsed; it is written only when it changes.
    /// </summary>
    [InitializeOnLoad]
    public class VsCodeSettingsFixer : AssetPostprocessor
    {
        static readonly string[] Shown = { "Logs/", "logs/", "**/*.png" };

        static VsCodeSettingsFixer()
        {
            EditorApplication.delayCall += Fix;
        }

        // called by the IDE package (com.unity.ide.visualstudio / rider) after it writes the .csproj files
        static void OnGeneratedCSProjectFiles()
        {
            Fix();
        }

        static void Fix()
        {
            string path = Path.Combine(Path.GetDirectoryName(Application.dataPath) ?? ".", ".vscode", "settings.json");
            if (!File.Exists(path)) return;
            string text = File.ReadAllText(path);
            string result = text;
            foreach (string key in Shown)
            {
                string quoted = "\"" + Regex.Escape(key) + "\"";
                var entry = new Regex(quoted + @"(\s*:\s*)true\b");
                if (entry.IsMatch(result))
                {
                    result = entry.Replace(result, "\"" + key + "\"$1false");
                    continue;
                }
                if (Regex.IsMatch(result, quoted + @"\s*:")) continue;   // already there (false)
                // missing: add it at the top of files.exclude, or add files.exclude itself
                var block = new Regex("(\"files\\.exclude\"\\s*:\\s*\\{)(\\s*)");
                Match m = block.Match(result);
                if (m.Success)
                {
                    string indent = m.Groups[2].Value.Length > 0 ? m.Groups[2].Value : "\n        ";
                    result = result.Substring(0, m.Index) + m.Groups[1].Value + indent + "\"" + key + "\": false," + indent
                        + result.Substring(m.Index + m.Length);
                }
                else
                {
                    int brace = result.IndexOf('{');
                    if (brace < 0) return;   // not a settings object: leave it alone
                    string rest = result.Substring(brace + 1);
                    bool empty = rest.Trim() == "}";
                    result = result.Substring(0, brace + 1) + "\n    \"files.exclude\": {\n        \"" + key + "\": false\n    }"
                        + (empty ? "" : ",") + rest;
                }
            }
            if (result == text) return;
            File.WriteAllText(path, result);
            Debug.Log("SailSim: .vscode/settings.json now shows Logs/ and PNG files");
        }
    }
}
