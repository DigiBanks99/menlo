using CSharpFunctionalExtensions;
using Menlo.Lib.Common.Abstractions;
using Menlo.Lib.Common.Errors;
using Menlo.Lib.Common.ValueObjects;
using Shouldly;

namespace Menlo.Lib.Tests.Common.ValueObjects;

/// <summary>
/// Tests for Money Value Object creation and validation.
/// Test Cases: TC-MON-001 through TC-MON-005
/// </summary>
public sealed class MoneyCreationTests
{
    /// <summary>
    /// TC-MON-001: Create Money with valid amount and currency
    /// </summary>
    [Test]
    public void GivenValidAmountAndCurrency_WhenCreatingMoney()
    {
        // Arrange
        decimal amount = 100.50m;
        string currency = "ZAR";

        // Act
        Result<Money, Error> result = Money.Create(amount, currency);

        // Assert
        ItShouldSucceed(result);
        ItShouldHaveCorrectAmount(result, amount);
        ItShouldHaveCorrectCurrency(result, currency);
    }

    /// <summary>
    /// TC-MON-002: Create Money with negative amount (allowed for budgeting)
    /// </summary>
    [Test]
    public void GivenNegativeAmount_WhenCreatingMoney()
    {
        // Arrange
        decimal amount = -50.25m;
        string currency = "USD";

        // Act
        Result<Money, Error> result = Money.Create(amount, currency);

        // Assert
        ItShouldSucceed(result);
        ItShouldHaveCorrectAmount(result, amount);
    }

    /// <summary>
    /// TC-MON-003: Create Money with zero amount
    /// </summary>
    [Test]
    public void GivenZeroAmount_WhenCreatingMoney()
    {
        // Arrange
        string currency = "EUR";

        // Act
        Result<Money, Error> result = Money.Create(0m, currency);

        // Assert
        ItShouldSucceed(result);
        ItShouldHaveCorrectAmount(result, 0m);
    }

    /// <summary>
    /// TC-MON-003: Create Money.Zero helper
    /// </summary>
    [Test]
    public void GivenCurrency_WhenCreatingZeroMoney()
    {
        // Arrange
        string currency = "GBP";

        // Act
        Money money = Money.Zero(currency);

        // Assert
        ItShouldHaveZeroAmount(money);
        ItShouldHaveUpperCaseCurrency(money, currency);
    }

    /// <summary>
    /// TC-MON-004: Reject empty or null currency
    /// </summary>
    [Test]
    [Arguments("")]
    [Arguments("   ")]
    public void GivenEmptyOrNullCurrency_WhenCreatingMoney(string currency)
    {
        // Arrange
        decimal amount = 100m;

        // Act
        Result<Money, Error> result = Money.Create(amount, currency);

        // Assert
        ItShouldFailWithEmptyCurrencyError(result);
    }

    /// <summary>
    /// TC-MON-004: Reject null currency
    /// </summary>
    [Test]
    public void GivenNullCurrency_WhenCreatingMoney()
    {
        // Arrange
        decimal amount = 100m;
        string currency = null!;

        // Act
        Result<Money, Error> result = Money.Create(amount, currency);

        // Assert
        ItShouldFailWithEmptyCurrencyError(result);
    }

    /// <summary>
    /// TC-MON-005: Currency should be uppercase
    /// </summary>
    [Test]
    public void GivenLowercaseCurrency_WhenCreatingMoney()
    {
        // Arrange
        decimal amount = 100m;
        string currency = "usd";

        // Act
        Result<Money, Error> result = Money.Create(amount, currency);

        // Assert
        ItShouldSucceed(result);
        ItShouldHaveUpperCaseCurrency(result.Value, "USD");
    }

    /// <summary>
    /// TC-MON-005: Amount should be rounded to 2 decimal places
    /// </summary>
    [Test]
    [Arguments(100.125, 100.12)]  // Rounds down (banker's rounding)
    [Arguments(100.135, 100.14)]  // Rounds up
    [Arguments(100.115, 100.12)]  // Rounds to even (banker's rounding)
    public void GivenAmountWithMoreThanTwoDecimals_WhenCreatingMoney(decimal input, decimal expected)
    {
        // Arrange
        string currency = "ZAR";

        // Act
        Result<Money, Error> result = Money.Create(input, currency);

        // Assert
        ItShouldSucceed(result);
        ItShouldHaveCorrectAmount(result, expected);
    }

    /// <summary>
    /// TC-MON-005: Test Money equality
    /// </summary>
    [Test]
    public void GivenSameAmountAndCurrency_WhenComparingMoney()
    {
        // Arrange
        Money money1 = Money.Create(100.00m, "ZAR").Value;
        Money money2 = Money.Create(100.00m, "ZAR").Value;

        // Act & Assert
        ItShouldBeEqual(money1, money2);
    }

    /// <summary>
    /// TC-MON-005: Test Money inequality with different amounts
    /// </summary>
    [Test]
    public void GivenDifferentAmounts_WhenComparingMoney()
    {
        // Arrange
        Money money1 = Money.Create(100.00m, "ZAR").Value;
        Money money2 = Money.Create(200.00m, "ZAR").Value;

        // Act & Assert
        ItShouldNotBeEqual(money1, money2);
    }

    /// <summary>
    /// TC-MON-005: Test Money inequality with different currencies
    /// </summary>
    [Test]
    public void GivenDifferentCurrencies_WhenComparingMoney()
    {
        // Arrange
        Money money1 = Money.Create(100.00m, "ZAR").Value;
        Money money2 = Money.Create(100.00m, "USD").Value;

        // Act & Assert
        ItShouldNotBeEqual(money1, money2);
    }

    // Assertion Helpers

    private static void ItShouldSucceed(Result<Money, Error> result)
    {
        result.IsSuccess.ShouldBeTrue();
    }

    private static void ItShouldHaveCorrectAmount(Result<Money, Error> result, decimal expectedAmount)
    {
        result.Value.Amount.ShouldBe(expectedAmount);
    }

    private static void ItShouldHaveCorrectCurrency(Result<Money, Error> result, string expectedCurrency)
    {
        result.Value.Currency.ShouldBe(expectedCurrency.ToUpperInvariant());
    }

    private static void ItShouldHaveZeroAmount(Money money)
    {
        money.Amount.ShouldBe(0m);
    }

    private static void ItShouldHaveUpperCaseCurrency(Money money, string expectedCurrency)
    {
        money.Currency.ShouldBe(expectedCurrency.ToUpperInvariant());
    }

    private static void ItShouldFailWithEmptyCurrencyError(Result<Money, Error> result)
    {
        result.IsFailure.ShouldBeTrue();
        result.Error.ShouldBeOfType<EmptyCurrencyError>();
        result.Error.Code.ShouldBe("MONEY_000");
    }

    private static void ItShouldBeEqual(Money money1, Money money2)
    {
        money1.ShouldBe(money2);
        (money1 == money2).ShouldBeTrue();
    }

    private static void ItShouldNotBeEqual(Money money1, Money money2)
    {
        money1.ShouldNotBe(money2);
        (money1 != money2).ShouldBeTrue();
    }

    [Test]
    [Arguments(100.005, false)]
    [Arguments(0.001, false)]
    [Arguments(100.00, true)]
    [Arguments(100.5, true)]
    [Arguments(-100.25, true)]
    [Arguments(1e20, false)]
    [Arguments(-1e20, false)]
    public void AnAmountIsStorableOnlyInRandAndCentsWithinTheMaximum(double amount, bool expected)
    {
        Money.IsStorable((decimal)amount).ShouldBe(expected);
    }

    [Test]
    public void TheMaximumItselfIsStorableAndACentMoreIsNot()
    {
        Money.IsStorable(Money.MaxStoredAmount).ShouldBeTrue();
        Money.IsStorable(Money.MaxStoredAmount + 0.01m).ShouldBeFalse();
    }

    [Test]
    public void CreatingAStorableMoneyRefusesWhatRoundingWouldChange()
    {
        Result<Money, Error> threeDecimals = Money.CreateStorable(100.005m, "ZAR");
        Result<Money, Error> tooLarge = Money.CreateStorable(1e20m, "ZAR");
        Result<Money, Error> fine = Money.CreateStorable(100.5m, "ZAR");

        threeDecimals.Error.ShouldBeOfType<InvalidMoneyAmountError>();
        tooLarge.Error.ShouldBeOfType<InvalidMoneyAmountError>();
        fine.Value.Amount.ShouldBe(100.5m);
    }
}
