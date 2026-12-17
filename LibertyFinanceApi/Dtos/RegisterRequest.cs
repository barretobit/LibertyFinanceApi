namespace LibertyFinanceApi.Dtos;

public sealed record RegisterRequest(string? Name, string? Email, string? Username, string? Password);
