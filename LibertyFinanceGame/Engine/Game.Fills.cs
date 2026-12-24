using LibertyFinanceGame.Rules;

namespace LibertyFinanceGame.Engine;

/// <summary>Filling orders with live prices or the prices of a closed day, and what a trade changes.</summary>
public sealed partial class Game
{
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
}
