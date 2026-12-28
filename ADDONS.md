# Addons do Azul Groove Music

Addons dão ao app novas fontes de música (buscar, ouvir na hora e baixar), no estilo dos addons do Stremio.
O app em si não tem nenhum código de YouTube nos addons: cada fonte vive em um repositório do GitHub.

## Instalar
Configurações → **Addons** → cole `usuario/repositorio` (ou `https://github.com/usuario/repositorio`) → Instalar.
Também dá para colar o **JSON** de um addon do tipo `json`, o endereço de um `.json` ou clicar em **Abrir arquivo…** e escolher o `manifest.json` no seu computador (também vale colar o caminho do arquivo). Se o addon for do tipo `programa`, o `.exe` precisa estar na mesma pasta do `manifest.json`; sem o GitHub para informar o hash, o app calcula o SHA-256 do programa e mostra na confirmação.

O app lê o último **Release** do repositório. O release precisa ter:
- `manifest.json`
- (tipo `programa`) o `.exe` citado em `executavel`. O app só instala se o GitHub informar o sha256 do arquivo e ele conferir.

Antes de instalar, o app mostra nome, autor, o que o addon faz e a origem. Dados ficam em `%AppData%\AzulGroove\addons\<id>\`.

## manifest.json
| Campo | Descrição |
|---|---|
| `id` | letras minúsculas, números e hífen (2 a 40) |
| `nome`, `versao`, `autor`, `descricao` | textos mostrados ao usuário (`versao` no formato 1.2.3) |
| `tipo` | `"programa"`, `"json"`, `"temas"`, `"idiomas"`, `"fila"`, `"loja"` ou `"pagina"` |
| `executavel` | (programa) nome do `.exe` anexado ao release |
| `argumentos` | (programa) argumentos fixos da linha de comando |
| `acoes` | (programa) `buscar`, `resolver`, `baixar`, `preparar` |
| `capa` | (qualquer tipo, opcional) foto/capa do addon no cartão de Configurações → Addons, dentro do próprio manifest: `"data:image/png;base64,..."` (png, jpeg ou webp). Use 256x256 e até uns 150 KB (o limite é 200 000 caracteres). O app nunca baixa a imagem da internet, então vale também para addons colados como JSON. Sem `capa`, o cartão mostra o selo colorido com a inicial. Veja **Capa do addon** abaixo |
| `sigla` | 2 a 3 letras mostradas quando o resultado não tem capa |
| `video` | `true` se o addon baixa vídeo (mostra o botão Vídeo) |
| `permissoes` | frases curtas mostradas na confirmação |
| `usa` | permissões que o addon pede: `eventos`, `internet`, `links`, `controle`, `avisos`. O app só libera o que está aqui e mostra na confirmação. Veja **Permissões** abaixo |
| `eventos` | (programa) quais eventos quer receber: `faixa`, `pausa`, `retomar`, `fim`. Exige `usa: ["eventos"]` e a ação `evento`. Veja **Eventos** abaixo |
| `appMin` | (qualquer tipo, opcional) versão mínima do app, como `"1.12.0"`. Se o app for mais antigo, a instalação explica o motivo |
| `pagina` | (pagina) `{"titulo","blocos":[...]}`. Veja a seção **Tipo "pagina"** |
| `buscar` | (json) `url` com `{q}`, `itens` (caminho da lista), `campos` (id, titulo, artista, duracao, capa, url) |
| `catalogos` | (programa) seções que o app mostra em **Início** e/ou **Recomendados**: `[{"id","nome","descricao","onde":["inicio","recomendados"],"personalizado":false}]` (máx. 8). Exige a ação `catalogo` |
| `importar` | (programa) cria um item no menu lateral com a página de importar links/playlists: `{"nome","titulo","dica","video":true}`. Exige as ações `importar` (e `testar`, para o botão Testar link) |
| `opcoes` | (programa) escolhas que o usuário faz em **Configurações → Addons** (máx. 6): `[{"id","nome","descricao","tipo","biblioteca","padrao","valores":[{"valor","nome"}]}]`. `tipo` é `escolha` (uma só, caixa de seleção; padrão) ou `multipla` (várias ligadas ao mesmo tempo, uma chave por valor; `padrao` lista os ligados separados por vírgula). `biblioteca: true` faz a opção aparecer também no botão **Fontes** da busca e em **Configurações → Fontes e sugestões de busca**. A opção `fonte`/`fontes` também dá o texto "Buscando em ..." |
| `temas` | (temas) lista de temas de cores, até 40: `[{"id","nome","cor1","cor2","fundo","escuro"}]`. Veja a seção **Tipo "temas"** |
| `loja` | (loja) a lista de addons que a aba **Loja** mostra: `{"titulo","indice","addons":[...]}`. Veja a seção **Tipo "loja"** |
| `idiomas` | (idiomas) lista de idiomas da interface, até 5: `[{"codigo","nome","versao","textos":{"texto em português":"tradução"}}]`. Veja a seção **Tipo "idiomas"** |
| `plataformas` | (programa) para addons que entregam faixas de mais de uma plataforma: `[{"host":"soundcloud.com","nome":"SoundCloud","sigla":"SC","video":false}]`. O app reconhece a plataforma pelo endereço (`url`) de cada resultado e usa esse nome, sigla, pasta de download e botão Vídeo (`video` vazio = igual ao addon) |

## Capa do addon
Para colocar uma foto no cartão do addon, converta a imagem (quadrada, de preferência 256x256) para texto e cole no campo `capa` do `manifest.json`. No PowerShell, dentro da pasta da imagem:

```
"data:image/png;base64," + [Convert]::ToBase64String([IO.File]::ReadAllBytes("capa.png")) | Set-Clipboard
```
(para `.jpg` use `data:image/jpeg;base64,`; para `.webp`, `data:image/webp;base64,`). Depois é só colar entre aspas: `"capa": "data:image/png;base64,iVBOR..."`. O cartão fica com a capa em 72 px, com cantos arredondados; se a imagem não abrir, aparece o selo normal.

## Tipo "programa" (protocolo)
O app abre o `.exe` **uma vez por pedido**, envia **uma linha JSON** pela entrada padrão e lê a saída padrão (**uma linha JSON por evento**, em UTF-8). Variável de ambiente: `AZUL_GROOVE_ADDON_DIR` (pasta do addon).

Pedidos (se o manifest tem `opcoes`, **todo** pedido traz também `"config":{"id da opção":"valor escolhido"}`, por exemplo `"config":{"fonte":"soundcloud"}`):
```
{"acao":"buscar","q":"texto","limite":10}
{"acao":"resolver","url":"https://...","id":"..."}
{"acao":"baixar","url":"https://...","id":"...","titulo":"...","modo":"audio|video","pasta":"C:\\...\\Audio\\Nome"}
{"acao":"preparar"}
{"acao":"catalogo","id":"emalta","limite":24,"sementes":["Artista músicas"]}   // sementes: só nos catálogos "personalizado"
{"acao":"importar","links":["https://..."],"modo":"audio|video","pasta":"C:\\...\\Audio"}
{"acao":"testar","url":"https://..."}
{"acao":"evento","evento":"faixa","titulo":"...","artista":"...","album":"...","duracao":215,"posicao":0,"video":false}   // só com a permissão "eventos" (veja **Eventos**)
```
Eventos de saída:
```
{"tipo":"resultado","id":"...","titulo":"...","artista":"...","duracao":215,"capa":"https://...","url":"https://..."}   // buscar (url precisa ser http/https)
{"tipo":"stream","url":"https://..."}        // resolver: endereço direto do áudio
{"tipo":"progresso","pct":42,"texto":""}     // baixar/preparar
{"tipo":"arquivo","caminho":"C:\\...\\musica.mp3"}   // baixar: o arquivo precisa estar dentro de "pasta"
{"tipo":"resultado",...}                     // catalogo: mesmos campos do buscar
{"tipo":"log","texto":"..."}                 // importar/testar: linha mostrada no log da página
{"tipo":"playlist","nome":"...","arquivos":["C:\\...\\a.mp3"]}   // importar: uma por link; os arquivos precisam estar dentro de "pasta"
{"tipo":"erro","mensagem":"..."}
{"tipo":"fim"}                               // sempre por último, com código de saída 0
```
`duracao` pode ser número (segundos) ou texto (`3:35`).

## Sugestões de pesquisa
Se o manifest tem a ação `sugerir`, o app pede sugestões enquanto o usuário digita na busca (a partir de 2 letras, mostradas junto das buscas recentes e da biblioteca). Pedido: `{"acao":"sugerir","q":"texto"}`. Resposta: uma linha `{"tipo":"sugestao","texto":"..."}` por sugestão (até 8) e `{"tipo":"fim"}`. Quem decide de onde vêm (Google, YouTube...) é o addon; o texto digitado só é enviado se o addon tiver essa ação ligada.

## Opções do addon (ex.: fontes de busca)
O addon declara `opcoes` no manifest e o app mostra uma caixa de seleção para cada uma no cartão do addon (Configurações → Addons). A escolha vale na hora, fica salva em `%AppData%\\AzulGroove\\addons\\<id>\\addon.json` e continua depois de atualizar o addon. Ela vai para o programa no campo `config` de cada pedido; o programa deve ter um comportamento padrão caso o campo não venha. Trocar a opção refaz a busca (o cache da busca considera a escolha).
Exemplo do addon yt-dlp: opção `fontes` (múltipla) com `youtube`, `ytmusic` e `soundcloud`, e opção `sugestoes` (`youtube`, `google` ou `nenhuma`). Como o resultado pode ser de uma plataforma diferente da do addon, o manifest lista `plataformas` e o app mostra o nome certo (ex.: SoundCloud) em cada faixa.

## Menus que o addon traz para o app
- **Catálogos:** o app cria uma seção para cada item de `catalogos` (com botão Atualizar) e pede a lista ao addon (`catalogo`) quando você abre a página. Em seções `"personalizado": true` o app só envia `sementes` (os artistas que você mais ouve e seus gostos, já como termos de busca) depois que você clicar em Atualizar pela primeira vez.
- **Importar:** o app cria um item no menu lateral (com o `nome` do manifest) e uma página com caixa de links, escolha de áudio/vídeo, Testar link, Sincronizar, Cancelar e log. Cada `playlist` devolvida entra na biblioteca e vira (ou atualiza) uma playlist do app.
- Se você desligar ou remover o addon, o item de menu e as seções somem.

## Tipo "json"
Não roda programa nenhum. O app faz um GET em `buscar.url` (trocando `{q}`), acha a lista em `buscar.itens` e monta cada resultado pelos `campos`
(caminhos com ponto, ex.: `artista.nome`). O campo `url` precisa ser um link direto de áudio: é o que toca e o que baixa. Veja `exemplos/addon-json-exemplo.json` no projeto do addon.

## Tipo "temas"
Só muda as cores do app: não roda programa, não acessa a internet e não aparece na busca. Cada item de `temas`:

| Campo | O que é |
|---|---|
| `id` | letras minúsculas, números e hífen (até 30); não repete dentro do addon |
| `nome` | nome mostrado no app (até 30 letras) |
| `cor1` | destaque principal (`#RRGGBB`): botões, barras, chaves |
| `cor2` | destaque claro (`#RRGGBB`): letras de destaque e brilhos |
| `fundo` | (opcional) `#RRGGBB` que dá o tom do fundo; sem ele vale a `cor1`. Só o matiz e a saturação são usados |
| `escuro` | (opcional) de 0,2 a 1: menor = fundo mais escuro; 1 = fundo normal |

Os temas aparecem em **Configurações → Aparência → Cor de destaque**. Se o addon for desligado ou removido enquanto o tema está em uso, o app volta para a cor de destaque normal.

## Tipo "idiomas"
Só traduz os textos do app: não roda programa, não acessa a internet e não aparece na busca. O addon traz a tradução dentro do próprio `manifest.json` (igual aos temas), então funciona offline e dá para instalar colando o JSON. Cada item de `idiomas`:

| Campo | O que é |
|---|---|
| `codigo` | código do idioma em letras minúsculas: `fr`, `de`, `it`, `es-mx`... (2 a 3 letras, com região opcional). Não vale `pt`: o português é o idioma base do app |
| `nome` | nome mostrado no botão de idioma (até 30 letras), na língua dele: `Français` |
| `versao` | número inteiro (1, 2, 3...). **Suba a cada correção**: entre o idioma embutido no app, o baixado do GitHub (`idiomas.zip`) e o do addon, vale o de maior versão |
| `textos` | as traduções: `"texto em português": "tradução"`. Mesmo formato dos arquivos `en.json` e `es.json` (veja `LEIAME-IDIOMAS.md`): mantenha os mesmos `{0}`, `{1}`... e `\n` da chave; texto que faltar aparece em português. Até 5000 textos por idioma |

O idioma do addon entra no botão de idioma em **Configurações → Idioma** (junto de Português, English e Español) e também é escolhido sozinho se o Windows estiver nesse idioma e você nunca tiver escolhido outro. Se o addon for desligado ou removido enquanto o idioma está em uso, o app volta para o português; ao ligar ou instalar de novo, o idioma volta na hora. O limite do `manifest.json` é 256 KB (cabem uns 2500 textos de tamanho médio).

Para criar outro idioma: copie `idiomas/en.json` do projeto, traduza os valores, ponha o resultado em `textos` de um manifest novo (com `tipo: "idiomas"`) e instale colando o JSON ou por **Abrir arquivo…**. O addon de exemplo é o `idioma-frances` (Français).

## Tipo "fila" (extras da fila inteligente)
Não roda programa próprio e não aparece na busca: só traz **opções** para a fila inteligente. O motor fica no app e usa os seus **outros addons** (os que têm as ações `buscar` e `baixar`, ou `buscar` e `resolver` no modo "ouvir sem baixar") para achar, baixar e abrir as músicas novas. Sem um addon assim ligado, nada acontece. As opções (`opcoes`, até 6, só de escolha única, mesmo formato do tipo programa) são reconhecidas pelo `id`; as outras são ignoradas:

| `id` | Valores | O que faz |
|---|---|---|
| `lote` | número (`0` = desligado) | quantas músicas novas baixar de uma vez, sem mexer na fila (vão para `Audio\Automatico` e para ★ Músicas automáticas) |
| `intervalo` | minutos (15 a 1440) | de quanto em quanto tempo roda um lote (o primeiro, uns 2 minutos depois de abrir o app) |
| `precarregar` | número (`0` = desligado) | quantas músicas novas ficam prontas na frente da fila (repostas a cada troca de faixa) |
| `modo` | `baixar` ou `stream` | pré-carregar baixando antes ou só deixando o endereço do áudio pronto (toca pela internet, sem baixar) |
| `limite` | número de arquivos | o lote e o pré-carregamento (modo baixar) param quando `Audio\Automatico` chega a esse total |
| `porartista` | número | máximo de músicas do mesmo artista por lote ou rodada |

As músicas novas são buscadas com os seus artistas e estilos favoritos como termos de busca (os mesmos das seções personalizadas), pulam o que você já tem, o que a fila inteligente já sugeriu, o que você bloqueou, vinhetas curtas (menos de 45 s) e mixes longos (mais de 10 min). O lote nunca entra sozinho na fila. O addon de exemplo é o `fila-inteligente-extra`.

## Tipo "loja" (loja de addons)
Não roda programa, não busca e não baixa nada sozinho: só traz uma **lista de addons** para você instalar com um toque. Com um addon de loja ligado, aparece a aba **Loja** em Configurações (ela some quando o addon é desligado ou removido). A aba deixa procurar e mostra, em cada addon, se já está instalado ou se tem versão nova. A loja inteira (lista, textos e título) vem do addon; o app só mostra a aba.

Instalar pela loja é o mesmo caminho de sempre: o app lê o `manifest.json` de verdade do addon, mostra nome, autor, o que ele faz e a origem, e só instala depois do seu OK. A lista é só a vitrine; ela não consegue instalar nada escondido nem mudar o que o addon diz que faz.

Campos de `loja`:

| Campo | O que é |
|---|---|
| `titulo` | (opcional) nome da loja, até 60 letras |
| `indice` | (opcional) link **https** de um JSON com a lista (formato abaixo). O app baixa a lista ao abrir a loja, então dá para acrescentar addons **sem lançar o addon da loja de novo**. Se não houver internet, vale a última lista que deu certo; se nunca deu, vale `addons` |
| `addons` | lista que vai dentro do próprio manifest (funciona offline e quando o addon é instalado colando o JSON). Pelo menos um item aqui ou um `indice`. Até 200 |

Cada item da lista (em `addons` e no JSON do `indice`):

| Campo | O que é |
|---|---|
| `id` | o mesmo `id` do manifest do addon (letras minúsculas, números e hífen) |
| `nome` | nome mostrado (até 60 letras) |
| `descricao`, `autor` | textos mostrados no cartão (até 300 e 60 letras) |
| `repo` | `usuario/repositorio` do GitHub: o app instala o último release dele. Use `repo` **ou** `url` |
| `url` | alternativa ao `repo`: link **https** de um `manifest.json` (só para addons que não são do tipo `programa`) |
| `versao` | (opcional, 1.2.3) permite mostrar "Atualização disponível" quando for maior que a instalada |
| `tipo` | (opcional) `programa`, `json`, `temas`, `idiomas`, `fila` ou `loja`: só muda o selo do cartão |
| `tags` | (opcional) até 5 palavras curtas; também entram na busca da loja |

O JSON do `indice` pode ser `{"titulo":"...","addons":[ ... ]}` ou só a lista `[ ... ]`. Itens inválidos são ignorados (e anotados no log do app). Se dois itens tiverem o mesmo `id`, vale o primeiro. Um addon que já está instalado e veio de outra origem não é trocado: o app avisa e pede para remover antes. O addon de exemplo é o `loja-addons`.

## Permissões (`usa`)
Um addon só pode usar o que declarou em `usa`, e a tela de confirmação lista tudo isso antes de instalar. Permissões desconhecidas fazem o app recusar o manifest.

| Permissão | O que libera |
|---|---|
| `eventos` | (programa) recebe o que está tocando quando a música muda, pausa, retoma ou termina |
| `internet` | (pagina) uma lista pode ser baixada de um link https (`fonte`) |
| `links` | (pagina) botões e itens podem abrir links no navegador, sempre depois de o usuário confirmar |
| `controle` | (programa e pagina) pode controlar o player e o app com a lista fechada de **comandos** (veja **Comandos**). O programa precisa também de `eventos`; a página usa blocos `comando` |
| `avisos` | (programa) pode mostrar um aviso curto na tela do app, em resposta a um evento. Precisa também de `eventos` |

Programas continuam com as mesmas permissões do usuário do Windows (veja **Segurança**); `usa` não substitui isso, ele só controla o que o **app** entrega ao addon.

## Eventos (programa)
Para receber eventos, o manifest declara `"usa": ["eventos"]`, `"eventos": ["faixa","fim"]` (a escolha de quais) e `"acoes": [..., "evento"]`. Para cada evento o app roda o programa uma vez, como nas outras ações, e o programa responde `{"tipo":"fim"}` e sai (até 10 s). Um evento de cada vez por addon; se o programa estiver lento, eventos antigos são descartados. Erros nunca afetam a música.

Pedido (uma linha em stdin):
```json
{"acao":"evento","evento":"faixa","titulo":"...","artista":"...","album":"...","duracao":215,"posicao":0,"video":false}
```
| Evento | Quando |
|---|---|
| `faixa` | uma faixa começou |
| `pausa` / `retomar` | o usuário pausou ou continuou (o começo da faixa não conta como `retomar`) |
| `fim` | a faixa acabou sozinha |

O app nunca manda o caminho do arquivo. `duracao` e `posicao` são em segundos.

## Comandos (`controle`) e avisos (`avisos`)
Com a permissão `controle` (que aparece na confirmação, antes de instalar) o addon pode mandar o app fazer algo. A lista é **fechada**: o app só executa estes comandos e ignora qualquer outro.

| Comando | `valor` | O que faz |
|---|---|---|
| `tocar` / `pausar` / `alternar` | | toca, pausa ou alterna tocar/pausar |
| `proxima` / `anterior` | | troca de música |
| `volume` | 0 a 100 | ajusta o volume (e sai do mudo) |
| `mudo` | | liga ou desliga o mudo |
| `pular` | -300 a 300 | pula esses segundos na música |
| `posicao` | 0 a 100 | vai para essa porcentagem da música |
| `aleatorio` / `repetir` | | alterna aleatório / repetir |
| `favoritar` | | favorita a música que está tocando |
| `buscar` | texto (até 100 letras) | procura a frase no app |
| `mini` | | abre ou fecha o mini player |

**Programa:** em resposta a um evento (veja **Eventos**) o programa pode escrever, antes do `fim`, linhas como:
```json
{"tipo":"comando","comando":"pausar"}
{"tipo":"comando","comando":"volume","valor":"30"}
{"tipo":"aviso","texto":"Boa música!"}
```
O manifest precisa de `"usa": ["eventos","controle","avisos"]` (só o que for usar), `eventos: [...]` e a ação `evento`. O texto de `aviso` tem até 120 letras e aparece com o nome do addon na frente. Cada addon pode dar no máximo **10 comandos/avisos a cada 10 segundos** (o resto é ignorado), para um addon com erro não ficar pulando música sem parar. Comandos e avisos só valem **durante a resposta a um evento**: o app nunca deixa o addon mandar nada por conta própria.

**Página:** com `controle` a página pode ter blocos `comando`, que viram botões e só rodam quando o usuário clica:
```json
{ "tipo": "comando", "texto": "Próxima música", "comando": "proxima" }
{ "tipo": "comando", "texto": "Volume em 30%", "comando": "volume", "valor": "30" }
```

Estas permissões não dão acesso a arquivos, ao caminho das músicas, ao teclado nem a outros programas. Programas continuam com as mesmas permissões do usuário do Windows (veja **Segurança**).

## Tipo "pagina"
O addon descreve uma página e o app a mostra como uma aba em **Configurações** (uma aba por addon de página ligado). Não roda programa.
```json
{
  "id": "minha-pagina", "nome": "Minha página", "versao": "1.0.0", "autor": "voce",
  "descricao": "Uma página com dicas e uma lista.", "tipo": "pagina",
  "usa": ["internet", "links"],
  "pagina": {
    "titulo": "Dicas",
    "blocos": [
      { "tipo": "titulo", "texto": "Bem-vindo" },
      { "tipo": "texto", "texto": "Um parágrafo de texto." },
      { "tipo": "separador" },
      { "tipo": "buscar", "texto": "Procurar rock", "buscar": "rock" },
      { "tipo": "link", "texto": "Abrir o site", "link": "https://exemplo.com" },
      { "tipo": "lista", "fonte": "https://exemplo.com/lista.json", "caminho": "dados.itens" },
      { "tipo": "lista", "itens": [ { "titulo": "Item fixo", "texto": "Descrição", "buscar": "jazz" } ] }
    ]
  }
}
```
| Bloco | Campos | Observações |
|---|---|---|
| `titulo` | `texto` | subtítulo em destaque |
| `texto` | `texto` | até 600 letras |
| `separador` | | linha divisória |
| `buscar` | `texto`, `buscar` | botão que procura a frase no app |
| `link` | `texto`, `link` | botão que abre um link https; exige `links` |
| `comando` | `texto`, `comando`, `valor` | botão que controla o app ao clicar; exige `controle`. Veja **Comandos** |
| `lista` | `itens` **ou** `fonte` (+ `caminho`) | até 50 itens. Cada item: `titulo` (obrigatório), `texto`, `buscar`, `link`. A `fonte` é um link https que devolve uma lista de objetos com esses mesmos campos (`caminho` diz onde ela está, como `dados.itens`); exige `internet`. Links de itens exigem `links` |

Limites: título da página até 30 letras, até 60 blocos. Links sempre pedem confirmação mostrando o endereço (domínio).

## Segurança
- Addons do tipo `programa` rodam com as mesmas permissões do seu usuário do Windows: instale só de quem você confia.
- O app confere o sha256 do `.exe` informado pelo GitHub e só baixa arquivos do mesmo repositório.
- O programa roda em processo separado (nunca dentro do app) e só quando você busca, ouve ou baixa.
- Páginas só mostram o que o manifest descreve; listas vindas da internet só trazem texto, e links e buscas só acontecem quando o usuário clica.
- Comandos e avisos só existem se o addon declarou `controle` ou `avisos` e você aceitou na confirmação. A lista de comandos é fechada, tem limite de ritmo e nenhum comando mexe em arquivos ou configurações de segurança.
- Uma loja só lista: cada addon continua passando pela confirmação (nome, autor, o que faz e origem) e, se for programa, pela conferência do sha256. Instale lojas só de quem você confia, porque quem controla a lista decide o que aparece nela.

## Instalar sem GitHub (arquivos do seu computador)
Em **Configurações → Addons** dá para instalar de três jeitos locais, sem consultar o GitHub:
- **Abrir arquivo…**: marque o `.exe` e o `.json` do addon juntos (ou só um deles, ou um `.zip` com os dois). O que faltar é procurado na mesma pasta.
- **Abrir pasta**: abre `%AppData%\AzulGroove\addons-novo`. Solte lá o `.exe` e o `.json` (ou o `.zip`) e volte para a janela de Addons: o app mostra a confirmação e instala sozinho, e depois esvazia a pasta.
- Colar no campo o caminho de uma pasta, de um `.exe`, de um `.json` ou de um `.zip`.
O app calcula o SHA-256 do `.exe` e mostra na confirmação. Um addon local não é atualizado pelo GitHub: para atualizar, instale os arquivos novos do mesmo jeito.
