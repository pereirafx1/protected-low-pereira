using System;
using System.Drawing;
using ATAS.Indicators;
using OFT.Rendering.Context;
using OFT.Rendering.Settings;

namespace ProtectedLowPereira
{
    /// <summary>
    /// Indicador "Protected Low - Pereira".
    /// Deteta zonas de exaustao nos extremos da candle (low/high) usando os dados
    /// de footprint (volume de bid e ask por nivel de preco dentro da candle).
    /// </summary>
    public class ProtectedLowPereira : Indicator
    {
        #region Parametros configuraveis

        // Ratio minimo (bid(low+1)/bid(low) ou ask(high-1)/ask(high)) para validar o sinal.
        [OFT.Attributes.Parameter]
        public int MinRatio { get; set; } = 10;

        // Exige ask(low) == 0 para considerar um sinal de exaustao no low.
        [OFT.Attributes.Parameter]
        public bool CheckZeroOnLow { get; set; } = true;

        // Exige bid(high) == 0 para considerar um sinal de exaustao no high.
        [OFT.Attributes.Parameter]
        public bool CheckZeroOnHigh { get; set; } = true;

        // Se true, exige zero tambem no segundo nivel mais extremo
        // (ask(low+1) == 0 para o sinal de low; bid(high-1) == 0 para o sinal de high).
        [OFT.Attributes.Parameter]
        public bool ExtendedZeroCheck { get; set; } = false;

        // Cor do losango desenhado abaixo do low (sinal bearish exhaustion).
        [OFT.Attributes.Parameter]
        public Color DiamondColorLow { get; set; } = Color.DodgerBlue;

        // Cor do losango desenhado acima do high (sinal bullish exhaustion).
        [OFT.Attributes.Parameter]
        public Color DiamondColorHigh { get; set; } = Color.Red;

        // Mostra/oculta o valor numerico do ratio junto ao losango.
        [OFT.Attributes.Parameter]
        public bool ShowRatioLabel { get; set; } = true;

        #endregion

        #region Constantes de desenho

        // Raio (em pixels) do losango desenhado no chart.
        private const int DiamondSize = 4;

        // Distancia (em pixels) entre o preco extremo da candle e o centro do losango.
        private const int VerticalOffset = 12;

        // Espaco (em pixels) entre o losango e o texto do ratio.
        private const int LabelSpacing = 6;

        // Valor usado para representar um ratio "infinito" (divisao por zero com numerador > 0).
        private const decimal InfinityRatio = 999m;

        #endregion

        public ProtectedLowPereira()
        {
            EnableCustomDrawing = true;
            SubscribeToDrawingEvents(DrawingLayouts.Final);
        }

        protected override void OnCalculate(int bar, decimal value)
        {
            // Nao ha series numericas a calcular - toda a deteccao de sinais e feita
            // diretamente em OnRender (sempre com os valores atuais dos parametros),
            // para que mudancas nas definicoes (MinRatio, ExtendedZeroCheck, etc.)
            // se reflitam imediatamente, sem depender de cache nem de recalculo manual.
            if (bar >= CurrentBar)
                return;
        }

        // Calcula, para uma candle fechada, os sinais de low/high (se existirem)
        // usando sempre os valores atuais dos parametros configuraveis.
        private SignalPair ComputeSignals(int bar)
        {
            var candle = GetCandle(bar);

            // Tamanho do tick do instrumento, usado para localizar o nivel de preco
            // imediatamente acima do low e imediatamente abaixo do high.
            var tickSize = InstrumentInfo?.TickSize ?? 0.01m;

            var priceLow = candle.Low;
            var priceLowPlus1 = priceLow + tickSize;

            var priceHigh = candle.High;
            var priceHighMinus1 = priceHigh - tickSize;

            // Dados de footprint (bid x ask) de cada nivel de preco relevante.
            var pvLow = candle.GetPriceVolumeInfo(priceLow);
            var pvLowPlus1 = candle.GetPriceVolumeInfo(priceLowPlus1);
            var pvHigh = candle.GetPriceVolumeInfo(priceHigh);
            var pvHighMinus1 = candle.GetPriceVolumeInfo(priceHighMinus1);

            var askAtLow = pvLow?.Ask ?? 0m;
            var askAtLowPlus1 = pvLowPlus1?.Ask ?? 0m;
            var bidAtLow = pvLow?.Bid ?? 0m;
            var bidAtLowPlus1 = pvLowPlus1?.Bid ?? 0m;

            var bidAtHigh = pvHigh?.Bid ?? 0m;
            var bidAtHighMinus1 = pvHighMinus1?.Bid ?? 0m;
            var askAtHigh = pvHigh?.Ask ?? 0m;
            var askAtHighMinus1 = pvHighMinus1?.Ask ?? 0m;

            var pair = new SignalPair();

            // ---------------------------------------------------------------
            // LOW SIGNAL (Bearish Exhaustion no Low)
            // Condicao 1: o ask (lado direito do footprint) no low da candle e zero.
            //             Se ExtendedZeroCheck, o ask do nivel acima do low tambem
            //             tem de ser zero.
            // Condicao 2: ratio = bid(low+1) / bid(low) >= MinRatio
            // ---------------------------------------------------------------
            var zeroOnLowOk = !CheckZeroOnLow
                || (askAtLow == 0m && (!ExtendedZeroCheck || askAtLowPlus1 == 0m));

            var lowRatio = SafeRatio(bidAtLowPlus1, bidAtLow);

            if (zeroOnLowOk && lowRatio >= MinRatio)
            {
                pair.Low = new SignalInfo
                {
                    Price = priceLow,
                    Ratio = lowRatio
                };
            }

            // ---------------------------------------------------------------
            // HIGH SIGNAL (Bullish Exhaustion no High)
            // Condicao 1: o bid (lado esquerdo do footprint) no high da candle e zero.
            //             Se ExtendedZeroCheck, o bid do nivel abaixo do high tambem
            //             tem de ser zero.
            // Condicao 2: ratio = ask(high-1) / ask(high) >= MinRatio
            // ---------------------------------------------------------------
            var zeroOnHighOk = !CheckZeroOnHigh
                || (bidAtHigh == 0m && (!ExtendedZeroCheck || bidAtHighMinus1 == 0m));

            var highRatio = SafeRatio(askAtHighMinus1, askAtHigh);

            if (zeroOnHighOk && highRatio >= MinRatio)
            {
                pair.High = new SignalInfo
                {
                    Price = priceHigh,
                    Ratio = highRatio
                };
            }

            return pair;
        }

        // Divisao segura entre dois valores de volume.
        // Se o denominador for zero:
        //   - numerador > 0  => ratio "infinito" (representado por InfinityRatio)
        //   - numerador == 0 => ratio 0 (sem desequilibrio, sem sinal)
        private static decimal SafeRatio(decimal numerator, decimal denominator)
        {
            if (denominator == 0m)
                return numerator > 0m ? InfinityRatio : 0m;

            return numerator / denominator;
        }

        protected override void OnRender(RenderContext context, DrawingLayouts layout)
        {
            if (layout != DrawingLayouts.Final)
                return;

            if (ChartInfo is null)
                return;

            var font = new OFT.Rendering.Tools.RenderFont("Arial", 8f);

            for (int bar = 0; bar < CurrentBar; bar++)
            {
                var pair = ComputeSignals(bar);

                if (pair.Low is null && pair.High is null)
                    continue;

                var x = ChartInfo.GetXByBar(bar);
                var nextX = ChartInfo.GetXByBar(bar + 1);
                var centerX = x + (nextX - x) / 2;

                // Sinal de LOW: losango desenhado abaixo do low da candle.
                if (pair.Low is { } low)
                {
                    var y = ChartInfo.GetYByPrice(low.Price) + VerticalOffset;

                    DrawDiamond(context, centerX, y, DiamondColorLow);

                    if (ShowRatioLabel)
                        DrawRatioLabel(context, font, centerX, y, low.Ratio, DiamondColorLow);
                }

                // Sinal de HIGH: losango desenhado acima do high da candle.
                if (pair.High is { } high)
                {
                    var y = ChartInfo.GetYByPrice(high.Price) - VerticalOffset;

                    DrawDiamond(context, centerX, y, DiamondColorHigh);

                    if (ShowRatioLabel)
                        DrawRatioLabel(context, font, centerX, y, high.Ratio, DiamondColorHigh);
                }
            }
        }

        // Desenha um losango (diamond) centrado em (centerX, centerY), construido
        // a partir de retangulos finos preenchidos linha a linha.
        private static void DrawDiamond(RenderContext context, int centerX, int centerY, Color color)
        {
            for (int dy = -DiamondSize; dy <= DiamondSize; dy++)
            {
                var halfWidth = DiamondSize - Math.Abs(dy);
                var rect = new Rectangle(centerX - halfWidth, centerY + dy, halfWidth * 2 + 1, 1);
                context.FillRectangle(color, rect);
            }
        }

        // Desenha o valor do ratio a direita do losango.
        private static void DrawRatioLabel(RenderContext context, OFT.Rendering.Tools.RenderFont font, int centerX, int centerY, decimal ratio, Color color)
        {
            var text = ratio >= InfinityRatio ? "max" : Math.Round(ratio, 1).ToString();
            var rect = new Rectangle(centerX + DiamondSize + LabelSpacing, centerY - 7, 50, 14);
            context.DrawString(text, font, color, rect);
        }

        // Informacao de um sinal individual (preco do extremo e ratio calculado).
        private class SignalInfo
        {
            public decimal Price { get; set; }
            public decimal Ratio { get; set; }
        }

        // Par de sinais (low/high) possiveis numa mesma candle.
        private class SignalPair
        {
            public SignalInfo? Low { get; set; }
            public SignalInfo? High { get; set; }
        }
    }
}
