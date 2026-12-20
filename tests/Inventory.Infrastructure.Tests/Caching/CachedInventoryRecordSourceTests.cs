using Inventory.Core;
using Inventory.Core.Results;
using Inventory.Infrastructure.Caching;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Inventory.Infrastructure.Tests.Caching;

public class CachedInventoryRecordSourceTests
{
    private static readonly InventoryFailure Down = new(InventoryFailureKind.Unavailable, "down");

    private readonly FakeTimeProvider _time = new();

    [Fact]
    public async Task Reuses_a_verified_dataset_until_it_expires()
    {
        var inner = new StubSource(_ => Task.FromResult(Snapshot()));
        var source = CreateSource(inner, cacheDuration: TimeSpan.FromMinutes(5));

        var first = await source.GetSnapshotAsync(CancellationToken.None);
        _time.Advance(TimeSpan.FromMinutes(4));
        var second = await source.GetSnapshotAsync(CancellationToken.None);

        Assert.Equal(1, inner.Calls);
        Assert.Same(first.Value, second.Value);
    }

    [Fact]
    public async Task Collects_again_while_the_caller_waits_once_expired_if_stale_datasets_may_not_be_served()
    {
        var inner = new StubSource(_ => Task.FromResult(Snapshot()));
        var source = CreateSource(inner, cacheDuration: TimeSpan.FromMinutes(5), maxStaleness: TimeSpan.Zero);

        await source.GetSnapshotAsync(CancellationToken.None);
        _time.Advance(TimeSpan.FromMinutes(5));
        await source.GetSnapshotAsync(CancellationToken.None);

        Assert.Equal(2, inner.Calls);
    }

    [Fact]
    public async Task Never_caches_a_failure()
    {
        var answers = new Queue<Result<InventorySnapshot>>([Down, Snapshot()]);
        var inner = new StubSource(_ => Task.FromResult(answers.Dequeue()));
        var source = CreateSource(inner);

        var first = await source.GetSnapshotAsync(CancellationToken.None);
        var second = await source.GetSnapshotAsync(CancellationToken.None);

        Assert.False(first.IsSuccess);
        Assert.True(second.IsSuccess);
        Assert.Equal(2, inner.Calls);
    }

    [Fact]
    public async Task Does_not_cache_at_all_when_the_cache_duration_is_zero()
    {
        var inner = new StubSource(_ => Task.FromResult(Snapshot()));
        var source = CreateSource(inner, cacheDuration: TimeSpan.Zero);

        await source.GetSnapshotAsync(CancellationToken.None);
        await source.GetSnapshotAsync(CancellationToken.None);

        Assert.Equal(2, inner.Calls);
    }

    [Fact]
    public async Task Callers_arriving_during_a_collection_share_it_instead_of_starting_their_own()
    {
        var release = new TaskCompletionSource<Result<InventorySnapshot>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var inner = new StubSource(_ => release.Task);
        var source = CreateSource(inner);

        var callers = Enumerable.Range(0, 5).Select(_ => source.GetSnapshotAsync(CancellationToken.None)).ToArray();
        await inner.Started;
        release.SetResult(Snapshot());
        var results = await Task.WhenAll(callers);

        Assert.Equal(1, inner.Calls);
        Assert.All(results, result => Assert.Same(results[0].Value, result.Value));
    }

    [Fact]
    public async Task Callers_sharing_a_collection_all_receive_its_failure()
    {
        var release = new TaskCompletionSource<Result<InventorySnapshot>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var inner = new StubSource(_ => release.Task);
        var source = CreateSource(inner);

        var callers = Enumerable.Range(0, 3).Select(_ => source.GetSnapshotAsync(CancellationToken.None)).ToArray();
        await inner.Started;
        release.SetResult(Down);
        var results = await Task.WhenAll(callers);

        Assert.Equal(1, inner.Calls);
        Assert.All(results, result => Assert.Same(Down, result.Failure));
    }

    [Fact]
    public async Task A_caller_that_gives_up_does_not_cancel_the_collection_for_everyone_else()
    {
        var release = new TaskCompletionSource<Result<InventorySnapshot>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var inner = new StubSource(_ => release.Task);
        var source = CreateSource(inner);
        using var impatient = new CancellationTokenSource();

        var impatientCaller = source.GetSnapshotAsync(impatient.Token);
        var patientCaller = source.GetSnapshotAsync(CancellationToken.None);
        await inner.Started;

        await impatient.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => impatientCaller);
        Assert.False(inner.LastToken.IsCancellationRequested);

        release.SetResult(Snapshot());
        Assert.True((await patientCaller).IsSuccess);
        Assert.Equal(1, inner.Calls);
    }

    [Fact]
    public async Task Reports_a_timeout_and_cancels_the_collection_when_it_overruns_its_budget()
    {
        var inner = new StubSource(async token =>
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            return Snapshot();
        });
        var source = CreateSource(inner, snapshotTimeout: TimeSpan.FromSeconds(90));

        var pending = source.GetSnapshotAsync(CancellationToken.None);
        await inner.Started;
        _time.Advance(TimeSpan.FromSeconds(90));
        var result = await pending;

        Assert.False(result.IsSuccess);
        Assert.Equal(InventoryFailureKind.Timeout, result.Failure.Kind);
        Assert.True(inner.LastToken.IsCancellationRequested);
    }

    [Fact]
    public async Task Recovers_after_an_unexpected_exception_instead_of_staying_stuck_on_it()
    {
        var attempts = 0;
        var inner = new StubSource(_ => ++attempts == 1
            ? Task.FromException<Result<InventorySnapshot>>(new InvalidOperationException("bug"))
            : Task.FromResult(Snapshot()));
        var source = CreateSource(inner);

        await Assert.ThrowsAsync<InvalidOperationException>(() => source.GetSnapshotAsync(CancellationToken.None));
        var second = await source.GetSnapshotAsync(CancellationToken.None);

        Assert.True(second.IsSuccess);
    }

    [Fact]
    public async Task Starts_from_a_fresh_dataset_in_the_shared_store_without_reading_the_upstream()
    {
        var store = new FakeSnapshotStore { Stored = Dataset(age: TimeSpan.FromMinutes(1)) };
        var inner = new StubSource(_ => Task.FromResult(Snapshot()));
        var source = CreateSource(inner, store: store);

        var result = await source.GetSnapshotAsync(CancellationToken.None);

        Assert.Same(store.Stored, result.Value);
        Assert.Equal(0, inner.Calls);
    }

    [Fact]
    public async Task Shares_a_collected_dataset_through_the_store_for_as_long_as_it_may_be_served()
    {
        var store = new FakeSnapshotStore();
        var inner = new StubSource(_ => Task.FromResult(Snapshot()));
        var source = CreateSource(inner, store: store, maxStaleness: TimeSpan.FromHours(24));

        var result = await source.GetSnapshotAsync(CancellationToken.None);

        Assert.Same(result.Value, store.Stored);
        Assert.Equal(TimeSpan.FromHours(24), store.StoredFor);
    }

    [Fact]
    public async Task Does_not_ask_the_shared_store_again_while_its_own_copy_is_fresh()
    {
        var store = new FakeSnapshotStore();
        var source = CreateSource(new StubSource(_ => Task.FromResult(Snapshot())), store: store);

        await source.GetSnapshotAsync(CancellationToken.None);
        _time.Advance(TimeSpan.FromMinutes(4));
        await source.GetSnapshotAsync(CancellationToken.None);

        Assert.Equal(1, store.Reads);
    }

    [Fact]
    public async Task Serves_an_expired_dataset_at_once_and_refreshes_it_in_the_background()
    {
        var stale = Dataset(age: TimeSpan.FromMinutes(10));
        var store = new FakeSnapshotStore { Stored = stale };
        var release = new TaskCompletionSource<Result<InventorySnapshot>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var inner = new StubSource(_ => release.Task);
        var source = CreateSource(inner, store: store);

        var first = await source.GetSnapshotAsync(CancellationToken.None);
        await inner.Started;
        var fresh = Dataset(age: TimeSpan.Zero);
        release.SetResult(fresh);
        await source.BackgroundRefreshIdle;
        var second = await source.GetSnapshotAsync(CancellationToken.None);

        Assert.Same(stale, first.Value);
        Assert.Same(fresh, second.Value);
        Assert.Same(fresh, store.Stored);
        Assert.Equal(1, inner.Calls);
    }

    [Fact]
    public async Task Callers_during_a_background_refresh_get_the_current_dataset_without_starting_another()
    {
        var stale = Dataset(age: TimeSpan.FromMinutes(10));
        var release = new TaskCompletionSource<Result<InventorySnapshot>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var inner = new StubSource(_ => release.Task);
        var source = CreateSource(inner, store: new FakeSnapshotStore { Stored = stale });

        await source.GetSnapshotAsync(CancellationToken.None);
        await inner.Started;
        var during = await Task.WhenAll(Enumerable.Range(0, 3).Select(_ => source.GetSnapshotAsync(CancellationToken.None)));
        release.SetResult(Snapshot());
        await source.BackgroundRefreshIdle;

        Assert.All(during, result => Assert.Same(stale, result.Value));
        Assert.Equal(1, inner.Calls);
    }

    [Fact]
    public async Task Waits_for_the_upstream_when_the_only_dataset_is_older_than_the_staleness_limit()
    {
        var tooOld = Dataset(age: TimeSpan.FromHours(25));
        var inner = new StubSource(_ => Task.FromResult(Snapshot()));
        var source = CreateSource(inner, store: new FakeSnapshotStore { Stored = tooOld }, maxStaleness: TimeSpan.FromHours(24));

        var result = await source.GetSnapshotAsync(CancellationToken.None);

        Assert.NotSame(tooOld, result.Value);
        Assert.Equal(1, inner.Calls);
    }

    [Fact]
    public async Task Leaves_the_refresh_to_the_instance_that_claimed_it()
    {
        var stale = Dataset(age: TimeSpan.FromMinutes(10));
        var store = new FakeSnapshotStore { Stored = stale, GrantClaims = false };
        var inner = new StubSource(_ => Task.FromResult(Snapshot()));
        var source = CreateSource(inner, store: store);

        var result = await source.GetSnapshotAsync(CancellationToken.None);
        await source.BackgroundRefreshIdle;

        Assert.Same(stale, result.Value);
        Assert.Equal(1, store.ClaimAttempts);
        Assert.Equal(0, inner.Calls);
    }

    [Fact]
    public async Task Releases_its_refresh_claim_when_the_refresh_is_done()
    {
        var store = new FakeSnapshotStore { Stored = Dataset(age: TimeSpan.FromMinutes(10)) };
        var source = CreateSource(new StubSource(_ => Task.FromResult(Snapshot())), store: store);

        await source.GetSnapshotAsync(CancellationToken.None);
        await source.BackgroundRefreshIdle;

        Assert.Equal(1, store.ClaimsReleased);
    }

    [Fact]
    public async Task Keeps_serving_the_last_good_dataset_when_a_background_refresh_fails()
    {
        var stale = Dataset(age: TimeSpan.FromMinutes(10));
        var store = new FakeSnapshotStore { Stored = stale };
        var inner = new StubSource(_ => Task.FromResult<Result<InventorySnapshot>>(Down));
        var source = CreateSource(inner, store: store);

        await source.GetSnapshotAsync(CancellationToken.None);
        await source.BackgroundRefreshIdle;
        store.Stored = null; // only this process's own copy is left
        var afterFailure = await source.GetSnapshotAsync(CancellationToken.None);
        await source.BackgroundRefreshIdle;

        Assert.True(inner.Calls >= 1);
        Assert.Same(stale, afterFailure.Value);
    }

    [Fact]
    public async Task Prefers_its_own_newer_dataset_over_an_older_one_in_the_store()
    {
        var store = new FakeSnapshotStore();
        var release = new TaskCompletionSource<Result<InventorySnapshot>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        var inner = new StubSource(_ => ++calls == 1 ? Task.FromResult(Snapshot()) : release.Task);
        var source = CreateSource(inner, store: store);

        var own = await source.GetSnapshotAsync(CancellationToken.None);
        _time.Advance(TimeSpan.FromMinutes(6));
        store.Stored = Dataset(age: TimeSpan.FromMinutes(20));
        var result = await source.GetSnapshotAsync(CancellationToken.None);
        release.SetResult(Snapshot());
        await source.BackgroundRefreshIdle;

        Assert.Same(own.Value, result.Value);
    }

    [Fact]
    public async Task Ignores_a_shared_dataset_dated_in_the_future()
    {
        var future = Dataset(age: TimeSpan.FromHours(-1));
        var inner = new StubSource(_ => Task.FromResult(Snapshot()));
        var source = CreateSource(inner, store: new FakeSnapshotStore { Stored = future });

        var result = await source.GetSnapshotAsync(CancellationToken.None);

        Assert.NotSame(future, result.Value);
        Assert.Equal(1, inner.Calls);
    }

    [Fact]
    public async Task Claims_the_refresh_for_longer_than_a_collection_may_take()
    {
        var store = new FakeSnapshotStore { Stored = Dataset(age: TimeSpan.FromMinutes(10)) };
        var source = CreateSource(new StubSource(_ => Task.FromResult(Snapshot())), snapshotTimeout: TimeSpan.FromSeconds(90), store: store);

        await source.GetSnapshotAsync(CancellationToken.None);
        await source.BackgroundRefreshIdle;

        Assert.True(store.ClaimDuration > TimeSpan.FromSeconds(90), "claimed for " + store.ClaimDuration);
    }

    [Fact]
    public async Task Keeps_serving_when_a_background_refresh_throws_unexpectedly()
    {
        var stale = Dataset(age: TimeSpan.FromMinutes(10));
        var inner = new StubSource(_ => throw new InvalidOperationException("bug"));
        var source = CreateSource(inner, store: new FakeSnapshotStore { Stored = stale });

        var first = await source.GetSnapshotAsync(CancellationToken.None);
        await source.BackgroundRefreshIdle;

        Assert.Same(stale, first.Value);
        Assert.Equal(1, inner.Calls);
    }

    private CachedInventoryRecordSource CreateSource(
        IInventoryRecordSource inner,
        TimeSpan? cacheDuration = null,
        TimeSpan? snapshotTimeout = null,
        TimeSpan? maxStaleness = null,
        FakeSnapshotStore? store = null) =>
        new(
            inner,
            store ?? new FakeSnapshotStore(),
            Options.Create(new InventoryApiOptions
            {
                CacheDuration = cacheDuration ?? TimeSpan.FromMinutes(5),
                SnapshotTimeout = snapshotTimeout ?? TimeSpan.FromSeconds(90),
                MaxStaleness = maxStaleness ?? TimeSpan.FromHours(24),
            }),
            _time,
            NullLogger<CachedInventoryRecordSource>.Instance);

    private InventorySnapshot Dataset(TimeSpan age) =>
        new([new InventoryRecord(1, "Item 1", "Toys", 1m, 1, _time.GetUtcNow())], _time.GetUtcNow() - age);

    private Result<InventorySnapshot> Snapshot() =>
        new InventorySnapshot([new InventoryRecord(1, "Item 1", "Toys", 1m, 1, _time.GetUtcNow())], _time.GetUtcNow());

    private sealed class StubSource(Func<CancellationToken, Task<Result<InventorySnapshot>>> answer) : IInventoryRecordSource
    {
        private readonly TaskCompletionSource _started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _calls;

        public int Calls => Volatile.Read(ref _calls);

        /// <summary>Completes when the wrapped source has been called at least once.</summary>
        public Task Started => _started.Task;

        public CancellationToken LastToken { get; private set; }

        public Task<Result<InventorySnapshot>> GetSnapshotAsync(CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _calls);
            LastToken = cancellationToken;
            _started.TrySetResult();
            return answer(cancellationToken);
        }
    }
}
