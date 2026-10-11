using System.Runtime.InteropServices;
using System.Text;

namespace Stupidit.Agent;

internal static class Program
{
    const int AttachParentProcess = -1;

    [STAThread]
    static int Main(string[] args)
    {
        if (args.Any(arg => arg == "--print"))
            return PrintMachine();
        if (args.Any(arg => arg == "--report"))
            return ReportOnce();
        if (args.Any(arg => arg == "--service"))
            return DesktopServiceHost.RunService();
        if (args.Any(arg => arg == "--desktop-broker"))
            return DesktopBroker.Run();
        if (args.Any(arg => arg == "--install-desktop-service"))
            return DesktopServiceHost.InstallAndStart();

        ApplicationConfiguration.Initialize();
        Application.SetDefaultFont(new Font("Microsoft YaHei UI", 9F));
        using var mutex = new Mutex(false, @"Local\Stupidit.Agent");
        try
        {
            if (!mutex.WaitOne(0))
            {
                MessageBox.Show("客户端已在运行，请查看右下角托盘图标。", "信息系统", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return 0;
            }
        }
        catch (AbandonedMutexException)
        {
            // 上一次进程没有释放互斥量，当前实例继续接管。
        }
        try
        {
            Application.Run(new TrayApplication());
            return 0;
        }
        finally
        {
            mutex.ReleaseMutex();
        }
    }

    static void AttachOutput()
    {
        try
        {
            AttachConsole(AttachParentProcess);
            Console.SetOut(new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true });
            Console.SetError(new StreamWriter(Console.OpenStandardError()) { AutoFlush = true });
            Console.OutputEncoding = Encoding.UTF8;
        }
        catch (IOException)
        {
            // 父进程没有控制台时仍继续，结果可以写到文件。
        }
    }

    static int PrintMachine()
    {
        AttachOutput();
        try
        {
            var info = MachineInfo.Read();
            WriteResult(System.Text.Json.JsonSerializer.Serialize(info.ToPayload()));
            return 0;
        }
        catch (Exception ex)
        {
            WriteResult(ex.Message);
            return 1;
        }
    }

    static int ReportOnce()
    {
        AttachOutput();
        try
        {
            var config = AgentConfig.Load();
            var result = AgentClient.ReportAsync(config).GetAwaiter().GetResult();
            WriteResult(result.Message);
            return result.Ok ? 0 : 1;
        }
        catch (Exception ex)
        {
            WriteResult(ex.Message);
            return 1;
        }
    }

    static void WriteResult(string text)
    {
        try
        {
            Console.WriteLine(text);
        }
        catch (IOException)
        {
            // 从资源管理器启动时没有控制台。
        }
        var path = Environment.GetEnvironmentVariable("STUPIDIT_AGENT_OUTPUT");
        if (!string.IsNullOrWhiteSpace(path))
            File.WriteAllText(path, text);
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool AttachConsole(int processId);
}
