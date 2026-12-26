using System.Text.Json;

namespace DeskPet;

/// <summary>
/// 用户设置，保存在 %AppData%\DeskPet\settings.json。
/// v2 改了窗口比例，所以 Version &lt; 2 的旧位置记录会被丢弃、重新落地。
/// </summary>
public sealed class PetSettings
{
    /// <summary>可为空：旧版 json 里没有这个字段，不能靠属性初始值把它当成新格式。</summary>
    public int? Version { get; set; }

    /// <summary>宠物大小倍数（0.5 ~ 2.0）。</summary>
    public float Scale { get; set; } = 0.8f;

    public bool TopMost { get; set; } = true;

    public bool ClickThrough { get; set; }

    public bool AutoStart { get; set; }

    public bool ShowBubbles { get; set; } = true;

    /// <summary>要不要转头、歪身、抬眼看鼠标。有些人不想一直被盯着，可以关掉。</summary>
    public bool LookAtMouse { get; set; } = true;

    /// <summary>行动模式：0 待在任务栏，1 到处走走，2 跟着鼠标走。</summary>
    public RoamMode Roam { get; set; } = RoamMode.Ground;

    /// <summary>
    /// 选中的形象包（packs 里的 id：文件夹名，或者 zip 包的 "zip:文件名"）；null / 空 = 内置形象。
    /// 旧版设置文件里没有这一项，读出来就是 null，等于照旧用内置的，不影响别的位置和开关。
    /// </summary>
    public string? Skin { get; set; }

    /// <summary>
    /// 每个形象各自改过的台词：key 是形象 id（内置形象是 "builtin"），value 是那一整套台词。
    /// 只存"用户动过的那几个形象"，没动过的形象继续用包里的、再不行用程序默认的。
    /// 旧设置文件里没有这项，读出来是 null，等于一个字都没改过。
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, SkinLines>? Lines { get; set; }

    /// <summary>上次的窗口左上角；-1 表示没有记录。</summary>
    public float X { get; set; } = -1f;

    public float Y { get; set; } = -1f;

    /// <summary>设置文件所在目录，控制面板上要显示给人看、也提供"打开文件夹"。</summary>
    public static string DirectoryPath => FolderPath;

    private static string FolderPath
    {
        get
        {
            // 仅自测用：把设置目录指到别处，避免影响真实的 %AppData%\DeskPet\settings.json
            string? overrideDir = Environment.GetEnvironmentVariable("DESKPET_SETTINGS_DIR");
            if (!string.IsNullOrWhiteSpace(overrideDir))
            {
                return overrideDir;
            }

            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DeskPet");
        }
    }

    private static string FilePath => Path.Combine(FolderPath, "settings.json");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    public static PetSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                string json = File.ReadAllText(FilePath);
                PetSettings? loaded = JsonSerializer.Deserialize<PetSettings>(json, JsonOptions);
                if (loaded != null)
                {
                    if ((loaded.Version ?? 0) < 2)
                    {
                        // v1 的窗口是 200×260，和 v2 的 200×300 比例不同；旧坐标不能直接沿用。
                        loaded.Version = 2;
                        loaded.X = -1f;
                        loaded.Y = -1f;
                    }

                    return loaded;
                }
            }
        }
        catch
        {
            // 配置文件损坏就当作第一次运行
        }

        return new PetSettings { Version = 2 };
    }

    public void Save()
    {
        try
        {
            Version = 2;
            Directory.CreateDirectory(FolderPath);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, JsonOptions));
        }
        catch
        {
            // 保存失败不影响使用
        }
    }
}
