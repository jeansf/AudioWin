using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using AudioWin.Interop;

namespace AudioWin
{
    /// <summary>Painel que abre ao clicar no ícone da bandeja.</summary>
    public partial class FlyoutWindow : Window
    {
        readonly App _app;
        readonly AudioManager _audio;
        readonly Dictionary<EDataFlow, string?> _selected = new() { [EDataFlow.Render] = null, [EDataFlow.Capture] = null };
        ObservableCollection<DeviceRow> _rows = new();
        EndpointVolume? _volume;
        string? _volumeDeviceId;
        bool _updatingVolume;
        bool _hiding;

        // arrastar para reordenar
        DeviceRow? _pressRow;
        Point _pressPoint;
        DeviceRow? _dragRow;
        bool _pendingRefresh;

        /// <summary>Quando foi escondida (para o clique no ícone da bandeja não reabrir na hora).</summary>
        public DateTime HiddenAt { get; private set; } = DateTime.MinValue;

        internal FlyoutWindow(App app, AudioManager audio)
        {
            _app = app;
            _audio = audio;
            InitializeComponent();
            List.ItemsSource = _rows;
            SourceInitialized += (_, _) => Native.MakeToolWindow(new WindowInteropHelper(this).Handle, noActivate: false);
            Deactivated += (_, _) => HideAnimated();
            PreviewKeyDown += (_, e) =>
            {
                if (e.Key == Key.Escape) HideAnimated();
            };
            // a altura muda quando entra/sai dispositivo: mantém a janela presa à barra de tarefas
            SizeChanged += (_, _) =>
            {
                if (IsVisible) PlaceNearTray();
            };
            _audio.Changed += () =>
            {
                if (IsVisible) Refresh();
            };
        }

        EDataFlow Flow => TabIn.IsChecked == true ? EDataFlow.Capture : EDataFlow.Render;

        // ---------------------------------------------------------------- abrir / fechar

        public void ShowAnimated()
        {
            _hiding = false;
            // ao abrir, o volume mostra o padrão atual do Windows
            _selected[EDataFlow.Render] = null;
            _selected[EDataFlow.Capture] = null;
            Refresh();
            Opacity = 0;
            Show();
            UpdateLayout();
            PlaceNearTray();
            Activate();
            Native.ForceForeground(new WindowInteropHelper(this).Handle);

            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(160)));
            Slide.BeginAnimation(TranslateTransform.YProperty,
                new DoubleAnimation(TaskbarAtTop() ? -18 : 18, 0, TimeSpan.FromMilliseconds(260)) { EasingFunction = ease });
        }

        /// <summary>Modo --captura: mostra sem animação e sem fechar ao perder o foco.</summary>
        internal void ShowForCapture(bool input)
        {
            _hiding = true; // impede o Deactivated de esconder
            if (input) TabIn.IsChecked = true;
            Refresh();
            Show();
            UpdateLayout();
            PlaceNearTray();
        }

        internal void SaveImage(string file)
        {
            UpdateLayout();
            double dpi = VisualTreeHelper.GetDpi(this).PixelsPerInchX;
            double scale = dpi / 96.0;
            var bmp = new RenderTargetBitmap((int)Math.Ceiling(ActualWidth * scale), (int)Math.Ceiling(ActualHeight * scale), dpi, dpi, PixelFormats.Pbgra32);
            bmp.Render(this);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(bmp));
            using var fs = System.IO.File.Create(file);
            enc.Save(fs);
        }

        public void HideAnimated()
        {
            if (!IsVisible || _hiding) return;
            if (_dragRow != null) EndDrag();
            _hiding = true;
            HiddenAt = DateTime.Now;
            var anim = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(110));
            anim.Completed += (_, _) =>
            {
                if (!_hiding) return;
                Hide();
                _hiding = false;
                CloseVolume();
                BeginAnimation(OpacityProperty, null);
            };
            BeginAnimation(OpacityProperty, anim);
        }

        static bool TaskbarAtTop() => SystemParameters.WorkArea.Top > 0;

        void PlaceNearTray()
        {
            var wa = SystemParameters.WorkArea;
            double screenW = SystemParameters.PrimaryScreenWidth;
            bool atLeft = wa.Left > 0 && wa.Right >= screenW;
            Left = atLeft ? wa.Left : wa.Right - ActualWidth;
            double bottom = wa.Bottom;
            if (!TaskbarAtTop())
            {
                // DockWin no canto de baixo (sempre por cima): sobe o painel para ficar acima dele.
                // A margem transparente do painel pode ficar sobre a margem (sombra) da ilha do DockWin.
                double s = VisualTreeHelper.GetDpi(this).DpiScaleX;
                int? dockTop = Native.DockTopAt((int)(Left * s), (int)((Left + ActualWidth) * s), (int)Math.Round(wa.Bottom * s));
                if (dockTop != null) bottom = Math.Min(bottom, dockTop.Value / s + Root.Margin.Bottom);
            }
            Top = TaskbarAtTop() ? wa.Top : bottom - ActualHeight;
            if (Top < wa.Top) Top = wa.Top;
        }

        // ---------------------------------------------------------------- conteúdo

        void Refresh()
        {
            if (_dragRow != null)
            {
                _pendingRefresh = true; // não mexe na lista no meio do arrasto
                return;
            }
            _pendingRefresh = false;
            var flow = Flow;
            bool capture = flow == EDataFlow.Capture;

            // a lista nunca empurra a janela para fora da tela
            ListScroll.MaxHeight = Math.Max(150, Math.Min(330, SystemParameters.WorkArea.Height - 440));

            // dispositivo do controle de volume: o escolhido (se conectado) ou o padrão do Windows
            string? defId = _audio.GetDefaultId(flow, ERole.Console);
            var rows = _audio.GetRows(flow);
            string? sel = _selected[flow];
            if (sel == null || !rows.Any(r => r.Id == sel && r.IsActive)) sel = defId;
            foreach (var r in rows) r.IsSelected = r.Id == sel;

            _rows = new ObservableCollection<DeviceRow>(rows);
            List.ItemsSource = _rows;
            EmptyPanel.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            ListScroll.Visibility = rows.Count == 0 ? Visibility.Collapsed : Visibility.Visible;

            AutoSwitch.IsChecked = _audio.GetAuto(flow);
            AutoTitle.Text = capture ? "Troca automática da entrada" : "Troca automática da saída";
            LegendDefGlyph.Text = capture ? Glyphs.Microphone : Glyphs.Volume;

            var selRow = rows.FirstOrDefault(r => r.Id == sel);
            CurrentName.Text = selRow?.Title ?? (sel == null ? "Nenhum dispositivo" : _audio.GetDevice(sel)?.Name ?? "");
            OpenVolumeFor(sel);
        }

        void OpenVolumeFor(string? id)
        {
            if (id != _volumeDeviceId || _volume == null)
            {
                CloseVolume();
                if (id != null)
                {
                    _volume = _audio.OpenVolume(id);
                    _volumeDeviceId = id;
                    if (_volume != null) _volume.Changed += UpdateVolume;
                }
            }
            UpdateVolume();
        }

        void UpdateVolume()
        {
            bool capture = Flow == EDataFlow.Capture;
            _updatingVolume = true;
            try
            {
                if (_volume == null)
                {
                    Volume.IsEnabled = MuteBtn.IsEnabled = false;
                    Volume.Value = 0;
                    VolumeText.Text = "";
                    MuteBtn.Content = capture ? Glyphs.Microphone : Glyphs.Volume;
                    return;
                }
                Volume.IsEnabled = MuteBtn.IsEnabled = true;
                int level = (int)Math.Round(_volume.Level * 100);
                bool muted = _volume.Muted;
                Volume.Value = level;
                VolumeText.Text = muted ? "mudo" : level + "%";
                MuteBtn.Content = muted ? (capture ? Glyphs.MicOff : Glyphs.Mute) : (capture ? Glyphs.Microphone : Glyphs.Volume);
                MuteBtn.ToolTip = muted ? "Ativar som" : "Silenciar";
                MuteBtn.Foreground = muted ? new SolidColorBrush(Color.FromRgb(0xFF, 0x6B, 0x6B)) : (Brush)new SolidColorBrush(Color.FromRgb(0xD2, 0xD2, 0xD7));
            }
            catch (Exception ex) { Log.Error(ex); }
            finally { _updatingVolume = false; }
        }

        void CloseVolume()
        {
            if (_volume != null)
            {
                _volume.Changed -= UpdateVolume;
                _volume.Dispose();
            }
            _volume = null;
            _volumeDeviceId = null;
        }

        void Select(DeviceRow row)
        {
            if (!row.IsActive) return;
            _selected[Flow] = row.Id;
            foreach (var r in _rows) r.IsSelected = r == row;
            CurrentName.Text = row.Title;
            OpenVolumeFor(row.Id);
        }

        // ---------------------------------------------------------------- clique e arrastar na lista

        void List_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            _pressRow = null;
            var source = e.OriginalSource as DependencyObject;
            if (IsInsideButton(source)) return; // botões tratam o próprio clique
            var row = RowFrom(source);
            // dois cliques: vira o padrão do Windows (áudio) e o de comunicação (voz) de uma vez
            if (e.ClickCount == 2)
            {
                if (row != null && row.IsActive) _audio.MakeDefault(row.Id, true, true);
                e.Handled = true;
                return;
            }
            _pressRow = row;
            _pressPoint = e.GetPosition(List);
        }

        void List_PreviewMouseMove(object sender, MouseEventArgs e)
        {
            if (_dragRow == null)
            {
                if (_pressRow == null || e.LeftButton != MouseButtonState.Pressed) return;
                if (Math.Abs(e.GetPosition(List).Y - _pressPoint.Y) < SystemParameters.MinimumVerticalDragDistance + 2) return;
                if (_rows.Count < 2) return;
                _dragRow = _pressRow;
                _dragRow.IsDragging = true;
                List.CaptureMouse();
            }

            double y = e.GetPosition(List).Y;
            int cur = _rows.IndexOf(_dragRow);
            int target = cur;
            for (int i = 0; i < cur; i++) // subindo: o primeiro acima cuja metade o mouse passou
            {
                if (List.ItemContainerGenerator.ContainerFromIndex(i) is not FrameworkElement c) continue;
                double mid = c.TranslatePoint(new Point(0, 0), List).Y + c.ActualHeight / 2;
                if (y < mid) { target = i; break; }
            }
            if (target == cur) // descendo: o último abaixo cuja metade o mouse passou
            {
                for (int i = cur + 1; i < _rows.Count; i++)
                {
                    if (List.ItemContainerGenerator.ContainerFromIndex(i) is not FrameworkElement c) continue;
                    double mid = c.TranslatePoint(new Point(0, 0), List).Y + c.ActualHeight / 2;
                    if (y > mid) target = i;
                }
            }
            if (target != cur)
            {
                _rows.Move(cur, target);
                AudioManager.NumberRows(_rows);
            }

            // rolagem automática perto das bordas
            double sy = e.GetPosition(ListScroll).Y;
            if (sy < 18) ListScroll.LineUp();
            else if (sy > ListScroll.ActualHeight - 18) ListScroll.LineDown();
        }

        void List_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (_dragRow != null)
            {
                EndDrag();
                e.Handled = true;
                return;
            }
            var pressed = _pressRow;
            _pressRow = null;
            if (pressed == null || IsInsideButton(e.OriginalSource as DependencyObject)) return;
            if (RowFrom(e.OriginalSource as DependencyObject) == pressed) Select(pressed);
        }

        void List_LostMouseCapture(object sender, MouseEventArgs e)
        {
            if (_dragRow != null) EndDrag();
        }

        void EndDrag()
        {
            var row = _dragRow;
            _dragRow = null;
            _pressRow = null;
            if (row == null) return;
            row.IsDragging = false;
            if (Mouse.Captured == List) List.ReleaseMouseCapture();
            _audio.SetOrder(Flow, _rows.Select(r => r.Id).ToList()); // grava e atualiza
            if (_pendingRefresh) Refresh();
        }

        static DeviceRow? RowFrom(DependencyObject? d)
        {
            while (d != null && d is not ItemsControl)
            {
                if (d is FrameworkElement { DataContext: DeviceRow row }) return row;
                d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
            }
            return null;
        }

        static bool IsInsideButton(DependencyObject? d)
        {
            while (d != null && d is not Window)
            {
                if (d is ButtonBase) return true;
                d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
            }
            return false;
        }

        // ---------------------------------------------------------------- eventos da interface

        void Tab_Checked(object sender, RoutedEventArgs e)
        {
            if (IsLoaded) Refresh();
        }

        void Volume_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (_updatingVolume || _volume == null) return;
            try
            {
                _volume.Level = (float)(e.NewValue / 100.0);
                if (_volume.Muted && e.NewValue > 0) _volume.Muted = false;
            }
            catch (Exception ex) { Log.Error(ex); }
            UpdateVolume();
        }

        void Mute_Click(object sender, RoutedEventArgs e)
        {
            if (_volume == null) return;
            try { _volume.Muted = !_volume.Muted; } catch (Exception ex) { Log.Error(ex); }
            UpdateVolume();
        }

        void Auto_Click(object sender, RoutedEventArgs e) => _audio.SetAuto(Flow, AutoSwitch.IsChecked == true);

        void DefBtn_Click(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement { Tag: string id }) _audio.MakeDefault(id, true, false);
        }

        void CommBtn_Click(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement { Tag: string id }) _audio.MakeDefault(id, false, true);
        }

        void Manage_Click(object sender, RoutedEventArgs e)
        {
            var flow = Flow;
            HideAnimated();
            _app.OpenManage(flow);
        }

        void More_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button { Tag: string id } btn) return;
            var row = _rows.FirstOrDefault(r => r.Id == id);
            if (row == null) return;
            var flow = Flow;

            var menu = new ContextMenu();
            menu.Items.Add(Item("Mover para o topo", "", () => _audio.MoveToTop(flow, id), _rows.IndexOf(row) > 0));
            var auto = Item("Participa da troca automática", "", () => _audio.SetIgnored(flow, id, !row.IsIgnored), true);
            auto.IsChecked = !row.IsIgnored;
            menu.Items.Add(auto);
            menu.Items.Add(new Separator());
            menu.Items.Add(Item("Remover da lista", "", () => _audio.SetManaged(flow, id, false), true));

            OpenMenu(menu, btn);
        }

        void Options_Click(object sender, RoutedEventArgs e)
        {
            var s = _audio.Settings;
            var flow = Flow;
            var menu = new ContextMenu();

            var voice = Item("Troca automática também muda a voz", "", () =>
            {
                s.AlsoCommunications = !s.AlsoCommunications;
                _audio.SaveSettings();
            }, true);
            voice.IsChecked = s.AlsoCommunications;
            voice.ToolTip = "Desligado: a troca automática só mexe no padrão (escutar) e a comunicação (voz) fica onde você deixou.";
            menu.Items.Add(voice);

            var toast = Item("Avisar quando trocar sozinho", "", () =>
            {
                s.ShowToast = !s.ShowToast;
                _audio.SaveSettings();
            }, true);
            toast.IsChecked = s.ShowToast;
            menu.Items.Add(toast);

            var startup = Item("Iniciar com o Windows", "", () => AutoStart.Set(!AutoStart.IsEnabled()), true);
            startup.IsChecked = AutoStart.IsEnabled();
            menu.Items.Add(startup);

            var update = Item("Atualizar automaticamente", "", () => _app.ToggleAutoUpdate(), true);
            update.IsChecked = s.AutoUpdate;
            update.ToolTip = "Ao abrir e a cada 6 horas, procura uma versão nova no GitHub e instala sozinho. Versão atual: "
                + Updater.CurrentText + (Updater.IsInstalledCopy ? "." : " (cópia de desenvolvimento: não se atualiza).");
            menu.Items.Add(update);
            menu.Items.Add(Item("Procurar atualizações", "", () =>
            {
                HideAnimated();
                _app.CheckForUpdates();
            }, true));

            menu.Items.Add(new Separator());
            menu.Items.Add(Item("Gerenciar dispositivos…", "", () =>
            {
                HideAnimated();
                _app.OpenManage(flow);
            }, true));
            menu.Items.Add(Item("Configurações de som do Windows", "", () =>
            {
                HideAnimated();
                Native.OpenUri("ms-settings:sound");
            }, true));
            menu.Items.Add(Item("Painel de som clássico", "", () =>
            {
                HideAnimated();
                Native.Run("control.exe", "mmsys.cpl");
            }, true));
            menu.Items.Add(new Separator());
            menu.Items.Add(Item("Sair do AudioWin", "", () => _app.Quit(), true));

            OpenMenu(menu, (Button)sender);
        }

        // ---------------------------------------------------------------- utilidades

        static MenuItem Item(string header, string glyph, Action action, bool enabled)
        {
            var item = new MenuItem { Header = header, IsEnabled = enabled };
            if (glyph.Length > 0)
            {
                item.Icon = new TextBlock
                {
                    Text = glyph,
                    FontFamily = (FontFamily)Application.Current.FindResource("IconFont"),
                    FontSize = 13,
                    Foreground = new SolidColorBrush(Color.FromRgb(0xC8, 0xC8, 0xCE)),
                    VerticalAlignment = VerticalAlignment.Center
                };
            }
            item.Click += (_, _) =>
            {
                try { action(); } catch (Exception ex) { Log.Error(ex); }
            };
            return item;
        }

        /// <summary>Abre o menu logo abaixo do botão, alinhado pela direita.</summary>
        static void OpenMenu(ContextMenu menu, FrameworkElement anchor)
        {
            menu.PlacementTarget = anchor;
            menu.Placement = PlacementMode.Bottom;
            menu.VerticalOffset = 4;
            menu.Opened += (_, _) => menu.HorizontalOffset = anchor.ActualWidth - menu.ActualWidth + 10; // 10 = margem da sombra
            menu.IsOpen = true;
        }
    }
}
