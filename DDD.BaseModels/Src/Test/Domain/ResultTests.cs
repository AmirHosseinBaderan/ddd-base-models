using DDD.BaseModels;
using Xunit;

namespace Test.DomainModels;

/// <summary>Tests for Result/Error invariants (Phase 1, no EF involved).</summary>
public class ResultTests
{
    [Fact]
    public void Success_HasNoError()
    {
        var result = Result.Success();

        Assert.True(result.IsSuccess);
        Assert.Null(result.Error);
    }

    [Fact]
    public void Failure_HasErrorAndIsNotSuccess()
    {
        var error = Error.NotFound("Sample.NotFound", "Missing.");

        var result = Result.Failure(error);

        Assert.False(result.IsSuccess);
        Assert.Same(error, result.Error);
    }

    [Fact]
    public void Failure_NullError_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => Result.Failure(null!));
    }

    [Fact]
    public void ResultOfT_Success_CarriesValueAndNoError()
    {
        var result = Result<string>.Success("done");

        Assert.True(result.IsSuccess);
        Assert.Equal("done", result.Value);
        Assert.Null(result.Error);
    }

    [Fact]
    public void ResultOfT_Failure_HasErrorAndDefaultValue()
    {
        var error = Error.Conflict("Sample.Conflict", "Clash.");

        var result = Result<int>.Failure(error);

        Assert.False(result.IsSuccess);
        Assert.Equal(0, result.Value);
        Assert.Same(error, result.Error);
    }

    [Fact]
    public void ResultOfT_Failure_NullError_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => Result<int>.Failure(null!));
    }

    [Fact]
    public void Error_Factories_SetKindCodeAndMessage()
    {
        Assert.Equal(ErrorKind.NotFound, Error.NotFound("c", "m").Kind);
        Assert.Equal(ErrorKind.Validation, Error.Validation("c", "m").Kind);
        Assert.Equal(ErrorKind.Conflict, Error.Conflict("c", "m").Kind);
        Assert.Equal(ErrorKind.Unauthorized, Error.Unauthorized("c", "m").Kind);
        Assert.Equal(ErrorKind.Failure, Error.Failure("c", "m").Kind);

        var error = Error.NotFound("Sample.NotFound", "Missing.");
        Assert.Equal("Sample.NotFound", error.Code);
        Assert.Equal("Missing.", error.Message);
        Assert.Null(error.FieldErrors);
    }

    [Fact]
    public void Error_Validation_StoresFieldErrors()
    {
        var fields = new Dictionary<string, string[]> { ["Name"] = ["Required."] };

        var error = Error.Validation("Sample.Invalid", "Bad.", fields);

        Assert.Same(fields, error.FieldErrors);
        Assert.Equal(["Required."], error.FieldErrors!["Name"]);
    }
}
