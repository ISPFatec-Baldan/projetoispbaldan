// Gráfico interativo de status das ações do dashboard.
(function () {
    const dados = window.dadosDashboard;
    const canvas = document.getElementById('graficoStatusAcoes');
    const seletor = document.getElementById('tipoGrafico');
    if (!dados || !canvas || typeof Chart === 'undefined') return;

    const total = dados.valores.reduce((a, b) => a + b, 0);
    let grafico;
    function render(tipo) {
        if (grafico) grafico.destroy();
        const vazio = total === 0;
        const donut = tipo === 'doughnut';
        const pie = tipo === 'pie';
        grafico = new Chart(canvas, {
            type: tipo,
            data: { labels: dados.rotulos, datasets: [{
                data: vazio ? (donut || pie ? [1] : [0]) : dados.valores,
                backgroundColor: vazio ? ['#E5E7EB'] : dados.cores,
                borderColor: (donut || pie) ? '#FFFFFF' : dados.cores,
                borderWidth: (donut || pie) ? 3 : 1,
                tension: tipo === 'line' ? .35 : undefined,
                fill: tipo === 'line' ? false : undefined
            }] },
            options: {
                responsive: true, maintainAspectRatio: false,
                cutout: donut ? '62%' : undefined,
                plugins: {
                    legend: { position: 'bottom', labels: { usePointStyle: true, padding: 16 } },
                    tooltip: { enabled: !vazio, callbacks: { label: function(ctx) {
                        const pct = total ? ((ctx.parsed / total) * 100).toFixed(1) : 0;
                        const valor = typeof ctx.parsed === 'object' ? ctx.parsed.y : ctx.parsed;
                        return ctx.label + ': ' + valor + ' (' + pct + '%)';
                    } } }
                },
                scales: (donut || pie) ? {} : { y: { beginAtZero: true, ticks: { precision: 0 } } }
            }
        });
    }
    render(seletor ? seletor.value : 'doughnut');
    if (seletor) seletor.addEventListener('change', () => render(seletor.value));

    const botoes = document.querySelectorAll('.periodo-chips button');
    botoes.forEach(botao => botao.addEventListener('click', function () {
        botoes.forEach(b => b.setAttribute('aria-pressed', 'false'));
        botao.setAttribute('aria-pressed', 'true');
    }));
})();
