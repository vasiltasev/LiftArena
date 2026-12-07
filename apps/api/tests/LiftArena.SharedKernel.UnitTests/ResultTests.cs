using LiftArena.SharedKernel.Domain;

namespace LiftArena.SharedKernel.UnitTests;

public sealed class ResultTests
{
    private static readonly Error ClassFull = Error.Conflict("scheduling.class_full", "The class is full.");

    [Fact]
    public void Success_carries_the_value()
    {
        Result<int> result = 42;

        result.IsSuccess.ShouldBeTrue();
        result.Value.ShouldBe(42);
        result.Error.ShouldBeNull();
    }

    [Fact]
    public void Failure_carries_the_error()
    {
        Result<int> result = ClassFull;

        result.IsFailure.ShouldBeTrue();
        result.Error.ShouldBe(ClassFull);
    }

    [Fact]
    public void Reading_the_value_of_a_failure_throws()
    {
        Result<int> result = ClassFull;

        var exception = Should.Throw<InvalidOperationException>(() => result.Value);
        exception.Message.ShouldContain("scheduling.class_full");
    }

    [Fact]
    public void Non_generic_result_converts_from_an_error()
    {
        Result result = ClassFull;

        result.IsSuccess.ShouldBeFalse();
        Result.Success().IsSuccess.ShouldBeTrue();
    }
}
