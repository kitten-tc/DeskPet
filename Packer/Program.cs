namespace Packer;

using System.Text;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        // 无界面自测 / 脚本打包入口：
        //   Packer.exe --diff          只看当前版本和自动对比清单，不打包
        //   Packer.exe --pack "公告"   跑完整打包流程，公告说明作为参数传入
        if (args.Length >= 1 && args[0] == "--diff")
        {
            Console.OutputEncoding = Encoding.UTF8;
            var svc = new PackingService();
            string version = svc.ReadVersion();
            var previous = svc.LoadPrevious(version);
            var current = SourceSnapshot.Build(svc.ProjectDir, version);
            var diff = DiffResult.Compare(current, previous);
            Console.WriteLine($"v{version}  上次快照：{(previous is null ? "无" : "v" + previous.Version)}");
            Console.WriteLine(PackingService.DiffToText(diff));
            return;
        }

        if (args.Length >= 1 && args[0] == "--pack")
        {
            Console.OutputEncoding = Encoding.UTF8;
            string notes = args.Length >= 2 ? args[1] : string.Empty;
            var svc = new PackingService();
            var outcome = svc.PackAsync(notes, line => Console.WriteLine(line), CancellationToken.None)
                .GetAwaiter().GetResult();
            Console.WriteLine($"完成 v{outcome.Version}：{outcome.ZipPath}");
            return;
        }

        try
        {
            Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new PackerForm());
        }
        catch (Exception ex)
        {
            // 崩溃信息落到 exe 旁边，方便下次排查
            File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "packer-crash.txt"), ex.ToString());
            throw;
        }
    }
}
