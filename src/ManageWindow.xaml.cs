using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using AudioWin.Interop;

namespace AudioWin
{
    /// <summary>
    /// Todos os dispositivos de áudio do Windows, com filtro Conectados/Desconectados.
    /// A chave de cada um coloca ou tira da lista do AudioWin (a fila de prioridade).
    /// </summary>
    public partial class ManageWindow : Window
    {
        readonly AudioManager _audio;

        internal ManageWindow(AudioManager audio, EDataFlow flow)
        {
            _audio = audio;
            InitializeComponent();
            if (flow == EDataFlow.Capture) TabIn.IsChecked = true;
            Loaded += (_, _) => Refresh();
            _audio.Changed += OnChanged;
            Closed += (_, _) => _audio.Changed -= OnChanged;
            PreviewKeyDown += (_, e) =>
            {
                if (e.Key == Key.Escape) Close();
            };
        }

        internal void SelectFlow(EDataFlow flow)
        {
            if (flow == EDataFlow.Capture) TabIn.IsChecked = true; else TabOut.IsChecked = true;
        }

        EDataFlow Flow => TabIn.IsChecked == true ? EDataFlow.Capture : EDataFlow.Render;

        string Filter => FilterGroup.Children.OfType<RadioButton>().FirstOrDefault(r => r.IsChecked == true)?.Tag as string ?? "todos";

        void OnChanged()
        {
            if (IsLoaded) Refresh();
        }

        void Refresh()
        {
            var flow = Flow;
            var all = _audio.GetAllDevices(flow);
            string filter = Filter;
            string q = Search.Text.Trim();

            var rows = all.Where(r => filter switch
                {
                    "ativos" => r.IsActive,
                    "inativos" => !r.IsActive,
                    _ => true
                })
                .Where(r => q.Length == 0
                    || r.Title.Contains(q, StringComparison.CurrentCultureIgnoreCase)
                    || r.Detail.Contains(q, StringComparison.CurrentCultureIgnoreCase))
                .ToList();

            List.ItemsSource = rows;
            EmptyText.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            EmptyText.Text = q.Length > 0 ? "Nenhum dispositivo encontrado para essa busca."
                : filter == "ativos" ? "Nenhum dispositivo conectado agora.\nVeja em \"Desconectados\" os que já foram pareados."
                : filter == "inativos" ? "Nenhum dispositivo desconectado."
                : "Nenhum dispositivo encontrado.";

            int outCount = _audio.ListFor(EDataFlow.Render).Count, inCount = _audio.ListFor(EDataFlow.Capture).Count;
            OutLabel.Text = outCount > 0 ? $"Saída ({outCount})" : "Saída";
            InLabel.Text = inCount > 0 ? $"Entrada ({inCount})" : "Entrada";
            int managed = all.Count(r => r.IsManaged);
            CountText.Text = managed == 0 ? "Nenhum dispositivo na lista"
                : managed == 1 ? "1 dispositivo na lista" : $"{managed} dispositivos na lista";
        }

        void Managed_Click(object sender, RoutedEventArgs e)
        {
            if (sender is CheckBox { Tag: string id } cb) _audio.SetManaged(Flow, id, cb.IsChecked == true);
        }

        void Filter_Changed(object sender, RoutedEventArgs e)
        {
            if (IsLoaded) Refresh();
        }

        void Search_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (IsLoaded) Refresh();
        }

        void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ButtonState == MouseButtonState.Pressed) DragMove();
        }

        void Close_Click(object sender, RoutedEventArgs e) => Close();

        /// <summary>Modo --captura.</summary>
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
    }
}
