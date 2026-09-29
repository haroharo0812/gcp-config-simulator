using GcpConfigSim.App.Forms;
using GcpConfigSim.Core;

namespace GcpConfigSim.App;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        ApplicationConfiguration.Initialize();
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => ShowFatal(e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => ShowFatal(e.ExceptionObject as Exception);

        AppConfig config;
        try
        {
            config = AppConfig.Load();
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "設定の読み込みに失敗しました",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        var services = new SimulatorServices(config.ConnectionString, config.ResolveWorkRoot());

        if (!services.Factory.TryConnect(out var message))
        {
            var text = $"""
                SQL Server に接続できませんでした。

                {message}

                接続文字列:
                {config.ConnectionString}

                db\deploy.ps1 を実行してデータベースを作成し、
                appsettings.json の ConnectionString を確認してください。
                """;
            MessageBox.Show(text, "データベース接続エラー", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        Application.Run(new MainForm(services, config));
    }

    private static void ShowFatal(Exception? ex)
    {
        if (ex is null) return;
        MessageBox.Show(
            $"想定外のエラーが発生しました。{Environment.NewLine}{Environment.NewLine}{ex.GetType().Name}: {ex.Message}",
            "エラー", MessageBoxButtons.OK, MessageBoxIcon.Error);
    }
}
