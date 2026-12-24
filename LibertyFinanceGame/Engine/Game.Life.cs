using LibertyFinanceGame.Rules;

namespace LibertyFinanceGame.Engine;

/// <summary>What a usual month brings and costs, in the city's currency.</summary>
public sealed record Budget(
    decimal GrossSalary, decimal Contributions, decimal IncomeTax, decimal NetSalary, decimal Living, decimal HealthInsurance, decimal Rent,
    decimal Homes, decimal Mortgages, decimal RentsReceived, decimal Cars, decimal Loan)
{
    public decimal Left => NetSalary - Living - HealthInsurance - Rent - Homes - Mortgages + RentsReceived - Cars - Loan;
}

/// <summary>What a home costs to buy now, in the city's currency. LargestPayment: per month for the largest mortgage; a smaller one costs less in proportion.</summary>
public sealed record HomeOffer(
    string Type, decimal Area, decimal Price, decimal BuyingCosts, decimal SmallestDownPayment, decimal LargestMortgage, decimal LargestPayment, decimal MortgageRate, decimal RentPerMonth, decimal UpkeepPerMonth);

public sealed partial class Game
{
    /// <summary>The day the catalog prices are from.</summary>
    public static readonly DateOnly CatalogDay = new(2026, 12, 1);

    private int DaysSince(DateOnly from) => Math.Max(0, state.LastDay.DayNumber - from.DayNumber);

    private static decimal Grow(decimal value, decimal yearlyGrowth, int days) => value * (decimal)Math.Pow(1 + (double)yearlyGrowth, days / 365.0);

    // ----- The monthly budget -----

    public Budget MonthlyBudget()
    {
        var gross = city.Salary * level.SalaryFactor;
        var housing = city.Housing;
        var hasHome = state.Homes.Any(home => home.LivedIn);
        return new Budget(
            GrossSalary: Monthly(gross),
            Contributions: Monthly(city.IncomeTax.ContributionsOn(gross)),
            IncomeTax: Monthly(city.IncomeTax.TaxOn(gross)),
            NetSalary: Monthly(city.IncomeTax.NetOf(gross)),
            Living: Math.Round(city.LivingPerMonth * level.LifestyleFactor, 2),
            HealthInsurance: city.HealthInsurancePerMonth,
            Rent: hasHome ? 0 : Math.Round(city.RentPerMonth * level.LifestyleFactor, 2),
            Homes: Monthly(state.Homes.Sum(home => HomeValue(home) * (housing.PropertyTax + housing.Upkeep))),
            Mortgages: state.Homes.Sum(home => Math.Min(home.MortgagePayment, MortgageDue(home))),
            RentsReceived: state.Homes.Where(home => !home.LivedIn).Sum(RentOf),
            Cars: state.Cars.Sum(CarCostPerMonth),
            Loan: state.Loan is null ? 0 : Math.Min(state.Loan.Payment, state.Loan.Balance));
    }

    private static decimal Monthly(decimal perYear) => Math.Round(perYear / 12, 2);

    /// <summary>The last day of the month: salary in, bills out. Share: the part of the month that was played.</summary>
    private void SettleMonth(DateOnly day)
    {
        var monthDays = DateTime.DaysInMonth(day.Year, day.Month);
        var firstOfMonth = new DateOnly(day.Year, day.Month, 1);
        var played = state.FirstDay > firstOfMonth ? day.DayNumber - state.FirstDay.DayNumber + 1 : monthDays;
        var share = (decimal)played / monthDays;
        var budget = MonthlyBudget();
        var part = played == monthDays ? "" : " (" + played + (played == 1 ? " day)" : " days)");

        Live("salary", "Salary after taxes" + part, budget.NetSalary * share);
        Live("rent", "Rent received" + part, budget.RentsReceived * share);
        state.Taxes.Income += Math.Round(budget.RentsReceived * share, 2);
        Live("living", "Food, transport, going out" + part, -budget.Living * share);
        Live("living", "Health insurance" + part, -budget.HealthInsurance * share);
        Live("rent", "Rent" + part, -budget.Rent * share);
        Live("home", "Upkeep and property tax" + part, -budget.Homes * share);
        Live("car", "Car: insurance, tax, service and fuel" + part, -budget.Cars * share);

        var surprise = Surprises.Of(day.Year, day.Month);
        Live("surprise", surprise.Text, surprise.Months * level.SurpriseFactor * (city.LivingPerMonth + city.RentPerMonth) * share);

        foreach (var home in state.Homes.Where(home => home.Mortgage > 0))
        {
            var payment = Math.Min(home.MortgagePayment, MortgageDue(home)) * share;
            var interest = home.Mortgage * city.Housing.MortgageRate / 12 * share;
            home.Mortgage = Math.Max(0, Math.Round(home.Mortgage + interest - payment, 2));
            Live("home", "Mortgage payment, " + Money(interest, city.Currency) + " of it interest", -payment);
        }
        if (state.Loan is { } loan)
        {
            var interest = loan.Balance * Levels.PersonalLoanRate / 12 * share;
            var payment = Math.Min(loan.Payment * share, loan.Balance + interest);
            loan.Balance = Math.Round(loan.Balance + interest - payment, 2);
            Live("loan", "Loan payment, " + Money(interest, city.Currency) + " of it interest", -payment);
            if (loan.Balance <= 0) state.Loan = null;
        }

        LogMonth("interest", "Interest on your cash", state.Month.InterestEarned);
        LogMonth("interest", "Interest on borrowed money", -state.Month.InterestPaid);
        LogMonth("interest", "Fees for borrowed shares", -state.Month.BorrowFees);
        state.Month = new MonthTotals();
    }

    private void LogMonth(string kind, string text, decimal amount)
    {
        if (Math.Abs(amount) >= 0.01m) Log(kind, null, text, amount, city.Currency);
    }

    public void RepayLoan(decimal amount)
    {
        var loan = state.Loan ?? throw new GameRuleException("There is no loan to pay back.");
        amount = Math.Min(Math.Round(amount, 2), loan.Balance);
        CheckCanPay(amount);
        loan.Balance -= amount;
        Live("loan", "Loan paid back early", -amount);
        if (loan.Balance <= 0) state.Loan = null;
    }

    /// <summary>In the city's currency, from cash that is really there: nobody buys a car on margin.</summary>
    private void CheckCanPay(decimal amount)
    {
        if (state.Bankrupt) throw new GameRuleException("This game is over.");
        if (amount <= 0) throw new GameRuleException("The amount is too small.");
        // The exchange fee, and a little for a rate that moves.
        var free = Math.Min(CashTotal, AvailableFunds()) / DollarsPerCity * (1 - ExchangeFee);
        if (amount > free) throw new GameRuleException("Not enough cash: this needs " + Money(amount, city.Currency) + ", you have " + Money(Math.Max(0, free), city.Currency) + ".");
    }

    // ----- Homes -----

    private decimal HomePrice(HomeType type)
    {
        var perSquareMetre = type.Centre ? city.Housing.CentrePricePerSquareMetre : city.Housing.PricePerSquareMetre;
        return Math.Round(Grow(perSquareMetre * type.AreaIn(city), city.Housing.Growth, DaysSince(CatalogDay)), 0);
    }

    private static HomeType HomeTypeOf(string id) => Array.Find(Catalog.Homes, type => type.Id == id) ?? throw new GameRuleException("Unknown home.");

    private decimal HomeValue(Home home) => HomePrice(HomeTypeOf(home.Type));

    /// <summary>What a tenant pays, less the empty months and the agency.</summary>
    private decimal RentOf(Home home) => RentOf(HomeTypeOf(home.Type));

    private decimal RentOf(HomeType type)
    {
        var small = city.RentPerMonth / Catalog.SmallHomeArea;
        var large = city.FamilyRentPerMonth / Catalog.FamilyHomeArea;
        var area = type.AreaIn(city);
        var perSquareMetre = area <= Catalog.SmallHomeArea ? small : area >= Catalog.FamilyHomeArea ? large
            : small + (large - small) * (area - Catalog.SmallHomeArea) / (Catalog.FamilyHomeArea - Catalog.SmallHomeArea);
        // The centre costs more, for tenants less so than for buyers.
        var centre = type.Centre ? 1 + (city.Housing.CentrePricePerSquareMetre / city.Housing.PricePerSquareMetre - 1) / 2 : 1;
        return Math.Round(perSquareMetre * area * centre * Catalog.RentKept, 2);
    }

    private decimal MortgageDue(Home home) => Math.Round(home.Mortgage * (1 + city.Housing.MortgageRate / 12), 2);

    public HomeOffer OfferFor(HomeType type)
    {
        var price = HomePrice(type);
        var surcharge = state.Homes.Count > 0 ? city.Housing.SecondHomeSurcharge : 0;
        var byIncome = Math.Max(0, city.Salary * level.SalaryFactor * Catalog.MortgageSalaries - state.Homes.Sum(home => home.Mortgage));
        var largest = Math.Floor(Math.Min(price * (1 - city.Housing.DownPayment), byIncome));
        return new HomeOffer(type.Id, type.AreaIn(city), price, Math.Round(price * (city.Housing.BuyingCosts + surcharge), 2), price - largest, largest,
            Annuity(largest, city.Housing.MortgageRate, Catalog.MortgageYears * 12), city.Housing.MortgageRate, RentOf(type), Monthly(price * (city.Housing.PropertyTax + city.Housing.Upkeep)));
    }

    public void BuyHome(string typeId, decimal mortgage)
    {
        const int mostHomes = 10;
        if (state.Homes.Count >= mostHomes) throw new GameRuleException("Ten homes are enough.");
        var type = HomeTypeOf(typeId);
        var offer = OfferFor(type);
        mortgage = Math.Round(mortgage, 2);
        if (mortgage < 0 || mortgage > offer.LargestMortgage)
            throw new GameRuleException("The bank lends you at most " + Money(offer.LargestMortgage, city.Currency) + " for this home.");
        var toPay = offer.Price - mortgage + offer.BuyingCosts;
        CheckCanPay(toPay);
        var livesInIt = !state.Homes.Any(home => home.LivedIn);
        state.Homes.Add(new Home
        {
            Id = state.NextId(), Type = type.Id, Paid = offer.Price + offer.BuyingCosts, BoughtOn = Today, Mortgage = mortgage,
            MortgagePayment = Annuity(mortgage, city.Housing.MortgageRate, Catalog.MortgageYears * 12), LivedIn = livesInIt,
        });
        Live("home", "Bought: " + type.Name + (livesInIt ? ", to live in" : ", to rent out"), -toPay);
    }

    public void SellHome(int homeId)
    {
        var home = HomeOf(homeId);
        CheckOwnedOvernight(home.BoughtOn);
        SellHome(home, 1);
    }

    private void SellHome(Home home, decimal priceShare)
    {
        var price = Math.Round(HomeValue(home) * priceShare, 2);
        var costs = Math.Round(price * city.Housing.SellingCosts, 2);
        var gain = price - costs - home.Paid;
        var tax = Math.Round(Math.Max(0, gain) * (home.LivedIn ? city.Housing.GainsTax : city.Housing.RentalGainsTax), 2);
        state.Homes.Remove(home);
        Live("home", "Sold: " + HomeTypeOf(home.Type).Name + " for " + Money(price, city.Currency) + ", after costs, tax and mortgage", price - costs - tax - home.Mortgage);
    }

    public void MoveInto(int homeId)
    {
        var home = HomeOf(homeId);
        foreach (var other in state.Homes) other.LivedIn = other == home;
        Log("home", null, "Moved into: " + HomeTypeOf(home.Type).Name, null, null);
    }

    public void RepayMortgage(int homeId, decimal amount)
    {
        var home = HomeOf(homeId);
        amount = Math.Min(Math.Round(amount, 2), home.Mortgage);
        CheckCanPay(amount);
        home.Mortgage -= amount;
        Live("home", "Mortgage paid back early", -amount);
    }

    private Home HomeOf(int id) => state.Homes.Find(home => home.Id == id) ?? throw new GameRuleException("This home is not yours.");

    private void CheckOwnedOvernight(DateOnly boughtOn)
    {
        if (boughtOn >= Today) throw new GameRuleException("Bought today: it can be sold from tomorrow on.");
    }

    // ----- Cars and watches -----

    private static CarModel CarOf(string id) => Array.Find(Catalog.Cars, car => car.Id == id) ?? throw new GameRuleException("Unknown car.");
    private static WatchModel WatchOf(string id) => Array.Find(Catalog.Watches, watch => watch.Id == id) ?? throw new GameRuleException("Unknown watch.");

    public decimal CarPrice(CarModel car) => RoundPrice(car.Price * city.Cars.PriceFactor);
    public decimal WatchPrice(WatchModel watch) =>
        RoundPrice(market.Convert(Grow(watch.Price, Math.Max(0, watch.Growth), DaysSince(CatalogDay)), "EUR", city.Currency));

    /// <summary>Three digits, as on a price tag.</summary>
    private static decimal RoundPrice(decimal price)
    {
        var step = (decimal)Math.Pow(10, Math.Floor(Math.Log10((double)price)) - 2);
        return Math.Round(price / step) * step;
    }

    private decimal CarValue(Belonging car) => Math.Round(car.Paid * Catalog.CarValueShare(CarOf(car.Model), DaysSince(car.BoughtOn)), 2);
    private decimal WatchValue(Belonging watch) => WatchOf(watch.Model) is var model
        ? Math.Round(Grow(watch.Paid * model.Resale, model.Growth, DaysSince(watch.BoughtOn)), 2) : 0;

    public decimal CarCostPerMonth(CarModel car)
    {
        var perHundred = car.Consumption * (car.Electric ? city.Cars.ElectricityPerKilowattHour : city.Cars.PetrolPerLitre);
        return Math.Round(city.Cars.Upkeep * car.UpkeepFactor / 12 + perHundred * Catalog.KilometresPerMonth / 100, 2);
    }

    private decimal CarCostPerMonth(Belonging car) => CarCostPerMonth(CarOf(car.Model));

    public void BuyCar(string modelId)
    {
        var model = CarOf(modelId);
        BuyBelonging(state.Cars, "car", model.Brand + " " + model.Name, model.Id, CarPrice(model));
    }

    public void BuyWatch(string modelId)
    {
        var model = WatchOf(modelId);
        BuyBelonging(state.Watches, "watch", model.Brand + " " + model.Name, model.Id, WatchPrice(model));
    }

    private void BuyBelonging(List<Belonging> belongings, string kind, string name, string modelId, decimal price)
    {
        const int most = 12;
        if (belongings.Count >= most) throw new GameRuleException("There is no more room.");
        CheckCanPay(price);
        belongings.Add(new Belonging { Id = state.NextId(), Model = modelId, Paid = price, BoughtOn = Today });
        Live(kind, "Bought: " + name, -price);
    }

    public void SellCar(int id) => SellBelonging(state.Cars, "car", id, car => CarOf(car.Model) is var model
        ? (model.Brand + " " + model.Name, CarValue(car) * Catalog.CarDealerShare) : default);

    public void SellWatch(int id) => SellBelonging(state.Watches, "watch", id, watch => WatchOf(watch.Model) is var model
        ? (model.Brand + " " + model.Name, WatchValue(watch)) : default);

    private void SellBelonging(List<Belonging> belongings, string kind, int id, Func<Belonging, (string Name, decimal Price)> offer)
    {
        var belonging = belongings.Find(candidate => candidate.Id == id) ?? throw new GameRuleException("This is not yours.");
        CheckOwnedOvernight(belonging.BoughtOn);
        var (name, price) = offer(belonging);
        belongings.Remove(belonging);
        Live(kind, "Sold: " + name, price);
    }

    // ----- Savings plans -----

    public void AddPlan(string symbol, decimal amount, bool weekly)
    {
        const int mostPlans = 20;
        var asset = AssetOf(symbol);
        if (Broker.NotTradable.Contains(symbol)) throw new GameRuleException(asset.Name + " cannot be traded here.");
        if (state.Plans.Count >= mostPlans) throw new GameRuleException("Too many savings plans.");
        amount = Math.Round(amount, 2);
        if (amount > 1_000_000_000 || ToDollars(amount, state.Currency) < 10) throw new GameRuleException("A savings plan starts at about $10.");
        state.Plans.Add(new SavingsPlan { Id = state.NextId(), Symbol = symbol, Amount = amount, Weekly = weekly, NextOn = Today });
        Log("plan", symbol, "Savings plan started: " + Money(amount, state.Currency) + (weekly ? " every week" : " every month"), null, null);
    }

    public void RemovePlan(int id)
    {
        var plan = state.Plans.Find(candidate => candidate.Id == id) ?? throw new GameRuleException("This savings plan does not exist.");
        state.Plans.Remove(plan);
        Log("plan", plan.Symbol, "Savings plan stopped", null, null);
    }
}
