using System.Collections.Generic;
using System.IO;
using UnityEngine;

// Handles reading/writing named save files as JSON under persistentDataPath/Saves.
// Multiple saves can coexist; each is one .json file named after the (sanitized) save name.
public static class SaveSystem
{
    static string Dir
    {
        get
        {
            string d = Path.Combine(Application.persistentDataPath, "Saves");
            if (!Directory.Exists(d)) Directory.CreateDirectory(d);
            return d;
        }
    }

    public static string SavesFolder => Dir;

    static string Sanitize(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) name = "save";
        foreach (char c in Path.GetInvalidFileNameChars())
            name = name.Replace(c, '_');
        return name.Trim();
    }

    /// The file name (no extension) a save called `name` is written to. Two titles with the same key
    /// are the same save: Save() with either one overwrites that file. Compare keys case-insensitively
    /// — Windows file names are.
    public static string FileKey(string name) => Sanitize(name);

    static string PathFor(string name) => Path.Combine(Dir, Sanitize(name) + ".json");

    /// `name` as a file name exactly as ListSaves reported it (SaveHeader.fileName) when that file
    /// exists — not re-sanitized, since Sanitize's Trim could point at a different file — else the
    /// sanitized title's file. Only a bare file name is used verbatim (no separators or other invalid
    /// characters), so the path never leaves the Saves folder.
    static string ExistingPathFor(string name)
    {
        if (!string.IsNullOrEmpty(name) && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0)
        {
            string exact = Path.Combine(Dir, name + ".json");
            if (File.Exists(exact)) return exact;
        }
        return PathFor(name);
    }

    public static bool Exists(string name) => File.Exists(ExistingPathFor(name));

    /// `fileName`: overwrite this existing save's own file (SaveHeader.fileName) instead of the file the
    /// title maps to — an overwrite must land on the save the player confirmed, never on another save
    /// that happens to own the title's file name. Returns false if nothing was written.
    ///
    /// Written to a temp file first and swapped in, so a failed write (disk full, crash) leaves the old
    /// save intact rather than truncated.
    public static bool Save(SaveGame game, string fileName = null)
    {
        string tmp = null;
        try
        {
            string path = string.IsNullOrEmpty(fileName) ? PathFor(game.saveName) : ExistingPathFor(fileName);
            tmp = path + ".tmp";   // "*.json.tmp" is not listed by ListSaves' "*.json"
            // COMPACT, not pretty-printed. JsonUtility's pretty printer puts every element of a list on
            // its own indented line, and a save now carries terrain grids and flattened plate layouts —
            // thousands of numbers per world. Pretty-printing roughly doubled the file and the time to
            // parse it back, in exchange for readability a multi-megabyte file does not have anyway.
            string json = JsonUtility.ToJson(game, false);
            File.WriteAllText(tmp, json);
            if (!File.Exists(path)) File.Move(tmp, path);
            else
            {
                try { File.Replace(tmp, path, null); }
                catch (System.NotSupportedException) { File.Copy(tmp, path, true); File.Delete(tmp); }
            }
            Debug.Log($"Saved '{game.saveName}' -> {path}");
            return true;
        }
        catch (System.Exception e)
        {
            Debug.LogError($"Save failed: {e.Message}");
            try { if (tmp != null && File.Exists(tmp)) File.Delete(tmp); } catch { }
            return false;
        }
    }

    public static SaveGame Load(string name)
    {
        try
        {
            string p = ExistingPathFor(name);
            if (!File.Exists(p)) { Debug.LogWarning($"No save named '{name}'"); return null; }
            return JsonUtility.FromJson<SaveGame>(File.ReadAllText(p));
        }
        catch (System.Exception e)
        {
            Debug.LogError($"Load failed: {e.Message}");
            return null;
        }
    }

    public static void Delete(string name)
    {
        string p = ExistingPathFor(name);
        if (File.Exists(p)) File.Delete(p);
    }

    // Lightweight listing for the load menu — reads each file's header fields.
    //
    // Deserialized as SaveHeader, NOT as SaveGame. JsonUtility ignores fields the target type does not
    // have, so this reads the same files while allocating four strings instead of the entire galaxy.
    // That mattered the moment saves started carrying terrain grids: this runs once per file every
    // time the menu opens, and building three hundred BodyDTOs per save to display a date is work
    // nobody asked for.
    public static List<SaveHeader> ListSaves()
    {
        var result = new List<SaveHeader>();
        foreach (var file in Directory.GetFiles(Dir, "*.json"))
        {
            try
            {
                var g = JsonUtility.FromJson<SaveHeader>(File.ReadAllText(file));
                if (g != null)
                {
                    g.fileName = Path.GetFileNameWithoutExtension(file);
                    if (string.IsNullOrEmpty(g.saveName))
                        g.saveName = Path.GetFileNameWithoutExtension(file);
                    result.Add(g);
                }
            }
            catch { /* skip corrupt files */ }
        }
        result.Sort((a, b) => string.Compare(b.savedAtIso, a.savedAtIso, System.StringComparison.Ordinal));
        return result;
    }
}
