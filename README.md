# AudioWin

App de bandeja para Windows 10/11 que escolhe o dispositivo de áudio por **ordem de prioridade**. Fica só o ícone na bandeja; um clique abre o painel.

![Saída](docs/saida.png) ![Gerenciar](docs/gerenciar.png)

## O que faz

- **Saída e Entrada** em abas separadas, cada uma com a sua fila de prioridade.
- **Só os dispositivos que você escolhe** aparecem na lista. Em **Gerenciar** ficam todos os dispositivos do Windows, com filtro Todos / Conectados / Desconectados e busca; a chave de cada um coloca ou tira da lista.
- **Arraste** um dispositivo para mudar a ordem de prioridade.
- **Clique num dispositivo** para ajustar o volume e o mudo dele (não muda o padrão).
- Cada linha tem dois botões: **padrão do Windows** (escutar / gravar, azul quando ativo) e **comunicação** (voz: Discord, Teams, chamadas; verde quando ativo). Dá para ouvir o jogo num fone e falar por outro.
- O **⋯** tem: mover para o topo, tirar da troca automática e remover da lista.
- **Troca automática**: ao ligar um dispositivo da lista, se ele tem prioridade maior que o atual, vira o padrão. Se o padrão for desligado, vai para o de maior prioridade que sobrou. Se o próprio Windows trocar para um dispositivo fora da lista ou de prioridade menor, o AudioWin volta para o anterior.
- Aviso discreto no canto quando a troca automática acontece.

Exemplo com 3 fones na ordem 1, 2, 3: usando os alto-falantes, ligar o fone 2 troca para o 2. Ligar o fone 1 em seguida troca para o 1. Ligar o 3 depois não muda nada (o 1 é mais importante). Desligar o 1 volta para o 2.

## Opções (botão de engrenagem)

| Opção | O que faz |
|---|---|
| Troca automática também muda a voz | Ligado: a troca automática mexe no padrão e na comunicação. Desligado: só no padrão; a voz fica onde você deixou. |
| Avisar quando trocar sozinho | Mostra o aviso no canto da tela. |
| Iniciar com o Windows | Liga/desliga o início automático (ligado na primeira execução). |
| Atualizar automaticamente | Procura versão nova no GitHub e instala sozinho (veja abaixo). Ligado por padrão. |
| Procurar atualizações | Verifica na hora. |

Configuração em `%AppData%\AudioWin\config.json`; erros em `%AppData%\AudioWin\log.txt`.

## Instalar

Baixe o `AudioWin-x.y.z-x64.msi` da [última Release](https://github.com/jeansf/AudioWin/releases/latest) e abra. Instala só para o seu usuário (sem pedir administrador), cria o atalho no menu Iniciar, liga o início com o Windows e abre o app. Não precisa instalar o .NET.

### Atualização automática

Uns 20 segundos depois de abrir, e depois a cada 6 horas, o AudioWin consulta a última [Release](https://github.com/jeansf/AudioWin/releases) no GitHub. Se houver versão nova, ele avisa no canto da tela, baixa o MSI, confere o tamanho e o SHA-256 informados pelo GitHub e instala em silêncio. O app fecha e reabre já atualizado, sem pedir nada.

- Para checar na hora: menu da bandeja (ou engrenagem) › **Procurar atualizações**. A versão instalada aparece no topo do menu da bandeja.
- Para desligar: menu da bandeja (ou engrenagem) › **Atualizar automaticamente** (opção `atualizarAutomaticamente` no `config.json`).
- Só a cópia instalada pelo MSI se atualiza. Quem roda o AudioWin compilado na própria máquina (`dist\`) só recebe o aviso de que há versão nova.

## Compilar

- Teste rápido: dois cliques em `COMPILAR.bat` (precisa do .NET SDK 8 ou mais novo). O programa fica em `dist\AudioWin.exe`.
- Instalador: `powershell -ExecutionPolicy Bypass -File installer\build.ps1 -Version 1.0.0` gera `out\AudioWin-1.0.0-x64.msi`.
- Todo push na `main` gera uma Release com o MSI pelo GitHub Actions.

## Licença

MIT. Autor: Jean Fernandes ([@jeansf](https://github.com/jeansf)).
