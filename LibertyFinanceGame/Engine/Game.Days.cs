using LibertyFinanceGame.Rules;

namespace LibertyFinanceGame.Engine;

public sealed partial class Game
{
    /// <summary>
    /// Settles the next day with its closing prices, as a broker's back office does at night. Always one day
    /// at a time and in order, so a game nobody opened for a month ends up the same as one watched daily.
    /// </summary>
    public void CloseDay(Market closed)
    {
        if (closed.Day != Today) throw new InvalidOperationException("Expected the market of " + Today + ", not of " + closed.Day + ".");
        if (state.Bankrupt) return;
        market = closed;
        now = closed.Day.ToDateTime(new TimeOnly(21, 0), DateTimeKind.Utc);

        ApplySplits();
        PayDividends();
        FillAtClose(closed.Day);
        RunPlans();
        ExpireOptions(closed.Day);
        AccrueInterest();
        AccrueWealthTax();
        if (closed.Day.AddDays(1).Day == 1) SettleMonth(closed.Day);
        if (closed.Day is { Month: 12, Day: 31 }) PayYearlyTaxes();
        CoverDebts();

        state.LastDay = closed.Day;
        TakeSnapshot(closed.Day, ReturnIndexNow());
    }

    /// <summary>The return since the start, with what the investments made since the last close.</summary>
    private decimal ReturnIndexNow()
    {
        // Measured on the whole wealth, and on three months of living costs at least: a lucky bet with
        // pocket money is no 900% on the scoreboard.
        var smallestBase = CityToDollars(city.LivingCostsPerYear) / 4;
        var result = BrokerValue - state.BrokerValueAtClose - state.FlowsSinceClose;
        return state.ReturnIndex * (1 + Math.Max(-0.99m, result / Math.Max(smallestBase, state.NetWorthAtClose)));
    }

    private void TakeSnapshot(DateOnly day, decimal returnIndex)
    {
        state.ReturnIndex = Math.Round(returnIndex, 8);
        state.BrokerValueAtClose = Math.Round(BrokerValue, 4);
        state.NetWorthAtClose = Math.Round(NetWorth, 4);
        state.CurrencyAtClose = market.DollarsOf(state.Currency);
        state.FlowsSinceClose = 0;
        Snapshots.Add(new DaySnapshot(day, Math.Round(NetWorth, 2), Math.Round(InvestedValue, 2), Math.Round(CashTotal, 2), state.ReturnIndex, Math.Round(Freedom(NetWorth), 4)));
    }

    private void ApplySplits()
    {
        foreach (var (symbol, ratio) in market.Splits)
        {
            var touched = false;
            foreach (var lot in state.Positions.Concat(state.Shorts).Where(position => position.Symbol == symbol).SelectMany(position => position.Lots))
            {
                lot.Units *= ratio;
                lot.Price /= ratio;
                lot.CityPrice /= ratio;
                touched = true;
            }
            foreach (var option in state.Options.Where(option => option.Symbol == symbol))
            {
                option.Contract = option.Contract with { Strike = option.Contract.Strike / ratio };
                option.UnitsPerContract *= ratio;
                option.Price /= ratio;
                option.CityPrice /= ratio;
                touched = true;
            }
            foreach (var order in state.Orders.Where(order => order.Symbol == symbol && order.Side is not OrderSide.Exchange).ToList())
            {
                // The contract of a waiting option order no longer exists.
                if (order.Option is not null) { Reject(order, "the share was split"); continue; }
                order.Units *= ratio;
                order.LimitPrice /= ratio;
                order.StopPrice /= ratio;
                order.BestPrice /= ratio;
                order.TakeProfit /= ratio;
                order.StopLoss /= ratio;
            }
            if (touched) Log("split", symbol, "Share split: " + Number(Math.Round(ratio, 4)) + " for 1", null, null);
        }
    }

    private void PayDividends()
    {
        foreach (var dividend in market.Dividends)
        {
            var asset = AssetOf(dividend.Symbol);
            var units = UnitsBefore(state.Positions, dividend);
            if (units > 0)
            {
                var gross = units * dividend.Amount;
                var withheld = asset.Exchange.Country == city.Country ? 0 : gross * asset.Exchange.DividendWithholding;
                Receive(asset.Currency, gross - withheld);
                state.Taxes.Income += ToCity(gross, asset.Currency);
                state.Taxes.Withheld += ToCity(withheld, asset.Currency);
                Log("dividend", asset.Symbol, "Dividend of " + Number(units) + " " + asset.Symbol + (withheld > 0 ? ", " + Money(withheld, asset.Currency) + " tax kept back" : ""),
                    gross - withheld, asset.Currency);
                if (state.ReinvestDividends) Reinvest(asset, gross - withheld);
            }
            var borrowed = UnitsBefore(state.Shorts, dividend);
            if (borrowed > 0)
            {
                Pay(asset.Currency, borrowed * dividend.Amount);
                Log("dividend", asset.Symbol, "Dividend owed on " + Number(borrowed) + " borrowed " + asset.Symbol, -borrowed * dividend.Amount, asset.Currency);
            }
        }
    }

    private static decimal UnitsBefore(List<Position> positions, Dividend dividend) =>
        positions.Find(position => position.Symbol == dividend.Symbol)?.Lots.Where(lot => lot.OpenedOn < dividend.Day).Sum(lot => lot.Units) ?? 0;

    private void Reinvest(Asset asset, decimal amount)
    {
        var price = PriceOf(asset.Symbol);
        var units = RoundDown(amount / price, 6);
        if (units <= 0) return;
        Buy(asset.Symbol, units, new Trade(price, units * price, 0, 0));
    }

    private void RunPlans()
    {
        foreach (var plan in state.Plans.Where(plan => plan.NextOn <= Today))
        {
            // Waits for a day on which the asset trades.
            if (!market.Bars.TryGetValue(plan.Symbol, out var bar)) continue;
            plan.NextOn = plan.Weekly ? Today.AddDays(7) : Today.AddMonths(1);
            var currency = AssetOf(plan.Symbol).Currency;
            try
            {
                var request = new OrderRequest { Side = OrderSide.Buy, Symbol = plan.Symbol, Amount = market.Convert(plan.Amount, state.Currency, currency) };
                var order = MakeOrder(request);
                CheckFunds(order, NeedOf(order));
                Buy(order.Symbol, order.Units, TradeAt(order, bar.Close));
            }
            catch (GameRuleException exception)
            {
                Log("plan", plan.Symbol, "Savings plan skipped. " + exception.Message, null, null);
            }
        }
    }

    private void AccrueInterest()
    {
        foreach (var (currency, balance) in state.Cash.ToList())
        {
            if (balance > 0)
            {
                var interest = balance * Broker.CashRate(currency) / 365;
                Receive(currency, interest);
                state.Taxes.Income += ToCity(interest, currency);
                state.Month.InterestEarned += ToCity(interest, currency);
            }
            else
            {
                var interest = -balance * Broker.LoanRate(currency, state.Margin, level.BrokerFeeFactor) / 365;
                Receive(currency, -interest);
                state.Month.InterestPaid += ToCity(interest, currency);
            }
        }
        foreach (var position in state.Shorts)
        {
            var currency = AssetOf(position.Symbol).Currency;
            var fee = position.Units * PriceOf(position.Symbol) * Broker.BorrowFee * level.BrokerFeeFactor / 365;
            Receive(currency, -fee);
            state.Month.BorrowFees += ToCity(fee, currency);
        }
    }

    // ----- Trouble -----

    /// <summary>
    /// The margin call and the overdraft. A broker does not wait: when the positions are no longer covered it
    /// closes some at the closing price. Whoever owes more than a month's salary has to sell, first
    /// investments, then watches, cars and homes. With nothing left to sell and half a year of salary owed, the game is over.
    /// </summary>
    private void CoverDebts()
    {
        if (!state.Margin) RepayOverdraft();
        if (BrokerValue < Requirement().Maintenance)
        {
            Log("margin", null, "Margin call: your positions are no longer covered, the broker sells", null, null);
            // Sells until a tenth more than needed is there again.
            CloseInvestments(() => BrokerValue >= Requirement().Maintenance * 1.1m);
        }

        var monthlySalary = CityToDollars(MonthlyBudget().NetSalary);
        var canBorrow = state.Margin && (state.Positions.Count > 0 || state.Shorts.Count > 0);
        if (canBorrow || CashTotal >= -monthlySalary) return;
        if (state.Positions.Count + state.Options.Count > 0)
        {
            Log("margin", null, "Overdraft too high: the broker sells investments", null, null);
            CloseInvestments(() => CashTotal >= 0);
        }

        const decimal quickSale = 0.9m;
        foreach (var watch in state.Watches.OrderByDescending(WatchValue).ToList())
            if (CashTotal < 0) { state.Watches.Remove(watch); Live("watch", "Sold to pay debts: " + WatchOf(watch.Model).Name, WatchValue(watch) * quickSale); }
        foreach (var car in state.Cars.OrderByDescending(CarValue).ToList())
            if (CashTotal < 0) { state.Cars.Remove(car); Live("car", "Sold to pay debts: " + CarOf(car.Model).Name, CarValue(car) * Catalog.CarDealerShare * quickSale); }
        foreach (var home in state.Homes.OrderBy(home => home.LivedIn).ToList())
            if (CashTotal < 0) SellHome(home, quickSale);

        const int monthsUntilBankrupt = 6;
        if (CashTotal >= -monthlySalary * monthsUntilBankrupt) return;
        state.Bankrupt = true;
        state.Orders.Clear();
        state.Plans.Clear();
        Log("bankrupt", null, "Bankrupt: nothing left to sell, and too much owed", null, null);
    }

    /// <summary>Without a margin account no currency stays below zero while another one has money.</summary>
    private void RepayOverdraft()
    {
        foreach (var (currency, balance) in state.Cash.Where(wallet => wallet.Value < 0).ToList())
        {
            if (!state.Cash.Values.Any(other => other > 0)) return;
            // Pays the debt as if it were a bill: what is missing comes from the other currencies.
            state.Cash.Remove(currency);
            Pay(currency, -balance);
        }
    }

    /// <summary>Closes options, short positions, then long ones from the largest on, whatever day they were opened.</summary>
    private void CloseInvestments(Func<bool> isEnough)
    {
        foreach (var order in state.Orders.Where(order => order.Side is not OrderSide.Exchange).ToList()) Reject(order, "margin call");
        foreach (var option in state.Options.ToList())
        {
            if (isEnough()) break;
            CloseOption(option);
        }
        foreach (var position in state.Shorts.ToList())
        {
            if (isEnough()) break;
            var order = ClosingOrder(OrderSide.Cover, position);
            Cover(position.Symbol, position.Units, TradeAt(order, PriceOf(position.Symbol)));
        }
        foreach (var position in state.Positions.OrderByDescending(PositionValue).ToList())
        {
            if (isEnough()) break;
            // Shares that cover a written call go together with it.
            foreach (var option in state.Options.Where(option => option.Symbol == position.Symbol && option.Written && option.Contract.Kind is OptionKind.Call).ToList()) CloseOption(option);
            var order = ClosingOrder(OrderSide.Sell, position);
            Sell(position.Symbol, position.Units, TradeAt(order, PriceOf(position.Symbol)));
        }
        if (!state.Margin) RepayOverdraft();
    }

    private Order ClosingOrder(OrderSide side, Position position) => new()
    {
        Id = 0, Side = side, Type = OrderType.Market, Symbol = position.Symbol, Units = position.Units, PlacedAt = now,
    };

    private void CloseOption(OptionPosition option)
    {
        var asset = AssetOf(option.Symbol);
        var value = option.Units * OptionPrice(option.Symbol, option.Contract, PriceOf(option.Symbol));
        if (option.Written) Pay(asset.Currency, value);
        else Receive(asset.Currency, value);
        var gain = ToCity(value, asset.Currency) - option.CityPrice * option.Units;
        BookGain(asset.Type, option.Written ? 0 : Today.DayNumber - option.OpenedOn.DayNumber, option.Written ? -gain : gain);
        state.Options.Remove(option);
        Log("option", option.Symbol, "Closed by the broker: " + Describe(option.Symbol, option.Contract, option.Contracts), option.Written ? -value : value, asset.Currency);
    }
}
