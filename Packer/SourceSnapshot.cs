using System.Security.Cryptography;
using System.Text.Json;

namespace Packer;

/// <summary>
/// 一次打包留下的源码快照：受跟踪文件的相对路径 + SHA256。
/// 下次打包拿当前快照和上一份 manifest 对比，得出新增 / 改动 / 删除清单。
/// </summary>
internal sealed class SourceSnapshot
{
    public string Version { get; set; } = "";

    public string CreatedAt { get; set; } = "";

    public Dictionary<string, string> Files { get; set; } = new();

    // 受跟踪的扩展名：代码、工程文件、清单、素材图片；bin、obj 一律排除
    private static readonly string[] TrackedExtensions = { ".cs", ".csproj", ".manifest", ".png", ".ico" };

    public static bool IsTracked(string relPath) =>
        TrackedExtensions.Any(ext => relPath.EndsWith(ext, StringComparison.OrdinalIgnoreCase));

    public static SourceSnapshot Build(string projectDir, string version)
    {
        var snap = new SourceSnapshot
        {
            Version = version,
            CreatedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")
        };

        foreach (var file in Directory.EnumerateFiles(projectDir, "*.*", SearchOption.AllDirectories))
        {
            string rel = Path.GetRelativePath(projectDir, file).Replace('\\', '/');
            string[] segments = rel.Split('/');
            if (segments.Any(s => s.Equals("bin", StringComparison.OrdinalIgnoreCase) ||
                                  s.Equals("obj", StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            if (!IsTracked(rel))
            {
                continue;
            }

            snap.Files[rel] = Sha256(file);
        }

        return snap;
    }

    public static string Sha256(string file)
    {
        using var sha = SHA256.Create();
        using var fs = File.OpenRead(file);
        return Convert.ToHexString(sha.ComputeHash(fs)).ToLowerInvariant();
    }

    public void Save(string snapshotDir)
    {
        Directory.CreateDirectory(snapshotDir);
        string json = JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(Path.Combine(snapshotDir, "manifest.json"), json);
    }

    public static SourceSnapshot? Load(string manifestPath)
    {
        if (!File.Exists(manifestPath))
        {
            return null;
        }

        return JsonSerializer.Deserialize<SourceSnapshot>(File.ReadAllText(manifestPath));
    }
}

/// <summary>两份快照的对比结果。</summary>
internal sealed record DiffResult(
    List<string> Added,
    List<string> Changed,
    List<string> Removed,
    bool HasPrevious)
{
    public static DiffResult Compare(SourceSnapshot current, SourceSnapshot? previous)
    {
        var added = new List<string>();
        var changed = new List<string>();
        var removed = new List<string>();

        if (previous is null)
        {
            added.AddRange(current.Files.Keys.OrderBy(k => k, StringComparer.Ordinal));
            return new DiffResult(added, changed, removed, false);
        }

        foreach (var (rel, hash) in current.Files.OrderBy(k => k.Key, StringComparer.Ordinal))
        {
            if (!previous.Files.TryGetValue(rel, out string? oldHash))
            {
                added.Add(rel);
            }
            else if (!string.Equals(oldHash, hash, StringComparison.OrdinalIgnoreCase))
            {
                changed.Add(rel);
            }
        }

        foreach (string rel in previous.Files.Keys.OrderBy(k => k, StringComparer.Ordinal))
        {
            if (!current.Files.ContainsKey(rel))
            {
                removed.Add(rel);
            }
        }

        return new DiffResult(added, changed, removed, true);
    }
}
