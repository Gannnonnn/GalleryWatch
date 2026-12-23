namespace GalleryWatch;

public partial class App : Application
{
    Window main;
    public App()
    {
        InitializeComponent();
    }
    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        var a = Environment.GetCommandLineArgs().Skip(1).ToArray();
#if !GUI_QA
        // Only the local build tree has this marker. Standalone copies use their own directory.
        if (File.Exists(Path.Combine(AppContext.BaseDirectory, ".local-publish")))
        {
            var directory = Path.Combine(AppContext.BaseDirectory, "publish");
            var cli = a.FirstOrDefault() is "--pending-gids" or "--missing-gids";
            var launch = new ProcessStartInfo(Path.Combine(directory, "GalleryWatch.exe"))
            {
                WorkingDirectory = directory, UseShellExecute = false, RedirectStandardOutput = cli
            };
            foreach (var arg in a) launch.ArgumentList.Add(arg);
            try
            {
                using var live = Process.Start(launch);
                if (cli)
                {
                    live.StandardOutput.BaseStream.CopyTo(Console.OpenStandardOutput());
                    live.WaitForExit();
                    Environment.ExitCode = live.ExitCode;
                }
                Exit();
                return;
            }
            catch (Exception ex)
            {
                if (cli) { Environment.ExitCode=1; Exit(); return; }
                main = new Window { Title = "Gallery Watch", Content = new TextBlock
                {
                    Text = "无法打开日常使用版本，请检查 publish 目录。\n" + ex.Message,
                    Margin = new Thickness(24), TextWrapping = TextWrapping.Wrap
                }};
                main.Activate();
                return;
            }
        }
#endif
        string error = null;
        try
        {
            if (File.Exists(preferences))
                config = LoadOptions(preferences);
        }
        catch (Exception ex) { error = ex.Message; }
        if (a.FirstOrDefault() is "--pending-gids" or "--missing-gids")
        {
            try
            {
                if (error != null)
                    throw new InvalidDataException(error);
                var all = Evaluate(Read(), (D)LoadCache()["meta"]);
                var jobs = a[0] == "--missing-gids" ? MissingDownloads(all) : all;
                using var writer = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false));
                writer.Write(JS().Serialize(jobs.Where(x => x.status == "有更新").Select(x => x.next).Distinct().ToArray()));
            }
            catch { Environment.ExitCode = 1; }
            Exit();
            return;
        }
        main = new MainWindow(a, error);
        main.Activate();
    }
}