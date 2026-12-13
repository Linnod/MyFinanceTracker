using Microsoft.Extensions.Logging;
using MyFinanceTracker.UseCases.Behaviors;

namespace MyFinanceTracker.UseCases.Transaction.GetBalance.Behaviors;

internal sealed partial class GetBalanceLoggingBehavior(
    ILogger<GetBalanceLoggingBehavior> logger)
    : LoggingBehaviorBase<GetBalanceRequest, GetBalanceResponse>
{
    protected override void OnStarting(GetBalanceRequest request) =>
        LogStarting(request);

    protected override void OnResult(GetBalanceResponse response)
    {
        if (response is GetBalanceResponse.Success success)
        {
            LogSuccess(success);
        }
    }

    protected override void OnCriticalError(Exception ex) =>
        LogCriticalError(ex);

    protected override GetBalanceResponse CreateFailureResponse() =>
        new GetBalanceResponse.Failure();
}
