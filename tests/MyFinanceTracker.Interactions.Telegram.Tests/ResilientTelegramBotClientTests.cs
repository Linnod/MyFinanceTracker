using System.Net;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Telegram.Bot;
using Telegram.Bot.Exceptions;
using Telegram.Bot.Requests;
using Telegram.Bot.Types;

namespace MyFinanceTracker.Interactions.Telegram.Tests;

public sealed class ResilientTelegramBotClientTests
{
    private readonly ITelegramBotClient inner = Substitute.For<ITelegramBotClient>();

    private ResilientTelegramBotClient CreateClient(
        TimeSpan? rpcAttemptTimeout = null,
        TimeSpan? downloadAttemptTimeout = null,
        IReadOnlyList<TimeSpan>? retryDelays = null) =>
        new(
            inner,
            TimeProvider.System,
            NullLogger<ResilientTelegramBotClient>.Instance,
            rpcAttemptTimeout: rpcAttemptTimeout ?? TimeSpan.FromSeconds(5),
            downloadAttemptTimeout: downloadAttemptTimeout ?? TimeSpan.FromSeconds(5),
            retryDelays: retryDelays ?? [TimeSpan.Zero, TimeSpan.Zero]);

    [Fact]
    public async Task SendRequest_GetUpdatesRequestWithTransientError_DoesNotRetryAndPropagatesException()
    {
        // arrange
        var sut = CreateClient();
        var request = new GetUpdatesRequest();
        var expectedException = new RequestException("network", new HttpRequestException("Connection reset by peer"));
        inner.SendRequest(request, Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromException<Update[]>(expectedException));

        // act
        var act = () => sut.SendRequest(request, CancellationToken.None);

        // assert
        (await act.Should().ThrowAsync<RequestException>())
            .Which.Should().BeSameAs(expectedException);
        await inner.Received(1).SendRequest(request, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SendRequest_GetUpdatesRequest_ForwardsOuterCancellationTokenWithoutTimeout()
    {
        // arrange
        var sut = CreateClient();
        using var outerCts = new CancellationTokenSource();
        var request = new GetUpdatesRequest();
        Update[] expected = [new Update { Id = 42 }];
        CancellationToken capturedToken = default;

        inner.SendRequest(request, Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                capturedToken = call.ArgAt<CancellationToken>(1);
                return expected;
            });

        // act
        var result = await sut.SendRequest(request, outerCts.Token);

        // assert
        result.Should().BeSameAs(expected);
        capturedToken.Should().Be(outerCts.Token);
    }

    [Theory]
    [InlineData("request_http")]
    [InlineData("api_502")]
    [InlineData("request_503")]
    [InlineData("request_task_canceled")]
    public async Task SendRequest_TransientException_RetriesAndReturnsResult(string scenario)
    {
        // arrange
        var sut = CreateClient();
        var request = new SendMessageRequest { ChatId = 1, Text = "hello" };
        var expected = new Message { Text = "ok" };
        var transientException = CreateTransientException(scenario);
        var attempt = 0;

        inner.SendRequest(request, Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                attempt++;
                return attempt == 1
                    ? Task.FromException<Message>(transientException)
                    : Task.FromResult(expected);
            });

        // act
        var result = await sut.SendRequest(request, CancellationToken.None);

        // assert
        result.Should().BeSameAs(expected);
        await inner.Received(2).SendRequest(request, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SendRequest_PerAttemptTimeoutExceeded_RetriesAndReturnsResult()
    {
        // arrange
        var sut = CreateClient(rpcAttemptTimeout: TimeSpan.FromMilliseconds(60));
        var request = new SendMessageRequest { ChatId = 1, Text = "hello" };
        var expected = new Message { Text = "ok" };
        var attempt = 0;

        inner.SendRequest(request, Arg.Any<CancellationToken>())
            .Returns(async call =>
            {
                attempt++;
                if (attempt == 1)
                {
                    await Task.Delay(Timeout.Infinite, call.ArgAt<CancellationToken>(1));
                }

                return expected;
            });

        // act
        var result = await sut.SendRequest(request, CancellationToken.None);

        // assert
        result.Should().BeSameAs(expected);
        await inner.Received(2).SendRequest(request, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SendRequest_AllAttemptsFailTransiently_ThrowsLastException()
    {
        // arrange
        var sut = CreateClient(retryDelays: [TimeSpan.Zero, TimeSpan.Zero]);
        var request = new SendMessageRequest { ChatId = 1, Text = "hello" };
        var ex1 = new ApiRequestException("Bad Gateway", 502);
        var ex2 = new ApiRequestException("Service Unavailable", 503);
        var ex3 = new ApiRequestException("Gateway Timeout", 504);
        Exception[] exceptions = [ex1, ex2, ex3];
        var attempt = 0;

        inner.SendRequest(request, Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromException<Message>(exceptions[attempt++]));

        // act
        var act = () => sut.SendRequest(request, CancellationToken.None);

        // assert
        (await act.Should().ThrowAsync<ApiRequestException>())
            .Which.Should().BeSameAs(ex3);
        await inner.Received(3).SendRequest(request, Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("api_400")]
    [InlineData("request_400")]
    [InlineData("invalid_operation")]
    public async Task SendRequest_NonTransientException_DoesNotRetryAndPropagatesException(string scenario)
    {
        // arrange
        var sut = CreateClient();
        var request = new SendMessageRequest { ChatId = 1, Text = "hello" };
        var expectedException = CreateNonTransientException(scenario);

        inner.SendRequest(request, Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromException<Message>(expectedException));

        // act
        var act = () => sut.SendRequest(request, CancellationToken.None);

        // assert
        (await act.Should().ThrowAsync<Exception>())
            .Which.Should().BeSameAs(expectedException);
        await inner.Received(1).SendRequest(request, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SendRequest_OuterCancellationRequested_DoesNotRetryAndThrowsOperationCanceledException()
    {
        // arrange
        var sut = CreateClient();
        var request = new SendMessageRequest { ChatId = 1, Text = "hello" };
        using var cts = new CancellationTokenSource();

        inner.SendRequest(request, Arg.Any<CancellationToken>())
            .Returns(async call =>
            {
                cts.Cancel();
                await Task.Delay(Timeout.Infinite, call.ArgAt<CancellationToken>(1));
                return new Message();
            });

        // act
        var act = () => sut.SendRequest(request, cts.Token);

        // assert
        await act.Should().ThrowAsync<OperationCanceledException>();
        await inner.Received(1).SendRequest(request, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task DownloadFile_ByPathWithSeekableStream_ResetsPositionAndLengthBeforeRetry()
    {
        // arrange
        var sut = CreateClient();
        const string filePath = "docs/statement.pdf";
        using var destination = new MemoryStream();
        var attempt = 0;

        inner.DownloadFile(filePath, destination, Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                attempt++;
                var target = call.ArgAt<Stream>(1);
                if (attempt == 1)
                {
                    target.Write([99, 98, 97, 96, 95]);
                    return Task.FromException(new IOException("Stream interrupted"));
                }

                target.Write([10, 20, 30]);
                return Task.CompletedTask;
            });

        // act
        await sut.DownloadFile(filePath, destination, CancellationToken.None);

        // assert
        destination.ToArray().Should().Equal([10, 20, 30]);
        destination.Length.Should().Be(3);
        destination.Position.Should().Be(3);
        await inner.Received(2).DownloadFile(filePath, destination, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task DownloadFile_ByTGFileWithSeekableStreamAndPrefix_PreservesPrefixWithoutCorruptBytes()
    {
        // arrange
        var sut = CreateClient();
        var file = new TGFile { FileId = "file-1", FilePath = "docs/statement.pdf" };
        using var destination = new MemoryStream();
        destination.Write([1, 2, 3]);
        var attempt = 0;

        inner.DownloadFile(file, destination, Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                attempt++;
                var target = call.ArgAt<Stream>(1);
                if (attempt == 1)
                {
                    target.Write([99, 98, 97, 96]);
                    return Task.FromException(new HttpRequestException("Connection reset"));
                }

                target.Write([10, 20]);
                return Task.CompletedTask;
            });

        // act
        await sut.DownloadFile(file, destination, CancellationToken.None);

        // assert
        destination.ToArray().Should().Equal([1, 2, 3, 10, 20]);
        destination.Length.Should().Be(5);
        destination.Position.Should().Be(5);
        await inner.Received(2).DownloadFile(file, destination, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task DownloadFile_ByPathWithNonSeekableStream_DoesNotRetryAndPropagatesException()
    {
        // arrange
        var sut = CreateClient();
        const string filePath = "docs/statement.pdf";
        using var destination = new NonSeekableStream();
        var expectedException = new IOException("Broken pipe");

        inner.DownloadFile(filePath, destination, Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromException(expectedException));

        // act
        var act = () => sut.DownloadFile(filePath, destination, CancellationToken.None);

        // assert
        (await act.Should().ThrowAsync<IOException>())
            .Which.Should().BeSameAs(expectedException);
        await inner.Received(1).DownloadFile(filePath, destination, Arg.Any<CancellationToken>());
    }

    private static Exception CreateTransientException(string scenario) =>
        scenario switch
        {
            "request_http" => new RequestException("Connection reset by peer", new HttpRequestException("Connection reset by peer")),
            "api_502" => new ApiRequestException("Bad Gateway", 502),
            "request_503" => new RequestException("Service Unavailable", HttpStatusCode.ServiceUnavailable),
            "request_task_canceled" => new RequestException("Canceled", new TaskCanceledException()),
            _ => throw new ArgumentOutOfRangeException(nameof(scenario), scenario, null)
        };

    private static Exception CreateNonTransientException(string scenario) =>
        scenario switch
        {
            "api_400" => new ApiRequestException("Bad Request", 400),
            "request_400" => new RequestException("Bad Request", HttpStatusCode.BadRequest),
            "invalid_operation" => new InvalidOperationException("Unexpected failure"),
            _ => throw new ArgumentOutOfRangeException(nameof(scenario), scenario, null)
        };

    private sealed class NonSeekableStream : Stream
    {
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count)
        {
        }
    }
}
