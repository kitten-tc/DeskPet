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
/// 一个形象的整套透明立绘 + 序列帧。
///
/// 规格（画布多大、脚底钉在哪、几套帧、每套几张）全部来自 <see cref="SkinDefinition"/>，
/// 这里只负责"按规格把图读进来"，不再写死任何数字：
///   1. exe 旁边 packs\&lt;形象&gt;\ 里的图片（想换形象丢一个包进去就行，不用重编译；zip 也行）；
///   2. 编译进 exe 的嵌入资源（单文件发布、或者没有包的时候靠它）。
/// </summary>
internal sealed class SpriteAssets
{
    private static SpriteAssets? _instance;

    /// <summary>当前形象的全部图片。第一次用到时按 SkinCatalog.Current 读盘。</summary>
    public static SpriteAssets Instance => _instance ??= Create(SkinCatalog.Current);

    /// <summary>
    /// 先把一整套图读进来（不碰正在用的那套）。读失败会抛异常，这时候原来的形象一点没动，
    /// 调用方可以直接告诉用户"这个包用不了"，画面不会空、也不会卡。
    /// </summary>
    public static SpriteAssets Load(SkinDefinition skin) => Create(skin);

    /// <summary>把已经读好的那套换上，顺手把旧的整块释放掉（不然来回换几次内存就翻倍）。</summary>
    public static void Adopt(SpriteAssets fresh)
    {
        SpriteAssets? old = _instance;
        _instance = fresh;
        old?.Dispose();
    }

    /// <summary>换形象：读一套新的，成功之后才替换。读失败抛异常，原来那套还在。</summary>
    public static SpriteAssets Reload(SkinDefinition skin)
    {
        Adopt(Load(skin));
        return _instance!;
    }

    /// <summary>
    /// 任意形象的小头像（形象列表里用）：包里有 icon.png 就直接用，
    /// 没有就按 skin.json 的裁切框从正面整图上现裁一块。读不到就返回 null，列表里显示成灰块。
    /// </summary>
    public static Bitmap? Thumbnail(SkinDefinition skin, int size)
    {
        if (size <= 0)
        {
            return null;
        }

        try
        {
            if (!skin.IsBuiltIn)
            {
                string icon = Path.Combine(skin.Directory!, "icon.png");
                if (File.Exists(icon))
                {
                    using var file = new Bitmap(icon);
                    return ScaleToSquare(file, size);
                }
            }

            using Bitmap? front = LoadFront(skin);
            if (front == null)
            {
                return null;
            }

            var crop = new Rectangle(skin.TrayCropX, skin.TrayCropY, skin.TrayCropSize, skin.TrayCropSize);
            crop.Intersect(new Rectangle(0, 0, front.Width, front.Height));
            if (crop.Width <= 8 || crop.Height <= 8)
            {
                return ScaleToSquare(front, size);
            }

            using var part = front.Clone(crop, PixelFormat.Format32bppArgb);
            return ScaleToSquare(part, size);
        }
        catch
        {
            // 头像是装饰，读不到就空着，不影响换形象
            return null;
        }
    }

    private static Bitmap? LoadFront(SkinDefinition skin)
    {
        if (!skin.IsBuiltIn)
        {
            string path = Path.Combine(skin.Directory!, "oc4", "front.png");
            return File.Exists(path) ? new Bitmap(path) : null;
        }

        Assembly asm = typeof(SpriteAssets).Assembly;
        using Stream? stream = asm.GetManifestResourceStream("DeskPet.assets.oc4.front.png");
        return stream == null ? null : new Bitmap(stream);
    }

    /// <summary>等比缩进一个正方形，透明底居中。</summary>
    private static Bitmap ScaleToSquare(Bitmap source, int size)
    {
        var bmp = new Bitmap(size, size, PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(bmp);
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.Clear(Color.Transparent);

        float scale = Math.Min((float)size / source.Width, (float)size / source.Height);
        int w = Math.Max(1, (int)Math.Round(source.Width * scale));
        int h = Math.Max(1, (int)Math.Round(source.Height * scale));
        g.DrawImage(source, new Rectangle((size - w) / 2, (size - h) / 2, w, h));
        return bmp;
    }

    /// <summary>这个形象认图的规矩（尺寸、帧数、锚点）。</summary>
    public SkinDefinition Skin { get; }

    /// <summary>按 SpriteView 下标的四张图（32 位预乘 alpha）。</summary>
    public Bitmap[] Images { get; }

    /// <summary>侧身走路序列帧，朝左；缺素材时是空数组，画师会退回"整图晃"。</summary>
    public Bitmap[] WalkFrames { get; }

    /// <summary>正面待机序列帧（呼吸、眨眼）；缺素材时为空数组。</summary>
    public Bitmap[] IdleFrames { get; }

    /// <summary>被拎起悬空序列帧；缺素材时为空数组。</summary>
    public Bitmap[] LiftFrames { get; }

    /// <summary>正面朝镜头走来的步态序列（往屏幕下方走）；缺素材时为空数组。</summary>
    public Bitmap[] WalkFrontFrames { get; }

    /// <summary>背对镜头走开的步态序列（往屏幕上方走）；缺素材时为空数组。</summary>
    public Bitmap[] WalkBackFrames { get; }

    /// <summary>贴边框往上爬的序列帧；缺素材时为空数组。</summary>
    public Bitmap[] ClimbFrames { get; }

    /// <summary>坐秋千的序列帧（人和木板、吊绳一体）；缺素材时为空数组。</summary>
    public Bitmap[] SitFrames { get; }

    /// <summary>被摸头反应的序列帧；缺素材时为空数组。</summary>
    public Bitmap[] PatFrames { get; }

    /// <summary>眼神跟随用的两层贴片（整图坐标系）；缺素材时为 null。</summary>
    public Bitmap? FrontEyeBase { get; }

    public Bitmap? FrontEyeDots { get; }

    /// <summary>待机帧配套的眼层（序列帧坐标系），与 <see cref="IdleFrames"/> 一一对应；缺素材时为空数组。</summary>
    public Bitmap[] IdleEyeBase { get; }

    public Bitmap[] IdleEyeDots { get; }

    /// <summary>
    /// 这个形象到底会不会某个动作。菜单、面板按钮、随机行为都按它决定"给不给这个人用"，
    /// 而不是看 skin.json 里写了什么 —— 写着但图没带全，等于没有。
    /// </summary>
    public bool HasAction(string kind) => kind switch
    {
        "walk" => WalkFrames.Length > 0,
        "idle" => IdleFrames.Length > 0,
        "lift" => LiftFrames.Length > 0,
        "walk_front" => WalkFrontFrames.Length > 0,
        "walk_back" => WalkBackFrames.Length > 0,
        "climb" => ClimbFrames.Length > 0,
        "sit" => SitFrames.Length > 0,
        "pat" => PatFrames.Length > 0,
        _ => false
    };

    /// <summary>托盘图标用的正面头像。</summary>
    public Bitmap HeadThumb { get; }

    private static readonly string[] ViewNames = { "front", "three_quarter", "side", "back" };

    private SpriteAssets(
        SkinDefinition skin,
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
        Skin = skin;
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
        FrontEyeBase = LoadBitmap(skin, "eye", "front_base", null);
        FrontEyeDots = LoadBitmap(skin, "eye", "front_dots", null);
        HeadThumb = LoadIcon(skin) ?? BuildHeadThumb(images[(int)SpriteView.Front], skin);
    }

    private static SpriteAssets Create(SkinDefinition skin)
    {
        var images = new Bitmap[ViewNames.Length];
        var loaded = new List<Bitmap>();
        try
        {
            for (int i = 0; i < ViewNames.Length; i++)
            {
                Bitmap? bmp = LoadBitmap(skin, "oc4", ViewNames[i], skin.ViewCanvasWidth);
                if (bmp == null)
                {
                    throw new InvalidOperationException(
                        $"找不到「{skin.Name}」的四视角立绘：需要 {ViewNames[i]}.png\n" +
                        $"（放在 {skin.Directory ?? "exe 旁边"} 的 oc4 目录里，尺寸 {skin.ViewCanvasWidth}×{skin.ViewCanvasHeight}）");
                }

                images[i] = bmp;
            }

            Bitmap[] walk = LoadFrames(skin, "walk", loaded);
            Bitmap[] walkFront = LoadFrames(skin, "walk_front", loaded);
            Bitmap[] walkBack = LoadFrames(skin, "walk_back", loaded);

            // v2.8：程序自己只保底"走路"这一种动作（三种步态：侧身左右走、迎面走、背身走）。
            // 待机 / 被拎起 / 爬墙 / 荡秋千 / 摸头这几套全部交回形象包自己带：
            // 包里给了就播，没给就按"没有这个动作"处理（待机退成一张静图轻轻呼吸，爬墙和秋千菜单里直接不出现）。
            // 内置形象（exe 里那份）只留走路，所以它自己不会再假装有这些动作。
            bool packSupplies = !skin.IsBuiltIn;
            Bitmap[] idle = packSupplies ? LoadFrames(skin, "idle", loaded) : Array.Empty<Bitmap>();
            Bitmap[] lift = packSupplies ? LoadFrames(skin, "lift", loaded) : Array.Empty<Bitmap>();
            Bitmap[] climb = packSupplies ? LoadFrames(skin, "climb", loaded) : Array.Empty<Bitmap>();
            Bitmap[] sit = packSupplies ? LoadFrames(skin, "sit", loaded) : Array.Empty<Bitmap>();
            Bitmap[] pat = packSupplies ? LoadFrames(skin, "pat", loaded) : Array.Empty<Bitmap>();

            // 待机帧的眼层：帧数和 idle 对齐，缺一张就整组放弃（不然会有一帧没瞳孔）
            var idleEyeBase = new List<Bitmap>();
            var idleEyeDots = new List<Bitmap>();
            SkinFrameSet? idleSet = skin.FrameSet("idle");
            if (idleSet is { EyeLayers: true })
            {
                for (int i = 0; i < idle.Length; i++)
                {
                    Bitmap? eb = LoadBitmap(skin, "eye", $"idle_{i}_base", null);
                    Bitmap? ed = LoadBitmap(skin, "eye", $"idle_{i}_dots", null);
                    if (eb == null || ed == null)
                    {
                        eb?.Dispose();
                        ed?.Dispose();
                        break;
                    }

                    idleEyeBase.Add(eb);
                    idleEyeDots.Add(ed);
                    loaded.Add(eb);
                    loaded.Add(ed);
                }
            }

            return new SpriteAssets(
                skin,
                images,
                walk,
                idle,
                lift,
                walkFront,
                walkBack,
                climb,
                sit,
                pat,
                idleEyeBase.ToArray(),
                idleEyeDots.ToArray());
        }
        catch
        {
            foreach (Bitmap? bmp in images)
            {
                bmp?.Dispose();
            }

            foreach (Bitmap bmp in loaded)
            {
                bmp.Dispose();
            }

            throw;
        }
    }

    /// <summary>
    /// 读一套序列帧。按规格里的张数一张张读，读到缺号就停——
    /// 少几张也能跑，只是循环短一点，不至于整个程序起不来。
    /// </summary>
    private static Bitmap[] LoadFrames(SkinDefinition skin, string kind, List<Bitmap> loaded)
    {
        SkinFrameSet? set = skin.FrameSet(kind);
        if (set == null || set.Count <= 0)
        {
            return Array.Empty<Bitmap>();
        }

        var frames = new List<Bitmap>();
        for (int i = 0; i < set.Count; i++)
        {
            Bitmap? frame = LoadBitmap(skin, set.Folder, set.Prefix + i, skin.FrameCanvasWidth);
            if (frame == null)
            {
                break;
            }

            frames.Add(frame);
            loaded.Add(frame);
        }

        return frames.ToArray();
    }

    /// <summary>
    /// 读一张图：先找外部形象包，再找嵌在 exe 里的资源。
    /// expectedWidth 不为空时会核对宽度，尺寸不对直接报清楚，别等画出来才发现是歪的。
    /// </summary>
    private static Bitmap? LoadBitmap(SkinDefinition skin, string folder, string name, int? expectedWidth)
    {
        Bitmap? source = null;
        if (!skin.IsBuiltIn)
        {
            string external = Path.Combine(skin.Directory!, folder, name + ".png");
            if (File.Exists(external))
            {
                using var file = new Bitmap(external);
                if (expectedWidth is { } want && file.Width != want)
                {
                    throw new InvalidOperationException(
                        $"「{skin.Name}」的 {folder}\\{name}.png 宽度是 {file.Width}，这一套应该是 {want}。\n" +
                        "换形象时要么按原来的画布尺寸导出，要么在 skin.json 里改对应的尺寸。");
                }

                return Normalize(file);
            }
        }
        else
        {
            Assembly asm = typeof(SpriteAssets).Assembly;
            using Stream? stream = asm.GetManifestResourceStream($"DeskPet.assets.{folder}.{name}.png");
            if (stream != null)
            {
                using var packed = new Bitmap(stream);
                source = Normalize(packed);
            }
        }

        return source;
    }

    /// <summary>包里有 icon.png 就直接用，没有就现场从正面图裁。</summary>
    private static Bitmap? LoadIcon(SkinDefinition skin)
    {
        if (skin.IsBuiltIn)
        {
            return null;
        }

        string path = Path.Combine(skin.Directory!, "icon.png");
        if (!File.Exists(path))
        {
            return null;
        }

        using var file = new Bitmap(path);
        var icon = new Bitmap(skin.TrayIconSize, skin.TrayIconSize, PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(icon))
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.Clear(Color.Transparent);
            g.DrawImage(file, new Rectangle(0, 0, icon.Width, icon.Height));
        }

        return icon;
    }

    /// <summary>
    /// 把 PNG 的直通 alpha 逐像素乘进 RGB，存成 32 位预乘 alpha。
    /// 不这样做的话，透明像素里的脏颜色会在缩小采样时渗出来，边缘发白起毛。
    /// （GDI+ 通道顺序是 B, G, R, A。）
    /// </summary>
    internal static Bitmap Normalize(Bitmap source)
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

                Marshal.Copy(dstRow, 0, IntPtr.Add(dstData.Scan0, y * dstData.Stride), dstRow.Length);
            }
        }
        finally
        {
            source.UnlockBits(srcData);
            copy.UnlockBits(dstData);
        }

        return copy;
    }

    /// <summary>托盘图标：从正面图按 skin.json 里的裁切框裁一块，缩成一个小方块。</summary>
    private static Bitmap BuildHeadThumb(Bitmap front, SkinDefinition skin)
    {
        int side = skin.TrayIconSize;
        int crop = Math.Max(8, skin.TrayCropSize);
        var thumb = new Bitmap(side, side, PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(thumb))
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.Clear(Color.Transparent);
            g.DrawImage(front, new Rectangle(0, 0, side, side), skin.TrayCropX, skin.TrayCropY, crop, crop, GraphicsUnit.Pixel);
        }

        return thumb;
    }

    /// <summary>换形象或退出时把这些位图放掉，别一张张攒在内存里。</summary>
    public void Dispose()
    {
        foreach (Bitmap bmp in Images)
        {
            bmp.Dispose();
        }

        foreach (Bitmap bmp in WalkFrames.Concat(IdleFrames).Concat(LiftFrames).Concat(WalkFrontFrames)
                     .Concat(WalkBackFrames).Concat(ClimbFrames).Concat(SitFrames).Concat(PatFrames)
                     .Concat(IdleEyeBase).Concat(IdleEyeDots))
        {
            bmp.Dispose();
        }

        FrontEyeBase?.Dispose();
        FrontEyeDots?.Dispose();
        HeadThumb.Dispose();
    }
}
