namespace Stupidit.Console;

static class Program
{
    [STAThread]
    static void Main()
    {
        ApplicationConfiguration.Initialize();
        Application.Run(new AppLoop());
    }
}

sealed class AppLoop : ApplicationContext
{
    bool _opening;

    public AppLoop()
    {
        Application.Idle += Start;
    }

    void Start(object? sender, EventArgs e)
    {
        Application.Idle -= Start;
        Open();
    }

    async void Open()
    {
        if (_opening) return;
        _opening = true;
        try
        {
            var api = new DeskApi(DeskSettings.Load());
            var restored = false;
            try
            {
                restored = await api.Restore();
            }
            catch (DeskException)
            {
                restored = false;
            }
            if (!restored)
            {
                using var login = new LoginForm(api);
                if (login.ShowDialog() != DialogResult.OK)
                {
                    ExitThread();
                    return;
                }
            }
            var main = new MainForm(api);
            main.FormClosed += (_, _) =>
            {
                _opening = false;
                if (main.SwitchUser) Open();
                else ExitThread();
            };
            main.Show();
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "信息系统", MessageBoxButtons.OK, MessageBoxIcon.Error);
            ExitThread();
        }
        finally
        {
            _opening = false;
        }
    }
}
