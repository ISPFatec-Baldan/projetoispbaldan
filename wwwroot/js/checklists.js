// Lista de checklists: janela "Nova versão" (preenche com os dados do checklist escolhido).
(function () {
    const modal = document.getElementById('modalVersao');
    if (!modal) return;

    modal.addEventListener('show.bs.modal', function (ev) {
        const botao = ev.relatedTarget;
        if (!botao) return;

        modal.querySelector('form').action = botao.dataset.acao;
        modal.querySelector('[name="nome"]').value = botao.dataset.nome;
        modal.querySelector('[name="versao"]').value = '';
        modal.querySelector('#origemVersao').textContent = botao.dataset.nome + ' (v' + botao.dataset.versao + ')';
    });

    modal.addEventListener('shown.bs.modal', function () {
        modal.querySelector('[name="versao"]').focus();
    });
})();
