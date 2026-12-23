namespace LibertyFinanceApi.Dtos;

// Each of these needs the current password: a session left open on a device is not enough.

public sealed record ChangeUserRequest(string? Name, string? Email, string? Username, string? CurrentPassword);

public sealed record ChangePasswordRequest(string? CurrentPassword, string? NewPassword);

public sealed record DeleteUserRequest(string? CurrentPassword);

public sealed record EndedSessionsResponse(int EndedCount);
