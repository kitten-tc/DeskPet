namespace DeskPet;

/// <summary>宠物当前在干什么。</summary>
public enum PetState
{
    /// <summary>原地待着（呼吸、看向鼠标）。</summary>
    Idle,

    /// <summary>走路（任务栏上左右走，或自由模式 / 追鼠标时朝目标走）。</summary>
    Walk,

    /// <summary>睡觉。</summary>
    Sleep,

    /// <summary>原地跳一下。</summary>
    Jump,

    /// <summary>开心（被摸头、被戳）。投喂那套交互已经去掉了，之后想到新的再按这里接。</summary>
    Happy,

    /// <summary>被鼠标拎着。</summary>
    Dragged,

    /// <summary>贴着屏幕左/右边缘往上爬。</summary>
    Climb,

    /// <summary>抓住屏幕顶边荡秋千。</summary>
    Swing
}

/// <summary>桌宠的行动方式。</summary>
public enum RoamMode
{
    /// <summary>只沿着任务栏上沿左右散步。</summary>
    Ground = 0,

    /// <summary>在整块屏幕工作区里随机走走。</summary>
    Free = 1,

    /// <summary>朝鼠标走过去，停在鼠标附近；鼠标动它再跟上。</summary>
    Chase = 2
}

/// <summary>
/// 桌宠的"大脑"：位置、重力、行走、行动模式、视线方向。
/// 不碰窗口和 GDI，全是数据和数学，方便做预览和测试。
///
/// v2 把原来的"沿地面左右走"扩展成了二维移动：
///   · Ground：脚底始终贴在任务栏上沿，只走 X；
///   · Free：可以在工作区里选任意目标点，朝目标直线走过去；
///   · Chase：追着鼠标走，靠近后自动停下，鼠标再动再跟上。
/// </summary>
public sealed class PetBrain
{
    /// <summary>立绘画布里脚底所在的纵向比例（394 / 412）。</summary>
    public const float FootRatio = 394f / 412f;

    /// <summary>
    /// 人物在窗口里实际有多高（像素）。窗口高还是 300 的时候人正好占满，所以到处直接乘 Height；
    /// 画布为秋千 / 甩飞加高到 412 之后，Height 已经不等于身高了（人只占 240/412），
    /// 凡是"按人身体算"的比例（脸在哪、追到多近停下、减速范围）都必须走这个值，
    /// 否则会被拉长三成七：追鼠标会停在离人很远的地方、减速区也宽得磨蹭。
    /// </summary>
    public float CharacterHeight => Height * FootRatio * (PetRenderer.LogicalCharHeight / PetRenderer.LogicalFootY);

    private readonly Random _rand = new();
    private float _idleSeconds;

    /// <summary>自由行走的目标（脚底屏幕坐标）。</summary>
    private float _walkTargetX;
    private float _walkTargetY;

    /// <summary>追鼠标时的速度（带惯性平滑）。</summary>
    private float _vx;
    private float _vy;

    /// <summary>窗口左上角在屏幕上的位置（物理像素）。</summary>
    public float X;
    public float Y;

    public int Width { get; set; } = 200;
    public int Height { get; set; } = 300;

    /// <summary>宠物可以活动的工作区（屏幕坐标，已排除任务栏）。</summary>
    public Rectangle ScreenArea { get; set; } = new(0, 0, 1920, 1080);

    public PetState State { get; private set; } = PetState.Idle;

    public RoamMode Mode { get; private set; } = RoamMode.Ground;

    public float StateTime { get; private set; }

    public float StateDuration { get; private set; } = 2.5f;

    /// <summary>从程序启动到现在的总秒数（动画时钟）。</summary>
    public float TotalTime { get; private set; }

    /// <summary>最近一次水平朝向：1 向右，-1 向左（只用于任务栏漫步）。</summary>
    public int Facing { get; private set; } = 1;

    /// <summary>随机漫步速度（物理像素/秒），由 PetForm 按 DPI 和大小设置。</summary>
    public float WalkSpeed { get; set; } = 45f;

    /// <summary>追鼠标的速度（物理像素/秒）。</summary>
    public float ChaseSpeed { get; set; } = 160f;

    public float VelocityY { get; private set; }

    public bool Airborne { get; private set; }

    /// <summary>被甩出去时的翻滚角（度）。落地后自己衰减回 0。</summary>
    public float SpinAngle { get; private set; }

    /// <summary>
    /// 倾角上限。窗口只有人物那么宽，转到 40° 以上人物横向尺寸就超出窗口，
    /// 会被裁掉半个脑袋（实机看到的就是"飞到一半人头没了"），所以只做"斜着飞"不做整圈翻。
    /// 20° 是"整个人被甩歪"的上限，再大就不像飞、像倒了。
    /// </summary>
    private const float MaxSpinAngle = 20f;

    /// <summary>角速度（度/秒）。现在由弹簧推动，不是常量转速。</summary>
    private float _spinSpeed;

    /// <summary>这一趟已经飞了多久。用来让"甩歪"只发生在出手那一下，空中自动回正。</summary>
    private float _airTime;

    /// <summary>被戳之后要盯着人看到什么时候（TotalTime 的时间点）。</summary>
    private float _pokeUntil;

    /// <summary>被戳之后看向哪边（-1~1，给 ViewTurn 用）。</summary>
    private float _pokeTurn;

    /// <summary>摸头状态能维持到什么时候（TotalTime 的时间点，PetForm 每帧续）。</summary>
    private float _patUntil;

    /// <summary>鼠标此刻正停在头顶上（摸头中）。骨架按它决定要不要播摸头反应帧。</summary>
    public bool Patted { get; private set; }

    /// <summary>正在爬的那一侧：-1 左边框，+1 右边框。</summary>
    public int ClimbSide { get; private set; } = -1;

    /// <summary>还要爬多高（窗口左上角的目标 y）。</summary>
    private float _climbAimY;

    /// <summary>爬墙速度（物理像素/秒），由 PetForm 按大小缩放。</summary>
    public float ClimbSpeed { get; set; } = 78f;

    /// <summary>
    /// 秋千的前后摆角（度）。不是左右甩、是朝观众方向来回荡：屏幕上的横移只有
    /// ±3.5 像素，观感全靠"上下 25 像素 + 远近缩放 6%"读出来。正因为它不吃横向空间，
    /// 摆角才敢给到 22°（左右甩那版卡在 15°，再大就把人甩出 200 宽的窗口）。
    /// </summary>
    private const float SwingAmplitude = 22f;

    /// <summary>秋千一个来回多少秒。前后荡比左右甩慢半拍，才有"秋千"的重量感。</summary>
    private const float SwingPeriod = 2.6f;

    /// <summary>
    /// 荡到两端时额外抬高多少（逻辑像素）：R×Ratio 后 R×(1-cos22°) 本身就有 26 像素，
    /// 再补 6 —— 中点最低、两端最高，整个来回才有"荡"的重量感。
    /// </summary>
    private const float SwingLift = 6f;

    /// <summary>
    /// 荡到两端时缩小多少：真人前后荡，两端都离观众更远、中点最近。
    /// 前后荡没有横向位移，远近只剩"上下 + 大小"两条线索，但大小给多了就成了
    /// 整只人在缩放（实机上 8.5% 一眼就看出来，像在抖）。4.5% 是能读出远近、
    /// 又不会被读成"缩放了"的上限。
    /// </summary>
    private const float SwingDepthScale = 0.045f;

    /// <summary>
    /// 摆臂长度占窗口高的比例。前后荡不吃横向空间，所以这个可以给得比左右甩那版大得多：
    /// 0.85 时两端比中点高 31 像素（R×(1-cos22°) + SwingLift），是左右甩那版的四倍多。
    /// 它只是个数学半径 —— 素材里的绳没这么长，玩家看到的是"人上下起伏"。
    /// </summary>
    private const float SwingRadiusRatio = 0.85f;

    /// <summary>秋千的三个几何量：抓点（屏幕坐标）、摆臂长度、以及从"人物中心"算起的落点半径。</summary>
    private float _swingPivotX;
    private float _swingPivotTargetX;
    private float _swingPivotY;
    private float _swingRadius;

    /// <summary>
    /// 这个形象会不会爬墙。形象包没带爬墙帧就是 false —— 自动漫游不会往边框跑，
    /// 右键菜单和面板里那一项也会被藏起来，免得点了以后出现"贴边走路"这种怪样子。
    /// </summary>
    public bool CanClimb { get; set; } = true;

    /// <summary>这个形象会不会荡秋千。没带秋千（坐姿）帧就是 false，爬到顶会改成松手落下。</summary>
    public bool CanSwing { get; set; } = true;

    /// <summary>
    /// 旋转中心距脚底的距离（逻辑像素）。甩飞时是胸口（118），
    /// 荡秋千时是手抓的那个点（可能落在画布上沿之外），渲染靠它决定绕哪儿转。
    /// </summary>
    public float SpinPivotY { get; private set; } = 118f;

    /// <summary>
    /// 秋千的远近缩放（1 = 荡到中点、离观众最近时的原大）。渲染绕板面缩放它，
    /// 配合上下位移就是"朝观众荡过来 / 往后荡回去"。别的状态恒为 1。
    /// </summary>
    public float SwingScale { get; private set; } = 1f;

    /// <summary>
    /// 秋千"上顶"的淡入量（0~1）。渲染按它把人物往窗口上沿顶 SwingHangLift，
    /// 进场时从 0 涨到 1 —— 爬完墙直接顶满的话，人会从边框位置"唰"地跳上去。
    /// </summary>
    public float SwingHangBlend { get; private set; }

    /// <summary>
    /// 被甩出去时的沿身体方向的拉伸量（0~1）。渲染靠它做"嗖"一下的速度感：
    /// 光靠平移，人是"被抬着滑过去"的；拉长一点才像被丢出去。
    /// </summary>
    public float AirStretch
    {
        get
        {
            if (!Airborne || State == PetState.Dragged)
            {
                return 0f;
            }

            float speed = MathF.Sqrt(_vx * _vx + VelocityY * VelocityY);
            return Math.Clamp(speed / 1500f, 0f, 1f);
        }
    }

    /// <summary>
    /// 秋千抓点在屏幕上的位置。渲染时要在这里画绳子和秋千板，
    /// 抓点通常在屏幕顶边之外（y 为负），画出来会被窗口自然裁掉一截。
    /// </summary>
    public float SwingPivotScreenX => _swingPivotX;

    public float SwingPivotScreenY => _swingPivotY;

    /// <summary>正在走向命令侧（≠0 时优先走向屏幕边缘，走到了才开始爬）。</summary>
    private int _climbApproachSide;

    /// <summary>走向边缘时记下的、爬到哪个高度。</summary>
    private float _climbApproachAimY;

    /// <summary>走向边缘的速度比普通漫步快一些，否则从屏幕中间走到边上要十几秒。</summary>
    private const float ClimbApproachSpeed = 95f;

    /// <summary>脚底中心的屏幕坐标；画师和追鼠标都按它对齐。</summary>
    public float FootScreenX => X + Width * 0.5f;

    public float FootScreenY => Y + Height * FootRatio;

    private float GroundFootY => ScreenArea.Bottom;

    /// <summary>眼球/注意力想指向的方向（-1 ~ 1）。只算目标，平滑交给 PetRig 的弹簧。</summary>
    public float LookDirX { get; private set; }
    public float LookDirY { get; private set; }

    /// <summary>待机时视线对应的"转身量"：-1 左侧面，-0.52 左四分之三，0 正面，+0.52 右四分之三，+1 右侧面。</summary>
    public float GazeTurn => Math.Clamp(LookDirX * 1.18f, -1f, 1f);

    /// <summary>当前帧希望呈现的转身量（-1 ~ 1）和背面权重（0 ~ 1），PetRig 会把它们做成弹性过渡。</summary>
    public float ViewTurn { get; private set; }
    public float ViewBack { get; private set; }

    /// <summary>当前步态方向（单位向量，只在 Walk 时非零）。</summary>
    public float MoveDirX { get; private set; }
    public float MoveDirY { get; private set; }

    /// <summary>跳跃/开心时的整体上浮量（像素，负值向上）。</summary>
    public float VisualOffsetY
    {
        get
        {
            switch (State)
            {
                case PetState.Jump:
                {
                    float p = Math.Clamp(StateTime / Math.Max(0.05f, StateDuration), 0f, 1f);
                    return -(float)Math.Sin(p * Math.PI) * Height * 0.15f;
                }

                case PetState.Happy:
                    // 原来是 11 弧度/秒的快抖（1.75Hz、10px），像打摆子；
                    // 改成约 0.7Hz 的轻微起伏，配合"转头看你"才是被戳了一下的反应
                    return -(float)MathF.Abs(MathF.Sin(StateTime * 4.4f)) * Height * 0.014f;

                default:
                    return 0f;
            }
        }
    }

    public void Update(float dt, Point cursorScreen)
    {
        if (dt <= 0f)
        {
            return;
        }

        TotalTime += dt;
        StateTime += dt;

        // 摸头的"还在被摸"是有时限的：PetForm 每帧续一次，鼠标一走开就自然失效，
        // 不靠某个事件来收尾，免得窗口失焦 / 光标被别的东西抢走时一直闭着眼。
        if (Patted && TotalTime > _patUntil)
        {
            Patted = false;
        }

        // 摸头期间不该自己迈步：万一步伐逻辑把状态推回 Walk，这里拉回 Happy（拉一次就走开了）
        if (Patted && State == PetState.Walk)
        {
            _vx = 0f;
            SetState(PetState.Happy, 0.6f);
        }

        UpdateGaze(cursorScreen);

        if (State == PetState.Dragged)
        {
            MoveDirX = 0f;
            MoveDirY = 0f;
            ViewTurn = 0f;
            ViewBack = 0f;
            return;
        }

        _idleSeconds += dt;

        if (State == PetState.Climb)
        {
            UpdateClimb(dt);
            UpdateViewTargets();
            return;
        }

        if (State == PetState.Swing)
        {
            UpdateSwing(dt);
            FadeSwingHang(dt);
            UpdateViewTargets();
            return;
        }

        ApplyGravity(dt);

        if (Mode == RoamMode.Chase && !Airborne && State is PetState.Idle or PetState.Walk)
        {
            UpdateChase(dt, cursorScreen);
        }
        else if (State == PetState.Walk)
        {
            UpdateWalk(dt);
        }

        if (StateTime >= StateDuration)
        {
            NextState();
        }

        UpdateViewTargets();
    }

    // ─────────────────────────── 外部动作 ───────────────────────────

    /// <summary>按住鼠标开始拖拽。</summary>
    public void BeginDrag()
    {
        State = PetState.Dragged;
        StateTime = 0f;
        StateDuration = float.MaxValue;
        VelocityY = 0f;
        Airborne = true;
        _vx = 0f;
        _vy = 0f;
        _spinSpeed = 0f;
        SpinAngle = 0f;
        MoveDirX = 0f;
        MoveDirY = 0f;
        _idleSeconds = 0f;

        // 被人抓起来了，就别再惦记刚才那趟爬墙
        _climbApproachSide = 0;
    }

    /// <summary>
    /// 松开鼠标。带上松手瞬间鼠标的速度——甩得够快就飞出去：带水平速度、翻滚、撞墙反弹。
    /// 轻轻放下的速度和之前一样，就是直直掉回地面。
    /// </summary>
    public void EndDrag(float throwVx = 0f, float throwVy = 0f)
    {
        float speed = MathF.Sqrt(throwVx * throwVx + throwVy * throwVy);
        // 低于这个速度就当"轻放"，不然鼠标抖一下就被判成甩出去
        bool thrown = speed > 260f;

        _vx = thrown ? Math.Clamp(throwVx, -2600f, 2600f) : 0f;
        // 给一点初速，松手后立刻开始掉；太小会有"先悬停一下再落"的假慢感
        VelocityY = thrown ? Math.Min(throwVy, 900f) : 190f;
        if (thrown)
        {
            // 倾斜不在这里给初速：ApplyGravity 每帧按"离地高度"算目标角，
            // 出手 0.16 秒内自己从 0 歪到位，落地前自己回正。
            _spinSpeed = 0f;

            // 侧身素材朝左，往右飞要镜像；不设的话空中蹬腿和飞行方向相反，像倒退着飞。
            Facing = throwVx >= 0f ? 1 : -1;
        }
        else
        {
            _spinSpeed = 0f;
        }

        Airborne = true;
        _airTime = 0f;
        _vy = 0f;
        SetState(PetState.Idle, 0.9f);
    }

    /// <summary>
    /// 是不是"被甩出去"（而不是轻放回落）。渲染和骨架靠它决定用侧身蹬腿帧还是悬空帧。
    /// 轻放回落 _vx 是 0，走的还是原来垂直下落那套。
    /// </summary>
    public bool IsThrown => Airborne && MathF.Abs(_vx) > 50f;

    public void SetState(PetState state, float duration)
    {
        State = state;
        StateTime = 0f;
        StateDuration = Math.Max(0.05f, duration);
        if (state != PetState.Walk)
        {
            MoveDirX = 0f;
            MoveDirY = 0f;
        }
    }

    /// <summary>切换行动方式。切回任务栏模式时会立刻回到地面。</summary>
    public void SetMode(RoamMode mode)
    {
        Mode = mode;
        _vx = 0f;
        _vy = 0f;
        _walkTargetX = float.NaN;
        _walkTargetY = float.NaN;
        _climbApproachSide = 0;

        // 爬墙 / 荡秋千是临时动作，切模式时直接收掉
        if (State is PetState.Climb or PetState.Swing)
        {
            Airborne = false;
            VelocityY = 0f;
            SetState(PetState.Idle, 0.6f);
        }

        if (State is PetState.Walk or PetState.Sleep && State != PetState.Dragged)
        {
            SetState(PetState.Idle, 0.4f);
        }
        else if (State != PetState.Dragged)
        {
            SetState(PetState.Idle, Math.Min(StateDuration, 1.2f));
        }

        if (mode == RoamMode.Ground && State != PetState.Dragged)
        {
            VelocityY = 0f;
            Airborne = false;
            Y = GroundFootY - Height * FootRatio;
            ClampToScreen();
        }
    }

    /// <summary>
    /// 被摸头 / 戳一下 / 双击。
    /// 原来只是切到 Happy 抖两下——那是青蛙时代的"欢快蹦"，换成人形角色后两个毛病：
    /// 戳它根本看不出反应（只是原地高频小抖），抖的幅度又机械。
    /// 现在先"扭头看戳它的人"：转身量直接给到位，不经过弹簧缓慢旋转，
    /// 像人被碰了一下会先看过去；Happy 那点轻晃只当余韵。
    /// </summary>
    public void Poke(Point cursorScreen, float seconds = 1.3f)
    {
        _idleSeconds = 0f;
        _vx = 0f;
        _vy = 0f;

        // 鼠标离得远就给全侧脸，就在手边给四分之三——四分之三能看清脸又顺着方向，
        // 太远还给四分之三会像"侧着身子斜眼看你"。戳在正中间就正面朝你。
        float offset = cursorScreen.X - FootScreenX;
        float sign = offset >= 0f ? 1f : -1f;
        float away = MathF.Abs(offset);
        _pokeTurn = away < Width * 0.15f
            ? 0f
            : away > Width * 0.9f
                ? sign
                : sign * 0.52f;
        _pokeUntil = TotalTime + seconds;

        SetState(PetState.Happy, seconds);
    }

    /// <summary>
    /// 现在能不能被摸头。站在地面上的日常状态都算——走路、发呆、跳、睡觉都会被摸头**打断**；
    /// 被拎着 / 爬到边框 / 荡秋千 / 还在空中不算：那几种一旦打断，人会停在半空或从墙上掉下来，
    /// 比"没有反应"更难看。
    /// </summary>
    public bool CanPat =>
        !Airborne && State is PetState.Idle or PetState.Happy or PetState.Walk or PetState.Jump or PetState.Sleep;

    /// <summary>
    /// 摸上那一下（由 PetForm 在光标于头顶范围里滑够一段之后调用）：
    /// 打断手上的事、停下脚步、视线收回正前方，切成 Happy。
    /// </summary>
    public void StartPat()
    {
        if (Patted || !CanPat)
        {
            return;
        }

        Patted = true;
        _patUntil = TotalTime + 0.35f;
        _idleSeconds = 0f;

        // 走路被打断：速度清零，MoveDir 由 SetState 清，下一步 Navigation 才会挑新目标，
        // 所以它是"停在原地被摸"，不会一边迈腿一边闭眼。
        _vx = 0f;
        _vy = 0f;
        _pokeTurn = 0f;
        _pokeUntil = TotalTime + 0.5f;

        // 睡觉时被摸头 = 被摸醒；其他状态一律切 Happy（被打断的动作由各状态自己收尾）
        SetState(PetState.Happy, 0.9f);
    }

    /// <summary>
    /// 维持"还在被摸"（0.35 秒窗口，PetForm 每帧续）。第一次调用时走 <see cref="StartPat"/>，
    /// 之后只续命 + 掐掉闲逛计时：摸头期间不该自己再走开。
    /// </summary>
    public void PatHover(float seconds = 0.35f)
    {
        if (!Patted)
        {
            StartPat();
            if (!Patted)
            {
                return;
            }
        }

        _patUntil = TotalTime + seconds;
        _idleSeconds = 0f;
    }

    /// <summary>兼容旧调用：不知道鼠标在哪时，就只是轻轻应一下。</summary>
    public void Cheer(float seconds = 1.3f)
    {
        Poke(new Point((int)FootScreenX, (int)(FootScreenY - CharacterHeight * 0.5f)), seconds);
    }

    public void Sleep(float seconds = 20f)
    {
        _vx = 0f;
        _vy = 0f;
        SetState(PetState.Sleep, seconds);
    }

    public void Wake()
    {
        _idleSeconds = 0f;
        if (State == PetState.Sleep)
        {
            SetState(PetState.Idle, 1.2f);
        }
    }

    public void ResetIdle()
    {
        _idleSeconds = 0f;
    }

    /// <summary>只供任务栏左右漫步和预览使用。</summary>
    public void SetFacing(int facing)
    {
        Facing = facing >= 0 ? 1 : -1;
    }

    // ─────────────────────────── 物理与移动 ───────────────────────────

    private void ApplyGravity(float dt)
    {
        if (Airborne)
        {
            VelocityY += 1900f * dt;

            // 被甩出去时带水平速度和倾斜；普通松手 _vx 是 0，走的就是原来的垂直下落
            X += _vx * dt;
            Y += VelocityY * dt;
            _airTime += dt;

            // 倾斜不是"匀速转到顶就停住"——那样整段飞行都歪着同一个角度，
            // 看起来像一张贴纸斜着平移过去。这里算一个随高度变化的"目标角"：
            //   出手 0.16 秒里从 0 拉到最大（人刚脱手就歪到底太假），
            //   整段飞行保持，直到脚离地不足 40px 才开始往回收，落地时正好回 0。
            float spinTarget = 0f;
            if (IsThrown)
            {
                float aboveGround = GroundFootY - FootScreenY;
                // 回正门槛用绝对像素，不是身高百分比：Q 版整只才 375 高，
                // 一甩最多升 150px，按"25% 身高"(92px) 起算的话 hold 上不去，
                // 实机倾角被压到 7°，看起来就是"几乎没歪"。离地 40px 以内才收。
                float hold = Math.Clamp((aboveGround - 40f) / 90f, 0f, 1f);
                float rise = Math.Clamp(_airTime / 0.16f, 0f, 1f);
                spinTarget = Math.Clamp(MathF.Abs(_vx) * 0.028f, 0f, MaxSpinAngle)
                             * MathF.Sign(_vx) * hold * rise;
            }

            // 倾角用指数逼近，不用"弹簧 + 阻尼"那套：弹簧在预览里（固定 50ms 步长）
            // 能转到 20°，实机 60fps 下同样的参数被阻尼吃掉，只歪 3~5°，等于没有。
            // 指数逼近的解是精确的离散形式，一帧 8ms 还是 50ms 都在同样的时间走到同一个角度。
            // 时间常数 0.1 秒——出手那一下"啪"地歪过去，落地前再顺着 hold 平滑落回。
            SpinAngle += (spinTarget - SpinAngle) * (1f - MathF.Exp(-dt * 10f));
            _spinSpeed = 0f;

            // 弹簧偶尔会冲过头，兜一下，别真把窗口撑爆
            SpinAngle = Math.Clamp(SpinAngle, -MaxSpinAngle, MaxSpinAngle);

            float minX = ScreenArea.Left;
            float maxX = ScreenArea.Right - Width;
            if (maxX < minX)
            {
                maxX = minX;
            }

            // 撞到左右屏幕边缘弹回来，甩得越狠弹得越远
            if (X < minX)
            {
                X = minX;
                _vx = MathF.Abs(_vx) * 0.55f;
                _spinSpeed *= 0.65f;
            }
            else if (X > maxX)
            {
                X = maxX;
                _vx = -MathF.Abs(_vx) * 0.55f;
                _spinSpeed *= 0.65f;
            }

            // 撞到屏幕顶边也弹一下，不然会贴着顶边蹭
            if (Y < ScreenArea.Top)
            {
                Y = ScreenArea.Top;
                if (VelocityY < 0f)
                {
                    VelocityY = -VelocityY * 0.42f;
                }

                _vx *= 0.82f;
            }

            if (FootScreenY >= GroundFootY)
            {
                // 落地：弹簧在这之前已经把角度悠回 0 附近，这里直接清零不会有跳变。
                // 之前是"斜着砸到地上再硬掰正"，实机看就是落地那一下人抽一下。
                Y = GroundFootY - Height * FootRatio;
                VelocityY = 0f;
                Airborne = false;
                _vx = 0f;
                _vy = 0f;
                _spinSpeed = 0f;
                SpinAngle = 0f;
                _airTime = 0f;
                SetState(PetState.Idle, 0.9f);
            }
        }
        else if (MathF.Abs(SpinAngle) > 0.2f)
        {
            // 落地后翻滚角快速收回，避免突然"啪"一下回正
            SpinAngle *= MathF.Exp(-dt * 11f);
            if (MathF.Abs(SpinAngle) < 0.2f)
            {
                SpinAngle = 0f;
            }
        }

        ClampToScreen();
    }

    /// <summary>贴着左/右边框往上爬。爬到头要么去顶边荡秋千，要么直接松手掉下去。</summary>
    private void UpdateClimb(float dt)
    {
        // 让人物的身体正好贴在屏幕边上：窗口有一半是透明的，得往屏幕外探一点
        X = ClimbSide < 0
            ? ScreenArea.Left - Width * 0.18f
            : ScreenArea.Right - Width * 0.82f;

        Y -= ClimbSpeed * dt;
        Facing = ClimbSide < 0 ? -1 : 1;
        MoveDirX = 0f;
        MoveDirY = -1f;

        if (Y > _climbAimY)
        {
            return;
        }

        Y = _climbAimY;
        if (_climbAimY <= ScreenArea.Top + Height * 0.16f && CanSwing)
        {
            // 爬到顶了：抓一把顶边荡起来
            BeginSwing(5.5f + (float)_rand.NextDouble() * 3f);
        }
        else
        {
            // 只爬到半路：松手掉下去
            VelocityY = 40f;
            Airborne = true;
            SetState(PetState.Idle, 0.9f);
        }
    }

    /// <summary>
    /// 抓住顶边荡秋千：人是吊在抓点下面、沿着一段圆弧来回荡的，
    /// 不是钉在原地晃身体（那样只是晴天娃娃）。所以位置由摆角算出来，
    /// 摆角同时也交给渲染做旋转，旋转中心就是抓点。
    /// </summary>
    /// <summary>
    /// 离开秋千（不管是松手还是被鼠标拎走）以后，把"上顶"缓缓退回去。
    /// 每退一点，窗口就往反方向补一点 —— 两边抵消，人在屏幕上不动，
    /// 只有"窗口内的位置"从贴着上沿回落到正常高度。不为这个做补偿的话，
    /// 退出那一帧人会凭空往下掉 113 像素。
    /// </summary>
    private void FadeSwingHang(float dt)
    {
        if (State == PetState.Swing || SwingHangBlend <= 0f)
        {
            return;
        }

        float before = SwingHangBlend;
        SwingHangBlend = MathF.Max(0f, SwingHangBlend - dt * 3.2f);
        if (State != PetState.Dragged)
        {
            Y += PetRenderer.SwingHangLift * (Width / (float)PetRenderer.CanvasWidth) * (before - SwingHangBlend);
        }
    }

    private void UpdateSwing(float dt)
    {
        // 抓点从爬墙的位置平移到"甩起来不会出屏幕"的位置：开头这零点几秒
        // 看起来就是蹬了一下墙往里荡起来，比直接瞬移自然。
        _swingPivotX += (_swingPivotTargetX - _swingPivotX) * MathF.Min(1f, dt * 3.4f);

        float phase = StateTime / SwingPeriod * MathF.PI * 2f;

        // 刚抓住的那一小段把幅度收进来，别一上来就是满幅
        float ramp = Math.Clamp(StateTime * 2.6f, 0f, 1f);
        float theta = SwingAmplitude * ramp * MathF.Sin(phase);
        float rad = theta * MathF.PI / 180f;

        // 前后荡：sin 是"朝观众"的纵深分量，cos 是正面看到的竖直位移。
        // 两端 cos 变小 → 人升起来，过中点 cos 最大 → 落到最低，正好和真人一致。
        float depth = MathF.Sin(rad);
        float rise = 1f - MathF.Cos(rad);
        float norm = 1f - MathF.Cos(SwingAmplitude * MathF.PI / 180f);

        // 横向只留几像素的微摆：真人前后荡不会左右甩，可完全不动又像升降机。
        float cx = _swingPivotX + depth * 3.5f;
        float lift = SwingLift * rise / norm;
        float cy = _swingPivotY + MathF.Cos(rad) * _swingRadius - lift;
        X = cx - Width * 0.5f;

        // 上顶淡入：从爬墙的位置滑上来，而不是一进秋千就贴到窗口上沿
        SwingHangBlend = MathF.Min(1f, SwingHangBlend + dt * 3.2f);
        float hangPx = PetRenderer.SwingHangLift * (Width / (float)PetRenderer.CanvasWidth);

        // 渲染会把人在窗口里往上顶 hangPx（让绳顶贴住窗口上沿），
        // 所以窗口位置要把这一段补回来，否则整只窗会凭空上浮一截。
        float targetY = cy - Height * PetRenderer.CenterRatio + hangPx * SwingHangBlend;

        // 抓点 X 是平滑过去的（上面那行 _swingPivotX），Y 也要：
        // 从边框上的爬行位置到秋千高度差着一大截，硬切就是瞬移。
        Y += (targetY - Y) * MathF.Min(1f, dt * 7f);

        // 前后荡时人在"垂直屏幕的平面"里动，正面看不会左右歪，所以倾角恒为 0；
        // 远近交给 SwingScale：两端缩 6%，中点原大。
        SpinAngle = 0f;
        SwingScale = 1f - SwingDepthScale * rise / norm;

        // 旋转支点放在"板面"（臀部）而不是脚底或抓点：
        // · 给抓点（原来按 301 算）会和窗口位移叠加成双倍摆幅，摆到 17° 人就横着甩出窗口；
        // · 给脚底则是站着被推歪的感觉，脚下不动、上半身甩出去；
        // · 坐到板上时人是绕着屁股和板一起歪的，脚往下垂反而摆得更开，这才像秋千。
        SpinPivotY = PetRenderer.LogicalCharHeight * PetRenderer.SeatDropRatio;
        MoveDirX = 0f;
        MoveDirY = 0f;

        // 到时间也要等荡回中点附近再松手：两端时人比中点小 8.5%，
        // 在那儿直接撒手会"啪"一下弹回原大；等回到中点，缩放正好是 1，看不出接缝。
        // 万一卡在两端（ramp 没走完之类），3 秒后强制松。
        bool atMiddle = MathF.Abs(depth) < 0.2f;
        if (StateTime >= StateDuration && (atMiddle || StateTime >= StateDuration + 3f))
        {
            // 松手：顺着当前荡的方向带一点横向速度（前后荡没有横向惯性，
            // 只留一点让人不是"原地垂直掉下来"），下落更自然
            _vx = depth * 120f;
            VelocityY = 40f;
            _spinSpeed = 0f;
            SpinAngle = 0f;
            SwingScale = 1f;

            Airborne = true;
            SetState(PetState.Idle, 0.9f);
        }
    }

    /// <summary>从墙上松手掉下来（爬到半路、或者换形象后新形象不会爬时用）。</summary>
    public void DropFromWall()
    {
        _climbApproachSide = 0;
        VelocityY = 40f;
        Airborne = true;
        SetState(PetState.Idle, 0.9f);
    }

    /// <summary>开始爬墙。targetTopY 是窗口左上角要爬到的 y，传到接近顶边就会转成荡秋千。</summary>
    public void BeginClimb(int side, float targetTopY)
    {
        if (!CanClimb)
        {
            // 没带爬墙帧：站住，别贴到屏幕边上摆走路姿势
            _climbApproachSide = 0;
            SetState(PetState.Idle, 1.2f);
            return;
        }

        ClimbSide = side >= 0 ? 1 : -1;
        _climbAimY = Math.Clamp(
            targetTopY, ScreenArea.Top - Height * 0.05f, GroundFootY - Height * FootRatio);
        Airborne = false;
        VelocityY = 0f;
        _vx = 0f;
        _vy = 0f;
        _spinSpeed = 0f;
        SpinAngle = 0f;
        SetState(PetState.Climb, 9999f);
        Facing = ClimbSide < 0 ? -1 : 1;
    }

    /// <summary>直接在顶边荡起来，用来手动触发。</summary>
    public void BeginSwing(float seconds)
    {
        if (!CanSwing)
        {
            // 没带秋千帧：就当作爬到头松手
            VelocityY = 40f;
            Airborne = true;
            SetState(PetState.Idle, 0.9f);
            return;
        }

        // 抓点就是屏幕顶边：人吊在它下面沿圆弧荡，所以要一直探到屏幕上沿之外一点，
        // 手才有"扒住屏幕边"的感觉。
        _swingPivotX = X + Width * 0.5f;

        // 抓点不再是"屏幕顶往下 2%"。反推：中点时希望窗口上沿刚好压在屏幕顶
        // （绳顶贴屏、看不见断口），两端往上荡 20 多像素时绳顶跑出屏幕外。
        // 由 Y = cy - H×CenterRatio + HangLift 与 cy = pivotY + R 解出：
        _swingPivotY = ScreenArea.Top + Height * PetRenderer.CenterRatio
            - Height * SwingRadiusRatio - PetRenderer.SwingHangLift * (Width / (float)PetRenderer.CanvasWidth);

        // 摆臂长度：改成前后荡以后横向几乎不占空间（±3.5 像素），
        // 不再需要"摆到最远处人也不出 200 宽窗口"那道上限，可以按窗口高给足 ——
        // 半径越大，上下起伏和远近缩放越明显。上下不会出屏幕，因为最低点才是中点。
        _swingRadius = Height * SwingRadiusRatio;

        // 抓点最终要挪到"不从屏幕边上荡出去"的位置：横移虽然只有几像素，
        // 但抓点本身也不能贴着边，否则一半人在屏幕外。
        float reach = 8f;
        float minPivotX = ScreenArea.Left + Width * 0.5f + reach;
        float maxPivotX = ScreenArea.Right - Width * 0.5f - reach;
        if (maxPivotX < minPivotX)
        {
            minPivotX = maxPivotX = (minPivotX + maxPivotX) * 0.5f;
        }

        _swingPivotTargetX = Math.Clamp(_swingPivotX, minPivotX, maxPivotX);

        Airborne = false;
        VelocityY = 0f;
        _vx = 0f;
        _vy = 0f;
        _spinSpeed = 0f;
        SpinAngle = 0f;
        SwingHangBlend = 0f;
        SwingScale = 1f;
        SetState(PetState.Swing, Math.Max(1.2f, seconds));
    }

    /// <summary>
    /// 先去爬某一侧边框：先像正常走路那样走过去，走到边上才开始爬。
    /// 直接瞬移到屏幕边缘会像被"传送"，所以这里只下命令、不挪位置。
    /// </summary>
    public void StartClimbTo(int side, float targetTopY)
    {
        if (!CanClimb)
        {
            return;
        }

        if (Airborne || State is PetState.Climb or PetState.Swing or PetState.Dragged)
        {
            return;
        }

        _climbApproachSide = side >= 0 ? 1 : -1;
        _climbApproachAimY = targetTopY;
        ClimbSide = _climbApproachSide;
        Facing = _climbApproachSide;
        MoveDirX = Facing;
        MoveDirY = 0f;
        _spinSpeed = 0f;
        SpinAngle = 0f;

        // 站在地面上走过去；顺带把自由漫游的目标清掉，免得和这一趟打架
        Y = MathF.Min(Y, GroundFootY - Height * FootRatio);
        _walkTargetX = float.NaN;
        _walkTargetY = float.NaN;
        SetState(PetState.Walk, 9999f);
    }

    /// <summary>走向屏幕左/右边框，走到了就转成攀爬。</summary>
    private void UpdateWalkToWall(float dt)
    {
        // 目标就是爬墙时的那个位置（身体探出屏幕一点点）
        float goalX = _climbApproachSide < 0
            ? ScreenArea.Left - Width * 0.18f
            : ScreenArea.Right - Width * 0.82f;

        float dx = goalX - X;
        float step = ClimbApproachSpeed * dt;
        if (MathF.Abs(dx) <= step)
        {
            X = goalX;
            int side = _climbApproachSide;
            _climbApproachSide = 0;
            MoveDirX = 0f;
            MoveDirY = 0f;
            BeginClimb(side, _climbApproachAimY);
            return;
        }

        X += MathF.Sign(dx) * step;
        Facing = dx < 0f ? -1 : 1;
        MoveDirX = Facing;
        MoveDirY = 0f;
    }

    /// <summary>任务栏上的左右漫步（沿地面）。</summary>
    private void UpdateWalkOnGround(float dt)
    {
        X += Facing * WalkSpeed * dt;

        float minX = ScreenArea.Left;
        float maxX = ScreenArea.Right - Width;
        if (maxX < minX)
        {
            maxX = minX;
        }

        if (X <= minX)
        {
            X = minX;
            Facing = 1;
        }
        else if (X >= maxX)
        {
            X = maxX;
            Facing = -1;
        }

        MoveDirX = Facing;
        MoveDirY = 0f;
    }

    private void UpdateWalk(float dt)
    {
        if (_climbApproachSide != 0)
        {
            UpdateWalkToWall(dt);
            return;
        }

        if (Mode == RoamMode.Ground)
        {
            UpdateWalkOnGround(dt);
            return;
        }

        if (Mode != RoamMode.Free || float.IsNaN(_walkTargetX))
        {
            return;
        }

        float dx = _walkTargetX - FootScreenX;
        float dy = _walkTargetY - FootScreenY;
        float dist = MathF.Sqrt(dx * dx + dy * dy);
        if (dist < 1.2f)
        {
            MoveDirX = 0f;
            MoveDirY = 0f;
            SetState(PetState.Idle, 1.5f + (float)_rand.NextDouble() * 2.6f);
            return;
        }

        float step = WalkSpeed * dt;
        if (step >= dist)
        {
            X += dx;
            Y += dy;
            MoveDirX = 0f;
            MoveDirY = 0f;
            ClampToScreen();
            SetState(PetState.Idle, 1.5f + (float)_rand.NextDouble() * 2.6f);
            return;
        }

        float nx = dx / dist;
        float ny = dy / dist;
        X += nx * step;
        Y += ny * step;
        MoveDirX = nx;
        MoveDirY = ny;
        if (nx < -0.05f) Facing = -1;
        else if (nx > 0.05f) Facing = 1;
        ClampToScreen();
    }

    /// <summary>跟着鼠标：带惯性地追，靠近后停下；鼠标再走远就继续跟。</summary>
    private void UpdateChase(float dt, Point cursor)
    {
        // 停多远按身高算（约半个人），别按窗口高：窗口加高后会停得离鼠标老远
        float stopDist = CharacterHeight * 0.54f;
        float dx = cursor.X - FootScreenX;
        float dy = cursor.Y - FootScreenY;
        float dist = MathF.Sqrt(dx * dx + dy * dy);

        if (State == PetState.Idle)
        {
            // 没到出发距离：原地不动，顺便把残余速度收掉
            float decay = MathF.Exp(-dt * 12f);
            _vx *= decay;
            _vy *= decay;
            MoveDirX = 0f;
            MoveDirY = 0f;
            if (dist > stopDist * 1.3f)
            {
                SetState(PetState.Walk, 9999f);
            }
            else
            {
                return;
            }
        }

        if (dist <= stopDist || dist < 0.001f)
        {
            _vx = 0f;
            _vy = 0f;
            MoveDirX = 0f;
            MoveDirY = 0f;
            SetState(PetState.Idle, 0.3f);
            return;
        }

        // 减速区也按身高算：一整个身高之内逐渐减速，太长会看着"磨蹭"
        float speedScale = Math.Clamp((dist - stopDist) / (CharacterHeight * 0.94f), 0f, 1f);
        speedScale = Math.Max(0.18f, speedScale);
        float targetVx = dx / dist * ChaseSpeed * speedScale;
        float targetVy = dy / dist * ChaseSpeed * speedScale;

        float k = Math.Min(1f, dt * 8f);
        _vx += (targetVx - _vx) * k;
        _vy += (targetVy - _vy) * k;

        X += _vx * dt;
        Y += _vy * dt;
        ClampToScreen();

        float speed = MathF.Sqrt(_vx * _vx + _vy * _vy);
        if (speed > 2f)
        {
            MoveDirX = _vx / speed;
            MoveDirY = _vy / speed;
        }

        // 追鼠标是二维行走，和任务栏漫步走的是同一套侧身步态帧，所以朝向也得在这里跟着更新。
        // 用目标方向（dx）而不是瞬时速度：弹簧在起步 / 绕行时会短暂反冲，按速度换向会左右抖。
        if (dx > 2f)
        {
            Facing = 1;
        }
        else if (dx < -2f)
        {
            Facing = -1;
        }

        // 被屏幕边缘挡住、速度掉到几乎没有时，先停一下，下一帧会再尝试
        if (speed < 4f && dist > stopDist * 1.3f)
        {
            _vx = 0f;
            _vy = 0f;
            MoveDirX = 0f;
            MoveDirY = 0f;
            SetState(PetState.Idle, 0.5f);
        }
    }

    private void ClampToScreen()
    {
        float minX = ScreenArea.Left;
        float maxX = ScreenArea.Right - Width;
        if (maxX < minX)
        {
            maxX = minX;
        }

        // 爬墙 / 荡秋千 / 正走向边框时，窗口本来就要探出屏幕一点（不然人贴不住边线），
        // 这时候放宽左右界限，否则每帧都会被拽回屏幕里，永远走不到边缘。
        if (_climbApproachSide != 0 || State is PetState.Climb or PetState.Swing)
        {
            minX -= Width * 0.2f;
            maxX += Width * 0.2f;
        }

        X = Math.Clamp(X, minX, maxX);

        float minY = ScreenArea.Top;
        float maxY = ScreenArea.Bottom - Height * FootRatio;
        if (maxY < minY)
        {
            maxY = minY;
        }

        Y = Math.Clamp(Y, minY, maxY);
    }

    private void BeginRandomWalk()
    {
        if (Mode == RoamMode.Chase)
        {
            return;
        }

        if (Mode == RoamMode.Ground)
        {
            int dir = _rand.Next(2) == 0 ? 1 : -1;
            if (FootScreenX < ScreenArea.Left + Width * 0.9f) dir = 1;
            if (FootScreenX > ScreenArea.Right - Width * 0.9f) dir = -1;
            Facing = dir;
            SetState(PetState.Walk, 1.8f + (float)_rand.NextDouble() * 3.2f);
            return;
        }

        // Free：随机挑一个窗口左上角的位置，换算成脚底目标点
        Rectangle area = ScreenArea;
        float minTopX = area.Left + Width * 0.08f;
        float maxTopX = area.Right - Width * 1.08f;
        // 纵向活动范围同样按身高算（原先是"从窗口顶往下 0.2 个窗口"）
        float minTopY = area.Top + CharacterHeight * 0.25f;
        float maxTopY = area.Bottom - Height * FootRatio;
        if (maxTopX < minTopX) maxTopX = minTopX;
        if (maxTopY < minTopY) maxTopY = minTopY;

        float tx = minTopX + (float)_rand.NextDouble() * (maxTopX - minTopX);
        float ty = minTopY + (float)_rand.NextDouble() * (maxTopY - minTopY);
        _walkTargetX = tx + Width * 0.5f;
        _walkTargetY = ty + Height * FootRatio;

        float dx = _walkTargetX - FootScreenX;
        float dy = _walkTargetY - FootScreenY;
        float dist = MathF.Sqrt(dx * dx + dy * dy);
        float seconds = Math.Clamp(dist / Math.Max(1f, WalkSpeed) * 1.08f, 0.9f, 5.5f);
        SetState(PetState.Walk, seconds);
    }

    private void NextState()
    {
        if (Mode == RoamMode.Chase)
        {
            SetState(PetState.Idle, 0.4f);
            return;
        }

        if (Airborne)
        {
            SetState(PetState.Idle, 0.6f);
            return;
        }

        if (State == PetState.Sleep)
        {
            SetState(PetState.Idle, 1.3f);
            return;
        }

        double r = _rand.NextDouble();

        // 长时间没人理，就自己睡一觉
        if (_idleSeconds > 70 && r < 0.55)
        {
            _idleSeconds = 0f;
            Sleep(14f + (float)_rand.NextDouble() * 16f);
            return;
        }

        if (r < 0.26)
        {
            SetState(PetState.Idle, 2.2f + (float)_rand.NextDouble() * 2.8f);
        }
        else if (r < 0.58)
        {
            BeginRandomWalk();
        }
        else if (r < 0.72)
        {
            // 这里原来是"原地蹦一下"（PetState.Jump），青蛙时代的动作：
            // 人形角色在地上突然弹一下非常出戏，删掉，改成站住歇一会儿。
            SetState(PetState.Idle, 1.8f + (float)_rand.NextDouble() * 1.8f);
        }
        else if (r < 0.88 && CanClimb)
        {
            // 去爬一爬屏幕的左右边框：一半概率爬到顶顺势荡会儿秋千，一半爬到半路就撒手。
            // 这里只是下命令，它会自己先走到边上，再开始爬。
            _idleSeconds = 0f;
            int side = _rand.Next(2) == 0 ? -1 : 1;
            float topLimit = ScreenArea.Top + CharacterHeight * 0.10f;
            float bottomLimit = Math.Max(topLimit, GroundFootY - Height * FootRatio - CharacterHeight * 0.25f);
            float aim = _rand.NextDouble() < 0.5
                ? topLimit
                : topLimit + (float)_rand.NextDouble() * (bottomLimit - topLimit);
            StartClimbTo(side, aim);
        }
        else
        {
            SetState(PetState.Idle, 1.4f + (float)_rand.NextDouble() * 2.2f);
        }
    }

    // ─────────────────────────── 视线与朝向 ───────────────────────────

    private void UpdateGaze(Point cursor)
    {
        // 脸的纵向位置按身高算（脚底往上约四分之三身高），不能按窗口高——窗口上沿那截现在是空的
        float faceX = FootScreenX;
        float faceY = FootScreenY - CharacterHeight * 0.75f;

        LookDirX = Math.Clamp((cursor.X - faceX) / Math.Max(1f, Width * 1.05f), -1f, 1f);
        LookDirY = Math.Clamp((cursor.Y - faceY) / Math.Max(1f, CharacterHeight * 1.2f), -1f, 1f);
    }

    private void UpdateViewTargets()
    {
        if (State == PetState.Walk)
        {
            float dx = MoveDirX;
            float dy = MoveDirY;
            float adx = MathF.Abs(dx);

            if (dy <= -0.45f && -dy >= adx * 0.9f)
            {
                // 朝屏幕上方走：露背影
                ViewTurn = 0f;
                ViewBack = 1f;
            }
            else if (dy >= 0.86f && adx <= dy * 0.45f)
            {
                // 朝屏幕下方走：正面朝你走来
                ViewTurn = 0f;
                ViewBack = 0f;
            }
            else if (adx >= MathF.Abs(dy) * 1.25f)
            {
                // 纯横向（任务栏左右）：侧面
                ViewTurn = dx >= 0f ? 1f : -1f;
                ViewBack = 0f;
            }
            else
            {
                // 斜着走：四分之三侧
                ViewTurn = (dx >= 0f ? 1f : -1f) * 0.52f;
                ViewBack = 0f;
            }
        }
        else if (State is PetState.Dragged or PetState.Sleep)
        {
            ViewTurn = 0f;
            ViewBack = 0f;
        }
        else if (State is PetState.Climb or PetState.Swing)
        {
            // 爬墙有自己的序列帧，转身量只是给"万一淡入淡出的过渡帧"一个合理朝向
            ViewTurn = ClimbSide < 0 ? -1f : 1f;
            ViewBack = 0f;
        }
        else
        {
            // 待机不跟鼠标转脸：脸一转，四视图就开始交叉淡化，脸上会拖出一道半透明双影。
            // "我在看你"交给眼珠层（SpritePainter.DrawEyePatch）去表达；
            // 只有刚被戳过的那一秒多才整张扭过去——那是有意做出来的反应，值得一次真转身。
            ViewTurn = TotalTime < _pokeUntil ? _pokeTurn : 0f;
            ViewBack = 0f;
        }
    }
}
