# LibertyFinance API

Backend for [Liberty Finance](https://github.com/barretobit/LibertyFinance).

Built with ASP.NET Core (.NET 10) controllers, SQL Server and Dapper.

## Where things are

| Folder | What it holds |
| --- | --- |
| `LibertyFinanceApi/Program.cs` | The order a request goes through: request log, error log, CORS, limits, session, controller |
| `Setup/` | What `Program.cs` switches on: database, controllers, security, limits, monitoring |
| `Controllers/` | One per address. `ProfileItemsController` does list, create, update and delete for all ten lists of a profile; the controllers that inherit it hold only their own rules |
| `Data/` | One store per table, with its SQL. `ProfileItemStore` runs the SQL of the ten lists |
| `Dtos/` | The JSON that comes in and goes out |
| `Rules/` | What the database cannot check by itself: a trade of stocks or funds and its fee |
| `Auth/` | Passwords, session keys and the rules for a new user |
| `Filters/` | 404 for another user's profile, 400 or 409 for data that breaks a rule of the database |
| `Middleware/`, `Monitoring/` | The `Requests` and `Logs` tables: who called, from where, and what went wrong |
| `sql/` | The tables, as numbered scripts |
| `LibertyFinanceGame/` | The game (see below) |
| `LibertyFinanceApi.Tests/` | `dotnet test` runs them on a LocalDB database of their own |

**Warning:** a local run in the `Development` environment works on the live database when `appsettings.Production.json` is there (`UseLiveDatabaseInDevelopment` in `Program.cs`). The tests never do.

## Finding a problem

Start with the `Logs` table. `IsMachine = 1` is a crash of ours, with its stack trace; `0` is a request we refused, with the answer we gave.

```sql
SELECT TOP 50 * FROM dbo.Logs WHERE IsMachine = 1 ORDER BY Id DESC;
```

`GET /` shows the version and the git commit that runs.

## Who uses the API

`dbo.Requests` has one row per request: when, what, the answer, how long it took, who was signed in, and where it came from. `Source` tells whether it was our website:

- `LibertyFinance`: a website of `Cors:AllowedOrigins`.
- `Other website`: another website. Browsers do not let it read the answers.
- `No website`: a program, a bot, or an address opened by hand.

Browsers fill in the origin and no website can change it. A program can claim any origin, so look at `Organization` too: a hosting company instead of an internet provider means a server.

```sql
-- Where requests came from in the last 30 days
SELECT Source, Origin, Country, City, Organization, COUNT(*) AS Requests, COUNT(DISTINCT ClientAddress) AS Clients, MAX(CreatedAt) AS LastSeen
FROM dbo.Requests WHERE CreatedAt > DATEADD(DAY, -30, SYSUTCDATETIME())
GROUP BY Source, Origin, Country, City, Organization ORDER BY Requests DESC;

-- Everything that did not come from our website
SELECT TOP 200 * FROM dbo.Requests WHERE Source <> 'LibertyFinance' ORDER BY Id DESC;

-- Clients that were stopped for sending too many requests
SELECT ClientAddress, Country, Organization, MIN(CreatedAt) AS FirstSeen, MAX(CreatedAt) AS LastSeen
FROM dbo.Requests WHERE StatusCode = 429 GROUP BY ClientAddress, Country, Organization;
```

Rows are written every 10 seconds, all together. Country, region, city and provider come from [GeoJS](https://www.geojs.io/), which only gets the network (`81.62.155.0`), never the whole address, and are empty when it does not know. Bodies, query strings and session keys are never written. An IP address is personal data: rows go after 90 days, and with the user when they delete their account.

## Limits

Only `GET /`, `/auth/register`, `/auth/login` and `/auth/logout` work without a session. Every new endpoint needs one unless it says `[AllowAnonymous]`, and a test lists the ones that may.

| Limit | Value | Where |
| --- | --- | --- |
| Requests per client | 300 a minute | `RateLimiting:RequestsPerMinute` |
| Of these, POST, PUT and DELETE | 120 a minute | `RateLimiting:WritesPerMinute` |
| Login, and changes that ask for the password | 10 a minute | `RateLimiting:AuthRequestsPerMinute` |
| Sign-ups per client | 20 an hour | `RateLimiting:RegistrationsPerHour` |
| Game requests per player | 120 a minute | `RateLimiting:GameRequestsPerMinute` |
| Wrong passwords per user | 5, then 15 minutes locked | `PasswordService` |
| Size of a request | 256 KB | `ControllerSetup` |
| Size of a style | 4,000 characters | `StyleController`, one in each project |
| Profiles per user | 10 | `ProfilesController` |
| Rows per list of a profile | 1,000; incomes, expenses and asset history 5,000; transactions 20,000 | `MaximumRows` in the store |
| `Requests` rows | 10,000 a day, kept 90 days | `RequestStore` |
| `Logs` rows | 1,000 a day of each kind, kept 90 days | `LogStore` |

A client is an IP address, or a /64 network for IPv6. Too many requests are answered 429 with `Retry-After`, before the database is asked. The limits are counted in memory, so a restart starts them again. `RequestLog:Worker` and `RequestLog:Locations` (`false`) switch off the request log and the look-up of locations.

## Database

- `setup-database.bat` runs the scripts of `sql/` on the production database, after writing a backup. Each script is safe to run again. Run it before `deploy.bat` when a script is new.
- `backup-database.bat` writes a full backup into `backups/` (git ignores it): one `.sql` file with the tables and every row as an `INSERT`. It only reads the database. The file holds everybody's data, so keep it private.
- To restore: create a new, empty database and execute the whole file on it, as one query. It is all or nothing, and refuses a database that already has tables. Then put the new connection string in `LibertyFinanceApi/appsettings.Production.json` and run `deploy.bat`.

## Styles

How a user likes Max is saved twice: once for their account, once for the game.

| Address | Table | What Max keeps there |
| --- | --- | --- |
| `/style` | `dbo.Styles` | The settings of the account: look, reading and layout, numbers, dashboard. The same for all profiles |
| `/game/style` | `game.Styles` | The settings of the game: the same choices, but the place of the order ticket instead of the dashboard |

`GET` answers the JSON object that was saved last, or `{}` when there is none. `PUT` replaces the whole object and answers 204. Max knows which choices there are, so a new one needs no change here. `/preferences` still holds the choices of the old website.

## The game

`LibertyFinanceGame/` holds VAULTY, the game in Max: rules, prices, results and the scoreboard. It is a project of its own so that it stays apart from the profiles.

- It has its own tables in the schema `game` (`sql/008-game.sql` and `sql/010-styles.sql`). The only thing it shares with the rest is the user a game belongs to. No endpoint outside `/game` reads its tables, and it reads no table of the profiles.
- The pages send wishes only ("buy 10 AAPL"). Prices, times, costs and results are worked out here, and every action carries an id so that one sent twice counts once.
- `Rules/` has the figures: cities, levels, broker, cars and watches. `Engine/` plays a game without a database or a clock (`Game.Orders.cs` places orders, `Game.Fills.cs` fills them, `Game.Days.cs` closes a day), `Markets/` gets the prices (daily from Randata, live quotes from Yahoo), and `Data/` reads and writes the tables.
- `GameWorker` fetches prices and settles the days while the API runs. When the host slept, a game catches up day by day once it is opened.
- Settings: `Game:Worker` (`false` stops the background work) and `Game:LiveQuotes` (`false` trades at closing prices only). Both are on when they are not set.
