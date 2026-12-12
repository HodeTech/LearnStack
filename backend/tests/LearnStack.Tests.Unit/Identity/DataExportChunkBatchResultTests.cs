using FluentAssertions;
using LearnStack.Api.Identity;
using LearnStack.Modules.Identity.Application.Contracts.DataRequests;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Xunit;

namespace LearnStack.Tests.Unit.Identity;

public sealed class DataExportChunkBatchResultTests
{
    [Fact]
    public async Task A_failed_response_write_clears_the_owned_batch_and_its_wire_buffer()
    {
        var batch = new DataExportChunkBatchView(0, 1, 1, [1, 2, 3]);
        var context = new ActionContext { HttpContext = new DefaultHttpContext() };
        await using var stream = new FailingStream();
        context.HttpContext.Response.Body = stream;
        await FluentActions.Awaiting(() => new DataExportChunkBatchResult(batch).ExecuteResultAsync(context))
            .Should().ThrowAsync<IOException>();
        batch.Bytes.Should().OnlyContain(value => value == 0);
        stream.Wire.Length.Should().BeGreaterThan(0);
        stream.Wire.Span.IndexOfAnyExcept((byte)0).Should().Be(-1);
    }

    [Fact]
    public async Task The_batch_writer_rejects_an_oversized_response_before_the_first_byte()
    {
        var batch = new DataExportChunkBatchView(0, 8, 8, new byte[(1024 * 1024) + 1]);
        batch.Bytes[0] = 1;
        var context = new ActionContext { HttpContext = new DefaultHttpContext() };
        await using var stream = new MemoryStream();
        context.HttpContext.Response.Body = stream;
        await FluentActions.Awaiting(() => new DataExportChunkBatchResult(batch).ExecuteResultAsync(context))
            .Should().ThrowAsync<InvalidOperationException>();
        stream.Length.Should().Be(0);
        batch.Bytes[0].Should().Be(0);
    }

    private sealed class FailingStream : MemoryStream
    {
        public ReadOnlyMemory<byte> Wire { get; private set; }

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            Wire = buffer;
            return ValueTask.FromException(new IOException("Deliberate response failure."));
        }
    }
}
