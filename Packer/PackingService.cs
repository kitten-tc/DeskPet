using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using System.Xml.Linq;

namespace Packer;

/// <summary>打包结束后的结果，给界面回填用。</summary>
internal sealed record PackOutcome(string Version, string StageDir, string ZipPath, DiffResult Diff);

/// <summary>
/// 打包主流程：读版本 → dotnet publish 自包含单文件 → 组分享目录 → 生成公告 → 压 zip → 存快照。
/// 这个工具只做打包，不碰桌宠运行时逻辑。
/// </summary>
internal sealed class PackingService
{
    public string ProjectDir { get; }

    public string ProjectFile { get; }

    public string RootDir { get; }

    public string ShareRoot { get; }

    public string SnapshotRoot { get; }

    public string TemplatePath { get; }

    public PackingService()
    {
        ProjectDir = FindProjectDir();
        ProjectFile = Path.Combine(ProjectDir, "DeskPet.csproj");
        RootDir = Path.GetFullPath(Path.Combine(ProjectDir, ".."));
        ShareRoot = Path.Combine(RootDir, "分享");
        SnapshotRoot = Path.Combine(RootDir, "历史", "打包记录");
        TemplatePath = FindTemplate();
    }

    // ─────────────────────────── 路径定位 ───────────────────────────

    private static string FindProjectDir()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (var d = dir; d != null; d = d.Parent)
        {
            var candidate = Path.Combine(d.FullName, "DeskPet", "DeskPet.csproj");
            if (File.Exists(candidate))
            {
                return Path.GetDirectoryName(candidate)!;
            }
        }

        throw new DirectoryNotFoundException("找不到 DeskPet 工程：从打包工具目录向上查找 DeskPet\\DeskPet.csproj");
    }

    private string FindTemplate()
    {
        // 优先输出目录旁边的 Assets（F5 运行时在 bin 下，发布后模板会复制进去）
        var beside = Path.Combine(AppContext.BaseDirectory, "Assets", "使用说明模板.txt");
        if (File.Exists(beside))
        {
            return beside;
        }

        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (var d = dir; d != null; d = d.Parent)
        {
            var candidate = Path.Combine(d.FullName, "Packer", "Assets", "使用说明模板.txt");
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        throw new FileNotFoundException("找不到 使用说明模板.txt（Packer\\Assets\\ 下）");
    }

    // ─────────────────────────── 版本与快照 ───────────────────────────

    public string ReadVersion()
    {
        var doc = XDocument.Load(ProjectFile);
        string? version = doc.Descendants("Version").FirstOrDefault()?.Value?.Trim();
        if (string.IsNullOrWhiteSpace(version))
        {
            throw new Exception("DeskPet.csproj 里没有 <Version>，请先填版本号");
        }

        return version;
    }

    /// <summary>
    /// 找上一份快照：按版本号从大到小排，排除本次版本。
    /// 没有历史快照就返回 null（本次记为首次打包）。
    /// </summary>
    public SourceSnapshot? LoadPrevious(string currentVersion)
    {
        if (!Directory.Exists(SnapshotRoot))
        {
            return null;
        }

        Version.TryParse(currentVersion, out var current);
        SourceSnapshot? best = null;
        Version? bestVersion = null;

        foreach (var dir in Directory.GetDirectories(SnapshotRoot))
        {
            string name = Path.GetFileName(dir);
            if (!Version.TryParse(name, out var v))
            {
                continue;
            }

            if (current is not null && v == current)
            {
                continue;
            }

            var snap = SourceSnapshot.Load(Path.Combine(dir, "manifest.json"));
            if (snap is null)
            {
                continue;
            }

            if (bestVersion is null || v > bestVersion)
            {
                best = snap;
                bestVersion = v;
            }
        }

        return best;
    }

    // ─────────────────────────── 打包流程 ───────────────────────────

    public async Task<PackOutcome> PackAsync(string handNotes, Action<string> log, CancellationToken ct)
    {
        string version = ReadVersion();
        var current = SourceSnapshot.Build(ProjectDir, version);
        var previous = LoadPrevious(version);
        var diff = DiffResult.Compare(current, previous);

        string stage = Path.Combine(ShareRoot, $"桌宠_{version}");
        string zipPath = Path.Combine(RootDir, $"桌宠_分享版_v{version}.zip");

        // 旧分享目录清掉重组，避免上一版残留文件混进包里
        if (Directory.Exists(stage))
        {
            Directory.Delete(stage, true);
        }

        Directory.CreateDirectory(stage);

        log($"==> 发布 DeskPet v{version}（自包含单文件）…");
        await PublishAsync(stage, log, ct);

        log("==> 写入使用说明…");
        WriteReadme(version, stage);

        log("==> 生成更新公告…");
        WriteAnnouncement(version, previous, diff, handNotes, stage);

        log("==> 压缩 zip…");
        if (File.Exists(zipPath))
        {
            File.Delete(zipPath);
        }

        ZipFile.CreateFromDirectory(stage, zipPath, CompressionLevel.Optimal, includeBaseDirectory: true);

        log("==> 保存本次源码快照…");
        SaveSnapshot(current, version);

        long sizeMb = new FileInfo(zipPath).Length / 1024L / 1024L;
        log($"==> 完成：{zipPath}（{sizeMb} MB）");

        return new PackOutcome(version, stage, zipPath, diff);
    }

    private async Task PublishAsync(string outputDir, Action<string> log, CancellationToken ct)
    {
        var args = new[]
        {
            "publish", Quote(ProjectFile),
            "-c", "Release",
            "-r", "win-x64",
            "--self-contained", "true",
            "-p:PublishSingleFile=true",
            "-p:IncludeNativeLibrariesForSelfExtract=true",
            "-p:EnableCompressionInSingleFile=true",
            "-p:NuGetAudit=false",
            "-o", Quote(outputDir)
        };

        var psi = new ProcessStartInfo("dotnet", string.Join(' ', args))
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8
        };

        // 给子进程一个工程目录下的独立临时目录，避免系统 Temp 在受限启动环境下拒绝建目录
        var msbuildTemp = Path.Combine(RootDir, "历史", ".msbuild-temp");
        Directory.CreateDirectory(msbuildTemp);
        psi.EnvironmentVariables["TEMP"] = msbuildTemp;
        psi.EnvironmentVariables["TMP"] = msbuildTemp;

        using var proc = new Process { StartInfo = psi };
        proc.OutputDataReceived += (_, e) => { if (e.Data is not null) log(e.Data); };
        proc.ErrorDataReceived += (_, e) => { if (e.Data is not null) log(e.Data); };

        proc.Start();
        proc.BeginOutputReadLine();
        proc.BeginErrorReadLine();

        await proc.WaitForExitAsync(ct);

        if (proc.ExitCode != 0)
        {
            throw new Exception($"dotnet publish 失败，退出码 {proc.ExitCode}");
        }

        if (!File.Exists(Path.Combine(outputDir, "DeskPet.exe")))
        {
            throw new Exception("发布目录里没有 DeskPet.exe");
        }
    }

    // ─────────────────────────── 公告 / 说明 ───────────────────────────

    private void WriteReadme(string version, string stage)
    {
        string template = File.ReadAllText(TemplatePath, Encoding.UTF8);
        string text = template.Replace("{VERSION}", version);
        File.WriteAllText(Path.Combine(stage, "使用说明.txt"), text, new UTF8Encoding(true));
    }

    private void WriteAnnouncement(string version, SourceSnapshot? previous, DiffResult diff, string handNotes, string stage)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"桌宠 v{version} 更新公告");
        sb.AppendLine("========================================");
        sb.AppendLine();
        sb.AppendLine($"打包时间：{DateTime.Now:yyyy-MM-dd HH:mm}");
        sb.AppendLine(previous is null
            ? "对比基准：首次打包，没有历史快照"
            : $"对比基准：v{previous.Version}（{previous.CreatedAt}）");
        sb.AppendLine();

        sb.AppendLine("【本次更新】");
        string notes = (handNotes ?? string.Empty).Trim();
        sb.AppendLine(string.IsNullOrWhiteSpace(notes)
            ? "（本次没有填写文字说明，改动见下方文件清单）"
            : notes);
        sb.AppendLine();

        sb.AppendLine("【文件改动清单】（自动对比上一版快照）");
        if (!diff.HasPrevious)
        {
            sb.AppendLine("（首次记录，下面是当前纳入跟踪的全部文件）");
        }

        AppendSection(sb, "新增", diff.Added);
        AppendSection(sb, "改动", diff.Changed);
        AppendSection(sb, "删除", diff.Removed);

        sb.AppendLine();
        sb.AppendLine("【运行环境】");
        sb.AppendLine("Windows 10 / 11 64 位；自包含单文件，无需安装 .NET 运行时。");

        File.WriteAllText(Path.Combine(stage, "更新公告.txt"), sb.ToString(), new UTF8Encoding(true));
    }

    private static void AppendSection(StringBuilder sb, string title, IReadOnlyList<string> files)
    {
        sb.AppendLine();
        sb.AppendLine($"{title}（{files.Count}）：");
        if (files.Count == 0)
        {
            sb.AppendLine("  · 无");
            return;
        }

        foreach (string file in files)
        {
            sb.AppendLine($"  · {file}");
        }
    }

    /// <summary>给界面只读框用的清单文本，和公告里的自动清单一致。</summary>
    public static string DiffToText(DiffResult diff)
    {
        var sb = new StringBuilder();
        if (!diff.HasPrevious)
        {
            sb.AppendLine("（首次打包，无历史快照；当前跟踪文件共 " + diff.Added.Count + " 个）");
            sb.AppendLine();
        }

        AppendSection(sb, "新增", diff.Added);
        AppendSection(sb, "改动", diff.Changed);
        AppendSection(sb, "删除", diff.Removed);
        return sb.ToString();
    }

    // ─────────────────────────── 快照落盘 ───────────────────────────

    private void SaveSnapshot(SourceSnapshot current, string version)
    {
        string dir = Path.Combine(SnapshotRoot, version);
        current.Save(dir);

        // 源码副本一并留下，方便以后没有清单时也能翻旧版
        string sourceDir = Path.Combine(dir, "source");
        Directory.CreateDirectory(sourceDir);
        foreach (var (rel, _) in current.Files)
        {
            string from = Path.Combine(ProjectDir, rel.Replace('/', Path.DirectorySeparatorChar));
            string to = Path.Combine(sourceDir, rel.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Copy(from, to, true);
        }
    }

    private static string Quote(string path) => "\"" + path + "\"";
}
