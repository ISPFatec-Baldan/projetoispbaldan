// Gráfico interativo de status das ações do dashboard.
(function () {
    const dados = window.dadosDashboard;
    const canvas = document.getElementById('graficoStatusAcoes');
    const seletor = document.getElementById('tipoGrafico');
    if (!dados || !canvas || typeof Chart === 'undefined') return;

    const total = dados.valores.reduce((a, b) => a + b, 0);
    // Rótulos permanentes: exibem valores sem exigir hover, sem alterar os dados do gráfico.
    const rotulosVisiveis = {
        id: 'ispRotulosVisiveis',
        afterDatasetsDraw(chart) {
            const { ctx } = chart;
            const tipo = chart.config.type;
            if (total === 0) return;
            ctx.save();
            ctx.font = '600 12px system-ui, -apple-system, Segoe UI, sans-serif';
            ctx.textAlign = 'center';
            ctx.textBaseline = 'middle';
            chart.data.datasets.forEach((dataset, datasetIndex) => {
                const meta = chart.getDatasetMeta(datasetIndex);
                meta.data.forEach((element, index) => {
                    const valor = Number(dataset.data[index] ?? 0);
                    if (!Number.isFinite(valor) || valor <= 0) return;
                    const pct = (valor / total) * 100;
                    const texto = tipo === 'doughnut' || tipo === 'pie'
                        ? `${valor} (${pct.toFixed(0)}%)`
                        : `${valor}`;
                    const pos = element.tooltipPosition();
                    if (tipo === 'doughnut' || tipo === 'pie') {
                        // Não desenha rótulos em fatias muito estreitas para evitar sobreposição.
                        if (pct < 5) return;
                        ctx.fillStyle = '#FFFFFF';
                        ctx.shadowColor = 'rgba(0,0,0,.45)';
                        ctx.shadowBlur = 3;
                        ctx.fillText(texto, pos.x, pos.y);
                        ctx.shadowBlur = 0;
                    } else {
                        ctx.fillStyle = '#263238';
                        const deslocamento = tipo === 'line' ? -13 : -9;
                        ctx.fillText(texto, pos.x, pos.y + deslocamento);
                    }
                });
            });
            ctx.restore();
        }
    };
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
            plugins: [rotulosVisiveis],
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
