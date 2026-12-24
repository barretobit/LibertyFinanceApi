# Writes a full backup of the production database into one .sql file: the tables with their
# rules, every row as an INSERT, the indexes and the foreign keys.
#
# Double-click backup-database.bat, or run:
#   powershell -ExecutionPolicy Bypass -File C:\Code\LibertyFinanceApi\backup-database.ps1
#
# It only reads the database. The file goes to backups\ (git-ignored): it holds everybody's data
# and password hashes, so keep it private. Copy it to another disk or a cloud drive now and then.
#
# To restore: create a new, empty database, open the file in SQL Server Management Studio (or any
# tool that runs SQL) on that database and execute it. It is one query, all or nothing, and it
# refuses to run on a database that already has tables. Then put the new database's connection
# string in LibertyFinanceApi\appsettings.Production.json and run deploy.bat.
#
#   -OutputFolder       another folder for the file
#   -ConnectionString   another database than the one of appsettings.Production.json

param(
    [string]$OutputFolder = (Join-Path $PSScriptRoot 'backups'),
    [string]$ConnectionString
)

$ErrorActionPreference = 'Stop'

$rowsPerInsert = 100
$invariant = [System.Globalization.CultureInfo]::InvariantCulture

function Get-ProductionConnectionString {
    $settingsPath = Join-Path $PSScriptRoot 'LibertyFinanceApi\appsettings.Production.json'
    if (-not (Test-Path $settingsPath)) { throw 'LibertyFinanceApi\appsettings.Production.json is missing: it holds the connection string.' }
    $settings = Get-Content $settingsPath -Raw | ConvertFrom-Json
    $source = New-Object System.Data.Common.DbConnectionStringBuilder
    $source.set_ConnectionString($settings.ConnectionStrings.LibertyFinance)

    # Only these four are taken over: the API's SQL client knows keywords that this one does not.
    $target = New-Object System.Data.SqlClient.SqlConnectionStringBuilder
    $target['Data Source'] = $source['Server']
    $target['Initial Catalog'] = $source['Database']
    $target['User ID'] = $source['User Id']
    $target['Password'] = $source['Password']
    $target['Encrypt'] = $true
    $target['TrustServerCertificate'] = $true
    return $target.ConnectionString
}

# The rows of a query, as a DataTable.
function Read-Rows([string]$query) {
    $command = $connection.CreateCommand()
    $command.Transaction = $transaction
    $command.CommandTimeout = 120
    $command.CommandText = $query
    $table = New-Object System.Data.DataTable
    $reader = $command.ExecuteReader()
    try { $table.Load($reader) } finally { $reader.Dispose() }
    return , $table
}

function ConvertTo-QuotedName([string]$name) { return '[' + $name.Replace(']', ']]') + ']' }

function ConvertTo-HexLiteral([byte[]]$bytes) { return '0x' + [System.BitConverter]::ToString($bytes).Replace('-', '') }

# A column's type as CREATE TABLE writes it. A type not listed stops the backup: better no file
# than one that loses something.
function Get-ColumnType($column) {
    $length = [int]$column.max_length
    switch ($column.type_name) {
        { $_ -in 'int', 'bigint', 'smallint', 'tinyint', 'bit', 'date', 'uniqueidentifier' } { return $_.ToUpperInvariant() }
        { $_ -in 'decimal', 'numeric' } { return 'DECIMAL(' + $column.precision + ', ' + $column.scale + ')' }
        'datetime2' { return 'DATETIME2(' + $column.scale + ')' }
        { $_ -in 'nvarchar', 'nchar' } {
            $size = if ($length -eq -1) { 'MAX' } else { $length / 2 }
            return $_.ToUpperInvariant() + '(' + $size + ') COLLATE ' + $column.collation_name
        }
        { $_ -in 'varchar', 'char' } {
            $size = if ($length -eq -1) { 'MAX' } else { $length }
            return $_.ToUpperInvariant() + '(' + $size + ') COLLATE ' + $column.collation_name
        }
        { $_ -in 'varbinary', 'binary' } {
            $size = if ($length -eq -1) { 'MAX' } else { $length }
            return $_.ToUpperInvariant() + '(' + $size + ')'
        }
        default { throw ('The backup does not know the column type ' + $column.type_name + ' (column ' + $column.name + '). Add it to backup-database.ps1.') }
    }
}

# A value as SQL text.
function ConvertTo-SqlLiteral($value, [string]$typeName) {
    if ($value -is [System.DBNull]) { return 'NULL' }
    switch ($typeName) {
        { $_ -in 'nvarchar', 'nchar', 'varchar', 'char' } {
            # A line break could put GO alone on a line, and sqlcmd replaces $(...): such a text goes
            # in as its bytes, so every row stays on one line and no tool changes it.
            if ($value -match '[\x00-\x1F]|\$\(') { return 'CONVERT(NVARCHAR(MAX), ' + (ConvertTo-HexLiteral ([System.Text.Encoding]::Unicode.GetBytes($value))) + ')' }
            return "N'" + $value.Replace("'", "''") + "'"
        }
        'bit' { if ($value) { return '1' } else { return '0' } }
        'date' { return "'" + $value.ToString('yyyy-MM-dd', $invariant) + "'" }
        'datetime2' { return "'" + $value.ToString('yyyy-MM-ddTHH:mm:ss.fffffff', $invariant) + "'" }
        { $_ -in 'varbinary', 'binary' } { return ConvertTo-HexLiteral $value }
        'uniqueidentifier' { return "'" + $value.ToString() + "'" }
        default { return $value.ToString($invariant) }
    }
}

if (-not $ConnectionString) { $ConnectionString = Get-ProductionConnectionString }

$connection = New-Object System.Data.SqlClient.SqlConnection $ConnectionString
Write-Host ('Reading ' + $connection.Database + ' on ' + $connection.DataSource + ' ...')
$connection.Open()
try {
    # One picture of the whole database: nothing changes between the first table and the last.
    $transaction = $connection.BeginTransaction([System.Data.IsolationLevel]::Serializable)

    $notCovered = Read-Rows @'
SELECT o.name + ' (' + o.type_desc COLLATE DATABASE_DEFAULT + ')' AS description FROM sys.objects o
WHERE o.is_ms_shipped = 0 AND o.type NOT IN ('U', 'PK', 'UQ', 'C', 'D', 'F', 'IT', 'S', 'SQ')
UNION ALL
SELECT t.name + '.' + c.name + ' (computed column)' FROM sys.columns c JOIN sys.tables t ON t.object_id = c.object_id WHERE c.is_computed = 1
'@
    if ($notCovered.Rows.Count -gt 0) { throw ('The backup covers tables only, and the database also has: ' + (($notCovered.Rows | ForEach-Object { $_.description }) -join ', ')) }

    $tables = Read-Rows @'
SELECT t.object_id, s.name AS schema_name, t.name, i.seed_value, i.increment_value, i.last_value, i.name AS identity_column
FROM sys.tables t
JOIN sys.schemas s ON s.schema_id = t.schema_id
LEFT JOIN sys.identity_columns i ON i.object_id = t.object_id
WHERE t.is_ms_shipped = 0
ORDER BY t.object_id
'@
    if ($tables.Rows.Count -eq 0) {
        Write-Host 'The database has no tables yet: nothing to back up.'
        return
    }

    $columns = Read-Rows @'
SELECT c.object_id, c.column_id, c.name, y.name AS type_name, c.max_length, c.precision, c.scale, c.is_nullable, c.collation_name,
       d.name AS default_name, d.definition AS default_definition
FROM sys.columns c
JOIN sys.types y ON y.user_type_id = c.user_type_id
JOIN sys.tables t ON t.object_id = c.object_id
LEFT JOIN sys.default_constraints d ON d.object_id = c.default_object_id
WHERE t.is_ms_shipped = 0
ORDER BY c.object_id, c.column_id
'@

    $checks = Read-Rows 'SELECT parent_object_id AS object_id, name, definition FROM sys.check_constraints ORDER BY parent_object_id, name'

    # Primary keys, unique constraints and plain indexes, one row per column.
    $indexColumns = Read-Rows @'
SELECT i.object_id, i.name, i.type_desc, i.is_primary_key, i.is_unique_constraint, i.is_unique, i.filter_definition,
       c.name AS column_name, k.is_descending_key, k.is_included_column
FROM sys.indexes i
JOIN sys.tables t ON t.object_id = i.object_id
JOIN sys.index_columns k ON k.object_id = i.object_id AND k.index_id = i.index_id
JOIN sys.columns c ON c.object_id = k.object_id AND c.column_id = k.column_id
WHERE t.is_ms_shipped = 0 AND i.type > 0
ORDER BY i.object_id, i.is_primary_key DESC, i.is_unique_constraint DESC, i.name, k.is_included_column, k.key_ordinal, k.index_column_id
'@

    $foreignKeyColumns = Read-Rows @'
SELECT f.object_id, f.name, OBJECT_SCHEMA_NAME(f.parent_object_id) AS schema_name, OBJECT_NAME(f.parent_object_id) AS table_name,
       OBJECT_SCHEMA_NAME(f.referenced_object_id) AS referenced_schema, OBJECT_NAME(f.referenced_object_id) AS referenced_table,
       f.delete_referential_action_desc AS on_delete, f.update_referential_action_desc AS on_update,
       COL_NAME(k.parent_object_id, k.parent_column_id) AS column_name, COL_NAME(k.referenced_object_id, k.referenced_column_id) AS referenced_column
FROM sys.foreign_keys f
JOIN sys.foreign_key_columns k ON k.constraint_object_id = f.object_id
ORDER BY f.name, k.constraint_column_id
'@

    $script = New-Object System.Text.StringBuilder
    function Add-Line([string]$text = '') { [void]$script.AppendLine($text) }

    $backupTime = (Get-Date).ToUniversalTime()
    Add-Line ('-- Full backup of the LibertyFinance database, ' + $backupTime.ToString('yyyy-MM-dd HH:mm:ss', $invariant) + ' UTC. Written by backup-database.ps1.')
    Add-Line '-- To restore: create a new, empty database and execute this whole file on it, as one query.'
    Add-Line '-- It is all or nothing, and does nothing on a database that already has tables.'
    Add-Line '-- PRIVATE: it holds every user''s data and password hashes.'
    Add-Line
    Add-Line 'SET NOCOUNT ON;'
    Add-Line 'SET XACT_ABORT ON;'
    Add-Line 'SET QUOTED_IDENTIFIER ON;'
    Add-Line 'SET ANSI_NULLS ON;'
    Add-Line 'SET ANSI_PADDING ON;'
    Add-Line 'SET ANSI_WARNINGS ON;'
    Add-Line
    Add-Line 'IF EXISTS (SELECT 1 FROM sys.tables WHERE is_ms_shipped = 0)'
    Add-Line 'BEGIN'
    Add-Line "    RAISERROR (N'This database already has tables. Run the backup on a new, empty database.', 16, 1);"
    Add-Line '    RETURN;'
    Add-Line 'END;'
    Add-Line
    Add-Line 'BEGIN TRANSACTION;'

    # ----- Tables -----

    foreach ($schemaName in ($tables.Rows | ForEach-Object { $_.schema_name } | Where-Object { $_ -ne 'dbo' } | Sort-Object -Unique)) {
        Add-Line
        Add-Line ("EXEC (N'CREATE SCHEMA " + (ConvertTo-QuotedName $schemaName).Replace("'", "''") + "');")
    }

    foreach ($table in $tables.Rows) {
        $tableName = (ConvertTo-QuotedName $table.schema_name) + '.' + (ConvertTo-QuotedName $table.name)
        $parts = @()
        foreach ($column in $columns.Select('object_id = ' + $table.object_id, 'column_id')) {
            $text = (ConvertTo-QuotedName $column.name) + ' ' + (Get-ColumnType $column)
            if ($table.identity_column -eq $column.name) { $text += ' IDENTITY(' + $table.seed_value + ', ' + $table.increment_value + ')' }
            $text += if ($column.is_nullable) { ' NULL' } else { ' NOT NULL' }
            if ($column.default_name -isnot [System.DBNull]) { $text += ' CONSTRAINT ' + (ConvertTo-QuotedName $column.default_name) + ' DEFAULT ' + $column.default_definition }
            $parts += $text
        }
        foreach ($key in ($indexColumns.Select('object_id = ' + $table.object_id + ' AND (is_primary_key = 1 OR is_unique_constraint = 1)') | Group-Object name)) {
            $first = $key.Group[0]
            $kind = if ($first.is_primary_key) { 'PRIMARY KEY' } else { 'UNIQUE' }
            $keyColumns = $key.Group | ForEach-Object { (ConvertTo-QuotedName $_.column_name) + $(if ($_.is_descending_key) { ' DESC' } else { '' }) }
            $parts += 'CONSTRAINT ' + (ConvertTo-QuotedName $key.Name) + ' ' + $kind + ' ' + $first.type_desc + ' (' + ($keyColumns -join ', ') + ')'
        }
        foreach ($check in $checks.Select('object_id = ' + $table.object_id)) {
            $parts += 'CONSTRAINT ' + (ConvertTo-QuotedName $check.name) + ' CHECK ' + $check.definition
        }
        Add-Line
        Add-Line ('CREATE TABLE ' + $tableName + ' (')
        Add-Line ('    ' + ($parts -join (',' + [Environment]::NewLine + '    ')))
        Add-Line ');'
    }

    # ----- Rows -----

    $rowCounts = [ordered]@{}
    foreach ($table in $tables.Rows) {
        $tableName = (ConvertTo-QuotedName $table.schema_name) + '.' + (ConvertTo-QuotedName $table.name)
        $hasIdentity = $table.identity_column -isnot [System.DBNull]
        $tableColumns = $columns.Select('object_id = ' + $table.object_id, 'column_id')
        $columnList = ($tableColumns | ForEach-Object { ConvertTo-QuotedName $_.name }) -join ', '
        $rows = Read-Rows ('SELECT ' + $columnList + ' FROM ' + $tableName + $(if ($hasIdentity) { ' ORDER BY ' + (ConvertTo-QuotedName $table.identity_column) } else { '' }))
        # Two schemas can each have a table of the same name.
        $displayName = $(if ($table.schema_name -eq 'dbo') { '' } else { $table.schema_name + '.' }) + $table.name
        $rowCounts[$displayName] = $rows.Rows.Count

        Add-Line
        Add-Line ('-- ' + $displayName + ': ' + $rows.Rows.Count + ' rows')
        if ($rows.Rows.Count -gt 0) {
            if ($hasIdentity) { Add-Line ('SET IDENTITY_INSERT ' + $tableName + ' ON;') }
            for ($index = 0; $index -lt $rows.Rows.Count; $index++) {
                if ($index % $rowsPerInsert -eq 0) { Add-Line ('INSERT INTO ' + $tableName + ' (' + $columnList + ') VALUES') }
                $row = $rows.Rows[$index]
                $values = for ($position = 0; $position -lt $tableColumns.Count; $position++) { ConvertTo-SqlLiteral $row[$position] $tableColumns[$position].type_name }
                $isLastOfInsert = ($index % $rowsPerInsert -eq $rowsPerInsert - 1) -or ($index -eq $rows.Rows.Count - 1)
                Add-Line ('(' + ($values -join ', ') + ')' + $(if ($isLastOfInsert) { ';' } else { ',' }))
            }
            if ($hasIdentity) { Add-Line ('SET IDENTITY_INSERT ' + $tableName + ' OFF;') }
        }
        # New rows go on after the last id ever given, also when its row was deleted. A table that
        # never had a row takes the new value itself as its next id, hence the increment.
        if ($hasIdentity -and $table.last_value -isnot [System.DBNull]) {
            $reseed = [long]$table.last_value + $(if ($rows.Rows.Count -eq 0) { [long]$table.increment_value } else { 0 })
            Add-Line ("DBCC CHECKIDENT (N'" + $tableName.Replace("'", "''") + "', RESEED, " + $reseed + ') WITH NO_INFOMSGS;')
        }
    }

    # ----- Indexes and foreign keys, once the rows are in -----

    Add-Line
    foreach ($table in $tables.Rows) {
        $tableName = (ConvertTo-QuotedName $table.schema_name) + '.' + (ConvertTo-QuotedName $table.name)
        foreach ($index in ($indexColumns.Select('object_id = ' + $table.object_id + ' AND is_primary_key = 0 AND is_unique_constraint = 0') | Group-Object name)) {
            $first = $index.Group[0]
            $keyColumns = $index.Group | Where-Object { -not $_.is_included_column } | ForEach-Object { (ConvertTo-QuotedName $_.column_name) + $(if ($_.is_descending_key) { ' DESC' } else { '' }) }
            $includedColumns = $index.Group | Where-Object { $_.is_included_column } | ForEach-Object { ConvertTo-QuotedName $_.column_name }
            $text = 'CREATE ' + $(if ($first.is_unique) { 'UNIQUE ' } else { '' }) + $first.type_desc + ' INDEX ' + (ConvertTo-QuotedName $index.Name) + ' ON ' + $tableName + ' (' + ($keyColumns -join ', ') + ')'
            if ($includedColumns) { $text += ' INCLUDE (' + ($includedColumns -join ', ') + ')' }
            if ($first.filter_definition -isnot [System.DBNull]) { $text += ' WHERE ' + $first.filter_definition }
            Add-Line ($text + ';')
        }
    }

    Add-Line
    # Not by name: two schemas can each have a foreign key of the same name.
    foreach ($foreignKey in ($foreignKeyColumns.Rows | Group-Object object_id)) {
        $first = $foreignKey.Group[0]
        $text = 'ALTER TABLE ' + (ConvertTo-QuotedName $first.schema_name) + '.' + (ConvertTo-QuotedName $first.table_name) + ' WITH CHECK ADD CONSTRAINT ' + (ConvertTo-QuotedName $first.name)
        $text += ' FOREIGN KEY (' + (($foreignKey.Group | ForEach-Object { ConvertTo-QuotedName $_.column_name }) -join ', ') + ')'
        $text += ' REFERENCES ' + (ConvertTo-QuotedName $first.referenced_schema) + '.' + (ConvertTo-QuotedName $first.referenced_table)
        $text += ' (' + (($foreignKey.Group | ForEach-Object { ConvertTo-QuotedName $_.referenced_column }) -join ', ') + ')'
        if ($first.on_delete -ne 'NO_ACTION') { $text += ' ON DELETE ' + $first.on_delete.Replace('_', ' ') }
        if ($first.on_update -ne 'NO_ACTION') { $text += ' ON UPDATE ' + $first.on_update.Replace('_', ' ') }
        Add-Line ($text + ';')
    }

    Add-Line
    Add-Line 'COMMIT TRANSACTION;'
    Add-Line ("PRINT N'Restored: " + (($rowCounts.Keys | ForEach-Object { $_.Replace("'", "''") + ' ' + $rowCounts[$_] }) -join ', ') + "';")

    $transaction.Commit()
}
finally {
    $connection.Dispose()
}

if (-not (Test-Path $OutputFolder)) { [void](New-Item -ItemType Directory -Path $OutputFolder) }
$fileName = 'liberty-finance-' + (Get-Date).ToString('yyyy-MM-dd-HHmmss', $invariant) + '.sql'
$path = Join-Path (Resolve-Path $OutputFolder).Path $fileName
# With a byte order mark, so every SQL tool reads the accents and symbols right.
[System.IO.File]::WriteAllText($path, $script.ToString(), (New-Object System.Text.UTF8Encoding $true))

$rowCounts.GetEnumerator() | ForEach-Object { Write-Host ('  {0,-18}{1,8} rows' -f $_.Key, $_.Value) }
Write-Host ('Backup written: ' + $path + ' (' + [Math]::Ceiling((Get-Item $path).Length / 1KB) + ' KB)')
