# 🎵 Azul Groove Music

Player de música e vídeo para Windows, feito em C# (WPF) com visual azul, **fila inteligente** que aprende com o seu uso e **addons** de música no estilo do Stremio (o app não traz nenhuma fonte online embutida).

> Versão atual: **1.11.0**

---

## ✨ Recursos

**Player**
- Toca música e vídeo (motor VLC): biblioteca, artistas, mídia recente, pesquisa e fila de reprodução
- Equalizador, escolha da saída de áudio, velocidade, temporizador para dormir
- Nivelamento de volume entre músicas
- Legendas `.srt`, troca de faixa de áudio e proporção de tela nos vídeos
- Continua de onde parou ao reabrir o app
- Minimiza para a bandeja, inicia com o Windows e usa teclas de mídia em qualquer lugar
- Playlists salvas, playlists automáticas (★) e exportação para `.m3u`
- Modo leve e animações de fundo opcionais
- **Letras sincronizadas** (`.lrc` ao lado da música), **favoritos ♥**, **mini player** (`Ctrl+M`), transição suave entre músicas e cor de destaque
- Achar músicas duplicadas e importar/exportar playlists `.m3u`
- **Seus dados** (menu Agora): numa página só, em abas, o **Histórico** dos últimos 7 dias, o **Resumo de uso** (mais ouvidas, artistas, horários) e a **Retrospectiva** da semana, do mês e do ano, só neste computador (dá para desligar e apagar)
- Menu em grupos: **Descobrir** (Início, Recomendados e a página do addon), **Biblioteca** (Músicas, Vídeos, Artistas, Álbuns, Playlists), **Agora** (Tocando agora, Fila, Seus dados) e **App** (Configurações, Sobre)
- **Idiomas**: português, inglês e espanhol (Configurações → Idioma). Novas traduções são baixadas do GitHub sem precisar atualizar o app (veja `LEIAME-IDIOMAS.md`); também dá para instalar um idioma como addon do tipo `idiomas` (ex.: Français), e um addon do tipo `fila` com opções extras da fila inteligente (lote e pré-carregamento de músicas novas)

**Addons** (Configurações → Addons)
- Instale fontes de música pelo link do GitHub do addon (`usuario/repositorio`) ou colando o JSON dele
- Os resultados dos addons aparecem na busca; dá para ouvir na hora e baixar para a biblioteca
- O app só confere o hash do programa e o roda em processo separado; veja `ADDONS.md` para criar o seu

## 🧠 Fila inteligente

A cada troca de música, o app completa a fila sozinho com base no que você ouve:

| Sinal | Como é usado |
|---|---|
| Reproduções | Faixas e artistas que você mais ouve ganham nota maior |
| Recência | O que você ouviu há pouco pesa mais que o antigo (meia-vida de 30 dias) |
| Hora do dia | Favorece o que você costuma ouvir naquele horário |
| Pulos | Pular uma faixa antes dos 30 s conta como "não gostei" |
| Contexto | Prefere o mesmo artista/álbum da música que está tocando |
| Variedade | Músicas nunca tocadas ou recém-adicionadas têm chance extra, com um pouco de sorteio |

Dá para ligar/desligar a música automática em **Configurações** ou pelo botão na página **Playlists**.

Na fila, passe o mouse numa música sugerida para ver **por que ela foi escolhida**. No botão direito de qualquer música dá para **não sugerir mais** a faixa ou o artista (e zerar os bloqueios em Configurações).

## ⌨️ Atalhos

| Tecla | Ação |
|---|---|
| `Espaço` | Tocar / pausar |
| `←` `→` | Voltar / avançar 5 s (com `Shift`: 30 s) |
| `J` `L` | Voltar 10 s / avançar 30 s |
| `0`–`9` | Pular para 0%–90% da música |
| `N` `P` | Próxima / anterior |
| `↑` `↓` | Volume |
| `M` `S` `R` `F` | Mudo, aleatório, repetir, tela cheia |
| `H` ou `Ctrl+D` | Favoritar a música atual |
| `Ctrl+Q` | Abrir a fila |
| `Ctrl`+clique numa música | Tocar a seguir |
| `Shift`+clique numa música | Adicionar ao fim da fila |
| `Ctrl+L` | Abrir Tocando agora (letra) |
| `Ctrl+M` | Mini player |
| `Ctrl+F` | Ir para a busca |

## 📦 Download

Pegue a versão mais recente na aba **Releases**:
- **Instalador:** `AzulGrooveMusic-Setup-x.y.z.exe`
- **Portátil:** `AzulGrooveMusic-Portatil-x.y.z.exe` (um único arquivo, sem DLLs nem pastas; na primeira vez ele prepara o player e demora um pouco mais)

Requisitos: Windows 10/11 64 bits. O .NET já vem incluso no app.

**Versão leve (opcional):** rode `build-leve.bat` para gerar `AzulGrooveMusic-Leve-Setup-x.y.z.exe`, bem menor porque o .NET não vai dentro. Ela precisa do [.NET 8 Desktop Runtime (x64)](https://dotnet.microsoft.com/download/dotnet/8.0/runtime) no PC; o instalador confere e abre a página de download se faltar. O nome do arquivo não começa com `AzulGrooveMusic-Setup`, então o atualizador automático do app não o confunde com o instalador normal.

## 🔄 Atualizações

Ao abrir, o app consulta os [Releases](https://github.com/andrsodremiranda/Azul-Groove-Music/releases) deste repositório. Se houver uma versão mais nova, ele oferece baixar e instalar.

- Ele procura sempre o arquivo `AzulGrooveMusic-Setup*.exe` anexado ao release (por exemplo, `AzulGrooveMusic-Setup-1.11.0.exe`). Use a tag `v1.11.0` no release.
- Dá para desligar em **Sobre → Atualizações → Buscar atualizações ao abrir**, ou buscar manualmente pelo botão "Buscar atualizações agora" (menu lateral **Sobre**, que também mostra a versão, os componentes, os créditos e a licença de uso).
- O download só é aceito se vier deste repositório, e o app confere o hash SHA-256 quando o GitHub o informa.

## 🛠️ Compilar

Requisitos: [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) e, opcionalmente, [Inno Setup 6](https://jrsoftware.org/isdl.php) para gerar o instalador.

```bat
build.bat
```

O script gera:
- `publish\AzulGrooveMusic.exe` (para testar)
- `installer\AzulGrooveMusic-Portatil-x.y.z.exe` (versão portátil, um único EXE)
- `installer\AzulGrooveMusic-Setup-x.y.z.exe` (instalador, se o Inno Setup estiver instalado)

Ou direto pelo .NET:

```bat
dotnet publish -c Release -r win-x64 --self-contained true -o publish
```

## 🗂️ Estrutura do projeto

| Arquivo | O que faz |
|---|---|
| `MainWindow.xaml` / `.xaml.cs` | Janela principal e inicialização |
| `MainWindow.Playback.cs` | Reprodução, troca de faixas, controles |
| `MainWindow.Library.cs` | Biblioteca, varredura de arquivos e playlists |
| `MainWindow.Collections.cs` | Coleções salvas e histórico |
| `MainWindow.Extras.cs` | Contagem de reproduções e playlists automáticas |
| `MainWindow.SmartQueue.cs` | **Fila inteligente** (escolhe músicas da sua biblioteca) |
| `MainWindow.Update.cs` | Verificação e instalação de atualizações (GitHub Releases) |
| `Addons.cs` / `MainWindow.Addons.cs` | Sistema de addons: instalação pelo GitHub, execução e janela de gerenciamento |
| `MainWindow.YtSearch.cs` / `MainWindow.Downloads.cs` | Busca nos addons, resultados online e pasta de downloads |
| `MainWindow.Settings.cs` | Configurações do usuário |
| `MainWindow.Tray.cs` | Bandeja do sistema e notificações |
| `MainWindow.Animations.cs` | Animações |
| `MainWindow.V105.cs` | Letras, favoritos, fade, mini player, duplicadas, importar .m3u, resumo de uso, atalhos extras |
| `MainWindow.Welcome.cs` | Tela de boas-vindas / novidades da versão (histórico `Changelog` no topo do arquivo) |
| `StartupBoost.cs` | Reforço só na abertura e ajustes para PC fraco |
| `AppLog.cs` | Log de erros |
| `AzulGrooveMusic.iss` | Script do instalador (Inno Setup) |

## 💾 Onde ficam os dados

O app não tem conta, login nem nuvem: curtidas, favoritas, histórico e dados de uso ficam só neste computador (em `%AppData%\AzulGroove`). Só usa a internet para o que você liga ou usa: buscas online, atualizações e traduções.

- Configurações, contagens de reprodução e aprendizado da fila: `%AppData%\AzulGroove`
- Log de erros: `%AppData%\AzulGroove\logs\azulgroove.log`
- Músicas baixadas pelos addons (padrão): `Música\Azul Groove`
- Addons instalados: `%AppData%\AzulGroove\addons`

## 🙏 Créditos

| Componente | Uso |
|---|---|
| [VLC / LibVLC](https://www.videolan.org/vlc/) e [LibVLCSharp](https://github.com/videolan/libvlcsharp) (VideoLAN) | Motor de áudio e vídeo |
| [TagLibSharp](https://github.com/mono/taglib-sharp) | Leitura de tags e capas |
| [NAudio](https://github.com/naudio/NAudio) | Áudio no Windows |
| [.NET e WPF](https://dotnet.microsoft.com/) (Microsoft) | Plataforma e interface |
| Segoe MDL2 Assets (Microsoft) | Ícones |

Cada componente segue a licença de seus autores. O Azul Groove Music não é afiliado a VideoLAN nem a nenhum serviço de música; os addons são feitos por terceiros.

## 🧩 Tecnologias

- [.NET 8](https://dotnet.microsoft.com/) + WPF / Windows Forms (bandeja)
- [LibVLCSharp](https://github.com/videolan/libvlcsharp) + VLC
- [TagLibSharp](https://github.com/mono/taglib-sharp) (tags e capas)
- [NAudio](https://github.com/naudio/NAudio)

## ⚠️ Aviso

Os addons são feitos por terceiros e rodam no seu computador: instale só de quem você confia. Baixe apenas conteúdo que você tem direito de baixar e respeite os termos de uso dos serviços e as leis de direitos autorais do seu país.

## 📄 Licença

**© 2026 ASTM Software. Todos os direitos reservados.**

O Azul Groove Music é gratuito para uso pessoal e não comercial, conforme a [Licença de Uso](LICENSE.txt). Não é permitido vender, modificar ou redistribuir versões alteradas sem autorização. Os componentes de terceiros seguem suas próprias licenças.
