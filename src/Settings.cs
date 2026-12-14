using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AudioWin
{
    /// <summary>Um dispositivo lembrado na fila de prioridade (a posição na lista é a prioridade).</summary>
    internal sealed class DeviceEntry
    {
        [JsonPropertyName("id")] public string Id { get; set; } = "";
        [JsonPropertyName("nome")] public string Name { get; set; } = "";
        [JsonPropertyName("detalhe")] public string Detail { get; set; } = "";
        [JsonPropertyName("tipo")] public int FormFactor { get; set; } = 10;
        /// <summary>Fora da troca automática (continua na lista, sem número).</summary>
        [JsonPropertyName("ignorado")] public bool Ignored { get; set; }
    }

    /// <summary>Configuração salva em %AppData%\AudioWin\config.json.</summary>
    internal sealed class Settings
    {
        [JsonPropertyName("saida")] public List<DeviceEntry> Output { get; set; } = new();
        [JsonPropertyName("entrada")] public List<DeviceEntry> Input { get; set; } = new();
        [JsonPropertyName("trocaAutomaticaSaida")] public bool AutoOutput { get; set; } = true;
        [JsonPropertyName("trocaAutomaticaEntrada")] public bool AutoInput { get; set; } = true;
        /// <summary>Ao trocar (clique ou automático), também vira o dispositivo de comunicação (voz).</summary>
        [JsonPropertyName("trocarVozJunto")] public bool AlsoCommunications { get; set; } = true;
        [JsonPropertyName("avisoAoTrocar")] public bool ShowToast { get; set; } = true;
        /// <summary>Ao abrir (e a cada 6 h) procura versão nova no GitHub e instala sozinho (só na cópia instalada pelo MSI).</summary>
        [JsonPropertyName("atualizarAutomaticamente")] public bool AutoUpdate { get; set; } = true;

        static readonly JsonSerializerOptions Json = new()
        {
            WriteIndented = true,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        };

        /// <summary>Pasta de dados alternativa (modo --captura).</summary>
        public static string? FolderOverride { get; set; }

        public static string Folder
        {
            get
            {
                string dir = FolderOverride ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AudioWin");
                Directory.CreateDirectory(dir);
                return dir;
            }
        }

        static string FilePath => Path.Combine(Folder, "config.json");

        public static Settings Load(out bool firstRun)
        {
            firstRun = !File.Exists(FilePath);
            if (firstRun) return new Settings();
            try
            {
                var s = JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath), Json) ?? new Settings();
                s.Output ??= new();
                s.Input ??= new();
                s.Output.RemoveAll(e => string.IsNullOrEmpty(e.Id));
                s.Input.RemoveAll(e => string.IsNullOrEmpty(e.Id));
                return s;
            }
            catch (Exception ex)
            {
                Log.Error(ex);
                return new Settings();
            }
        }

        public void Save()
        {
            try
            {
                string tmp = FilePath + ".tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(this, Json));
                File.Move(tmp, FilePath, true);
            }
            catch (Exception ex) { Log.Error(ex); }
        }
    }

    internal static class Log
    {
        static readonly object Gate = new();

        public static void Info(string message) => Write("INFO", message);
        public static void Error(Exception ex) => Write("ERRO", ex.ToString());

        static void Write(string level, string message)
        {
            try
            {
                lock (Gate)
                {
                    string path = Path.Combine(Settings.Folder, "log.txt");
                    if (File.Exists(path) && new FileInfo(path).Length > 512 * 1024) File.Delete(path);
                    File.AppendAllText(path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} [{level}] {message}{Environment.NewLine}");
                }
            }
            catch { /* sem log, sem drama */ }
        }
    }
}
