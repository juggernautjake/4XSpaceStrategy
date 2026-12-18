using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using UnityEngine;

// Handles reading/writing named save files under persistentDataPath/Saves.
// Multiple saves can coexist; each is one .json file named after the (sanitized) save name.
//
// ============================================================================================
// ON-DISK FORMAT (2026-12-18, "compress save as much as possible without losing any data")
//
// The save is still the exact JsonUtility text it always was — same fields, same float formatting,
// byte for byte — but it is now GZIP-COMPRESSED inside a small container:
//
//     4 bytes   magic "4XSZ"
//     1 byte    container version (1)
//     4 bytes   header length N, little-endian
//     N bytes   SaveHeader JSON, UTF-8, uncompressed (name, date, summary, format) — what the load
//               menu lists, read without decompressing the whole galaxy
//     rest      GZip stream of the full SaveGame JSON, UTF-8, no BOM
//
// Measured on a 45-body cube-world save: 466,798 bytes of JSON -> about 111 KB (gzip, ~4.2x).
// GZip because it is what .NET Standard 2.1 (this project's API level) ships; Brotli is not in it.
//
// OLD SAVES STILL LOAD. A file that does not start with the magic is read the way it always was:
// plain JSON text (any BOM honoured, as File.ReadAllText did). A bare GZip file (1F 8B) is accepted too.
// The extension stays .json so an old save and its re-save are the same file and the same FileKey —
// a new extension would have put two copies of one save side by side in the menu.
//
// Lossless by construction AND checked: Save decompresses what it just compressed and compares it with
// the JSON before writing; on any mismatch or compression error it writes plain JSON instead, as before.
// ============================================================================================
public static class SaveSystem
{
    static readonly byte[] Magic = { (byte)'4', (byte)'X', (byte)'S', (byte)'Z' };
    const byte ContainerVersion = 1;
    const int PrefixLength = 9;                 // magic + version + header length
    const int MaxHeaderBytes = 1 << 20;         // a header is a few hundred bytes; anything huge is corrupt
    static readonly UTF8Encoding Utf8 = new UTF8Encoding(false);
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
            // Compressed (see the format note at the top). Plain JSON if compression could not be verified.
            byte[] bytes = Pack(game, json);
            File.WriteAllBytes(tmp, bytes);
            if (!File.Exists(path)) File.Move(tmp, path);
            else
            {
                try { File.Replace(tmp, path, null); }
                catch (System.NotSupportedException) { File.Copy(tmp, path, true); File.Delete(tmp); }
            }
            Debug.Log($"Saved '{game.saveName}' -> {path} ({bytes.Length:N0} bytes on disk, {json.Length:N0} chars of JSON)");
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
            return JsonUtility.FromJson<SaveGame>(ReadJson(File.ReadAllBytes(p)));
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
                var g = JsonUtility.FromJson<SaveHeader>(ReadHeaderJson(file));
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
    // ---- the container ----

    /// The bytes written for `game`: the container with `json` compressed, or `json` as plain UTF-8 if
    /// compression failed or did not round-trip exactly.
    static byte[] Pack(SaveGame game, string json)
    {
        byte[] raw = Utf8.GetBytes(json);
        try
        {
            var header = new SaveHeader
            {
                saveName = game.saveName, savedAtIso = game.savedAtIso,
                summary = game.summary, formatVersion = game.formatVersion
            };
            byte[] head = Utf8.GetBytes(JsonUtility.ToJson(header, false));

            using (var ms = new MemoryStream(raw.Length / 3 + head.Length + 64))
            {
                ms.Write(Magic, 0, Magic.Length);
                ms.WriteByte(ContainerVersion);
                WriteInt32LE(ms, head.Length);
                ms.Write(head, 0, head.Length);
                using (var gz = new GZipStream(ms, System.IO.Compression.CompressionLevel.Optimal, true))
                    gz.Write(raw, 0, raw.Length);
                byte[] packed = ms.ToArray();

                // Never trade the player's game for a smaller file: read it back and compare.
                if (!BytesEqual(Inflate(packed, PrefixLength + head.Length), raw))
                {
                    Debug.LogWarning("Save compression did not round-trip; writing uncompressed JSON instead.");
                    return raw;
                }
                return packed;
            }
        }
        catch (System.Exception e)
        {
            Debug.LogWarning($"Save compression failed ({e.Message}); writing uncompressed JSON instead.");
            return raw;
        }
    }

    static bool IsContainer(byte[] b)
        => b != null && b.Length >= PrefixLength &&
           b[0] == Magic[0] && b[1] == Magic[1] && b[2] == Magic[2] && b[3] == Magic[3];

    static bool IsGZip(byte[] b) => b != null && b.Length >= 2 && b[0] == 0x1F && b[1] == 0x8B;

    /// The full SaveGame JSON from a file's bytes, whichever format it is in.
    static string ReadJson(byte[] bytes)
    {
        if (IsContainer(bytes))
        {
            if (bytes[4] != ContainerVersion)
                throw new InvalidDataException($"save container version {bytes[4]} is newer than this build reads ({ContainerVersion})");
            int headLen = ReadInt32LE(bytes, 5);
            if (headLen < 0 || headLen > MaxHeaderBytes || PrefixLength + headLen > bytes.Length)
                throw new InvalidDataException("save header is corrupt");
            return Utf8.GetString(Inflate(bytes, PrefixLength + headLen));
        }
        if (IsGZip(bytes)) return Utf8.GetString(Inflate(bytes, 0));
        // An uncompressed save from before 2026-12-18: decoded as File.ReadAllText did (UTF-8, BOM honoured).
        using (var reader = new StreamReader(new MemoryStream(bytes), Encoding.UTF8, true))
            return reader.ReadToEnd();
    }

    /// Just enough JSON for a SaveHeader: the container's uncompressed header when there is one, so the
    /// menu never inflates a galaxy to show a date; an old plain-JSON save is read whole, as before.
    static string ReadHeaderJson(string file)
    {
        using (var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var prefix = new byte[PrefixLength];
            int got = ReadFully(fs, prefix, PrefixLength);
            if (got == PrefixLength && IsContainer(prefix) && prefix[4] == ContainerVersion)
            {
                int headLen = ReadInt32LE(prefix, 5);
                if (headLen < 0 || headLen > MaxHeaderBytes) throw new InvalidDataException("save header is corrupt");
                var head = new byte[headLen];
                if (ReadFully(fs, head, headLen) != headLen) throw new InvalidDataException("save header is truncated");
                return Utf8.GetString(head);
            }
        }
        return ReadJson(File.ReadAllBytes(file));
    }

    static byte[] Inflate(byte[] bytes, int offset)
    {
        using (var src = new MemoryStream(bytes, offset, bytes.Length - offset, false))
        using (var gz = new GZipStream(src, CompressionMode.Decompress))
        using (var dst = new MemoryStream(bytes.Length * 4))
        {
            gz.CopyTo(dst);
            return dst.ToArray();
        }
    }

    static int ReadFully(Stream s, byte[] buf, int count)
    {
        int total = 0;
        while (total < count)
        {
            int n = s.Read(buf, total, count - total);
            if (n <= 0) break;
            total += n;
        }
        return total;
    }

    static void WriteInt32LE(Stream s, int v)
    {
        s.WriteByte((byte)v); s.WriteByte((byte)(v >> 8)); s.WriteByte((byte)(v >> 16)); s.WriteByte((byte)(v >> 24));
    }

    static int ReadInt32LE(byte[] b, int at) => b[at] | (b[at + 1] << 8) | (b[at + 2] << 16) | (b[at + 3] << 24);

    static bool BytesEqual(byte[] a, byte[] b)
    {
        if (a == null || b == null || a.Length != b.Length) return false;
        for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
        return true;
    }
}
