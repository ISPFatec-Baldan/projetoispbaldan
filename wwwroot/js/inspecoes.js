// Tela da inspeção: filtro das respostas, formulário estilo Google Forms, cache no navegador e finalização em lote.
(function () {
    // ----- Filtro: Todas | Não conformes | Sem resposta -----
    const chips = document.querySelectorAll('#filtroRespostas button');
    const linhas = document.querySelectorAll('.resposta-linha');
    const grupos = document.querySelectorAll('.grupo-resposta');
    let filtroAtual = 'todas';

    function aplicarFiltro(filtro) {
        filtroAtual = filtro;
        linhas.forEach(function (linha) {
            const estado = linha.dataset.estado;
            linha.hidden = !(filtro === 'todas' || estado === filtro);
        });
        grupos.forEach(function (grupo) {
            grupo.hidden = grupo.querySelector('.resposta-linha:not([hidden])') === null;
        });
    }

    chips.forEach(function (chip) {
        chip.addEventListener('click', function () {
            chips.forEach(function (c) { c.setAttribute('aria-pressed', 'false'); });
            chip.setAttribute('aria-pressed', 'true');
            aplicarFiltro(chip.dataset.filtro);
        });
    });

    // ----- Formulário estilo Google Forms + cache no navegador (localStorage) -----
    const container = document.getElementById('formularioInspecao');
    if (!container) return;

    const idInspecao = container.dataset.inspecaoId;
    const emAndamento = container.dataset.emAndamento === 'true';
    const chaveCache = 'isp_rascunho_' + idInspecao;

    if (!emAndamento) {
        try { localStorage.removeItem(chaveCache); } catch (_) { }
        return;
    }

    // Limpa rascunho ao cancelar/excluir
    document.querySelectorAll('form[data-limpar-rascunho="true"]').forEach(function (f) {
        f.addEventListener('submit', function () {
            try { localStorage.removeItem(chaveCache); } catch (_) { }
        });
    });

    const resumoEl = document.getElementById('resumoInspecao');
    const totalPerguntas = resumoEl ? parseInt(resumoEl.dataset.total || '0', 10) : 0;
    const kpiRespondidas = document.getElementById('kpiRespondidas');
    const kpiConformes = document.getElementById('kpiConformes');
    const kpiNaoConformes = document.getElementById('kpiNaoConformes');
    const kpiNaoAplicaveis = document.getElementById('kpiNaoAplicaveis');
    const kpiTaxa = document.getElementById('kpiTaxa');
    const alertaValidacao = document.getElementById('alertaValidacao');

    function lerCache() {
        try {
            const bruto = localStorage.getItem(chaveCache);
            return bruto ? JSON.parse(bruto) : {};
        } catch (_) {
            return {};
        }
    }

    function gravarCache(dados) {
        try {
            localStorage.setItem(chaveCache, JSON.stringify(dados));
        } catch (_) {
            // Se exceder a cota do localStorage com prévias de imagem, salva sem as miniaturas
            try {
                const enxuto = {};
                Object.keys(dados).forEach(function (k) {
                    const item = Object.assign({}, dados[k]);
                    delete item.previewDataUrl;
                    enxuto[k] = item;
                });
                localStorage.setItem(chaveCache, JSON.stringify(enxuto));
            } catch (_) { }
        }
    }

    function obterRespostaSelecionada(linha) {
        const marcado = linha.querySelector('input[type="radio"]:checked');
        return marcado ? marcado.value : '';
    }

    function atualizarVisibilidadeLinha(linha) {
        const resp = obterRespostaSelecionada(linha);
        const blocoNc = linha.querySelector('.bloco-nc');
        const ehNc = resp === 'Não conforme';

        if (blocoNc) blocoNc.hidden = !ehNc;

        if (!resp) linha.dataset.estado = 'pendente';
        else if (ehNc) linha.dataset.estado = 'nc';
        else linha.dataset.estado = 'ok';
    }

    function atualizarResumo() {
        let respondidas = 0, conformes = 0, nc = 0, na = 0;

        grupos.forEach(function (grupo) {
            const itens = grupo.querySelectorAll('.resposta-formulario');
            let respGrupo = 0;
            itens.forEach(function (linha) {
                const resp = obterRespostaSelecionada(linha);
                if (!resp) return;
                respGrupo++;
                respondidas++;
                if (resp === 'Conforme') conformes++;
                else if (resp === 'Não conforme') nc++;
                else na++;
            });
            const badge = grupo.querySelector('.grupo-progresso');
            if (badge) badge.textContent = respGrupo + '/' + itens.length;
        });

        if (kpiRespondidas) kpiRespondidas.textContent = respondidas + '/' + totalPerguntas;
        if (kpiConformes) kpiConformes.textContent = String(conformes);
        if (kpiNaoConformes) {
            kpiNaoConformes.textContent = String(nc);
            kpiNaoConformes.classList.toggle('perigo', nc > 0);
        }
        if (kpiNaoAplicaveis) kpiNaoAplicaveis.textContent = String(na);
        if (kpiTaxa) {
            const base = conformes + nc;
            kpiTaxa.textContent = base === 0 ? '—' : Math.round(conformes * 100 / base) + '%';
        }
    }

    function salvarEstadoNoCache(rascunho) {
        const dados = rascunho || lerCache();
        container.querySelectorAll('.resposta-formulario').forEach(function (linha) {
            const idItem = linha.dataset.item;
            const resp = obterRespostaSelecionada(linha);
            if (!resp) {
                delete dados[idItem];
                return;
            }
            const atual = dados[idItem] || {};
            dados[idItem] = {
                resposta: resp,
                observacoes: linha.querySelector('.nc-obs')?.value || '',
                urlFoto: linha.querySelector('.nc-foto-url')?.value || '',
                fotoCaminho: linha.querySelector('.nc-foto-caminho')?.value || '',
                previewDataUrl: atual.previewDataUrl || ''
            };
        });
        gravarCache(dados);
    }

    function comprimirImagem(arquivo, callback) {
        const reader = new FileReader();
        reader.onload = function (ev) {
            const img = new Image();
            img.onload = function () {
                const max = 480;
                const escala = Math.min(1, max / Math.max(img.width, img.height));
                const canvas = document.createElement('canvas');
                canvas.width = Math.round(img.width * escala);
                canvas.height = Math.round(img.height * escala);
                const ctx = canvas.getContext('2d');
                ctx.drawImage(img, 0, 0, canvas.width, canvas.height);
                callback(canvas.toDataURL('image/jpeg', 0.65));
            };
            img.onerror = function () { callback(''); };
            img.src = ev.target.result;
        };
        reader.onerror = function () { callback(''); };
        reader.readAsDataURL(arquivo);
    }

    // Restaura rascunho salvo no navegador
    const rascunhoInicial = lerCache();
    container.querySelectorAll('.resposta-formulario').forEach(function (linha) {
        const idItem = linha.dataset.item;
        const salvo = rascunhoInicial[idItem];
        if (salvo) {
            if (salvo.resposta) {
                const radio = linha.querySelector('input[type="radio"][value="' + salvo.resposta + '"]');
                if (radio) radio.checked = true;
            }
            const obs = linha.querySelector('.nc-obs');
            if (obs && typeof salvo.observacoes === 'string') obs.value = salvo.observacoes;

            const url = linha.querySelector('.nc-foto-url');
            if (url && typeof salvo.urlFoto === 'string') url.value = salvo.urlFoto;

            const caminho = linha.querySelector('.nc-foto-caminho');
            if (caminho && typeof salvo.fotoCaminho === 'string') caminho.value = salvo.fotoCaminho;

            const statusFoto = linha.querySelector('.nc-foto-status');
            const nomeFoto = linha.querySelector('.nc-foto-nome');
            if (salvo.fotoCaminho && statusFoto && nomeFoto) {
                nomeFoto.textContent = salvo.fotoCaminho;
                statusFoto.hidden = false;
            }

            const preview = linha.querySelector('.nc-foto-preview');
            if (preview && salvo.previewDataUrl) {
                preview.src = salvo.previewDataUrl;
                preview.hidden = false;
            }
        }
        atualizarVisibilidadeLinha(linha);

        // Eventos por pergunta
        linha.querySelectorAll('input[type="radio"]').forEach(function (radio) {
            radio.addEventListener('change', function () {
                linha.classList.remove('resposta-erro');
                if (alertaValidacao) alertaValidacao.hidden = true;
                atualizarVisibilidadeLinha(linha);
                atualizarResumo();
                salvarEstadoNoCache();
                if (filtroAtual !== 'todas') aplicarFiltro(filtroAtual);
            });
        });

        const obsEl = linha.querySelector('.nc-obs');
        if (obsEl) {
            obsEl.addEventListener('input', function () {
                salvarEstadoNoCache();
            });
        }

        const urlEl = linha.querySelector('.nc-foto-url');
        if (urlEl) {
            urlEl.addEventListener('input', function () {
                linha.classList.remove('resposta-erro');
                if (alertaValidacao) alertaValidacao.hidden = true;
                salvarEstadoNoCache();
            });
        }

        const fileEl = linha.querySelector('.nc-foto-arquivo');
        if (fileEl) {
            fileEl.addEventListener('change', function () {
                const arquivo = fileEl.files && fileEl.files[0];
                if (!arquivo) return;

                linha.classList.remove('resposta-erro');
                if (alertaValidacao) alertaValidacao.hidden = true;

                const caminhoEl = linha.querySelector('.nc-foto-caminho');
                const statusEl = linha.querySelector('.nc-foto-status');
                const nomeEl = linha.querySelector('.nc-foto-nome');
                const previewEl = linha.querySelector('.nc-foto-preview');

                if (caminhoEl) caminhoEl.value = arquivo.name;
                if (nomeEl) nomeEl.textContent = arquivo.name;
                if (statusEl) statusEl.hidden = false;

                comprimirImagem(arquivo, function (dataUrl) {
                    if (previewEl && dataUrl) {
                        previewEl.src = dataUrl;
                        previewEl.hidden = false;
                    }
                    const dados = lerCache();
                    dados[idItem] = dados[idItem] || {};
                    dados[idItem].previewDataUrl = dataUrl;
                    salvarEstadoNoCache(dados);
                });
            });
        }
    });

    atualizarResumo();

    // ----- Envio em lote ao clicar em "Finalizar inspeção" -----
    const formFinalizar = document.getElementById('formFinalizar');
    const campoJson = document.getElementById('respostasJson');

    function mostrarErro(mensagem, linhaAlvo) {
        if (alertaValidacao) {
            alertaValidacao.textContent = mensagem;
            alertaValidacao.hidden = false;
        }
        if (linhaAlvo) {
            linhaAlvo.classList.add('resposta-erro');
            const detalhes = linhaAlvo.closest('details');
            if (detalhes) detalhes.open = true;
            linhaAlvo.scrollIntoView({ behavior: 'smooth', block: 'center' });
        }
    }

    if (formFinalizar && campoJson) {
        formFinalizar.addEventListener('submit', function (ev) {
            container.querySelectorAll('.resposta-erro').forEach(function (el) {
                el.classList.remove('resposta-erro');
            });
            if (alertaValidacao) alertaValidacao.hidden = true;

            const itens = [];
            let linhaFaltando = null;
            let mensagemErro = '';

            container.querySelectorAll('.resposta-formulario').forEach(function (linha) {
                const idItem = linha.dataset.item;
                const resp = obterRespostaSelecionada(linha);

                if (!resp && !linhaFaltando) {
                    linhaFaltando = linha;
                    mensagemErro = 'Responda todas as perguntas antes de finalizar a inspeção.';
                    return;
                }

                const obs = linha.querySelector('.nc-obs')?.value || '';
                const urlFoto = (linha.querySelector('.nc-foto-url')?.value || '').trim();
                const fotoCaminho = (linha.querySelector('.nc-foto-caminho')?.value || '').trim();

                if (resp === 'Não conforme' && !urlFoto && !fotoCaminho && !linhaFaltando) {
                    linhaFaltando = linha;
                    mensagemErro = 'Toda resposta "Não Conforme" exige uma foto anexada ou link da foto.';
                    return;
                }

                if (resp) {
                    itens.push({
                        idItem: idItem,
                        resposta: resp,
                        observacoes: resp === 'Não conforme' ? obs : null,
                        urlFoto: resp === 'Não conforme' ? (urlFoto || null) : null,
                        fotoCaminho: resp === 'Não conforme' ? (fotoCaminho || null) : null
                    });
                }
            });

            if (linhaFaltando) {
                ev.preventDefault();
                mostrarErro(mensagemErro, linhaFaltando);
                return;
            }

            if (!confirm('Finalizar esta inspeção e gravar todas as respostas?')) {
                ev.preventDefault();
                return;
            }

            campoJson.value = JSON.stringify(itens);
        });
    }
})();
