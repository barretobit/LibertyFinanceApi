using System.Text.Json.Serialization;

namespace LibertyFinanceGame.Engine;

/// <summary>Everything a game remembers, saved as JSON in game.Games.State. Money is in the currency the name or comment says.</summary>
public sealed class GameState
{
    public required string City { get; init; }
    public required string Level { get; init; }
    /// <summary>The currency of the account: totals are shown in it, and other currencies are bought with it.</summary>
    public required string Currency { get; set; }
    /// <summary>The first day that counts.</summary>
    public required DateOnly FirstDay { get; init; }
    /// <summary>The last settled day.</summary>
    public required DateOnly LastDay { get; set; }

    /// <summary>Money per currency. Below zero: borrowed from the broker, or an overdraft without a margin account.</summary>
    public Dictionary<string, decimal> Cash { get; init; } = [];
    public bool Margin { get; set; }
    public bool ReinvestDividends { get; set; }

    public List<Position> Positions { get; init; } = [];
    public List<Position> Shorts { get; init; } = [];
    public List<OptionPosition> Options { get; init; } = [];
    public List<Order> Orders { get; init; } = [];
    public List<SavingsPlan> Plans { get; init; } = [];

    public List<Home> Homes { get; init; } = [];
    public List<Belonging> Cars { get; init; } = [];
    public List<Belonging> Watches { get; init; } = [];
    public PersonalLoan? Loan { get; set; }

    public TaxYear Taxes { get; set; } = new();
    public MonthTotals Month { get; set; } = new();

    /// <summary>In dollars at the last close: the whole net worth, and the part at the broker (cash, positions, options).</summary>
    public decimal NetWorthAtClose { get; set; }
    public decimal BrokerValueAtClose { get; set; }
    /// <summary>Dollars per unit of the account's currency at the last close: the change since then is shown in that currency.</summary>
    public decimal CurrencyAtClose { get; set; }
    /// <summary>In dollars since the last close: money that came in or went out for another reason than investing.</summary>
    public decimal FlowsSinceClose { get; set; }
    public decimal ReturnIndex { get; set; } = 1;
    public bool Bankrupt { get; set; }

    public int LastId { get; set; }
    /// <summary>The ids of the latest requests, so that one sent twice counts once.</summary>
    public List<Guid> Requests { get; init; } = [];

    public int NextId() => ++LastId;
}

/// <summary>Units bought (or sold short) together. Price per unit in the asset's currency, CityPrice in the city's, both with the costs of the trade.</summary>
public sealed class Lot
{
    public required decimal Units { get; set; }
    public required decimal Price { get; set; }
    public required decimal CityPrice { get; set; }
    public required DateOnly OpenedOn { get; init; }
}

public sealed class Position
{
    public required string Symbol { get; init; }
    public List<Lot> Lots { get; init; } = [];
    public decimal Units => Lots.Sum(lot => lot.Units);
}

[JsonConverter(typeof(JsonStringEnumConverter<OptionKind>))]
public enum OptionKind { Call, Put }

public sealed record OptionContract(OptionKind Kind, decimal Strike, DateOnly Expiry);

/// <summary>Contracts of one option. Written: sold by the player, who owes what they are worth. UnitsPerContract changes with a share split.</summary>
public sealed class OptionPosition
{
    public required int Id { get; init; }
    public required string Symbol { get; init; }
    public required OptionContract Contract { get; set; }
    public required bool Written { get; init; }
    public required decimal Contracts { get; set; }
    public required decimal UnitsPerContract { get; set; }
    /// <summary>Per unit, in the asset's and in the city's currency, with the costs of the trade.</summary>
    public required decimal Price { get; set; }
    public required decimal CityPrice { get; set; }
    public required DateOnly OpenedOn { get; init; }
    public decimal Units => Contracts * UnitsPerContract;
}

[JsonConverter(typeof(JsonStringEnumConverter<OrderSide>))]
public enum OrderSide { Buy, Sell, Short, Cover, Exchange }

[JsonConverter(typeof(JsonStringEnumConverter<OrderType>))]
public enum OrderType { Market, Limit, Stop, StopLimit, TrailingStop }

/// <summary>An order waiting for a price that is newer than itself.</summary>
public sealed class Order
{
    public required int Id { get; init; }
    public required OrderSide Side { get; init; }
    public required OrderType Type { get; init; }
    /// <summary>What to trade. For an exchange: the currency to give.</summary>
    public required string Symbol { get; init; }
    /// <summary>Units, or contracts of an option. For an exchange: the money to give.</summary>
    public required decimal Units { get; set; }
    public required DateTime PlacedAt { get; init; }
    public OptionContract? Option { get; init; }
    public string? ToCurrency { get; init; }
    public decimal? LimitPrice { get; set; }
    public decimal? StopPrice { get; set; }
    /// <summary>Trailing stop: how far the price may fall from its best, as a share.</summary>
    public decimal? TrailShare { get; init; }
    public decimal? BestPrice { get; set; }
    public bool Triggered { get; set; }
    /// <summary>The last day it can be filled. Null: until it is cancelled.</summary>
    public DateOnly? GoodUntil { get; init; }
    /// <summary>On a buy or a short: orders to place once it is filled, to take the profit and to stop the loss.</summary>
    public decimal? TakeProfit { get; set; }
    public decimal? StopLoss { get; set; }
    /// <summary>The other half of a profit and loss pair: when one is filled, the other is cancelled.</summary>
    public int? TwinId { get; set; }
}

/// <summary>Buys for a fixed amount, in the account's currency, every month or every week.</summary>
public sealed class SavingsPlan
{
    public required int Id { get; init; }
    public required string Symbol { get; init; }
    public required decimal Amount { get; init; }
    public required bool Weekly { get; init; }
    public required DateOnly NextOn { get; set; }
}

/// <summary>Money in the city's currency. What it is worth follows from the city's prices of the day.</summary>
public sealed class Home
{
    public required int Id { get; init; }
    public required string Type { get; init; }
    public required decimal Paid { get; init; }
    public required DateOnly BoughtOn { get; init; }
    public required decimal Mortgage { get; set; }
    public required decimal MortgagePayment { get; set; }
    public required bool LivedIn { get; set; }
}

/// <summary>A car or a watch. Paid in the city's currency.</summary>
public sealed class Belonging
{
    public required int Id { get; init; }
    public required string Model { get; init; }
    public required decimal Paid { get; init; }
    public required DateOnly BoughtOn { get; init; }
}

/// <summary>In the city's currency.</summary>
public sealed class PersonalLoan
{
    public required decimal Balance { get; set; }
    public required decimal Payment { get; init; }
}

/// <summary>What the tax office will want to know at the end of the year, in the city's currency.</summary>
public sealed class TaxYear
{
    public decimal ShortGains { get; set; }
    public decimal LongGains { get; set; }
    public decimal CryptoShortGains { get; set; }
    public decimal CryptoLongGains { get; set; }
    /// <summary>Dividends, interest and rents.</summary>
    public decimal Income { get; set; }
    public decimal Withheld { get; set; }
    /// <summary>Bought and sold together.</summary>
    public decimal Turnover { get; set; }
    /// <summary>Wealth tax and levy, added up day by day.</summary>
    public decimal WealthTax { get; set; }
    /// <summary>Losses of earlier years that no gain has used up yet.</summary>
    public decimal CarriedLosses { get; set; }
}

/// <summary>Small daily amounts, shown once a month. In the city's currency.</summary>
public sealed class MonthTotals
{
    public decimal InterestEarned { get; set; }
    public decimal InterestPaid { get; set; }
    public decimal BorrowFees { get; set; }
}
