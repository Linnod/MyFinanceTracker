using System.Net;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Google.GenAI;
using Google.GenAI.Types;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MyFinanceTracker.InputProcessing.Gemini.Configuration;
using MyFinanceTracker.InputProcessing.Gemini.Declarations;
using MyFinanceTracker.InputProcessing.Gemini.Execution;
using MyFinanceTracker.InputProcessing.Gemini.Prompt;
using MyFinanceTracker.UseCases;
using MyFinanceTracker.UseCases.Category.List;
using NSubstitute;
using Xunit;

namespace MyFinanceTracker.InputProcessing.Gemini.Tests;

public sealed class GeminiInputProcessorTests
{
    [Fact]
    public async Task Handle_Text_SendsTextWithSystemInstructionAndTools()
    {
        using var fixture = new Fixture();

        await fixture.Processor.Handle(new Input.Text("coffee 5"), CancellationToken.None);

        using var request = JsonDocument.Parse(fixture.Handler.RequestBody!);
        var root = request.RootElement;
        var content = root.GetProperty("contents").EnumerateArray().Single();
        content.GetProperty("role").GetString().Should().Be("user");
        content.GetProperty("parts").EnumerateArray().Single().GetProperty("text")
            .GetString().Should().Be("coffee 5");
        root.GetProperty("systemInstruction").GetProperty("parts")[0].GetProperty("text")
            .GetString().Should().Be("System instruction");
        root.GetProperty("tools")[0].GetProperty("functionDeclarations")[0].GetProperty("name")
            .GetString().Should().Be("record_transaction");
        root.GetProperty("toolConfig").GetProperty("functionCallingConfig").GetProperty("mode")
            .GetString().Should().Be("VALIDATED");
        root.GetProperty("generationConfig").GetProperty("temperature").GetSingle().Should().Be(0f);
        fixture.Handler.RequestUri!.AbsolutePath.Should().EndWith("/models/test-model:generateContent");
    }

    [Fact]
    public async Task Handle_TextWithContext_IncludesContextAsSeparatePartAfterText()
    {
        // arrange
        using var fixture = new Fixture();

        // act
        await fixture.Processor.Handle(
            new Input.Text("change amount to 10", "Created transaction 123"),
            CancellationToken.None);

        // assert
        using var request = JsonDocument.Parse(fixture.Handler.RequestBody!);
        var parts = request.RootElement.GetProperty("contents")[0].GetProperty("parts");
        parts.GetArrayLength().Should().Be(2);
        parts[0].GetProperty("text").GetString().Should().Be("change amount to 10");
        parts[1].GetProperty("text").GetString().Should().Be(
            "[Context - reference only, do not re-execute]\nCreated transaction 123\n[End of context]");
    }

    [Fact]
    public async Task Handle_Audio_SendsBytesAndDefaultPrompt()
    {
        using var fixture = new Fixture();
        byte[] bytes = [1, 2, 3, 4];

        await fixture.Processor.Handle(new Input.Audio(bytes, "audio/ogg"), CancellationToken.None);

        using var request = JsonDocument.Parse(fixture.Handler.RequestBody!);
        var parts = request.RootElement.GetProperty("contents")[0].GetProperty("parts");
        parts.GetArrayLength().Should().Be(2);
        parts[0].GetProperty("inlineData").GetProperty("mimeType").GetString().Should().Be("audio/ogg");
        parts[0].GetProperty("inlineData").GetProperty("data").GetString()
            .Should().Be(Convert.ToBase64String(bytes));
        parts[1].GetProperty("text").GetString().Should().Be(
            "Process the user's voice message and execute the corresponding function call.");
    }

    [Fact]
    public async Task Handle_AudioWithCaption_IncludesCaptionAsSeparatePart()
    {
        // arrange
        using var fixture = new Fixture();
        byte[] bytes = [1, 2, 3, 4];

        // act
        await fixture.Processor.Handle(new Input.Audio(bytes, "audio/ogg", "User note"), CancellationToken.None);

        // assert
        using var request = JsonDocument.Parse(fixture.Handler.RequestBody!);
        var parts = request.RootElement.GetProperty("contents")[0].GetProperty("parts");
        parts.GetArrayLength().Should().Be(3);
        parts[0].GetProperty("inlineData").GetProperty("mimeType").GetString().Should().Be("audio/ogg");
        parts[0].GetProperty("inlineData").GetProperty("data").GetString()
            .Should().Be(Convert.ToBase64String(bytes));
        parts[1].GetProperty("text").GetString().Should().Be(
            "Process the user's voice message and execute the corresponding function call.");
        parts[2].GetProperty("text").GetString().Should().Be("User caption: User note");
    }

    [Fact]
    public async Task Handle_AudioWithContext_IncludesContextAsSeparatePartWithoutCaptionPrefix()
    {
        // arrange
        using var fixture = new Fixture();
        byte[] bytes = [1, 2, 3, 4];

        // act
        await fixture.Processor.Handle(new Input.Audio(bytes, "audio/ogg", Context: "Created tx 123"), CancellationToken.None);

        // assert
        using var request = JsonDocument.Parse(fixture.Handler.RequestBody!);
        var parts = request.RootElement.GetProperty("contents")[0].GetProperty("parts");
        parts.GetArrayLength().Should().Be(3);
        parts[0].GetProperty("inlineData").GetProperty("mimeType").GetString().Should().Be("audio/ogg");
        parts[0].GetProperty("inlineData").GetProperty("data").GetString()
            .Should().Be(Convert.ToBase64String(bytes));
        parts[1].GetProperty("text").GetString().Should().Be(
            "Process the user's voice message and execute the corresponding function call.");
        parts[2].GetProperty("text").GetString().Should().Be(
            "[Context - reference only, do not re-execute]\nCreated tx 123\n[End of context]");
    }

    [Fact]
    public async Task Handle_AudioWithCaptionAndContext_IncludesBothAsExpectedParts()
    {
        // arrange
        using var fixture = new Fixture();
        byte[] bytes = [1, 2, 3, 4];

        // act
        await fixture.Processor.Handle(new Input.Audio(bytes, "audio/ogg", "Voice note", "Created tx 123"), CancellationToken.None);

        // assert
        using var request = JsonDocument.Parse(fixture.Handler.RequestBody!);
        var parts = request.RootElement.GetProperty("contents")[0].GetProperty("parts");
        parts.GetArrayLength().Should().Be(4);
        parts[0].GetProperty("inlineData").GetProperty("mimeType").GetString().Should().Be("audio/ogg");
        parts[1].GetProperty("text").GetString().Should().Be(
            "Process the user's voice message and execute the corresponding function call.");
        parts[2].GetProperty("text").GetString().Should().Be("User caption: Voice note");
        parts[3].GetProperty("text").GetString().Should().Be(
            "[Context - reference only, do not re-execute]\nCreated tx 123\n[End of context]");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Handle_FunctionCalls_ExecutesInOrderAndReturnsActions(bool audio)
    {
        using var fixture = new Fixture("""
            {"candidates":[{"content":{"parts":[
              {"text":"Tools take precedence over text"},
              {"functionCall":{"name":"first","args":{}}},
              {"functionCall":{"name":"second","args":{}}}
            ]}}]}
            """);
        using var cancellation = new CancellationTokenSource();
        var calls = new List<string>();
        UseCaseResponse first = new ListCategoriesResponse.Success([]);
        UseCaseResponse second = new ListCategoriesResponse.Failure();
        fixture.Executor.ExecuteToolCall(Arg.Any<FunctionCall>(), cancellation.Token).Returns(call =>
        {
            var name = call.Arg<FunctionCall>().Name!;
            calls.Add(name);
            return Task.FromResult(name == "first" ? first : second);
        });

        var result = await fixture.Handle(audio, cancellation.Token);

        result.Should().BeOfType<ProcessingResult.Completed>().Which.Actions
            .Should().Equal(first, second);
        calls.Should().Equal("first", "second");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Handle_TextResponse_ReturnsInvalidInput(bool audio)
    {
        using var fixture = new Fixture("""
            {"candidates":[{"content":{"parts":[{"text":"Please specify a category."}]}}]}
            """);

        var result = await fixture.Handle(audio);

        result.Should().Be(new ProcessingResult.InvalidInput("Please specify a category."));
        fixture.Executor.ReceivedCalls().Should().BeEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Handle_EmptyResponse_ReturnsRequestFailureMessage(bool audio)
    {
        using var fixture = new Fixture();

        var result = await fixture.Handle(audio);

        result.Should().Be(new ProcessingResult.SystemError(
            "Failed to process your request. Please try again later."));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task Handle_PromptFailureIncludingCancellation_HandlesCancellationOrSystemError(bool audio, bool cancelled)
    {
        using var fixture = new Fixture();
        using var cancellation = new CancellationTokenSource();
        if (cancelled)
        {
            cancellation.Cancel();
        }

        Exception exception = cancelled
            ? new OperationCanceledException(cancellation.Token)
            : new InvalidOperationException("Prompt failure");
        fixture.PromptBuilder.BuildSystemInstruction(cancellation.Token)
            .Returns(Task.FromException<string>(exception));

        if (cancelled)
        {
            var act = () => fixture.Handle(audio, cancellation.Token);
            await act.Should().ThrowAsync<OperationCanceledException>();
        }
        else
        {
            var result = await fixture.Handle(audio, cancellation.Token);
            var error = result.Should().BeOfType<ProcessingResult.SystemError>().Which;
            error.Message.Should().Be("Failed to process your request. Please try again later.");
        }

        fixture.Handler.RequestBody.Should().BeNull();
    }

    [Fact]
    public async Task Handle_ImageWithoutCaption_SendsBytesAndDefaultPrompt()
    {
        // Arrange
        using var fixture = new Fixture();
        byte[] bytes = [1, 2, 3, 4];

        // Act
        await fixture.Processor.Handle(new Input.Image(bytes, "image/jpeg"), CancellationToken.None);

        // Assert
        using var request = JsonDocument.Parse(fixture.Handler.RequestBody!);
        var parts = request.RootElement.GetProperty("contents")[0].GetProperty("parts");
        parts.GetArrayLength().Should().Be(2);
        parts[0].GetProperty("inlineData").GetProperty("mimeType").GetString().Should().Be("image/jpeg");
        parts[0].GetProperty("inlineData").GetProperty("data").GetString()
            .Should().Be(Convert.ToBase64String(bytes));
        parts[1].GetProperty("text").GetString().Should().Be(
            "Extract financial transaction details and execute the corresponding function call.");
    }

    [Fact]
    public async Task Handle_ImageWithCaption_IncludesCaptionAsSeparatePart()
    {
        // Arrange
        using var fixture = new Fixture();
        byte[] bytes = [1, 2, 3, 4];

        // Act
        await fixture.Processor.Handle(new Input.Image(bytes, "image/jpeg", "Groceries yesterday"), CancellationToken.None);

        // Assert
        using var request = JsonDocument.Parse(fixture.Handler.RequestBody!);
        var parts = request.RootElement.GetProperty("contents")[0].GetProperty("parts");
        parts.GetArrayLength().Should().Be(3);
        parts[0].GetProperty("inlineData").GetProperty("mimeType").GetString().Should().Be("image/jpeg");
        parts[0].GetProperty("inlineData").GetProperty("data").GetString()
            .Should().Be(Convert.ToBase64String(bytes));
        parts[1].GetProperty("text").GetString().Should().Be(
            "Extract financial transaction details and execute the corresponding function call.");
        parts[2].GetProperty("text").GetString().Should().Be("User caption: Groceries yesterday");
    }

    [Fact]
    public async Task Handle_ImageWithContext_IncludesContextAsSeparatePartWithoutCaptionPrefix()
    {
        // arrange
        using var fixture = new Fixture();
        byte[] bytes = [1, 2, 3, 4];

        // act
        await fixture.Processor.Handle(new Input.Image(bytes, "image/jpeg", Context: "Created tx 123"), CancellationToken.None);

        // assert
        using var request = JsonDocument.Parse(fixture.Handler.RequestBody!);
        var parts = request.RootElement.GetProperty("contents")[0].GetProperty("parts");
        parts.GetArrayLength().Should().Be(3);
        parts[0].GetProperty("inlineData").GetProperty("mimeType").GetString().Should().Be("image/jpeg");
        parts[0].GetProperty("inlineData").GetProperty("data").GetString()
            .Should().Be(Convert.ToBase64String(bytes));
        parts[1].GetProperty("text").GetString().Should().Be(
            "Extract financial transaction details and execute the corresponding function call.");
        parts[2].GetProperty("text").GetString().Should().Be(
            "[Context - reference only, do not re-execute]\nCreated tx 123\n[End of context]");
    }

    [Fact]
    public async Task Handle_ImageWithCaptionAndContext_IncludesBothAsExpectedParts()
    {
        // arrange
        using var fixture = new Fixture();
        byte[] bytes = [1, 2, 3, 4];

        // act
        await fixture.Processor.Handle(new Input.Image(bytes, "image/jpeg", "Groceries yesterday", "Created tx 123"), CancellationToken.None);

        // assert
        using var request = JsonDocument.Parse(fixture.Handler.RequestBody!);
        var parts = request.RootElement.GetProperty("contents")[0].GetProperty("parts");
        parts.GetArrayLength().Should().Be(4);
        parts[0].GetProperty("inlineData").GetProperty("mimeType").GetString().Should().Be("image/jpeg");
        parts[1].GetProperty("text").GetString().Should().Be(
            "Extract financial transaction details and execute the corresponding function call.");
        parts[2].GetProperty("text").GetString().Should().Be("User caption: Groceries yesterday");
        parts[3].GetProperty("text").GetString().Should().Be(
            "[Context - reference only, do not re-execute]\nCreated tx 123\n[End of context]");
    }

    [Fact]
    public async Task Handle_DocumentWithoutCaptionOrContext_SendsBytesAndDocumentInstruction()
    {
        // arrange
        using var fixture = new Fixture();
        byte[] bytes = [1, 2, 3, 4];

        // act
        await fixture.Processor.Handle(new Input.Document(bytes, "application/pdf"), CancellationToken.None);

        // assert
        using var request = JsonDocument.Parse(fixture.Handler.RequestBody!);
        var parts = request.RootElement.GetProperty("contents")[0].GetProperty("parts");
        parts.GetArrayLength().Should().Be(2);
        parts[0].GetProperty("inlineData").GetProperty("mimeType").GetString().Should().Be("application/pdf");
        parts[0].GetProperty("inlineData").GetProperty("data").GetString()
            .Should().Be(Convert.ToBase64String(bytes));
        parts[1].GetProperty("text").GetString().Should().Be(
            "Extract financial transaction details from the attached document and execute the corresponding function call.");
    }

    [Fact]
    public async Task Handle_DocumentWithCaption_IncludesCaptionAsSeparatePart()
    {
        // arrange
        using var fixture = new Fixture();
        byte[] bytes = [1, 2, 3, 4];

        // act
        await fixture.Processor.Handle(
            new Input.Document(bytes, "application/pdf", "Monthly statement"),
            CancellationToken.None);

        // assert
        using var request = JsonDocument.Parse(fixture.Handler.RequestBody!);
        var parts = request.RootElement.GetProperty("contents")[0].GetProperty("parts");
        parts.GetArrayLength().Should().Be(3);
        parts[0].GetProperty("inlineData").GetProperty("mimeType").GetString().Should().Be("application/pdf");
        parts[0].GetProperty("inlineData").GetProperty("data").GetString()
            .Should().Be(Convert.ToBase64String(bytes));
        parts[1].GetProperty("text").GetString().Should().Be(
            "Extract financial transaction details from the attached document and execute the corresponding function call.");
        parts[2].GetProperty("text").GetString().Should().Be("User caption: Monthly statement");
    }

    [Fact]
    public async Task Handle_DocumentWithContext_IncludesContextAsSeparatePartWithoutCaptionPrefix()
    {
        // arrange
        using var fixture = new Fixture();
        byte[] bytes = [1, 2, 3, 4];

        // act
        await fixture.Processor.Handle(
            new Input.Document(bytes, "application/pdf", Context: "Created tx 123"),
            CancellationToken.None);

        // assert
        using var request = JsonDocument.Parse(fixture.Handler.RequestBody!);
        var parts = request.RootElement.GetProperty("contents")[0].GetProperty("parts");
        parts.GetArrayLength().Should().Be(3);
        parts[0].GetProperty("inlineData").GetProperty("mimeType").GetString().Should().Be("application/pdf");
        parts[0].GetProperty("inlineData").GetProperty("data").GetString()
            .Should().Be(Convert.ToBase64String(bytes));
        parts[1].GetProperty("text").GetString().Should().Be(
            "Extract financial transaction details from the attached document and execute the corresponding function call.");
        parts[2].GetProperty("text").GetString().Should().Be(
            "[Context - reference only, do not re-execute]\nCreated tx 123\n[End of context]");
    }

    [Fact]
    public async Task Handle_DocumentWithCaptionAndContext_IncludesAllPartsInExpectedOrder()
    {
        // arrange
        using var fixture = new Fixture();
        byte[] bytes = [1, 2, 3, 4];

        // act
        await fixture.Processor.Handle(
            new Input.Document(bytes, "application/pdf", "Monthly statement", "Created tx 123"),
            CancellationToken.None);

        // assert
        using var request = JsonDocument.Parse(fixture.Handler.RequestBody!);
        var parts = request.RootElement.GetProperty("contents")[0].GetProperty("parts");
        parts.GetArrayLength().Should().Be(4);
        parts[0].GetProperty("inlineData").GetProperty("mimeType").GetString().Should().Be("application/pdf");
        parts[0].GetProperty("inlineData").GetProperty("data").GetString()
            .Should().Be(Convert.ToBase64String(bytes));
        parts[1].GetProperty("text").GetString().Should().Be(
            "Extract financial transaction details from the attached document and execute the corresponding function call.");
        parts[2].GetProperty("text").GetString().Should().Be("User caption: Monthly statement");
        parts[3].GetProperty("text").GetString().Should().Be(
            "[Context - reference only, do not re-execute]\nCreated tx 123\n[End of context]");
    }

    [Fact]
    public async Task Handle_DocumentWithFunctionCall_ExecutesToolAndReturnsCompleted()
    {
        // arrange
        using var fixture = new Fixture("""
            {"candidates":[{"content":{"parts":[
              {"functionCall":{"name":"add_transactions","args":{"amount":42}}}
            ]}}]}
            """);
        byte[] bytes = [1, 2, 3, 4];
        UseCaseResponse expectedAction = new ListCategoriesResponse.Success([]);
        FunctionCall? capturedCall = null;
        fixture.Executor.ExecuteToolCall(Arg.Any<FunctionCall>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                capturedCall = call.Arg<FunctionCall>();
                return Task.FromResult(expectedAction);
            });

        // act
        var result = await fixture.Processor.Handle(new Input.Document(bytes, "application/pdf"), CancellationToken.None);

        // assert
        var completed = result.Should().BeOfType<ProcessingResult.Completed>().Which;
        completed.Actions.Should().Equal(expectedAction);
        capturedCall.Should().NotBeNull();
        capturedCall!.Name.Should().Be("add_transactions");
        await fixture.Executor.Received(1).ExecuteToolCall(Arg.Any<FunctionCall>(), Arg.Any<CancellationToken>());
    }

    private sealed class Fixture : IDisposable
    {
        public IGeminiSystemPromptBuilder PromptBuilder { get; } = Substitute.For<IGeminiSystemPromptBuilder>();
        public IGeminiToolExecutor Executor { get; } = Substitute.For<IGeminiToolExecutor>();
        public StubHandler Handler { get; }
        public GeminiInputProcessor Processor { get; }
        private readonly Client client;

        public Fixture(string response = "{}")
        {
            Handler = new StubHandler(response);
            client = new Client(apiKey: "test-key", enterprise: false, clientOptions: new ClientOptions
            {
                HttpClientFactory = () => new HttpClient(Handler)
            });
            PromptBuilder.BuildSystemInstruction(Arg.Any<CancellationToken>()).Returns("System instruction");
            var declarations = Substitute.For<IGeminiToolDeclarationProvider>();
            declarations.GetToolDeclarations().Returns(
            [
                new() { FunctionDeclarations = [new FunctionDeclaration { Name = "record_transaction" }] }
            ]);
            Processor = new GeminiInputProcessor(PromptBuilder, declarations, Executor,
                Options.Create(new GeminiOptions { Model = "test-model" }), client,
                NullLogger<GeminiInputProcessor>.Instance);
        }

        public async Task<ProcessingResult> Handle(bool audio, CancellationToken ct = default)
        {
            if (!audio)
            {
                return await Processor.Handle(new Input.Text("coffee 5"), ct);
            }

            return await Processor.Handle(new Input.Audio([1, 2, 3], "audio/ogg"), ct);
        }

        public void Dispose() => client.Dispose();
    }

    private sealed class StubHandler(string response) : HttpMessageHandler
    {
        public string? RequestBody { get; private set; }
        public Uri? RequestUri { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            RequestBody = await request.Content!.ReadAsStringAsync(ct);
            RequestUri = request.RequestUri;
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(response, Encoding.UTF8, "application/json")
            };
        }
    }
}
