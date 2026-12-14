using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows.Threading;
using AudioWin.Interop;

namespace AudioWin
{
    /// <summary>Uma linha da fila de prioridade no painel.</summary>
    internal sealed class DeviceRow : INotifyPropertyChanged
    {
        public string Id { get; init; } = "";
        public string Title { get; init; } = "";
        public string Subtitle { get; init; } = "";
        /// <summary>"Studio Pro WHG03" (para diferenciar dois "Fones de ouvido").</summary>
        public string Detail { get; init; } = "";
        public string Glyph { get; init; } = Glyphs.Speaker;
        public bool IsActive { get; init; }
        public bool IsDefault { get; init; }
        public bool IsCommunications { get; init; }
        public bool IsIgnored { get; init; }
        /// <summary>Ícone e textos do botão de padrão (muda entre saída e entrada).</summary>
        public string DefaultGlyph { get; init; } = Glyphs.Volume;
        public string DefaultTip { get; init; } = "";
        public string CommTip { get; init; } = "";

        string _rankText = "";
        bool _isSelected, _isDragging;

        public string RankText { get => _rankText; set => Set(ref _rankText, value); }
        /// <summary>Dispositivo escolhido para o controle de volume.</summary>
        public bool IsSelected { get => _isSelected; set => Set(ref _isSelected, value); }
        public bool IsDragging { get => _isDragging; set => Set(ref _isDragging, value); }

        public event PropertyChangedEventHandler? PropertyChanged;

        void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
        {
            if (EqualityComparer<T>.Default.Equals(field, value)) return;
            field = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }
    }

    /// <summary>Uma linha da janela "Gerenciar dispositivos" (todos os dispositivos do Windows).</summary>
    internal sealed class ManageRow
    {
        public string Id { get; init; } = "";
        public string Title { get; init; } = "";
        public string Detail { get; init; } = "";
        public string StatusText { get; init; } = "";
        public string Glyph { get; init; } = Glyphs.Speaker;
        public bool IsActive { get; init; }
        public bool IsManaged { get; init; }
        public bool HasDetail => Detail.Length > 0;
    }

    /// <summary>Glifos da fonte Segoe Fluent Icons / MDL2.</summary>
    internal static class Glyphs
    {
        public const string Speaker = "";
        public const string Headphone = "";
        public const string Headset = "";
        public const string Microphone = "";
        public const string MicOff = "";
        public const string Monitor = "";
        public const string Volume = "";
        public const string Mute = "";
        public const string Phone = "";
        public const string Update = ""; // Download (avisos do atualizador)

        public static string ForDevice(int formFactor, EDataFlow flow) => formFactor switch
        {
            3 => Headphone,               // Headphones
            5 => Headset,                 // Headset
            6 => Headset,                 // Handset
            4 => Microphone,              // Microphone
            9 => Monitor,                 // HDMI / DisplayPort
            _ => flow == EDataFlow.Capture ? Microphone : Speaker
        };

        public static string Kind(int formFactor, EDataFlow flow) => formFactor switch
        {
            1 => "Alto-falantes",
            2 => "Linha",
            3 => "Fones de ouvido",
            4 => "Microfone",
            5 => "Headset",
            6 => "Monofone",
            8 => "S/PDIF",
            9 => "Monitor / TV",
            _ => flow == EDataFlow.Capture ? "Entrada" : "Saída"
        };
    }

    /// <summary>
    /// O "cérebro": junta o Core Audio com a lista de dispositivos gerenciados (a fila de prioridade)
    /// e faz a troca automática. Só os dispositivos que o usuário escolheu em "Gerenciar" entram na lista.
    ///
    /// Regra da troca automática (por fluxo: saída / entrada):
    /// - Conectou um dispositivo da fila com prioridade MAIOR que o padrão atual → ele vira o padrão.
    ///   Se a prioridade for menor, nada muda (e se o próprio Windows tiver trocado para ele, volta para o anterior).
    /// - O dispositivo padrão desconectou → vai para o de maior prioridade que ainda está conectado.
    /// O padrão de comunicação (voz) só entra na troca automática se a opção "trocarVozJunto" estiver ligada.
    /// </summary>
    internal sealed class AudioManager : IDisposable
    {
        sealed class DefaultTrack
        {
            public string? Current;
            public string? Previous;
            public DateTime ChangedAt = DateTime.MinValue;
        }

        static readonly TimeSpan RecentWindow = TimeSpan.FromSeconds(6);

        readonly AudioService _audio;
        readonly Settings _settings;
        readonly DispatcherTimer _debounce;
        readonly Dictionary<(EDataFlow, ERole), DefaultTrack> _defaults = new();
        readonly Dictionary<EDataFlow, HashSet<string>> _connected = new() { [EDataFlow.Render] = new(), [EDataFlow.Capture] = new() };
        readonly Dictionary<EDataFlow, HashSet<string>> _disconnected = new() { [EDataFlow.Render] = new(), [EDataFlow.Capture] = new() };

        /// <summary>Algo mudou (dispositivos, padrão, configuração): as janelas devem se atualizar.</summary>
        public event Action? Changed;
        /// <summary>Troca automática feita: dispositivo, se virou o padrão geral, se virou o de voz.</summary>
        public event Action<AudioDevice, bool, bool>? AutoSwitched;

        public Settings Settings => _settings;

        public AudioManager(Dispatcher dispatcher, Settings settings)
        {
            _settings = settings;
            _audio = new AudioService(dispatcher);
            _debounce = new DispatcherTimer(DispatcherPriority.Normal, dispatcher) { Interval = TimeSpan.FromMilliseconds(700) };
            _debounce.Tick += (_, _) =>
            {
                _debounce.Stop();
                Evaluate();
            };

            foreach (var flow in new[] { EDataFlow.Render, EDataFlow.Capture })
                foreach (var role in new[] { ERole.Console, ERole.Communications })
                    _defaults[(flow, role)] = new DefaultTrack { Current = _audio.GetDefaultId(flow, role) };
            _settings.Save();

            _audio.DeviceStateChanged += OnDeviceStateChanged;
            _audio.DeviceRemoved += OnDeviceRemoved;
            _audio.DefaultChanged += OnDefaultChanged;
            _audio.DevicePropertyChanged += id =>
            {
                var d = _audio.GetDevice(id);
                if (d != null && UpdateListed(d)) _settings.Save();
                Changed?.Invoke();
            };
        }

        public List<DeviceEntry> ListFor(EDataFlow flow) => flow == EDataFlow.Capture ? _settings.Input : _settings.Output;

        public bool GetAuto(EDataFlow flow) => flow == EDataFlow.Capture ? _settings.AutoInput : _settings.AutoOutput;

        public void SetAuto(EDataFlow flow, bool value)
        {
            if (flow == EDataFlow.Capture) _settings.AutoInput = value; else _settings.AutoOutput = value;
            _settings.Save();
            Changed?.Invoke();
        }

        public void SaveSettings()
        {
            _settings.Save();
            Changed?.Invoke();
        }

        public AudioDevice? GetDevice(string id) => _audio.GetDevice(id);
        public string? GetDefaultId(EDataFlow flow, ERole role) => _audio.GetDefaultId(flow, role);
        public EndpointVolume? OpenVolume(string id) => _audio.OpenVolume(id);

        // ---------------------------------------------------------------- fila de prioridade (painel)

        public List<DeviceRow> GetRows(EDataFlow flow)
        {
            var list = ListFor(flow);
            var all = _audio.GetDevices(flow, DeviceState.All).ToDictionary(d => d.Id);
            string? def = _audio.GetDefaultId(flow, ERole.Console);
            string? comm = _audio.GetDefaultId(flow, ERole.Communications);
            bool capture = flow == EDataFlow.Capture;

            var rows = new List<DeviceRow>();
            foreach (var e in list)
            {
                all.TryGetValue(e.Id, out var d);
                bool active = d?.IsActive == true;

                string status = active ? (d!.Detail.Length > 0 ? d.Detail : Glyphs.Kind(e.FormFactor, flow))
                    : d?.State == DeviceState.Disabled ? "Desativado no Windows"
                    : "Desconectado";
                if (!active && e.Detail.Length > 0) status = e.Detail + " · " + status;
                if (e.Ignored) status += " · fora da troca automática";

                bool isDef = active && e.Id == def, isComm = active && e.Id == comm;
                rows.Add(new DeviceRow
                {
                    Id = e.Id,
                    Title = d?.Name is { Length: > 0 } n ? n : (e.Name.Length > 0 ? e.Name : "Dispositivo de áudio"),
                    Subtitle = status,
                    Detail = d?.Detail is { Length: > 0 } det ? det : e.Detail,
                    Glyph =Glyphs.ForDevice(d?.FormFactor ?? e.FormFactor, flow),
                    IsActive = active,
                    IsDefault = isDef,
                    IsCommunications = isComm,
                    IsIgnored = e.Ignored,
                    DefaultGlyph = capture ? Glyphs.Microphone : Glyphs.Volume,
                    DefaultTip = !active ? "Desconectado"
                        : isDef ? (capture ? "É o microfone padrão do Windows" : "É a saída padrão do Windows (escutar)")
                        : (capture ? "Usar como microfone padrão do Windows" : "Usar como saída padrão do Windows (escutar)"),
                    CommTip = !active ? "Desconectado"
                        : isComm ? "É o padrão de comunicação (voz: Discord, Teams, chamadas)"
                        : "Usar como padrão de comunicação (voz: Discord, Teams, chamadas)"
                });
            }
            NumberRows(rows);
            return rows;
        }

        /// <summary>Numera a prioridade (quem está fora da troca automática fica com "–").</summary>
        public static void NumberRows(IEnumerable<DeviceRow> rows)
        {
            int rank = 0;
            foreach (var r in rows) r.RankText = r.IsIgnored ? "–" : (++rank).ToString();
        }

        // ---------------------------------------------------------------- todos os dispositivos (Gerenciar)

        public List<ManageRow> GetAllDevices(EDataFlow flow)
        {
            var managed = new HashSet<string>(ListFor(flow).Select(e => e.Id));
            var rows = new List<ManageRow>();
            var seen = new HashSet<string>();
            foreach (var d in _audio.GetDevices(flow, DeviceState.All))
            {
                seen.Add(d.Id);
                rows.Add(new ManageRow
                {
                    Id = d.Id,
                    Title = d.Name,
                    Detail = d.Detail,
                    Glyph = Glyphs.ForDevice(d.FormFactor, flow),
                    IsActive = d.IsActive,
                    IsManaged = managed.Contains(d.Id),
                    StatusText = d.State switch
                    {
                        DeviceState.Active => "Conectado",
                        DeviceState.Disabled => "Desativado no Windows",
                        DeviceState.Unplugged => "Desconectado",
                        _ => "Não está presente"
                    }
                });
            }
            // gerenciados que o Windows nem lista mais (para poder tirar da lista)
            foreach (var e in ListFor(flow).Where(e => !seen.Contains(e.Id)))
            {
                rows.Add(new ManageRow
                {
                    Id = e.Id, Title = e.Name, Detail = e.Detail, Glyph = Glyphs.ForDevice(e.FormFactor, flow),
                    IsActive = false, IsManaged = true, StatusText = "Não encontrado no Windows"
                });
            }
            return rows
                .OrderByDescending(r => r.IsActive)
                .ThenByDescending(r => r.IsManaged)
                .ThenBy(r => r.Title, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(r => r.Detail, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
        }

        /// <summary>Coloca (no fim da fila) ou tira um dispositivo da lista gerenciada.</summary>
        public void SetManaged(EDataFlow flow, string id, bool managed)
        {
            var list = ListFor(flow);
            if (!managed)
            {
                list.RemoveAll(e => e.Id == id);
            }
            else if (!list.Exists(e => e.Id == id))
            {
                var d = _audio.GetDevice(id);
                list.Add(new DeviceEntry
                {
                    Id = id,
                    Name = d?.Name ?? "Dispositivo de áudio",
                    Detail = d?.Detail ?? "",
                    FormFactor = d?.FormFactor ?? 10
                });
            }
            SaveSettings();
        }

        // ---------------------------------------------------------------- ações do usuário

        public bool MakeDefault(string id, bool general, bool communications)
        {
            bool ok = _audio.SetDefault(id, general, communications);
            Changed?.Invoke();
            return ok;
        }

        /// <summary>Grava a nova ordem (depois de arrastar).</summary>
        public void SetOrder(EDataFlow flow, IReadOnlyList<string> ids)
        {
            var list = ListFor(flow);
            var byId = list.ToDictionary(e => e.Id);
            var ordered = ids.Where(byId.ContainsKey).Select(id => byId[id]).ToList();
            ordered.AddRange(list.Where(e => !ids.Contains(e.Id)));
            list.Clear();
            list.AddRange(ordered);
            SaveSettings();
        }

        public void MoveToTop(EDataFlow flow, string id)
        {
            var list = ListFor(flow);
            int i = list.FindIndex(e => e.Id == id);
            if (i <= 0) return;
            var e = list[i];
            list.RemoveAt(i);
            list.Insert(0, e);
            SaveSettings();
        }

        public void SetIgnored(EDataFlow flow, string id, bool ignored)
        {
            var e = ListFor(flow).Find(x => x.Id == id);
            if (e == null) return;
            e.Ignored = ignored;
            SaveSettings();
        }

        /// <summary>Atualiza nome/tipo de um dispositivo que já está na lista. Retorna true se mudou algo.</summary>
        bool UpdateListed(AudioDevice d)
        {
            var e = ListFor(d.Flow).Find(x => x.Id == d.Id);
            if (e == null) return false;
            if (e.Name == d.Name && e.Detail == d.Detail && e.FormFactor == d.FormFactor) return false;
            e.Name = d.Name;
            e.Detail = d.Detail;
            e.FormFactor = d.FormFactor;
            return true;
        }

        // ---------------------------------------------------------------- eventos do Windows

        void OnDeviceStateChanged(string id, int state)
        {
            var d = _audio.GetDevice(id);
            if (d == null) return;
            if (state == DeviceState.Active)
            {
                if (UpdateListed(d)) _settings.Save();
                _connected[d.Flow].Add(id);
                _disconnected[d.Flow].Remove(id);
            }
            else
            {
                _disconnected[d.Flow].Add(id);
                _connected[d.Flow].Remove(id);
            }
            _debounce.Stop();
            _debounce.Start(); // vários avisos chegam juntos ao conectar: espera assentar
            Changed?.Invoke();
        }

        void OnDeviceRemoved(string id)
        {
            foreach (var flow in new[] { EDataFlow.Render, EDataFlow.Capture })
            {
                if (ListFor(flow).Exists(e => e.Id == id))
                {
                    _disconnected[flow].Add(id);
                    _connected[flow].Remove(id);
                }
            }
            _debounce.Stop();
            _debounce.Start();
            Changed?.Invoke();
        }

        void OnDefaultChanged(EDataFlow flow, ERole role, string? id)
        {
            if (role != ERole.Multimedia && _defaults.TryGetValue((flow, role), out var t) && t.Current != id)
            {
                t.Previous = t.Current;
                t.Current = id;
                t.ChangedAt = DateTime.Now;
            }
            Changed?.Invoke();
        }

        void Evaluate()
        {
            foreach (var flow in new[] { EDataFlow.Render, EDataFlow.Capture })
            {
                var connected = _connected[flow].ToHashSet();
                var disconnected = _disconnected[flow].ToHashSet();
                _connected[flow].Clear();
                _disconnected[flow].Clear();
                if (!GetAuto(flow) || (connected.Count == 0 && disconnected.Count == 0)) continue;

                try { EvaluateFlow(flow, connected, disconnected); }
                catch (Exception ex) { Log.Error(ex); }
            }
        }

        void EvaluateFlow(EDataFlow flow, HashSet<string> connected, HashSet<string> disconnected)
        {
            var active = new HashSet<string>(_audio.GetDevices(flow, DeviceState.Active).Select(d => d.Id));
            // a fila, só com quem participa e está conectado, na ordem de prioridade
            var order = ListFor(flow).Where(e => !e.Ignored && active.Contains(e.Id)).Select(e => e.Id).ToList();
            if (order.Count == 0) return;

            var roles = _settings.AlsoCommunications ? new[] { ERole.Console, ERole.Communications } : new[] { ERole.Console };
            string? switchedTo = null;
            bool switchedGeneral = false, switchedComm = false;

            foreach (var role in roles)
            {
                string? current = _audio.GetDefaultId(flow, role);
                var track = _defaults[(flow, role)];
                bool recent = DateTime.Now - track.ChangedAt < RecentWindow;

                // Se o próprio Windows acabou de trocar para o recém-conectado, compara com o que era antes.
                string? baseline = current;
                if (current != null && connected.Contains(current) && recent && track.Previous != null && active.Contains(track.Previous))
                    baseline = track.Previous;

                int baseRank = baseline == null ? -1 : order.IndexOf(baseline);
                string? bestNew = order.FirstOrDefault(connected.Contains);
                string? target = null;

                if (bestNew != null && (baseRank < 0 || order.IndexOf(bestNew) < baseRank))
                    target = bestNew;                               // conectou alguém mais importante
                else if (baseline != current && baseline != null && baseRank >= 0)
                    target = baseline;                              // desfaz a troca que o Windows fez sozinho
                else if (disconnected.Count > 0)
                {
                    bool lostDefault = current == null || !active.Contains(current)
                        || disconnected.Contains(current)
                        || (track.Previous != null && disconnected.Contains(track.Previous) && recent);
                    if (lostDefault) target = order[0];             // o padrão saiu: vai para o melhor que sobrou
                }

                if (target == null || target == current) continue;
                bool isComm = role == ERole.Communications;
                if (_audio.SetDefault(target, !isComm, isComm))
                {
                    Log.Info($"Troca automática ({flow}, {role}): {target}");
                    switchedTo ??= target;
                    if (isComm) switchedComm = true; else switchedGeneral = true;
                }
            }

            if (switchedTo != null && _settings.ShowToast)
            {
                var d = _audio.GetDevice(switchedTo);
                if (d != null) AutoSwitched?.Invoke(d, switchedGeneral, switchedComm);
            }
            Changed?.Invoke();
        }

        public void Dispose()
        {
            _debounce.Stop();
            _audio.Dispose();
        }
    }
}
