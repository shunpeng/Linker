using System.Text.Json;
using Linker.Server.Data;
using Linker.Server.Models;
using Linker.Server.Repositories;
using Linker.Server.Services;
using Microsoft.AspNetCore.Mvc;

namespace Linker.Server.Controllers;

/// <summary>配置分组和配置文件管理 API。</summary>
[ApiController]
[Route("api")]
public sealed class ConfigController : ControllerBase
{
    private readonly SystemRepository _repository;
    private readonly MemoryServiceController _memoryServiceController;

    public ConfigController(SystemRepository repository, MemoryServiceController memoryServiceController)
    {
        _repository = repository;
        _memoryServiceController = memoryServiceController;
    }

    [HttpGet("config-groups")]
    public async Task<IActionResult> GetGroups()
    {
        var groups = await _repository.GetGroupsAsync();
        return Ok(groups.Select(x => new ConfigGroupDto(x.GroupId, x.Name, x.Description)));
    }

    [HttpGet("config-items")]
    public async Task<IActionResult> GetItems([FromQuery] string? groupId = null)
    {
        var items = await _repository.GetItemsAsync(groupId);
        var result = new List<ConfigItemDto>();
        foreach (var item in items)
        {
            if (!TryParseJson(item.PayloadJson, out var value))
            {
                value = JsonDocument.Parse("{}").RootElement.Clone();
            }

            result.Add(new ConfigItemDto(
                item.ItemId,
                item.GroupId,
                item.ConfigKey,
                value,
                item.Version,
                item.UpdatedAt,
                item.PublishedAt,
                item.Status));
        }

        return Ok(result);
    }

    [HttpPost("config-items/publish")]
    public async Task<IActionResult> Publish([FromBody] PublishConfigRequest request)
    {
        var itemId = string.IsNullOrWhiteSpace(request.Id)
            ? $"config-{Guid.NewGuid():N}"
            : request.Id.Trim();

        var payload = request.Value.ValueKind == JsonValueKind.Undefined
            ? "{}"
            : request.Value.GetRawText();

        await _repository.EnsureGroupAsync(request.GroupId.Trim());

        var record = new ConfigItemRecord
        {
            ItemId = itemId,
            GroupId = request.GroupId.Trim(),
            ConfigKey = request.Key.Trim(),
            PayloadJson = payload,
            Status = string.IsNullOrWhiteSpace(request.Status) ? "normal" : request.Status.Trim(),
            UpdatedAt = DateTimeOffset.UtcNow,
            PublishedAt = DateTimeOffset.UtcNow
        };

        var saved = await _repository.UpsertItemAsync(record);
        _memoryServiceController.UpsertConfig(saved.GroupId, saved.ConfigKey, saved.PayloadJson, saved.Version);
        var value = TryParseJson(saved.PayloadJson, out var parsed)
            ? parsed
            : JsonDocument.Parse("{}").RootElement.Clone();

        return Ok(new
        {
            success = true,
            data = new ConfigItemDto(
                saved.ItemId,
                saved.GroupId,
                saved.ConfigKey,
                value,
                saved.Version,
                saved.UpdatedAt,
                saved.PublishedAt,
                saved.Status)
        });
    }

    [HttpDelete("config-items/{itemId}")]
    public async Task<IActionResult> Delete(string itemId)
    {
        var deleted = await _repository.DeleteItemAsync(itemId);
        return Ok(new { success = deleted > 0 });
    }

    private static bool TryParseJson(string json, out JsonElement value)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            value = document.RootElement.Clone();
            return true;
        }
        catch
        {
            value = default;
            return false;
        }
    }
}
