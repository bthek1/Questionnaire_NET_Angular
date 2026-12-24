using CommunityToolkit.Mvvm.ComponentModel;
using FormBuilder.Mobile.Core.Api;
using FormBuilder.Mobile.Core.Api.Auth.Models;

namespace FormBuilder.Mobile.Core.Session;

public sealed record SignedInUser(Guid Id, string Email, Guid TenantId, string TenantName);

// What the app knows about the session, by the rules of AuthService in the web app. The session
// is a cookie that only reaches /api/auth; the rest of the API reads a 5-minute access token from
// another cookie, which RenewAsync replaces. Properties change on background threads.
public sealed partial class UserSession(CookieJar jar, TimeProvider? time = null) : ObservableObject
{
    // The live stream cannot send a refused request again, so the token is renewed before it
    // expires, not only after a 401.
    private static readonly TimeSpan RenewBefore = TimeSpan.FromMinutes(1);
    // Also the wait before trying again when the renewal failed. A clock that runs ahead of the
    // server's then cannot make it renew in a loop.
    private static readonly TimeSpan MinRenew = TimeSpan.FromSeconds(30);

    // Identity's 401 details for a failed login, in the web's words.
    private static readonly Dictionary<string, string> LoginErrors = new()
    {
        ["Failed"] = "Wrong email or password.",
        ["LockedOut"] = "Too many failed attempts. Try again in 15 minutes.",
    };

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly Lock _gate = new();
    private ApiConnection? _api;
    private Task<SignedInUser?>? _renewing;
    private ITimer? _timer;
    private DateTimeOffset? _expiresAt;
    private bool _loaded;
    private bool _visible = true;
    private int _settingUp;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSignedIn))]
    public partial SignedInUser? User { get; private set; }

    public bool IsSignedIn => User is not null;

    // Requests wait for the database of a new organisation; the lists show a message.
    [ObservableProperty]
    public partial bool IsSettingUp { get; private set; }

    internal TimeProvider Time => _time;

    internal void Use(ApiConnection api)
    {
        lock (_gate)
        {
            _api = api;
            _renewing = null;
        }
        Expire();
        _loaded = false;
    }

    // The session the cookies give, asked for once. Without an answer the app goes on as a
    // visitor, and asks again the next time: the phone may only have been offline.
    public async Task LoadAsync()
    {
        if (_loaded) return;
        await jar.LoadAsync().ConfigureAwait(false);
        try
        {
            // A visitor's first screen does not wait for a request that can only say no.
            if (_api is { } api && jar.HasSession(api.Server.Origin)) await RenewAsync().ConfigureAwait(false);
            _loaded = true;
        }
        catch (Exception e) when (ApiError.IsExpected(e))
        {
        }
    }

    // Gets a new access token. Null when the session has ended; an exception when the auth side
    // does not answer, and then the session stays. Calls made while one runs share its request.
    public Task<SignedInUser?> RenewAsync()
    {
        lock (_gate)
        {
            if (_renewing is { IsCompleted: false }) return _renewing;
            var api = _api ?? throw new InvalidOperationException("No server chosen");
            return _renewing = Task.Run(() => RenewAsync(api));
        }
    }

    private async Task<SignedInUser?> RenewAsync(ApiConnection api)
    {
        try
        {
            var token = await api.CallAsync(api.Auth.Api.Auth.Token.ToPostRequestInformation(), TokenDto.CreateFromDiscriminatorValue).ConfigureAwait(false);
            if (token?.User is not { Id: { } id, TenantId: { } tenant } user) return null;
            // The server was changed while this one answered.
            if (api != _api) return null;
            User = new(id, user.Email ?? "", tenant, user.TenantName ?? "");
            Schedule(token.ExpiresAt is { } at ? at - RenewBefore - _time.GetUtcNow() : null, token.ExpiresAt);
            return User;
        }
        catch (ApiError e) when (e.Status == 401)
        {
            if (api == _api) Expire();
            return null;
        }
        catch (Exception e) when (ApiError.IsExpected(e))
        {
            if (api == _api && IsSignedIn) Schedule(MinRenew, _expiresAt);
            throw;
        }
    }

    public async Task<SignedInUser?> LoginAsync(string email, string password)
    {
        var api = _api ?? throw new InvalidOperationException("No server chosen");
        await SettleAsync().ConfigureAwait(false);
        try
        {
            await api.CallAsync(api.Auth.Api.Auth.Login.ToPostRequestInformation(new() { Email = email, Password = password },
                c => c.QueryParameters.UseCookies = true)).ConfigureAwait(false);
        }
        catch (ApiError e) when (LoginErrors.TryGetValue(e.Message, out var text))
        {
            throw new ApiError(text, e.Status);
        }
        var user = await RenewAsync().ConfigureAwait(false);
        _loaded = true;
        return user;
    }

    // Signed out on this phone either way: the server may be out of reach, or the session over.
    public async Task LogoutAsync()
    {
        await SettleAsync().ConfigureAwait(false);
        try
        {
            if (_api is { } api) await api.CallAsync(api.Auth.Api.Auth.Logout.ToPostRequestInformation()).ConfigureAwait(false);
        }
        catch (Exception e) when (ApiError.IsExpected(e))
        {
        }
        Expire();
        jar.Clear();
    }

    // A renewal that ends later would put its cookies back, or give the answer for the old ones.
    private async Task SettleAsync()
    {
        Task? running;
        lock (_gate) running = _renewing;
        if (running is not null) await running.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
    }

    // Forgets the session without a request, after the API answered 401.
    internal void Expire()
    {
        Schedule(null, null);
        User = null;
    }

    // False while the app is in the background: a renewal every 4 minutes would keep a forgotten
    // phone's session alive for good.
    public void SetVisible(bool visible)
    {
        _visible = visible;
        if (visible && _time.GetUtcNow() > _expiresAt - RenewBefore) RenewNow();
    }

    private void Schedule(TimeSpan? delay, DateTimeOffset? expiresAt)
    {
        lock (_gate)
        {
            _timer?.Dispose();
            _expiresAt = expiresAt;
            _timer = delay is { } wait
                ? _time.CreateTimer(_ => RenewNow(), null, wait > MinRenew ? wait : MinRenew, Timeout.InfiniteTimeSpan)
                : null;
        }
    }

    private void RenewNow()
    {
        if (!_visible || !IsSignedIn) return;
        // A failure has set its own next try.
        _ = RenewAsync().ContinueWith(t => t.Exception, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously);
    }

    internal void SettingUp(int change)
    {
        lock (_gate)
        {
            _settingUp += change;
            IsSettingUp = _settingUp > 0;
        }
    }
}
