using LibertyFinanceGame.Rules;

namespace LibertyFinanceGame.Engine;

/// <summary>What the player wants to trade. Only wishes: no price paid, no time, no result.</summary>
public sealed record OrderRequest
{
    public required OrderSide Side { get; init; }
    public OrderType Type { get; init; } = OrderType.Market;
    /// <summary>For an exchange: the currency to give.</summary>
    public required string Symbol { get; init; }
    /// <summary>Units, contracts of an option, or the money to exchange.</summary>
    public decimal? Units { get; init; }
    /// <summary>Instead of units: how much money to buy for, in the asset's currency.</summary>
    public decimal? Amount { get; init; }
    public OptionContract? Option { get; init; }
    public string? ToCurrency { get; init; }
    public decimal? LimitPrice { get; init; }
    public decimal? StopPrice { get; init; }
    public decimal? TrailShare { get; init; }
    public bool TodayOnly { get; init; }
    public decimal? TakeProfit { get; init; }
    public decimal? StopLoss { get; init; }
}

/// <summary>What an order would cost at the last price. Money in the asset's currency; FundsBefore and FundsAfter in the account's.</summary>
public sealed record OrderPreview(
    decimal Units, decimal Price, decimal Value, decimal Commission, decimal Tax, decimal ExchangeCost, decimal Total, string Currency,
    decimal FundsBefore, decimal FundsAfter, bool MarketIsOpen, string When, string? Problem);

public sealed partial class Game
{
    private const int MaximumOrders = 60;
    private const decimal MinimumOrderDollars = 1;

    /// <summary>A price an order gets, with the costs of the trade in the asset's currency.</summary>
    private readonly record struct Trade(decimal Price, decimal Value, decimal Commission, decimal Tax)
    {
        public decimal Costs => Commission + Tax;
    }

    // ----- Placing -----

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

        if (order.Side is OrderSide.Exchange)
        {
            var received = market.Convert(order.Units, order.Symbol, order.ToCurrency!);
            var fee = received * ExchangeFee;
            return new OrderPreview(order.Units, market.Convert(1, order.Symbol, order.ToCurrency!), received, fee, 0, 0, received - fee, order.ToCurrency!,
                FromDollars(fundsBefore), FromDollars(fundsBefore - ToDollars(fee, order.ToCurrency!)), TradingHours.IsCurrencyMarketOpen(now), WhenFilled(order), null);
        }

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
        var units = request.Units ?? 0;
        if (request.Units is null && request.Amount is decimal amount && !isOption)
        {
            if (request.Side is not OrderSide.Buy) throw new GameRuleException("Say how many units to trade.");
            var expected = request.LimitPrice ?? request.StopPrice ?? price * (1 + Broker.HalfSpread(asset.Type));
            // The amount pays for the costs too.
            amount -= ExchangeCost(asset.Currency, amount);
            var commission = Broker.CommissionOf(asset.Type, asset.Currency);
            var rates = BuyTaxRate(asset);
            var forUnits = Math.Min(amount / (1 + commission.Rate * level.BrokerFeeFactor + rates), (amount - commission.Minimum * level.BrokerFeeFactor) / (1 + rates));
            units = forUnits / expected;
        }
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

    private void CheckOption(Order order, Asset asset)
    {
        if (!Broker.HasOptions(asset.Symbol, asset.Type)) throw new GameRuleException("There are no options on " + asset.Symbol + ".");
        var contract = order.Option!;
        if (order.Side is not (OrderSide.Buy or OrderSide.Sell)) throw new GameRuleException("Options can be bought or sold.");
        var opposite = FindOption(asset.Symbol, contract, written: order.Side is OrderSide.Buy);
        if (opposite is not null)
        {
            var waiting = state.Orders.Where(other => other.Symbol == asset.Symbol && other.Option == contract && other.Side == order.Side).Sum(other => other.Units);
            if (order.Units > opposite.Contracts - waiting) throw new GameRuleException("Close at most the " + Number(opposite.Contracts - waiting) + " contracts you have.");
            return;
        }

        if (!OptionPricing.ExpiriesAfter(Today).Contains(contract.Expiry) || !OptionPricing.StrikesAround(PriceOf(asset.Symbol)).Contains(contract.Strike))
            throw new GameRuleException("This option is not offered. Reload the option list.");
        if (order.Side is OrderSide.Sell && contract.Kind is OptionKind.Call)
        {
            var free = UnitsOf(state.Positions, asset.Symbol) - LockedUnits(asset.Symbol) - WaitingUnits(OrderSide.Sell, asset.Symbol);
            if (order.Units * Broker.OptionUnits > free)
                throw new GameRuleException("You need " + Number(order.Units * Broker.OptionUnits) + " free units of " + asset.Symbol + " to write this call.");
        }
    }

    private void CheckFunds(Order order, decimal need)
    {
        if (need <= 0) return;
        var funds = AvailableFunds();
        if (need > funds)
            throw new GameRuleException("Not enough money: this needs " + Money(FromDollars(need), state.Currency) + ", you have " + Money(Math.Max(0, FromDollars(funds)), state.Currency) + " available.");
    }

    // ----- What an order costs -----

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

    // ----- Filling -----

    /// <summary>Fills the orders that a newer live price allows. Only prices of the day being played count.</summary>
    public void FillWithQuotes(IReadOnlyDictionary<string, Quote> quotes, IReadOnlyDictionary<string, Quote> currencyQuotes)
    {
        foreach (var order in state.Orders.OrderBy(order => order.Id).ToList())
        {
            if (!state.Orders.Contains(order)) continue;
            if (order.Side is OrderSide.Exchange)
            {
                var times = new[] { order.Symbol, order.ToCurrency! }.Where(currency => currency != "USD")
                    .Select(currency => currencyQuotes.TryGetValue(currency, out var rate) ? rate.At : DateTime.MinValue).ToList();
                var oldest = times.Min();
                if (oldest > order.PlacedAt && TradingHours.DayOfCurrency(oldest) == Today) FillExchange(order);
                continue;
            }
            if (!quotes.TryGetValue(order.Symbol, out var quote)) continue;
            if (quote.At <= order.PlacedAt || TradingHours.DayOf(AssetOf(order.Symbol), quote.At) != Today) continue;
            if (PriceAtTick(order, quote.Price) is decimal price) Fill(order, price);
        }
    }

    /// <summary>Fills orders with the prices of the day that closes: the open, a price inside the day's range, or the close.</summary>
    private void FillAtClose(DateOnly day)
    {
        foreach (var order in state.Orders.OrderBy(order => order.TwinId is not null && order.LimitPrice is not null).ThenBy(order => order.Id).ToList())
        {
            // A stop loss goes before its twin, the take profit: when both prices were seen, nobody knows which came first.
            if (!state.Orders.Contains(order)) continue;
            if (order.Side is OrderSide.Exchange)
            {
                if (order.PlacedAt < TradingHours.CurrencyDayEnd(day) && day.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday)) FillExchange(order);
                continue;
            }
            var asset = AssetOf(order.Symbol);
            if (!market.Bars.TryGetValue(order.Symbol, out var bar) || order.PlacedAt >= TradingHours.ClosesAt(asset, day)) continue;
            var price = order.PlacedAt < TradingHours.OpensAt(asset, day) && order.Option is null ? PriceInDay(order, bar) : PriceAtTick(order, bar.Close);
            if (price is not null) Fill(order, price.Value);
        }
        foreach (var order in state.Orders.Where(order => order.GoodUntil <= day).ToList())
        {
            Remove(order);
            Log("order", order.Symbol, "Order expired: " + Describe(order), null, null);
        }
    }

    /// <summary>The price an order gets when the market shows this one, or null when it has to wait.</summary>
    private static decimal? PriceAtTick(Order order, decimal price)
    {
        var isBuying = order.Side is OrderSide.Buy or OrderSide.Cover;
        switch (order.Type)
        {
            case OrderType.Market:
                return price;
            case OrderType.Limit:
                return IsWithinLimit(order, price) ? price : null;
            case OrderType.Stop:
                return HitsStop(price, order.StopPrice!.Value, isBuying) ? price : null;
            case OrderType.StopLimit:
                order.Triggered |= HitsStop(price, order.StopPrice!.Value, isBuying);
                return order.Triggered && IsWithinLimit(order, price) ? price : null;
            default:
                if (HitsStop(price, TrailingStopPrice(order), isBuying)) return price;
                order.BestPrice = isBuying ? Math.Min(order.BestPrice!.Value, price) : Math.Max(order.BestPrice!.Value, price);
                return null;
        }
    }

    /// <summary>The same with a whole day of prices, for an order that was there before the market opened.</summary>
    private static decimal? PriceInDay(Order order, Bar bar)
    {
        if (PriceAtTick(order, bar.Open) is decimal atOpen) return atOpen;
        var isBuying = order.Side is OrderSide.Buy or OrderSide.Cover;
        // The day's worst price for a stop, and its best one for a limit.
        var (towardStop, towardLimit) = isBuying ? (bar.High, bar.Low) : (bar.Low, bar.High);
        switch (order.Type)
        {
            case OrderType.Limit:
                return IsWithinLimit(order, towardLimit) ? order.LimitPrice : null;
            case OrderType.Stop:
                return HitsStop(towardStop, order.StopPrice!.Value, isBuying) ? order.StopPrice : null;
            case OrderType.StopLimit:
                if (order.Triggered) return IsWithinLimit(order, towardLimit) ? order.LimitPrice : null;
                order.Triggered = HitsStop(towardStop, order.StopPrice!.Value, isBuying);
                return order.Triggered && IsWithinLimit(order, order.StopPrice.Value) ? order.StopPrice : null;
            case OrderType.TrailingStop:
                var stop = TrailingStopPrice(order);
                if (HitsStop(towardStop, stop, isBuying)) return stop;
                order.BestPrice = isBuying ? Math.Min(order.BestPrice!.Value, bar.Low) : Math.Max(order.BestPrice!.Value, bar.High);
                return null;
            default:
                return null;
        }
    }

    private static bool IsWithinLimit(Order order, decimal price) =>
        order.Side is OrderSide.Buy or OrderSide.Cover ? price <= order.LimitPrice : price >= order.LimitPrice;

    private static bool HitsStop(decimal price, decimal stop, bool isBuying) => isBuying ? price >= stop : price <= stop;

    private static decimal TrailingStopPrice(Order order) =>
        order.BestPrice!.Value * (order.Side is OrderSide.Buy or OrderSide.Cover ? 1 + order.TrailShare!.Value : 1 - order.TrailShare!.Value);

    private void Fill(Order order, decimal marketPrice)
    {
        if (order.Option is not null)
        {
            FillOption(order, OptionPrice(order.Symbol, order.Option, marketPrice));
            return;
        }

        var closes = order.Side is OrderSide.Sell or OrderSide.Cover;
        if (closes)
        {
            // No day trading: what was opened today can be closed from tomorrow on.
            var positions = order.Side is OrderSide.Sell ? state.Positions : state.Shorts;
            var position = positions.Find(candidate => candidate.Symbol == order.Symbol);
            if (position is null || position.Units < order.Units) { Reject(order, "the units are gone"); return; }
            if (position.Lots.Where(lot => lot.OpenedOn < Today).Sum(lot => lot.Units) < order.Units) return;
        }
        else if (UnitsOf(order.Side is OrderSide.Buy ? state.Shorts : state.Positions, order.Symbol) > 0)
        {
            // Two waiting orders in opposite directions: the first one filled decides.
            Reject(order, order.Side is OrderSide.Buy ? "you are short this symbol now" : "you own this symbol now");
            return;
        }
        else if (!FitToFunds(order, marketPrice))
        {
            return;
        }

        var trade = TradeAt(order, marketPrice);
        Remove(order);
        switch (order.Side)
        {
            case OrderSide.Buy: Buy(order.Symbol, order.Units, trade); break;
            case OrderSide.Sell: Sell(order.Symbol, order.Units, trade); break;
            case OrderSide.Short: SellShort(order.Symbol, order.Units, trade); break;
            case OrderSide.Cover: Cover(order.Symbol, order.Units, trade); break;
        }
        if (order.TwinId is int twinId && state.Orders.Find(candidate => candidate.Id == twinId) is { } twin) state.Orders.Remove(twin);
        if (!closes) PlaceExits(order);
    }

    /// <summary>
    /// The price moved since the order was placed: buys a bit less when the money is just short, and rejects
    /// the order when far too much is missing.
    /// </summary>
    private bool FitToFunds(Order order, decimal marketPrice)
    {
        const decimal smallestPart = 0.8m;
        var need = NeedOf(order, marketPrice);
        var funds = AvailableFunds(except: order);
        if (need <= Math.Max(0, funds)) return true;
        var part = funds / need * 0.999m;
        var units = RoundDown(order.Units * part, AssetOf(order.Symbol).Type is AssetType.Crypto ? 8 : 4);
        if (order.Option is not null || part < smallestPart || units <= 0) { Reject(order, "not enough money"); return false; }
        order.Units = units;
        return true;
    }

    private void Reject(Order order, string reason)
    {
        Remove(order);
        Log("order", order.Symbol, "Order rejected, " + reason + ": " + Describe(order), null, null);
    }

    /// <summary>The take profit and stop loss of a filled order, each cancelling the other.</summary>
    private void PlaceExits(Order entry)
    {
        var side = entry.Side is OrderSide.Buy ? OrderSide.Sell : OrderSide.Cover;
        Order Exit(OrderType type, decimal price) => new()
        {
            Id = state.NextId(), Side = side, Type = type, Symbol = entry.Symbol, Units = entry.Units, PlacedAt = now,
            LimitPrice = type is OrderType.Limit ? price : null, StopPrice = type is OrderType.Stop ? price : null,
        };
        var profit = entry.TakeProfit is decimal takeProfit ? Exit(OrderType.Limit, takeProfit) : null;
        var loss = entry.StopLoss is decimal stopLoss ? Exit(OrderType.Stop, stopLoss) : null;
        if (profit is not null && loss is not null) (profit.TwinId, loss.TwinId) = (loss.Id, profit.Id);
        if (profit is not null) state.Orders.Add(profit);
        if (loss is not null) state.Orders.Add(loss);
    }

    private void Buy(string symbol, decimal units, Trade trade)
    {
        var asset = AssetOf(symbol);
        var total = trade.Value + trade.Costs;
        Pay(asset.Currency, total);
        AddLot(state.Positions, symbol, units, total / units, asset.Currency);
        state.Taxes.Turnover += ToCity(trade.Value, asset.Currency);
        LogTrade("buy", "Bought ", asset, units, trade, -total);
    }

    private void Sell(string symbol, decimal units, Trade trade)
    {
        var asset = AssetOf(symbol);
        var total = trade.Value - trade.Costs;
        Receive(asset.Currency, total);
        var gain = CloseLots(state.Positions, asset, units, ToCity(total / units, asset.Currency), isShort: false);
        state.Taxes.Turnover += ToCity(trade.Value, asset.Currency);
        LogTrade("sell", "Sold ", asset, units, trade, total, gain);
    }

    private void SellShort(string symbol, decimal units, Trade trade)
    {
        var asset = AssetOf(symbol);
        var total = trade.Value - trade.Costs;
        Receive(asset.Currency, total);
        AddLot(state.Shorts, symbol, units, total / units, asset.Currency);
        state.Taxes.Turnover += ToCity(trade.Value, asset.Currency);
        LogTrade("short", "Sold short ", asset, units, trade, total);
    }

    private void Cover(string symbol, decimal units, Trade trade)
    {
        var asset = AssetOf(symbol);
        var total = trade.Value + trade.Costs;
        Pay(asset.Currency, total);
        var gain = CloseLots(state.Shorts, asset, units, ToCity(total / units, asset.Currency), isShort: true);
        state.Taxes.Turnover += ToCity(trade.Value, asset.Currency);
        LogTrade("cover", "Bought back ", asset, units, trade, -total, gain);
    }

    private void AddLot(List<Position> positions, string symbol, decimal units, decimal price, string currency)
    {
        var position = positions.Find(candidate => candidate.Symbol == symbol);
        if (position is null) positions.Add(position = new Position { Symbol = symbol });
        position.Lots.Add(new Lot { Units = units, Price = Math.Round(price, 8), CityPrice = Math.Round(ToCity(price, currency), 8), OpenedOn = Today });
    }

    /// <summary>Takes units from the oldest lots and books the gain for the tax office. Returns the gain in the city's currency.</summary>
    private decimal CloseLots(List<Position> positions, Asset asset, decimal units, decimal cityPrice, bool isShort)
    {
        var position = positions.First(candidate => candidate.Symbol == asset.Symbol);
        decimal total = 0;
        while (units > 0)
        {
            var lot = position.Lots[0];
            var closed = Math.Min(units, lot.Units);
            var gain = closed * (isShort ? lot.CityPrice - cityPrice : cityPrice - lot.CityPrice);
            BookGain(asset.Type, isShort ? 0 : Today.DayNumber - lot.OpenedOn.DayNumber, gain);
            total += gain;
            units -= closed;
            lot.Units -= closed;
            if (lot.Units == 0) position.Lots.RemoveAt(0);
        }
        if (position.Lots.Count == 0) positions.Remove(position);
        return total;
    }

    private void FillExchange(Order order)
    {
        if (order.Units > CashOf(order.Symbol)) { Reject(order, "not enough " + order.Symbol); return; }
        Remove(order);
        var received = market.Convert(order.Units, order.Symbol, order.ToCurrency!) * (1 - ExchangeFee);
        Receive(order.Symbol, -order.Units);
        Receive(order.ToCurrency!, received);
        Log("exchange", null, "Exchanged " + Money(order.Units, order.Symbol) + " into " + order.ToCurrency, received, order.ToCurrency);
    }

    // ----- Options -----

    private void FillOption(Order order, decimal value)
    {
        var asset = AssetOf(order.Symbol);
        var contract = order.Option!;
        var isBuying = order.Side is OrderSide.Buy;
        var opposite = FindOption(order.Symbol, contract, written: isBuying);
        if (opposite is not null && opposite.OpenedOn >= Today) return;
        if (opposite is null && contract.Expiry <= Today) { Reject(order, "the option expired"); return; }
        if (opposite is null && !FitToFunds(order, value)) return;
        if (opposite is not null && opposite.Contracts < order.Units) { Reject(order, "the contracts are gone"); return; }

        var trade = TradeAt(order, value);
        var units = order.Units * UnitsPerContractOf(order);
        var total = isBuying ? trade.Value + trade.Costs : trade.Value - trade.Costs;
        Remove(order);
        if (isBuying) Pay(asset.Currency, total);
        else Receive(asset.Currency, total);
        decimal? gain = null;
        if (opposite is not null)
        {
            gain = units * (isBuying ? opposite.CityPrice - ToCity(total / units, asset.Currency) : ToCity(total / units, asset.Currency) - opposite.CityPrice);
            BookGain(asset.Type, isBuying ? 0 : Today.DayNumber - opposite.OpenedOn.DayNumber, gain.Value);
            opposite.Contracts -= order.Units;
            if (opposite.Contracts == 0) state.Options.Remove(opposite);
        }
        else
        {
            state.Options.Add(new OptionPosition
            {
                Id = state.NextId(), Symbol = order.Symbol, Contract = contract, Written = !isBuying, Contracts = order.Units, UnitsPerContract = Broker.OptionUnits,
                Price = Math.Round(total / units, 8), CityPrice = Math.Round(ToCity(total / units, asset.Currency), 8), OpenedOn = Today,
            });
        }
        state.Taxes.Turnover += ToCity(trade.Value, asset.Currency);
        Log("option", order.Symbol, (isBuying ? "Bought " : "Sold ") + Describe(asset.Symbol, contract, order.Units) + " at " + Money(trade.Price, asset.Currency) + GainText(gain),
            isBuying ? -total : total, asset.Currency);
    }

    /// <summary>Expired options are paid out in cash at the closing price; worthless ones disappear.</summary>
    private void ExpireOptions(DateOnly day)
    {
        foreach (var option in state.Options.Where(option => option.Contract.Expiry <= day).ToList())
        {
            var asset = AssetOf(option.Symbol);
            var value = OptionPricing.ValueAtExpiry(option.Contract, PriceOf(option.Symbol)) * option.Units;
            if (option.Written) Pay(asset.Currency, value);
            else Receive(asset.Currency, value);
            var cityValue = ToCity(value, asset.Currency);
            var gain = option.Written ? option.CityPrice * option.Units - cityValue : cityValue - option.CityPrice * option.Units;
            BookGain(asset.Type, option.Written ? 0 : day.DayNumber - option.OpenedOn.DayNumber, gain);
            state.Options.Remove(option);
            Log("option", option.Symbol, "Expired" + (value == 0 ? " worthless" : "") + ": " + Describe(asset.Symbol, option.Contract, option.Contracts) + GainText(gain),
                option.Written ? -value : value, asset.Currency);
        }
        // An order for an option that no longer exists.
        foreach (var order in state.Orders.Where(order => order.Option is not null && order.Option.Expiry <= day).ToList()) Reject(order, "the option expired");
    }

    /// <summary>One position per contract and direction, the oldest first.</summary>
    private OptionPosition? FindOption(string symbol, OptionContract contract, bool written) =>
        state.Options.Find(option => option.Symbol == symbol && option.Contract == contract && option.Written == written);

    private decimal UnitsPerContractOf(Order order) =>
        FindOption(order.Symbol, order.Option!, written: order.Side is OrderSide.Buy)?.UnitsPerContract ?? Broker.OptionUnits;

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

    private static string Describe(string symbol, OptionContract contract, decimal contracts) =>
        Number(contracts) + " " + symbol + " " + contract.Expiry.ToString("d MMM yyyy", System.Globalization.CultureInfo.InvariantCulture) + " "
        + Number(contract.Strike) + " " + (contract.Kind is OptionKind.Call ? "call" : "put");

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
