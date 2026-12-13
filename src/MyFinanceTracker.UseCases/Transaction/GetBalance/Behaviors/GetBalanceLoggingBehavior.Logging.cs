using Microsoft.Extensions.Logging;
using MyFinanceTracker.UseCases.Logging;

namespace MyFinanceTracker.UseCases.Transaction.GetBalance.Behaviors;

using static LogEvents.Transactions.GetBalance;

internal sealed partial class GetBalanceLoggingBehavior
{
    [LoggerMessage(
        EventId = Starting,
        Level = LogLevel.Debug,
        Message = "Starting balance calculation for request: {Request}")]
    partial void LogStarting(GetBalanceRequest request);

    [LoggerMessage(
        EventId = Completed,
        Level = LogLevel.Information,
        Message = "Balance calculation completed: {Response}")]
    partial void LogSuccess(GetBalanceResponse.Success response);

    [LoggerMessage(
        EventId = CriticalError,
        Level = LogLevel.Error,
        Message = "Critical failure during balance calculation")]
    partial void LogCriticalError(Exception ex);
}
