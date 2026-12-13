using MyFinanceTracker.Domain.Entities;
using MyFinanceTracker.Domain.Exceptions;

namespace MyFinanceTracker.Domain.Tests.Entities;

public sealed class TransactionTests
{
    private static Category CreateTestCategory() =>
        new("food", "Food");

    [Fact]
    public void Constructor_WithValidArguments_InitializesPropertiesCorrectly()
    {
        // arrange
        var id = Guid.NewGuid();
        var type = TransactionType.Income;
        var category = new Category("salary", "Salary");
        var amount = 1500.00m;
        var date = new DateTime(2026, 5, 10, 14, 30, 45);
        var note = "Monthly salary";

        // act
        var transaction = new Transaction(id, type, category, amount, date, note);

        // assert
        Assert.Equal(id, transaction.Id);
        Assert.Equal(type, transaction.Type);
        Assert.Equal(category, transaction.Category);
        Assert.Equal(1500.00m, transaction.Amount);
        Assert.Equal(date, transaction.Date);
        Assert.Equal(note, transaction.Note);
    }

    [Fact]
    public void Constructor_WithEmptyId_ThrowsDomainException()
    {
        // arrange
        var id = Guid.Empty;
        var category = CreateTestCategory();

        // act
        Transaction act() => new(id, TransactionType.Expense, category, 10m, new DateTime(2026, 5, 10, 10, 0, 0), null);

        // assert
        var exception = Assert.Throws<DomainException>((Func<Transaction>)act);
        Assert.Equal("Transaction ID cannot be empty.", exception.Message);
    }

    [Fact]
    public void Constructor_WithNullCategory_ThrowsDomainException()
    {
        // arrange
        var id = Guid.NewGuid();

        // act
        Transaction act() => new(id, TransactionType.Expense, null!, 10m, new DateTime(2026, 5, 10, 10, 0, 0), null);

        // assert
        var exception = Assert.Throws<DomainException>(act);
        Assert.Equal("Transaction category is required.", exception.Message);
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(-1.0)]
    [InlineData(-100.50)]
    public void Constructor_WithNonPositiveAmount_ThrowsDomainException(decimal invalidAmount)
    {
        // arrange
        var id = Guid.NewGuid();
        var category = CreateTestCategory();

        // act
        Transaction act() => new(
            id,
            TransactionType.Expense,
            category,
            invalidAmount,
            new DateTime(2026, 5, 10, 10, 0, 0),
            null);

        // assert
        var exception = Assert.Throws<DomainException>(act);
        Assert.Equal("Transaction amount must be greater than zero.", exception.Message);
    }

    [Theory]
    [InlineData(10.123)]
    [InlineData(0.001)]
    public void Constructor_WithTooManyDecimalPlaces_ThrowsDomainException(decimal invalidAmount)
    {
        // arrange
        var id = Guid.NewGuid();
        var category = CreateTestCategory();
        var expectedMessage = $"Transaction amount cannot have more than {FinancialRules.MaxAmountDecimalPlaces} decimal places.";

        // act
        Transaction act() => new(
            id,
            TransactionType.Expense,
            category,
            invalidAmount,
            new DateTime(2026, 5, 10, 10, 0, 0),
            null);

        // assert
        var exception = Assert.Throws<DomainException>(act);
        Assert.Equal(expectedMessage, exception.Message);
    }

    [Theory]
    [InlineData(1899)]
    [InlineData(2101)]
    public void Constructor_WithInvalidDateYear_ThrowsDomainException(int invalidYear)
    {
        // arrange
        var id = Guid.NewGuid();
        var category = CreateTestCategory();
        var invalidDate = new DateTime(invalidYear, 1, 1, 0, 0, 0);
        var expectedMessage = $"Transaction date year must be between {FinancialRules.MinAllowedYear} and {FinancialRules.MaxAllowedYear}.";

        // act
        Transaction act() => new(id, TransactionType.Expense, category, 10m, invalidDate, null);

        // assert
        var exception = Assert.Throws<DomainException>(act);
        Assert.Equal(expectedMessage, exception.Message);
    }
}
