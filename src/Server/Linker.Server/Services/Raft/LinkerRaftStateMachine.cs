using System.Buffers;
using System.Text;
using System.Text.Json;
using DotNext.IO;
using DotNext.Net.Cluster.Consensus.Raft.StateMachine;

namespace Linker.Server.Services;

/// <summary>Linker 的 DotNext Raft 业务状态机，负责幂等去重、日志应用和快照持久化。</summary>
public sealed class LinkerRaftStateMachine : SimpleStateMachine
{
    private readonly object _sync = new();
    private readonly Dictionary<string, string> _processedRequests = new(StringComparer.Ordinal);

    /// <summary>使用指定目录初始化 DotNext Raft 状态机。</summary>
    public LinkerRaftStateMachine(DirectoryInfo location)
        : base(location)
    {
    }

    /// <summary>应用一条已提交的 Raft 日志，并按 RequestId 去重。</summary>
    protected override async ValueTask<bool> ApplyAsync(LogEntry entry, CancellationToken cancellationToken)
    {
        if (!entry.TryGetPayload(out ReadOnlySequence<byte> payload) || payload.IsEmpty)
        {
            return true;
        }

        var command = Encoding.UTF8.GetString(payload.ToArray());
        try
        {
            using var document = JsonDocument.Parse(command);
            var root = document.RootElement;
            var requestId = root.TryGetProperty("requestId", out var requestElement)
                ? requestElement.GetString()
                : null;

            if (!string.IsNullOrWhiteSpace(requestId))
            {
                lock (_sync)
                {
                    if (_processedRequests.ContainsKey(requestId))
                    {
                        return true;
                    }

                    _processedRequests[requestId] = command;
                }
            }
        }
        catch (JsonException)
        {
            // Unknown or non-JSON entries are ignored rather than blocking cluster recovery.
        }

        await Task.Yield();
        return true;
    }

    /// <summary>将幂等请求状态持久化到当前快照。</summary>
    protected override async ValueTask PersistAsync(IAsyncBinaryWriter writer, CancellationToken cancellationToken)
    {
        Dictionary<string, string> copy;
        lock (_sync)
        {
            copy = new Dictionary<string, string>(_processedRequests, StringComparer.Ordinal);
        }

        var bytes = JsonSerializer.SerializeToUtf8Bytes(copy);
        await writer.WriteAsync(bytes.AsMemory(), null, cancellationToken);
    }

    /// <summary>从快照文件恢复幂等请求状态。</summary>
    protected override async ValueTask RestoreAsync(FileInfo file, CancellationToken cancellationToken)
    {
        if (!file.Exists)
        {
            return;
        }

        var json = await File.ReadAllTextAsync(file.FullName, cancellationToken);
        var restored = JsonSerializer.Deserialize<Dictionary<string, string>>(json);
        if (restored is null)
        {
            return;
        }

        lock (_sync)
        {
            _processedRequests.Clear();
            foreach (var item in restored)
            {
                _processedRequests[item.Key] = item.Value;
            }
        }
    }
}
