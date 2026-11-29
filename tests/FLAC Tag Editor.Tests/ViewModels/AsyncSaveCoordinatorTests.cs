using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using FLAC_Tag_Editor.ViewModels;
using Xunit;

namespace FLAC_Tag_Editor.Tests.ViewModels;

public sealed class AsyncSaveCoordinatorTests
{
    [Fact]
    public void Schedule_WhenPersistDelegateIsNull_IsSafeNoOp()
    {
        using var coordinator = new AsyncSaveCoordinator<int>(persistAsync: null, debounceMilliseconds: 50);

        coordinator.Schedule(42);
        coordinator.FlushSync();
    }

    [Fact]
    public void Schedule_DebouncesRapidCallsAndPersistsLatestOnFlush()
    {
        var savedSnapshots = new List<int>();
        var gate = new object();

        using var coordinator = new AsyncSaveCoordinator<int>(
            persistAsync: (snapshot, _) =>
            {
                lock (gate)
                {
                    savedSnapshots.Add(snapshot);
                }

                return Task.CompletedTask;
            },
            debounceMilliseconds: 5000);

        coordinator.Schedule(1);
        coordinator.Schedule(2);
        coordinator.Schedule(3);

        coordinator.FlushSync();

        lock (gate)
        {
            Assert.Equal([3], savedSnapshots);
        }
    }

    [Fact]
    public async Task Schedule_WithImmediateTrue_PersistsWithoutWaitingForDebounce()
    {
        var savedTcs = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);

        using var coordinator = new AsyncSaveCoordinator<string>(
            persistAsync: (snapshot, _) =>
            {
                savedTcs.TrySetResult(snapshot);
                return Task.CompletedTask;
            },
            debounceMilliseconds: 10000);

        coordinator.Schedule("immediate-value", immediate: true);

        var persisted = await savedTcs.Task.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal("immediate-value", persisted);
    }

    [Fact]
    public async Task Schedule_WhenPersistThrows_PostsFormattedMessageToSynchronizationContext()
    {
        var postedTcs = new TaskCompletionSource<(string Message, int ThreadCount)>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var recordingContext = new RecordingSynchronizationContext();
        var previousContext = SynchronizationContext.Current;

        try
        {
            SynchronizationContext.SetSynchronizationContext(recordingContext);

            using var coordinator = new AsyncSaveCoordinator<int>(
                persistAsync: (_, _) => throw new InvalidOperationException("disk full"),
                debounceMilliseconds: 0,
                reportStatus: msg => postedTcs.TrySetResult((msg, recordingContext.PostCount)),
                errorMessagePrefix: "独自タグ定義の保存に失敗しました");

            coordinator.Schedule(1, immediate: true);

            var (message, postCount) = await postedTcs.Task.WaitAsync(TimeSpan.FromSeconds(2));
            Assert.Equal("独自タグ定義の保存に失敗しました: disk full", message);
            Assert.Equal(1, postCount);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previousContext);
        }
    }

    [Fact]
    public void Dispose_FlushesPendingSaveAndIgnoresSubsequentSchedules()
    {
        var savedSnapshots = new List<int>();
        var gate = new object();

        var coordinator = new AsyncSaveCoordinator<int>(
            persistAsync: (snapshot, _) =>
            {
                lock (gate)
                {
                    savedSnapshots.Add(snapshot);
                }

                return Task.CompletedTask;
            },
            debounceMilliseconds: 5000);

        coordinator.Schedule(10);
        coordinator.Dispose();
        coordinator.Schedule(20, immediate: true);
        coordinator.FlushSync();

        lock (gate)
        {
            Assert.Equal([10], savedSnapshots);
        }
    }

    private sealed class RecordingSynchronizationContext : SynchronizationContext
    {
        private int _postCount;

        public int PostCount => Volatile.Read(ref _postCount);

        public override void Post(SendOrPostCallback d, object? state)
        {
            Interlocked.Increment(ref _postCount);
            d(state);
        }
    }
}
