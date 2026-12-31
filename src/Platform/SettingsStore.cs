using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace SimpleTools
{
    /// <summary>
    /// settings.json as nested sections. Entries nobody asks for, such as those of a module that
    /// is not installed right now, are kept.
    /// </summary>
    class SettingsStore
    {
        readonly string path;
        readonly Dictionary<string, object> root;

        public SettingsStore(string path)
        {
            this.path = path;
            root = Load() ?? new Dictionary<string, object>();
        }

        public string FilePath { get { return path; } }

        Dictionary<string, object> Load()
        {
            if (!File.Exists(path)) return null;
            try
            {
                var data = new JavaScriptSerializer().DeserializeObject(File.ReadAllText(path)) as Dictionary<string, object>;
                if (data != null) return data;
                throw new InvalidDataException("not a JSON object");
            }
            catch (Exception ex)
            {
                if (!(ex is ArgumentException || ex is InvalidOperationException || ex is InvalidDataException)) throw;
                // Unreadable: keep it for the user to repair and start with defaults.
                File.Copy(path, path + ".bad", true);
                Log.Write("settings.json is invalid (" + ex.Message + "). Using defaults; the old file is settings.json.bad");
                return null;
            }
        }

        public Dictionary<string, object> Section(params string[] names)
        {
            Dictionary<string, object> current = root;
            foreach (string name in names)
            {
                object next;
                current.TryGetValue(name, out next);
                var section = next as Dictionary<string, object>;
                if (section == null) current[name] = section = new Dictionary<string, object>();
                current = section;
            }
            return current;
        }

        /// <summary>Loads stored values into the settings and saves later changes.</summary>
        public void Bind(IEnumerable<Setting> settings, params string[] section)
        {
            Dictionary<string, object> values = Section(section);
            foreach (Setting setting in settings)
            {
                object stored;
                if (values.TryGetValue(setting.Key, out stored)) setting.Raw = stored;
                setting.Changed += delegate(object sender, EventArgs e)
                {
                    var changed = (Setting)sender;
                    values[changed.Key] = changed.Raw;
                    Save();
                };
            }
        }

        public void Save()
        {
            try
            {
                // Write to the side and swap, so a crash cannot leave half a file.
                string temp = path + ".tmp";
                File.WriteAllText(temp, Indent(new JavaScriptSerializer().Serialize(root)));
                if (File.Exists(path)) File.Replace(temp, path, null);
                else File.Move(temp, path);
            }
            catch (IOException ex) { Log.Write("Could not save settings: " + ex.Message); }
            catch (UnauthorizedAccessException ex) { Log.Write("Could not save settings: " + ex.Message); }
        }

        /// <summary>The serializer writes a single line; make the file comfortable to edit by hand.</summary>
        static string Indent(string json)
        {
            var result = new StringBuilder();
            int depth = 0;
            bool inString = false;
            for (int i = 0; i < json.Length; i++)
            {
                char c = json[i];
                if (inString)
                {
                    result.Append(c);
                    if (c == '\\') result.Append(json[++i]);
                    else if (c == '"') inString = false;
                }
                else if (c == '"') { inString = true; result.Append(c); }
                else if ((c == '{' || c == '[') && (json[i + 1] == '}' || json[i + 1] == ']')) result.Append(c).Append(json[++i]);
                else if (c == '{' || c == '[') NewLine(result.Append(c), ++depth);
                else if (c == '}' || c == ']') { NewLine(result, --depth); result.Append(c); }
                else if (c == ',') NewLine(result.Append(c), depth);
                else if (c == ':') result.Append(": ");
                else result.Append(c);
            }
            return result.ToString();
        }

        static void NewLine(StringBuilder sb, int depth) { sb.Append("\r\n").Append(' ', depth * 2); }
    }
}
