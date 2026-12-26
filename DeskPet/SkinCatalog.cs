using System.Drawing;
using System.IO.Compression;

namespace DeskPet;

/// <summary>
/// packs 文件夹里的一个形象包条目：可能是解压好的文件夹，也可能是直接丢进来的 zip。
/// 能用就带着读好的规格，不能用就带着一句能看懂的中文原因。
/// </summary>
public sealed class PackEntry
{
    /// <summary>内部标识：文件夹包就是文件夹名，zip 包是 "zip:文件名"。</summary>
    public string Id { get; init; } = "";

    /// <summary>显示用的名字（包里的 skin.json 写了就用它，没写就用文件夹名）。</summary>
    public string Name { get; init; } = "";

    /// <summary>菜单里显示的名字：包里写的是"银瞳"、文件夹却叫别的，就把文件夹名带上，免得两个包分不清。</summary>
    public string DisplayName
    {
        get
        {
            string text = Name;
            if (IsZip)
            {
                string file = Path.GetFileNameWithoutExtension(SourcePath);
                if (!string.Equals(Name, file, StringComparison.OrdinalIgnoreCase))
                {
                    text = Name + "（" + file + "）";
                }

                return text + "（zip）";
            }

            return string.Equals(Name, Id, StringComparison.OrdinalIgnoreCase) ? text : text + "（" + Id + "）";
        }
    }

    /// <summary>原始位置（文件夹或 zip 文件的路径）。</summary>
    public string SourcePath { get; init; } = "";

    public bool IsZip { get; init; }

    /// <summary>真正读图的目录（zip 是解压后的缓存目录）。</summary>
    public string? Directory { get; init; }

    /// <summary>不能用时的中文原因，能用时为 null。</summary>
    public string? Error { get; init; }

    public SkinDefinition? Skin { get; init; }

    public bool Usable => Skin != null && Error == null;
}

/// <summary>
/// 形象包的"货架"：扫描 exe 旁边的 packs 目录，谁能用、叫什么名字、为什么不能用。
/// 目录（解压好的包）和 zip（直接丢进来的压缩包）都认，zip 会解到本机缓存里再读。
/// </summary>
public static class SkinCatalog
{
    /// <summary>现在正在用的那个形象。全程序只有这一份。</summary>
    public static SkinDefinition Current { get; private set; } = BuiltIn();

    /// <summary>形象包放哪儿：exe 同级的 packs 文件夹。</summary>
    public static string Root => Path.Combine(AppContext.BaseDirectory, "packs");

    /// <summary>zip 解压缓存放哪儿，按顺序试；哪处能写就用哪处。</summary>
    private static string[] CacheRoots
    {
        get
        {
            var roots = new List<string> { Path.Combine(Root, ".cache") };
            try
            {
                roots.Add(Path.Combine(Path.GetTempPath(), "DeskPetPacks"));
            }
            catch
            {
                // 拿不到临时目录就算了
            }

            try
            {
                roots.Add(Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DeskPet", "packcache"));
            }
            catch
            {
                // 拿不到用户目录就算了
            }

            return roots.ToArray();
        }
    }

    public static void SetCurrent(SkinDefinition skin) => Current = skin;

    /// <summary>内置形象（编译进 exe 的那套），也是所有数字的默认值。</summary>
    public static SkinDefinition BuiltIn()
    {
        SkinDefinition skin = SkinDefinition.CreateDefault();
        skin.Id = "builtin";
        skin.Name = "内置形象";
        return skin;
    }

    /// <summary>有没有 oc4（四视角整图）这一层文件夹。判断一个目录算不算形象包就看这个；
    /// 里面少几张图由体检去说，不在这里判死。</summary>
    public static bool LooksLikePack(string directory) => Directory.Exists(Path.Combine(directory, "oc4"));

    /// <summary>上次扫出来的清单 + 时间。控制面板每 250 毫秒问一遍，不能每次都去翻 150 个文件。</summary>
    private static List<PackEntry>? _cache;
    private static double _cacheAt;
    private const double CacheSeconds = 1.5;

    /// <summary>列出 packs 里的所有包（含不能用的，带上原因），按名字排。
    /// 1.5 秒内的重复调用直接给上次的结果；<paramref name="force"/> = true 时强制重扫（打开形象菜单时用，刚丢进去的包要立刻出现）。</summary>
    public static List<PackEntry> Discover(bool force = false)
    {
        double now = Environment.TickCount64 / 1000.0;
        if (!force && _cache != null && now - _cacheAt < CacheSeconds)
        {
            return _cache;
        }

        var list = new List<PackEntry>();
        try
        {
            if (!Directory.Exists(Root))
            {
                _cache = list;
                _cacheAt = now;
                return list;
            }

            foreach (string dir in Directory.GetDirectories(Root))
            {
                string name = Path.GetFileName(dir);
                if (name.StartsWith('.'))
                {
                    continue;
                }

                list.Add(OpenFolder(dir, name, isZip: false));
            }

            foreach (string zip in Directory.GetFiles(Root, "*.zip"))
            {
                list.Add(OpenZip(zip));
            }
        }
        catch
        {
            // 目录读不了就当没有外部包，继续用内置的
        }

        list.Sort((a, b) => string.Compare(a.DisplayName, b.DisplayName, StringComparison.CurrentCulture));
        _cache = list;
        _cacheAt = now;
        return list;
    }

    /// <summary>按 id 找包；找不到、或者那个包现在坏了，就用内置（等于没换过）。</summary>
    public static SkinDefinition Resolve(string? id)
    {
        if (!string.IsNullOrWhiteSpace(id))
        {
            foreach (PackEntry entry in Discover())
            {
                if (entry.Usable && string.Equals(entry.Id, id, StringComparison.OrdinalIgnoreCase))
                {
                    return entry.Skin!;
                }
            }
        }

        return BuiltIn();
    }

    /// <summary>直接按路径读一个包（文件夹或者 zip），给 --skin、调试用。读不了就说原因。</summary>
    public static SkinDefinition? LoadFromPath(string path, out string? error)
    {
        error = null;
        if (Directory.Exists(path))
        {
            string? root = FindPackRoot(path, out string? why);
            if (root == null)
            {
                error = why;
                return null;
            }

            return SkinDefinition.LoadFrom(root, new DirectoryInfo(root).Name);
        }

        if (File.Exists(path) && path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
        {
            string? cache = UnpackZip(path, out string? zipError);
            if (cache == null)
            {
                error = zipError;
                return null;
            }

            string? root = FindPackRoot(cache, out string? why);
            if (root == null)
            {
                error = why;
                return null;
            }

            return SkinDefinition.LoadFrom(root, "zip:" + Path.GetFileNameWithoutExtension(path));
        }

        error = "找不到这个形象包：" + path;
        return null;
    }

    /// <summary>一句话报告 packs 里都有什么、能不能用（--check-packs 用，也方便自己核对）。</summary>
    public static string Describe()
    {
        var text = new System.Text.StringBuilder();
        text.AppendLine("形象包目录：" + Root);
        List<PackEntry> list = Discover();
        text.AppendLine("扫到 " + list.Count + " 个包");
        foreach (PackEntry entry in list)
        {
            text.Append("· " + entry.DisplayName + " → ");
            text.AppendLine(entry.Usable ? "能用" : "用不了：" + entry.Error);
        }

        return text.ToString();
    }

    private static PackEntry OpenFolder(string dir, string id, bool isZip, string? displayName = null)
    {
        string? root = FindPackRoot(dir, out string? why);
        if (root == null)
        {
            return new PackEntry
            {
                Id = id,
                Name = displayName ?? id,
                SourcePath = dir,
                IsZip = isZip,
                Error = why ?? "没找到四视角整图"
            };
        }

        try
        {
            SkinDefinition skin = SkinDefinition.LoadFrom(root, id);
            List<string> problems = PackValidator.Check(skin);
            if (problems.Count > 0)
            {
                return new PackEntry
                {
                    Id = id,
                    Name = displayName ?? skin.Name,
                    SourcePath = dir,
                    IsZip = isZip,
                    Directory = root,
                    Skin = skin,
                    Error = string.Join("；", problems)
                };
            }

            return new PackEntry
            {
                Id = id,
                Name = displayName ?? skin.Name,
                SourcePath = dir,
                IsZip = isZip,
                Directory = root,
                Skin = skin
            };
        }
        catch (Exception ex)
        {
            return new PackEntry
            {
                Id = id,
                Name = displayName ?? id,
                SourcePath = dir,
                IsZip = isZip,
                Directory = root,
                Error = "读不了这个包：" + ex.Message
            };
        }
    }

    /// <summary>zip：解到缓存里，再按普通文件夹那套走。</summary>
    private static PackEntry OpenZip(string zipPath)
    {
        string name = Path.GetFileNameWithoutExtension(zipPath);
        string id = "zip:" + name;

        string? cache = UnpackZip(zipPath, out string? error);
        if (cache == null)
        {
            return new PackEntry
            {
                Id = id,
                Name = name,
                SourcePath = zipPath,
                IsZip = true,
                Error = error ?? "zip 解不开"
            };
        }

        PackEntry entry = OpenFolder(cache, id, isZip: true, displayName: name);
        return entry.Usable
            ? entry
            : new PackEntry
            {
                Id = entry.Id,
                Name = entry.Name,
                SourcePath = zipPath,
                IsZip = true,
                Directory = cache,
                Skin = entry.Skin,
                Error = entry.Error
            };
    }

    /// <summary>
    /// 把 zip 解到缓存目录。同一个 zip 没改过就直接用上次解好的（靠大小 + 修改时间判断）。
    /// 解到临时目录再整体换上去，解到一半出错不会留下半个包。
    ///
    /// 缓存位置按顺序试三处：exe 旁边的 packs\.cache（最稳，和包在同一块盘）、系统临时目录、
    /// 用户的 LocalAppData。有的电脑会拦着程序往用户目录里建文件夹，所以不能只认一个地方。
    /// </summary>
    internal static string? UnpackZip(string zipPath, out string? error)
    {
        var info = new FileInfo(zipPath);
        string stamp = info.Length + "|" + info.LastWriteTimeUtc.Ticks;
        string key = SafeName(Path.GetFileNameWithoutExtension(zipPath));

        error = null;
        string? lastWriteError = null;
        foreach (string root in CacheRoots)
        {
            string? cache = UnpackInto(root, zipPath, key, stamp, out string? why, out bool badZip);
            if (cache != null)
            {
                return cache;
            }

            if (badZip)
            {
                // 文件本身就是坏的，换个地方解也一样，别再去试别的盘
                error = why;
                return null;
            }

            lastWriteError = why;
        }

        error = "zip 解不开（可能下载没完成，或者电脑不让写临时文件）：" + lastWriteError;
        return null;
    }

    private static string? UnpackInto(string root, string zipPath, string key, string stamp, out string? error, out bool badZip)
    {
        error = null;
        badZip = false;
        try
        {
            string cache = Path.Combine(root, key);
            string stampFile = Path.Combine(cache, ".deskpet-stamp");
            if (Directory.Exists(cache) && File.Exists(stampFile) && File.ReadAllText(stampFile).Trim() == stamp)
            {
                return cache;
            }

            string temp = cache + ".unpacking";
            if (Directory.Exists(temp))
            {
                Directory.Delete(temp, true);
            }

            Directory.CreateDirectory(temp);
            ZipFile.ExtractToDirectory(zipPath, temp, overwriteFiles: true);

            if (Directory.Exists(cache))
            {
                Directory.Delete(cache, true);
            }

            Directory.Move(temp, cache);
            File.WriteAllText(Path.Combine(cache, ".deskpet-stamp"), stamp);
            return cache;
        }
        catch (InvalidDataException)
        {
            // 压缩包本身不完整 / 根本不是 zip
            badZip = true;
            error = "这个 zip 打不开，文件可能没下载完整（重新下载一份，或者直接丢解压好的文件夹也行）";
            return null;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return null;
        }
    }

    /// <summary>
    /// 找包真正的内容在哪一层：
    ///   · 直接有 oc4 就是它；
    ///   · 外面套了一层文件夹（Windows 右键"压缩文件夹"就是这种）也认；
    ///   · 套两层就是放错层了，直接说清楚，不瞎猜。
    /// </summary>
    private static string? FindPackRoot(string dir, out string? why)
    {
        why = null;
        if (LooksLikePack(dir))
        {
            return dir;
        }

        try
        {
            foreach (string sub in Directory.GetDirectories(dir))
            {
                if (Path.GetFileName(sub).StartsWith('.'))
                {
                    continue;
                }

                if (LooksLikePack(sub))
                {
                    return sub;
                }

                foreach (string deeper in Directory.GetDirectories(sub))
                {
                    if (LooksLikePack(deeper))
                    {
                        why = $"文件夹多套了一层：现在是 {Path.GetFileName(sub)}\\{Path.GetFileName(deeper)}\\oc4，"
                              + $"应该让带 oc4 的那一层（{Path.GetFileName(deeper)}）直接放在包的最外层";
                        return null;
                    }
                }
            }
        }
        catch
        {
            // 读不了目录，往下走给通用提示
        }

        // 图片全摊在最外层：这是新手最容易犯的错，说清楚该按文件夹分开
        if (Directory.GetFiles(dir, "*.png").Length > 0)
        {
            why = "图片直接摊在包的最外层了，要按 oc4、oc_side、oc_idle 这些文件夹分开装";
            return null;
        }

        why = "没找到 oc4 文件夹（四视角整图）——压缩包要直接压这个包的文件夹，里面第一层就是 oc4、oc_side 这些";
        return null;
    }

    private static string SafeName(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return "pack";
        }

        foreach (char bad in Path.GetInvalidFileNameChars())
        {
            name = name.Replace(bad, '_');
        }

        return name;
    }
}

/// <summary>
/// 形象包体检：不是"能不能读"，而是"读出来会不会难看"。
/// 少几张、尺寸不对、文件放错文件夹都在这里说清楚，让换包的人知道下一步改哪儿。
/// </summary>
public static class PackValidator
{
    public static List<string> Check(SkinDefinition skin)
    {
        var problems = new List<string>();
        if (skin.Directory == null)
        {
            return problems;
        }

        string dir = skin.Directory;
        string[] views = { "front", "three_quarter", "side", "back" };

        // ── 四张整图 ──
        foreach (string view in views)
        {
            string path = Path.Combine(dir, "oc4", view + ".png");
            if (!File.Exists(path))
            {
                problems.Add($"少了 oc4\\{view}.png（四视角整图里的 {view}）");
                continue;
            }

            if (!TrySize(path, out int w, out int h))
            {
                problems.Add($"oc4\\{view}.png 打不开（文件可能坏了）");
                continue;
            }

            if (w != skin.ViewCanvasWidth || h != skin.ViewCanvasHeight)
            {
                problems.Add($"oc4\\{view}.png 是 {w}×{h}，应该是 {skin.ViewCanvasWidth}×{skin.ViewCanvasHeight}");
            }
        }

        // ── 文件放错层（放到了包的最外层）──
        if (File.Exists(Path.Combine(dir, "front.png")))
        {
            problems.Add("front.png 放在包的最外层了，四视角整图应该放进 oc4 文件夹");
        }

        foreach (SkinFrameSet set in skin.Sets)
        {
            if (File.Exists(Path.Combine(dir, set.Prefix + "0.png")))
            {
                problems.Add($"{set.Prefix}0.png 放在包的最外层了，这一套应该放进 {set.Folder} 文件夹");
            }
        }

        // ── 八套序列帧 ──
        foreach (SkinFrameSet set in skin.Sets)
        {
            int found = 0;
            int wrongSize = 0;
            string? firstWrong = null;

            for (int i = 0; i < set.Count; i++)
            {
                string path = Path.Combine(dir, set.Folder, set.Prefix + i + ".png");
                if (!File.Exists(path))
                {
                    break;
                }

                found++;
                if (!TrySize(path, out int fw, out int fh)
                    || fw != skin.FrameCanvasWidth || fh != skin.FrameCanvasHeight)
                {
                    wrongSize++;
                    firstWrong ??= $"{set.Folder}\\{set.Prefix}{i}.png";
                }
            }

            if (found > 0 && found < set.Count)
            {
                problems.Add($"{set.Folder} 里只有 {found} 张，一套要 {set.Count} 张（{set.Prefix}0 ~ {set.Prefix}{set.Count - 1}）");
            }

            if (wrongSize > 0)
            {
                problems.Add($"{firstWrong} 尺寸不对，序列帧应该是 {skin.FrameCanvasWidth}×{skin.FrameCanvasHeight}");
            }
        }

        return problems;
    }

    /// <summary>
    /// 只从文件头读宽高，不解码整张图。
    /// 体检要翻一百多张 png，全解码要好几秒，换形象、开面板都会跟着卡。
    /// </summary>
    private static bool TrySize(string path, out int width, out int height)
    {
        width = 0;
        height = 0;
        try
        {
            using FileStream stream = File.OpenRead(path);
            using Image image = Image.FromStream(stream, useEmbeddedColorManagement: false, validateImageData: false);
            width = image.Width;
            height = image.Height;
            return width > 0 && height > 0;
        }
        catch
        {
            return false;
        }
    }
}
