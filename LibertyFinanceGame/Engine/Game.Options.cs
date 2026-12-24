using LibertyFinanceGame.Rules;

namespace LibertyFinanceGame.Engine;

/// <summary>Options: the rules to trade them, their fills and their expiry.</summary>
public sealed partial class Game
{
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

    private static string Describe(string symbol, OptionContract contract, decimal contracts) =>
        Number(contracts) + " " + symbol + " " + contract.Expiry.ToString("d MMM yyyy", System.Globalization.CultureInfo.InvariantCulture) + " "
        + Number(contract.Strike) + " " + (contract.Kind is OptionKind.Call ? "call" : "put");
}
