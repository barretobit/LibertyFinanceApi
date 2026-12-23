# LibertyFinance API

Backend for [Liberty Finance](https://github.com/barretobit/LibertyFinance).

Built with ASP.NET Core (.NET 10) minimal API, SQL Server and Dapper.

## Database

- `setup-database.bat` runs the scripts of `sql/` on the production database, after writing a backup. Each script is safe to run again. Run it before `deploy.bat` when a script is new.
- `backup-database.bat` writes a full backup into `backups/` (git ignores it): one `.sql` file with the tables and every row as an `INSERT`. It only reads the database. The file holds everybody's data, so keep it private.
- To restore: create a new, empty database and execute the whole file on it, as one query. It is all or nothing, and refuses a database that already has tables. Then put the new connection string in `LibertyFinanceApi/appsettings.Production.json` and run `deploy.bat`.
