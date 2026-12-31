using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using ExpenseApi.Common;
using ExpenseApi.Data;
using ExpenseApi.DTOs;
using ExpenseApi.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

namespace ExpenseApi.Services;

public interface IAuthService
{
    Task<LoginResponse> LoginAsync(LoginRequest request);
}

public class AuthService(AppDbContext db, IConfiguration config) : IAuthService
{
    public async Task<LoginResponse> LoginAsync(LoginRequest request)
    {
        var username = (request.Username ?? string.Empty).Trim();
        if (username.Length == 0 || string.IsNullOrEmpty(request.Password))
            throw new BusinessException("请输入用户名和密码");

        var user = await db.Users.Include(u => u.Department)
            .FirstOrDefaultAsync(u => u.Username == username);

        // 账号不存在、已停用与密码错误统一返回同一提示，避免账号枚举
        if (user == null || !user.IsActive)
            throw new BusinessException("用户名或密码错误", 401);

        var hasher = new PasswordHasher<User>();
        var result = hasher.VerifyHashedPassword(user, user.PasswordHash, request.Password);
        if (result == PasswordVerificationResult.Failed)
            throw new BusinessException("用户名或密码错误", 401);

        var expireHours = config.GetValue<int>("Jwt:ExpireHours", 12);
        var expiresAt = DateTime.UtcNow.AddHours(expireHours);

        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new(ClaimTypes.Name, user.Username),
            new(ClaimTypes.GivenName, user.RealName),
            new(ClaimTypes.Role, user.Role.ToString()),
            new("departmentId", user.DepartmentId.ToString()),
            new("tokenVersion", user.TokenVersion.ToString())
        };

        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(config["Jwt:Key"]!));
        var token = new JwtSecurityToken(
            issuer: config["Jwt:Issuer"],
            audience: config["Jwt:Audience"],
            claims: claims,
            expires: expiresAt,
            signingCredentials: new SigningCredentials(key, SecurityAlgorithms.HmacSha256)
        );

        var tokenString = new JwtSecurityTokenHandler().WriteToken(token);
        return new LoginResponse(tokenString, expiresAt.ToLocalTime(), ToInfo(user));
    }

    public static UserInfoDto ToInfo(User user) => new(
        user.Id, user.Username, user.RealName,
        user.Role.ToString(), EnumLabels.RoleLabel(user.Role),
        user.DepartmentId, user.Department.Name
    );
}
