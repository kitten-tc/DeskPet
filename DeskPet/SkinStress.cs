using System.Diagnostics;

namespace DeskPet;

/// <summary>
/// 开发用：来回换形象，量内存。
///
/// 为什么要有它：换形象会把三十多兆的位图整套换下来，如果旧的没释放干净，
/// 表面上"能用"，但换几次内存就翻一倍 —— 这种问题必须真换十次、把数字摊出来才看得见。
/// 这里走的是和右键菜单、控制面板完全相同的换形象路径（PetForm.SwitchSkin），
/// 只是把"记住选择"关掉，免得把用户选的形象改掉。
/// </summary>
internal static class SkinStress
{
    public static void Run(PetForm pet, int rounds)
    {
        var ids = new List<string> { "builtin" };
        foreach (PackEntry entry in SkinCatalog.Discover())
        {
            if (entry.Usable)
            {
                ids.Add(entry.Id);
            }
        }

        if (ids.Count < 2)
        {
            Program.Emit("packs 里只有一个形象（或者只有内置的），没法来回换。先丢一个包进去再试。");
            return;
        }

        pet.Show();
        Application.DoEvents();
        Thread.Sleep(300);
        Application.DoEvents();

        var lines = new List<string> { "形象来回换 " + rounds + " 次（每次换完都真渲染几帧，回收一次再量）：" };

        // 先量一次起点，同样走一遍回收，起点和后面才有可比性
        Collect();
        long start = PrivateBytes();
        string current = pet.SkinId;
        lines.Add($"  起始　　　{current}　私有内存 {Mb(start)}");

        for (int i = 1; i <= rounds; i++)
        {
            string target = ids[i % ids.Count];
            if (string.Equals(target, current, StringComparison.OrdinalIgnoreCase))
            {
                // 这一步本来要换成"现在这个"，换成下一个，保证每一次都真的换了一整套
                target = ids[(i + 1) % ids.Count];
            }

            bool ok = pet.SwitchSkin(target, remember: false);
            Application.DoEvents();
            Thread.Sleep(120);
            Application.DoEvents();

            Collect();
            current = pet.SkinId;
            long used = PrivateBytes();
            lines.Add($"  第 {i,2} 次 →　{current}{(ok ? "" : "（没换成）")}　私有内存 {Mb(used)}");
        }

        Collect();
        long end = PrivateBytes();

        lines.Add($"  回收之后　{current}　私有内存 {Mb(end)}");
        lines.Add($"  合计变化 {(end - start) / 1024d / 1024d:+0.0;-0.0;0.0} MB（起始 {Mb(start)} → 结束 {Mb(end)}）");
        Program.Emit(string.Join(Environment.NewLine, lines));

        // 故意不 pet.Close()：关窗会顺手把设置写一遍，测试不该改用户的东西。
        // Main 返回后进程自己结束，托盘和窗口跟着没。
    }

    /// <summary>把垃圾收干净再量，不然量到的是"还没回收的旧图"，看着像泄漏。</summary>
    private static void Collect()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        Application.DoEvents();
    }

    private static long PrivateBytes()
    {
        using Process me = Process.GetCurrentProcess();
        me.Refresh();
        return me.PrivateMemorySize64;
    }

    private static string Mb(long bytes) => (bytes / 1024d / 1024d).ToString("0.0") + " MB";
}
