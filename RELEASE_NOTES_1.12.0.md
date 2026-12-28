# Azul Groove Music 1.12.0

## Addons com mais poder
- **Permissões**: o manifest declara o que usa em `usa` (`eventos`, `internet`, `links`). O app só libera o que foi declarado e mostra isso na confirmação, antes de instalar.
- **Eventos** (addons programa): o addon recebe `faixa`, `pausa`, `retomar` e `fim`, com título, artista, álbum, duração e posição (nunca o caminho do arquivo). Precisa de `usa: ["eventos"]`, `eventos: [...]` e a ação `evento`.
- **Páginas** (tipo `pagina`): o addon descreve a página em JSON (`titulo`, `texto`, `separador`, `link`, `buscar`, `lista`) e o app a mostra como uma aba em Configurações. Listas podem vir de um link https (`internet`); links só abrem com `links` e com a sua confirmação.
- **Loja** (tipo `loja`): a aba **Loja** em Configurações lista, procura e instala addons.
- **appMin**: versão mínima do app que o addon exige.

## Aparência e idiomas
- **Cores e temas**: o seletor agora mostra uma pré-visualização do fundo de cada tema, tem busca, marca o tema atual e ganhou os botões **Voltar ao padrão** e **Concluído**.
- **Menu de idiomas**: em vez de trocar de idioma a cada clique, abre uma lista com o idioma atual marcado, a opção **Automático** (idioma do Windows), a origem e a quantidade de frases de cada idioma e o botão **Atualizar idiomas**.

## Playlists automáticas pelo seu uso
O app cria e mantém sozinho, com as músicas da sua biblioteca e só neste computador:
- **Mix da sua semana**: o que você mais ouviu nos últimos 7 dias.
- **Seu momento do dia**: playlists dos dois horários em que você mais ouve (madrugada, manhã, tarde ou noite).
- **Mais de {artista}**: uma para cada um dos seus 3 artistas mais ouvidos.
- **Descobertas para você**: músicas dos seus artistas favoritos que você ainda não ouviu.

Ligue ou desligue tudo, ou cada tipo, em **Configurações → Biblioteca → Playlists automáticas** ou pelo botão **Playlists por uso** na página Playlists. Elas se atualizam sozinhas enquanto você ouve.

## Addons que controlam o app
- **Permissão `controle`**: o addon declara em `usa` e você aceita na confirmação. Com ela pode dar comandos ao app: `tocar`, `pausar`, `alternar`, `proxima`, `anterior`, `volume`, `mudo`, `pular`, `posicao`, `aleatorio`, `repetir`, `favoritar`, `buscar` e `mini`. A lista é fechada.
- **Programas** respondem a um evento com linhas `{"tipo":"comando",...}`; **páginas** ganharam o bloco `comando` (botão que só roda quando você clica).
- **Permissão `avisos`**: o programa pode mostrar um aviso curto (até 120 letras) na tela do app.
- **Segurança**: no máximo 10 comandos/avisos por addon a cada 10 segundos, só durante a resposta a um evento, e nenhum comando acessa arquivos ou outros programas.

## Capas salvas no Histórico
- A capa que o addon entrega na hora de **baixar** agora fica guardada no computador (`%AppData%\AzulGroove\capas`). Ela aparece no **Histórico**, na biblioteca e no player, mesmo sem internet.
- **Vídeos** sem capa: ao entrar no histórico (depois de 30 s tocando) o app tira uma imagem do próprio vídeo e guarda como capa.
- Músicas já baixadas antes continuam sem capa se não tiverem uma dentro do arquivo (só vídeos ganham a imagem automática); baixe de novo ou edite a capa em **Editar informações…**.

- Inglês e espanhol atualizados com os textos novos.

Veja os detalhes e exemplos em `ADDONS.md` e no repositório modelo (`modelo-addon/`).
