using MediatR;

namespace MyFinanceTracker.UseCases.Transaction.GetBalance;

public sealed record GetBalanceRequest : IRequest<GetBalanceResponse>
{
    public override string ToString() => "Get balance";
}
