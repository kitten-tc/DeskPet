using System.Drawing;
using System.Drawing.Imaging;
using System.Text;

namespace DeskPet;

/// <summary>
/// 形象包的"体检 + 补零件"工具：DeskPet.exe --build-skin &lt;包目录&gt;
///
/// 做四件事，都是为了解决"换形象时那些零零碎碎要手动补"的问题：
///   1. 按包里现有的图片，把 skin.json 补全 / 规范化（没有就生成，缺字段就用默认值填上）；
///   2. 核对每张图：四张整图的尺寸、八套序列帧的张数和尺寸，对不上直接点名；
///   3. 核对脚底：人物最低点到不到 skin.json 写的脚底高度、左右重心偏不偏；
///   4. 用正面图按 skin.json 的裁切框重新生成 icon.png（托盘头像）。
/// 眼睛贴片需要按图找人脸，交给 素材\眼睛\build_eyes.py（同一套算法，改个输出目录就能给新包用）。
/// </summary>
internal static class SkinTool
{
    public static string Build(string directory)
    {
        var report = new StringBuilder();
        string full = Path.GetFullPath(directory);
        string id = new DirectoryInfo(full).Name;
        report.AppendLine("形象包：" + full);

        SkinDefinition skin = SkinDefinition.LoadFrom(full, id);
        skin.Save(Path.Combine(full, "skin.json"));
        report.AppendLine("已写出 skin.json（缺的字段用内置形象的数补上了）");
        report.AppendLine();

        bool ok = true;

        // ── 四张整图 ──
        report.AppendLine("【四视角整图】应为 " + skin.ViewCanvasWidth + "×" + skin.ViewCanvasHeight);
        string[] views = { "front", "three_quarter", "side", "back" };
        foreach (string name in views)
        {
            string path = Path.Combine(full, "oc4", name + ".png");
            if (!File.Exists(path))
            {
                report.AppendLine("  ✗ 缺 oc4\\" + name + ".png");
                ok = false;
                continue;
            }

            using var bmp = new Bitmap(path);
            if (bmp.Width != skin.ViewCanvasWidth || bmp.Height != skin.ViewCanvasHeight)
            {
                report.AppendLine($"  ✗ oc4\\{name}.png 是 {bmp.Width}×{bmp.Height}，不对");
                ok = false;
            }
            else
            {
                report.AppendLine("  ✓ oc4\\" + name + ".png");
            }
        }

        // ── 脚底对齐（拿正面图量）──
        string frontPath = Path.Combine(full, "oc4", "front.png");
        if (File.Exists(frontPath) && MeasureFoot(frontPath, out float bottomY, out float centerX))
        {
            float dy = bottomY - skin.ViewFootY;
            report.AppendLine($"  脚底：最低一行 y={bottomY:0}（应≈{skin.ViewFootY:0}）");
            if (MathF.Abs(dy) > 3f)
            {
                report.AppendLine($"  ! 人物没有贴着 skin.json 写的脚底，差 {dy:0} 像素；落地会悬空或者陷进去");
                ok = false;
            }

            float dx = centerX - skin.ViewFootX;
            report.AppendLine($"  左右重心：x={centerX:0}（应={skin.ViewFootX:0}）");
            if (MathF.Abs(dx) > 8f)
            {
                report.AppendLine($"  ! 左右重心偏了 {dx:0} 像素；转身、镜像会和脚底对不上");
                ok = false;
            }
        }

        report.AppendLine();

        // ── 八套序列帧 ──
        report.AppendLine("【序列帧】");
        foreach (SkinFrameSet set in skin.Sets)
        {
            int found = 0;
            int wrongSize = 0;
            for (int i = 0; i < set.Count; i++)
            {
                string path = Path.Combine(full, set.Folder, set.Prefix + i + ".png");
                if (!File.Exists(path))
                {
                    break;
                }

                using var bmp = new Bitmap(path);
                if (bmp.Width != skin.FrameCanvasWidth || bmp.Height != skin.FrameCanvasHeight)
                {
                    wrongSize++;
                }

                found++;
            }

            string line = $"  {set.Kind,-10} {set.Folder}\\{set.Prefix}*  找到 {found}/{set.Count} 张，一轮 {set.CycleSeconds:0.###} 秒";
            if (found == 0)
            {
                report.AppendLine(line + "  → 缺这套，程序会退回静态四视图");
            }
            else
            {
                report.AppendLine(line);
                if (found < set.Count)
                {
                    report.AppendLine("    ! 张数不够，循环会变短");
                }

                if (wrongSize > 0)
                {
                    report.AppendLine($"    ✗ 其中 {wrongSize} 张不是 {skin.FrameCanvasWidth}×{skin.FrameCanvasHeight}");
                    ok = false;
                }
            }
        }

        report.AppendLine();

        // ── 眼睛贴片 ──
        report.AppendLine("【眼神跟随贴片】");
        int eyeCount = File.Exists(Path.Combine(full, "eye", "front_base.png")) ? 1 : 0;
        int idleEyeCount = 0;
        SkinFrameSet? idleSet = skin.FrameSet("idle");
        int idleFrames = Math.Min(idleSet?.Count ?? 0, CountFrames(full, idleSet));
        for (int i = 0; i < idleFrames; i++)
        {
            if (File.Exists(Path.Combine(full, "eye", $"idle_{i}_base.png")))
            {
                idleEyeCount++;
            }
        }

        report.AppendLine($"  正面：{(eyeCount > 0 ? "有" : "缺（正面眼珠不会跟着动）")}");
        report.AppendLine($"  待机：{idleEyeCount}/{idleFrames} 帧有");
        if (eyeCount == 0 || idleEyeCount < idleFrames)
        {
            report.AppendLine("  → 跑 python 素材\\眼睛\\build_eyes.py 可以按正面图重新抠一套（脚本里把输出目录指到这个包）");
        }

        // ── 托盘头像 ──
        report.AppendLine();
        report.AppendLine("【托盘头像】");
        if (File.Exists(frontPath))
        {
            try
            {
                WriteIcon(skin, frontPath, Path.Combine(full, "icon.png"));
                report.AppendLine($"  ✓ 已按裁切框（{skin.TrayCropX},{skin.TrayCropY},{skin.TrayCropSize}）重新生成 icon.png");
            }
            catch (Exception ex)
            {
                report.AppendLine("  ✗ 生成 icon.png 失败：" + ex.Message);
                ok = false;
            }
        }

        report.AppendLine();
        report.AppendLine(ok ? "结论：这个包能直接用。" : "结论：还有问题，先按上面的 ✗ / ! 改完再用。");
        return report.ToString();
    }

    private static int CountFrames(string directory, SkinFrameSet? set)
    {
        if (set == null)
        {
            return 0;
        }

        int n = 0;
        for (int i = 0; i < set.Count; i++)
        {
            if (!File.Exists(Path.Combine(directory, set.Folder, set.Prefix + i + ".png")))
            {
                break;
            }

            n++;
        }

        return n;
    }

    /// <summary>量一下人物最低点到哪儿、脚那一段的左右重心在哪（都在像素坐标里）。</summary>
    internal static bool MeasureFoot(string path, out float bottomY, out float centerX)
    {
        bottomY = 0f;
        centerX = 0f;
        using var bmp = new Bitmap(path);
        int w = bmp.Width;
        int h = bmp.Height;
        BitmapData data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            var row = new byte[data.Stride];
            int last = -1;
            for (int y = h - 1; y >= 0; y--)
            {
                System.Runtime.InteropServices.Marshal.Copy(IntPtr.Add(data.Scan0, y * data.Stride), row, 0, data.Stride);
                for (int x = 0; x < w; x++)
                {
                    if (row[x * 4 + 3] > 24)
                    {
                        last = y;
                        break;
                    }
                }

                if (last >= 0)
                {
                    break;
                }
            }

            if (last < 0)
            {
                return false;
            }

            bottomY = last;

            // 脚那一段（最低点往上 6% 身高）的 alpha 加权中心
            int band = Math.Max(4, (int)((last + 1) * 0.06f));
            double sum = 0, weight = 0;
            for (int y = Math.Max(0, last - band); y <= last; y++)
            {
                System.Runtime.InteropServices.Marshal.Copy(IntPtr.Add(data.Scan0, y * data.Stride), row, 0, data.Stride);
                for (int x = 0; x < w; x++)
                {
                    int a = row[x * 4 + 3];
                    if (a == 0)
                    {
                        continue;
                    }

                    sum += x * a;
                    weight += a;
                }
            }

            centerX = weight > 0 ? (float)(sum / weight) : w * 0.5f;
            return true;
        }
        finally
        {
            bmp.UnlockBits(data);
        }
    }

    internal static void WriteIcon(SkinDefinition skin, string frontPath, string outPath)
    {
        using var front = new Bitmap(frontPath);
        int side = Math.Max(16, skin.TrayIconSize);
        using var icon = new Bitmap(side, side, PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(icon))
        {
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
            g.Clear(Color.Transparent);
            int crop = Math.Max(8, skin.TrayCropSize);
            g.DrawImage(front, new Rectangle(0, 0, side, side), skin.TrayCropX, skin.TrayCropY, crop, crop, GraphicsUnit.Pixel);
        }

        icon.Save(outPath, ImageFormat.Png);
    }
}
