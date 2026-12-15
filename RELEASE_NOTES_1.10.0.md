## Novidades da 1.10.0

- Novo: as Configurações ganharam uma barra lateral com ícones no lugar das abas horizontais, um cabeçalho com selo e cartões de opções mais arredondados e com degradê suave
- Novo: a janela de Addons foi refeita. Há um cartão para instalar (com exemplo no campo e botões Abrir arquivo e Instalar), um resumo de quantos addons estão instalados e ligados, e um cartão para cada addon com selo colorido, versão, tipo (Programa, Temas ou JSON), autor, descrição e opções
- Melhoria: ao desligar um addon, o cartão dele fica esmaecido na hora e ganha a etiqueta Desligado, sem recarregar a lista
- Melhoria: os botões Procurar atualização e Remover agora têm ícone, e as mensagens de instalação aparecem numa caixa própria (em vermelho quando dá erro)
- Melhoria: a janela Fontes e sugestões de busca ganhou o mesmo visual, com um cartão por addon
- Melhoria: as janelas de Addons rolam inteiras em telas pequenas, sem cortar a lista
- Melhoria: o cartão Gerenciar addons nas Configurações ganhou um selo com ícone
- Textos novos traduzidos para inglês e espanhol
- Licença (EULA) atualizada: nova seção sobre Addons e conteúdo de terceiros no lugar da seção sobre YouTube, e yt-dlp e FFmpeg saíram da lista de componentes, porque o app não os traz mais
- Licença: o foro para resolver disputas passou a ser o de São Paulo/SP
- Novo: ao abrir o app depois de uma atualização em que a licença mudou, aparece um aviso com o que mudou e o botão Ler a licença
- Correção: a janela de boas-vindas e as de novidades, addons e atualização não ficam mais por cima da barra de tarefas nem coladas no topo: elas cabem na área útil da tela e rolam quando faltar espaço
- Melhoria: o app agora procura atualização sempre que abre (o interruptor Buscar atualizações ao abrir saiu das Configurações)
- Novo: o ícone do app aparece na página Sobre
- Créditos: saíram o FFmpeg e a frase sobre baixar conteúdo, porque o app não baixa nada
- Novo: addons do tipo Idiomas. Um addon pode trazer uma tradução inteira do app (por exemplo, o Français) dentro do manifest.json: o idioma aparece no botão de Configurações → Idioma, funciona offline e some quando o addon é desligado ou removido
- Novo: addons do tipo Fila inteligente. Um addon (por exemplo, o Fila inteligente+) traz opções que o app usa com os seus outros addons: baixar em lote de tempos em tempos (10 a 100 músicas, a cada 30 min a 12 h) e pré-carregar músicas novas na frente da fila (baixando antes ou só deixando o áudio pronto para ouvir sem baixar), com limite de músicas automáticas e máximo por artista
- Novo: capa nos addons. O manifest pode trazer o campo capa (uma imagem em base64 dentro do próprio manifest) e o cartão do addon em Configurações → Addons mostra a foto no lugar do selo com a inicial
