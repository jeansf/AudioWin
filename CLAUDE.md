# AudioWin — guia para quem for mexer no código

App de bandeja (WPF, .NET 8) que troca o dispositivo de áudio padrão (saída e entrada) por ordem de prioridade. Mesmo estilo visual e convenções do projeto irmão NotchyWin. O guia do usuário está em `README.md`.

O dono do projeto fala português: responda, nomeie textos da interface e escreva comentários em português do Brasil.

## Compilar e rodar

```powershell
Get-Process AudioWin -ErrorAction SilentlyContinue | Stop-Process -Force
dotnet publish "src\AudioWin.csproj" -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:DebugType=none -o "dist"
Start-Process ".\dist\AudioWin.exe" -ArgumentList "--abrir"
```

- Mesmo comando do `COMPILAR.bat`. Feche o app antes (exe travado). Instância única (mutex `AudioWin.SingleInstance`); uma segunda cópia avisa a primeira (evento `AudioWin.Abrir`) para abrir o painel e se fecha.
- O aviso `WFAC010` é inofensivo. Erros de XAML só aparecem quando a janela abre.
- **Prints da documentação**: `AudioWin.exe --captura <arquivo.png> [entrada]` abre o painel numa pasta de dados temporária, salva a imagem e fecha. Usa os dispositivos reais da máquina; não grava registro nem config do usuário.
- Logs: `%AppData%\AudioWin\log.txt` (`Log.Error(ex)` / `Log.Info(...)`, em `Settings.cs`).

## Instalador e CI

- Repositório: `git@github.com:jeansf/AudioWin.git`. Licença MIT (`LICENSE`), autor Jean Fernandes (@jeansf). Git nesta máquina: MinGit em `%USERPROFILE%\Tools\MinGit\cmd\git.exe` (fora do PATH), push via SSH.
- `installer/`: WiX Toolset 5 (`AudioWin.Installer.wixproj` + `Package.wxs`), mesmo molde do NotchyWin. MSI **por usuário** em `%LocalAppData%\Programs\AudioWin`, atalho no menu Iniciar, `HKCU\...\Run\AudioWin`, `util:CloseApplication`, abre o app no fim. **Nunca mude o `UpgradeCode`**; não reutilize GUIDs fixos.
- `installer/build.ps1 -Version X.Y.Z`: publica self-contained em `publish/` e gera `out/AudioWin-X.Y.Z-x64.msi`. Mesmo script do CI.
- `.github/workflows/build.yml`: push na `main` publica Release `v<maior>.<menor>.<run>` (maior.menor do `<Version>` do csproj); tag `vX.Y.Z` publica essa versão; PR só compila (artefato).
- O WiX falha com `WIX0216 ... 0x57` se a pasta do projeto tiver caminho muito longo: gere o MSI de uma pasta com caminho curto.
- O app se chamava "Sintonia" no começo: `App.MigrateFromOldName()` copia `%AppData%\Sintonia\config.json` e troca o valor `Run\Sintonia` por `Run\AudioWin`.

## Armadilhas

- WPF + WinForms juntos (WinForms só no ícone da bandeja, com alias `WinForms.`/`Drawing.`). `ImplicitUsings` desligado, `Nullable` ligado.
- Não chame uma classe de `Startup` (colide com o evento `Application.Startup` dentro de `App`): por isso é `AutoStart`.
- `IPolicyConfig` (trocar o padrão) é interface não documentada do Windows; só a ordem dos métodos importa.
- Callbacks do Core Audio chegam em outra thread: `AudioService` repassa tudo para o Dispatcher. Não chame COM fora da thread da interface.

## Arquitetura (`src/`)

| Arquivo | Papel |
|---|---|
| `App.xaml(.cs)` | Entrada. Instância única, cria `AudioManager`, `TrayIcon`, painel (`FlyoutWindow`) e aviso (`ToastWindow`). Primeira execução liga o início com o Windows e abre o painel. `--abrir`, `--captura`. |
| `CoreAudio.cs` | Interfaces COM: `IMMDeviceEnumerator`, `IMMDevice`, `IPropertyStore`, `IMMNotificationClient`, `IPolicyConfig`, `IAudioEndpointVolume`. |
| `AudioService.cs` | Lista dispositivos, lê/define o padrão (Console+Multimídia = "padrão", Communications = "voz"), eventos de conexão. `EndpointVolume` = volume/mudo com aviso de mudança. |
| `AudioManager.cs` | Cérebro: fila de prioridade salva (`Settings.Output`/`Input`, a posição é a prioridade), linhas da janela (`DeviceRow`), ações (mover, ignorar, esquecer) e a **troca automática** (`EvaluateFlow`, regra documentada no topo da classe). Eventos agrupados com atraso de 700 ms. |
| `Settings.cs` | `config.json` (chaves em português) e `Log`. |
| `FlyoutWindow.xaml(.cs)` | Painel: abas Saída/Entrada, volume do dispositivo **selecionado** (clique na linha; ao abrir é o padrão do Windows), fila com botões de papel (padrão / comunicação), **arrastar para reordenar** (captura do mouse no `ItemsControl`, `ObservableCollection.Move`, grava no `SetOrder` ao soltar; atualizações ficam pendentes durante o arrasto), menus (engrenagem, ⋯). Esconde ao perder o foco; `SizeChanged` mantém a janela presa à barra de tarefas. |
| `ManageWindow.xaml(.cs)` | "Gerenciar dispositivos": todos os endpoints do Windows (`AudioManager.GetAllDevices`), filtro Todos/Conectados/Desconectados, busca, chave = `SetManaged`. Só o que está ligado aqui entra na fila. |
| `ToastWindow.xaml(.cs)` | Aviso no canto quando troca sozinho (não rouba foco). |
| `TrayIcon.cs` | Ícone e menu escuro da bandeja. Clique = abre/fecha o painel. |
| `Theme.xaml` | Tema escuro (mesma paleta do NotchyWin) + estilos de `ContextMenu`/`MenuItem`/`ToolTip`. |
| `Native.cs` | Janela de ferramenta (fora do Alt+Tab), abrir URI/programa, `AutoStart` (HKCU\...\Run). |

## Histórico

- 2026-12-12: versão inicial.
- 2026-12-12: lista só com dispositivos gerenciados (janela Gerenciar com filtros); arrastar no lugar das setas; clique seleciona o volume; botões separados de padrão e comunicação por linha; painel não cresce mais para fora da tela. `--captura` aceita `entrada`, `gerenciar`, `gerenciar-entrada` e lê a config real só para leitura.
- 2026-12-12: dois cliques na linha = padrão de áudio e de voz; menu da bandeja lista os dispositivos gerenciados (Saída/Entrada, clique = áudio e voz); dica (tooltip) com fonte fixa (herdava a fonte de ícones e mostrava quadrados). Projeto renomeado de Sintonia para AudioWin; instalador MSI e GitHub Actions.
