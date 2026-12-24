# LibertyFinance API

Backend for [Liberty Finance](https://github.com/barretobit/LibertyFinance).

Built with ASP.NET Core (.NET 10) minimal API, SQL Server and Dapper.

## Database

- `setup-database.bat` runs the scripts of `sql/` on the production database, after writing a backup. Each script is safe to run again. Run it before `deploy.bat` when a script is new.
- `backup-database.bat` writes a full backup into `backups/` (git ignores it): one `.sql` file with the tables and every row as an `INSERT`. It only reads the database. The file holds everybody's data, so keep it private.
- To restore: create a new, empty database and execute the whole file on it, as one query. It is all or nothing, and refuses a database that already has tables. Then put the new connection string in `LibertyFinanceApi/appsettings.Production.json` and run `deploy.bat`.

## The game

`LibertyFinanceGame/` holds VAULTY, the game in Max: rules, prices, results and the scoreboard. It is a project of its own so that it stays apart from the profiles.

- It has its own tables in the schema `game` (`sql/008-game.sql`). The only thing it shares with the rest is the user a game belongs to. No endpoint outside `/game` reads its tables, and it reads no table of the profiles.
- The pages send wishes only ("buy 10 AAPL"). Prices, times, costs and results are worked out here, and every action carries an id so that one sent twice counts once.
- `Rules/` has the figures: cities, levels, broker, cars and watches. `Engine/` plays a game without a database or a clock, `Markets/` gets the prices (daily from Randata, live quotes from Yahoo), and `Data/` reads and writes the tables.
- `GameWorker` fetches prices and settles the days while the API runs. When the host slept, a game catches up day by day once it is opened.
- Settings: `Game:Worker` (`false` stops the background work) and `Game:LiveQuotes` (`false` trades at closing prices only). Both are on when they are not set.
