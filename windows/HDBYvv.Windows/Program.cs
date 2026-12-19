using System.Diagnostics;
using HDBYvv.Windows.Server;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace HDBYvv.Windows;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        bool headless = args.Any(a => a.Equals("--headless", StringComparison.OrdinalIgnoreCase));
        int port = 0;
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (args[i].Equals("--port", StringComparison.OrdinalIgnoreCase) && int.TryParse(args[i + 1], out var p))
                port = p;
        }

        using var server = new LocalWebServer(port);
        server.Start();

        if (headless)
        {
            Console.WriteLine($"HDBYvv-Windows headless listening on {server.BaseUrl}");
            using var wait = new ManualResetEventSlim(false);
            Console.CancelKeyPress += (_, e) => { e.Cancel = true; wait.Set(); };
            wait.Wait();
            return;
        }

        ApplicationConfiguration.Initialize();
        var form = new MainForm(server.BaseUrl);
        Application.Run(form);
    }
}

internal sealed class MainForm : Form
{
    private readonly WebView2 _webView = new() { Dock = DockStyle.Fill };

    public MainForm(string url)
    {
        Text = "HDBYvv Windows · v1.0.4-fix1 (抖音弹幕修复版)";
        Width = 1280;
        Height = 800;
        MinimumSize = new Size(920, 620);
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Color.FromArgb(12, 15, 22);
        Controls.Add(_webView);

        Load += async (_, _) =>
        {
            try
            {
                string userDataDir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "HDBYvv", "WebView2");
                Directory.CreateDirectory(userDataDir);
                var env = await CoreWebView2Environment.CreateAsync(null, userDataDir);
                await _webView.EnsureCoreWebView2Async(env);
                _webView.CoreWebView2.Settings.AreDevToolsEnabled = true;
                _webView.CoreWebView2.Navigate(url);
            }
            catch
            {
                // Fallback to default system browser if WebView2 runtime is not installed
                try
                {
                    Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
                    Controls.Clear();
                    Controls.Add(new Label
                    {
                        Text = $"未检测到 WebView2 运行时，已在默认浏览器打开：\n{url}\n\n请保持本窗口开启以提供本地代理与弹幕服务。",
                        ForeColor = Color.White,
                        Dock = DockStyle.Fill,
                        TextAlign = ContentAlignment.MiddleCenter,
                        Font = new Font("Microsoft YaHei UI", 12)
                    });
                }
                catch { }
            }
        };
    }
}
