using System.Text.Json;
using System.Text.Json.Serialization;

namespace DeskPet;

/// <summary>
/// 气泡长什么样：字体、字号、文字色、底色、边框、圆角、弹出方式、停留多久。
///
/// 这些以前全写在 <see cref="SpeechBubble"/> 的常量里，换形象也只能用同一张白卡片。
/// 现在形象包可以在 skin.json 里写 "Bubble": { ... }，一个字都不写就是程序默认的样子
/// （默认值就是原来那套数字，所以老包看起来不会有任何变化）。
///
/// 尺寸都按"逻辑像素（96 DPI）"写，和面板一样，画的时候乘 DPI 系数。
/// </summary>
public sealed class SkinBubbleStyle
{
    /// <summary>字体名。系统里没有这个字体就退回微软雅黑，绝不因为字体缺失开不起来。</summary>
    public string Font { get; set; } = "Microsoft YaHei UI";

    /// <summary>字号（逻辑像素）。</summary>
    public float FontSize { get; set; } = 13f;

    /// <summary>字色，十六进制（#RRGGBB 或 #AARRGGBB）。</summary>
    public string TextColor { get; set; } = "#363844";

    /// <summary>卡片底色（上）、渐变到下色。只写 BackColor 也行，下色会跟着算淡一点。</summary>
    public string BackColor { get; set; } = "#FFFFFF";

    public string BackColor2 { get; set; } = "#F6F9FD";

    public string BorderColor { get; set; } = "#D0D6E0";

    /// <summary>圆角半径（逻辑像素）。</summary>
    public float Radius { get; set; } = 12f;

    /// <summary>内边距（逻辑像素）。</summary>
    public float PadX { get; set; } = 13f;

    public float PadY { get; set; } = 9f;

    /// <summary>一行最多多宽（逻辑像素），超过就折行。</summary>
    public float MaxWidth { get; set; } = 236f;

    /// <summary>最多显示几行，多出来的用省略号收掉 —— 句子再长也不会变成一张顶到屏幕外的长条。</summary>
    public int MaxLines { get; set; } = 8;

    /// <summary>弹出方式：pop（轻轻弹一下，默认）/ fade（只淡入）/ none（直接出现）。</summary>
    public string Appear { get; set; } = "pop";

    /// <summary>基础停留时间（秒）。</summary>
    public float HoldSeconds { get; set; } = 2.2f;

    /// <summary>每多一个字多停多久（秒），用来让长句有足够时间读完。</summary>
    public float HoldPerChar { get; set; } = 0.08f;

    /// <summary>按字数加出来的时间上限（秒）。</summary>
    public float HoldMaxBonus { get; set; } = 4f;

    /// <summary>气泡尾巴尖离头顶留多少空（逻辑像素）。</summary>
    public float HeadGap { get; set; } = 10f;

    /// <summary>从十六进制解析颜色；写歪了就用 fallback，不让一句写错的 json 把气泡弄成透明。</summary>
    public static Color ParseColor(string? hex, Color fallback)
    {
        if (string.IsNullOrWhiteSpace(hex))
        {
            return fallback;
        }

        string s = hex.Trim().TrimStart('#');
        try
        {
            if (s.Length == 6)
            {
                return Color.FromArgb(
                    Convert.ToInt32(s.Substring(0, 2), 16),
                    Convert.ToInt32(s.Substring(2, 2), 16),
                    Convert.ToInt32(s.Substring(4, 2), 16));
            }

            if (s.Length == 8)
            {
                return Color.FromArgb(
                    Convert.ToInt32(s.Substring(0, 2), 16),
                    Convert.ToInt32(s.Substring(2, 2), 16),
                    Convert.ToInt32(s.Substring(4, 2), 16),
                    Convert.ToInt32(s.Substring(6, 2), 16));
            }
        }
        catch
        {
            // 落回默认色
        }

        return fallback;
    }

    public string AppearMode => (Appear ?? string.Empty).Trim().ToLowerInvariant();

    public SkinBubbleStyle Clone() => (SkinBubbleStyle)MemberwiseClone();
}

/// <summary>一行台词：说什么 + 要不要说。关掉的台词不会从程序里删掉，随时能再打开。</summary>
[JsonConverter(typeof(LineEntryConverter))]
public sealed class LineEntry
{
    public string Text { get; set; } = string.Empty;

    /// <summary>false = 这条不说（但还留着）。</summary>
    public bool On { get; set; } = true;

    public LineEntry()
    {
    }

    public LineEntry(string text, bool on = true)
    {
        Text = text;
        On = on;
    }

    public LineEntry Clone() => new(Text, On);
}

/// <summary>
/// 一个形象的台词本：待机时的碎碎念、被摸头的反应、被戳的抱怨。
/// 形象包可以自己写一套（skin.json 里的 "Lines"），用户在界面上改的那份存在设置文件里，覆盖包里的。
/// </summary>
public sealed class SkinLines
{
    public List<LineEntry> Idle { get; set; } = new();

    public List<LineEntry> Pat { get; set; } = new();

    public List<LineEntry> Poke { get; set; } = new();

    /// <summary>被拎起来时喊的话。</summary>
    public List<LineEntry> Pick { get; set; } = new();

    /// <summary>被甩出去时喊的话。</summary>
    public List<LineEntry> Throw { get; set; } = new();

    /// <summary>这一份是不是一条台词都没有（用来判断"要不要用下一层"）。</summary>
    [JsonIgnore]
    public bool IsEmpty => Idle.Count == 0 && Pat.Count == 0 && Poke.Count == 0 && Pick.Count == 0 && Throw.Count == 0;

    public SkinLines Clone() => new()
    {
        Idle = Idle.Select(l => l.Clone()).ToList(),
        Pat = Pat.Select(l => l.Clone()).ToList(),
        Poke = Poke.Select(l => l.Clone()).ToList(),
        Pick = Pick.Select(l => l.Clone()).ToList(),
        Throw = Throw.Select(l => l.Clone()).ToList()
    };

    /// <summary>把另一份里"有内容"的分类搬过来（包里的台词只写了一半时用）。</summary>
    public void FillMissingFrom(SkinLines other)
    {
        if (Idle.Count == 0)
        {
            Idle = other.Idle.Select(l => l.Clone()).ToList();
        }

        if (Pat.Count == 0)
        {
            Pat = other.Pat.Select(l => l.Clone()).ToList();
        }

        if (Poke.Count == 0)
        {
            Poke = other.Poke.Select(l => l.Clone()).ToList();
        }

        if (Pick.Count == 0)
        {
            Pick = other.Pick.Select(l => l.Clone()).ToList();
        }

        if (Throw.Count == 0)
        {
            Throw = other.Throw.Select(l => l.Clone()).ToList();
        }
    }
}

/// <summary>
/// 允许 skin.json 里把台词写成朴素字符串数组（"Idle": ["嗯？", "在忙吗"]），
/// 也允许写成带开关的对象（{"Text": "嗯？", "On": false}）。两种写法都能读，
/// 因为手写 json 的人不会为了一句台词去查字段名。
/// </summary>
public sealed class LineEntryConverter : JsonConverter<LineEntry>
{
    public override LineEntry Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String)
        {
            return new LineEntry(reader.GetString() ?? string.Empty);
        }

        if (reader.TokenType == JsonTokenType.StartObject)
        {
            string text = string.Empty;
            bool on = true;
            while (reader.Read())
            {
                if (reader.TokenType == JsonTokenType.EndObject)
                {
                    break;
                }

                if (reader.TokenType != JsonTokenType.PropertyName)
                {
                    continue;
                }

                string name = reader.GetString() ?? string.Empty;
                reader.Read();
                if (string.Equals(name, "Text", StringComparison.OrdinalIgnoreCase))
                {
                    text = reader.TokenType == JsonTokenType.String ? reader.GetString() ?? string.Empty : string.Empty;
                }
                else if (string.Equals(name, "On", StringComparison.OrdinalIgnoreCase))
                {
                    on = reader.TokenType != JsonTokenType.False;
                }
                else
                {
                    reader.Skip();
                }
            }

            return new LineEntry(text, on);
        }

        reader.Skip();
        return new LineEntry();
    }

    public override void Write(Utf8JsonWriter writer, LineEntry value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        writer.WriteString("Text", value.Text);
        writer.WriteBoolean("On", value.On);
        writer.WriteEndObject();
    }
}

/// <summary>
/// 台词的三层来源：用户在界面上改的（设置文件）→ 形象包自带的（skin.json）→ 程序默认的。
/// 哪一层有内容就用哪一层，所以老设置文件、只放图片的包、什么都不写的包都不会出现"没话说"。
/// </summary>
public static class LineLibrary
{
    // 下面五组就是 v2.7.6 写死在 PetForm 里的原文，一个字没改：
    // 老包、老设置的人听起来跟以前完全一样。
    public static readonly string[] Idle =
    {
        "嗯？在忙吗",
        "我就站在这儿，不吵你",
        "今天的桌面还算干净嘛",
        "记得起来走两步，坐久了腰疼",
        "别一直盯着我看，我会不好意思的",
        "有点无聊…陪我说句话吧",
        "喝水提醒：现在就是好时机",
        "偷偷说一句：你其实很厉害",
        "要不要休息一小会儿",
        "工作再忙也要按时吃饭呀",
        "我刚刚是不是走得有点快",
        "窗外的光看起来不错",
        "有需要就喊我一声",
        "今天也陪着你",
        "鼠标好忙呀，我看得眼睛都花了",
        "嘿嘿，我在偷看你工作"
    };

    public static readonly string[] Pat =
    {
        "嘿嘿…好舒服",
        "再摸一下嘛",
        "唔…头发要乱啦",
        "被摸头了，开心",
        "诶嘿…今天也元气满满"
    };

    public static readonly string[] Poke =
    {
        "嗯？怎么啦",
        "我在我在",
        "诶嘿，被你发现了",
        "别戳啦，有点痒",
        "要陪我说说话吗"
    };

    public static readonly string[] Pick =
    {
        "哇啊——",
        "放我下来啦",
        "要飞起来了！",
        "嘿，轻一点嘛"
    };

    public static readonly string[] Throw =
    {
        "哇啊啊——飞出去了！",
        "慢、慢一点！",
        "天旋地转……",
        "我、我会飞？"
    };

    public static SkinLines Defaults() => new()
    {
        Idle = Idle.Select(t => new LineEntry(t)).ToList(),
        Pat = Pat.Select(t => new LineEntry(t)).ToList(),
        Poke = Poke.Select(t => new LineEntry(t)).ToList(),
        Pick = Pick.Select(t => new LineEntry(t)).ToList(),
        Throw = Throw.Select(t => new LineEntry(t)).ToList()
    };

    /// <summary>
    /// 当前形象实际会说的台词：用户在界面上改过的那几类 → 形象包自带的 → 程序默认，逐类往下掉。
    /// 顺序不能反：先把默认铺满再想让"包里的"盖上去是盖不住的（默认永远不空），
    /// 所以这里从空的一份开始，一层一层往里填，谁先到算谁的。
    /// </summary>
    public static SkinLines Effective(SkinDefinition? skin, PetSettings settings)
    {
        var packLines = new SkinLines();
        if (skin?.Lines is { IsEmpty: false } fromPack)
        {
            packLines = fromPack.Clone();
        }

        // 包里的 + 程序默认，合成一份"没有用户改动时"的底稿
        var baseLines = packLines.Clone();
        baseLines.FillMissingFrom(Defaults());

        var result = new SkinLines();
        string id = skin?.Id ?? "builtin";
        if (settings.Lines is { } all && all.TryGetValue(id, out SkinLines? mine) && mine != null)
        {
            result = mine.Clone();
        }

        result.FillMissingFrom(baseLines);
        return result;
    }

    /// <summary>把某一句变成一个真能说的文本（去掉两边空白、跳过空行）。</summary>
    public static List<string> Speakable(IEnumerable<LineEntry>? lines)
    {
        var list = new List<string>();
        if (lines == null)
        {
            return list;
        }

        foreach (LineEntry line in lines)
        {
            if (line is { On: true } && !string.IsNullOrWhiteSpace(line.Text))
            {
                list.Add(line.Text.Trim());
            }
        }

        return list;
    }
}
