// Painel: gráfico em rosca "Status dos planos de ação" e seletor de período.
// Os dados chegam do servidor em window.dadosDashboard (definido em Views/Home/Index.cshtml).
(function () {
    const dados = window.dadosDashboard;
    const canvas = document.getElementById('graficoStatusAcoes');

    if (dados && canvas && typeof Chart !== 'undefined') {
        const total = dados.valores.reduce(function (a, b) { return a + b; }, 0);
        const vazio = total === 0;

        // Escreve o total (ou "Sem planos") no centro da rosca
        const textoCentral = {
            id: 'textoCentral',
            afterDraw: function (chart) {
                const meta = chart.getDatasetMeta(0);
                if (!meta.data.length) return;

                const centro = meta.data[0];
                const ctx = chart.ctx;

                ctx.save();
                ctx.textAlign = 'center';
                ctx.textBaseline = 'middle';
                ctx.fillStyle = vazio ? '#6B7280' : '#111827';
                ctx.font = (vazio ? '600 16px' : '700 30px') + ' Inter, system-ui, sans-serif';
                ctx.fillText(vazio ? 'Sem planos' : total, centro.x, centro.y - (vazio ? 0 : 8));
                if (!vazio) {
                    ctx.fillStyle = '#6B7280';
                    ctx.font = '500 12px Inter, system-ui, sans-serif';
                    ctx.fillText('planos', centro.x, centro.y + 16);
                }
                ctx.restore();
            }
        };

        new Chart(canvas, {
            type: 'doughnut',
            data: {
                labels: dados.rotulos,
                datasets: [{
                    // Sem nenhum plano, desenha um anel cinza só para a tela não parecer quebrada
                    data: vazio ? [1] : dados.valores,
                    backgroundColor: vazio ? ['#E5E7EB'] : dados.cores,
                    borderColor: '#FFFFFF',
                    borderWidth: vazio ? 0 : 3
                }]
            },
            options: {
                responsive: true,
                maintainAspectRatio: false,
                cutout: '62%',
                plugins: {
                    legend: { position: 'bottom', labels: { usePointStyle: true, padding: 16 } },
                    tooltip: {
                        enabled: !vazio,
                        callbacks: {
                            label: function (ctx) {
                                const pct = total ? ((ctx.parsed / total) * 100).toFixed(1) : 0;
                                return ctx.label + ': ' + ctx.parsed + ' (' + pct + '%)';
                            }
                        }
                    }
                }
            },
            plugins: [textoCentral]
        });
    }

    // Seletor de período (Semana / Mês / Trimestre).
    // TODO: quando for ligado aos dados, recarregar indicadores e gráfico para o período escolhido.
    const botoes = document.querySelectorAll('.periodo-chips button');
    botoes.forEach(function (botao) {
        botao.addEventListener('click', function () {
            botoes.forEach(function (b) { b.setAttribute('aria-pressed', 'false'); });
            botao.setAttribute('aria-pressed', 'true');
        });
    });
})();
