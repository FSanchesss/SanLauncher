using System.IO;
using System.IO.Compression;
using System.Text;

namespace SanLauncher.Core;

/// <summary>A save container as VIctory keeps it: newest committed version only.</summary>
public sealed record LocalSave(string Name, string Title, DateTime Modified, long Size, string Folder);

/// <summary>
/// VIctory's XGameSave layout (crates/victory-hle/src/modules/xgamesave.rs):
/// &lt;provider&gt;\&lt;safe name&gt;~&lt;FNV-1a 64 of the exact name&gt;\v&lt;N&gt;\{0,1,...,manifest}.
/// The manifest holds length-prefixed (u32 LE) strings: name, display name, blob names;
/// blob i is the file "i". The highest committed vN is the container.
/// </summary>
public static class SaveStore
{
    public const string DataBlob = "Save Game Data";
    public const string HeaderBlob = "Save Game Header";

    public static string ContainerFolderName(string name)
    {
        ulong h = 0xcbf29ce484222325;
        foreach (var b in Encoding.UTF8.GetBytes(name)) h = (h ^ b) * 0x100000001b3;
        // Same as VIctory's file_name(): ASCII letters, digits, '-' and '_' kept, every other
        // byte as %XX; cut to 100 characters.
        var safe = new StringBuilder();
        foreach (var b in Encoding.UTF8.GetBytes(name))
        {
            if (b is >= (byte)'A' and <= (byte)'Z' or >= (byte)'a' and <= (byte)'z' or >= (byte)'0' and <= (byte)'9' or (byte)'-' or (byte)'_')
                safe.Append((char)b);
            else
                safe.Append('%').Append(b.ToString("X2"));
        }
        var readable = safe.Length > 100 ? safe.ToString(0, 100) : safe.ToString();
        return $"{readable}~{h:x16}";
    }

    public static byte[] Manifest(string name, string display, IEnumerable<string> blobs)
    {
        using var ms = new MemoryStream();
        foreach (var s in new[] { name, display }.Concat(blobs))
        {
            var b = Encoding.UTF8.GetBytes(s);
            ms.Write(BitConverter.GetBytes((uint)b.Length));
            ms.Write(b);
        }
        return ms.ToArray();
    }

    public static List<string>? ParseManifest(byte[] bytes)
    {
        var out_ = new List<string>();
        int at = 0;
        while (at < bytes.Length)
        {
            if (at + 4 > bytes.Length) return null;
            var len = (int)BitConverter.ToUInt32(bytes, at);
            at += 4;
            if (len < 0 || at + len > bytes.Length) return null;
            out_.Add(Encoding.UTF8.GetString(bytes, at, len));
            at += len;
        }
        return out_.Count >= 2 ? out_ : null;
    }

    static int VersionNumber(string folder)
    {
        var n = Path.GetFileName(folder);
        return n.Length > 1 && n[0] == 'v' && int.TryParse(n.AsSpan(1), out var v) && v > 0 && $"v{v}" == n ? v : 0;
    }

    static string? Newest(string containerDir) =>
        Directory.EnumerateDirectories(containerDir)
            .Where(d => VersionNumber(d) > 0 && File.Exists(Path.Combine(d, "manifest")))
            .OrderByDescending(VersionNumber)
            .FirstOrDefault();

    /// <summary>A story slot's newest version on this PC: its "Save Game Data" and "Save Game Header".</summary>
    public static (byte[] Data, byte[] Header)? ReadStory(Settings s, string slot)
    {
        var provider = Paths.ProviderDir(s);
        if (!Directory.Exists(provider)) return null;
        var dirs = Directory.EnumerateDirectories(provider, slot + "~*").ToList();
        if (dirs.Count != 1) return null;
        var v = Newest(dirs[0]);
        if (v == null) return null;
        var names = ParseManifest(File.ReadAllBytes(Path.Combine(v, "manifest")));
        if (names == null) return null;
        var blobs = names.Skip(2).ToList();
        int di = blobs.IndexOf(DataBlob), hi = blobs.IndexOf(HeaderBlob);
        if (di < 0 || hi < 0) return null;
        return (File.ReadAllBytes(Path.Combine(v, di.ToString())), File.ReadAllBytes(Path.Combine(v, hi.ToString())));
    }

    /// <summary>The title the game wrote into a save header (UTF-16 from byte 0x24), if any.</summary>
    public static string HeaderTitle(byte[] header)
    {
        if (header.Length < 0x26) return "";
        var end = 0x24;
        while (end + 1 < header.Length && (header[end] != 0 || header[end + 1] != 0)) end += 2;
        try { return Encoding.Unicode.GetString(header, 0x24, end - 0x24).Trim(); } catch { return ""; }
    }

    public static List<LocalSave> List(Settings s)
    {
        var result = new List<LocalSave>();
        var provider = Paths.ProviderDir(s);
        if (!Directory.Exists(provider)) return result;
        foreach (var c in Directory.EnumerateDirectories(provider))
        {
            try
            {
                var v = Newest(c);
                if (v == null) continue;
                var names = ParseManifest(File.ReadAllBytes(Path.Combine(v, "manifest")));
                if (names == null) continue;
                var blobs = names.Skip(2).ToList();
                var title = "";
                var hi = blobs.IndexOf(HeaderBlob);
                if (hi >= 0 && File.Exists(Path.Combine(v, hi.ToString())))
                    title = HeaderTitle(File.ReadAllBytes(Path.Combine(v, hi.ToString())));
                var files = Enumerable.Range(0, blobs.Count).Select(i => new FileInfo(Path.Combine(v, i.ToString()))).Where(f => f.Exists).ToList();
                result.Add(new LocalSave(names[0], title, files.Count > 0 ? files.Max(f => f.LastWriteTime) : Directory.GetLastWriteTime(v),
                    files.Sum(f => f.Length), c));
            }
            catch { }
        }
        // Story slots first (SARC...), newest first; then the profile and settings.
        return result
            .OrderBy(x => x.Name.StartsWith("SARC", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .ThenByDescending(x => x.Modified)
            .ToList();
    }

    /// <summary>Zips the whole saves root (every user and provider) into the backups folder.</summary>
    public static string? Backup(Settings s, string reason)
    {
        var root = Paths.SavesRoot(s);
        if (!Directory.Exists(root) || !Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).Any()) return null;
        var zip = Path.Combine(Paths.BackupDir, $"saves-{DateTime.Now:yyyyMMdd-HHmmss}-{reason}.zip");
        ZipFile.CreateFromDirectory(root, zip, CompressionLevel.Optimal, includeBaseDirectory: false);
        return zip;
    }

    /// <summary>Replaces the saves root with a backup's contents (after backing up what is there).</summary>
    public static string? Restore(Settings s, string zip)
    {
        var before = Backup(s, "before-restore");
        var root = Paths.SavesRoot(s);
        var staged = root + ".restore";
        if (Directory.Exists(staged)) Directory.Delete(staged, true);
        ZipFile.ExtractToDirectory(zip, staged);
        if (Directory.Exists(root)) Directory.Delete(root, true);
        Directory.Move(staged, root);
        return before;
    }

    /// <summary>
    /// Writes a container as VIctory would commit it: a new vN above every existing one,
    /// staged as vN.new and renamed. Older versions are removed afterwards; if Windows refuses
    /// that, the new version still wins (VIctory reads the highest).
    /// </summary>
    public static void WriteContainer(Settings s, string name, string display, IReadOnlyList<(string Blob, byte[] Data)> blobs)
    {
        var provider = Paths.ProviderDir(s);
        var dir = Path.Combine(provider, ContainerFolderName(name));
        Directory.CreateDirectory(dir);
        var existing = Directory.EnumerateDirectories(dir).Select(VersionNumber).Where(n => n > 0).ToList();
        var next = (existing.Count == 0 ? 0 : existing.Max()) + 1;
        var staged = Path.Combine(dir, $"v{next}.new");
        if (Directory.Exists(staged)) Directory.Delete(staged, true);
        Directory.CreateDirectory(staged);
        for (int i = 0; i < blobs.Count; i++) File.WriteAllBytes(Path.Combine(staged, i.ToString()), blobs[i].Data);
        File.WriteAllBytes(Path.Combine(staged, "manifest"), Manifest(name, display, blobs.Select(b => b.Blob)));
        Directory.Move(staged, Path.Combine(dir, $"v{next}"));
        foreach (var old in existing)
        {
            try { Directory.Delete(Path.Combine(dir, $"v{old}"), true); } catch { }
        }
    }
}
