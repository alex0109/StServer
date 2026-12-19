using Anthropic.Core;
using Anthropic.Models.Messages;
using Application.Stuart;
using Infrastructure.Ai;
using Shouldly;
using Xunit;

namespace UnitTests.Stuart;

public class AnthropicStuartModelTests
{
    [Theory]
    [InlineData(StopReason.EndTurn, StuartStopReason.EndTurn)]
    [InlineData(StopReason.ToolUse, StuartStopReason.ToolUse)]
    [InlineData(StopReason.MaxTokens, StuartStopReason.MaxTokens)]
    [InlineData(StopReason.Refusal, StuartStopReason.Refusal)]
    public void The_stop_reason_is_read_as_its_bare_value(StopReason reason, StuartStopReason expected)
    {
        ApiEnum<string, StopReason> value = reason;

        AnthropicStuartModel.ReadStopReason(value).ShouldBe(expected);
    }

    [Fact]
    public void A_missing_or_unknown_stop_reason_is_other()
    {
        AnthropicStuartModel.ReadStopReason(null).ShouldBe(StuartStopReason.Other);
        AnthropicStuartModel.ReadStopReason(StopReason.PauseTurn).ShouldBe(StuartStopReason.Other);
    }
}
