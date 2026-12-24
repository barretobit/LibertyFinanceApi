using LibertyFinanceApi.Dtos;

namespace LibertyFinanceApi.Data;

/// <summary>Assets table: items of Tangible Asset and Real Estate accounts. The account must be of the same profile. Deleting an asset deletes its history.</summary>
public sealed class AssetStore(DatabaseConnectionFactory connectionFactory, TimeProvider clock)
    : ProfileItemStore<AssetDto>(connectionFactory, clock, Sql)
{
    public static readonly ProfileItemSql Sql = new(
        Table: "dbo.Assets",
        InProfile: $"AccountId IN ({ProfileIds.Accounts})",
        Insert:
        $"""
        INSERT INTO dbo.Assets (AccountId, Name, Currency, PurchaseDate, PurchaseValue, MortgageAtPurchase,
            DepreciationPercent, OwnershipPercent, SaleDate, SaleValue, CreatedAt, UpdatedAt)
        OUTPUT INSERTED.*
        SELECT @AccountId, @Name, @Currency, @PurchaseDate, @PurchaseValue, @MortgageAtPurchase,
            @DepreciationPercent, @OwnershipPercent, @SaleDate, @SaleValue, @Now, @Now
        WHERE @AccountId IN ({ProfileIds.Accounts})
        """,
        Update:
        $"""
        UPDATE dbo.Assets
        SET AccountId = @AccountId, Name = @Name, Currency = @Currency, PurchaseDate = @PurchaseDate,
            PurchaseValue = @PurchaseValue, MortgageAtPurchase = @MortgageAtPurchase,
            DepreciationPercent = @DepreciationPercent, OwnershipPercent = @OwnershipPercent,
            SaleDate = @SaleDate, SaleValue = @SaleValue, UpdatedAt = @Now
        OUTPUT INSERTED.*
        WHERE Id = @Id AND AccountId IN ({ProfileIds.Accounts}) AND @AccountId IN ({ProfileIds.Accounts})
        """);
}
