using LibertyFinanceApi.Dtos;

namespace LibertyFinanceApi.Data;

/// <summary>AssetHistory table: dated values and mortgages of assets. The asset must be of the same profile.</summary>
public sealed class AssetHistoryStore(DatabaseConnectionFactory connectionFactory, TimeProvider clock)
    : ProfileItemStore<AssetHistoryDto>(connectionFactory, clock, Sql)
{
    public static readonly ProfileItemSql Sql = new(
        Table: "dbo.AssetHistory",
        InProfile: $"AssetId IN ({ProfileIds.Assets})",
        Insert:
        $"""
        INSERT INTO dbo.AssetHistory (AssetId, Kind, Date, Amount, CreatedAt, UpdatedAt)
        OUTPUT INSERTED.*
        SELECT @AssetId, @Kind, @Date, @Amount, @Now, @Now
        WHERE @AssetId IN ({ProfileIds.Assets})
        """,
        Update:
        $"""
        UPDATE dbo.AssetHistory
        SET AssetId = @AssetId, Kind = @Kind, Date = @Date, Amount = @Amount, UpdatedAt = @Now
        OUTPUT INSERTED.*
        WHERE Id = @Id AND AssetId IN ({ProfileIds.Assets}) AND @AssetId IN ({ProfileIds.Assets})
        """)
    {
        MaximumRows = 5_000,
    };
}
