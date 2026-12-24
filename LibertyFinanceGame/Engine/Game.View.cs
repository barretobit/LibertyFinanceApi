using LibertyFinanceGame.Rules;

namespace LibertyFinanceGame.Engine;

// What the pages of the game show: every number is worked out here, so the browser needs no rules.
// Money is in the account's currency, except where a field says otherwise.

public sealed record WalletView(string Currency, decimal Balance, decimal InAccount, decimal DollarsPerUnit, decimal InterestRate);

/// <summary>Price, AveragePrice and Value in the asset's currency. Sellable: opened before today and not locked by a written call.</summary>
public sealed record PositionView(
    string Symbol, string Name, AssetType Type, string Currency, bool Short, decimal Units, decimal Sellable, decimal AveragePrice, decimal Price,
    decimal Value, decimal InAccount, decimal Gain, decimal? GainShare, decimal? TodayShare, decimal TodayGain, DateOnly OpenedOn);

public sealed record OptionView(
    int Id, string Symbol, OptionKind Kind, decimal Strike, DateOnly Expiry, bool Written, decimal Contracts, decimal UnitsPerContract, string Currency,
    decimal AveragePrice, decimal Price, decimal InAccount, decimal Gain, decimal Delta, decimal BreakEven, DateOnly OpenedOn);

public sealed record OrderView(
    int Id, OrderSide Side, OrderType Type, string Symbol, string Currency, decimal Units, OptionContract? Option, string? ToCurrency, decimal? LimitPrice,
    decimal? StopPrice, decimal? TrailShare, decimal? TakeProfit, decimal? StopLoss, DateOnly? GoodUntil, int? TwinId, DateTime PlacedAt, string When);

public sealed record PlanView(int Id, string Symbol, string Name, decimal Amount, bool Weekly, DateOnly NextOn);

/// <summary>In the city's currency.</summary>
public sealed record HomeView(int Id, string Type, bool LivedIn, decimal Value, decimal Paid, decimal Mortgage, decimal MonthlyPayment, decimal RentPerMonth, decimal UpkeepPerMonth, DateOnly BoughtOn);
public sealed record BelongingView(int Id, string Model, decimal Value, decimal SellPrice, decimal Paid, DateOnly BoughtOn);
public sealed record ShopItem(string Model, decimal Price, decimal CostPerMonth);
public sealed record LoanView(decimal Balance, decimal Payment, decimal Rate);

public sealed record GameView
{
    public required string City { get; init; }
    public required string Level { get; init; }
    public required string Currency { get; init; }
    public required string CityCurrency { get; init; }
    public required DateOnly FirstDay { get; init; }
    public required DateOnly LastDay { get; init; }
    public required bool Bankrupt { get; init; }
    public required bool Margin { get; init; }
    public required bool ReinvestDividends { get; init; }
    public required decimal NetWorth { get; init; }
    public required decimal TodayChange { get; init; }
    public required decimal BrokerValue { get; init; }
    public required decimal Invested { get; init; }
    public required decimal Cash { get; init; }
    public required decimal AvailableFunds { get; init; }
    public required decimal Maintenance { get; init; }
    public required decimal ReturnShare { get; init; }
    public required decimal Freedom { get; init; }
    public required IReadOnlyList<WalletView> Wallets { get; init; }
    public required IReadOnlyList<PositionView> Positions { get; init; }
    public required IReadOnlyList<OptionView> Options { get; init; }
    public required IReadOnlyList<OrderView> Orders { get; init; }
    public required IReadOnlyList<PlanView> Plans { get; init; }
    public required Budget Budget { get; init; }
    public required TaxBill Taxes { get; init; }
    public required decimal CityUnitInAccount { get; init; }
    public required IReadOnlyList<HomeView> Homes { get; init; }
    public required IReadOnlyList<BelongingView> Cars { get; init; }
    public required IReadOnlyList<BelongingView> Watches { get; init; }
    public required LoanView? Loan { get; init; }
    public required IReadOnlyList<HomeOffer> HomeOffers { get; init; }
    public required IReadOnlyList<ShopItem> CarShop { get; init; }
    public required IReadOnlyList<ShopItem> WatchShop { get; init; }
}

public sealed record OptionQuote(decimal Strike, decimal CallBid, decimal CallAsk, decimal CallDelta, decimal PutBid, decimal PutAsk, decimal PutDelta);
public sealed record OptionChain(string Symbol, string Currency, decimal Price, decimal Volatility, int UnitsPerContract, IReadOnlyList<DateOnly> Expiries, DateOnly Expiry, IReadOnlyList<OptionQuote> Quotes);

public sealed partial class Game
{
    public GameView ToView()
    {
        var netWorth = NetWorth;
        var brokerValue = BrokerValue;
        var requirement = Requirement();
        return new GameView
        {
            City = city.Id, Level = level.Id, Currency = state.Currency, CityCurrency = city.Currency,
            FirstDay = state.FirstDay, LastDay = state.LastDay, Bankrupt = state.Bankrupt, Margin = state.Margin, ReinvestDividends = state.ReinvestDividends,
            NetWorth = Account(netWorth), TodayChange = Account(netWorth) - Math.Round(state.NetWorthAtClose / state.CurrencyAtClose, 2), BrokerValue = Account(brokerValue),
            Invested = Account(InvestedValue), Cash = Account(CashTotal), AvailableFunds = Account(AvailableFunds()), Maintenance = Account(requirement.Maintenance),
            ReturnShare = Math.Round(ReturnIndexNow() - 1, 6), Freedom = Math.Round(Freedom(netWorth), 4),
            Wallets = state.Cash.Select(wallet => new WalletView(wallet.Key, wallet.Value, Account(ToDollars(wallet.Value, wallet.Key)), market.DollarsOf(wallet.Key),
                wallet.Value >= 0 ? Broker.CashRate(wallet.Key) : Broker.LoanRate(wallet.Key, state.Margin, level.BrokerFeeFactor)))
                .OrderByDescending(wallet => wallet.Currency == state.Currency).ThenByDescending(wallet => wallet.InAccount).ToList(),
            Positions = state.Positions.Select(position => View(position, false)).Concat(state.Shorts.Select(position => View(position, true)))
                .OrderByDescending(position => Math.Abs(position.InAccount)).ToList(),
            Options = state.Options.Select(View).ToList(),
            Orders = state.Orders.Select(View).ToList(),
            Plans = state.Plans.Select(plan => new PlanView(plan.Id, plan.Symbol, AssetOf(plan.Symbol).Name, plan.Amount, plan.Weekly, plan.NextOn)).ToList(),
            Budget = MonthlyBudget(), Taxes = TaxBill(), CityUnitInAccount = market.Convert(1, city.Currency, state.Currency),
            Homes = state.Homes.Select(home => new HomeView(home.Id, home.Type, home.LivedIn, HomeValue(home), home.Paid, home.Mortgage, home.MortgagePayment, RentOf(home),
                Monthly(HomeValue(home) * (city.Housing.PropertyTax + city.Housing.Upkeep)), home.BoughtOn)).ToList(),
            Cars = state.Cars.Select(car => new BelongingView(car.Id, car.Model, CarValue(car), Math.Round(CarValue(car) * Catalog.CarDealerShare, 2), car.Paid, car.BoughtOn)).ToList(),
            Watches = state.Watches.Select(watch => new BelongingView(watch.Id, watch.Model, WatchValue(watch), WatchValue(watch), watch.Paid, watch.BoughtOn)).ToList(),
            Loan = state.Loan is null ? null : new LoanView(state.Loan.Balance, state.Loan.Payment, Levels.PersonalLoanRate),
            HomeOffers = Catalog.Homes.Select(OfferFor).ToList(),
            CarShop = Catalog.Cars.Select(car => new ShopItem(car.Id, CarPrice(car), CarCostPerMonth(car))).ToList(),
            WatchShop = Catalog.Watches.Select(watch => new ShopItem(watch.Id, WatchPrice(watch), 0)).ToList(),
        };
    }

    private decimal Account(decimal dollars) => Math.Round(FromDollars(dollars), 2);

    private PositionView View(Position position, bool isShort)
    {
        var asset = AssetOf(position.Symbol);
        var units = position.Units;
        var price = PriceOf(position.Symbol);
        var paid = position.Lots.Sum(lot => lot.Units * lot.Price);
        var value = units * price;
        var direction = isShort ? -1 : 1;
        var previous = market.PreviousPriceOf(position.Symbol);
        // What was bought today changes from the price paid, not from yesterday's close.
        var changeToday = position.Lots.Sum(lot => lot.Units * (price - (lot.OpenedOn < Today ? previous ?? price : lot.Price)));
        var sellable = position.Lots.Where(lot => lot.OpenedOn < Today).Sum(lot => lot.Units) - (isShort ? 0 : LockedUnits(position.Symbol));
        return new PositionView(asset.Symbol, asset.Name, asset.Type, asset.Currency, isShort, units, Math.Max(0, sellable), paid / units, price, value,
            Account(ToDollars(value * direction, asset.Currency)), Account(ToDollars((value - paid) * direction, asset.Currency)), paid == 0 ? null : (value - paid) * direction / paid,
            previous is > 0 ? price / previous - 1 : null, Account(ToDollars(changeToday * direction, asset.Currency)), position.Lots.Min(lot => lot.OpenedOn));
    }

    private OptionView View(OptionPosition option)
    {
        var asset = AssetOf(option.Symbol);
        var price = OptionPrice(option.Symbol, option.Contract, PriceOf(option.Symbol));
        var direction = option.Written ? -1 : 1;
        var delta = OptionPricing.DeltaOf(option.Contract, PriceOf(option.Symbol), market.Volatilities.GetValueOrDefault(option.Symbol, 0.3m), Broker.BaseRates.GetValueOrDefault(asset.Currency), Today);
        return new OptionView(option.Id, option.Symbol, option.Contract.Kind, option.Contract.Strike, option.Contract.Expiry, option.Written, option.Contracts, option.UnitsPerContract,
            asset.Currency, option.Price, price, Account(ToDollars(price * option.Units * direction, asset.Currency)),
            Account(ToDollars((price - option.Price) * option.Units * direction, asset.Currency)), Math.Round(delta, 3),
            option.Contract.Strike + (option.Contract.Kind is OptionKind.Call ? option.Price : -option.Price), option.OpenedOn);
    }

    private OrderView View(Order order) => new(
        order.Id, order.Side, order.Type, order.Symbol, order.Side is OrderSide.Exchange ? order.Symbol : AssetOf(order.Symbol).Currency, order.Units, order.Option, order.ToCurrency,
        order.LimitPrice, order.Type is OrderType.TrailingStop ? Math.Round(TrailingStopPrice(order), 4) : order.StopPrice, order.TrailShare, order.TakeProfit, order.StopLoss, order.GoodUntil, order.TwinId, order.PlacedAt, WhenFilled(order));

    public OptionChain OptionsOf(string symbol, DateOnly? expiry)
    {
        var asset = AssetOf(symbol);
        if (!Broker.HasOptions(symbol, asset.Type)) throw new GameRuleException("There are no options on " + symbol + ".");
        var price = PriceOf(symbol);
        var volatility = market.Volatilities.GetValueOrDefault(symbol, 0.3m);
        var rate = Broker.BaseRates.GetValueOrDefault(asset.Currency);
        var expiries = OptionPricing.ExpiriesAfter(Today);
        var chosen = expiry is DateOnly day && expiries.Contains(day) ? day : expiries[0];
        (decimal Bid, decimal Ask) Prices(OptionContract contract)
        {
            var value = OptionPricing.PriceOf(contract, price, volatility, rate, Today);
            return (Broker.OptionBid(value), Broker.OptionAsk(value));
        }
        var quotes = OptionPricing.StrikesAround(price).Select(strike =>
        {
            var call = new OptionContract(OptionKind.Call, strike, chosen);
            var put = call with { Kind = OptionKind.Put };
            var (callBid, callAsk) = Prices(call);
            var (putBid, putAsk) = Prices(put);
            return new OptionQuote(strike, callBid, callAsk, OptionPricing.DeltaOf(call, price, volatility, rate, Today), putBid, putAsk, OptionPricing.DeltaOf(put, price, volatility, rate, Today));
        }).ToList();
        var daysLeft = chosen.DayNumber - Today.DayNumber;
        return new OptionChain(symbol, asset.Currency, price, (decimal)OptionPricing.MarketVolatility(volatility, daysLeft), Broker.OptionUnits, expiries, chosen, quotes);
    }
}
