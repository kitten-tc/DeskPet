using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace DeskPet;

/// <summary>
/// 形象包里的一套序列帧（走路、待机、悬空、摸头……）。
///
/// 这里就是"这个形象的一张图多大、一共几张、几秒一轮"的唯一出处：
/// 以前这些数字散在 SpriteAssets 的常量、SpritePainter 的调用参数里，
/// 换形象得挨个改；现在全从这个对象来，改包里的 skin.json 就行。
/// </summary>
public sealed class SkinFrameSet
{
    /// <summary>用途标识：walk / idle / lift / walk_front / walk_back / climb / sit / pat。改这个没用，程序按它认。</summary>
    public string Kind { get; set; } = "";

    /// <summary>包内的子目录名（内嵌兜底时也按这个名字找）。</summary>
    public string Folder { get; set; } = "";

    /// <summary>文件名前缀：实际文件是 前缀0.png、前缀1.png、前缀2.png……</summary>
    public string Prefix { get; set; } = "";

    /// <summary>这套一共几帧。包里少一张只会播到少的那里，不会崩。</summary>
    public int Count { get; set; }

    /// <summary>播完一轮用多少秒。数字越大动作越慢。</summary>
    public float CycleSeconds { get; set; } = 1f;

    /// <summary>素材本身朝左：朝右走的时候要不要水平镜像。</summary>
    public bool MirrorByFacing { get; set; }

    /// <summary>这套帧有没有配套的眼珠贴片（eye 目录里同名 _base / _dots）。</summary>
    public bool EyeLayers { get; set; }
}

/// <summary>
/// 一个形象的全部"认图规矩"：画布多大、脚底钉在哪、人物多高、几套序列帧、眼睛能挪几像素、
/// 爱心和 z 从哪冒出来…… 全部在这里。默认值就是现在这只银瞳用的数字，
/// 所以哪怕包里没有 skin.json，或者 skin.json 只写了一半，也能照原样跑。
/// </summary>
public sealed class SkinDefinition
{
    /// <summary>包的标识（通常就是文件夹名），存进设置里用来记住选了哪个。</summary>
    public string Id { get; set; } = "builtin";

    /// <summary>显示给人看的名字。</summary>
    public string Name { get; set; } = "内置形象";

    /// <summary>这个包自己的版本号（跟程序版本没关系）。包里没写就按 1.0 显示。</summary>
    public string Version { get; set; } = "1.0";

    // ── 四视角整图 ──

    /// <summary>四张整图的画布宽（像素）。</summary>
    public int ViewCanvasWidth { get; set; } = 384;

    /// <summary>四张整图的画布高（像素）。</summary>
    public int ViewCanvasHeight { get; set; } = 768;

    /// <summary>脚底在整图画布上的 x（左右重心）。</summary>
    public float ViewFootX { get; set; } = 192f;

    /// <summary>脚底在整图画布上的 y。</summary>
    public float ViewFootY { get; set; } = 752f;

    /// <summary>人物在整图画布里占多高（像素）。这个数换成屏幕尺寸靠它换算。</summary>
    public float ContentHeight { get; set; } = 720f;

    // ── 序列帧 ──

    /// <summary>序列帧画布的宽：迈步时两脚比站姿分得开，通常比整图宽。</summary>
    public int FrameCanvasWidth { get; set; } = 512;

    /// <summary>序列帧画布的高。</summary>
    public int FrameCanvasHeight { get; set; } = 768;

    /// <summary>脚底在序列帧画布上的 x。</summary>
    public float FrameFootX { get; set; } = 256f;

    /// <summary>脚底在序列帧画布上的 y。</summary>
    public float FrameFootY { get; set; } = 752f;

    // ── 体型相关（都用"素材像素"，程序自己换算到屏幕） ──

    /// <summary>头顶到脚底的距离（素材像素）。气泡锚点、摸头判定框都按它算。</summary>
    public float HeadTopFromFoot { get; set; } = 720f;

    /// <summary>半个脑袋有多宽（素材像素）。摸头判定框的宽度。Q 版头发宽，别取太窄。</summary>
    public float HeadHalfWidth { get; set; } = 132f;

    /// <summary>脑袋高度占身高的比例。摸头判定框的高度。</summary>
    public float HeadHeightRatio { get; set; } = 0.33f;

    /// <summary>判定框额外往头顶上方多留的比例（呆毛比身高还高一点）。</summary>
    public float HeadTopOvershoot { get; set; } = 0.04f;

    /// <summary>秋千坐板离脚底多高（占身高比例），也是摆动时的旋转支点。</summary>
    public float SeatDropRatio { get; set; } = 0.27f;

    /// <summary>荡秋千时整个人往上顶多少（逻辑像素），让绳从窗口上沿伸进来。</summary>
    public float SwingHangLift { get; set; } = 113.3f;

    /// <summary>眼珠横向最多挪几像素（素材像素）。</summary>
    public float EyeShiftX { get; set; } = 12f;

    /// <summary>眼珠纵向最多挪几像素。</summary>
    public float EyeShiftY { get; set; } = 7f;

    // ── 包里的零碎 ──

    /// <summary>托盘头像的裁切框：从正面整图上裁一块正方形，四个数都是素材像素。</summary>
    public int TrayCropX { get; set; } = 42;

    public int TrayCropY { get; set; } = 26;

    public int TrayCropSize { get; set; } = 300;

    /// <summary>托盘头像输出多大（像素见方）。</summary>
    public int TrayIconSize { get; set; } = 64;

    // ── 小表情从哪冒出来（素材像素） ──

    public float HeartX1 { get; set; } = 20f;

    public float HeartX2 { get; set; } = 314f;

    public float HeartX3 { get; set; } = 300f;

    public float HeartY { get; set; } = 132f;

    public float ZzzX { get; set; } = 300f;

    public float ZzzY { get; set; } = 104f;

    /// <summary>八套序列帧的清单。</summary>
    public List<SkinFrameSet> Sets { get; set; } = new();

    // ── 包自己决定"说什么、气泡什么样" ──

    /// <summary>
    /// 这个形象的气泡长什么样（字体、颜色、圆角、弹出方式、停留多久）。
    /// 不写就是程序默认那套（就是原来银瞳用的白卡片），所以老包看上去一模一样。
    /// </summary>
    public SkinBubbleStyle Bubble { get; set; } = new();

    /// <summary>
    /// 这个形象自带的台词。可以只写一类，没写的那类用程序默认的。
    /// 用户在界面上改过的台词存在设置文件里，优先于这里。
    /// </summary>
    public SkinLines Lines { get; set; } = new();

    /// <summary>这个包带了哪些动作 —— 缺的动作菜单里不出现，绝不会点到一半崩掉。</summary>
    [JsonIgnore]
    public bool HasLines => !Lines.IsEmpty;

    /// <summary>包所在目录；内置形象为 null，表示回落到编译进 exe 的资源。</summary>
    [JsonIgnore]
    public string? Directory { get; set; }

    /// <summary>是不是编译进 exe 的那套（没有外部目录）。</summary>
    [JsonIgnore]
    public bool IsBuiltIn => string.IsNullOrEmpty(Directory);

    /// <summary>按用途取一套帧，没有就返回 null（画师会跳过这一层）。</summary>
    public SkinFrameSet? FrameSet(string kind)
    {
        foreach (SkinFrameSet set in Sets)
        {
            if (string.Equals(set.Kind, kind, StringComparison.OrdinalIgnoreCase))
            {
                return set;
            }
        }

        return null;
    }

    /// <summary>现在这只银瞳用的全套数字。所有默认值都从这里来。</summary>
    public static SkinDefinition CreateDefault()
    {
        var skin = new SkinDefinition();
        skin.Sets = new List<SkinFrameSet>
        {
            new() { Kind = "walk", Folder = "oc_side", Prefix = "cycle_", Count = 12, CycleSeconds = 1.044f, MirrorByFacing = true },
            new() { Kind = "idle", Folder = "oc_idle", Prefix = "idle_", Count = 10, CycleSeconds = 1.583f, EyeLayers = true },
            new() { Kind = "lift", Folder = "oc_lift", Prefix = "lift_", Count = 8, CycleSeconds = 1.625f },
            new() { Kind = "walk_front", Folder = "oc_walk_front", Prefix = "wfront_", Count = 12, CycleSeconds = 1.0f },
            new() { Kind = "walk_back", Folder = "oc_walk_back", Prefix = "wback_", Count = 12, CycleSeconds = 1.25f },
            new() { Kind = "climb", Folder = "oc_climb", Prefix = "climb_", Count = 12, CycleSeconds = 1.292f, MirrorByFacing = true },
            new() { Kind = "sit", Folder = "oc_sit", Prefix = "sit_", Count = 12, CycleSeconds = 1.05f },
            new() { Kind = "pat", Folder = "oc_pat", Prefix = "pat_", Count = 40, CycleSeconds = 1.63f }
        };
        return skin;
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    /// <summary>读一个包目录里的 skin.json；没有就当默认（等于"只放图片也能用"）。</summary>
    public static SkinDefinition LoadFrom(string directory, string id)
    {
        SkinDefinition skin = CreateDefault();
        string path = Path.Combine(directory, "skin.json");
        if (File.Exists(path))
        {
            // 先反序列化到默认实例上：json 里没写的字段保留默认值，写一半也不会变成 0
            SkinDefinition loaded = JsonSerializer.Deserialize<SkinDefinition>(File.ReadAllText(path), JsonOptions)
                ?? CreateDefault();
            skin = loaded;
        }

        skin.Directory = directory;
        // 包的身份就是文件夹名：文件夹改名了也能被认出来，不会因为 json 里的旧 id 对不上就找不到
        skin.Id = id;
        if (string.IsNullOrWhiteSpace(skin.Name) || skin.Name == "内置形象")
        {
            // 包里没写名字（或者还是默认那个），就拿文件夹名当名字
            skin.Name = id;
        }

        if (string.IsNullOrWhiteSpace(skin.Version))
        {
            skin.Version = "1.0";
        }

        skin.MergeMissingSets();
        return skin;
    }

    /// <summary>包里少了某几套，就按默认把它们补回来：少的那套照常缺素材，但名字帧数不至于变成空。</summary>
    private void MergeMissingSets()
    {
        SkinDefinition defaults = CreateDefault();
        Sets ??= new List<SkinFrameSet>();
        foreach (SkinFrameSet want in defaults.Sets)
        {
            SkinFrameSet? have = FrameSet(want.Kind);
            if (have == null)
            {
                Sets.Add(want);
                continue;
            }

            if (string.IsNullOrWhiteSpace(have.Folder))
            {
                have.Folder = want.Folder;
            }

            if (string.IsNullOrWhiteSpace(have.Prefix))
            {
                have.Prefix = want.Prefix;
            }

            if (have.Count <= 0)
            {
                have.Count = want.Count;
            }

            if (have.CycleSeconds <= 0.01f)
            {
                have.CycleSeconds = want.CycleSeconds;
            }
        }
    }

    public void Save(string path)
    {
        // 只把"包里真的改过"的写回去：Bubble / Lines 还是默认值时不写进 skin.json。
        // 否则 --build-skin 跑一次，就会把整套默认台词（十几条）抄进用户的包里，
        // 以后程序改了默认台词，那个包还抱着旧的不放。
        JsonObject? node = JsonNode.Parse(JsonSerializer.Serialize(this, JsonOptions)) as JsonObject;
        if (node != null)
        {
            if (JsonNode.DeepEquals(node["Bubble"], JsonNode.Parse(JsonSerializer.Serialize(new SkinBubbleStyle(), JsonOptions))))
            {
                node.Remove("Bubble");
            }

            if (Lines.IsEmpty)
            {
                node.Remove("Lines");
            }

            File.WriteAllText(path, node.ToJsonString(SaveOptions));
            return;
        }

        File.WriteAllText(path, JsonSerializer.Serialize(this, JsonOptions));
    }

    private static readonly JsonSerializerOptions SaveOptions = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public SkinDefinition Clone()
    {
        return new SkinDefinition
        {
            Id = Id,
            Name = Name,
            Version = Version,
            ViewCanvasWidth = ViewCanvasWidth,
            ViewCanvasHeight = ViewCanvasHeight,
            ViewFootX = ViewFootX,
            ViewFootY = ViewFootY,
            ContentHeight = ContentHeight,
            FrameCanvasWidth = FrameCanvasWidth,
            FrameCanvasHeight = FrameCanvasHeight,
            FrameFootX = FrameFootX,
            FrameFootY = FrameFootY,
            HeadTopFromFoot = HeadTopFromFoot,
            HeadHalfWidth = HeadHalfWidth,
            HeadHeightRatio = HeadHeightRatio,
            HeadTopOvershoot = HeadTopOvershoot,
            SeatDropRatio = SeatDropRatio,
            SwingHangLift = SwingHangLift,
            EyeShiftX = EyeShiftX,
            EyeShiftY = EyeShiftY,
            TrayCropX = TrayCropX,
            TrayCropY = TrayCropY,
            TrayCropSize = TrayCropSize,
            TrayIconSize = TrayIconSize,
            HeartX1 = HeartX1,
            HeartX2 = HeartX2,
            HeartX3 = HeartX3,
            HeartY = HeartY,
            ZzzX = ZzzX,
            ZzzY = ZzzY,
            Sets = Sets,
            Bubble = Bubble.Clone(),
            Lines = Lines.Clone(),
            Directory = Directory
        };
    }
}
