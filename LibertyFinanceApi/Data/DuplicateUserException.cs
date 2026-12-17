namespace LibertyFinanceApi.Data;

/// <summary>Thrown when a new user's email or username is already registered.</summary>
public sealed class DuplicateUserException(string message) : Exception(message);
