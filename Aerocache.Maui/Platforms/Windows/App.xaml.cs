using Microsoft.UI.Xaml;
using System;
using System.IO;

namespace Aerocache.Maui.WinUI;

public partial class App : MauiWinUIApplication
{
    public App()
    {
        this.InitializeComponent();
        this.UnhandledException += (sender, e) =>
        {
            try
            {
                var logPath = Path.Combine(Path.GetTempPath(), "aerocache-maui-error.log");
                File.AppendAllText(logPath, $"[{DateTime.Now:O}] WinUI Unhandled: {e.Message}\n{e.Exception}\n\n");
            }
            catch { }
        };
    }

    protected override MauiApp CreateMauiApp() => MauiProgram.CreateMauiApp();
}
