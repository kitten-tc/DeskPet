using System.Drawing.Drawing2D;

namespace DeskPet;

/// <summary>
/// 逻辑画布（200 × 400）与窗口像素之间的映射。
/// 原点先挪到脚底中心：挤压、歪身、走路颠动都以脚为轴，人物才像"长在地上"。
/// </summary>
public static class PetRenderer
{
    public const float CanvasWidth = 200f;

    /// <summary>
    /// 画布高。人物本身只有 240，比这个高不少——上面多出来的留白是给"荡秋千"和"被甩飞"
    /// 用的：秋千要绕屏幕顶边的抓点摆，人被甩起来会高过站立时的头顶，窗口只留 300 的话
    /// 摆到两端人就从窗口底下被裁掉半截（实机就是这样，只剩个头）。
    /// 人物仍然贴底，所以地面吸附、脚底阴影都不用改。
    /// 脚底下面还得留十几像素：秋千的板比人宽，斜到 18° 时板的一端会往下探，
    /// 只留 6 的话板角会被窗口底吃掉。
    /// </summary>
    public const float CanvasHeight = 412f;

    /// <summary>
    /// 人物在逻辑画布上的高度（240），剩下的是头顶留白和脚底留白。
    /// 不管形象包的画布是 384×768 还是别的尺寸，人物在桌面上最终都占这么高——
    /// 素材画布多大只影响换算比例（见 <see cref="ArtScale"/>）。
    /// </summary>
    public const float LogicalCharHeight = 240f;

    /// <summary>素材像素 → 逻辑像素的比例。人物在画布里占得越高，这个数越小。</summary>
    public static float ArtScale => LogicalCharHeight / Math.Max(1f, SkinCatalog.Current.ContentHeight);

    /// <summary>头顶离脚底多远（逻辑像素），气泡锚点和摸头判定框都按它算。</summary>
    public static float HeadTopLogical => SkinCatalog.Current.HeadTopFromFoot * ArtScale;

    /// <summary>脚底在逻辑画布上的 y（394 / 412，底下留 18 给秋千的板）。</summary>
    public const float LogicalFootY = 394f;

    public const float BaselineRatio = LogicalFootY / CanvasHeight;

    /// <summary>
    /// 人物头顶在窗口里的 y（像素），含跳跃上浮、挤压、走路颠动。
    /// 之前气泡是按窗口高度的固定比例（0.325）换算出锚点的，站着时刚好，
    /// 但那个比例只算"窗口顶"，人在窗口里往上跳 / 被拎起来 / 弹一下时，
    /// 头顶会跑到锚点上面去，气泡就压在脸上了 —— 所以要按实际渲染的位移算。
    /// </summary>
    public static float HeadTopWindowY(int height, PetBrain pet, PetRig? rig = null)
    {
        if (height <= 0)
        {
            return 0f;
        }

        float logicalToWindow = height / CanvasHeight;
        if (logicalToWindow <= 0.001f)
        {
            return 0f;
        }

        float lift = pet.VisualOffsetY / logicalToWindow;      // 物理像素 -> 逻辑像素
        float reach = rig?.ReachY ?? 0f;
        float bob = rig?.WalkBob ?? 0f;
        float squashY = rig?.SquashY ?? 1f;

        // 渲染时原点挪到了脚底（height*BaselineRatio），素材脚底对在原点，
        // 所以头顶在原点坐标里是「头顶到脚底」的负值（默认形象是 -240，不是 +154）；
        // 配合挤压（绕脚底缩放）就是 -头顶高 * sy
        float yLogical = -HeadTopLogical * squashY + lift + reach - bob;
        return height * BaselineRatio + yLogical * logicalToWindow;
    }

    /// <summary>人物中心在窗口里的竖直位置（0~1）。秋千按它把"支点下垂点"换成窗口左上角。</summary>
    public const float CenterRatio = (LogicalFootY - LogicalCharHeight * 0.5f) / CanvasHeight;

    /// <summary>点哪儿算"上半身"（摸头）、点哪儿算"下半身"（戳一戳）的分界线。</summary>
    public static float BodySplitRatio => (LogicalFootY - HeadTopLogical * 0.5f) / CanvasHeight;

    /// <summary>对话气泡的尾巴尖指向头顶（逻辑 y ≈ 134）。</summary>
    public const float BubbleAnchorRatio = 0.325f;

    /// <summary>
    /// 头顶那一块算"脑袋"：鼠标停进这个框就算摸头，不用点。
    /// 用窗口像素给出（要靠 headTopWindowY 跟着跳 / 挤压一起动），
    /// 宽度按窗口宽的 0.22 倍取半边 —— Q 版人物头发很宽，取窄了顺着头发摸过去会断掉。
    /// </summary>
    public static Rectangle HeadHitBox(int width, int height, float headTopWindowY)
    {
        if (width <= 0 || height <= 0)
        {
            return Rectangle.Empty;
        }

        SkinDefinition skin = SkinCatalog.Current;
        // 素材像素换算到窗口像素：先按"人物在画布里占多高"缩到逻辑尺寸，再按窗口大小缩一遍
        float pixelPerArt = height / CanvasHeight * ArtScale;
        // 往上多留一点：头顶的呆毛比"身高"还高，从正上方摸下来别落空
        int top = (int)MathF.Round(headTopWindowY - skin.HeadTopFromFoot * skin.HeadTopOvershoot * pixelPerArt);
        // 脑袋大约占身高的三成（Q 版约 4 头身），下沿再放一点容错
        int halfW = Math.Max(10, (int)MathF.Round(skin.HeadHalfWidth * pixelPerArt));
        int h = Math.Max(14, (int)MathF.Round(skin.HeadTopFromFoot * skin.HeadHeightRatio * pixelPerArt));
        return new Rectangle((int)MathF.Round(width * 0.5f) - halfW, top, halfW * 2, h);
    }


    /// <summary>
    /// 秋千的板离脚底多高（占身高的比例），也就是摆动时的旋转支点。
    /// 0.20 = 膝盖：板横在小腿上面那一段，板上是"缩起来的大腿 + 身子"、板下只剩小腿和拖鞋，
    /// 正面看就是一个坐着的人的剪影。放到 0.34（胯）反而像一块板横在腰上把人截成两段——
    /// Q 版人物没有腰身，胯和腰是同一个位置，板放那儿只能读出"拦腰一棍"。
    /// </summary>
    public static float SeatDropRatio => SkinCatalog.Current.SeatDropRatio;

    /// <summary>
    /// 荡秋千时整个人物往上顶多少（逻辑像素）。
    /// 素材的绳顶就画在图的上沿（y=0），而窗口内那一点落在 394-250.7=143.3 处，
    /// 意思是窗口上沿到绳顶之间隔着 143 像素的透明空白 —— 窗口摆到屏幕上时，
    /// 绳看起来就在半空断掉一截。顶上去以后绳从窗口上沿伸进来，"挂在屏幕顶边"才立得住。
    /// 只顶 113.3 而不是 143.3：留 30 像素给头发。素材里绳长只有身高的 0.6 倍
    /// （真实秋千该有 1.5 倍），顶满 143 时人头顶离窗口上沿只剩 11 像素，
    /// 窗口再往上荡 20 像素就把头切掉了（v2.6.0 实机上第一版就是这样）。
    /// 394 = 窗口内脚底高度（BaselineRatio×CanvasHeight），250.7 = 素材上沿到脚底（752×240/720）。
    /// </summary>
    public static float SwingHangLift => SkinCatalog.Current.SwingHangLift;


    /// <summary>
    /// 静图呼吸的强度（-1~1）。只有当这个形象"没有待机序列帧"、并且现在的状态本来就是站着的时候才给，
    /// 走路 / 被拎 / 爬墙 / 荡秋千的时候混进来会变成莫名其妙的抖。
    /// </summary>
    private static float? BreathAmount(PetBrain pet)
    {
        if (SpriteAssets.Instance.IdleFrames.Length > 0)
        {
            return null;
        }

        if (pet.State is not (PetState.Idle or PetState.Happy or PetState.Sleep or PetState.Jump))
        {
            return null;
        }

        // 3.2 秒一次，和原来待机帧一轮（1.583 秒两次呼吸）差不多的观感
        return MathF.Sin(pet.TotalTime * MathF.PI * 2f / 3.2f);
    }

    public static void Render(
        Graphics g,
        int width,
        int height,
        PetBrain pet,
        PetRig? rig = null)
    {
        if (width <= 0 || height <= 0)
        {
            return;
        }

        float logicalToWindow = width / CanvasWidth;
        GraphicsState state = g.Save();
        try
        {
            // 秋千的绳子和板先画，用窗口像素坐标，不跟人物一起缩放。
            // 画在人前面（视觉层在人物后面）：坐着的时候板本来就该被大腿挡住中间，
            // 两侧各露出一截、上面连着两根绳，秋千就看得出来了；
            // 板要是盖在人身上，会从手背上横穿过去，像把两只手切了。


            // 原点 = 脚底中心
            g.TranslateTransform(width * 0.5f, height * BaselineRatio);
            g.ScaleTransform(logicalToWindow, logicalToWindow);;

            // 接触阴影画在脚底，不参与挤压 / 抬起
            SpritePainter.DrawShadow(g, pet, rig);

            // 秋千时先把人往上顶到"绳顶贴窗口上沿"（见 SwingHangLift 注释）。
            // 这一下必须是纯平移、且在所有缩放之前：它只改变素材落在窗口里的高度，
            // 不改变人物大小，缩放和旋转的支点仍然是"脚底往上 64.8"那块板面。
            if (pet.SwingHangBlend > 0.001f)
            {
                g.TranslateTransform(0f, -SwingHangLift * pet.SwingHangBlend);
            }

            // 秋千的前后荡：绕板面缩放整张素材（人 + 板 + 绳一起）。
            // 放在阴影之后是故意的 —— 影子落在地上，不该跟着人放大缩小；
            // 也不和旋转叠加，因为前后荡本来就不左右歪（SpinAngle 恒为 0）。
            // 绕板面而不是绕脚底：绕脚底缩，人会像被橡皮筋从地面拎起来；绕板面，
            // 坐的位置不动、只有头和脚往里收，才像"整个人往远处退了一点"。
            if (pet.State == PetState.Swing && MathF.Abs(pet.SwingScale - 1f) > 0.002f)
            {
                float boardY = pet.SpinPivotY;
                g.TranslateTransform(0f, -boardY);
                g.ScaleTransform(pet.SwingScale, pet.SwingScale);
                g.TranslateTransform(0f, boardY);
            }

            if (rig is not null)
            {
                g.ScaleTransform(rig.SquashX, rig.SquashY);
            }

            // 形象包没带待机序列帧时，不能让它像一张贴纸钉在桌面上：
            // 拿同一张静图做极轻的"呼吸"（纵向 0.9%、横向 -0.6%），绕脚底缩放，脚不会离开地面。
            // 幅度小到只在盯着看时才发现 —— 目的是"它是活的"，不是"它在动"。
            if (BreathAmount(pet) is { } breath && MathF.Abs(breath) > 0.001f)
            {
                g.ScaleTransform(1f - 0.006f * breath, 1f + 0.009f * breath);
            }

            // 跳跃上浮（大脑给的是物理像素，换算回逻辑像素）
            float lift = pet.VisualOffsetY / logicalToWindow;
            float reach = rig?.ReachY ?? 0f;
            float bob = rig?.WalkBob ?? 0f;
            if (MathF.Abs(lift + reach - bob) > 0.005f)
            {
                g.TranslateTransform(0f, lift + reach - bob);
            }

            float angle = (rig?.Tilt ?? 0f) + (rig?.WalkRoll ?? 0f);
            if (MathF.Abs(angle) > 0.005f)
            {
                // 站着时绕脚底转，人才像"钉"在地上；被拎起来时把旋转中心提到腰腹，
                // 否则整个身体会绕脚尖扫，看着像挂在钩子上的布偶。
                float pivot = rig?.PivotLift ?? 0f;
                if (pivot > 0.5f)
                {
                    g.TranslateTransform(0f, -pivot);
                    g.RotateTransform(angle);
                    g.TranslateTransform(0f, pivot);
                }
                else
                {
                    g.RotateTransform(angle);
                }
            }

            // 被甩出去的翻滚 / 荡秋千的摆动。放在同一个逻辑坐标系里，绕各自的支点转：
            // 支点由大脑给——甩飞是胸口，荡秋千是手抓的那个点（在屏幕上沿之外）。
            // 秋千时人只轻微跟倾（0.35 倍）：板始终水平、真人是重心随绳走、身子基本竖直，
            // 整体歪 15° 的话脚会横着荡出去、和板脱开（实机上看着像板没托住人）。
            float spin = pet.State == PetState.Swing ? pet.SpinAngle * 0.65f : pet.SpinAngle;

            // 甩飞时沿身体方向拉长一点，配合倾角才像"被丢出去"；
            // 只平移的话人看着像被抬着滑过去。
            // 侧着飞（侧身蹬腿帧）时拉伸要沿着飞行方向走，也就是水平拉长；
            // 之前一律垂直拉长，侧身飞起来看着是"人突然变高了"。
            // 幅度压得比垂直那版小：窗口只有 250 宽，倾斜 20° 时横向余量本来就不多，
            // 拉过头就会把脚甩出窗口（上一轮"飞到一半人头没了"就是这么来的）。
            float stretch = pet.AirStretch;
            if (stretch > 0.02f)
            {
                g.TranslateTransform(0f, -118f);
                if (pet.IsThrown)
                {
                    g.ScaleTransform(1f + 0.08f * stretch, 1f - 0.03f * stretch);
                }
                else
                {
                    g.ScaleTransform(1f - 0.07f * stretch, 1f + 0.10f * stretch);
                }

                g.TranslateTransform(0f, 118f);
            }

            if (MathF.Abs(spin) > 0.15f)
            {
                float pivotSpin = pet.SpinPivotY;
                g.TranslateTransform(0f, -pivotSpin);
                g.RotateTransform(spin);
                g.TranslateTransform(0f, pivotSpin);
            }

            // 进入立绘素材坐标（默认 384×768，脚底 192,752），脚底对回原点
            float artScale = ArtScale;

            g.ScaleTransform(artScale, artScale);
            g.TranslateTransform(-SpriteAssets.Instance.Skin.ViewFootX, -SpriteAssets.Instance.Skin.ViewFootY);
            SpritePainter.Draw(g, pet, rig);
        
        }
        finally
        {
            g.Restore(state);
        }


    }

}
