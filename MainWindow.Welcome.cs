using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace AzulGroove
{
    // Tela de boas-vindas (primeira vez) e de novidades (depois de cada atualização). Dá para rever em Sobre → Ver novidades.
    public partial class MainWindow
    {
        sealed class ChangeEntry
        {
            public string Version;
            public string Title;
            public string[] Items;
        }

        // Histórico de novidades, da versão mais nova para a mais antiga.
        // Ao lançar uma versão nova: suba o <Version> do AzulGrooveMusic.csproj (e do .iss / build.bat) e acrescente uma entrada AQUI, no topo.
        static readonly ChangeEntry[] Changelog =
        {
            new ChangeEntry
            {
                Version = "1.12.0",
                Title = "Addons com mais poder: eventos, páginas e permissões",
                Items = new[]
                {
                    "Novo: permissões nos addons. O manifest agora pode declarar o que usa em \"usa\" (eventos, internet, links). O app só libera o que o addon declarou e mostra tudo isso na tela de confirmação, antes de instalar",
                    "Novo: eventos para addons programa. O addon recebe o que você está ouvindo (título, artista, álbum, duração e posição, nunca o caminho do arquivo) quando a música muda, pausa, retoma ou termina. Serve para integrações como Discord ou Last.fm. É preciso declarar a permissão eventos e a ação evento",
                    "Novo: addons do tipo página. O addon descreve uma página em JSON (títulos, textos, botões, links e listas) e o app desenha como uma aba nova em Configurações, sem precisar de programa nem de mudança no app. As listas podem vir de um link https (permissão internet) e os botões podem buscar uma música ou abrir um link (permissão links, sempre com a sua confirmação)",
                    "Novo: addons de loja ganharam a aba Loja em Configurações, com busca e botão de instalar ou atualizar para cada addon da lista",
                    "Novo: o campo appMin no manifest. Se o addon pede uma versão do app mais nova que a sua, o app explica em vez de falhar",
                    "Melhoria: o seletor de cores e temas ficou mais bonito, com pré-visualização do fundo de cada tema, busca, marca no tema atual e botão Voltar ao padrão",
                    "Novo: menu de idiomas. Em vez de trocar de idioma a cada clique, agora abre uma lista com o idioma atual marcado, a opção Automático (idioma do Windows), a origem de cada idioma e o botão Atualizar idiomas",
                    "Novo: playlists automáticas pelo seu uso. O app cria e mantém sozinho o Mix da sua semana, playlists do seu momento do dia, Mais de cada um dos seus 3 artistas favoritos e Descobertas (músicas dos seus artistas que você ainda não ouviu). Dá para ligar ou desligar tudo, ou cada tipo, em Configurações → Biblioteca ou pelo botão na página Playlists",
                    "Novo: permissão \"controle\". Um addon que a declarar (e que você aceitar na confirmação) pode controlar o player e o app: tocar, pausar, próxima, anterior, volume, mudo, pular, posição, aleatório, repetir, favoritar, buscar e abrir o mini player",
                    "Novo: addons programa dão comandos em resposta aos eventos (por exemplo, pausar quando você sai da mesa ou favoritar uma música sozinho), com limite de 10 comandos a cada 10 segundos por addon",
                    "Novo: blocos \"comando\" nas páginas dos addons: botões que controlam o app e só rodam quando você clica",
                    "Novo: permissão \"avisos\". O addon programa pode mostrar um aviso curto na tela do app, com o nome dele na frente",
                    "Novo: as capas dos vídeos e das músicas baixadas agora ficam salvas e aparecem no Histórico, na biblioteca e no player. Vídeos sem capa ganham uma imagem tirada do próprio vídeo",
                }
            },
            new ChangeEntry
            {
                Version = "1.11.0",
                Title = "Fila inteligente mais esperta e rápida",
                Items = new[]
                {
                    "Novo: a fila de reprodução agora traz músicas novas, que você ainda não tem. Enquanto a música toca, o app procura na internet (pelos seus artistas e gostos) e deixa algumas prontas na fila antes de a atual acabar, misturadas com as sugestões da sua biblioteca",
                    "Novo: em Configurações → Fila inteligente, o interruptor Músicas novas na fila e a opção de quantas ficam prontas (1, 2, 3 ou 5). Funciona sem baixar nada e precisa de um addon que busque e toque músicas, como o do YouTube",
                    "Melhoria: se a fila ainda não tem as músicas novas faltando cerca de 30 s para a atual acabar, o app tenta de novo na hora, e repõe sozinho a cada minuto conforme as novas vão tocando",
                    "Melhoria: a fila inteligente aprende mais rápido e melhor. Ela agora aprende com as músicas que você ouve até o fim, com as que você pula antes da metade e, principalmente, com as que você mesmo manda tocar a seguir",
                    "Melhoria: o peso de uma música pulada diminui com o tempo (meia-vida de 3 semanas), e ouvir a faixa até o fim perdoa o pulo antigo, em vez de esconder a música para sempre",
                    "Melhoria: a fila combina com o clima das últimas músicas que você ouviu e evita encher a fila com um artista só",
                    "Melhoria: a fila inteligente ficou bem mais rápida: as notas fixas de cada música ficam em cache e só são refeitas quando seu gosto muda, e em bibliotecas enormes ela avalia uma amostra sorteada",
                    "Melhoria: ao abrir o app a próxima música já fica escolhida na fila, pronta antes de você apertar play",
                    "Novo: Ctrl+clique numa música manda tocar a seguir e Shift+clique põe no fim da fila, sem abrir o menu",
                    "Melhoria: Tocar a seguir agora respeita a ordem em que você pediu (a primeira pedida toca primeiro) e passa na frente das sugestões automáticas; se a música já estava na fila, ela só muda de lugar, sem duplicar",
                    "Melhoria: ao passar o mouse numa música da fila automática, o motivo agora pode ser: você escolheu antes, você costuma ouvir até o fim ou combina com o que você ouviu agora",
                }
            },
            new ChangeEntry
            {
                Version = "1.10.0",
                Title = "Configurações e Addons renovados",
                Items = new[]
                {
                    "Novo: as Configurações ganharam uma barra lateral com ícones no lugar das abas horizontais, um cabeçalho com selo e cartões de opções mais arredondados e com degradê suave",
                    "Novo: a janela de Addons foi refeita. Há um cartão para instalar (com exemplo no campo e botões Abrir arquivo e Instalar), um resumo de quantos addons estão instalados e ligados, e um cartão para cada addon com selo colorido, versão, tipo (Programa, Temas ou JSON), autor, descrição e opções",
                    "Melhoria: ao desligar um addon, o cartão dele fica esmaecido na hora e ganha a etiqueta Desligado, sem recarregar a lista",
                    "Melhoria: os botões Procurar atualização e Remover agora têm ícone, e as mensagens de instalação aparecem numa caixa própria (em vermelho quando dá erro)",
                    "Melhoria: a janela Fontes e sugestões de busca ganhou o mesmo visual, com um cartão por addon",
                    "Melhoria: as janelas de Addons rolam inteiras em telas pequenas, sem cortar a lista",
                    "Melhoria: o cartão Gerenciar addons nas Configurações ganhou um selo com ícone",
                    "Textos novos traduzidos para inglês e espanhol",
                    "Licença atualizada: nova seção sobre Addons e conteúdo de terceiros, e a parte do YouTube foi removida",
                    "Licença: o foro para resolver disputas passou a ser o de São Paulo/SP",
                    "Novo: quando você abre o app depois de uma atualização em que a licença mudou, aparece um aviso com o que mudou e o botão Ler a licença",
                    "Correção: a janela de boas-vindas e as de novidades, addons e atualização não ficam mais por cima da barra de tarefas nem coladas no topo: elas cabem na área útil da tela e rolam quando faltar espaço",
                    "Melhoria: o app agora procura atualização sempre que abre (o interruptor Buscar atualizações ao abrir saiu das Configurações)",
                    "Novo: o ícone do app aparece na página Sobre",
                    "Créditos: saíram o FFmpeg e a frase sobre baixar conteúdo, porque o app não baixa nada"
                }
            },
            new ChangeEntry
            {
                Version = "1.0.9",
                Title = "Sua retrospectiva",
                Items = new[]
                {
                    "Novo: Retrospectiva em Configurações → Minha retrospectiva, como a do YouTube: escolha Semana, Mês ou Ano e veja a música e o artista mais ouvidos, tempo ouvindo, músicas e artistas diferentes, dias seguidos ouvindo, gráficos por dia, por hora e por dia da semana, comparação com o período anterior e o seu perfil de ouvinte; as setas ◀ ▶ mostram períodos anteriores",
                    "Melhoria: o menu lateral agora é dividido em grupos com título: Biblioteca (Músicas, Vídeos, Artistas, Álbuns, Playlists), Descobrir (Início, Recomendados, YouTube), Agora (Tocando agora, Fila, Histórico) e App (Configurações, Sobre)",
                    "Novo: botão Copiar resumo na Retrospectiva, para compartilhar o seu resumo em texto",
                    "Privacidade: a Retrospectiva guarda só neste computador, por dia, a música, o artista e a hora (sem conta e sem nuvem); dá para desligar e apagar a qualquer momento na própria janela. O histórico de 7 dias continua separado",
                    "A Retrospectiva começa a contar a partir desta versão, usando o que já estava no histórico dos últimos 7 dias",
                    "Correção: a fila inteligente não deixa mais a música acabar sem ter a próxima: faltando 30 s para o fim ela completa a fila, se a fila estiver vazia no fim ela escolhe na hora em vez de seguir a lista e parar, e quando a fila fica curta o download de música nova pode rodar a cada 45 s (antes, 5 min)",
                    "Experimental: Configurações → Tocar músicas novas sem baixar. A fila inteligente escolhe no YouTube músicas novas pelo seu gosto e toca direto da internet, sem salvar no computador (no lugar do download automático); o endereço do áudio já fica preparado, então a música começa na hora quando chega a vez. Elas aparecem na fila com o motivo, podem ser curtidas (♥) e entram no histórico e na Retrospectiva",
                    "Correção: ao abrir o app e achar versão nova, a janela com a opção de atualizar agora aparece de novo; Configurações → Sobre também mostra o botão Atualizar enquanto houver versão nova",
                    "Novo: Addons (Configurações → Addons). Instale fontes de música pelo link do GitHub ou por JSON, no estilo do Stremio: elas aparecem na busca, tocam na hora e baixam para a biblioteca",
                    "Novo: página Seus dados (menu Agora) com abas: Histórico, Resumo de uso e Retrospectiva juntos. O menu agora é dividido em grupos: Descobrir, Biblioteca, Agora e App; a página do addon (ex.: YouTube) fica em Descobrir",
                    "Novo: os addons podem trazer menus para o app (uma página no menu lateral para importar playlists, e seções como Em alta agora e Vídeos recomendados em Início e Recomendados). Eles somem se você desligar o addon",
                    "Mudança: o app não traz mais YouTube, yt-dlp nem nenhuma fonte online embutida. A página YouTube, os vídeos recomendados, o Em alta, a busca em SoundCloud/Bandcamp/Mixcloud, os links do Spotify e o download automático da fila inteligente saíram; o que for online agora vem dos addons (a fila inteligente continua escolhendo músicas da sua biblioteca). A pasta de downloads e as curtidas continuam"
                }
            },
            new ChangeEntry
            {
                Version = "1.0.8",
                Title = "Mais fontes, curtidas e histórico",
                Items = new[]
                {
                    "Melhoria: o visualizador do Tocando agora mostra o nível real do áudio dos últimos instantes saindo do centro e se ajusta ao volume da música, em vez de todas as barras iguais coladas no topo; o disco pulsa de leve e sem borrar",
                    "Novo: sugestões enquanto você digita na busca, como no YouTube: buscas recentes (com ✕ para remover), artistas e músicas da sua biblioteca e, com a busca no YouTube ligada, sugestões do YouTube; use as setas, Enter e Esc",
                    "Melhoria: a busca da biblioteca ignora acentos, aceita várias palavras em qualquer ordem e mostra primeiro o que começa pelo que você digitou",
                    "Correção: colar um link do Spotify na página do YouTube dava erro de DRM; agora o app abre o link na busca, onde a playlist é lida e cada faixa baixa pelo YouTube",
                    "Correção: removido um erro de animação nos cartões de recomendados (O objeto TranslateTransform está em estado somente leitura) que aparecia no registro",
                    "Novo: a busca agora também pode mostrar músicas do Bandcamp e sets e mixes do Mixcloud, além do YouTube e do SoundCloud: ligue em Configurações → Outros serviços de música",
                    "Novo: cole na busca o link de uma playlist, álbum ou faixa do Spotify, do Bandcamp, do Mixcloud ou de qualquer site que o yt-dlp entenda e as faixas aparecem na lista, prontas para Ouvir ou Baixar áudio",
                    "Novo: botão Baixar todas (MP3) quando a busca é um link com várias faixas: baixa a lista inteira, uma de cada vez",
                    "As faixas do Spotify tocam e baixam pelo YouTube (o Spotify não deixa baixar direto), então o nome do arquivo segue o título do vídeo encontrado",
                    "Os resultados de cada serviço mostram a capa quando o serviço entrega, e os downloads ficam em pastas separadas (SoundCloud, Bandcamp, Mixcloud, Spotify, Outros)",
                    "Novo: botão ♥ (curtir) em cada resultado da busca, nos cartões de Recomendados e Em alta, e na barra do player (tecla H) também para músicas da internet que você só ouve, sem baixar",
                    "Novo: a fila inteligente dá mais nota às músicas e aos artistas que você curtiu, e o download automático parte das suas favoritas",
                    "Novo: as recomendações do YouTube passam a buscar primeiro os artistas das músicas curtidas",
                    "Novo: fileira ♥ Suas curtidas na aba Recomendados, com as músicas da internet que você curtiu, prontas para Ouvir ou Baixar",
                    "Ao baixar uma música curtida, ela entra sozinha nas ♥ Favoritas do computador",
                    "Novo: aba Histórico no menu lateral, com tudo o que você ouviu e a hora, agrupado por dia (Hoje, Ontem...), inclusive as músicas da internet que você só ouve sem baixar; dá para curtir e tocar de novo pela lista e limpar quando quiser",
                    "O histórico agora guarda só os últimos 7 dias",
                    "Privacidade: o app não tem conta nem nuvem; curtidas, favoritas, histórico e dados de uso ficam só neste computador"
                }
            },
            new ChangeEntry
            {
                Version = "1.0.7",
                Title = "Capas do YouTube na busca e no player",
                Items = new[]
                {
                    "Novo: o Início ganhou “Vídeos recomendados”, uma fileira de vídeos do YouTube como na página inicial do YouTube, escolhidos pelo que você ouve e pelos seus gostos; clique na miniatura para ouvir ou em Baixar áudio (dá para desligar em Configurações → Biblioteca)",
                    "Novo: a busca do YouTube mostra a miniatura (capa) de cada vídeo ao lado do resultado, para achar a música certa mais rápido",
                    "Novo: ao clicar em Ouvir, a capa do vídeo aparece em Tocando agora e no mini player",
                    "Novo: as janelas do app ganharam um visual novo: fundo em degradê com brilho, contorno de vidro, cantos arredondados no Windows 11, animação ao abrir e botões com brilho",
                    "Novo: em Sobre, Atualizações, Novidades (com todo o histórico) e Créditos agora são guias; a janela de novidades mostra cada versão em um cartão",
                    "Novo: aba Recomendados no menu lateral, com vídeos do YouTube pelo seu gosto e, da sua biblioteca, as mais ouvidas, as que você não ouve faz tempo e as que ainda não ouviu",
                    "Novo: a aba Recomendados ganhou “Em alta agora”, com os vídeos de música que estão bombando no YouTube neste momento",
                    "Correção: ao trocar a cor de destaque, o fundo do app (degradê, luzes, menu lateral, barra do player, menus e janelas) agora muda junto com ela",
                    "Correção: o app podia travar ao fechar enquanto uma música do YouTube ainda estava abrindo; agora o player é encerrado em segundo plano",
                    "Correção: as recomendações não ficam mais tentando de novo toda hora quando a internet falha (esperam 10 minutos) e não baixam as miniaturas de novo a cada atualização",
                }
            },
            new ChangeEntry
            {
                Version = "1.0.6",
                Title = "Configurações, seus gostos e correções",
                Items = new[]
                {
                    "Novo: \"Baixar em lote a cada hora\" na fila inteligente: de hora em hora baixa de uma vez 10, 25, 50 ou 100 músicas novas pelo seu gosto, sem mexer na fila (Configurações → Fila inteligente). O limite de músicas automáticas agora também pode ser de 500 arquivos",
                    "Resumo de uso redesenhado: números em cartões (músicas, ouvidas, reproduções, tempo, favoritas e artistas), ranking com barras e contagem sempre visível, gráfico de horários em toda a largura com o pico destacado, e a janela rola em telas baixas",
                    "Correção no resumo de uso: o artista não aparece mais duplicado no nome da música (ex.: \"Dj Kantik – Dj Kantik - …\") e artistas com espaço sobrando no nome não são contados separados; o nome completo aparece ao passar o mouse",
                    "Correção: o título de músicas com nome longo em \"Tocando agora\" agora quebra em até duas linhas (nome completo ao passar o mouse) em vez de ficar cortado",
                    "Mais leve no PC: o download automático da fila inteligente roda com prioridade mínima, a cada 5 minutos (10 em PC fraco), e não baixa com vídeo tocando nem com o notebook na bateria",
                    "Mais leve no PC: as animações de fundo (luzes e ondas) param quando você troca para outro programa e voltam ao clicar no app; o visualizador de \"Tocando agora\" também gasta menos fora de foco",
                    "Mais leve no PC: a abertura usa prioridade um pouco acima do normal (antes era alta) e não corta mais a memória logo depois de abrir; a atualização da biblioteca consulta o disco uma vez por arquivo (eram duas), roda com prioridade baixa e, em PC de 2 núcleos, usa só 1 para ler as informações das músicas",
                    "Correção: a tela travava por um instante a cada música baixada pela fila inteligente em bibliotecas grandes; agora a conferência é feita em segundo plano",
                    "Configuração inicial em janela, no estilo do Windows, na primeira abertura e ao atualizar: estilos, artistas, idioma e quanto você quer descobrir (refaça em Configurações → Fila inteligente → Seus gostos)",
                    "A fila inteligente usa o que você marcou desde o primeiro dia e, sem histórico, as músicas novas do YouTube partem dos seus artistas e estilos",
                    "Correção: a música parava quando a próxima da fila era um arquivo apagado; agora o app avisa, tira da biblioteca e segue para a próxima",
                    "Correção: ao pular ou terminar uma música cuja próxima da biblioteca era um arquivo apagado, o app agora segue mesmo sem fila (antes parava); clicar direto num arquivo apagado só avisa e não interrompe o que está tocando",
                    "Correção: as músicas do lote de hora em hora podiam entrar na fila sozinhas pelo vigia de pastas; agora o lote realmente não mexe na fila",
                    "Correção: se a conexão caía no download do yt-dlp ou do ffmpeg, a ferramenta ficava quebrada para sempre; agora o app detecta e baixa de novo",
                    "Atualização automática mais segura: só instala sozinha quando o GitHub informa o código de verificação (hash) do arquivo, e o download tem limite de 20 minutos (antes uma conexão parada travava as próximas buscas)",
                    "Correção: a prioridade extra da abertura agora volta ao normal também em PC lento, onde a abertura passa de 20 s",
                    "Correção: as frases novas das traduções (inglês e espanhol) não apareciam para quem já tinha baixado idiomas antes",
                    "O assistente de gostos não aparece mais por cima de um arquivo aberto com \"Abrir com\"",
                    "Configurações reorganizadas em abas: Aparência, Reprodução, Fila inteligente, Biblioteca, Sistema e Dados",
                    "Ferramentas e opções de dados agora são linhas de cartão, com título, descrição e botão",
                    "Janelas de confirmação e de erro no visual do app (limpar músicas automáticas, falha do VLC), no lugar das caixas do Windows",
                    "Tela Sobre redesenhada: cartão com versão do app, ações de atualização em linhas e lista de componentes mais limpa",
                    "Instalador mais leve: o VLC agora vai sem os componentes que o player não usa (interface, Lua, transcodificação)"
                }
            },
            new ChangeEntry
            {
                Version = "1.0.5",
                Title = "Letras, favoritos e mini player",
                Items = new[]
                {
                    "Tela de boas-vindas e de novidades (esta janela): aparece na primeira vez e depois de cada atualização. Dá para rever em Sobre.",
                    "O app abre mais rápido: reforço de processador e memória só durante a abertura e Modo leve automático em PC fraco",
                    "Cor de destaque corrigida: botões, barras, menus e campos agora mudam juntos",
                    "Menu de copiar e colar da busca e dos campos de texto refeito, no visual do app",
                    "Letras sincronizadas: coloque um arquivo .lrc com o mesmo nome da música e a letra aparece em Tocando agora",
                    "Favoritos ♥ (botão na barra, tecla H ou Ctrl+D) com a playlist automática ♥ Favoritas",
                    "Mini player sempre no topo (Ctrl+M)",
                    "Transição suave entre músicas (fade de 2, 4 ou 6 s)",
                    "Cor de destaque: azul, roxo, verde, rosa ou laranja",
                    "Achar músicas duplicadas e importar playlists .m3u / .m3u8",
                    "Meu resumo de uso: mais ouvidas, artistas e horários",
                    "Fila inteligente: mostra por que escolheu cada música, deixa bloquear faixa ou artista e ficou mais rápida",
                    "Limite configurável e limpeza das músicas automáticas",
                    "Novos atalhos: 0–9, Shift+setas, Ctrl+Q, Ctrl+L, Ctrl+M",
                    "O aviso de atualização agora mostra as novidades da versão"
                }
            }
        };

        bool firstEverRun;   // definido no construtor: ainda não existia o settings.json (app nunca foi aberto neste PC)

        async Task ShowWelcomeIfNeededAsync()
        {
            try
            {
                string current = UpdCurrent().ToString(3);
                string last = prefs.LastSeenVersion ?? string.Empty;
                if (string.Equals(last, current, StringComparison.Ordinal)) { if (launchPaths.Length == 0) await ShowTasteIfNeededAsync(); return; }   // versão já apresentada: só falta o assistente de gostos, se for o caso
                await Task.Delay(StartupBoost.IsLowEnd ? 1800 : 900);                 // deixa a janela principal assentar primeiro
                if (appClosing || !IsVisible || WindowState == WindowState.Minimized) return;   // na bandeja: mostra na próxima abertura
                if (launchPaths.Length > 0 && !firstEverRun) return;                  // aberto por "Abrir com": não atrapalha
                bool first = last.Length == 0 && firstEverRun;
                if (first) await ShowTasteIfNeededAsync();   // primeira vez: a configuração inicial vem antes dos primeiros passos
                ShowWhatsNew(first, last, false);
                prefs.LastSeenVersion = current;   // só marca como vista depois que a janela foi mostrada e fechada
                prefs.Save();
                ShowLicenseNoticeIfNeeded(first);   // depois de atualizar: avisa se a licença (EULA) mudou
                if (!first) await ShowTasteIfNeededAsync();   // depois de atualizar: novidades e, se houver pergunta nova, a configuração
            }
            catch (Exception ex) { App.LogError("Boas-vindas", ex); }
        }

        // Versão da licença (LICENSE.txt). Ao mudar a licença, suba este valor e atualize o texto do aviso em ShowLicenseNotice:
        // quem abre o app depois de atualizar vê o aviso uma vez. Na primeira abertura não mostra (a licença já foi aceita na instalação).
        const string LicenseVersion = "1.10.0";

        void ShowLicenseNoticeIfNeeded(bool first)
        {
            try
            {
                if (string.Equals(prefs.LicenseSeen ?? string.Empty, LicenseVersion, StringComparison.Ordinal)) return;
                bool read = false;
                if (!first) read = ShowLicenseNotice();
                prefs.LicenseSeen = LicenseVersion;
                prefs.Save();
                if (read) PrefLicense_Click(null, null);   // abre a licença completa depois de fechar o aviso
            }
            catch (Exception ex) { App.LogError("Aviso da licença", ex); }
        }

        // Aviso de licença atualizada. Devolve true se o usuário pediu para ler a licença completa.
        bool ShowLicenseNotice()
        {
            var body = new StackPanel { Margin = new Thickness(30, 10, 30, 24) };

            var head = new Grid();
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var badge = new Border
            {
                Width = 60, Height = 60, CornerRadius = new CornerRadius(18), Margin = new Thickness(0, 0, 18, 0),
                Child = new TextBlock { Text = "\uE8A5", FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 26, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
            };
            badge.SetResourceReference(Border.BackgroundProperty, "Grad");
            head.Children.Add(badge);
            var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            titles.Children.Add(new TextBlock { Text = T.Get("Licença de uso atualizada"), FontSize = 22, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
            titles.Children.Add(new TextBlock { Text = T.Get("A licença (EULA) do Azul Groove Music mudou nesta atualização"), FontSize = 13.5, Margin = new Thickness(0, 4, 0, 0), Foreground = (Brush)FindResource("Mute"), TextWrapping = TextWrapping.Wrap });
            Grid.SetColumn(titles, 1);
            head.Children.Add(titles);
            body.Children.Add(head);

            body.Children.Add(WelcomeSection(T.Get("O que mudou")));
            body.Children.Add(WelcomeBullet(T.Get("Nova seção sobre Addons e conteúdo de terceiros: os addons são feitos por terceiros e a responsabilidade pelo que você instala e usa por meio deles é sua")));
            body.Children.Add(WelcomeBullet(T.Get("O app não traz mais YouTube, yt-dlp nem FFmpeg, então eles saíram da licença e da lista de componentes")));
            body.Children.Add(WelcomeBullet(T.Get("O foro para resolver disputas passou a ser o de São Paulo/SP (para consumidores, vale o foro do seu domicílio)")));
            body.Children.Add(new TextBlock
            {
                Text = T.Get("Ao continuar usando o Azul Groove Music, você concorda com a licença atualizada. Se não concordar, desinstale o app."),
                FontSize = 12.5, LineHeight = 18, Margin = new Thickness(0, 16, 0, 0), TextWrapping = TextWrapping.Wrap, Foreground = (Brush)FindResource("Mute")
            });

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 24, 0, 0) };
            Button readBtn = BrandedButton(T.Get("Ler a licença"), false, false);
            readBtn.Margin = new Thickness(0, 0, 10, 0);
            Button ok = BrandedButton(T.Get("Entendi"), true, false);
            ok.IsDefault = true; ok.IsCancel = true;
            buttons.Children.Add(readBtn);
            buttons.Children.Add(ok);
            body.Children.Add(buttons);

            bool wantsRead = false;
            Button closeX;
            Window win = NewBrandedWindow(540, body, out closeX);
            win.Title = T.Get("Licença de uso") + " · Azul Groove Music";
            ok.Click += (a, b) => win.Close();
            readBtn.Click += (a, b) => { wantsRead = true; win.Close(); };
            win.ShowDialog();
            return wantsRead;
        }

        void PrefWhatsNew_Click(object s, RoutedEventArgs e)
        {
            try { ShowWhatsNew(false, string.Empty, true); }
            catch (Exception ex) { App.LogError("Novidades", ex); }
        }

        TextBlock WelcomeSection(string text)
        {
            var t = new TextBlock { Text = text, FontSize = 13, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 20, 0, 8) };
            t.SetResourceReference(TextBlock.ForegroundProperty, "Cyan");
            return t;
        }

        UIElement WelcomeTip(string glyph, string title, string text)
        {
            var row = new Grid { Margin = new Thickness(0, 5, 0, 5) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var icon = new Border { Width = 36, Height = 36, CornerRadius = new CornerRadius(10), Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Top };
            icon.SetResourceReference(Border.BackgroundProperty, "Az33");
            var g = new TextBlock { Text = glyph, FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 16, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            g.SetResourceReference(TextBlock.ForegroundProperty, "Cyan");
            icon.Child = g;
            var texts = new StackPanel();
            texts.Children.Add(new TextBlock { Text = title, FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = (Brush)FindResource("Foam") });
            texts.Children.Add(new TextBlock { Text = text, FontSize = 12.5, LineHeight = 18, Foreground = (Brush)FindResource("Mute"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) });
            Grid.SetColumn(texts, 1);
            row.Children.Add(icon);
            row.Children.Add(texts);
            return row;
        }

        UIElement WelcomeBullet(string text)
        {
            var row = new Grid { Margin = new Thickness(0, 3, 0, 3) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var dot = new System.Windows.Shapes.Ellipse { Width = 6, Height = 6, Margin = new Thickness(0, 7, 12, 0), VerticalAlignment = VerticalAlignment.Top };
            dot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "Cyan");
            var t = new TextBlock { Text = text, FontSize = 13, LineHeight = 20, Foreground = (Brush)FindResource("Foam"), TextWrapping = TextWrapping.Wrap };
            Grid.SetColumn(t, 1);
            row.Children.Add(dot);
            row.Children.Add(t);
            return row;
        }

        // Cartão de uma versão: selo com o número, título e a lista de novidades (usado na janela de novidades e na guia Novidades do Sobre)
        UIElement WhatsNewVersionCard(ChangeEntry entry)
        {
            var conv = new BrushConverter();
            var card = new Border
            {
                CornerRadius = new CornerRadius(16), BorderThickness = new Thickness(1), Padding = new Thickness(16, 14, 16, 12),
                Margin = new Thickness(0, 0, 0, 12), Background = (Brush)conv.ConvertFromString("#12FFFFFF"), BorderBrush = (Brush)conv.ConvertFromString("#2278AAFF")
            };
            var inner = new StackPanel();
            var top = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
            var pill = new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(9, 3, 9, 3), Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
            pill.SetResourceReference(Border.BackgroundProperty, "Grad");
            pill.Child = new TextBlock { Text = entry.Version, FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White };
            top.Children.Add(pill);
            top.Children.Add(new TextBlock
            {
                Text = string.IsNullOrEmpty(entry.Title) ? "Versão " + entry.Version : entry.Title, FontSize = 14, FontWeight = FontWeights.SemiBold,
                Foreground = (Brush)FindResource("Foam"), VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap
            });
            inner.Children.Add(top);
            foreach (string item in entry.Items) inner.Children.Add(WelcomeBullet(item));
            card.Child = inner;
            return card;
        }

        // Guias do Sobre: troca entre Atualizações, Novidades e Créditos
        void OpenLogs_Click(object s, RoutedEventArgs e) { AppLog.OpenFolder(); }

        void AboutTab_Click(object s, RoutedEventArgs e)
        {
            try
            {
                string tab = (s as RadioButton)?.Tag as string ?? "upd";
                AboutTabUpd.Visibility = tab == "upd" ? Visibility.Visible : Visibility.Collapsed;
                AboutTabNews.Visibility = tab == "news" ? Visibility.Visible : Visibility.Collapsed;
                AboutTabCred.Visibility = tab == "cred" ? Visibility.Visible : Visibility.Collapsed;
                if (tab == "news" && AboutTabNews.Children.Count == 0)
                    foreach (ChangeEntry entry in Changelog.Take(20)) AboutTabNews.Children.Add(WhatsNewVersionCard(entry));
                Anim(tab == "upd" ? AboutTabUpd : tab == "news" ? AboutTabNews : AboutTabCred, OpacityProperty, 0, 1, 200);
            }
            catch (Exception ex) { App.LogError("Guias do Sobre", ex); }
        }

        // first = primeira vez no PC (boas-vindas + primeiros passos); all = histórico completo (botão em Sobre)
        void ShowWhatsNew(bool first, string fromVersion, bool all)
        {
            string current = UpdCurrent().ToString(3);
            Version previous = null;
            if (!Version.TryParse(fromVersion, out previous)) previous = null;

            // quais versões mostrar: só as que o usuário ainda não viu (ou a atual, na primeira vez)
            var entries = Changelog.Where(c =>
            {
                if (all) return true;
                if (previous == null) return c.Version == current;
                return Version.TryParse(c.Version, out Version v) && v > previous;
            }).Take(all ? 20 : 3).ToList();
            if (entries.Count == 0) entries = Changelog.Take(1).ToList();

            var body = new StackPanel { Margin = new Thickness(30, 10, 30, 24) };

            // ---- cabeçalho ----
            var head = new Grid();
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var badge = new Border
            {
                Width = 60, Height = 60, CornerRadius = new CornerRadius(18), Margin = new Thickness(0, 0, 18, 0),
                Child = new TextBlock { Text = first ? "\uE8D6" : "\uE946", FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 26, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
            };
            badge.SetResourceReference(Border.BackgroundProperty, "Grad");
            head.Children.Add(badge);

            var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            string title = first ? "Bem-vindo ao Azul Groove Music" : all ? "Novidades do Azul Groove" : "Novidades da versão " + current;
            titles.Children.Add(new TextBlock { Text = title, FontSize = 22, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
            string subtitle = first ? "Versão " + current + " · seu player de música e vídeo com fila inteligente"
                : (!all && !string.IsNullOrEmpty(fromVersion) ? "Você atualizou da " + fromVersion + " para a " + current : "Você está na versão " + current);
            titles.Children.Add(new TextBlock { Text = subtitle, FontSize = 13.5, Margin = new Thickness(0, 4, 0, 0), Foreground = (Brush)FindResource("Mute"), TextWrapping = TextWrapping.Wrap });
            Grid.SetColumn(titles, 1);
            head.Children.Add(titles);
            body.Children.Add(head);

            // ---- primeiros passos (só na primeira vez) ----
            if (first)
            {
                body.Children.Add(WelcomeSection("Primeiros passos"));
                body.Children.Add(WelcomeTip("\uE8D6", "Adicione suas músicas", "Clique em “Abrir arquivo(s)” ou arraste arquivos e pastas para dentro da janela."));
                body.Children.Add(WelcomeTip("\uE721", "Pesquise rápido", "Ctrl+F vai direto para a busca. Com addons instalados (Configurações → Addons), a busca também mostra músicas deles."));
                body.Children.Add(WelcomeTip("\uE8FD", "Fila inteligente", "O app aprende o que você ouve e completa a fila sozinho."));
                body.Children.Add(WelcomeTip("\uE713", "Do seu jeito", "Em Configurações: cor de destaque, Modo leve para PC fraco e atualizações automáticas."));
            }

            // ---- novidades ----
            body.Children.Add(WelcomeSection(all ? "Histórico de novidades" : "Novidades"));
            var list = new StackPanel();
            foreach (ChangeEntry entry in entries) list.Children.Add(WhatsNewVersionCard(entry));
            body.Children.Add(new ScrollViewer
            {
                MaxHeight = first ? 150 : 360, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Padding = new Thickness(0, 0, 10, 0), Content = list
            });

            // ---- botão ----
            Button go = BrandedButton(first ? "Começar" : "Entendi", true, false);
            go.IsDefault = true; go.IsCancel = true;
            go.HorizontalAlignment = HorizontalAlignment.Right; go.Margin = new Thickness(0, 24, 0, 0);
            body.Children.Add(go);

            Button closeX;
            Window win = NewBrandedWindow(540, body, out closeX);
            win.Title = T.Get(first ? "Bem-vindo" : "Novidades") + " · Azul Groove Music";
            go.Click += (a, b) => win.Close();
            win.ShowDialog();
        }
    }
}
