using LibertyFinanceGame.Rules;

namespace LibertyFinanceGame.Engine;

/// <summary>Placing and cancelling orders, and the rules that refuse one.</summary>
public sealed partial class Game
{
    private const int MaximumOrders = 60;
    private const decimal MinimumOrderDollars = 1;

    public OrderPreview Preview(OrderRequest request)
    {
        var fundsBefore = AvailableFunds();
        Order order;
        try
        {
            order = MakeOrder(request);
        }
        catch (GameRuleException exception)
        {
            return new OrderPreview(request.Units ?? 0, 0, 0, 0, 0, 0, 0, "", FromDollars(fundsBefore), FromDollars(fundsBefore), false, "", exception.Message);
        }

        return order.Side is OrderSide.Exchange ? PreviewExchange(order, fundsBefore) : PreviewTrade(order, fundsBefore);
    }

    private OrderPreview PreviewExchange(Order order, decimal fundsBefore)
    {
        var received = market.Convert(order.Units, order.Symbol, order.ToCurrency!);
        var fee = received * ExchangeFee;
        return new OrderPreview(order.Units, market.Convert(1, order.Symbol, order.ToCurrency!), received, fee, 0, 0, received - fee, order.ToCurrency!,
            FromDollars(fundsBefore), FromDollars(fundsBefore - ToDollars(fee, order.ToCurrency!)), TradingHours.IsCurrencyMarketOpen(now), WhenFilled(order), null);
    }

    private OrderPreview PreviewTrade(Order order, decimal fundsBefore)
    {
        var asset = AssetOf(order.Symbol);
        var trade = TradeAt(order, ExpectedPrice(order));
        var isBuying = order.Side is OrderSide.Buy or OrderSide.Cover;
        var exchangeCost = isBuying ? ExchangeCost(asset.Currency, trade.Value + trade.Costs) : 0;
        var total = isBuying ? trade.Value + trade.Costs + exchangeCost : trade.Value - trade.Costs;
        var need = NeedOf(order);
        string? problem = null;
        try
        {
            CheckFunds(order, need);
        }
        catch (GameRuleException exception)
        {
            problem = exception.Message;
        }
        return new OrderPreview(order.Units, trade.Price, trade.Value, trade.Commission, trade.Tax, exchangeCost, total, asset.Currency,
            FromDollars(fundsBefore), FromDollars(fundsBefore - need), TradingHours.IsOpen(asset, now), WhenFilled(order), problem);
    }

    public Order Place(OrderRequest request)
    {
        if (state.Bankrupt) throw new GameRuleException("This game is over.");
        if (state.Orders.Count >= MaximumOrders) throw new GameRuleException("Too many open orders. Cancel some first.");
        var order = MakeOrder(request);
        CheckFunds(order, NeedOf(order));
        state.Orders.Add(order);
        Log("order", order.Side is OrderSide.Exchange ? null : order.Symbol, "Order placed: " + Describe(order), null, null);
        return order;
    }

    public void Cancel(int orderId)
    {
        var order = state.Orders.Find(candidate => candidate.Id == orderId) ?? throw new GameRuleException("This order is filled or cancelled already.");
        Remove(order);
        Log("order", order.Side is OrderSide.Exchange ? null : order.Symbol, "Order cancelled: " + Describe(order), null, null);
    }

    private void Remove(Order order)
    {
        state.Orders.Remove(order);
        if (order.TwinId is int twinId && state.Orders.Find(candidate => candidate.Id == twinId) is { } twin) twin.TwinId = null;
    }

    private Order MakeOrder(OrderRequest request)
    {
        if (request.Units is > 1_000_000_000 || request.Amount is > 1_000_000_000_000) throw new GameRuleException("The amount is too large.");
        if (request.Side is OrderSide.Exchange) return MakeExchange(request);

        var asset = AssetOf(request.Symbol);
        if (Broker.NotTradable.Contains(asset.Symbol)) throw new GameRuleException(asset.Name + " cannot be traded here.");
        var price = PriceOf(asset.Symbol);
        var isOption = request.Option is not null;
        if (isOption && request.Type is not OrderType.Market) throw new GameRuleException("Options are traded at the market price only.");

        CheckPrices(request, price);
        var units = request.Units ?? (request.Amount is decimal amount && !isOption ? UnitsFor(amount, request, asset, price) : 0);
        units = RoundDown(units, isOption ? 0 : asset.Type is AssetType.Crypto ? 8 : 4);
        if (units <= 0) throw new GameRuleException("The amount is too small.");
        if (!isOption && ToDollars(units * price, asset.Currency) < MinimumOrderDollars) throw new GameRuleException("The amount is too small.");

        var order = new Order
        {
            Id = state.LastId + 1, Side = request.Side, Type = request.Type, Symbol = asset.Symbol, Units = units, PlacedAt = now, Option = request.Option,
            LimitPrice = request.Type is OrderType.Limit or OrderType.StopLimit ? request.LimitPrice : null,
            StopPrice = request.Type is OrderType.Stop or OrderType.StopLimit ? request.StopPrice : null,
            TrailShare = request.Type is OrderType.TrailingStop ? request.TrailShare : null,
            BestPrice = request.Type is OrderType.TrailingStop ? price : null,
            GoodUntil = request.TodayOnly ? NextTradingDay(asset) : null,
            TakeProfit = request.TakeProfit, StopLoss = request.StopLoss,
        };
        if (isOption) CheckOption(order, asset);
        else CheckHoldings(order, asset);
        state.LastId = order.Id;
        return order;
    }

    /// <summary>How many units an amount of money buys. It pays for the costs too.</summary>
    private decimal UnitsFor(decimal amount, OrderRequest request, Asset asset, decimal price)
    {
        if (request.Side is not OrderSide.Buy) throw new GameRuleException("Say how many units to trade.");
        var expected = request.LimitPrice ?? request.StopPrice ?? price * (1 + Broker.HalfSpread(asset.Type));
        amount -= ExchangeCost(asset.Currency, amount);
        var commission = Broker.CommissionOf(asset.Type, asset.Currency);
        var rates = BuyTaxRate(asset);
        var forUnits = Math.Min(amount / (1 + commission.Rate * level.BrokerFeeFactor + rates), (amount - commission.Minimum * level.BrokerFeeFactor) / (1 + rates));
        return forUnits / expected;
    }

    private Order MakeExchange(OrderRequest request)
    {
        var from = request.Symbol;
        var to = request.ToCurrency ?? "";
        if (!market.Dollars.ContainsKey(from) || !market.Dollars.ContainsKey(to) || from == to) throw new GameRuleException("Choose two different currencies.");
        var amount = RoundDown(request.Units ?? 0, 2);
        if (amount <= 0) throw new GameRuleException("The amount is too small.");
        var waiting = state.Orders.Where(order => order.Side is OrderSide.Exchange && order.Symbol == from).Sum(order => order.Units);
        if (amount > CashOf(from) - waiting) throw new GameRuleException("You do not have that much " + from + ".");
        return new Order { Id = ++state.LastId, Side = OrderSide.Exchange, Type = OrderType.Market, Symbol = from, ToCurrency = to, Units = amount, PlacedAt = now };
    }

    private static void CheckPrices(OrderRequest request, decimal price)
    {
        bool IsSane(decimal? value) => value is > 0 && value > price / 20 && value < price * 20;
        var isBuying = request.Side is OrderSide.Buy or OrderSide.Cover;
        if (request.Type is OrderType.Limit or OrderType.StopLimit && !IsSane(request.LimitPrice)) throw new GameRuleException("Enter a limit price near the market price.");
        if (request.Type is OrderType.Stop or OrderType.StopLimit)
        {
            if (!IsSane(request.StopPrice)) throw new GameRuleException("Enter a stop price near the market price.");
            if (isBuying && request.StopPrice <= price) throw new GameRuleException("A stop to buy must be above the last price.");
            if (!isBuying && request.StopPrice >= price) throw new GameRuleException("A stop to sell must be below the last price.");
        }
        if (request.Type is OrderType.TrailingStop && request.TrailShare is not (>= 0.005m and <= 0.5m)) throw new GameRuleException("The trailing distance must be between 0.5% and 50%.");
        if (request.TakeProfit is null && request.StopLoss is null) return;

        if (request.Option is not null || request.Side is not (OrderSide.Buy or OrderSide.Short)) throw new GameRuleException("Take profit and stop loss go with a new position.");
        var entry = request.LimitPrice ?? request.StopPrice ?? price;
        var direction = request.Side is OrderSide.Buy ? 1 : -1;
        if (request.TakeProfit is decimal profit && (!IsSane(profit) || (profit - entry) * direction <= 0))
            throw new GameRuleException("Take profit must be " + (direction > 0 ? "above" : "below") + " the price you enter at.");
        if (request.StopLoss is decimal loss && (!IsSane(loss) || (entry - loss) * direction <= 0))
            throw new GameRuleException("Stop loss must be " + (direction > 0 ? "below" : "above") + " the price you enter at.");
    }

    private void CheckHoldings(Order order, Asset asset)
    {
        var held = UnitsOf(state.Positions, asset.Symbol);
        var borrowed = UnitsOf(state.Shorts, asset.Symbol);
        switch (order.Side)
        {
            case OrderSide.Buy when borrowed > 0:
                throw new GameRuleException("You are short " + asset.Symbol + ". Use cover to buy it back.");
            case OrderSide.Sell when order.Units > held - LockedUnits(asset.Symbol) - WaitingUnits(OrderSide.Sell, asset.Symbol):
                throw new GameRuleException("You do not have that many units free to sell.");
            case OrderSide.Short when !state.Margin:
                throw new GameRuleException("Short selling needs a margin account.");
            case OrderSide.Short when asset.Type is not (AssetType.Stock or AssetType.Etf):
                throw new GameRuleException("Only shares and ETFs can be sold short.");
            case OrderSide.Short when held > 0:
                throw new GameRuleException("Sell the " + asset.Symbol + " you own first.");
            case OrderSide.Cover when order.Units > borrowed - WaitingUnits(OrderSide.Cover, asset.Symbol):
                throw new GameRuleException("You are not short that many units.");
        }
    }

    private void CheckFunds(Order order, decimal need)
    {
        if (need <= 0) return;
        var funds = AvailableFunds();
        if (need > funds)
            throw new GameRuleException("Not enough money: this needs " + Money(FromDollars(need), state.Currency) + ", you have " + Money(Math.Max(0, FromDollars(funds)), state.Currency) + " available.");
    }

    // ----- Helpers -----

    private static decimal UnitsOf(List<Position> positions, string symbol) => positions.Find(position => position.Symbol == symbol)?.Units ?? 0;

    /// <summary>Units that cover written calls: they cannot be sold.</summary>
    private decimal LockedUnits(string symbol) =>
        state.Options.Where(option => option.Written && option.Symbol == symbol && option.Contract.Kind is OptionKind.Call).Sum(option => option.Units)
        + state.Orders.Where(order => order.Symbol == symbol && order.Side is OrderSide.Sell && order.Option?.Kind is OptionKind.Call
            && FindOption(symbol, order.Option, written: false) is null).Sum(order => order.Units * Broker.OptionUnits);

    /// <summary>Units in open orders. A profit and loss pair counts once.</summary>
    private decimal WaitingUnits(OrderSide side, string symbol) =>
        state.Orders.Where(order => order.Side == side && order.Symbol == symbol && order.Option is null && !(order.TwinId < order.Id)).Sum(order => order.Units);

    private DateOnly NextTradingDay(Asset asset)
    {
        var day = TradingHours.DayOf(asset, now);
        if (now >= TradingHours.ClosesAt(asset, day)) day = day.AddDays(1);
        if (asset.Type is not AssetType.Crypto) while (day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday) day = day.AddDays(1);
        return day;
    }

    private string WhenFilled(Order order)
    {
        if (order.Side is OrderSide.Exchange) return TradingHours.IsCurrencyMarketOpen(now) ? "At the next exchange rate" : "When the currency market opens";
        var asset = AssetOf(order.Symbol);
        var closesToday = order.Side is OrderSide.Sell or OrderSide.Cover && order.Option is null
            && (order.Side is OrderSide.Sell ? state.Positions : state.Shorts).Find(position => position.Symbol == order.Symbol) is { } position
            && position.Lots.Where(lot => lot.OpenedOn < Today).Sum(lot => lot.Units) < order.Units;
        if (closesToday) return "From tomorrow on: units opened today cannot be closed today";
        return order.Type is not OrderType.Market ? "When the price is reached"
            : TradingHours.IsOpen(asset, now) ? "At the next price" : "When " + asset.Exchange.Name + " opens";
    }

    private decimal FromDollars(decimal dollars) => dollars / market.DollarsOf(state.Currency);

    private static decimal RoundDown(decimal value, int decimals)
    {
        var factor = 1m;
        for (var index = 0; index < decimals; index++) factor *= 10;
        return Math.Floor(value * factor) / factor;
    }

    private void LogTrade(string kind, string verb, Asset asset, decimal units, Trade trade, decimal amount, decimal? gain = null) =>
        Log(kind, asset.Symbol, verb + Number(units) + " " + asset.Symbol + " at " + Money(trade.Price, asset.Currency) + ", costs " + Money(trade.Costs, asset.Currency) + GainText(gain),
            amount, asset.Currency);

    private string GainText(decimal? gain) => gain is null ? "" : ", " + (gain >= 0 ? "gain " : "loss ") + Money(Math.Abs(gain.Value), city.Currency);

    private string Describe(Order order)
    {
        if (order.Side is OrderSide.Exchange) return "exchange " + Money(order.Units, order.Symbol) + " into " + order.ToCurrency;
        var what = order.Option is null ? Number(order.Units) + " " + order.Symbol : Describe(order.Symbol, order.Option, order.Units);
        var currency = AssetOf(order.Symbol).Currency;
        var how = order.Type switch
        {
            OrderType.Limit => ", limit " + Money(order.LimitPrice!.Value, currency),
            OrderType.Stop => ", stop " + Money(order.StopPrice!.Value, currency),
            OrderType.StopLimit => ", stop " + Money(order.StopPrice!.Value, currency) + " limit " + Money(order.LimitPrice!.Value, currency),
            OrderType.TrailingStop => ", trailing stop " + Number(order.TrailShare!.Value * 100) + "%",
            _ => "",
        };
        return order.Side.ToString().ToLowerInvariant() + " " + what + how;
    }
}
