// Tela "Perguntas": busca instantânea, janelas (cadastrar / editar / excluir) e janela "Adicionar tópico".
(function () {
    const scriptAtual = document.currentScript;
    const urlTopico = scriptAtual ? scriptAtual.dataset.urlTopico : null;

    // ----- Filtros: qualquer mudança nos selects recarrega a lista -----
    const formFiltros = document.getElementById('formFiltros');
    if (formFiltros) {
        formFiltros.querySelectorAll('select').forEach(function (select) {
            select.addEventListener('change', function () { formFiltros.submit(); });
        });
    }

    // ----- Busca instantânea (filtra a lista que já está na página; também esconde grupos vazios) -----
    const busca = document.getElementById('busca');
    const linhas = document.querySelectorAll('.lista-perguntas .pergunta');
    const grupos = document.querySelectorAll('.grupo-topico');
    const semResultados = document.getElementById('semResultados');

    if (busca) {
        busca.addEventListener('keydown', function (ev) {
            if (ev.key === 'Enter') ev.preventDefault();   // Enter não recarrega a página
        });

        busca.addEventListener('input', function () {
            const termo = busca.value.trim().toLowerCase();
            let visiveis = 0;

            linhas.forEach(function (linha) {
                const combina = !termo || (linha.dataset.texto || '').includes(termo);
                linha.hidden = !combina;
                if (combina) visiveis++;
            });

            grupos.forEach(function (grupo) {
                const temVisivel = grupo.querySelector('.pergunta:not([hidden])') !== null;
                grupo.hidden = !temVisivel;
                if (termo && temVisivel) grupo.open = true;
            });

            if (semResultados) semResultados.hidden = visiveis !== 0 || linhas.length === 0;
        });
    }

    // ----- Janela de edição -----
    const modalEditar = document.getElementById('modalEditar');
    if (modalEditar) {
        modalEditar.addEventListener('show.bs.modal', function (ev) {
            const botao = ev.relatedTarget;
            if (!botao) return;   // reaberta depois da janela de tópico: mantém o que já estava digitado

            modalEditar.querySelector('[name="id"]').value = botao.dataset.id;
            modalEditar.querySelector('[name="novoTexto"]').value = botao.dataset.texto;
            modalEditar.querySelector('[name="motivo"]').value = '';
            modalEditar.querySelector('[name="idTopico"]').value = botao.dataset.topico || '';

            const marcados = (botao.dataset.checklists || '').split(',').filter(Boolean);
            modalEditar.querySelectorAll('input[name="idsChecklists"]').forEach(function (caixa) {
                caixa.checked = marcados.indexOf(caixa.value) !== -1;
            });
        });
    }

    // ----- Janela de exclusão -----
    const modalRemover = document.getElementById('modalRemover');
    if (modalRemover) {
        modalRemover.addEventListener('show.bs.modal', function (ev) {
            const botao = ev.relatedTarget;
            if (!botao) return;

            modalRemover.querySelector('[name="id"]').value = botao.dataset.id;
            modalRemover.querySelector('#removerTexto').textContent = botao.dataset.texto;

            const areaChecklists = modalRemover.querySelector('#removerChecklists');
            areaChecklists.replaceChildren();
            const nomes = (botao.dataset.nomes || '').split('|').filter(Boolean);

            if (!nomes.length) {
                const vazio = document.createElement('span');
                vazio.className = 'chips-rotulo';
                vazio.textContent = 'Nenhum checklist.';
                areaChecklists.append(vazio);
            } else {
                nomes.forEach(function (nome) {
                    const chip = document.createElement('span');
                    chip.className = 'chip';
                    chip.textContent = nome;
                    areaChecklists.append(chip);
                });
            }

            const desativar = botao.dataset.modo === 'desativar';
            modalRemover.querySelector('#removerDesativar').hidden = !desativar;
            modalRemover.querySelector('#removerExcluir').hidden = desativar;
            modalRemover.querySelector('#botaoConfirmarRemover').textContent = desativar ? 'Desativar' : 'Excluir';
        });
    }

    // ----- Janela "Adicionar tópico" -----
    const modalTopico = document.getElementById('modalTopico');
    if (!modalTopico) return;

    const campo = document.getElementById('novoTopicoNome');
    const mensagem = document.getElementById('topicoMensagem');
    const lista = document.getElementById('topicosExistentes');
    const vazio = document.getElementById('topicosVazio');
    const botaoCadastrar = document.getElementById('botaoCadastrarTopico');

    let janelaPai = null;      // janela (cadastrar/editar) que estava aberta quando o "+" foi clicado
    let selectDestino = null;  // lista de tópicos dessa janela, para já selecionar o tópico criado

    function dizer(texto, tipo) {
        mensagem.textContent = texto || '';
        mensagem.className = tipo === 'ok' ? 'texto-ok' : 'texto-erro';
        mensagem.hidden = !texto;
    }

    // O "+" das janelas fecha a janela atual, abre a de tópico e, ao voltar, reabre a anterior
    // (o que foi digitado na pergunta continua lá).
    document.querySelectorAll('.botao-novo-topico').forEach(function (botao) {
        botao.addEventListener('click', function () {
            const pai = botao.closest('.modal');
            janelaPai = pai;
            selectDestino = pai.querySelector('select.select-topico');

            pai.addEventListener('hidden.bs.modal', function () {
                bootstrap.Modal.getOrCreateInstance(modalTopico).show();
            }, { once: true });
            bootstrap.Modal.getOrCreateInstance(pai).hide();
        });
    });

    modalTopico.addEventListener('shown.bs.modal', function () { campo.focus(); });

    modalTopico.addEventListener('hidden.bs.modal', function () {
        campo.value = '';
        dizer('');
        if (janelaPai) {
            const pai = janelaPai;
            janelaPai = null;
            selectDestino = null;
            bootstrap.Modal.getOrCreateInstance(pai).show();
        }
    });

    campo.addEventListener('keydown', function (ev) {
        if (ev.key === 'Enter') { ev.preventDefault(); botaoCadastrar.click(); }
    });

    botaoCadastrar.addEventListener('click', async function () {
        const nome = campo.value.trim();
        if (!nome) { dizer('Digite o nome do tópico.', 'erro'); return; }

        const token = document.querySelector('input[name="__RequestVerificationToken"]');
        const dados = new FormData();
        dados.append('nome', nome);

        botaoCadastrar.disabled = true;
        try {
            const resposta = await fetch(urlTopico, {
                method: 'POST',
                headers: { 'RequestVerificationToken': token ? token.value : '' },
                body: dados,
                credentials: 'same-origin'
            });

            if (!resposta.ok) {
                dizer(resposta.status === 400 ? await resposta.text() : 'Não foi possível cadastrar o tópico.', 'erro');
                return;
            }

            const topico = await resposta.json();

            // Inclui o tópico em todas as listas de tópicos da página (se ainda não estiver)
            document.querySelectorAll('select.select-topico').forEach(function (select) {
                const existe = Array.prototype.some.call(select.options, function (o) { return o.value === topico.id; });
                if (!existe) {
                    const opcao = document.createElement('option');
                    opcao.value = topico.id;
                    opcao.textContent = topico.nome;
                    select.append(opcao);
                }
            });
            if (selectDestino) selectDestino.value = topico.id;

            // ... e na lista "Existentes" desta janela
            if (!topico.existente) {
                const item = document.createElement('li');
                item.dataset.id = topico.id;
                const texto = document.createElement('span');
                texto.textContent = topico.nome;
                const total = document.createElement('span');
                total.className = 'selo selo-neutro';
                total.textContent = '0';
                item.append(texto, total);
                lista.append(item);
                if (vazio) vazio.hidden = true;
            }

            campo.value = '';
            dizer(topico.existente ? 'Esse tópico já existe.' : 'Tópico cadastrado.', topico.existente ? 'erro' : 'ok');
        } catch (e) {
            dizer('Não foi possível cadastrar o tópico.', 'erro');
        } finally {
            botaoCadastrar.disabled = false;
        }
    });
})();
