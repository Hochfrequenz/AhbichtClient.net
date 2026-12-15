using System.Net;
using System.Text;
using AhbichtClient.Model;
using EDILibrary;
using FluentAssertions;
using Xunit;

namespace AhbichtClient.IntegrationTest;

/// <summary>
/// Tests (without any backend) which requests the client sends.
/// The routes of the API are served at the root of the host, i.e. without an /api prefix.
/// </summary>
public class RequestPathTests
{
    private class RecordingHandler : HttpMessageHandler
    {
        public readonly List<HttpRequestMessage> Requests = new();
        public readonly List<string> Bodies = new();
        private readonly HttpStatusCode _statusCode;
        private readonly string _responseBody;

        public RecordingHandler(HttpStatusCode statusCode, string responseBody)
        {
            _statusCode = statusCode;
            _responseBody = responseBody;
        }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        )
        {
            Requests.Add(request);
            Bodies.Add(
                request.Content is null
                    ? string.Empty
                    : await request.Content.ReadAsStringAsync(cancellationToken)
            );
            return new HttpResponseMessage(_statusCode)
            {
                Content = new StringContent(_responseBody, Encoding.UTF8, "application/json"),
            };
        }
    }

    private class StubHttpClientFactory : IHttpClientFactory
    {
        private readonly HttpClient _client;

        public StubHttpClientFactory(HttpClient client)
        {
            _client = client;
        }

        public HttpClient CreateClient(string name) => _client;
    }

    private static (AhbichtRestClient Client, RecordingHandler Handler) CreateClient(
        string baseAddress,
        HttpStatusCode statusCode,
        string responseBody
    )
    {
        var handler = new RecordingHandler(statusCode, responseBody);
        var httpClient = new HttpClient(handler) { BaseAddress = new Uri(baseAddress) };
        return (
            new AhbichtRestClient(new StubHttpClientFactory(httpClient), new NoAuthenticator()),
            handler
        );
    }

    // base addresses with and without trailing slash; with an /api path as it was needed for the former Azure Functions host
    [Theory]
    [InlineData("https://ahbicht.hochfrequenz.app")]
    [InlineData("https://ahbicht.hochfrequenz.app/")]
    [InlineData("https://ahbicht.hochfrequenz.app/api")]
    [InlineData("http://localhost:7071/api/")]
    public async Task ResolvePackage_Calls_Route_Without_Api_Prefix(string baseAddress)
    {
        var (client, handler) = CreateClient(
            baseAddress,
            HttpStatusCode.OK,
            """{"edifact_format":"UTILMD","package_key":"10P","package_expression":"[20] ∧ [244]"}"""
        );
        var actual = await client.ResolvePackage(
            "10P",
            EdifactFormat.UTILMD,
            EdifactFormatVersion.FV2404
        );
        actual.PackageExpression.Should().Be("[20] ∧ [244]");
        var request = handler.Requests.Should().ContainSingle().Subject;
        request.Method.Should().Be(HttpMethod.Get);
        request
            .RequestUri!.AbsolutePath.Should()
            .Be("/ResolvePackageConditionExpression/FV2404/UTILMD/10P");
        request.RequestUri!.Host.Should().Be(new Uri(baseAddress).Host);
    }

    [Fact]
    public async Task ResolveCondition_Calls_Route_Without_Api_Prefix()
    {
        var (client, handler) = CreateClient(
            "https://ahbicht.hochfrequenz.app",
            HttpStatusCode.OK,
            """{"edifact_format":"UTILMD","condition_key":"10","condition_text":"foo"}"""
        );
        await client.ResolveCondition("10", EdifactFormat.UTILMD, EdifactFormatVersion.FV2404);
        handler
            .Requests.Should()
            .ContainSingle()
            .Which.RequestUri!.AbsolutePath.Should()
            .Be("/ResolveConditionText/FV2404/UTILMD/10");
    }

    [Fact]
    public async Task ExtractKeys_Calls_Route_Without_Api_Prefix()
    {
        var (client, handler) = CreateClient(
            "https://ahbicht.hochfrequenz.app/",
            HttpStatusCode.OK,
            """{"hint_keys":[],"format_constraint_keys":[],"requirement_constraint_keys":["1"],"package_keys":[],"time_condition_keys":[]}"""
        );
        await client.ExtractKeys("Muss [1]");
        var request = handler.Requests.Should().ContainSingle().Subject;
        request.RequestUri!.AbsolutePath.Should().Be("/CategorizedKeyExtract/");
        request.RequestUri!.Query.Should().Contain("expression=");
    }

    [Fact]
    public async Task Evaluate_Calls_Route_Without_Api_Prefix_And_Sends_Uppercase_Enums()
    {
        var (client, handler) = CreateClient(
            "https://ahbicht.hochfrequenz.app",
            HttpStatusCode.OK,
            """{"requirement_indicator":"MUSS","requirement_constraint_evaluation_result":{"requirement_constraints_fulfilled":true,"requirement_is_conditional":true,"format_constraints_expression":null,"hints":null},"format_constraint_evaluation_result":{"format_constraints_fulfilled":true,"error_message":null}}"""
        );
        var actual = await client.Evaluate(
            "Muss [2]",
            new ContentEvaluationResult
            {
                Hints = new Dictionary<string, string?>(),
                FormatConstraints = new Dictionary<string, EvaluatedFormatConstraint>(),
                RequirementConstraints = new Dictionary<string, ConditionFulfilledValue>
                {
                    { "2", ConditionFulfilledValue.Fulfilled },
                },
            }
        );
        actual.RequirementIndicator.Should().Be(RequirementIndicator.Muss);
        var request = handler.Requests.Should().ContainSingle().Subject;
        request.Method.Should().Be(HttpMethod.Post);
        request.RequestUri!.AbsolutePath.Should().Be("/ParseExpression/");
        handler.Bodies.Single().Should().Contain("\"2\":\"FULFILLED\"");
    }

    [Fact]
    public async Task IsAvailable_Calls_OpenApi_Document()
    {
        var (client, handler) = CreateClient(
            "https://ahbicht.hochfrequenz.app/api",
            HttpStatusCode.OK,
            """{"openapi":"3.1.0","paths":{"/ResolvePackageConditionExpression/{format_version}/{format}/{package_key}":{}}}"""
        );
        (await client.IsAvailable()).Should().BeTrue();
        handler
            .Requests.Should()
            .ContainSingle()
            .Which.RequestUri!.AbsolutePath.Should()
            .Be("/openapi.json");
    }

    [Fact]
    public async Task IsAvailable_Is_False_For_Other_Services()
    {
        var (client, _) = CreateClient(
            "https://ahbicht.hochfrequenz.app",
            HttpStatusCode.NotFound,
            """{"detail":"Not Found"}"""
        );
        (await client.IsAvailable()).Should().BeFalse();
    }

    [Fact]
    public async Task ResolvePackage_Maps_404_To_PackageNotResolvableException()
    {
        var (client, _) = CreateClient(
            "https://ahbicht.hochfrequenz.app",
            HttpStatusCode.NotFound,
            """{"detail":"Package not found"}"""
        );
        var resolving = async () =>
            await client.ResolvePackage("123P", EdifactFormat.UTILMD, EdifactFormatVersion.FV2404);
        await resolving
            .Should()
            .ThrowAsync<PackageNotResolvableException>()
            .WithMessage("*Package not found*");
    }

    [Fact]
    public async Task ResolveCondition_Maps_404_With_Detail_To_ConditionNotResolvableException()
    {
        var (client, _) = CreateClient(
            "https://ahbicht.hochfrequenz.app",
            HttpStatusCode.NotFound,
            """{"detail":"Condition key not found"}"""
        );
        var resolving = async () =>
            await client.ResolveCondition(
                "7890",
                EdifactFormat.UTILMD,
                EdifactFormatVersion.FV2404
            );
        await resolving
            .Should()
            .ThrowAsync<ConditionNotResolvableException>()
            .WithMessage("*Condition key not found*");
    }

    [Fact]
    public async Task ExtractKeys_Maps_422_With_Detail_To_CategorizedKeyExtractError()
    {
        var (client, _) = CreateClient(
            "https://ahbicht.hochfrequenz.app",
            HttpStatusCode.UnprocessableEntity,
            """{"detail":"Syntax error while parsing '[2] U ('"}"""
        );
        var extracting = async () => await client.ExtractKeys("[2] U (");
        await extracting
            .Should()
            .ThrowAsync<CategorizedKeyExtractError>()
            .WithMessage("*Syntax error*");
    }

    [Fact]
    public async Task Evaluate_Maps_422_With_Detail_To_ExpressionNotEvaluatableException()
    {
        var (client, _) = CreateClient(
            "https://ahbicht.hochfrequenz.app",
            HttpStatusCode.UnprocessableEntity,
            """{"detail":[{"type":"enum","loc":["body"],"msg":"Input should be 'FULFILLED'"}]}"""
        );
        var evaluating = async () =>
            await client.Evaluate(
                "Muss [2]",
                new ContentEvaluationResult
                {
                    Hints = new Dictionary<string, string?>(),
                    FormatConstraints = new Dictionary<string, EvaluatedFormatConstraint>(),
                    RequirementConstraints = new Dictionary<string, ConditionFulfilledValue>(),
                }
            );
        await evaluating
            .Should()
            .ThrowAsync<ExpressionNotEvaluatableException>()
            .WithMessage("*Input should be*");
    }

    [Theory]
    [InlineData("404 page not found")]
    [InlineData("""{"message":"no such route"}""")]
    [InlineData("""["detail"]""")]
    public async Task Other_404_Responses_Are_Http_Errors(string body)
    {
        var (client, _) = CreateClient(
            "https://ahbicht.hochfrequenz.app",
            HttpStatusCode.NotFound,
            body
        );
        var resolvingPackage = async () =>
            await client.ResolvePackage("10P", EdifactFormat.UTILMD, EdifactFormatVersion.FV2404);
        await resolvingPackage.Should().ThrowAsync<HttpRequestException>();
        var resolvingCondition = async () =>
            await client.ResolveCondition("10", EdifactFormat.UTILMD, EdifactFormatVersion.FV2404);
        await resolvingCondition.Should().ThrowAsync<HttpRequestException>();
    }

    [Fact]
    public async Task Other_422_Responses_Are_Http_Errors()
    {
        var (client, _) = CreateClient(
            "https://ahbicht.hochfrequenz.app",
            HttpStatusCode.UnprocessableEntity,
            "unprocessable"
        );
        var extracting = async () => await client.ExtractKeys("Muss [1]");
        await extracting.Should().ThrowAsync<HttpRequestException>();
    }

    [Fact]
    public async Task Enums_Are_Read_From_Responses()
    {
        var (packageClient, _) = CreateClient(
            "https://ahbicht.hochfrequenz.app",
            HttpStatusCode.OK,
            """{"edifact_format":"UTILMDG","package_key":"10P","package_expression":"[1]"}"""
        );
        var package = await packageClient.ResolvePackage(
            "10P",
            EdifactFormat.UTILMDG,
            EdifactFormatVersion.FV2404
        );
        package.EdifactFormat.Should().Be(EdifactFormat.UTILMDG);

        var (evaluationClient, _) = CreateClient(
            "https://ahbicht.hochfrequenz.app",
            HttpStatusCode.OK,
            """{"requirement_indicator":"SOLL","requirement_constraint_evaluation_result":{"requirement_constraints_fulfilled":false,"requirement_is_conditional":true,"format_constraints_expression":null,"hints":null},"format_constraint_evaluation_result":{"format_constraints_fulfilled":true,"error_message":null}}"""
        );
        var evaluation = await evaluationClient.Evaluate(
            "Soll [2]",
            new ContentEvaluationResult
            {
                Hints = new Dictionary<string, string?>(),
                FormatConstraints = new Dictionary<string, EvaluatedFormatConstraint>(),
                RequirementConstraints = new Dictionary<string, ConditionFulfilledValue>(),
            }
        );
        evaluation.RequirementIndicator.Should().Be(RequirementIndicator.Soll);
    }

    [Fact]
    public async Task Legacy_200_Response_With_Error_Body_Is_Mapped_To_Exception()
    {
        var (client, _) = CreateClient(
            "https://ahbicht.hochfrequenz.app",
            HttpStatusCode.OK,
            """{"error":"Package not found","code":404}"""
        );
        var resolving = async () =>
            await client.ResolvePackage("10P", EdifactFormat.UTILMD, EdifactFormatVersion.FV2404);
        await resolving
            .Should()
            .ThrowAsync<PackageNotResolvableException>()
            .WithMessage("*Package not found*");
    }

    [Fact]
    public async Task Unparsable_200_Response_Is_Mapped_To_Exception_Without_Second_Json_Error()
    {
        var (client, _) = CreateClient(
            "https://ahbicht.hochfrequenz.app",
            HttpStatusCode.OK,
            """{"edifact_format":"UTILMD","condition_key":"10","condition_text":null,"unexpected":[}"""
        );
        var resolving = async () =>
            await client.ResolveCondition("10", EdifactFormat.UTILMD, EdifactFormatVersion.FV2404);
        await resolving.Should().ThrowAsync<ConditionNotResolvableException>();
    }

    [Fact]
    public async Task Scheme_And_Port_Of_The_Base_Address_Are_Used()
    {
        var (client, handler) = CreateClient(
            "http://localhost:7071/api/",
            HttpStatusCode.OK,
            """{"edifact_format":"UTILMD","package_key":"10P","package_expression":"[1]"}"""
        );
        await client.ResolvePackage("10P", EdifactFormat.UTILMD, EdifactFormatVersion.FV2404);
        var uri = handler.Requests.Should().ContainSingle().Subject.RequestUri!;
        uri.Scheme.Should().Be("http");
        uri.Port.Should().Be(7071);
    }
}
