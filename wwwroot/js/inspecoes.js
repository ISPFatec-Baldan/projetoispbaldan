// Tela da inspeção: filtro das respostas e janela "Responder".
(function () {
    // ----- Filtro: Todas | Não conformes | Sem resposta -----
    const chips = document.querySelectorAll('#filtroRespostas button');
    const linhas = document.querySelectorAll('.resposta-linha');
    const grupos = document.querySelectorAll('.grupo-resposta');

    function aplicar(filtro) {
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
            aplicar(chip.dataset.filtro);
        });
    });

    // ----- Janela "Responder" -----
    const modal = document.getElementById('modalResponder');
    if (!modal) return;

    const campoFoto = modal.querySelector('[name="urlFoto"]');
    const blocoFoto = modal.querySelector('#blocoFoto');

    function atualizarFoto() {
        const selecionada = modal.querySelector('input[name="resposta"]:checked');
        const exigeFoto = selecionada && selecionada.value === 'Não conforme';
        campoFoto.required = !!exigeFoto;
        blocoFoto.classList.toggle('text-danger', !!exigeFoto);
    }

    modal.addEventListener('show.bs.modal', function (ev) {
        const botao = ev.relatedTarget;
        if (!botao) return;

        modal.querySelector('[name="idItem"]').value = botao.dataset.item;
        modal.querySelector('#responderTexto').textContent = botao.dataset.texto;
        modal.querySelectorAll('input[name="resposta"]').forEach(function (r) { r.checked = false; });
        modal.querySelector('[name="observacoes"]').value = '';
        campoFoto.value = '';
        atualizarFoto();
    });

    modal.querySelectorAll('input[name="resposta"]').forEach(function (r) {
        r.addEventListener('change', atualizarFoto);
    });
})();
