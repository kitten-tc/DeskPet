using System.Drawing;
using System.Drawing.Imaging;
using System.Text;

namespace DeskPet;

/// <summary>
/// 一条命令把"一堆图"装成合规形象包：DeskPet.exe --make-pack &lt;图片文件夹&gt; [包名]
///
/// 规矩只有一条：**要么产出完整的包，要么什么都不产出。**
/// 少图、断号、尺寸不对，一律在动手复制之前查出来，把"缺哪几张"直接点名；
/// 复制过程是先在 packs 里建一个临时目录，全部成功才改名成正式包，
/// 中途出错删掉临时目录，不会在 packs 里留下一个"半个形象"。
///
/// 尺寸从图里自己量：四视角整图多大、脚底在哪、人物多高、序列帧画布多大，
/// 所以画师按自己的画布导出就行，不用先手写 skin.json。
/// 脚本/画师想固定规格，就在源文件夹里放一份写了尺寸的 skin.json，以它为准。
/// </summary>
internal static class PackBuilder
{
    private static readonly (string Kind, string Folder, string Prefix, float Cycle)[] Sets =
    {
        ("walk", "oc_side", "cycle_", 1.044f),
        ("idle", "oc_idle", "idle_", 1.583f),
        ("lift", "oc_lift", "lift_", 1.625f),
        ("walk_front", "oc_walk_front", "wfront_", 1.0f),
        ("walk_back", "oc_walk_back", "wback_", 1.25f),
        ("climb", "oc_climb", "climb_", 1.292f),
        ("sit", "oc_sit", "sit_", 1.05f),
        ("pat", "oc_pat", "pat_", 1.63f)
    };

    private static readonly string[] Views = { "front", "three_quarter", "side", "back" };

    /// <summary>跑一次打包。返回 0 = 成功产出，1 = 失败（一个文件都没生成）。</summary>
    public static int Build(string sourceArg, string? targetName, bool force, out string report)
    {
        var log = new StringBuilder();
        try
        {
            return Run(sourceArg, targetName, force, log, out report);
        }
        catch (Exception ex)
        {
            log.AppendLine("打包失败：" + ex.Message);
            log.AppendLine("（没有生成任何东西，packs 里原样没动）");
            report = log.ToString();
            return 1;
        }
    }

    private static int Run(string sourceArg, string? targetName, bool force, StringBuilder log, out string report)
    {
        string source = Path.GetFullPath(sourceArg.Trim().Trim('"'));
        log.AppendLine("图片来源：" + source);

        string? root = FindSourceRoot(source, out string? rootError);
        if (root == null)
        {
            log.AppendLine("打包失败：" + rootError);
            log.AppendLine("（没有生成任何东西）");
            report = log.ToString();
            return 1;
        }

        string name = CleanName(string.IsNullOrWhiteSpace(targetName) ? new DirectoryInfo(root).Name : targetName!);
        string dest = Path.Combine(SkinCatalog.Root, name);
        if (Directory.Exists(dest) && !force)
        {
            log.AppendLine("打包失败：packs 里已经有叫「" + name + "」的包了。");
            log.AppendLine("换个名字：DeskPet.exe --make-pack \"" + root + "\" 新名字");
            log.AppendLine("（想覆盖就加 --force，但那样会删掉原来的包，想清楚再用）");
            report = log.ToString();
            return 1;
        }

        // ── 规格：源里有 skin.json 就用它；没有就从图里量 ──
        SkinDefinition spec;
        bool fromJson = File.Exists(Path.Combine(root, "skin.json"));
        var problems = new List<string>();

        if (fromJson)
        {
            spec = SkinDefinition.LoadFrom(root, name);
            log.AppendLine("规格：按源文件夹里的 skin.json（" + spec.ViewCanvasWidth + "×" + spec.ViewCanvasHeight + "）");
        }
        else
        {
            spec = MeasureSpec(root, problems);
            log.AppendLine("规格：从图里量出来的（" + spec.ViewCanvasWidth + "×" + spec.ViewCanvasHeight
                + "，人物高 " + spec.ContentHeight.ToString("0") + "）");
        }

        // ── 逐张核对 ──
        log.AppendLine();
        log.AppendLine("【核对】");
        int viewOk = 0;
        foreach (string view in Views)
        {
            string path = Path.Combine(root, "oc4", view + ".png");
            if (!File.Exists(path))
            {
                problems.Add("少了 oc4\\" + view + ".png（四视角整图，一张都不能少）");
                continue;
            }

            if (!TrySize(path, out int w, out int h))
            {
                problems.Add("oc4\\" + view + ".png 打不开（文件可能坏了）");
                continue;
            }

            if (w != spec.ViewCanvasWidth || h != spec.ViewCanvasHeight)
            {
                problems.Add($"oc4\\{view}.png 是 {w}×{h}，四张要一样大，按 {spec.ViewCanvasWidth}×{spec.ViewCanvasHeight} 导出");
                continue;
            }

            viewOk++;
        }

        log.AppendLine("  四视角整图：" + viewOk + "/4");

        // 每套帧：模板里写了张数就按模板，没写就按文件实际连续张数
        var plan = new List<(SkinFrameSet Set, List<string> Files)>();
        int totalFrames = 0;
        foreach ((string kind, string folder, string prefix, float cycle) in Sets)
        {
            string dir = Path.Combine(root, folder);
            var files = new List<string>();
            var indices = new SortedSet<int>();

            if (Directory.Exists(dir))
            {
                // 把这一套的文件名里的编号全抓出来（不管中间断没断），后面按"最大编号 + 1"核对，
                // 这样"0~4 有、5 没了、6 还在"会被点名，而不是悄悄当成只有 5 张。
                foreach (string file in Directory.GetFiles(dir, prefix + "*.png"))
                {
                    string tail = Path.GetFileNameWithoutExtension(file).Substring(prefix.Length);
                    if (int.TryParse(tail, out int index) && index >= 0)
                    {
                        indices.Add(index);
                    }
                }
            }

            int count = 0;
            while (indices.Contains(count))
            {
                count++;
            }

            SkinFrameSet? declared = fromJson ? spec.FrameSet(kind) : null;
            int want = declared?.Count ?? (indices.Count == 0 ? 0 : indices.Max + 1);
            if (want <= 0)
            {
                continue;
            }

            int badSize = 0;
            string? badName = null;
            for (int i = 0; i < want; i++)
            {
                string path = Path.Combine(dir, prefix + i + ".png");
                if (!File.Exists(path))
                {
                    problems.Add($"{folder} 少了 {prefix}{i}.png（这一套要 {want} 张，{prefix}0 ~ {prefix}{want - 1}）");
                    continue;
                }

                if (!TrySize(path, out int fw, out int fh))
                {
                    problems.Add($"{folder}\\{prefix}{i}.png 打不开（文件可能坏了）");
                    continue;
                }

                if (fw != spec.FrameCanvasWidth || fh != spec.FrameCanvasHeight)
                {
                    badSize++;
                    badName ??= $"{folder}\\{prefix}{i}.png 是 {fw}×{fh}";
                    continue;
                }

                files.Add(path);
            }

            if (badSize > 0)
            {
                problems.Add($"{badName}，序列帧要统一 {spec.FrameCanvasWidth}×{spec.FrameCanvasHeight}（这套里还有 {badSize} 张不对）");
            }

            // 断号（0..5 之后又冒出一张 7.png）：说明导出时漏了一张，别猜
            if (declared == null && indices.Count > 0 && count < indices.Max + 1)
            {
                problems.Add($"{folder} 里 {prefix}{count}.png 没了，但后面还有 {prefix}{indices.Max}.png —— 中间断了号");
            }

            SkinFrameSet set = new()
            {
                Kind = kind,
                Folder = folder,
                Prefix = prefix,
                Count = files.Count,
                CycleSeconds = declared?.CycleSeconds > 0.01f ? declared!.CycleSeconds : cycle,
                MirrorByFacing = declared?.MirrorByFacing ?? (kind is "walk" or "climb"),
                EyeLayers = declared?.EyeLayers ?? kind == "idle"
            };

            if (files.Count > 0)
            {
                plan.Add((set, files));
                totalFrames += files.Count;
                log.AppendLine($"  {folder}：{files.Count} 张" + (declared == null ? "（按实际张数）" : "（和 skin.json 一致）"));
            }
            else
            {
                log.AppendLine($"  {folder}：没有（这套动作包不带，程序会自己降级）");
            }
        }

        if (!plan.Any(p => p.Set.Kind == "walk"))
        {
            problems.Add("oc_side 里一张走路帧都没有 —— 走路是程序唯一的保底动作，这一套必须有");
        }

        if (problems.Count > 0)
        {
            log.AppendLine();
            log.AppendLine("打包失败，缺这些 / 这些不对：");
            foreach (string problem in problems.Take(24))
            {
                log.AppendLine("  ✗ " + problem);
            }

            if (problems.Count > 24)
            {
                log.AppendLine("  …另外还有 " + (problems.Count - 24) + " 处");
            }

            log.AppendLine();
            log.AppendLine("（没有生成任何东西，packs 里原样没动。改完图再跑一次同一条命令就行）");
            report = log.ToString();
            return 1;
        }

        // ── 开始组装：先建临时目录，全成功才改成正式名字 ──
        Directory.CreateDirectory(SkinCatalog.Root);
        string staging = Path.Combine(SkinCatalog.Root, ".building-" + name + "-" + Guid.NewGuid().ToString("N")[..6]);
        try
        {
            Directory.CreateDirectory(staging);
            Directory.CreateDirectory(Path.Combine(staging, "oc4"));
            foreach (string view in Views)
            {
                File.Copy(Path.Combine(root, "oc4", view + ".png"), Path.Combine(staging, "oc4", view + ".png"), true);
            }

            foreach ((SkinFrameSet set, List<string> files) in plan)
            {
                string dir = Path.Combine(staging, set.Folder);
                Directory.CreateDirectory(dir);
                for (int i = 0; i < files.Count; i++)
                {
                    File.Copy(files[i], Path.Combine(dir, set.Prefix + i + ".png"), true);
                }
            }

            // 眼神贴片是加分项，有就带上，没有也照样能用
            string eyeSrc = Path.Combine(root, "eye");
            int eyes = 0;
            if (Directory.Exists(eyeSrc))
            {
                string eyeDst = Path.Combine(staging, "eye");
                Directory.CreateDirectory(eyeDst);
                foreach (string file in Directory.GetFiles(eyeSrc, "*.png"))
                {
                    File.Copy(file, Path.Combine(eyeDst, Path.GetFileName(file)), true);
                    eyes++;
                }
            }

            // 规格落盘（Id / 名字都改成新的包名）
            spec.Id = name;
            spec.Name = name;
            spec.Version = string.IsNullOrWhiteSpace(spec.Version) ? "1.0" : spec.Version;
            spec.Directory = staging;
            spec.Sets = plan.Select(p => p.Set).ToList();
            spec.Save(Path.Combine(staging, "skin.json"));

            // 托盘头像：源里自带 icon.png 就用它，否则从正面图裁
            string iconSrc = Path.Combine(root, "icon.png");
            if (File.Exists(iconSrc))
            {
                File.Copy(iconSrc, Path.Combine(staging, "icon.png"), true);
            }
            else
            {
                SkinTool.WriteIcon(spec, Path.Combine(staging, "oc4", "front.png"), Path.Combine(staging, "icon.png"));
            }

            if (Directory.Exists(dest))
            {
                Directory.Delete(dest, true);
            }

            Directory.Move(staging, dest);

            log.AppendLine();
            log.AppendLine("打包成功：" + dest);
            log.AppendLine("  · 四视角整图 4 张");
            log.AppendLine("  · 序列帧 " + totalFrames + " 张，共 " + plan.Count + " 套：" +
                           string.Join("、", plan.Select(p => p.Set.Folder + "(" + p.Set.Count + ")")));
            log.AppendLine("  · 眼神贴片 " + eyes + " 张");
            log.AppendLine("  · skin.json / icon.png 已生成");
            log.AppendLine();
            log.AppendLine("接下来：重启桌宠，右键「形象」或控制面板「形象」里就能看到「" + name + "」。");
            if (!plan.Any(p => p.Set.Kind == "idle"))
            {
                log.AppendLine("提示：没带待机帧，它站着时会用一张静图轻轻呼吸。");
            }

            report = log.ToString();
            return 0;
        }
        catch
        {
            TryDelete(staging);
            throw;
        }
    }

    /// <summary>源目录可能是图片那一层，也可能外面多套了一层文件夹。</summary>
    private static string? FindSourceRoot(string source, out string? error)
    {
        error = null;
        if (!Directory.Exists(source))
        {
            error = "找不到这个文件夹：" + source;
            return null;
        }

        if (Directory.Exists(Path.Combine(source, "oc4")))
        {
            return source;
        }

        try
        {
            foreach (string sub in Directory.GetDirectories(source))
            {
                if (Directory.Exists(Path.Combine(sub, "oc4")))
                {
                    return sub;
                }
            }
        }
        catch
        {
            // 读不了往下给通用提示
        }

        error = "这个文件夹里没有 oc4（四视角整图）—— 请指向放着 oc4、oc_side 这些文件夹的那一层";
        return null;
    }

    /// <summary>从图里量出一套规格：画布多大、脚底在哪、人物多高、序列帧画布多大。</summary>
    private static SkinDefinition MeasureSpec(string root, List<string> problems)
    {
        SkinDefinition spec = SkinDefinition.CreateDefault();
        spec.Sets.Clear();

        string front = Path.Combine(root, "oc4", "front.png");
        if (!File.Exists(front) || !TrySize(front, out int vw, out int vh))
        {
            problems.Add("少了 oc4\\front.png，量不出画布大小和人物身高");
            return spec;
        }

        spec.ViewCanvasWidth = vw;
        spec.ViewCanvasHeight = vh;
        spec.FrameCanvasWidth = vw;
        spec.FrameCanvasHeight = vh;

        if (SkinTool.MeasureFoot(front, out float bottom, out float center))
        {
            spec.ViewFootY = bottom;
            spec.ViewFootX = center;

            if (TryTop(front, out float top) && bottom > top + 10f)
            {
                spec.ContentHeight = bottom - top;
                spec.HeadTopFromFoot = spec.ContentHeight;
                spec.HeadHalfWidth = Math.Max(20f, spec.ContentHeight * 0.19f);
                spec.ZzzX = center + spec.ContentHeight * 0.23f;
                spec.ZzzY = top + spec.ContentHeight * 0.10f;
                spec.HeartX1 = center - spec.ContentHeight * 0.23f;
                spec.HeartX2 = center + spec.ContentHeight * 0.23f;
                spec.HeartX3 = center + spec.ContentHeight * 0.20f;
                spec.HeartY = top + spec.ContentHeight * 0.13f;
            }

            int crop = (int)MathF.Round(Math.Min(vw, spec.ContentHeight) * 0.42f);
            spec.TrayCropSize = Math.Max(32, crop);
            spec.TrayCropX = Math.Max(0, (int)MathF.Round(center - spec.TrayCropSize / 2f));
            spec.TrayCropY = Math.Max(0, (int)MathF.Round(bottom - spec.ContentHeight * 0.96f));
        }
        else
        {
            problems.Add("oc4\\front.png 里一个不透明像素都没有，量不出脚底");
            return spec;
        }

        // 序列帧画布：拿第一套真正存在的帧量，其余各套按它核对
        foreach ((string kind, string folder, string prefix, float cycle) in Sets)
        {
            string dir = Path.Combine(root, folder);
            string first = Path.Combine(dir, prefix + "0.png");
            if (!File.Exists(first) || !TrySize(first, out int fw, out int fh))
            {
                continue;
            }

            spec.FrameCanvasWidth = fw;
            spec.FrameCanvasHeight = fh;
            if (SkinTool.MeasureFoot(first, out float frameBottom, out float frameCenter))
            {
                spec.FrameFootY = frameBottom;
                spec.FrameFootX = frameCenter;
            }

            break;
        }

        return spec;
    }

    /// <summary>人物最高那一行（头顶）。</summary>
    private static bool TryTop(string path, out float top)
    {
        top = 0f;
        try
        {
            using var bmp = new Bitmap(path);
            int w = bmp.Width;
            int h = bmp.Height;
            BitmapData data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                var row = new byte[data.Stride];
                for (int y = 0; y < h; y++)
                {
                    System.Runtime.InteropServices.Marshal.Copy(IntPtr.Add(data.Scan0, y * data.Stride), row, 0, data.Stride);
                    for (int x = 0; x < w; x++)
                    {
                        if (row[x * 4 + 3] > 24)
                        {
                            top = y;
                            return true;
                        }
                    }
                }
            }
            finally
            {
                bmp.UnlockBits(data);
            }
        }
        catch
        {
            // 读不了就当量不到
        }

        return false;
    }

    private static string CleanName(string name)
    {
        name = name.Trim();
        foreach (char bad in Path.GetInvalidFileNameChars())
        {
            name = name.Replace(bad, '_');
        }

        return string.IsNullOrWhiteSpace(name) ? "新形象" : name;
    }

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

    private static void TryDelete(string dir)
    {
        try
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, true);
            }
        }
        catch
        {
            // 删不掉就留着，反正前面带点，不会被当成包
        }
    }
}
