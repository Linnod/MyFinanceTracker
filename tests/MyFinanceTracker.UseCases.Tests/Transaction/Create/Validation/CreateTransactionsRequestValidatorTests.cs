using FluentAssertions;
using FluentValidation.TestHelper;
using MyFinanceTracker.Domain.Entities;
using MyFinanceTracker.UseCases.Transaction.Create;
using MyFinanceTracker.UseCases.Transaction.Create.Validation;

namespace MyFinanceTracker.UseCases.Tests.Transaction.Create.Validation;

public sealed class CreateTransactionsRequestValidatorTests
{
    private readonly CreateTransactionsRequestValidator sut;

    public CreateTransactionsRequestValidatorTests()
    {
        sut = new CreateTransactionsRequestValidator();
    }

    [Fact]
    public void Validate_RequestIsValid_ReturnsNoErrors()
    {
        // arrange
        var request = new CreateTransactionsRequest(
        [
            new CreateTransactionItem(
                TransactionType.Expense,
                100m,
                "food",
                new DateTime(2026, 1, 27),
                "Lunch")
        ]);

        // act
        var result = sut.TestValidate(request);

        // assert
        result.ShouldNotHaveAnyValidationErrors();
    }

    [Fact]
    public void Validate_ItemsEmpty_ReturnsRequiredError()
    {
        // arrange
        var request = new CreateTransactionsRequest([]);

        // act
        var result = sut.TestValidate(request);

        // assert
        result.ShouldHaveValidationErrorFor(x => x.Items)
            .WithErrorCode(ValidationErrorCode.Transaction.AmountRequired);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Validate_AmountIsNotPositive_ReturnsMustBePositiveError(decimal amount)
    {
        // arrange
        var request = new CreateTransactionsRequest(
        [
            new CreateTransactionItem(
            TransactionType.Expense,
            amount,
            "food",
            new DateTime(2026, 1, 27),
            "Lunch")
        ]);

        // act
        var result = sut.TestValidate(request);

        // assert
        result.ShouldHaveValidationErrorFor("Items[0].Amount")
            .WithErrorCode(ValidationErrorCode.Transaction.AmountMustBePositive);
    }

    [Theory]
    [InlineData(10.123)]
    [InlineData(0.001)]
    public void Validate_AmountHasTooManyDecimalPlaces_ReturnsTooManyDecimalPlacesError(decimal amount)
    {
        // arrange
        var request = new CreateTransactionsRequest(
        [
            new CreateTransactionItem(
                TransactionType.Expense,
                amount,
                "food",
                new DateTime(2026, 1, 27),
                "Lunch")
        ]);

        // act
        var result = sut.TestValidate(request);

        // assert
        result.Errors.Should().ContainSingle(e =>
            e.PropertyName == "Items[0].Amount" &&
            e.ErrorCode == ValidationErrorCode.Transaction.AmountTooManyDecimalPlaces);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData(null)]
    public void Validate_CategoryIdIsEmpty_ReturnsCategoryRequiredError(string? categoryId)
    {
        // arrange
        var request = new CreateTransactionsRequest(
        [
            new CreateTransactionItem(
                TransactionType.Expense,
                100m,
                categoryId!,
                new DateTime(2026, 1, 27),
                "Lunch")
        ]);

        // act
        var result = sut.TestValidate(request);

        // assert
        result.ShouldHaveValidationErrorFor("Items[0].CategoryId")
            .WithErrorCode(ValidationErrorCode.Transaction.CategoryRequired);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(1)]
    public void Validate_DateOutOfRange_ReturnsError(int offset)
    {
        // arrange
        var year = offset < 0
            ? FinancialRules.MinAllowedYear - 1
            : FinancialRules.MaxAllowedYear + 1;

        var request = new CreateTransactionsRequest(
        [
            new CreateTransactionItem(
                TransactionType.Expense,
                100m,
                "food",
                new DateTime(year, 1, 1),
                "Lunch")
        ]);

        // act
        var result = sut.TestValidate(request);

        // assert
        result.Errors.Should().ContainSingle(e =>
            e.PropertyName == "Items[0].Date.Year" &&
            e.ErrorCode == ValidationErrorCode.Transaction.DateOutOfRange);
    }
}
