using BuildingBlocks.Diagnostics;

namespace BuildingBlocks.UnitTests;

public class SensitiveDataTests
{
    [Theory]
    [InlineData("13812345678", "138****5678")]
    [InlineData("+8613812345678", "+86138****5678")]
    [InlineData("8613812345678", "86138****5678")]
    public void MaskPhone_WithPhone_KeepsPrefixAndLastFour(string phone, string expected) =>
        SensitiveData.MaskPhone(phone).ShouldBe(expected);

    [Theory]
    [InlineData(null, "")]
    [InlineData("", "")]
    [InlineData("12345", "*****")]
    [InlineData("not-a-phone-number", "***********")]
    public void MaskPhone_WithNonPhone_DoesNotLeakInput(string? input, string expected) =>
        SensitiveData.MaskPhone(input).ShouldBe(expected);

    [Theory]
    [InlineData("用户 13812345678 登录，备用 15900001111", "用户 138****5678 登录，备用 159****1111")]
    [InlineData("phone=13812345678&x=1", "phone=138****5678&x=1")]
    public void MaskPhones_MasksEveryPhoneInText(string text, string expected) =>
        SensitiveData.MaskPhones(text).ShouldBe(expected);

    [Theory]
    [InlineData("订单号 2024138123456789")] // 更长数字串中的 11 位片段不是手机号
    [InlineData("12812345678")] // 第二位不是 3-9
    [InlineData("数量 1381234567")] // 只有 10 位
    public void MaskPhones_LeavesNonPhonesUntouched(string text) =>
        SensitiveData.MaskPhones(text).ShouldBe(text);
}
