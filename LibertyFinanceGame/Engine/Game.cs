using System.Globalization;
using LibertyFinanceGame.Rules;

namespace LibertyFinanceGame.Engine;

/// <summary>The player asked for something the rules do not allow. The message is shown to them.</summary>
public sealed class GameRuleException(string message) : Exception(message);

/// <summary>Something that happened, for the activity list. Amount: money in (positive) or out.</summary>
public sealed record ActivityEntry(DateOnly Day, DateTime HappenedAt, string Kind, string? Symbol, string Text, decimal? Amount, string? Currency);

/// <summary>A settled day. Money in dollars.</summary>
public sealed record DaySnapshot(DateOnly Day, decimal NetWorth, decimal Invested, decimal Cash, decimal ReturnIndex, decimal Freedom);

/// <summary>
/// One game with the rules on top of its state: the only place where a game changes. It never asks the
/// player's browser for a price, a time or a result; it gets the market from the server.
/// Parts: Game.Orders (trading), Game.Days (closing a day), Game.Life (homes, cars, watches), Game.Taxes.
/// </summary>
public sealed partial class Game(GameState state, Market market, DateTime now)
{
    private readonly City city = Cities.Get(state.City);
    private readonly Level level = Levels.Get(state.Level);
    private Market market = market;
    private DateTime now = now;

    public GameState State => state;
    public Market Market => market;
    public City City => city;
    public Level Level => level;

    /// <summary>What happened since this object was made, to be saved with the state.</summary>
    public List<ActivityEntry> Entries { get; } = [];
    public List<DaySnapshot> Snapshots { get; } = [];

    /// <summary>The day being played: the first one that is not settled yet.</summary>
    public DateOnly Today => state.LastDay.AddDays(1);

    public static Game Start(string cityId, string levelId, string currency, Market market, DateTime now)
    {
        var city = Cities.Find(cityId) ?? throw new GameRuleException("Unknown city.");
        var level = Levels.Find(levelId) ?? throw new GameRuleException("Unknown level.");
        if (!Broker.Currencies.Contains(currency)) throw new GameRuleException("The broker has no accounts in " + currency + ".");

        var state = new GameState
        {
            City = city.Id, Level = level.Id, Currency = currency, FirstDay = market.Day.AddDays(1), LastDay = market.Day,
        };
        var game = new Game(state, market, now);
        // The start money arrives in the account's currency, without an exchange fee.
        var startMoney = Math.Round(city.LivingCostsPerYear * level.StartYears, 2);
        state.Cash[currency] = Math.Round(market.Convert(startMoney, city.Currency, currency), 2);
        if (level.DebtYears > 0)
        {
            var debt = Math.Round(city.LivingCostsPerYear * level.DebtYears, 2);
            state.Loan = new PersonalLoan { Balance = debt, Payment = Annuity(debt, Levels.PersonalLoanRate, Levels.PersonalLoanMonths) };
        }
        game.Log("start", null, level.Name + " in " + city.Name + ": " + level.Title, state.Cash[currency], currency);
        game.TakeSnapshot(state.LastDay, 1);
        return game;
    }

    /// <summary>True the first time a request id is seen.</summary>
    public bool IsNewRequest(Guid requestId)
    {
        const int remembered = 40;
        if (state.Requests.Contains(requestId)) return false;
        state.Requests.Add(requestId);
        if (state.Requests.Count > remembered) state.Requests.RemoveAt(0);
        return true;
    }

    // ----- Money -----

    private decimal CashOf(string currency) => state.Cash.GetValueOrDefault(currency);

    private void Receive(string currency, decimal amount)
    {
        var balance = Math.Round(CashOf(currency) + amount, 4);
        if (balance == 0) state.Cash.Remove(currency);
        else state.Cash[currency] = balance;
    }

    /// <summary>
    /// Pays in a currency. What is missing in it is exchanged from the other ones, the account's currency first;
    /// what is still missing is borrowed.
    /// </summary>
    private void Pay(string currency, decimal amount)
    {
        var missing = amount - Math.Max(0, CashOf(currency));
        if (missing > 0)
        {
            var sources = state.Cash.Where(wallet => wallet.Key != currency && wallet.Value > 0)
                .OrderByDescending(wallet => wallet.Key == state.Currency).ThenByDescending(wallet => ToDollars(wallet.Value, wallet.Key)).ToList();
            foreach (var (source, balance) in sources)
            {
                var rate = market.Convert(1, source, currency) * (1 - ExchangeFee);
                var given = Math.Min(balance, missing / rate);
                Receive(source, -given);
                Receive(currency, given * rate);
                missing -= given * rate;
                if (missing <= 0.0001m) break;
            }
        }
        Receive(currency, -amount);
    }

    /// <summary>Money for or from life, which is no result of investing.</summary>
    private void Live(string kind, string text, decimal amount, string? currency = null)
    {
        currency ??= city.Currency;
        amount = Math.Round(amount, 2);
        if (amount == 0) return;
        if (amount > 0) Receive(currency, amount);
        else Pay(currency, -amount);
        state.FlowsSinceClose += ToDollars(amount, currency);
        Log(kind, null, text, amount, currency);
    }

    private decimal ExchangeFee => Broker.ExchangeFee * level.BrokerFeeFactor;
    private decimal ToDollars(decimal amount, string currency) => amount * market.DollarsOf(currency);
    private decimal ToCity(decimal amount, string currency) => market.Convert(amount, currency, city.Currency);
    private decimal CityToDollars(decimal amount) => ToDollars(amount, city.Currency);

    private static decimal Annuity(decimal amount, decimal yearlyRate, int months)
    {
        if (amount <= 0) return 0;
        if (yearlyRate == 0) return Math.Round(amount / months, 2);
        var rate = (double)yearlyRate / 12;
        return Math.Round(amount * (decimal)(rate / (1 - Math.Pow(1 + rate, -months))), 2);
    }

    // ----- What everything is worth, in dollars -----

    private Asset AssetOf(string symbol) => market.Assets.TryGetValue(symbol, out var asset)
        ? asset
        : throw new GameRuleException("Unknown symbol " + symbol + ".");

    private decimal PriceOf(string symbol) => market.PriceOf(symbol) ?? throw new GameRuleException("There is no price for " + symbol + " yet.");

    private decimal PositionValue(Position position) => ToDollars(position.Units * PriceOf(position.Symbol), AssetOf(position.Symbol).Currency);

    private decimal OptionPrice(string symbol, OptionContract contract, decimal spot) => OptionPricing.PriceOf(
        contract, spot, market.Volatilities.GetValueOrDefault(symbol, 0.3m), Broker.BaseRates.GetValueOrDefault(AssetOf(symbol).Currency), Today);

    private decimal OptionValue(OptionPosition option) =>
        ToDollars(option.Units * OptionPrice(option.Symbol, option.Contract, PriceOf(option.Symbol)), AssetOf(option.Symbol).Currency);

    private decimal CashTotal => state.Cash.Sum(wallet => ToDollars(wallet.Value, wallet.Key));

    /// <summary>What the investments are worth, borrowed shares and written options taken off.</summary>
    private decimal InvestedValue => state.Positions.Sum(PositionValue) - state.Shorts.Sum(PositionValue)
        + state.Options.Sum(option => option.Written ? -OptionValue(option) : OptionValue(option));

    private decimal BrokerValue => CashTotal + InvestedValue;

    /// <summary>Everything owned less everything owed, the taxes of the running year included.</summary>
    private decimal NetWorth => BrokerValue + CityToDollars(
        state.Homes.Sum(home => HomeValue(home) - home.Mortgage) + state.Cars.Sum(CarValue) + state.Watches.Sum(WatchValue)
        - (state.Loan?.Balance ?? 0)) - CityToDollars(TaxBill().Total);

    private decimal Freedom(decimal netWorth) => netWorth / CityToDollars(city.LivingCostsPerYear);

    // ----- Margin -----

    /// <summary>
    /// How much of the broker value the open positions need: to open more (Initial) and to stay open (Maintenance).
    /// Without a margin account everything is paid in full. A written call is covered by the shares, a written put by cash.
    /// </summary>
    private (decimal Initial, decimal Maintenance) Requirement()
    {
        decimal initial = 0, maintenance = 0;
        foreach (var position in state.Positions)
        {
            var value = PositionValue(position);
            var need = state.Margin ? Broker.MarginOf(AssetOf(position.Symbol).Type) : (Initial: 1, Maintenance: 0);
            initial += value * need.Initial;
            maintenance += value * need.Maintenance;
        }
        foreach (var position in state.Shorts)
        {
            var value = PositionValue(position);
            initial += value * Broker.ShortMargin.Initial;
            maintenance += value * Broker.ShortMargin.Maintenance;
        }
        foreach (var option in state.Options)
        {
            var value = OptionValue(option);
            var need = !option.Written ? value
                : option.Contract.Kind is OptionKind.Call ? -value
                : ToDollars(option.Contract.Strike * option.Units, AssetOf(option.Symbol).Currency) - value;
            initial += need;
            maintenance += option.Written ? need : 0;
        }
        return (initial, maintenance);
    }

    /// <summary>What can still be put to work, in dollars, after the orders that are waiting.</summary>
    private decimal AvailableFunds(Order? except = null) =>
        BrokerValue - Requirement().Initial - state.Orders.Where(order => order != except).Sum(order => NeedOf(order));

    public void SetMargin(bool margin)
    {
        if (margin == state.Margin) return;
        if (margin && BrokerValue < Broker.MarginMinimum)
            throw new GameRuleException("A margin account needs at least $" + Number(Broker.MarginMinimum) + " at the broker.");
        if (!margin && (state.Shorts.Count > 0 || state.Cash.Values.Any(balance => balance < 0) || state.Orders.Any(order => order.Side is OrderSide.Short)))
            throw new GameRuleException("Pay back what you borrowed and close your short positions first.");
        state.Margin = margin;
        Log("settings", null, margin ? "Margin account opened" : "Margin account closed", null, null);
    }

    public void SetReinvestDividends(bool reinvest) => state.ReinvestDividends = reinvest;

    // ----- Activity -----

    private void Log(string kind, string? symbol, string text, decimal? amount, string? currency) =>
        Entries.Add(new ActivityEntry(Today, now, kind, symbol, text, amount is null ? null : Math.Round(amount.Value, 2), currency));

    private static string Number(decimal value) => value.ToString("#,0.########", CultureInfo.InvariantCulture);
    private static string Money(decimal value, string currency) =>
        currency + " " + value.ToString(Math.Abs(value) >= 1 ? "#,0.00" : "0.00####", CultureInfo.InvariantCulture);
}
