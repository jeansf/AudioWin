using System;
using System.Threading;
using System.Windows;
using AudioWin.Interop;

namespace AudioWin
{
    public partial class App : Application
    {
        const string MutexName = "AudioWin.SingleInstance";
        const string ShowEventName = "AudioWin.Abrir";

        Mutex? _mutex;
        bool _ownsMutex;
        EventWaitHandle? _showEvent;
        AudioManager? _audio;
        TrayIcon? _tray;
        FlyoutWindow? _flyout;
        ToastWindow? _toast;
        Updater? _updater;

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            // --captura <arquivo.png>: abre o painel numa pasta de dados temporária, salva a imagem e fecha
            int cap = Array.FindIndex(e.Args, a => a.Equals("--captura", StringComparison.OrdinalIgnoreCase));
            if (cap >= 0 && cap + 1 < e.Args.Length)
            {
                Capture(e.Args[cap + 1], e.Args.Length > cap + 2 ? e.Args[cap + 2] : "");
                return;
            }

            _mutex = new Mutex(true, MutexName, out _ownsMutex);
            if (!_ownsMutex)
            {
                // já está rodando: pede para a outra cópia abrir o painel e sai
                try
                {
                    if (EventWaitHandle.TryOpenExisting(ShowEventName, out var ev)) { ev.Set(); ev.Dispose(); }
                }
                catch { /* ignore */ }
                Shutdown();
                return;
            }

            DispatcherUnhandledException += (_, args) =>
            {
                Log.Error(args.Exception);
                args.Handled = true;
            };

            MigrateFromOldName();
            var settings = Settings.Load(out bool firstRun);
            try
            {
                _audio = new AudioManager(Dispatcher, settings);
            }
            catch (Exception ex)
            {
                Log.Error(ex);
                MessageBox.Show("Não foi possível acessar o áudio do Windows.\n\n" + ex.Message, "AudioWin", MessageBoxButton.OK, MessageBoxImage.Error);
                Shutdown();
                return;
            }

            _audio.AutoSwitched += OnAutoSwitched;
            _tray = new TrayIcon(this, _audio);
            ListenForSecondInstance();

            var audio = _audio;
            _updater = new Updater(() => audio.Settings.AutoUpdate, Notify, Quit);
            _updater.Start();
            if (Updater.TakeUpdatedMarker(out _)) Notify("AudioWin atualizado", "Versão " + Updater.CurrentText + " instalada.");

            if (firstRun)
            {
                AutoStart.Set(true);
                ShowFlyout();
            }
            else if (AutoStart.IsEnabled())
            {
                AutoStart.Set(true); // regrava o caminho: se o exe mudou de pasta, continua iniciando com o Windows
            }
            else if (Array.Exists(e.Args, a => a.Equals("--abrir", StringComparison.OrdinalIgnoreCase)))
            {
                ShowFlyout();
            }
        }

        /// <summary>O app se chamava "Sintonia" no começo: traz a configuração e o início com o Windows.</summary>
        static void MigrateFromOldName()
        {
            try
            {
                string oldCfg = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Sintonia", "config.json");
                string newCfg = System.IO.Path.Combine(Settings.Folder, "config.json");
                if (System.IO.File.Exists(oldCfg) && !System.IO.File.Exists(newCfg)) System.IO.File.Copy(oldCfg, newCfg);
                if (AutoStart.RemoveLegacy("Sintonia")) AutoStart.Set(true);
            }
            catch (Exception ex) { Log.Error(ex); }
        }

        void ListenForSecondInstance()
        {
            _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
            var thread = new Thread(() =>
            {
                try
                {
                    while (_showEvent.WaitOne())
                        Dispatcher.BeginInvoke(ShowFlyout);
                }
                catch { /* fechando */ }
            }) { IsBackground = true, Name = "AudioWin.Abrir" };
            thread.Start();
        }

        FlyoutWindow Flyout => _flyout ??= new FlyoutWindow(this, _audio!);

        public void ShowFlyout()
        {
            if (_audio == null) return;
            if (Flyout.IsVisible && Flyout.Opacity > 0.9) { Flyout.Activate(); return; }
            Flyout.ShowAnimated();
        }

        ManageWindow? _manage;

        internal void OpenManage(EDataFlow flow)
        {
            if (_audio == null) return;
            if (_manage != null)
            {
                _manage.SelectFlow(flow);
                if (_manage.WindowState == WindowState.Minimized) _manage.WindowState = WindowState.Normal;
                _manage.Activate();
                return;
            }
            _manage = new ManageWindow(_audio, flow);
            _manage.Closed += (_, _) => _manage = null;
            _manage.Show();
            _manage.Activate();
        }

        public void ToggleFlyout()
        {
            if (_audio == null) return;
            if (_flyout != null && _flyout.IsVisible)
            {
                _flyout.HideAnimated();
                return;
            }
            // clicar no ícone tira o foco do painel (que se esconde): não reabre no mesmo clique
            if (_flyout != null && (DateTime.Now - _flyout.HiddenAt).TotalMilliseconds < 350) return;
            ShowFlyout();
        }

        ToastWindow Toast
        {
            get
            {
                if (_toast == null)
                {
                    _toast = new ToastWindow();
                    _toast.Clicked += ShowFlyout;
                }
                return _toast;
            }
        }

        /// <summary>Aviso do próprio app no canto da tela (usado pelo atualizador).</summary>
        public void Notify(string title, string body) => Toast.ShowMessage(Glyphs.Update, title, body);

        public void CheckForUpdates() => _ = _updater?.CheckAsync(manual: true);

        /// <summary>Liga/desliga a atualização automática (opção salva no config.json).</summary>
        public void ToggleAutoUpdate()
        {
            if (_audio == null) return;
            _audio.Settings.AutoUpdate = !_audio.Settings.AutoUpdate;
            _audio.SaveSettings();
        }

        void OnAutoSwitched(AudioDevice device, bool general, bool communications)
        {
            if (_flyout != null && _flyout.IsVisible) return; // o painel aberto já mostra a mudança
            bool capture = device.Flow == EDataFlow.Capture;
            string what = general
                ? (capture ? "Agora é a entrada padrão" : "Agora é a saída padrão") + (communications ? " e de voz" : "")
                : "Agora é o dispositivo de voz";
            string title = device.Detail.Length > 0 ? $"{device.Name} · {device.Detail}" : device.Name;
            Toast.ShowMessage(Glyphs.ForDevice(device.FormFactor, device.Flow), title, what);
        }

        /// <summary>
        /// --captura arquivo.png [entrada|gerenciar|gerenciar-entrada]: lê a configuração real (só leitura),
        /// grava numa pasta temporária, mostra a janela, salva a imagem e fecha.
        /// </summary>
        void Capture(string file, string mode)
        {
            try
            {
                var settings = Settings.Load(out _);
                Settings.FolderOverride = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "AudioWin-captura-" + Guid.NewGuid().ToString("N"));
                _audio = new AudioManager(Dispatcher, settings);
                var flow = mode.EndsWith("entrada") ? EDataFlow.Capture : EDataFlow.Render;
                Action save;
                if (mode.StartsWith("gerenciar"))
                {
                    var w = new ManageWindow(_audio, flow);
                    w.Show();
                    save = () => w.SaveImage(file);
                }
                else
                {
                    Flyout.ShowForCapture(flow == EDataFlow.Capture);
                    save = () => Flyout.SaveImage(file);
                }
                Dispatcher.BeginInvoke(() =>
                {
                    try { save(); }
                    catch (Exception ex) { System.IO.File.WriteAllText(file + ".erro.txt", ex.ToString()); }
                    Shutdown();
                }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            }
            catch (Exception ex)
            {
                System.IO.File.WriteAllText(file + ".erro.txt", ex.ToString());
                Shutdown();
            }
        }

        public void Quit()
        {
            _tray?.Dispose();
            _tray = null;
            Shutdown();
        }

        protected override void OnExit(ExitEventArgs e)
        {
            _tray?.Dispose();
            _audio?.Dispose();
            _showEvent?.Dispose();
            if (_ownsMutex)
            {
                try { _mutex?.ReleaseMutex(); } catch { /* ignore */ }
            }
            _mutex?.Dispose();
            base.OnExit(e);
        }
    }
}
