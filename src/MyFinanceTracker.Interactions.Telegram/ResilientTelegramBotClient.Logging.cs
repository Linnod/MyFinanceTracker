using Microsoft.Extensions.Logging;

namespace MyFinanceTracker.Interactions.Telegram;

using static MyFinanceTracker.Interactions.Telegram.Logging.LogEvents.Client;

internal sealed partial class ResilientTelegramBotClient
{
    [LoggerMessage(
        EventId = RequestRetrying,
        Level = LogLevel.Warning,
        Message = "Telegram Bot API request '{Operation}' failed on attempt {Attempt}/{TotalAttempts}; retrying in {DelayMs} ms")]
    partial void LogRequestRetrying(Exception ex, string operation, int attempt, int totalAttempts, double delayMs);
}
