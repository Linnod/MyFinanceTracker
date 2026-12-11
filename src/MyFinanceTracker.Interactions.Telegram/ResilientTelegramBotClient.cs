using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.Logging;
using Telegram.Bot;
using Telegram.Bot.Args;
using Telegram.Bot.Exceptions;
using Telegram.Bot.Requests;
using Telegram.Bot.Requests.Abstractions;
using Telegram.Bot.Types;

namespace MyFinanceTracker.Interactions.Telegram;

internal sealed partial class ResilientTelegramBotClient(
    ITelegramBotClient inner,
    TimeProvider timeProvider,
    ILogger<ResilientTelegramBotClient> logger,
    TimeSpan? rpcAttemptTimeout = null,
    TimeSpan? downloadAttemptTimeout = null,
    IReadOnlyList<TimeSpan>? retryDelays = null) : ITelegramBotClient
{
    private static readonly TimeSpan DefaultRpcAttemptTimeout = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan DefaultDownloadAttemptTimeout = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan[] DefaultRetryDelays =
    [
        TimeSpan.FromMilliseconds(500),
        TimeSpan.FromMilliseconds(1500)
    ];

    private readonly TimeSpan rpcAttemptTimeout = rpcAttemptTimeout ?? DefaultRpcAttemptTimeout;
    private readonly TimeSpan downloadAttemptTimeout = downloadAttemptTimeout ?? DefaultDownloadAttemptTimeout;
    private readonly IReadOnlyList<TimeSpan> retryDelays = retryDelays ?? DefaultRetryDelays;

    public bool LocalBotServer => inner.LocalBotServer;

    public long BotId => inner.BotId;

    public TimeSpan Timeout
    {
        get => inner.Timeout;
        set => inner.Timeout = value;
    }

    public IExceptionParser ExceptionsParser
    {
        get => inner.ExceptionsParser;
        set => inner.ExceptionsParser = value;
    }

    public event AsyncEventHandler<ApiRequestEventArgs>? OnMakingApiRequest
    {
        add => inner.OnMakingApiRequest += value;
        remove => inner.OnMakingApiRequest -= value;
    }

    public event AsyncEventHandler<ApiResponseEventArgs>? OnApiResponseReceived
    {
        add => inner.OnApiResponseReceived += value;
        remove => inner.OnApiResponseReceived -= value;
    }

    public Task<TResponse> SendRequest<TResponse>(IRequest<TResponse> request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (request is GetUpdatesRequest)
        {
            return inner.SendRequest(request, ct);
        }

        return ExecuteWithRetry(
            operationName: request.MethodName,
            attemptTimeout: rpcAttemptTimeout,
            action: attemptCt => inner.SendRequest(request, attemptCt),
            ct: ct);
    }

    public Task<bool> TestApi(CancellationToken ct = default) =>
        ExecuteWithRetry(
            operationName: "TestApi",
            attemptTimeout: rpcAttemptTimeout,
            action: inner.TestApi,
            ct: ct);

    public Task DownloadFile(string filePath, Stream destination, CancellationToken ct = default) =>
        DownloadFileWithRetry(
            attemptCt => inner.DownloadFile(filePath, destination, attemptCt),
            destination,
            ct);

    public Task DownloadFile(TGFile file, Stream destination, CancellationToken ct = default) =>
        DownloadFileWithRetry(
            attemptCt => inner.DownloadFile(file, destination, attemptCt),
            destination,
            ct);

    private Task DownloadFileWithRetry(
        Func<CancellationToken, Task> download,
        Stream destination,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(destination);

        var canSeek = destination.CanSeek;
        var startPosition = canSeek ? destination.Position : 0;

        Action? beforeRetry = canSeek ? ResetDestination : null;

        return ExecuteWithRetry(
            operationName: "DownloadFile",
            attemptTimeout: downloadAttemptTimeout,
            action: async attemptCt =>
            {
                await download(attemptCt);
                return true;
            },
            ct: ct,
            canRetry: canSeek,
            beforeRetry: beforeRetry);

        void ResetDestination()
        {
            destination.Position = startPosition;
            destination.SetLength(startPosition);
        }
    }

    private async Task<TResult> ExecuteWithRetry<TResult>(
        string operationName,
        TimeSpan attemptTimeout,
        Func<CancellationToken, Task<TResult>> action,
        CancellationToken ct,
        bool canRetry = true,
        Action? beforeRetry = null)
    {
        var totalAttempts = 1 + retryDelays.Count;

        for (var attempt = 1; attempt <= totalAttempts; attempt++)
        {
            using var timeoutCts = new CancellationTokenSource(attemptTimeout, timeProvider);
            using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct, timeoutCts.Token);

            try
            {
                return await action(linkedCts.Token);
            }
            catch (Exception ex) when (canRetry && attempt < totalAttempts && IsTransient(ex, ct))
            {
                var delay = retryDelays[attempt - 1];
                LogRequestRetrying(ex, operationName, attempt, totalAttempts, delay.TotalMilliseconds);

                beforeRetry?.Invoke();

                await Task.Delay(delay, timeProvider, ct);
            }
        }

        throw new UnreachableException();
    }

    private static bool IsTransient(Exception ex, CancellationToken outerCt)
    {
        if (outerCt.IsCancellationRequested)
        {
            return false;
        }

        return ex switch
        {
            OperationCanceledException => true,
            ApiRequestException apiEx => apiEx.ErrorCode >= 500,
            RequestException reqEx =>
                reqEx.HttpStatusCode is >= HttpStatusCode.InternalServerError ||
                reqEx.InnerException is HttpRequestException
                    or OperationCanceledException
                    or TimeoutException
                    or IOException
                    or SocketException,
            HttpRequestException or IOException or SocketException => true,
            _ => false
        };
    }
}
