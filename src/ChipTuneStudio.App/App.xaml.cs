using System.Windows;
using System.Windows.Threading;
using ChipTuneStudio.App.Mcp;

namespace ChipTuneStudio.App;

public partial class App : Application
{
    public const int DefaultPort = 5880;
    McpHttpHost? _http;
    bool _reportingError;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        // A stray exception in a UI handler must not take the studio (and the unsaved song) down.
        DispatcherUnhandledException += OnUnhandledException;

        var args = e.Args;
        bool stdio = args.Contains("--mcp-stdio");
        int port = DefaultPort;
        int pi = Array.IndexOf(args, "--port");
        if (pi >= 0 && pi + 1 < args.Length && int.TryParse(args[pi + 1], out int p)) port = p;

        string token = McpAuth.LoadOrCreateToken();
        McpServer? server = null;
        _http = new McpHttpHost(port, token, body => server?.Handle(body));
        bool httpOk = _http.TryStart(out string? httpError);

        if (stdio && !httpOk)
        {
            // The port is taken. Only when its owner proves to be a ChipTune Studio of this user (it knows the token)
            // do we act as a windowless stdio -> HTTP bridge to it; any other program on the port gets nothing from us.
            if (McpStdioHost.IsStudioInstance(port, token))
            {
                ShutdownMode = ShutdownMode.OnExplicitShutdown;
                new Thread(() =>
                {
                    McpStdioHost.RunProxy(port, token);
                    Dispatcher.Invoke(Shutdown);
                }) { IsBackground = true }.Start();
                return;
            }
            httpError = $"the port is used by another program that is not a ChipTune Studio of this Windows user ({httpError})";
        }

        // Restore the user's last UI mode (NES Retro or Studio DAW) before creating the main window
        UiTheme.Apply(UiTheme.LoadPreference(), save: false);

        var window = new MainWindow();
        server = new McpServer(new StudioTools(window));
        window.SetMcpStatus(httpOk, port, httpError, stdio, token);
        MainWindow = window;
        window.Show();

        if (stdio)
            new Thread(() => McpStdioHost.Run(server)) { IsBackground = true }.Start();
    }

    void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        e.Handled = true;
        if (_reportingError) return;   // e.g. a failing render/layout handler firing again behind the message box
        _reportingError = true;
        try
        {
            string text = $"Something went wrong ({e.Exception.GetType().Name}):\n\n{e.Exception.Message}\n\n" +
                          "The studio keeps running. Save your song (SAVE AS) before you continue.";
            if (MainWindow is { IsLoaded: true } w) MessageBox.Show(w, text, "ChipTune Studio", MessageBoxButton.OK, MessageBoxImage.Warning);
            else MessageBox.Show(text, "ChipTune Studio", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        catch { /* nothing more we can do */ }
        finally { _reportingError = false; }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _http?.Stop();
        base.OnExit(e);
    }
}
