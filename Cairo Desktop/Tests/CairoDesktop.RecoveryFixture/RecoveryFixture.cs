using System;
using System.ComponentModel.Composition;
using System.IO;
using System.Windows.Threading;
using CairoDesktop.Application.Interfaces;

namespace CairoDesktop.RecoveryFixture
{
    [Export(typeof(IDependencyRegistrant))]
    public sealed class Registration : IDependencyRegistrant
    {
        public void Register(IDependencyRegistrar registrar) => registrar.AddSingleton<IShellExtension, FaultExtension>();
    }
    public sealed class FaultExtension : IShellExtension
    {
        private readonly ICairoApplication _app;
        private DispatcherTimer _timer;
        public FaultExtension(ICairoApplication app) { _app = app; }
        public void Start()
        {
            string directory = AppContext.BaseDirectory;
            string mode = File.ReadAllText(Path.Combine(directory, "recovery-fixture-mode.txt")).Trim();
            File.AppendAllText(Path.Combine(directory, "fixture-starts.txt"), Environment.ProcessId + " " + mode + Environment.NewLine);
            if (mode == "extension") throw new InvalidOperationException("Hosted fixture extension initialization failure");
            if (mode == "theme") return;
            _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            _timer.Tick += (_, _) => {
                _timer.Stop();
                if (mode == "normal") { _app.ExitCairo(); return; }
                if (mode == "render") throw new InvalidOperationException("UCEERR_RENDERTHREADFAILURE: hosted controlled dispatcher failure");
                if (mode == "launch")
                {
                    string executable = Path.Combine(directory, "CairoDesktop.exe");
                    string held = executable + ".held";
                    File.Move(executable, held);
                    try { _app.RestartCairo(); }
                    finally { File.Move(held, executable); }
                }
            };
            _timer.Start();
        }
        public void Stop() => _timer?.Stop();
    }
}
