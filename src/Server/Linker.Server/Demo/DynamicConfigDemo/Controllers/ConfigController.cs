using System.Text.Json;
using DynamicConfigDemo.Infrastructure;
using DynamicConfigDemo.Services;
using Microsoft.AspNetCore.Mvc;

namespace DynamicConfigDemo.Controllers;

[ApiController]
[Route("api/config")]
public sealed class ConfigController(
    DynamicConfigManager configManager,
    DemoService demoService,
    IConfiguration configuration) : ControllerBase
{
    [HttpGet("GetConfig")]
    public IActionResult GetConfig()
    {
        string? serverName = configuration["App:ServerName"];
        return Ok(new
        {
            ServerName = serverName
        });
    }

    /// <summary>
    /// 获取当前配置
    /// </summary>
    [HttpGet("current")]
    [Produces("application/json")]
    public IActionResult GetCurrentConfig()
    {
        return Ok(
            demoService.GetCurrentConfig());
    }

    /// <summary>
    /// 远程推送配置
    /// </summary>
    [HttpPost("push")]
    [Consumes("application/json")]
    [Produces("application/json")]
    public IActionResult Push(
        [FromBody] JsonElement json)
    {
        try
        {
            configManager.Update(json);

            return Ok(new
            {
                Success = true,
                Message = "配置更新成功"
            });
        }
        catch (Exception ex)
        {
            return BadRequest(new
            {
                Success = false,
                Message = ex.Message
            });
        }
    }
}