using System.Text.Json;
using Linker.Server.Models;
using Linker.Server.Repositories;
using Linker.Server.Data;
using Linker.Server.Services;
using Microsoft.AspNetCore.Mvc;

namespace Linker.Server.Controllers;

/// <summary>提供账号密码登录和刷新令牌接口。</summary>
[ApiController]
[Route("api/auth")]
public sealed class AuthController : ControllerBase
{
    private readonly RaftRepository _repository;

    public AuthController(RaftRepository repository)
    {
        _repository = repository;
    }

    /// <summary>校验数据库中的用户名和密码并返回前端登录令牌。</summary>
    [HttpPost("login")]
    public async Task<IActionResult> Login([FromBody] LoginRequest request)
    {
        var user = await _repository.GetUserAsync(request.Username.Trim());
        var suppliedHash = PasswordHasher.HashSha256(request.Password);
        if (user is null || !PasswordHasher.FixedTimeEquals(user.Password, suppliedHash))
        {
            return Unauthorized(new { success = false, message = "用户名或密码错误" });
        }

        var roles = DeserializeArray(user.RolesJson, ["admin"]);
        var permissions = DeserializeArray(user.PermissionsJson, ["*:*:*"]);
        var token = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes($"{user.Username}:{DateTimeOffset.UtcNow.Ticks}"));

        return Ok(new
        {
            success = true,
            data = new
            {
                avatar = "",
                username = user.Username,
                nickname = user.Nickname,
                roles,
                permissions,
                accessToken = token,
                refreshToken = token,
                expires = DateTimeOffset.UtcNow.AddHours(8)
            }
        });
    }

    private static string[] DeserializeArray(string json, string[] fallback)
    {
        try
        {
            return JsonSerializer.Deserialize<string[]>(json) ?? fallback;
        }
        catch
        {
            return fallback;
        }
    }
}
