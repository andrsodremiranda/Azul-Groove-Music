# 🎵 Azul Groove Music

Player de música e vídeo para Windows, feito em C# (WPF) com visual azul, **fila inteligente** que aprende com o seu uso e integração com o YouTube / YouTube Music.

> Versão atual: **1.0.8**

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
- Achar músicas duplicadas, importar/exportar playlists `.m3u` e resumo de uso (mais ouvidas, artistas, horários)
- **Idiomas**: português, inglês e espanhol (Configurações → Idioma). Novas traduções são baixadas do GitHub sem precisar atualizar o app (veja `LEIAME-IDIOMAS.md`)

**YouTube**
- Sincroniza playlists do YouTube e do YouTube Music (links, um por linha)
- Busca e baixa músicas direto pelo app (MP3 com capa e metadados)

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

**Músicas novas do YouTube (opcional, ligado por padrão):** a fila inteligente também baixa sozinha músicas que você ainda não tem, usando o mix de recomendações do YouTube a partir das faixas que você mais ouve. As músicas novas:
- ficam em `<pasta de downloads>\Audio\Automatico` (máximo de 60 arquivos);
- entram como a próxima da fila e na playlist **★ Músicas automáticas**;
- geram um aviso (dentro da janela, ou notificação do Windows se o app estiver em segundo plano).

Dá para ligar/desligar a música automática em **Configurações** ou pelo botão na página **Playlists**.

Na fila, passe o mouse numa música sugerida para ver **por que ela foi escolhida**. No botão direito de qualquer música dá para **não sugerir mais** a faixa ou o artista (e zerar os bloqueios em Configurações). O limite de músicas baixadas sozinhas (20 a 200) e a limpeza delas também ficam em Configurações.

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

- Ele procura sempre o arquivo `AzulGrooveMusic-Setup*.exe` anexado ao release (por exemplo, `AzulGrooveMusic-Setup-1.0.8.exe`). Use a tag `v1.0.8` no release.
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
| `MainWindow.SmartQueue.cs` | **Fila inteligente** e download de músicas novas |
| `MainWindow.Update.cs` | Verificação e instalação de atualizações (GitHub Releases) |
| `MainWindow.YouTube.cs` / `YtSearch.cs` | Integração com YouTube (yt-dlp) e busca |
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
- Músicas baixadas do YouTube (padrão): `Música\Azul Groove YouTube`

## 🙏 Créditos

| Componente | Uso |
|---|---|
| [VLC / LibVLC](https://www.videolan.org/vlc/) e [LibVLCSharp](https://github.com/videolan/libvlcsharp) (VideoLAN) | Motor de áudio e vídeo |
| [TagLibSharp](https://github.com/mono/taglib-sharp) | Leitura de tags e capas |
| [NAudio](https://github.com/naudio/NAudio) | Áudio no Windows |
| [yt-dlp](https://github.com/yt-dlp/yt-dlp) | Downloads do YouTube |
| [FFmpeg](https://ffmpeg.org/) | Conversão para MP3 |
| [.NET e WPF](https://dotnet.microsoft.com/) (Microsoft) | Plataforma e interface |
| Segoe MDL2 Assets (Microsoft) | Ícones |

Cada componente segue a licença de seus autores. O Azul Groove Music não é afiliado ao YouTube, Google ou VideoLAN.

## 🧩 Tecnologias

- [.NET 8](https://dotnet.microsoft.com/) + WPF / Windows Forms (bandeja)
- [LibVLCSharp](https://github.com/videolan/libvlcsharp) + VLC
- [TagLibSharp](https://github.com/mono/taglib-sharp) (tags e capas)
- [NAudio](https://github.com/naudio/NAudio)
- [yt-dlp](https://github.com/yt-dlp/yt-dlp) e [FFmpeg](https://ffmpeg.org/) (baixados pelo app na primeira vez que você usa o YouTube)

## ⚠️ Aviso

Baixe apenas conteúdo que você tem direito de baixar e respeite os termos de uso do YouTube e as leis de direitos autorais do seu país. Este projeto não é afiliado ao YouTube, Google ou VideoLAN.

## 📄 Licença

**© 2026 ASTM Software. Todos os direitos reservados.**

O Azul Groove Music é gratuito para uso pessoal e não comercial, conforme a [Licença de Uso](LICENSE.txt). Não é permitido vender, modificar ou redistribuir versões alteradas sem autorização. Os componentes de terceiros seguem suas próprias licenças.
