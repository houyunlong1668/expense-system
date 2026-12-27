using System.Collections.Concurrent;
using System.Threading.Channels;

namespace ExpenseApi.Services;

public record ProgressEvent(string Type, int? ClaimId, DateTime At);

public interface IProgressEventBus
{
    ChannelReader<ProgressEvent> Subscribe(out IDisposable subscription);
    void Publish(string type, int? claimId = null);
}

/// <summary>
/// 单实例内存事件总线：工作流写操作成功后向所有在线看板 SSE 连接广播刷新信号。
/// 每个订阅者只保留一个容量为 1 的通道（DropOldest），高频并发时自动合并为“请刷新最新快照”，避免事件堆积。
/// </summary>
public sealed class ProgressEventBus : IProgressEventBus
{
    private readonly ConcurrentDictionary<Guid, Channel<ProgressEvent>> _subscribers = new();

    public ChannelReader<ProgressEvent> Subscribe(out IDisposable subscription)
    {
        var id = Guid.NewGuid();
        var channel = Channel.CreateBounded<ProgressEvent>(new BoundedChannelOptions(1)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
            SingleWriter = false
        });
        _subscribers[id] = channel;
        subscription = new Unsubscriber(this, id);
        return channel.Reader;
    }

    public void Publish(string type, int? claimId = null)
    {
        if (_subscribers.IsEmpty) return;
        var evt = new ProgressEvent(type, claimId, DateTime.Now);
        foreach (var pair in _subscribers)
        {
            pair.Value.Writer.TryWrite(evt);
        }
    }

    private void Unsubscribe(Guid id)
    {
        if (_subscribers.TryRemove(id, out var channel))
        {
            channel.Writer.TryComplete();
        }
    }

    private sealed class Unsubscriber(ProgressEventBus bus, Guid id) : IDisposable
    {
        private int _disposed;
        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
                bus.Unsubscribe(id);
        }
    }
}
