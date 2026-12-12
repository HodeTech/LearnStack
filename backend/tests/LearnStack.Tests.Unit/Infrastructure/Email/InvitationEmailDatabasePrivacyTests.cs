using FluentAssertions;
using LearnStack.Infrastructure.Email;
using LearnStack.SharedKernel.Errors;
using LearnStack.SharedKernel.Persistence;
using Npgsql;
using NSubstitute;
using Xunit;

namespace LearnStack.Tests.Unit.Infrastructure.Email;

public sealed class InvitationEmailDatabasePrivacyTests
{
    private const string Detail = "private-provider-detail";

    [Theory]
    [InlineData("connection")]
    [InlineData("server_timeout")]
    [InlineData("local_budget")]
    public async Task Export_qualification_translates_transient_failures_without_exposing_driver_details(string fault)
    {
        Exception error = fault switch
        {
            "connection" => new NpgsqlException(Detail, new IOException(Detail)),
            "server_timeout" => new PostgresException(Detail, "ERROR", "ERROR", PostgresErrorCodes.QueryCanceled),
            _ => new OperationCanceledException(Detail),
        };
        var unit = Substitute.For<IUnitOfWork>();
        unit.Connection.Returns(_ => throw error);
        var privacy = new InvitationEmailDatabasePrivacy(unit);

        var qualify = () => privacy.RequireForSubjectExportAsync(CancellationToken.None);

        var failure = (await qualify.Should().ThrowAsync<InfrastructureException>()).Which;
        failure.Error.Code.Should().Be("dependency_unavailable");
        failure.Message.Should().Be("Audit export database privacy check unavailable.");
        failure.InnerException.Should().BeNull();
        unit.Received(1).MarkRollbackOnly();
    }

    [Fact]
    public async Task Export_qualification_propagates_caller_cancellation_even_when_the_driver_reports_a_statement_timeout()
    {
        using var caller = new CancellationTokenSource();
        var unit = Substitute.For<IUnitOfWork>();
        unit.Connection.Returns(_ =>
        {
            caller.Cancel();
            throw new PostgresException(Detail, "ERROR", "ERROR", PostgresErrorCodes.QueryCanceled);
        });
        var privacy = new InvitationEmailDatabasePrivacy(unit);

        var qualify = () => privacy.RequireForSubjectExportAsync(caller.Token);

        var failure = (await qualify.Should().ThrowAsync<OperationCanceledException>()).Which;
        failure.CancellationToken.Should().Be(caller.Token);
        failure.InnerException.Should().BeNull();
        unit.Received(1).MarkRollbackOnly();
    }

    [Fact]
    public async Task A_denied_export_check_is_a_fixed_refusal()
    {
        var unit = Substitute.For<IUnitOfWork>();
        unit.Connection.Returns(_ => throw new PostgresException(Detail, "ERROR", "ERROR", PostgresErrorCodes.InsufficientPrivilege));
        var privacy = new InvitationEmailDatabasePrivacy(unit);

        var qualify = () => privacy.RequireForSubjectExportAsync(CancellationToken.None);

        var failure = (await qualify.Should().ThrowAsync<InvalidOperationException>()).Which;
        failure.Message.Should().Be("Audit export database privacy qualification refused.");
        failure.InnerException.Should().BeNull();
        unit.Received(1).MarkRollbackOnly();
    }

    [Fact]
    public async Task Existing_invitation_callers_keep_their_fixed_refusal_on_transport_failure()
    {
        var unit = Substitute.For<IUnitOfWork>();
        unit.Connection.Returns(_ => throw new NpgsqlException(Detail, new IOException(Detail)));
        var privacy = new InvitationEmailDatabasePrivacy(unit);

        var qualify = () => privacy.RequireAsync();

        var failure = (await qualify.Should().ThrowAsync<InvalidOperationException>()).Which;
        failure.Message.Should().Be("Invitation database privacy qualification refused.");
        failure.InnerException.Should().BeNull();
        unit.Received(1).MarkRollbackOnly();
    }
}
