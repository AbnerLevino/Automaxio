using System.Windows;

namespace AutomationPlatform.Host.Desktop;

/// <summary>
/// Instância única: abrir o programa de novo pelo atalho não cria uma segunda janela (e um segundo atendimento),
/// só traz de volta a que já existe, mesmo que esteja escondida na área de notificação.
/// </summary>
public partial class App : Application
{
    // "Local\" = por sessão do Windows: dois usuários na mesma máquina não se atrapalham.
    private const string InstanceName = @"Local\Automaxion.Janela";
    private const string ShowSignalName = @"Local\Automaxion.Mostrar";

    private Mutex? _instance;
    private bool _ownsInstance;
    private EventWaitHandle? _showSignal;
    private volatile bool _exiting;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _instance = new Mutex(initiallyOwned: true, InstanceName, out _ownsInstance);
        _showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, ShowSignalName);
        if (!_ownsInstance)
        {
            _showSignal.Set();   // já existe uma janela: só pede para ela aparecer
            Shutdown();
            return;
        }

        var window = new MainWindow();
        MainWindow = window;
        SessionEnding += (_, _) => window.AllowExit();   // desligar o Windows não pode ficar preso na janela escondida
        window.Show();

        var signal = _showSignal;
        new Thread(() =>
        {
            while (signal.WaitOne())
            {
                if (_exiting) return;
                try { Dispatcher.Invoke(window.BringBack); }
                catch (TaskCanceledException) { return; }   // o programa fechou no meio
            }
        }) { IsBackground = true, Name = "Automaxion: segunda abertura" }.Start();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _exiting = true;
        if (_ownsInstance) _instance?.ReleaseMutex();
        _instance?.Dispose();
        _showSignal?.Dispose();
        base.OnExit(e);
    }
}
