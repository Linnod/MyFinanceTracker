using FluentAssertions;
using MyFinanceTracker.Domain.Entities;
using MyFinanceTracker.Domain.Repositories;
using MyFinanceTracker.UseCases.Transaction.GetBalance;
using NSubstitute;

namespace MyFinanceTracker.UseCases.Tests.Transaction.GetBalance;

public sealed class GetBalanceHandlerTests
{
    private readonly ITransactionRepository transactionRepository = Substitute.For<ITransactionRepository>();
    private readonly GetBalanceHandler sut;

    private readonly Domain.Entities.Category foodCategory = new("food", "Food");
    private readonly Domain.Entities.Category salaryCategory = new("salary", "Salary");

    public GetBalanceHandlerTests()
    {
        sut = new GetBalanceHandler(transactionRepository);
    }

    public static TheoryData<decimal[], decimal[], decimal, decimal, decimal> BalanceCases => new()
    {
        { [], [], 0m, 0m, 0m },
        { [1500.55m, 499.45m], [120.30m, 50.15m], 1829.55m, 2000.00m, 170.45m },
        { [100.00m], [250.75m], -150.75m, 100.00m, 250.75m },
        { [], [42.50m, 17.50m], -60.00m, 0m, 60.00m },
        { [750.25m, 249.75m], [], 1000.00m, 1000.00m, 0m }
    };

    [Theory]
    [MemberData(nameof(BalanceCases))]
    public async Task Handle_VariousTransactions_ReturnsExpectedBalanceAndBreakdown(
        decimal[] incomes,
        decimal[] expenses,
        decimal expectedBalance,
        decimal expectedIncome,
        decimal expectedExpense)
    {
        // arrange
        IReadOnlyList<Domain.Entities.Transaction> transactions =
        [
            .. incomes.Select(amount => CreateTransaction(TransactionType.Income, salaryCategory, amount)),
            .. expenses.Select(amount => CreateTransaction(TransactionType.Expense, foodCategory, amount))
        ];

        transactionRepository.GetAll(Arg.Any<CancellationToken>())
            .Returns(transactions);

        // act
        var result = await sut.Handle(new GetBalanceRequest(), CancellationToken.None);

        // assert
        var success = result.Should().BeOfType<GetBalanceResponse.Success>().Subject;
        success.Balance.Should().Be(expectedBalance);
        success.TotalIncome.Should().Be(expectedIncome);
        success.TotalExpense.Should().Be(expectedExpense);
    }

    private static Domain.Entities.Transaction CreateTransaction(
        TransactionType type,
        Domain.Entities.Category category,
        decimal amount) =>
        new(
            Guid.NewGuid(),
            type,
            category,
            amount,
            new DateTime(2026, 11, 16, 12, 0, 0),
            null);
}
