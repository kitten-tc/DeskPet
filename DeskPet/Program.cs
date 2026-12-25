namespace DeskPet;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        // 只打印一行版本号就退出，不启动桌宠、不占单实例互斥体
        // 例：DeskPet.exe --version
        if (args.Length >= 1 && (args[0] == "--version" || args[0] == "-v"))
        {
            PrintVersion();
            return;
        }

        // 开发用：把各状态渲染成一张对照图（不启动桌宠）
        // 例：DeskPet.exe --preview out.png
        if (args.Length >= 2 && args[0] == "--preview")
        {
            PreviewRenderer.RenderTo(args[1]);
            return;
        }

        // 开发用：视线方位对照图，看"眼睛先到、头后跟"的错位效果
        // 例：DeskPet.exe --looktest out.png
        if (args.Length >= 2 && args[0] == "--looktest")
        {
            PreviewRenderer.RenderLookTest(args[1]);
            return;
        }

        // 开发用：过渡时间轴，检查"眼睛先到、头后跟"的连贯性
        // 例：DeskPet.exe --timeline out.png
        if (args.Length >= 2 && args[0] == "--timeline")
        {
            PreviewRenderer.RenderTimeline(args[1]);
            return;
        }

        // 开发用：走路循环逐帧，检查步态
        // 例：DeskPet.exe --walk out.png
        if (args.Length >= 2 && args[0] == "--walk")
        {
            PreviewRenderer.RenderWalkCycle(args[1]);
            return;
        }

        // 开发用：原地待机循环逐帧（呼吸 + 眨眼）
        // 例：DeskPet.exe --idle out.png
        if (args.Length >= 2 && args[0] == "--idle")
        {
            PreviewRenderer.RenderIdleCycle(args[1]);
            return;
        }

        // 开发用：被摸头反应循环逐帧（闭眼 + 歪头）
        // 例：DeskPet.exe --pat out.png
        if (args.Length >= 2 && args[0] == "--pat")
        {
            PreviewRenderer.RenderPatCycle(args[1]);
            return;
        }

        // 开发用：被拎起来悬空循环逐帧
        // 例：DeskPet.exe --lift out.png
        if (args.Length >= 2 && args[0] == "--lift")
        {
            PreviewRenderer.RenderLiftCycle(args[1]);
            return;
        }

        // 开发用：松手落地逐帧
        // 例：DeskPet.exe --drop out.png
        if (args.Length >= 2 && args[0] == "--drop")
        {
            PreviewRenderer.RenderDrop(args[1]);
            return;
        }

        // 开发用：追鼠标时朝左 / 朝右的对照
        // 例：DeskPet.exe --chase out.png
        if (args.Length >= 2 && args[0] == "--chase")
        {
            PreviewRenderer.RenderChaseDirection(args[1]);
            return;
        }

        // 开发用：同一帧步态下 Facing -1 / +1 的镜像对照
        // 例：DeskPet.exe --facing out.png
        if (args.Length >= 2 && args[0] == "--facing")
        {
            PreviewRenderer.RenderFacingCheck(args[1]);
            return;
        }

        // 开发用：甩出去 / 爬边框 / 荡秋千
        // 例：DeskPet.exe --throw out.png
        if (args.Length >= 2 && args[0] == "--throw")
        {
            PreviewRenderer.RenderThrow(args[1]);
            return;
        }

        // 例：DeskPet.exe --climb out.png
        if (args.Length >= 2 && args[0] == "--climb")
        {
            PreviewRenderer.RenderClimb(args[1]);
            return;
        }

        if (args.Length >= 2 && args[0] == "--swing")
        {
            PreviewRenderer.RenderSwing(args[1]);
            return;
        }

        if (args.Length >= 2 && args[0] == "--approach")
        {
            PreviewRenderer.RenderClimbApproach(args[1]);
            return;
        }

        // 开发用：纵向行走（往屏幕上方走露背影 / 往下方走正面朝镜头）
        // 例：DeskPet.exe --vwalk out.png
        if (args.Length >= 2 && args[0] == "--vwalk")
        {
            PreviewRenderer.RenderVerticalWalk(args[1]);
            return;
        }

        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        try
        {
            Application.EnableVisualStyles();
        }
        catch (UnauthorizedAccessException)
        {
            // 没有 app.manifest 的时候，这一句会往 %TEMP% 写一个激活上下文文件。
            // 单文件自包含 + 临时目录被拦的环境下写不进去，会直接崩在启动第一行。
            // 视觉样式已经由 app.manifest 里声明的 comctl32 6.0 保证，这里失败可以忽略。
        }

        Application.SetCompatibleTextRenderingDefault(false);
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => ShowError(e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => ShowError(e.ExceptionObject as Exception);

        // 名字带 .Oc：D:\DeskBox 那个旧程序也用 DeskPet.SingleInstance，
        // 同一会话里它会占着这个名字，导致本程序启动后立刻静默退出
        using var mutex = new Mutex(initiallyOwned: true, @"Local\DeskPet.Oc.SingleInstance", out bool createdNew);
        if (!createdNew)
        {
            MessageBox.Show(
                "桌宠已经在桌面上了，找找屏幕右下角~",
                "桌宠",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
            return;
        }

        // 用 `dotnet DeskPet.dll` 启动时，进程会挂在 dotnet 的控制台上。Win11 的默认终端是
        // Windows Terminal，桌面上就会多出一块标题写着 "C:\Program Files\dotnet\dotnet" 的黑窗，
        // 而且它跟着抢前台，切窗口时反复冒出来挡工作区。
        // GUI 程序根本不需要控制台，这里直接脱离：那块黑窗（tab）自己就关了。
        // 双击 发布\DeskPet.exe 时本来就没有控制台，这句是空操作。
        if (NativeMethods.GetConsoleWindow() != IntPtr.Zero)
        {
            NativeMethods.FreeConsole();
        }

        // 开发用：启动时直接把控制面板打开
        // 例：DeskPet.exe --panel
        PetForm pet = new();
        if (Array.IndexOf(args, "--panel") >= 0)
        {
            pet.Shown += (_, _) => pet.OpenPanel();
        }

        // 开发用：把控制面板画成一张 PNG（不用截屏，游戏全屏时也能核对外观）
        // 例：DeskPet.exe --panelshot 面板.png
        if (Array.IndexOf(args, "--panelshot") >= 0 && args.Length >= 2)
        {
            string shotPath = args[Array.IndexOf(args, "--panelshot") + 1];
            SettingsForm.RenderPreview(pet, shotPath);
            return;
        }

        // 开发用：把说话气泡画成一张 PNG，用来对比气泡的字号、折行和圆角
        // 例：DeskPet.exe --bubbleshot 气泡.png "喝水提醒：现在就是好时机"
        if (Array.IndexOf(args, "--bubbleshot") >= 0 && args.Length >= 3)
        {
            int at = Array.IndexOf(args, "--bubbleshot");
            SpeechBubble.SavePreview(args[at + 2], args[at + 1], 1.0f);
            return;
        }

        if (Array.IndexOf(args, "--bubbleshot-long") >= 0 && args.Length >= 2)
        {
            int at = Array.IndexOf(args, "--bubbleshot-long");
            SpeechBubble.SavePreview(
                "今天在整理代码的时候发现，很多事情其实不是做不到，只是没人告诉你第一步该怎么走",
                args[at + 1],
                1.0f);
            return;
        }

        // 开发用：启动后按指定文案说一句，方便截屏核对气泡贴在头顶的位置
        // 例：DeskPet.exe --say "喝水提醒：现在就是好时机"
        if (Array.IndexOf(args, "--say") >= 0 && args.Length >= 2)
        {
            string line = args[Array.IndexOf(args, "--say") + 1];
            pet.Shown += (_, _) =>
            {
                var t = new System.Windows.Forms.Timer { Interval = 1400 };
                t.Tick += (_, _) =>
                {
                    t.Stop();
                    t.Dispose();
                    pet.SayLine(line);
                };
                t.Start();
            };
        }

        Application.Run(pet);
    }

    // GUI 子系统（WinExe）启动时本身没有控制台，直接 Console.WriteLine 在 cmd / PowerShell 里
    // 一个字都看不到。这里按三种情况分开处理，保证"一定能看到版本号"：
    //   1. 输出被重定向到文件 / 管道（cmd 的 > v.txt、PowerShell 的 |）—— 句柄本身有效，直接写；
    //   2. 在 cmd / PowerShell 窗口里直接跑 —— 先 AttachConsole 挂到那个窗口的控制台，再写；
    //   3. 双击运行之类根本没有控制台 —— 退回弹窗。
    private static void PrintVersion()
    {
        // 整行只用 ASCII：cmd 默认 936 代码页，写中文会变成乱码
        string line = "DeskPet v" + AppInfo.Version + "  (win-x64, self-contained, .NET 9)";

        if (NativeMethods.IsStandardOutputRedirected())
        {
            WriteLine(line);
            return;
        }

        if (NativeMethods.AttachConsole(NativeMethods.AttachParentProcess))
        {
            try
            {
                WriteLine(line);
            }
            finally
            {
                NativeMethods.FreeConsole();
            }

            return;
        }

        MessageBox.Show(
            line,
            "桌宠 版本",
            MessageBoxButtons.OK,
            MessageBoxIcon.Information);
    }

    private static void WriteLine(string line)
    {
        // 每次重新 OpenStandardOutput：AttachConsole 之前取到的句柄是无效的
        using var stdout = new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true };
        stdout.WriteLine(line);
    }

    private static void ShowError(Exception? ex)
    {
        if (ex == null)
        {
            return;
        }

        MessageBox.Show(
            "桌宠遇到了一点问题：\n\n" + ex.Message,
            "桌宠",
            MessageBoxButtons.OK,
            MessageBoxIcon.Error);
    }
}
