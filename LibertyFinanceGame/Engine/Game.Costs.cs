using LibertyFinanceGame.Rules;

namespace LibertyFinanceGame.Engine;

/// <summary>What an order costs: price, commission, taxes and the exchange of money.</summary>
public sealed partial class Game
{
    /// <summary>A price an order gets, with the costs of the trade in the asset's currency.</summary>
    private readonly record struct Trade(decimal Price, decimal Value, decimal Commission, decimal Tax)
    {
        public decimal Costs => Commission + Tax;
    }

    /// <summary>The price an order would get now.</summary>
    private decimal ExpectedPrice(Order order) => order.Option is not null
        ? OptionPrice(order.Symbol, order.Option, PriceOf(order.Symbol))
        : order.LimitPrice ?? order.StopPrice ?? PriceOf(order.Symbol);

    /// <summary>The trade at a market price: with the spread, unless a limit fixes the price, and with all costs.</summary>
    private Trade TradeAt(Order order, decimal marketPrice)
    {
        var asset = AssetOf(order.Symbol);
        var direction = order.Side is OrderSide.Buy or OrderSide.Cover ? 1 : -1;
        if (order.Option is not null)
        {
            var units = order.Units * UnitsPerContractOf(order);
            var optionPrice = direction > 0 ? Broker.OptionAsk(marketPrice) : Broker.OptionBid(marketPrice);
            return new Trade(optionPrice, units * optionPrice, Math.Max(1, order.Units * Broker.OptionCommission) * level.BrokerFeeFactor, 0);
        }

        var price = order.LimitPrice is null ? marketPrice * (1 + direction * Broker.HalfSpread(asset.Type)) : marketPrice;
        var value = order.Units * price;
        var commission = Broker.CommissionOf(asset.Type, asset.Currency);
        return new Trade(price, value, Math.Max(commission.Minimum, value * commission.Rate) * level.BrokerFeeFactor,
            value * (direction > 0 ? BuyTaxRate(asset) : SellTaxRate(asset)));
    }

    private decimal BuyTaxRate(Asset asset) => asset.Exchange.BuyTax + StampDuty(asset);
    private decimal SellTaxRate(Asset asset) => asset.Exchange.SellTax + StampDuty(asset);

    private decimal StampDuty(Asset asset) => asset.Type is not (AssetType.Stock or AssetType.Etf) ? 0
        : asset.Exchange.Suffix == city.CapitalTaxes.HomeSuffix ? city.CapitalTaxes.HomeStampDuty : city.CapitalTaxes.ForeignStampDuty;

    /// <summary>The fee for exchanging what the wallet of this currency does not have. With margin the rest is borrowed instead.</summary>
    private decimal ExchangeCost(string currency, decimal amount)
    {
        var missing = Math.Max(0, amount - Math.Max(0, CashOf(currency)));
        var others = state.Cash.Where(wallet => wallet.Key != currency && wallet.Value > 0).Sum(wallet => market.Convert(wallet.Value, wallet.Key, currency));
        return Math.Min(missing, others) * ExchangeFee;
    }

    /// <summary>In dollars: how much of the available funds the order uses once it is filled.</summary>
    private decimal NeedOf(Order order, decimal? marketPrice = null)
    {
        if (order.Side is not (OrderSide.Buy or OrderSide.Short) && !(order.Side is OrderSide.Sell && order.Option is not null)) return 0;
        var asset = AssetOf(order.Symbol);
        var trade = TradeAt(order, marketPrice ?? ExpectedPrice(order));
        if (order.Option is not null)
        {
            var closes = FindOption(order.Symbol, order.Option, written: order.Side is OrderSide.Buy) is not null;
            if (closes) return 0;
            return order.Side is OrderSide.Buy ? ToDollars(trade.Value + trade.Costs + ExchangeCost(asset.Currency, trade.Value), asset.Currency)
                : order.Option.Kind is OptionKind.Call ? 0
                : ToDollars(order.Option.Strike * order.Units * Broker.OptionUnits - trade.Value + trade.Costs, asset.Currency);
        }
        var share = order.Side is OrderSide.Short ? Broker.ShortMargin.Initial : state.Margin ? Broker.MarginOf(asset.Type).Initial : 1;
        var exchangeCost = order.Side is OrderSide.Buy ? ExchangeCost(asset.Currency, trade.Value) : 0;
        return ToDollars(trade.Value * share + trade.Costs + exchangeCost, asset.Currency);
    }
}
