using System;
using AudioWin.Interop;
using Drawing = System.Drawing;
using WinForms = System.Windows.Forms;

namespace AudioWin
{
    /// <summary>Ícone da bandeja: clique abre o painel; botão direito mostra o menu.</summary>
    internal sealed class TrayIcon : IDisposable
    {
        readonly App _app;
        readonly AudioManager _audio;
        readonly WinForms.NotifyIcon _icon;
        bool _disposed;

        public TrayIcon(App app, AudioManager audio)
        {
            _app = app;
            _audio = audio;

            var menu = new WinForms.ContextMenuStrip
            {
                Renderer = new DarkRenderer(),
                ShowImageMargin = true,
                Font = new Drawing.Font("Segoe UI", 9.5f)
            };

            var autoOut = new WinForms.ToolStripMenuItem("Troca automática da saída");
            autoOut.Click += (_, _) => _audio.SetAuto(EDataFlow.Render, !_audio.GetAuto(EDataFlow.Render));
            var autoIn = new WinForms.ToolStripMenuItem("Troca automática da entrada");
            autoIn.Click += (_, _) => _audio.SetAuto(EDataFlow.Capture, !_audio.GetAuto(EDataFlow.Capture));
            var startup = new WinForms.ToolStripMenuItem("Iniciar com o Windows");
            startup.Click += (_, _) => AutoStart.Set(!AutoStart.IsEnabled());
            var autoUpdate = new WinForms.ToolStripMenuItem("Atualizar automaticamente");
            autoUpdate.Click += (_, _) => _app.ToggleAutoUpdate();
            var version = new WinForms.ToolStripMenuItem("AudioWin  v" + Updater.CurrentText) { Enabled = false };

            var open = new WinForms.ToolStripMenuItem("Abrir", null, (_, _) => _app.ShowFlyout());
            open.Font = new Drawing.Font(menu.Font, Drawing.FontStyle.Bold);

            // itens fixos (os dispositivos entram na frente, montados a cada abertura)
            var fixedItems = new WinForms.ToolStripItem[]
            {
                new WinForms.ToolStripSeparator(),
                open,
                new WinForms.ToolStripMenuItem("Gerenciar dispositivos…", null, (_, _) => _app.OpenManage(EDataFlow.Render)),
                new WinForms.ToolStripSeparator(),
                autoOut,
                autoIn,
                startup,
                autoUpdate,
                new WinForms.ToolStripMenuItem("Procurar atualizações", null, (_, _) => _app.CheckForUpdates()),
                new WinForms.ToolStripSeparator(),
                new WinForms.ToolStripMenuItem("Configurações de som do Windows…", null, (_, _) => Native.OpenUri("ms-settings:sound")),
                new WinForms.ToolStripMenuItem("Painel de som clássico…", null, (_, _) => Native.Run("control.exe", "mmsys.cpl")),
                new WinForms.ToolStripSeparator(),
                new WinForms.ToolStripMenuItem("Sair", null, (_, _) => _app.Quit())
            };
            var dynamicItems = new System.Collections.Generic.List<WinForms.ToolStripItem>();

            menu.Opening += (_, _) =>
            {
                autoOut.Checked = _audio.GetAuto(EDataFlow.Render);
                autoIn.Checked = _audio.GetAuto(EDataFlow.Capture);
                startup.Checked = AutoStart.IsEnabled();
                autoUpdate.Checked = _audio.Settings.AutoUpdate;

                menu.SuspendLayout();
                menu.Items.Clear();
                foreach (var old in dynamicItems) old.Dispose();
                dynamicItems.Clear();
                menu.Items.Add(version); // versão instalada no topo
                try
                {
                    AddDevices(menu, dynamicItems, EDataFlow.Render, "SAÍDA");
                    AddDevices(menu, dynamicItems, EDataFlow.Capture, "ENTRADA");
                }
                catch (Exception ex) { Log.Error(ex); }
                menu.Items.AddRange(fixedItems);
                menu.ResumeLayout();
            };

            _icon = new WinForms.NotifyIcon
            {
                Icon = LoadIcon(),
                Text = "AudioWin",
                ContextMenuStrip = menu,
                Visible = true
            };
            _icon.MouseClick += (_, e) =>
            {
                if (e.Button == WinForms.MouseButtons.Left) _app.ToggleFlyout();
            };

            _audio.Changed += UpdateTooltip;
            UpdateTooltip();
        }

        /// <summary>
        /// Seção com os dispositivos gerenciados de um fluxo. Clique = vira padrão de áudio e de voz.
        /// À direita aparece o papel atual (áudio / voz); com os dois, o item fica marcado.
        /// </summary>
        void AddDevices(WinForms.ContextMenuStrip menu, System.Collections.Generic.List<WinForms.ToolStripItem> created, EDataFlow flow, string title)
        {
            var rows = _audio.GetRows(flow);
            if (menu.Items.Count > 0)
            {
                var sep = new WinForms.ToolStripSeparator();
                menu.Items.Add(sep);
                created.Add(sep);
            }
            var header = new WinForms.ToolStripMenuItem(title)
            {
                Enabled = false,
                Font = new Drawing.Font(menu.Font.FontFamily, 8f, Drawing.FontStyle.Bold)
            };
            menu.Items.Add(header);
            created.Add(header);

            if (rows.Count == 0)
            {
                var none = new WinForms.ToolStripMenuItem("Nenhum dispositivo gerenciado") { Enabled = false };
                menu.Items.Add(none);
                created.Add(none);
                return;
            }

            foreach (var r in rows)
            {
                string label = r.Detail.Length > 0 ? $"{r.Title} ({r.Detail})" : r.Title;
                string id = r.Id;
                var item = new WinForms.ToolStripMenuItem(label.Replace("&", "&&"))
                {
                    Enabled = r.IsActive,
                    Checked = r.IsDefault && r.IsCommunications,
                    ShortcutKeyDisplayString = !r.IsActive ? "desconectado"
                        : r.IsDefault && r.IsCommunications ? "áudio e voz"
                        : r.IsDefault ? "áudio"
                        : r.IsCommunications ? "voz"
                        : "",
                    ToolTipText = r.IsActive ? "Tornar padrão de áudio e de comunicação (voz)" : null
                };
                item.Click += (_, _) => _audio.MakeDefault(id, true, true);
                menu.Items.Add(item);
                created.Add(item);
            }
        }

        void UpdateTooltip()
        {
            if (_disposed) return;
            try
            {
                string text = "AudioWin";
                string? id = _audio.GetDefaultId(EDataFlow.Render, ERole.Console);
                var d = id == null ? null : _audio.GetDevice(id);
                if (d != null) text += " · " + (d.Detail.Length > 0 ? d.Detail : d.Name);
                _icon.Text = text.Length > 63 ? text.Substring(0, 62) + "…" : text; // limite do Windows: 63 caracteres
            }
            catch (Exception ex) { Log.Error(ex); }
        }

        static Drawing.Icon LoadIcon()
        {
            try
            {
                var res = System.Windows.Application.GetResourceStream(new Uri("pack://application:,,,/app.ico"));
                if (res != null)
                {
                    using var s = res.Stream;
                    return new Drawing.Icon(s, WinForms.SystemInformation.SmallIconSize);
                }
            }
            catch (Exception ex) { Log.Error(ex); }
            return Drawing.SystemIcons.Application;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _audio.Changed -= UpdateTooltip;
            _icon.Visible = false;
            _icon.Dispose();
        }

        // ----- menu escuro (igual ao do NotchyWin)

        sealed class DarkColors : WinForms.ProfessionalColorTable
        {
            static readonly Drawing.Color Bg = Drawing.Color.FromArgb(30, 30, 32);
            static readonly Drawing.Color Hover = Drawing.Color.FromArgb(52, 52, 57);
            static readonly Drawing.Color Line = Drawing.Color.FromArgb(58, 58, 62);

            public override Drawing.Color ToolStripDropDownBackground => Bg;
            public override Drawing.Color ImageMarginGradientBegin => Bg;
            public override Drawing.Color ImageMarginGradientMiddle => Bg;
            public override Drawing.Color ImageMarginGradientEnd => Bg;
            public override Drawing.Color MenuBorder => Line;
            public override Drawing.Color MenuItemBorder => Hover;
            public override Drawing.Color MenuItemSelected => Hover;
            public override Drawing.Color MenuItemSelectedGradientBegin => Hover;
            public override Drawing.Color MenuItemSelectedGradientEnd => Hover;
            public override Drawing.Color SeparatorDark => Line;
            public override Drawing.Color SeparatorLight => Bg;
            public override Drawing.Color CheckBackground => Bg;
            public override Drawing.Color CheckSelectedBackground => Hover;
            public override Drawing.Color CheckPressedBackground => Hover;
        }

        sealed class DarkRenderer : WinForms.ToolStripProfessionalRenderer
        {
            public DarkRenderer() : base(new DarkColors()) { RoundedEdges = false; }

            protected override void OnRenderItemText(WinForms.ToolStripItemTextRenderEventArgs e)
            {
                e.TextColor = e.Item.Enabled ? Drawing.Color.FromArgb(240, 240, 244) : Drawing.Color.FromArgb(140, 140, 146);
                base.OnRenderItemText(e);
            }

            protected override void OnRenderItemCheck(WinForms.ToolStripItemImageRenderEventArgs e)
            {
                var r = e.ImageRectangle;
                var g = e.Graphics;
                g.SmoothingMode = Drawing.Drawing2D.SmoothingMode.AntiAlias;
                using var pen = new Drawing.Pen(Drawing.Color.FromArgb(10, 132, 255), 2f);
                g.DrawLines(pen, new[]
                {
                    new Drawing.PointF(r.Left + r.Width * 0.22f, r.Top + r.Height * 0.52f),
                    new Drawing.PointF(r.Left + r.Width * 0.42f, r.Top + r.Height * 0.72f),
                    new Drawing.PointF(r.Left + r.Width * 0.80f, r.Top + r.Height * 0.30f)
                });
            }
        }
    }
}
