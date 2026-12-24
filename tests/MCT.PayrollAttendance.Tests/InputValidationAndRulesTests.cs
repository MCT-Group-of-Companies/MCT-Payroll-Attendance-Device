using MCT.PayrollAttendance.Controls;
using MCT.PayrollAttendance.Services.Validation;

namespace MCT.PayrollAttendance.Tests;

public class InputValidationAndRulesTests
{
    [Theory]
    [InlineData("", false, 0, "")]
    [InlineData("0", false, 0, "0")]
    [InlineData("05", false, 0, "5")]
    [InlineData("000123", false, 0, "123")]
    [InlineData("00", false, 0, "0")]
    [InlineData("abc12.345xyz", true, 2, "12.34")]
    [InlineData("05.50", true, 2, "5.50")]
    [InlineData("0.25", true, 2, "0.25")]
    [InlineData(".75", true, 2, "0.75")]
    public void SanitizeNumericInput_HandlesLeadingZerosPasteAndDecimals(
        string raw,
        bool allowDecimal,
        int maxDecimals,
        string expected)
    {
        string actual = FieldValidationRules.SanitizeNumericInput(raw, allowDecimal, maxDecimals);
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void AppTextBox_AllowsClearingWhileEditing_AndValidatesRange()
    {
        using var box = new AppTextBox
        {
            LabelText = "Hours / Day",
            InputMode = AppInputMode.Integer,
            MinValue = 1m,
            MaxValue = 24m,
            IsRequired = true,
            RestoreDefaultOnBlur = true
        };
        box.SetTextAndDefault("8");

        box.Text = string.Empty;
        Assert.Equal(string.Empty, box.Text);

        box.Text = "05";
        Assert.Equal("5", box.Text);

        box.Text = "99";
        Assert.False(box.Validate());
        Assert.True(box.HasError);

        box.Text = "8";
        Assert.True(box.Validate());
        Assert.False(box.HasError);
    }

    [Fact]
    public void AppTextBox_RequiredWithoutRestore_ShowsErrorWhenEmpty()
    {
        using var box = new AppTextBox
        {
            LabelText = "Daily rate (PHP)",
            InputMode = AppInputMode.Money,
            MinValue = 0.01m,
            IsRequired = true,
            RestoreDefaultOnBlur = false
        };

        box.Text = string.Empty;
        Assert.False(box.Validate());
        Assert.True(box.HasError);
    }

    [Fact]
    public void ValidateTime24h_And_ValidateEmail_EnforceFormats()
    {
        Assert.Null(FieldValidationRules.ValidateTime24h("22:00", "Shift Start", required: true, out _));
        Assert.NotNull(FieldValidationRules.ValidateTime24h("25:99", "Shift Start", required: true, out _));
        Assert.Null(FieldValidationRules.ValidateEmail("user@mctgroup.com.ph", required: true));
        Assert.NotNull(FieldValidationRules.ValidateEmail("invalid-email", required: true));
    }
}
