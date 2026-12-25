namespace DeskPet;

/// <summary>
/// 二阶弹簧（刚度 + 阻尼）：把"目标值"变成"带惯性的当前值"。
/// 桌宠帧率会随系统负载浮动，所以内部按固定子步长积分，保证不同帧率下手感一致。
/// </summary>
internal struct Spring
{
    private readonly float _stiffness;
    private readonly float _damping;

    public float Value;
    public float Velocity;

    public Spring(float stiffness, float damping)
    {
        _stiffness = stiffness;
        _damping = damping;
        Value = 0f;
        Velocity = 0f;
    }

    public void Step(float target, float dt)
    {
        if (dt <= 0f || float.IsNaN(dt))
        {
            return;
        }

        // 单步不超过 1/240 秒：卡一下也不会把弹簧"炸"飞
        const float maxStep = 1f / 240f;
        int steps = Math.Clamp((int)MathF.Ceiling(dt / maxStep), 1, 32);
        float h = dt / steps;

        for (int i = 0; i < steps; i++)
        {
            float accel = (target - Value) * _stiffness - Velocity * _damping;
            Velocity += accel * h;
            Value += Velocity * h;
        }
    }

    public void Kick(float impulse)
    {
        Velocity += impulse;
    }

    public void Reset(float value)
    {
        Value = value;
        Velocity = 0f;
    }
}

/// <summary>
/// 桌宠的"骨架"：把大脑给出的目标和冲击，变成带惯性、会回弹的姿态。
///
/// v2 的立绘是四张整图，没有分层眼球可以用，所以"活"的层次改由这些弹簧给：
///   · Turn   转身（左/右）—— 视线先到，身体转过去会慢半拍、到位后轻轻回弹；
///   · Back   从正面/侧面转成背面（往屏幕上方走时）；
///   · Tilt   朝鼠标方向歪身：看左往左倾，看右往右倾；
///   · Reach  看上看下时整个人轻轻探出去一点；
///   · Squash 落地压扁再弹回；走路时落脚压扁、抬脚拉长；
///   · DragTilt 被拎起来时跟着甩动方向晃，像一根软软的挂件；
///   · WalkBob / WalkRoll 走路时一颠一颠、左右小摆。
/// </summary>
public sealed class PetRig
{
    private Spring _turn = new(150f, 18f);
    private Spring _back = new(165f, 20f);
    private Spring _tilt = new(95f, 14f);
    private Spring _reach = new(120f, 16f);
    private Spring _dragTilt = new(55f, 8f);
    private Spring _squash = new(280f, 16f);

    // 眼珠偏转：比身体转得慢一点、软一点，鼠标一甩过去眼睛是"滑"过去的，不是瞬移
    private Spring _eyeX = new(26f, 9f);
    private Spring _eyeY = new(26f, 9f);

    private bool _wasAirborne;
    private bool _hasLast;
    private float _lastX;
    private float _lastY;
    private float _walkPhase;
    private float _walkAmount;
    private float _walkBlend;
    private float _walkFrontBlend;
    private float _walkBackBlend;
    private float _idleBlend;
    private float _liftBlend;
    private float _sitBlend;
    private float _climbBlend;
    private float _patBlend;
    private float _pivotBlend;
    private float _time;

    /// <summary>是否对鼠标有反应。关掉后转身和歪身会自己回到中位。</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>转身量：-1 左侧面，-0.52 左四分之三，0 正面，+0.52 右四分之三，+1 右侧面。</summary>
    public float Turn => _turn.Value;

    /// <summary>背面权重（0 正面/侧面，1 背面）。</summary>
    public float Back => Math.Clamp(_back.Value, 0f, 1f);

    /// <summary>整体倾角（度，顺时针为正）= 看鼠标的歪身 + 被拎着甩的晃。</summary>
    public float Tilt => _tilt.Value + _dragTilt.Value;

    /// <summary>眼珠的横向偏转（-1 最左，1 最右），已经过弹簧平滑，画眼层时按它平移。</summary>
    public float EyeX => Math.Clamp(_eyeX.Value, -1f, 1f);

    /// <summary>眼珠的纵向偏转（-1 最上，1 最下）。</summary>
    public float EyeY => Math.Clamp(_eyeY.Value, -1f, 1f);

    /// <summary>看上看下的纵向探身（逻辑像素，负值向上）。</summary>
    public float ReachY => _reach.Value;

    /// <summary>横向拉伸系数（1 = 不变）。</summary>
    public float SquashX => Math.Clamp(1f + SquashAmount * 0.55f, 0.85f, 1.18f);

    /// <summary>纵向压缩系数（1 = 不变）。</summary>
    public float SquashY => Math.Clamp(1f - SquashAmount, 0.82f, 1.12f);

    /// <summary>
    /// 走路时脚离地的高度（逻辑像素，只用来上移画面，不改真正的坐标）。
    /// 步态序列帧自己已经带起伏了，这里只留一点点"润滑"，不然会双重上下动。
    /// 乘 walkBlend 是为了让纵向行走（正面 / 背面序列帧）不再叠加这层起伏。
    /// </summary>
    public float WalkBob => _walkAmount * _walkBlend * MathF.Abs(MathF.Sin(_walkPhase)) * 1.5f;

    /// <summary>走路时的左右小摆（度），同样只留一丝，且只给侧身步态。</summary>
    public float WalkRoll => _walkAmount * _walkBlend * MathF.Sin(_walkPhase) * 0.6f;

    /// <summary>
    /// 侧身步态帧的混入比例（0 = 纯四视图立绘，1 = 纯步态序列）。
    /// 起步和停下时如果直接切，会有一帧从正面立绘突然变成侧身迈步的硬跳，
    /// 这里用一个 0.14 秒的淡入淡出把它抹平。
    /// </summary>
    public float WalkBlend => _walkBlend;

    /// <summary>正面朝镜头走来时的步态帧混入比例（往屏幕下方走）。</summary>
    public float WalkFrontBlend => _walkFrontBlend;

    /// <summary>背对镜头走开时的步态帧混入比例（往屏幕上方走）。</summary>
    public float WalkBackBlend => _walkBackBlend;

    /// <summary>
    /// 正面待机序列帧的混入比例。只有"原地待着、而且基本朝正前方"时才播：
    /// 呼吸和眨眼是正面素材，转成侧脸还套它就会脸和身子对不上，所以一侧头就交回四视图。
    /// </summary>
    public float IdleBlend => _idleBlend;

    /// <summary>被鼠标拎起来时的悬空序列帧混入比例。</summary>
    public float LiftBlend => _liftBlend;

    /// <summary>坐秋千帧的混入比例：只有 Swing 状态才是 1。</summary>
    public float SitBlend => _sitBlend;

    /// <summary>爬墙帧的混入比例（0 ~ 1）。</summary>
    public float ClimbBlend => _climbBlend;

    /// <summary>被摸头反应帧的混入比例：鼠标停在头顶上是 1，走开慢慢退回 0。</summary>
    public float PatBlend => _patBlend;

    /// <summary>
    /// 全局动画时钟（秒，一直累加）。序列帧用它算相位，
    /// 这样反复进出待机 / 拖动状态时循环不会每次都从头一帧重新开始。
    /// </summary>
    public float AnimTime => _time;

    /// <summary>
    /// 旋转中心从脚底往人身上移多少（逻辑像素）。
    /// 站着时绕脚底转（钉在地上）；被拎起来时绕腰腹转，才像挂在半空的物件而不是绕脚尖甩。
    /// </summary>
    public float PivotLift => _pivotBlend * PetRenderer.CanvasHeight;

    private float SquashAmount =>
        _squash.Value + _walkAmount * (0.5f - MathF.Abs(MathF.Sin(_walkPhase))) * 0.015f;

    public void Update(float dt, PetBrain pet)
    {
        if (dt <= 0f)
        {
            return;
        }

        _time += dt;

        // 被拎起来的时候不该还盯着鼠标，脖子会扭断的
        bool look = Enabled
            && pet.State is not (PetState.Dragged or PetState.Sleep);

        // ── 转身 / 背面 ──
        float targetTurn;
        float targetBack;
        if (pet.State is PetState.Dragged or PetState.Sleep)
        {
            targetTurn = 0f;
            targetBack = 0f;
        }
        else if (pet.State == PetState.Walk)
        {
            targetTurn = pet.ViewTurn;
            targetBack = pet.ViewBack;
        }
        else
        {
            // 站着的时候完全不跟鼠标转：呼吸帧是正脸正身，一转脸四视图交叉淡化会在脸上
            // 拖出一道半透明的双影。想表达"我在看你"改用眼珠（SpritePainter.DrawEyePatch）加歪身。
            // 只有被戳的那一秒多（PetBrain 会给 ViewTurn 一个非零值）才真扭过去。
            targetTurn = look ? pet.ViewTurn : 0f;
            targetBack = 0f;
        }

        _turn.Step(Math.Clamp(targetTurn, -1f, 1f), dt);
        _back.Step(Math.Clamp(targetBack, 0f, 1f), dt);

        // ── 歪身：待机看得明显一点；走路时只留一点点，主要让位给步态摆动 ──
        float tiltTarget = 0f;
        if (look)
        {
            float maxTilt = pet.State == PetState.Walk ? 1.1f : 3.2f;
            tiltTarget = pet.LookDirX * maxTilt;
        }

        _tilt.Step(tiltTarget, dt);

        // ── 眼珠：只跟鼠标，身体不跟着转 ──
        _eyeX.Step(look ? pet.LookDirX : 0f, dt);
        _eyeY.Step(look ? pet.LookDirY : 0f, dt);

        // ── 上下探身 ──
        float reachTarget = look ? pet.LookDirY * 2.0f : 0f;
        _reach.Step(reachTarget, dt);

        // ── 被拎着甩：根据这一帧被拖动的位置变化算速度，反方向晃 ──
        if (pet.State == PetState.Dragged)
        {
            if (_hasLast && dt > 0.001f)
            {
                float vx = (pet.X - _lastX) / dt;
                float target = Math.Clamp(-vx / 900f, -1f, 1f) * 8.5f;
                _dragTilt.Step(target, dt);
            }
        }
        else
        {
            _dragTilt.Step(0f, dt);
        }

        _lastX = pet.X;
        _lastY = pet.Y;
        _hasLast = true;

        // ── 落地冲击：从空中落回地面的那一帧压一下，然后自己弹回来 ──
        if (_wasAirborne && !pet.Airborne)
        {
            _squash.Kick(2.4f);
        }

        _wasAirborne = pet.Airborne;

        // 自由落体时身体轻微拉长一点，落地的压扁才有"砸下来"的对比；
        // 被拎着不算下落（那是被人提着晃），保持原比例
        float squashTarget = pet.Airborne && pet.State != PetState.Dragged ? -0.05f : 0f;
        _squash.Step(squashTarget, dt);

        // ── 步态：走路量平滑地从 0 淡入，停下再淡出；相位只在走的时候推进 ──
        float targetAmount = pet.State == PetState.Walk ? 1f : 0f;
        _walkAmount += (targetAmount - _walkAmount) * Math.Min(1f, dt * 11f);
        if (targetAmount > 0f || _walkAmount > 0.005f)
        {
            _walkPhase += dt * 8.6f;
            if (_walkPhase > MathF.PI * 200f)
            {
                _walkPhase -= MathF.PI * 200f;
            }
        }
        else
        {
            _walkAmount = 0f;
        }

        // ── 步态帧的淡入淡出：约 0.14 秒，进得快一点、出得稍慢一点，收脚更自然 ──
        // 三种步态各管一个方向，同一时刻只有一个目标为 1：
        //   横向为主      -> 侧身迈步帧（12 帧，朝左素材，靠 Facing 镜像）
        //   纵向、往上走  -> 背对镜头走开的帧
        //   纵向、往下走  -> 正面朝镜头走来的帧
        // 纵向不再退化成四视图整图平移，那样腿完全不动，一看就是贴图在滑。
        float sideTarget = 0f;
        float frontTarget = 0f;
        float backTarget = 0f;
        if (pet.State == PetState.Walk)
        {
            float adx = MathF.Abs(pet.MoveDirX);
            float ady = MathF.Abs(pet.MoveDirY);
            if (ady < 0.35f || adx >= ady * 1.2f)
            {
                sideTarget = 1f;
            }
            else if (pet.MoveDirY < 0f)
            {
                backTarget = 1f;
            }
            else
            {
                frontTarget = 1f;
            }
        }
        else if (pet.IsThrown)
        {
            // 被甩出去：用侧身蹬腿帧，别用悬空站立帧。
            // 悬空帧是"被拎着轻晃"的直立姿态，整体一转就成了"斜着滑过去的木偶"，
            // 实机就是这个观感；侧身步态帧在空中有迈步动作，配倾斜才像被丢出去。
            sideTarget = 1f;
        }

        _walkBlend = Approach(_walkBlend, sideTarget, dt);
        _walkFrontBlend = Approach(_walkFrontBlend, frontTarget, dt);
        _walkBackBlend = Approach(_walkBackBlend, backTarget, dt);

        // ── 待机呼吸帧：站在原地、并且基本朝正前方时混进来 ──
        // 转身量一变大就让位给四视图——素材是正脸正身，侧着摆会露馅。
        float idleTarget = 0f;
        if (pet.State == PetState.Idle && !pet.Airborne)
        {
            float sideFacing = Math.Clamp((MathF.Abs(_turn.Value) - 0.20f) / 0.16f, 0f, 1f);
            idleTarget = 1f - sideFacing * sideFacing * (3f - 2f * sideFacing);
        }

        _idleBlend += (idleTarget - _idleBlend) * Math.Min(1f, dt * 6.5f);
        if (idleTarget <= 0f && _idleBlend < 0.004f)
        {
            _idleBlend = 0f;
        }

        // ── 悬空帧：抓起 / 轻放回落 / 荡秋千用 ──
        // 悬空帧的脚离地 30px、手臂是垂着的，和站姿帧差得太多；
        // 只要交叉淡化，中间那几帧就必然是"两个小人叠在一起"的双影。
        // 轻放的下落过程也算"悬空"：之前只把 Dragged 算进去，一松手就切回站姿，
        // 结果整个自由落体都是"站着从天上平移下来"，腿和手一动不动，非常假。
        // 但"被甩出去"例外——那个交给侧身步态帧（见上面的 IsThrown 分支），
        // 直立悬空帧一歪就成木偶。
        // 荡秋千专门用这张：双脚并拢、手臂垂在身侧，坐在板上、腿垂在板前，
        // 正是"坐着荡秋千"的样子；配正面待机帧反而像站着踩在板上。
        _liftBlend = pet.State == PetState.Dragged || (pet.Airborne && !pet.IsThrown) ? 1f : 0f;

        // ── 坐秋千帧：素材里人坐在木板上、两手各抓一根绳，整段直接用 ──
        // 悬空帧是"垂着手的悬空小人"，挂在代码画的板上怎么看都是"站在板后面"；
        // 这一层一出现就把悬空层压掉（SpritePainter 里 liftWeight *= 1 - sitWeight），
        // 否则两个小人叠在一起。
        _sitBlend = Approach(_sitBlend, pet.State == PetState.Swing ? 1f : 0f, dt);

        // ── 爬墙帧：只有 Climb 状态才用，进得快一点，出的时候稍慢，免得掉下来那一下太硬 ──
        _climbBlend = Approach(_climbBlend, pet.State == PetState.Climb ? 1f : 0f, dt);

        // ── 摸头反应帧：鼠标在头顶上划过才算（PetForm 判"滑动够一段"再调 StartPat） ──
        // 素材是正脸整身，所以被打断的走路 / 发呆 / 跳跃 / 睡觉都直接切进来；
        // 但被拎着、爬边框、荡秋千、还在空中时不给它上场——那几种打断会让人停在半空。
        bool patAllowed = pet.Patted
            && !pet.Airborne
            && pet.State is not (PetState.Dragged or PetState.Climb or PetState.Swing);
        float patTarget = patAllowed ? 1f : 0f;
        _patBlend += (patTarget - _patBlend) * Math.Min(1f, dt * 9f);
        if (patTarget <= 0f && _patBlend < 0.004f)
        {
            _patBlend = 0f;
        }

        // 旋转中心不能跟着硬切，否则松手瞬间绕点从腰跳回脚，整个身子会抽一下
        _pivotBlend += (_liftBlend - _pivotBlend) * Math.Min(1f, dt * 14f);
        if (_liftBlend <= 0f && _pivotBlend < 0.004f)
        {
            _pivotBlend = 0f;
        }
    }

    /// <summary>朝目标值靠拢：进得快、出得慢一点，收尾直接归零免得留残值。</summary>
    private static float Approach(float value, float target, float dt)
    {
        float rate = target > value ? 7.2f : 5.4f;
        float v = value + (target - value) * Math.Min(1f, dt * rate);
        if (target <= 0f && v < 0.004f)
        {
            v = 0f;
        }

        return v;
    }

    /// <summary>切换大小 / 重置时清回中位，免得上一份姿态"粘"过来。</summary>
    public void Reset()
    {
        _turn.Reset(0f);
        _back.Reset(0f);
        _tilt.Reset(0f);
        _reach.Reset(0f);
        _dragTilt.Reset(0f);
        _squash.Reset(0f);
        _walkPhase = 0f;
        _walkAmount = 0f;
        _walkBlend = 0f;
        _walkFrontBlend = 0f;
        _walkBackBlend = 0f;
        _idleBlend = 0f;
        _liftBlend = 0f;
        _sitBlend = 0f;
        _climbBlend = 0f;
        _patBlend = 0f;
        _pivotBlend = 0f;
        _time = 0f;
        _wasAirborne = false;
        _hasLast = false;
    }
}

