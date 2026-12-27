using System.Windows;
namespace Lingua.Studio;
public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (!e.Args.Contains("--smoke-test",StringComparer.Ordinal)) { MainWindow = new MainWindow(); MainWindow.Show(); return; }
        // Validate the real WPF view and templates without requiring an interactive desktop.
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        try
        {
            var view = new MainWindow();
            view.ApplyTemplate();
            view.Measure(new Size(1360,830));
            view.Arrange(new Rect(0,0,1360,830));
            view.UpdateLayout();
            foreach(var engine in Enum.GetValues<Lingua.Core.EngineProfile>()){view.SelectProfile(engine);view.Measure(new Size(1360,830));view.Arrange(new Rect(0,0,1360,830));view.UpdateLayout();}
            view.Close();
            Shutdown(0);
        }
        catch(Exception ex)
        {
            System.IO.File.WriteAllText(System.IO.Path.Combine(AppContext.BaseDirectory,"smoke-error.txt"),ex.ToString());
            Shutdown(1);
        }
    }
}
