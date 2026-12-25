using System.Drawing.Drawing2D;

namespace DeskPet;

/// <summary>
/// 开发辅助：不启动桌宠，把各个状态 / 视线方位 / 转身过程渲染成对照图。
/// 用法（在 exe 所在目录）：
///   DeskPet.exe --preview 输出.png     六个状态
///   DeskPet.exe --looktest 输出.png    视线 5×3 方位对照
///   DeskPet.exe --timeline 输出.png    鼠标从左跳到右的弹性转身过程
///   DeskPet.exe --walk 输出.png        走路循环逐帧
/// </summary>
internal static class PreviewRenderer
{
    private static readonly Color Paper = Color.FromArgb(255, 250, 248, 245);
    private static readonly Color LabelColor = Color.FromArgb(150, 60, 60, 74);
    private static readonly Color GridColor = Color.FromArgb(255, 220, 218, 214);

    private static readonly Font LabelFont = new("Microsoft YaHei UI", 9f, FontStyle.Regular);
    private static readonly Font SmallFont = new("Microsoft YaHei UI", 8.2f, FontStyle.Regular);
    private static readonly Font TitleFont = new("Microsoft YaHei UI", 10.5f, FontStyle.Bold);

    public static void RenderTo(string path)
    {
        (string Name, PetState State)[] states =
        {
            ("发呆 · 正面", PetState.Idle),
            ("走路 · 侧面", PetState.Walk),
            ("开心 · 冒出爱心", PetState.Happy),
            ("跳一下", PetState.Jump),
            ("睡着 · zzz", PetState.Sleep),
            ("被拎起来", PetState.Dragged)
        };

        int cw = (int)PetRenderer.CanvasWidth;
        int ch = (int)PetRenderer.CanvasHeight;
        int cols = states.Length;

        using var bitmap = new Bitmap(cw * cols, ch);
        using var g = Graphics.FromImage(bitmap);
        g.Clear(Paper);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;

        var neutral = new Point(cw / 2, (int)(ch * 0.38f));

        for (int col = 0; col < cols; col++)
        {
            PetState state = states[col].State;
            var brain = CreateBrain(cw, ch);
            var rig = new PetRig();
            brain.SetFacing(1);

            switch (state)
            {
                case PetState.Walk:
                    brain.SetState(PetState.Walk, 6f);
                    Step(brain, rig, neutral, 45);
                    break;
                case PetState.Happy:
                    Step(brain, rig, neutral, 20);
                    brain.Cheer(1.5f);
                    Step(brain, rig, neutral, 9);
                    break;
                case PetState.Jump:
                    Step(brain, rig, neutral, 20);
                    brain.SetState(PetState.Jump, 0.95f);
                    Step(brain, rig, neutral, 10);
                    break;
                case PetState.Sleep:
                    Step(brain, rig, neutral, 20);
                    brain.Sleep(20f);
                    Step(brain, rig, neutral, 42);
                    break;
                case PetState.Dragged:
                    Step(brain, rig, neutral, 20);
                    brain.BeginDrag();
                    for (int i = 0; i < 18; i++)
                    {
                        brain.X += 6f;
                        brain.Update(1f / 30f, neutral);
                        rig.Update(1f / 30f, brain);
                    }
                    break;
                default:
                    Step(brain, rig, neutral, 30);
                    break;
            }

            var cell = new Rectangle(col * cw, 0, cw, ch);
            GraphicsState gs = g.Save();
            g.SetClip(cell);
            g.TranslateTransform(cell.X, cell.Y);
            PetRenderer.Render(g, cw, ch, brain, rig);
            g.Restore(gs);

            g.DrawRectangle(new Pen(GridColor), cell);
            g.DrawString(states[col].Name, LabelFont, new SolidBrush(LabelColor), cell.X + 10, cell.Y + 8);
        }

        bitmap.Save(path, System.Drawing.Imaging.ImageFormat.Png);
    }

    /// <summary>5 列（看左远 → 看右远）× 3 行（上看 / 平视 / 下看）的视线与转身对照。</summary>
    public static void RenderLookTest(string path)
    {
        float[] lookX = { -1f, -0.5f, 0f, 0.5f, 1f };
        float[] lookY = { -1f, 0f, 1f };
        string[] colNames = { "左远", "左近", "正中", "右近", "右远" };
        string[] rowNames = { "上看", "平视", "下看" };

        int cw = (int)PetRenderer.CanvasWidth;
        int ch = (int)PetRenderer.CanvasHeight;
        const int top = 34;

        using var bitmap = new Bitmap(cw * lookX.Length, ch * lookY.Length + top);
        using var g = Graphics.FromImage(bitmap);
        g.Clear(Paper);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
        g.DrawString("视线九宫格（5×3）：转身量决定用正面 / 四分之三侧 / 侧面，倾斜与探身随鼠标方向变化",
            TitleFont, new SolidBrush(LabelColor), 12, 8);

        for (int row = 0; row < lookY.Length; row++)
        {
            for (int col = 0; col < lookX.Length; col++)
            {
                var brain = CreateBrain(cw, ch);
                var rig = new PetRig();
                // 固定成"发呆很久"，免得测试视线的几秒里随机切换到走路
                brain.SetState(PetState.Idle, 99999f);
                float faceY = brain.Y + brain.Height * 0.36f;
                var cursor = new Point(
                    (int)(brain.FootScreenX + lookX[col] * brain.Width * 1.05f),
                    (int)(faceY + lookY[row] * brain.Height * 0.95f));

                Step(brain, rig, cursor, 75);

                var cell = new Rectangle(col * cw, top + row * ch, cw, ch);
                GraphicsState gs = g.Save();
                g.SetClip(cell);
                g.TranslateTransform(cell.X, cell.Y);
                PetRenderer.Render(g, cw, ch, brain, rig);
                g.Restore(gs);

                g.DrawRectangle(new Pen(GridColor), cell);
                g.DrawString($"{rowNames[row]} · {colNames[col]}", LabelFont, new SolidBrush(LabelColor), cell.X + 8, cell.Y + 6);
                g.DrawString($"转身 {rig.Turn:+0.00;-0.00;0.00}   倾斜 {rig.Tilt:+0.0;-0.0;0.0}°   探身 {rig.ReachY:+0.0;-0.0;0.0}",
                    SmallFont, new SolidBrush(LabelColor), cell.X + 8, cell.Y + 24);
            }
        }

        bitmap.Save(path, System.Drawing.Imaging.ImageFormat.Png);
    }

    /// <summary>鼠标从最左瞬间跳到最右，每隔 40ms 截一帧，看转身的惯性和回弹。</summary>
    public static void RenderTimeline(string path, int frames = 12, float step = 0.04f)
    {
        int cw = (int)PetRenderer.CanvasWidth;
        int ch = (int)PetRenderer.CanvasHeight;
        const int top = 30;

        var brain = CreateBrain(cw, ch);
        var rig = new PetRig();
        brain.SetState(PetState.Idle, 99999f);
        float faceY = brain.Y + brain.Height * 0.36f;

        var left = new Point((int)(brain.FootScreenX - brain.Width * 1.05f), (int)faceY);
        var right = new Point((int)(brain.FootScreenX + brain.Width * 1.05f), (int)faceY);

        Step(brain, rig, left, 120);

        using var bitmap = new Bitmap(cw * frames, ch + top);
        using var g = Graphics.FromImage(bitmap);
        g.Clear(Paper);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
        g.DrawString("鼠标从最左跳到最右：转身量先快速滑过去，再轻轻回弹到位",
            TitleFont, new SolidBrush(LabelColor), 12, 7);

        for (int i = 0; i < frames; i++)
        {
            if (i > 0)
            {
                brain.Update(step, right);
                rig.Update(step, brain);
            }

            var cell = new Rectangle(i * cw, top, cw, ch);
            GraphicsState gs = g.Save();
            g.SetClip(cell);
            g.TranslateTransform(cell.X, cell.Y);
            PetRenderer.Render(g, cw, ch, brain, rig);
            g.Restore(gs);

            g.DrawRectangle(new Pen(GridColor), cell);
            g.DrawString($"+{i * step * 1000f:F0} ms", LabelFont, new SolidBrush(LabelColor), cell.X + 8, cell.Y + 6);
            g.DrawString($"转身 {rig.Turn:+0.000;-0.000;0.000}", SmallFont, new SolidBrush(LabelColor), cell.X + 8, cell.Y + 24);
            g.DrawString($"倾斜 {rig.Tilt:+0.0;-0.0;0.0}°", SmallFont, new SolidBrush(LabelColor), cell.X + 8, cell.Y + 38);
        }

        bitmap.Save(path, System.Drawing.Imaging.ImageFormat.Png);
    }

    /// <summary>侧面走路一轮 12 帧：两脚交替迈出、落脚、抬腿。</summary>
    public static void RenderWalkCycle(string path, int frames = 12, float step = 0.087f)
    {
        int cw = (int)PetRenderer.CanvasWidth;
        int ch = (int)PetRenderer.CanvasHeight;
        const int top = 30;

        var brain = CreateBrain(cw, ch);
        var rig = new PetRig();
        var neutral = new Point(cw / 2, (int)(ch * 0.38f));
        // 先让它站在右侧看一会儿，把转身弹簧稳定在"右侧面"，再开始走，
        // 这样逐帧图只展示步态，不掺入从正面转过去的过渡帧。
        var lookRight = new Point(cw * 3, (int)(ch * 0.38f));
        brain.SetState(PetState.Idle, 99999f);
        Step(brain, rig, lookRight, 60);
        brain.SetFacing(1);
        brain.SetState(PetState.Walk, 9999f);
        Step(brain, rig, lookRight, 15);
        // 走起来以后 UpdateWalk 会按目标点重设 Facing，上面那句 SetFacing 会被冲掉，
        // 结果这张图一直是"朝左走"，看着像镜像反了。这里再钉一次。
        brain.SetFacing(1);
        brain.X = 0f;

        using var bitmap = new Bitmap(cw * frames, ch + top);
        using var g = Graphics.FromImage(bitmap);
        g.Clear(Paper);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
        g.DrawString("走路循环（侧面朝右，一轮 1.04 秒）：左脚迈出 → 并拢 → 右脚迈出 → 并拢",
            TitleFont, new SolidBrush(LabelColor), 12, 7);

        for (int i = 0; i < frames; i++)
        {
            var cell = new Rectangle(i * cw, top, cw, ch);
            GraphicsState gs = g.Save();
            g.SetClip(cell);
            g.TranslateTransform(cell.X, cell.Y);
            // Update 每帧都会按走路目标点重设 Facing，落到 -1 就画成朝左了。
            // 这张图是给人看"朝右走的步态"，渲染前钉住朝向。
            brain.SetFacing(1);
            PetRenderer.Render(g, cw, ch, brain, rig);
            g.Restore(gs);

            g.DrawRectangle(new Pen(GridColor), cell);
            g.DrawString($"+{i * step * 1000f:F0} ms", LabelFont, new SolidBrush(LabelColor), cell.X + 8, cell.Y + 6);
            // 每格都把它摆回格子中间：不然走路速度会让它一格一格漂出画面，
            // 也没法直接对比两腿的相对位置
            brain.X = 0f;
            brain.Update(step, neutral);
            rig.Update(step, brain);
        }

        bitmap.Save(path, System.Drawing.Imaging.ImageFormat.Png);
    }

    /// <summary>正面待机一轮 10 帧：呼吸起伏 + 眨眼，脚底始终钉在原地。</summary>
    public static void RenderIdleCycle(string path, int frames = 10, float step = 0.1583f)
    {
        int cw = (int)PetRenderer.CanvasWidth;
        int ch = (int)PetRenderer.CanvasHeight;
        const int top = 30;

        var brain = CreateBrain(cw, ch);
        var rig = new PetRig();
        brain.X = 0f;
        var neutral = new Point((int)brain.FootScreenX, (int)(ch * 0.38f));
        brain.SetState(PetState.Idle, 99999f);
        Step(brain, rig, neutral, 60);

        using var bitmap = new Bitmap(cw * frames, ch + top);
        using var g = Graphics.FromImage(bitmap);
        g.Clear(Paper);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
        g.DrawString("原地待机循环（正面，一轮 1.58 秒）：肩膀随呼吸起伏、眨眼，脚不动",
            TitleFont, new SolidBrush(LabelColor), 12, 7);

        for (int i = 0; i < frames; i++)
        {
            var cell = new Rectangle(i * cw, top, cw, ch);
            GraphicsState gs = g.Save();
            g.SetClip(cell);
            g.TranslateTransform(cell.X, cell.Y);
            PetRenderer.Render(g, cw, ch, brain, rig);
            g.Restore(gs);

            g.DrawRectangle(new Pen(GridColor), cell);
            g.DrawString($"+{i * step * 1000f:F0} ms", LabelFont, new SolidBrush(LabelColor), cell.X + 8, cell.Y + 6);
            brain.X = 0f;
            brain.Update(step, neutral);
            rig.Update(step, brain);
        }

        bitmap.Save(path, System.Drawing.Imaging.ImageFormat.Png);
    }

    /// <summary>被摸头一轮 40 帧（1.63 秒）：闭眼、脸红、头左右轻晃，脚底始终钉在原地。</summary>
    public static void RenderPatCycle(string path, int frames = 20, float step = 0.0408f)
    {
        int cw = (int)PetRenderer.CanvasWidth;
        int ch = (int)PetRenderer.CanvasHeight;
        const int top = 30;

        var brain = CreateBrain(cw, ch);
        var rig = new PetRig();
        brain.X = 0f;
        var neutral = new Point((int)brain.FootScreenX, (int)(ch * 0.38f));
        brain.SetState(PetState.Idle, 99999f);
        Step(brain, rig, neutral, 30);
        // 摸头靠 PetForm 每帧 PatHover 续命；这里手动续上，让整段都保持在"被摸"状态
        brain.PatHover(99999f);
        Step(brain, rig, neutral, 40);

        using var bitmap = new Bitmap(cw * frames, ch + top);
        using var g = Graphics.FromImage(bitmap);
        g.Clear(Paper);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
        g.DrawString("被摸头循环（正面，一轮 1.63 秒）：闭眼、脸红、头左右各歪 6 度，脚不动",
            TitleFont, new SolidBrush(LabelColor), 12, 7);

        for (int i = 0; i < frames; i++)
        {
            var cell = new Rectangle(i * cw, top, cw, ch);
            GraphicsState gs = g.Save();
            g.SetClip(cell);
            g.TranslateTransform(cell.X, cell.Y);
            PetRenderer.Render(g, cw, ch, brain, rig);
            g.Restore(gs);

            g.DrawRectangle(new Pen(GridColor), cell);
            g.DrawString($"+{i * step * 1000f:F0} ms", LabelFont, new SolidBrush(LabelColor), cell.X + 8, cell.Y + 6);
            brain.X = 0f;
            brain.PatHover(99999f);
            brain.Update(step, neutral);
            rig.Update(step, brain);
        }

        bitmap.Save(path, System.Drawing.Imaging.ImageFormat.Png);
    }

    /// <summary>被拎起来一轮 8 帧：人物离地、手臂自然下垂、身体轻轻晃。</summary>
    public static void RenderLiftCycle(string path, int frames = 8, float step = 0.203f)
    {
        int cw = (int)PetRenderer.CanvasWidth;
        int ch = (int)PetRenderer.CanvasHeight;
        const int top = 30;

        var brain = CreateBrain(cw, ch);
        var rig = new PetRig();
        brain.X = 0f;
        var neutral = new Point((int)brain.FootScreenX, (int)(ch * 0.38f));
        brain.SetState(PetState.Idle, 99999f);
        Step(brain, rig, neutral, 40);
        brain.BeginDrag();
        Step(brain, rig, neutral, 10);

        using var bitmap = new Bitmap(cw * frames, ch + top);
        using var g = Graphics.FromImage(bitmap);
        g.Clear(Paper);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
        g.DrawString("被拎起来悬空循环（一轮 1.58 秒）：双脚离地、双臂下垂、身体轻摆",
            TitleFont, new SolidBrush(LabelColor), 12, 7);

        for (int i = 0; i < frames; i++)
        {
            var cell = new Rectangle(i * cw, top, cw, ch);
            GraphicsState gs = g.Save();
            g.SetClip(cell);
            g.TranslateTransform(cell.X, cell.Y);
            PetRenderer.Render(g, cw, ch, brain, rig);
            g.Restore(gs);

            g.DrawRectangle(new Pen(GridColor), cell);
            g.DrawString($"+{i * step * 1000f:F0} ms", LabelFont, new SolidBrush(LabelColor), cell.X + 8, cell.Y + 6);
            g.DrawString($"悬空 {rig.LiftBlend:F2}", SmallFont, new SolidBrush(LabelColor), cell.X + 8, cell.Y + 24);
            brain.X = 0f;
            brain.Update(step, neutral);
            rig.Update(step, brain);
        }

        bitmap.Save(path, System.Drawing.Imaging.ImageFormat.Png);
    }

    /// <summary>松手落地逐帧：看下落全程是不是保持悬空姿态、落地那一下有没有"多踩一级台阶"。</summary>
    public static void RenderDrop(string path, int frames = 18, float step = 1f / 30f)
    {
        int cw = (int)PetRenderer.CanvasWidth;
        int ch = (int)PetRenderer.CanvasHeight;
        const int top = 30;
        // 画布上方多留一段，好在同格里看见"从多高掉下来"——人物本身会被平移上去
        const int headroom = 170;

        var brain = CreateBrain(cw, ch);
        var rig = new PetRig();
        brain.X = 0f;
        var neutral = new Point((int)brain.FootScreenX, (int)(ch * 0.38f));
        brain.SetState(PetState.Idle, 99999f);
        Step(brain, rig, neutral, 30);

        float groundY = brain.Y;
        brain.BeginDrag();
        Step(brain, rig, neutral, 12);
        brain.Y -= 150f;                      // 拎到半空
        Step(brain, rig, neutral, 8);
        brain.EndDrag();                      // 松手

        using var bitmap = new Bitmap(cw * frames, ch + top + headroom);        using var g = Graphics.FromImage(bitmap);
        g.Clear(Paper);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
        g.DrawString("松手落地逐帧：下落全程应该一直是悬空姿态（手臂下垂、双脚并拢），落地那一帧才切站姿并压一下",
            TitleFont, new SolidBrush(LabelColor), 12, 7);

        float groundScreen = groundY + brain.Height * PetBrain.FootRatio;
        int cellHeight = ch + headroom;
        // 人物"脚底踩在格子最下沿"时，画布原点的纵向偏移；往上再抬 airGap 就是离地高度
        float baseOffset = ch - ch * PetBrain.FootRatio + headroom;

        for (int i = 0; i < frames; i++)
        {
            // 人物自身坐标随重力上移，渲染前临时按"离地多少"把它摆进格子里
            float airGap = Math.Clamp(groundScreen - brain.FootScreenY, 0f, headroom);
            float savedY = brain.Y;
            brain.Y += airGap;

            var cell = new Rectangle(i * cw, top, cw, cellHeight);
            GraphicsState gs = g.Save();
            g.SetClip(cell);
            g.TranslateTransform(cell.X, cell.Y + baseOffset - airGap);
            PetRenderer.Render(g, cw, ch, brain, rig);
            g.Restore(gs);
            brain.Y = savedY;

            g.DrawRectangle(new Pen(GridColor), cell);
            g.DrawString($"+{i * step * 1000f:F0} ms", LabelFont, new SolidBrush(LabelColor), cell.X + 8, cell.Y + 6);
            g.DrawString($"悬空 {rig.LiftBlend:F2}  空中 {(brain.Airborne ? "是" : "否")}  离地 {airGap:F0}",
                SmallFont, new SolidBrush(LabelColor), cell.X + 8, cell.Y + 24);
            brain.X = 0f;
            brain.Update(step, neutral);
            rig.Update(step, brain);
        }

        bitmap.Save(path, System.Drawing.Imaging.ImageFormat.Png);
    }

    /// <summary>
    /// 纵向行走逐帧：上半排往屏幕上方走（应露背影、腿在迈），下半排往屏幕下方走（正面朝你走来）。
    /// 用来确认上下走不再退化成"四视图整图平移"。
    /// </summary>
    public static void RenderVerticalWalk(string path, int perDir = 6, float step = 0.11f)
    {
        int cw = (int)PetRenderer.CanvasWidth;
        int ch = (int)PetRenderer.CanvasHeight;
        const int top = 30;

        var brain = CreateBrain(cw, ch);
        var rig = new PetRig();
        brain.X = 0f;
        brain.SetMode(RoamMode.Chase);
        brain.SetState(PetState.Idle, 99999f);
        var neutral = new Point((int)brain.FootScreenX, (int)(ch * 0.38f));
        Step(brain, rig, neutral, 20);

        using var bitmap = new Bitmap(cw * perDir, ch * 2 + top);
        using var g = Graphics.FromImage(bitmap);
        g.Clear(Paper);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
        g.DrawString("纵向行走：上排往屏幕上方走（背影 + 迈步），下排往屏幕下方走（正面朝镜头走来）",
            TitleFont, new SolidBrush(LabelColor), 12, 7);

        int cell = 0;
        foreach (bool upward in new[] { true, false })
        {
            brain.X = 0f;
            for (int i = 0; i < perDir; i++)
            {
                var cursor = new Point(
                    (int)brain.FootScreenX,
                    upward ? -(int)(ch * 3f) : (int)(ch * 4f));

                // 每帧都把它拉回中间，不然会一路走出画面
                float midX = 0f;
                brain.Update(step, cursor);
                brain.X = midX;
                rig.Update(step, brain);

                var rect = new Rectangle(cell % perDir * cw, top + (cell / perDir) * ch, cw, ch);
                GraphicsState gs = g.Save();
                g.SetClip(rect);
                g.TranslateTransform(rect.X, rect.Y);
                PetRenderer.Render(g, cw, ch, brain, rig);
                g.Restore(gs);

                g.DrawRectangle(new Pen(GridColor), rect);
                g.DrawString($"{(upward ? "往上走" : "往下走")} +{i * step * 1000f:F0} ms", LabelFont,
                    new SolidBrush(LabelColor), rect.X + 8, rect.Y + 6);
                g.DrawString($"侧身 {rig.WalkBlend:F2}  迎面 {rig.WalkFrontBlend:F2}  背身 {rig.WalkBackBlend:F2}",
                    SmallFont, new SolidBrush(LabelColor), rect.X + 8, rect.Y + 24);
                g.DrawString($"方向 {brain.MoveDirX:+0.00;-0.00;0.00}, {brain.MoveDirY:+0.00;-0.00;0.00}",
                    SmallFont, new SolidBrush(LabelColor), rect.X + 8, rect.Y + 38);
                cell++;
            }

            // 反过来走之前先让它停干净，免得背身权重还没落下来就开始正面走
            brain.SetState(PetState.Idle, 0.1f);
            Step(brain, rig, neutral, 20);
        }

        bitmap.Save(path, System.Drawing.Imaging.ImageFormat.Png);
    }

    /// <summary>
    /// 追鼠标的朝向对照：鼠标在左 / 在右各截几帧，并标出 Facing 与 ViewTurn。
    /// Facing = +1 表示"朝右"（侧身帧会镜像），-1 表示"朝左"（用原图）。
    /// </summary>
    public static void RenderChaseDirection(string path, int perSide = 5, float step = 0.12f)
    {
        int cw = (int)PetRenderer.CanvasWidth;
        int ch = (int)PetRenderer.CanvasHeight;
        const int top = 30;

        var brain = CreateBrain(cw, ch);
        var rig = new PetRig();
        brain.X = 0f;
        brain.SetMode(RoamMode.Chase);
        brain.SetState(PetState.Idle, 99999f);
        var neutral = new Point((int)brain.FootScreenX, (int)(ch * 0.38f));
        Step(brain, rig, neutral, 20);

        using var bitmap = new Bitmap(cw * perSide * 2, ch + top);
        using var g = Graphics.FromImage(bitmap);
        g.Clear(Paper);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
        g.DrawString("追鼠标的朝向：左半边鼠标在左侧、右半边在右侧。Facing +1 = 朝右（镜像），-1 = 朝左（原图）",
            TitleFont, new SolidBrush(LabelColor), 12, 7);

        int cell = 0;
        foreach (bool toRight in new[] { false, true })
        {
            var cursor = new Point(
                toRight ? (int)(brain.FootScreenX + brain.Width * 4f) : (int)(brain.FootScreenX - brain.Width * 4f),
                (int)(ch * 0.38f));

            for (int i = 0; i < perSide; i++)
            {
                brain.Update(step, cursor);
                rig.Update(step, brain);

                var rect = new Rectangle(cell * cw, top, cw, ch);
                GraphicsState gs = g.Save();
                g.SetClip(rect);
                g.TranslateTransform(rect.X, rect.Y);
                PetRenderer.Render(g, cw, ch, brain, rig);
                g.Restore(gs);

                g.DrawRectangle(new Pen(GridColor), rect);
                g.DrawString($"鼠标在{(toRight ? "右" : "左")} +{i * step * 1000f:F0} ms", LabelFont,
                    new SolidBrush(LabelColor), rect.X + 8, rect.Y + 6);
                g.DrawString($"Facing {brain.Facing:+0;-0;0}   转身 {rig.Turn:+0.00;-0.00;0.00}   方向 {brain.MoveDirX:+0.00;-0.00;0.00}",
                    SmallFont, new SolidBrush(LabelColor), rect.X + 8, rect.Y + 24);
                cell++;
            }

            // 换边之前把它摆回中间，不然它已经跑到左边去了
            brain.X = 0f;
        }

        bitmap.Save(path, System.Drawing.Imaging.ImageFormat.Png);
    }

    /// <summary>
    /// 同一帧步态，只改 Facing 渲染两次，用来确认镜像到底有没有翻过去。
    /// 左 = Facing -1（用原图，朝左），右 = Facing +1（镜像，应朝右）。
    /// </summary>
    public static void RenderFacingCheck(string path)
    {
        int cw = (int)PetRenderer.CanvasWidth;
        int ch = (int)PetRenderer.CanvasHeight;
        const int top = 30;

        var brain = CreateBrain(cw, ch);
        var rig = new PetRig();
        brain.X = 0f;
        var lookRight = new Point(cw * 3, (int)(ch * 0.38f));
        brain.SetState(PetState.Idle, 99999f);
        Step(brain, rig, lookRight, 50);
        brain.SetState(PetState.Walk, 9999f);
        Step(brain, rig, lookRight, 20);

        using var bitmap = new Bitmap(cw * 2, ch + top);
        using var g = Graphics.FromImage(bitmap);
        g.Clear(Paper);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
        g.DrawString("同一帧步态：左 Facing=-1（原图朝左），右 Facing=+1（镜像，应朝右）",
            TitleFont, new SolidBrush(LabelColor), 12, 7);

        int[] facings = { -1, 1 };
        for (int i = 0; i < facings.Length; i++)
        {
            brain.SetFacing(facings[i]);
            var cell = new Rectangle(i * cw, top, cw, ch);
            GraphicsState gs = g.Save();
            g.SetClip(cell);
            g.TranslateTransform(cell.X, cell.Y);
            PetRenderer.Render(g, cw, ch, brain, rig);
            g.Restore(gs);

            g.DrawRectangle(new Pen(GridColor), cell);
            g.DrawString($"Facing {facings[i]:+0;-0;0}   步态帧权重 {rig.WalkBlend:F2}", LabelFont,
                new SolidBrush(LabelColor), cell.X + 8, cell.Y + 6);
        }

        bitmap.Save(path, System.Drawing.Imaging.ImageFormat.Png);
    }

    /// <summary>
    /// 甩出去逐帧：拖动时快速横向甩一把松手，应该看到"带水平速度飞出去 + 翻滚 + 撞边反弹 + 落地回正"。
    /// 甩飞的距离远，所以这一张不是"一格一个人物"，而是每格都画同一块视野，看它在画面里飞。
    /// </summary>
    public static void RenderThrow(string path, int frames = 16, float step = 0.05f)
    {
        int cw = (int)PetRenderer.CanvasWidth;
        int ch = (int)PetRenderer.CanvasHeight;
        const int top = 34;
        const float viewW = 640f;
        const float viewH = viewW * 300f / 200f;

        var brain = CreateBrain(cw, ch);
        var rig = new PetRig();
        var neutral = new Point((int)brain.FootScreenX, (int)(ch * 0.38f));

        brain.SetMode(RoamMode.Free);
        brain.SetState(PetState.Idle, 99999f);
        Step(brain, rig, neutral, 20);

        float viewX = brain.X - viewW * 0.5f;
        // 让"地面"落在格子下部 82% 的位置，人物被甩上去之后才还留在画面里
        float viewY = brain.Y + ch * PetBrain.FootRatio - viewH * 0.94f;

        brain.BeginDrag();
        brain.Y -= 120f;
        Step(brain, rig, neutral, 6);
        brain.EndDrag(1500f, -980f);

        int cellH = (int)(cw * viewH / viewW);
        using var bitmap = new Bitmap(cw * frames, top + cellH);
        using var g = Graphics.FromImage(bitmap);
        g.Clear(Paper);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
        g.DrawString("甩出去逐帧：带水平速度 + 翻滚 + 撞边反弹 + 落地回正（每格同一视野）",
            TitleFont, new SolidBrush(LabelColor), 12, 7);

        float k = cw / viewW;

        for (int i = 0; i < frames; i++)
        {
            var cell = new Rectangle(i * cw, top, cw, cellH);
            GraphicsState gs = g.Save();
            g.SetClip(cell);
            // 甩飞的距离太远，一格装不下整条弧线，所以人物固定在格子中央，
            // 位移用左上角的坐标数字看，格子里只看翻滚和姿态对不对
            g.TranslateTransform(cell.X + cw * 0.5f, cell.Y + cellH * 0.52f);
            g.ScaleTransform(0.42f, 0.42f);
            g.TranslateTransform(-cw * 0.5f, -ch * PetBrain.FootRatio);
            PetRenderer.Render(g, cw, ch, brain, rig);
            g.Restore(gs);

            g.DrawRectangle(new Pen(GridColor), cell);
            g.DrawString($"+{i * step * 1000f:F0} ms", LabelFont, new SolidBrush(LabelColor), cell.X + 6, cell.Y + 5);
            g.DrawString($"X {brain.X:F0} Y {brain.Y:F0} 翻滚 {brain.SpinAngle:F0}° 朝向 {brain.Facing} 空中 {(brain.Airborne ? "是" : "否")}",
                SmallFont, new SolidBrush(LabelColor), cell.X + 6, cell.Y + 22);

            brain.Update(step, neutral);
            rig.Update(step, brain);
        }

        bitmap.Save(path, System.Drawing.Imaging.ImageFormat.Png);
    }

    /// <summary>爬墙 + 顺势荡秋千：确认贴边、纵向上升、到了顶边换姿态。</summary>
    public static void RenderClimb(string path, int frames = 11, float step = 0.78f)
    {
        int cw = (int)PetRenderer.CanvasWidth;
        int ch = (int)PetRenderer.CanvasHeight;
        const int top = 34;
        const float viewW = 620f;
        const float viewH = viewW * 300f / 200f;

        var brain = new PetBrain
        {
            Width = cw,
            Height = ch,
            ScreenArea = new Rectangle(0, 0, cw * 3, ch * 3),
            X = cw,
            Y = ch * 2f
        };
        var rig = new PetRig();
        var neutral = new Point(-9999, -9999);

        brain.SetMode(RoamMode.Free);
        brain.SetState(PetState.Idle, 99999f);
        brain.BeginClimb(-1, brain.ScreenArea.Top + brain.Height * 0.08f);
        Step(brain, rig, neutral, 8);

        float viewX = brain.ScreenArea.Left - viewW * 0.32f;
        float viewY = brain.ScreenArea.Top - viewH * 0.06f;

        int cellH = (int)(cw * viewH / viewW);
        using var bitmap = new Bitmap(cw * frames, top + cellH);
        using var g = Graphics.FromImage(bitmap);
        g.Clear(Paper);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
        g.DrawString("爬左边框 → 到顶变荡秋千：贴边、纵向上升、换姿态（每格同一视野）",
            TitleFont, new SolidBrush(LabelColor), 12, 7);

        float k = cw / viewW;

        for (int i = 0; i < frames; i++)
        {
            var cell = new Rectangle(i * cw, top, cw, cellH);
            GraphicsState gs = g.Save();
            g.SetClip(cell);
            g.TranslateTransform(cell.X, cell.Y);
            g.ScaleTransform(k, k);
            g.TranslateTransform(brain.X - viewX, brain.Y - viewY);
            PetRenderer.Render(g, cw, ch, brain, rig);
            g.Restore(gs);

            g.DrawRectangle(new Pen(GridColor), cell);
            g.DrawString($"+{i * step * 1000f:F0} ms", LabelFont, new SolidBrush(LabelColor), cell.X + 6, cell.Y + 5);
            g.DrawString($"{brain.State}  爬墙 {rig.ClimbBlend:F2}  悬空 {rig.LiftBlend:F2}",
                SmallFont, new SolidBrush(LabelColor), cell.X + 6, cell.Y + 22);

            brain.Update(step, neutral);
            rig.Update(step, brain);
        }

        bitmap.Save(path, System.Drawing.Imaging.ImageFormat.Png);
    }

    /// <summary>
    /// 单独的荡秋千逐帧：整个来回顾一次，看人是不是真的在圆弧上来回甩。
    /// </summary>
    public static void RenderSwing(string path, int frames = 16, float step = 0.13f)
    {
        int cw = (int)PetRenderer.CanvasWidth;
        int ch = (int)PetRenderer.CanvasHeight;
        const int top = 34;
        const float viewW = 300f;
        float viewH = viewW * PetRenderer.CanvasHeight / PetRenderer.CanvasWidth;

        var brain = new PetBrain
        {
            Width = cw,
            Height = ch,
            ScreenArea = new Rectangle(0, 0, cw * 3, ch * 3),
            X = cw * 1.2f,
            Y = ch * 2f
        };
        var rig = new PetRig();
        var neutral = new Point(-9999, -9999);

        brain.SetMode(RoamMode.Free);
        brain.SetState(PetState.Idle, 99999f);
        brain.BeginSwing(99999f);
        Step(brain, rig, neutral, 2);

        // 视野以抓点为中心、横向留足摆幅：人摆到两端时窗口也跟过去了，
        // 视野要是只框住一个窗口宽，就只在格子边角看到半个人。
        float viewX = brain.SwingPivotScreenX - viewW * 0.5f;
        float viewY = brain.ScreenArea.Top - viewH * 0.06f;

        int cellH = (int)(cw * viewH / viewW);
        using var bitmap = new Bitmap(cw * frames, top + cellH);
        using var g = Graphics.FromImage(bitmap);
        g.Clear(Paper);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
        g.DrawString("顶边荡秋千一个来回：人是吊在抓点下沿圆弧甩的，不是原地晃身体",
            TitleFont, new SolidBrush(LabelColor), 12, 7);

        float k = cw / viewW;

        for (int i = 0; i < frames; i++)
        {
            var cell = new Rectangle(i * cw, top, cw, cellH);
            GraphicsState gs = g.Save();
            g.SetClip(cell);
            g.TranslateTransform(cell.X, cell.Y);
            g.ScaleTransform(k, k);
            g.TranslateTransform(brain.X - viewX, brain.Y - viewY);
            PetRenderer.Render(g, cw, ch, brain, rig);
            g.Restore(gs);

            g.DrawRectangle(new Pen(GridColor), cell);
            g.DrawString($"+{i * step * 1000f:F0} ms", LabelFont, new SolidBrush(LabelColor), cell.X + 6, cell.Y + 5);
            g.DrawString($"{brain.State}  摆角 {brain.SpinAngle:F1}°  X={brain.X:F0}", SmallFont,
                new SolidBrush(LabelColor), cell.X + 6, cell.Y + 22);

            brain.Update(step, neutral);
            rig.Update(step, brain);
        }

        bitmap.Save(path, System.Drawing.Imaging.ImageFormat.Png);
    }

    /// <summary>
    /// "先去边上再爬"的过程：从屏幕中间出发，确认是走过去而不是被瞬移到边上。
    /// </summary>
    public static void RenderClimbApproach(string path, int frames = 16, float step = 0.4f)
    {
        int cw = (int)PetRenderer.CanvasWidth;
        int ch = (int)PetRenderer.CanvasHeight;
        const int top = 34;
        const float viewW = 1180f;
        const float viewH = viewW * 300f / 200f;

        var brain = new PetBrain
        {
            Width = cw,
            Height = ch,
            ScreenArea = new Rectangle(0, 0, cw * 3, ch * 3),
            X = cw * 1.5f - cw * 0.5f,
            Y = ch * 3f * PetBrain.FootRatio - ch * PetBrain.FootRatio
        };
        var rig = new PetRig();
        var neutral = new Point(-9999, -9999);

        brain.SetMode(RoamMode.Free);
        brain.SetState(PetState.Idle, 99999f);
        brain.StartClimbTo(-1, brain.ScreenArea.Top + brain.Height * 0.08f);

        float viewX = brain.ScreenArea.Left - viewW * 0.02f;
        float viewY = brain.ScreenArea.Top - viewH * 0.30f;

        int cellH = (int)(cw * viewH / viewW);
        using var bitmap = new Bitmap(cw * frames, top + cellH);
        using var g = Graphics.FromImage(bitmap);
        g.Clear(Paper);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
        g.DrawString("触发爬墙后先走过去：X 一路递减到屏幕左边缘，然后才开始上升",
            TitleFont, new SolidBrush(LabelColor), 12, 7);

        float k = cw / viewW;

        for (int i = 0; i < frames; i++)
        {
            var cell = new Rectangle(i * cw, top, cw, cellH);
            GraphicsState gs = g.Save();
            g.SetClip(cell);
            g.TranslateTransform(cell.X, cell.Y);
            g.ScaleTransform(k, k);
            g.TranslateTransform(brain.X - viewX, brain.Y - viewY);
            PetRenderer.Render(g, cw, ch, brain, rig);
            g.Restore(gs);

            g.DrawRectangle(new Pen(GridColor), cell);
            g.DrawString($"+{i * step * 1000f:F0} ms", LabelFont, new SolidBrush(LabelColor), cell.X + 6, cell.Y + 5);
            g.DrawString($"{brain.State}  X={brain.X:F0}  Y={brain.Y:F0}", SmallFont,
                new SolidBrush(LabelColor), cell.X + 6, cell.Y + 22);

            brain.Update(step / 2f, neutral);
            brain.Update(step / 2f, neutral);
            rig.Update(step, brain);
        }

        bitmap.Save(path, System.Drawing.Imaging.ImageFormat.Png);
    }

    private static PetBrain CreateBrain(int cw, int ch)
    {
        // 活动区放宽，保证地面模式走路不会一出发就撞到边界
        var brain = new PetBrain
        {
            Width = cw,
            Height = ch,
            ScreenArea = new Rectangle(-4000, -400, cw + 8000, ch + 400),
            X = 0f,
            Y = ch * (1f - PetBrain.FootRatio)
        };
        return brain;
    }

    private static void Step(PetBrain brain, PetRig rig, Point cursor, int frames, float dt = 1f / 30f)
    {
        for (int i = 0; i < frames; i++)
        {
            brain.Update(dt, cursor);
            rig.Update(dt, brain);
        }
    }
}











