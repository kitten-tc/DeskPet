using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Reflection;
using System.Runtime.InteropServices;

namespace DeskPet;

/// <summary>四个视角。前三个原图都是朝画面左边的，向右时由画师水平翻转。</summary>
internal enum SpriteView
{
    Front = 0,
    ThreeQuarter = 1,
    Side = 2,
    Back = 3
}

/// <summary>
/// 四视角透明立绘，全部是同一套 384×768 画布、脚底重心对齐在 (192, 752)、人物高 720。
///
/// 素材来源优先外部：
///   1. exe 旁边的 assets\oc4\{front,three_quarter,side,back}.png —— 想换皮直接覆盖，不用重编译；
///   2. 编译进 exe 的嵌入资源 —— 单文件发布时靠它。
/// </summary>
internal sealed class SpriteAssets
{
    public const int CanvasWidth = 384;
    public const int CanvasHeight = 768;
    public const float FootX = 192f;
    public const float FootY = 752f;
    public const float ContentHeight = 720f;

    /// <summary>走路序列帧的画布更宽（512），因为迈步时两脚分得比站立图开，384 会切到脚。</summary>
    public const int WalkCanvasWidth = 512;
    public const float WalkFootX = 256f;
    public const float WalkFootY = 752f;

    /// <summary>走路循环帧数（从 24fps 的行走视频里抽的一轮，约 1.04 秒）。</summary>
    private const int WalkFrameCount = 12;

    /// <summary>原地待机循环帧数（正面站立，呼吸 + 眨眼，一轮约 1.58 秒）。</summary>
    private const int IdleFrameCount = 10;

    /// <summary>被拎起来悬空的循环帧数（离地轻晃，一轮约 1.63 秒）。</summary>
    private const int LiftFrameCount = 8;

    /// <summary>正面朝镜头走来 / 背对镜头走开的循环帧数（各一轮 12 帧）。</summary>
    private const int VerticalWalkFrameCount = 12;

    /// <summary>贴左右边框往上爬的循环帧数（一轮约 1.29 秒）。</summary>
    private const int ClimbFrameCount = 12;

    /// <summary>坐秋千的循环帧数（素材自带木板和两根吊绳，一轮约 0.58 秒）。</summary>
    private const int SitFrameCount = 12;

    /// <summary>
    /// 被摸头反应的帧数（40 帧，一轮约 1.63 秒）。
    /// 素材是绿幕视频抽帧 + 光流插帧出来的：视频只有 24fps，直接抽十几帧播起来一顿一顿，
    /// 这里每个输出帧都落在循环里的精确相位上，等于把 39 帧的循环补成了 24fps 的连续动作。
    /// </summary>
    private const int PatFrameCount = 40;

    private static readonly string[] FileNames = { "front", "three_quarter", "side", "back" };

    private static SpriteAssets? _instance;

    public static SpriteAssets Instance => _instance ??= Load();

    /// <summary>按 SpriteView 下标的四张图（32 位预乘 alpha）。</summary>
    public Bitmap[] Images { get; }

    /// <summary>侧身走路序列帧，朝左；缺素材时是空数组，画师会退回"整图晃"。</summary>
    public Bitmap[] WalkFrames { get; }

    /// <summary>正面待机序列帧（呼吸、眨眼），脚底与四视图完全对齐；缺素材时为空数组。</summary>
    public Bitmap[] IdleFrames { get; }

    /// <summary>被拎起悬空序列帧，人物底边比正常站立上浮一点，画出来就是离地的；缺素材时为空数组。</summary>
    public Bitmap[] LiftFrames { get; }

    /// <summary>正面朝镜头走来的步态序列（往屏幕下方走）；缺素材时为空数组。</summary>
    public Bitmap[] WalkFrontFrames { get; }

    /// <summary>背对镜头走开的步态序列（往屏幕上方走）；缺素材时为空数组。</summary>
    public Bitmap[] WalkBackFrames { get; }

    /// <summary>贴边框往上爬的序列帧（朝左，爬右边框时镜像）；缺素材时为空数组。</summary>
    public Bitmap[] ClimbFrames { get; }

    /// <summary>
    /// 坐秋千的序列帧（512 宽）：人和那块木板、两根吊绳一起拍在里面，
    /// 所以画的时候不用再自己画板——缺素材时为空数组，秋千会退回"悬空帧 + 代码画的板"。
    /// </summary>
    public Bitmap[] SitFrames { get; }

    /// <summary>
    /// 被摸头反应的序列帧（512 宽，脚底同样贴 752）：闭眼、脸红、头左右轻晃。
    /// 它和待机帧一样是"正脸正身整层接管"的素材，缺了只是回到"没反应"。
    /// </summary>
    public Bitmap[] PatFrames { get; }

    /// <summary>
    /// 眼神跟随用的两层贴片（384 立绘坐标系）：base 把原来的瞳孔高光补成虹膜，
    /// dots 是瞳孔高光本身。画的时候 base 原地盖、dots 按鼠标方向平移几像素。
    /// 缺素材时为 null，画师就照常只画整图。
    /// </summary>
    public Bitmap? FrontEyeBase { get; }
    public Bitmap? FrontEyeDots { get; }

    /// <summary>待机帧配套的眼层（512 序列帧坐标系），与 <see cref="IdleFrames"/> 一一对应；缺素材时为空数组。</summary>
    public Bitmap[] IdleEyeBase { get; }
    public Bitmap[] IdleEyeDots { get; }

    /// <summary>托盘图标用的正面头像。</summary>
    public Bitmap HeadThumb { get; }

    private SpriteAssets(
        Bitmap[] images,
        Bitmap[] walkFrames,
        Bitmap[] idleFrames,
        Bitmap[] liftFrames,
        Bitmap[] walkFrontFrames,
        Bitmap[] walkBackFrames,
        Bitmap[] climbFrames,
        Bitmap[] sitFrames,
        Bitmap[] patFrames,
        Bitmap[] idleEyeBase,
        Bitmap[] idleEyeDots)
    {
        Images = images;
        WalkFrames = walkFrames;
        IdleFrames = idleFrames;
        LiftFrames = liftFrames;
        WalkFrontFrames = walkFrontFrames;
        WalkBackFrames = walkBackFrames;
        ClimbFrames = climbFrames;
        SitFrames = sitFrames;
        PatFrames = patFrames;
        IdleEyeBase = idleEyeBase;
        IdleEyeDots = idleEyeDots;
        FrontEyeBase = LoadBitmap("eye", "front_base");
        FrontEyeDots = LoadBitmap("eye", "front_dots");
        HeadThumb = BuildHeadThumb(images[(int)SpriteView.Front]);
    }

    private static SpriteAssets Load()
    {
        var images = new Bitmap[FileNames.Length];
        var walk = new List<Bitmap>();
        var idle = new List<Bitmap>();
        var lift = new List<Bitmap>();
        var walkFront = new List<Bitmap>();
        var walkBack = new List<Bitmap>();
        var climb = new List<Bitmap>();
        var sit = new List<Bitmap>();
        var pat = new List<Bitmap>();
        try
        {
            for (int i = 0; i < FileNames.Length; i++)
            {
                Bitmap? bmp = LoadBitmap("oc4", FileNames[i])
                    ?? throw new InvalidOperationException(
                        $"找不到四视角立绘 assets\\oc4\\{FileNames[i]}.png。\n" +
                        "它应该编译进 exe，或者放在 exe 旁边的 assets\\oc4\\ 目录里。");
                if (bmp.Width != CanvasWidth || bmp.Height != CanvasHeight)
                {
                    throw new InvalidOperationException(
                        $"assets\\oc4\\{FileNames[i]}.png 的尺寸应为 {CanvasWidth}×{CanvasHeight}，实际是 {bmp.Width}×{bmp.Height}。");
                }

                images[i] = bmp;
            }

            // 走路帧可选：缺了就退回原来的整图步态，不至于启动失败
            LoadFrames(walk, "oc_side", "cycle_", WalkFrameCount);

            // 待机 / 悬空同样可选：缺了只是没有呼吸和甩动，四视图照常能跑
            LoadFrames(idle, "oc_idle", "idle_", IdleFrameCount);
            LoadFrames(lift, "oc_lift", "lift_", LiftFrameCount);

            // 纵向行走（正面走来 / 背面走开）也只在素材存在时才用
            LoadFrames(walkFront, "oc_walk_front", "wfront_", VerticalWalkFrameCount);
            LoadFrames(walkBack, "oc_walk_back", "wback_", VerticalWalkFrameCount);

            // 爬墙帧也只有素材存在时才用；缺了就退化成"贴着边站"
            LoadFrames(climb, "oc_climb", "climb_", ClimbFrameCount);

            // 坐秋千帧：人 + 木板 + 吊绳一体，缺了就退回原来的"悬空帧 + 代码画板"
            LoadFrames(sit, "oc_sit", "sit_", SitFrameCount);

            // 摸头反应帧：只在鼠标停在头顶上时播，缺了就退回原来的"扭头 + 爱心"
            LoadFrames(pat, "oc_pat", "pat_", PatFrameCount);

            // 待机帧的眼层：帧数和 idle 对齐，缺一张就整组放弃（不然会有一帧没瞳孔）
            var idleEyeBase = new List<Bitmap>();
            var idleEyeDots = new List<Bitmap>();
            for (int i = 0; i < idle.Count; i++)
            {
                Bitmap? eb = LoadBitmap("eye", $"idle_{i}_base");
                Bitmap? ed = LoadBitmap("eye", $"idle_{i}_dots");
                if (eb == null || ed == null)
                {
                    eb?.Dispose();
                    ed?.Dispose();
                    break;
                }

                idleEyeBase.Add(eb);
                idleEyeDots.Add(ed);
            }

            return new SpriteAssets(
                images,
                walk.ToArray(),
                idle.ToArray(),
                lift.ToArray(),
                walkFront.ToArray(),
                walkBack.ToArray(),
                climb.ToArray(),
                sit.ToArray(),
                pat.ToArray(),
                idleEyeBase.ToArray(),
                idleEyeDots.ToArray());
        }
        catch
        {
            foreach (Bitmap? bmp in images)
            {
                bmp?.Dispose();
            }

            foreach (Bitmap bmp in walk.Concat(idle).Concat(lift).Concat(walkFront).Concat(walkBack)
                         .Concat(climb).Concat(sit).Concat(pat))
            {
                bmp.Dispose();
            }

            throw;
        }
    }

    /// <summary>连续读一组序列帧，读到缺号就停（这样少几张也能跑，只是循环短一点）。</summary>
    private static void LoadFrames(List<Bitmap> into, string folder, string prefix, int count)
    {
        for (int i = 0; i < count; i++)
        {
            Bitmap? frame = LoadBitmap(folder, $"{prefix}{i}");
            if (frame == null)
            {
                break;
            }

            into.Add(frame);
        }
    }

    private static Bitmap? LoadBitmap(string folder, string name)
    {
        string external = Path.Combine(AppContext.BaseDirectory, "assets", folder, name + ".png");
        if (File.Exists(external))
        {
            using var file = new Bitmap(external);
            return Normalize(file);
        }

        Assembly asm = typeof(SpriteAssets).Assembly;
        using Stream? stream = asm.GetManifestResourceStream($"DeskPet.assets.{folder}.{name}.png");
        if (stream == null)
        {
            return null;
        }

        using var packed = new Bitmap(stream);
        return Normalize(packed);
    }

    /// <summary>
    /// 把 PNG 的直通 alpha 逐像素乘进 RGB，存成 32 位预乘 alpha。
    /// 不这样做的话，透明像素里的脏颜色会在缩小采样时渗出来，边缘发白起毛。
    /// （GDI+ 通道顺序是 B, G, R, A。）
    /// </summary>
    private static Bitmap Normalize(Bitmap source)
    {
        int w = source.Width;
        int h = source.Height;
        var copy = new Bitmap(w, h, PixelFormat.Format32bppPArgb);

        BitmapData srcData = source.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        BitmapData dstData = copy.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
        try
        {
            var srcRow = new byte[srcData.Stride];
            var dstRow = new byte[dstData.Stride];

            for (int y = 0; y < h; y++)
            {
                Marshal.Copy(IntPtr.Add(srcData.Scan0, y * srcData.Stride), srcRow, 0, srcData.Stride);

                for (int x = 0; x < w; x++)
                {
                    int i = x * 4;
                    byte a = srcRow[i + 3];

                    if (a == 0)
                    {
                        dstRow[i] = 0;
                        dstRow[i + 1] = 0;
                        dstRow[i + 2] = 0;
                        dstRow[i + 3] = 0;
                        continue;
                    }

                    if (a == 255)
                    {
                        dstRow[i] = srcRow[i];
                        dstRow[i + 1] = srcRow[i + 1];
                        dstRow[i + 2] = srcRow[i + 2];
                        dstRow[i + 3] = 255;
                        continue;
                    }

                    dstRow[i] = (byte)(srcRow[i] * a / 255);
                    dstRow[i + 1] = (byte)(srcRow[i + 1] * a / 255);
                    dstRow[i + 2] = (byte)(srcRow[i + 2] * a / 255);
                    dstRow[i + 3] = a;
                }

                Marshal.Copy(dstRow, 0, IntPtr.Add(dstData.Scan0, y * dstData.Stride), dstData.Stride);
            }
        }
        finally
        {
            source.UnlockBits(srcData);
            copy.UnlockBits(dstData);
        }

        return copy;
    }

    /// <summary>托盘图标：从正面图裁出头和肩膀那一段，缩成 64 像素见方。</summary>
    private static Bitmap BuildHeadThumb(Bitmap front)
    {
        const int side = 64;
        var crop = new Rectangle(42, 26, 300, 300);
        var thumb = new Bitmap(side, side, PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(thumb))
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.Clear(Color.Transparent);
            g.DrawImage(front, new Rectangle(0, 0, side, side), crop.X, crop.Y, crop.Width, crop.Height, GraphicsUnit.Pixel);
        }

        return thumb;
    }
}

