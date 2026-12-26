using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace DeskPet;

/// <summary>
/// 四视角画师：按骨架的转身量 / 背面权重，把四张透明整图叠成一只连续转身的小人。
///
/// 转身量 t 对应五个朝向锚点：
///   -1 左侧面 · -0.52 左四分之三 · 0 正面 · +0.52 右四分之三 · +1 右侧面
/// 相邻两个锚点之间按权重交叉淡化；弹簧会让它快速滑过去并轻轻回弹。
/// 背面（往屏幕上方走）单独用 Back 权重，从当前朝向淡入淡出。
/// </summary>
internal static class SpritePainter
{
    private static readonly Font ZzzFont = new("Segoe UI", 70f, FontStyle.Bold, GraphicsUnit.Pixel);
    private static readonly Font HeartFont = new("Segoe UI Symbol", 58f, FontStyle.Regular, GraphicsUnit.Pixel);

    /// <summary>眼珠横向 / 纵向能挪多少，按形象包里写的来（默认 12 / 7 素材像素）。</summary>
    private static float EyeShiftX => SkinCatalog.Current.EyeShiftX;

    private static float EyeShiftY => SkinCatalog.Current.EyeShiftY;

    /// <summary>
    /// 脚底的淡淡接触阴影（逻辑像素坐标，原点在脚底中心）。
    /// 阴影不跟着跳跃、走路颠动向上跑，所以它像贴在地面上，把人物"钉"住。
    /// </summary>
    public static void DrawShadow(Graphics g, PetBrain pet, PetRig? rig)
    {
        if (pet.State is PetState.Dragged or PetState.Climb or PetState.Swing || pet.Airborne)
        {
            return;
        }

        float jump = 0f;
        if (pet.State == PetState.Jump)
        {
            float p = Math.Clamp(pet.StateTime / Math.Max(0.05f, pet.StateDuration), 0f, 1f);
            jump = MathF.Sin(p * MathF.PI);
        }

        float w = 76f * (1f - 0.32f * jump);
        float h = 8.6f * (1f - 0.32f * jump);
        float alpha = 0.34f * (1f - 0.55f * jump);

        using var path = new GraphicsPath();
        path.AddEllipse(-w / 2f, -h / 2f + 1.2f, w, h);
        using var brush = new PathGradientBrush(path)
        {
            CenterColor = Color.FromArgb((int)(alpha * 100f), 25, 28, 36),
            SurroundColors = new[] { Color.FromArgb(0, 25, 28, 36) }
        };
        g.FillPath(brush, path);
    }

    /// <summary>在立绘素材坐标系里画画（384×768，脚底在 192,752）。</summary>
    public static void Draw(Graphics g, PetBrain pet, PetRig? rig)
    {
        SpriteAssets art = SpriteAssets.Instance;

        // 序列帧是一层层叠上去的，越"特殊"的状态盖得越上面：
        //   四视图立绘（底） → 侧身步态 → 正面走来 → 背面走开 → 正面待机呼吸 → 被拎起悬空。
        // 每层都按自己的混入比例定透明度，所以状态切换时是交叉淡化，不会硬切一帧。
        float walkWeight = art.WalkFrames.Length > 0 ? Math.Clamp(rig?.WalkBlend ?? 0f, 0f, 1f) : 0f;
        float frontWeight = art.WalkFrontFrames.Length > 0 ? Math.Clamp(rig?.WalkFrontBlend ?? 0f, 0f, 1f) : 0f;
        float backWeight = art.WalkBackFrames.Length > 0 ? Math.Clamp(rig?.WalkBackBlend ?? 0f, 0f, 1f) : 0f;
        float liftWeight = art.LiftFrames.Length > 0 ? Math.Clamp(rig?.LiftBlend ?? 0f, 0f, 1f) : 0f;
        float idleWeight = art.IdleFrames.Length > 0 ? Math.Clamp(rig?.IdleBlend ?? 0f, 0f, 1f) : 0f;
        float climbWeight = art.ClimbFrames.Length > 0 ? Math.Clamp(rig?.ClimbBlend ?? 0f, 0f, 1f) : 0f;
        float sitWeight = art.SitFrames.Length > 0 ? Math.Clamp(rig?.SitBlend ?? 0f, 0f, 1f) : 0f;
        float patWeight = art.PatFrames.Length > 0 ? Math.Clamp(rig?.PatBlend ?? 0f, 0f, 1f) : 0f;

        // 爬墙是"整层接管"的状态：它一出现，站姿 / 步态 / 悬空全部让位，
        // 否则半透明混着爬墙帧和站姿帧，会看到两个小人。
        liftWeight *= 1f - climbWeight;

        // 坐秋千是"整层接管"：素材里自带木板和吊绳，底下的悬空帧必须让位。
        liftWeight *= 1f - sitWeight;

        // 摸头反应帧也是整层接管：它和待机帧一样是"正脸整身"，
        // 底下哪怕只留一点站姿立绘，都会透出来一圈深色轮廓。
        liftWeight *= 1f - patWeight;

        // 三种步态是互斥的，但切换方向时会有一小段交叉（旧的淡出、新的淡入）。
        // 两个 0.5 叠起来正好是一张，超过 1 就归一化，免得过渡瞬间整个人发白变实。
        float bodyWalk = walkWeight + frontWeight + backWeight;
        if (bodyWalk > 1f)
        {
            walkWeight /= bodyWalk;
            frontWeight /= bodyWalk;
            backWeight /= bodyWalk;
            bodyWalk = 1f;
        }

        // 待机只在"纯待机"时露脸，走路 / 悬空 / 爬墙 / 坐秋千期间压掉，免得两层人物叠成双影。
        // 坐秋千以前漏了这一项：坐姿帧的木板下方是透明的，底下的站姿立绘从板下透出来，
        // 实机上就是"板下面多出两条发灰的裤腿"（灰是因为它只以 viewsWeight 的比例叠着）。
        float occupied = (1f - climbWeight) * (1f - sitWeight) * (1f - patWeight);
        walkWeight *= occupied;
        frontWeight *= occupied;
        backWeight *= occupied;
        idleWeight *= (1f - bodyWalk) * (1f - liftWeight) * occupied;

        float viewsWeight = (1f - bodyWalk) * (1f - idleWeight) * (1f - liftWeight) * occupied;
        if (viewsWeight > 0.004f)
        {
            DrawViews(g, pet, rig, viewsWeight);
        }

        if (walkWeight > 0.004f)
        {
            DrawWalk(g, pet, rig, art, walkWeight);
        }

        if (frontWeight > 0.004f)
        {
            DrawFrames(g, pet, rig, art.WalkFrontFrames, frontWeight, Cycle(art, "walk_front"), Mirror(art, "walk_front"));
        }

        if (backWeight > 0.004f)
        {
            DrawFrames(g, pet, rig, art.WalkBackFrames, backWeight, Cycle(art, "walk_back"), Mirror(art, "walk_back"));
        }

        // 循环长度、帧数都写在形象包的 skin.json 里，画师不再自己写死
        if (idleWeight > 0.004f)
        {
            DrawFrames(g, pet, rig, art.IdleFrames, idleWeight, Cycle(art, "idle"), Mirror(art, "idle"),
            eyeBase: art.IdleEyeBase, eyeDots: art.IdleEyeDots);
        }

        if (liftWeight > 0.004f)
        {
            DrawFrames(g, pet, rig, art.LiftFrames, liftWeight, Cycle(art, "lift"), Mirror(art, "lift"));
        }

        // 摸头帧：整层接管，它一出现就把下面所有层都压掉（见 occupied）。
        // 注意没有眼层 —— 这套素材眼睛本来就是闭着的，眼珠贴片盖上去会在闭着的眼睛上
        // 再画一个瞳孔，看着像"闭眼还睁着一只"。
        if (patWeight > 0.004f)
        {
            DrawFrames(g, pet, rig, art.PatFrames, patWeight, Cycle(art, "pat"), Mirror(art, "pat"));
        }

        // 坐秋千帧：素材自带木板和吊绳，整段直接用。
        if (sitWeight > 0.004f)
        {
            DrawFrames(g, pet, rig, art.SitFrames, sitWeight, Cycle(art, "sit"), Mirror(art, "sit"));
        }

        // 爬墙帧素材朝左（面朝左墙举手），爬右边框时靠 Facing 镜像
        if (climbWeight > 0.004f)
        {
            DrawFrames(g, pet, rig, art.ClimbFrames, climbWeight, Cycle(art, "climb"), Mirror(art, "climb"));
        }

        DrawMood(g, pet);
    }

    /// <summary>四张整图按转身量交叉淡化。alphaScale 用来在走路淡入时把整层压淡。</summary>
    private static void DrawViews(Graphics g, PetBrain pet, PetRig? rig, float alphaScale)
    {
        SpriteAssets art = SpriteAssets.Instance;

        float t = Math.Clamp(rig?.Turn ?? 0f, -1f, 1f);
        // 背面也不要长时间半透明叠影：只在 0.35~0.65 这一小段里快速淡入淡出
        float backRaw = Math.Clamp(rig?.Back ?? 0f, 0f, 1f);
        float back = Math.Clamp((backRaw - 0.35f) / 0.30f, 0f, 1f);

        if (back > 0.002f)
        {
            DrawWeighted(g, art.Images[(int)SpriteView.Back], back * alphaScale, mirror: false);
        }

        float horizontal = 1f - back;
        if (horizontal > 0.002f)
        {
            // 锚点：-1 左侧面，-0.52 左四分之三，0 正面，+0.52 右四分之三，+1 右侧面。
            // 锚点附近保持纯整图；只在相邻锚点之间的窄带（0.22）里交叉淡化，
            // 窄带越柔，弹簧快速穿过时越不容易看起来"跳帧"。
            float wSideL = 0f, wTqL = 0f, wFront = 0f, wTqR = 0f, wSideR = 0f;
            if (t <= -0.81f)
            {
                wSideL = 1f;
            }
            else if (t < -0.65f)
            {
                float u = Smooth((-0.65f - t) / 0.16f);
                wSideL = u;
                wTqL = 1f - u;
            }
            else if (t <= -0.37f)
            {
                wTqL = 1f;
            }
            else if (t < -0.21f)
            {
                float u = Smooth((-0.21f - t) / 0.16f);
                wTqL = u;
                wFront = 1f - u;
            }
            else if (t <= 0.21f)
            {
                wFront = 1f;
            }
            else if (t < 0.37f)
            {
                float u = Smooth((t - 0.21f) / 0.16f);
                wTqR = u;
                wFront = 1f - u;
            }
            else if (t <= 0.65f)
            {
                wTqR = 1f;
            }
            else if (t < 0.81f)
            {
                float u = Smooth((t - 0.65f) / 0.16f);
                wTqR = 1f - u;
                wSideR = u;
            }
            else
            {
                wSideR = 1f;
            }

            float k = horizontal * alphaScale;
            if (wSideL > 0.003f) DrawWeighted(g, art.Images[(int)SpriteView.Side], wSideL * k, mirror: false);
            if (wTqL > 0.003f) DrawWeighted(g, art.Images[(int)SpriteView.ThreeQuarter], wTqL * k, mirror: false);
            if (wFront > 0.003f)
            {
                DrawWeighted(g, art.Images[(int)SpriteView.Front], wFront * k, mirror: false);
                DrawEyePatch(g, art.FrontEyeBase, art.FrontEyeDots, pet, rig, wFront * k);
            }
            if (wTqR > 0.003f) DrawWeighted(g, art.Images[(int)SpriteView.ThreeQuarter], wTqR * k, mirror: true);
            if (wSideR > 0.003f) DrawWeighted(g, art.Images[(int)SpriteView.Side], wSideR * k, mirror: true);
        }
    }

    /// <summary>这套帧一轮多少秒（来自形象包，缺省用内置形象的数）。</summary>
    private static float Cycle(SpriteAssets art, string kind)
    {
        return art.Skin.FrameSet(kind)?.CycleSeconds ?? 1f;
    }

    /// <summary>这套帧朝右时要不要镜像（素材朝左的才需要）。</summary>
    private static bool Mirror(SpriteAssets art, string kind)
    {
        return art.Skin.FrameSet(kind)?.MirrorByFacing ?? false;
    }

    /// <summary>0~1 的平滑过渡，让交叉淡化的速度两头慢中间快。</summary>
    private static float Smooth(float x)
    {
        x = Math.Clamp(x, 0f, 1f);
        return x * x * (3f - 2f * x);
    }

    /// <summary>
    /// 侧身走路：按时间轮序列帧。帧里已经画好了迈步、抬脚和身体起伏，
    /// 这里只负责对齐锚点、按朝向镜像、按 weight 定透明度。素材朝左，向右走时绕脚底中线翻转。
    /// </summary>
    private static void DrawWalk(Graphics g, PetBrain pet, PetRig? rig, SpriteAssets art, float weight)
    {
        Bitmap[] frames = art.WalkFrames;

        // 一轮多少秒来自形象包；被甩出去时按 0.55 倍速播——
        // 原来那种速度挂在空中看就是慢动作，蹬快一点才像在挣扎。
        float cycle = Cycle(art, "walk") * (pet.IsThrown ? 0.55f : 1f);
        DrawFrames(g, pet, rig, frames, weight, cycle, Mirror(art, "walk"));
    }

    /// <summary>
    /// 通用序列帧播放：所有帧共用同一套"脚底锚点"平移（锚点来自形象包）。
    /// 相位用骨架的全局时钟，反复进出状态也不会每次从第一帧重来。
    /// </summary>
    private static void DrawFrames(Graphics g, PetBrain pet, PetRig? rig, Bitmap[] frames, float weight, float cycleSeconds, bool mirrorByFacing,
        Bitmap[]? eyeBase = null, Bitmap[]? eyeDots = null)
    {
        if (frames.Length == 0 || weight <= 0.004f)
        {
            return;
        }

        float clock = rig?.AnimTime ?? pet.StateTime;
        float phase = clock % cycleSeconds / cycleSeconds * frames.Length;
        int index = Math.Clamp((int)phase, 0, frames.Length - 1);

        SkinDefinition skin = SpriteAssets.Instance.Skin;
        GraphicsState state = g.Save();
        try
        {
            // 从整图坐标系挪到序列帧坐标系（脚底锚点对齐）
            g.TranslateTransform(
                skin.ViewFootX - skin.FrameFootX,
                skin.ViewFootY - skin.FrameFootY);

            // 序列帧素材是朝左画的（侧身步态、爬墙都是），
            // 所以朝右（Facing>=0）走时才需要绕脚底中线翻过来。
            if (mirrorByFacing && pet.Facing >= 0)
            {
                g.TranslateTransform(skin.FrameFootX * 2f, 0f);
                g.ScaleTransform(-1f, 1f);
            }

            Bitmap bmp = frames[index];
            if (weight >= 0.997f)
            {
                g.DrawImageUnscaled(bmp, 0, 0);
            }
            else
            {
                using var attrs = new ImageAttributes();
                attrs.SetColorMatrix(new ColorMatrix { Matrix33 = weight });
                g.DrawImage(
                    bmp,
                    new Rectangle(0, 0, bmp.Width, bmp.Height),
                    0, 0, bmp.Width, bmp.Height,
                    GraphicsUnit.Pixel,
                    attrs);
            }

            // 待机帧的眼层：和帧同一套 512 坐标系，照 0,0 画就对齐
            if (eyeBase != null && eyeDots != null && index < eyeBase.Length && index < eyeDots.Length)
            {
                DrawEyePatch(g, eyeBase[index], eyeDots[index], pet, rig, weight);
            }
        }
        finally
        {
            g.Restore(state);
        }
    }

    /// <summary>
    /// 眼神跟随：base 把原图的瞳孔高光补成一片虹膜，dots 再按鼠标方向平移几像素盖上去。
    /// 为什么不直接挪整颗眼珠：这张素材上眼睑压着虹膜上沿，把虹膜整块抹白会把眼型糊掉；
    /// 而瞳孔和高光四周全是虹膜，抹掉补回来不留痕，挪位之后"眼神看哪"一样读得出来。
    /// 偏移量是死数、不跟窗口大小走——眼珠本身只有 5 个逻辑像素宽，按比例放大就成了斜视。
    /// </summary>
    private static void DrawEyePatch(Graphics g, Bitmap? baseBmp, Bitmap? dotsBmp, PetBrain pet, PetRig? rig, float weight)
    {
        if (baseBmp == null || dotsBmp == null || weight <= 0.004f)
        {
            return;
        }

        float lookX = Math.Clamp(rig?.EyeX ?? pet.LookDirX, -1f, 1f);
        float lookY = Math.Clamp(rig?.EyeY ?? pet.LookDirY, -1f, 1f);
        int ox = (int)MathF.Round(lookX * EyeShiftX);
        int oy = (int)MathF.Round(lookY * EyeShiftY);

        using var attrs = new ImageAttributes();
        attrs.SetColorMatrix(new ColorMatrix { Matrix33 = weight });
        g.DrawImage(
            baseBmp,
            new Rectangle(0, 0, baseBmp.Width, baseBmp.Height),
            0, 0, baseBmp.Width, baseBmp.Height,
            GraphicsUnit.Pixel,
            attrs);
        g.DrawImage(
            dotsBmp,
            new Rectangle(ox, oy, dotsBmp.Width, dotsBmp.Height),
            0, 0, dotsBmp.Width, dotsBmp.Height,
            GraphicsUnit.Pixel,
            attrs);
    }

    private static void DrawWeighted(Graphics g, Bitmap bmp, float weight, bool mirror)
    {
        if (weight <= 0.003f)
        {
            return;
        }

        GraphicsState state = g.Save();
        try
        {
            if (mirror)
            {
                // 绕脚底中线（x = 整图脚底锚点）水平翻转
                g.TranslateTransform(SpriteAssets.Instance.Skin.ViewFootX * 2f, 0f);
                g.ScaleTransform(-1f, 1f);
            }

            if (weight >= 0.997f)
            {
                g.DrawImageUnscaled(bmp, 0, 0);
            }
            else
            {
                using var attrs = new ImageAttributes();
                attrs.SetColorMatrix(new ColorMatrix { Matrix33 = weight });
                g.DrawImage(
                    bmp,
                    new Rectangle(0, 0, bmp.Width, bmp.Height),
                    0, 0, bmp.Width, bmp.Height,
                    GraphicsUnit.Pixel,
                    attrs);
            }
        }
        finally
        {
            g.Restore(state);
        }
    }

    private static void DrawMood(Graphics g, PetBrain pet)
    {
        SkinDefinition skin = SpriteAssets.Instance.Skin;
        if (pet.State == PetState.Sleep)
        {
            // 三个 z 轮流从脑袋右边飘上去（起点按形象包里的体型定）
            for (int i = 0; i < 3; i++)
            {
                float p = (pet.StateTime * 0.42f + i / 3f) % 1f;
                int alpha = (int)(MathF.Sin(p * MathF.PI) * 225f);
                if (alpha <= 4) continue;
                float x = skin.ZzzX + i * 8f + p * 26f;
                float y = skin.ZzzY - p * 66f + i * 9f;
                using var brush = new SolidBrush(Color.FromArgb(alpha, 70, 86, 128));
                g.DrawString("z", ZzzFont, brush, x, y);
            }
        }
        else if (pet.State == PetState.Happy)
        {
            // 被摸头 / 被戳时从头顶冒小爱心
            float[] heartX = { skin.HeartX1, skin.HeartX2, skin.HeartX3 };
            for (int i = 0; i < 3; i++)
            {
                float p = (pet.StateTime * 0.85f + i * 0.3f) % 1f;
                int alpha = (int)(MathF.Sin(p * MathF.PI) * 235f);
                if (alpha <= 4) continue;
                float x = heartX[i] + MathF.Sin((p + i) * 6f) * 5f;
                float y = skin.HeartY - p * 72f - i * 5f;
                using var brush = new SolidBrush(Color.FromArgb(alpha, 255, 102, 140));
                g.DrawString("♥", HeartFont, brush, x, y);
            }
        }
    }
}


