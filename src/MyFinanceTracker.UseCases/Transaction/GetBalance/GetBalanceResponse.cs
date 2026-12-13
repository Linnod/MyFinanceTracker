namespace MyFinanceTracker.UseCases.Transaction.GetBalance;

public closed record GetBalanceResponse : UseCaseResponse
{
    public sealed record Success(
        decimal Balance,
        decimal TotalIncome,
        decimal TotalExpense
    ) : GetBalanceResponse
    {
        public override string ToString() =>
            $"Balance: {Balance:0.00} (Income: {TotalIncome:0.00}, Expenses: {TotalExpense:0.00})";
    }

    public sealed record Failure() : GetBalanceResponse, IFailureResponse
    {
        public override string ToString() => "Failed to get balance";
    }
}
