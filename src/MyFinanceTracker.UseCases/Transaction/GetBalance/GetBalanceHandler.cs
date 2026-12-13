using System.Diagnostics;
using MediatR;
using MyFinanceTracker.Domain.Entities;
using MyFinanceTracker.Domain.Repositories;

namespace MyFinanceTracker.UseCases.Transaction.GetBalance;

internal sealed class GetBalanceHandler(ITransactionRepository transactionRepository)
    : IRequestHandler<GetBalanceRequest, GetBalanceResponse>
{
    public async Task<GetBalanceResponse> Handle(GetBalanceRequest request, CancellationToken ct)
    {
        var transactions = await transactionRepository.GetAll(ct);

        var totalIncome = 0m;
        var totalExpense = 0m;

        foreach (var transaction in transactions)
        {
            switch (transaction.Type)
            {
                case TransactionType.Income:
                    totalIncome += transaction.Amount;
                    break;

                case TransactionType.Expense:
                    totalExpense += transaction.Amount;
                    break;

                default:
                    throw new UnreachableException($"Unsupported transaction type: {transaction.Type}");
            }
        }

        var balance = totalIncome - totalExpense;

        return new GetBalanceResponse.Success(balance, totalIncome, totalExpense);
    }
}
