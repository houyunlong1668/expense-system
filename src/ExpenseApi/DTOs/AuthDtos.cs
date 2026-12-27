namespace ExpenseApi.DTOs;

public record LoginRequest(string Username, string Password);

public record LoginResponse(string Token, DateTime ExpiresAt, UserInfoDto User);

public record UserInfoDto(
    int Id,
    string Username,
    string RealName,
    string Role,
    string RoleLabel,
    int DepartmentId,
    string DepartmentName
);
